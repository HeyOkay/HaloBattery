"""Windows hidapi 0.15 leaves the report lengths out of hid.enumerate() (#656).

A reader that read the missing length as 0 skipped its own collection on every
Windows machine. These tests pin the shared helper and keep the readers on it.
"""
import os
import re
import sys
import types
import unittest
from unittest import mock

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, ROOT)

from providers import hidlist  # noqa: E402
from providers import moondrop as MD  # noqa: E402
from providers import msi as MS  # noqa: E402


class ReportLengthTests(unittest.TestCase):
    def setUp(self):
        hidlist._caps_cache.clear()
        self.addCleanup(hidlist._caps_cache.clear)

    def test_hidapi_value_wins_and_windows_is_not_asked(self):
        with mock.patch.object(hidlist, "_query_caps") as query:
            d = {"path": b"p", "input_report_byte_length": 65}
            self.assertEqual(65, hidlist.report_length(d, "input_report_byte_length"))
        query.assert_not_called()

    def test_missing_value_comes_from_windows_once_per_path(self):
        with mock.patch.object(hidlist, "_query_caps", return_value=(65, 64, 0)) as query:
            d = {"path": b"p"}
            self.assertEqual(65, hidlist.report_length(d, "input_report_byte_length"))
            self.assertEqual(64, hidlist.report_length(d, "output_report_byte_length"))
            self.assertEqual(0, hidlist.report_length(d, "feature_report_byte_length"))
        self.assertEqual(1, query.call_count)

    def test_zero_from_hidapi_is_treated_as_missing(self):
        with mock.patch.object(hidlist, "_query_caps", return_value=(9, 0, 0)):
            d = {"path": b"p", "input_report_byte_length": 0}
            self.assertEqual(9, hidlist.report_length(d, "input_report_byte_length"))

    def test_unknown_is_not_zero(self):
        with mock.patch.object(hidlist, "_query_caps", return_value=None):
            d = {"path": b"p"}
            self.assertIsNone(hidlist.report_length(d, "input_report_byte_length"))
            self.assertTrue(hidlist.length_at_least(d, "input_report_byte_length", 64))

    def test_a_known_short_or_absent_report_is_refused(self):
        with mock.patch.object(hidlist, "_query_caps", return_value=(8, 0, 0)):
            d = {"path": b"p"}
            self.assertFalse(hidlist.length_at_least(d, "input_report_byte_length", 24))
            self.assertFalse(hidlist.length_at_least(d, "output_report_byte_length", 4))

    def test_length_is(self):
        with mock.patch.object(hidlist, "_query_caps", return_value=(65, 33, 0)):
            d = {"path": b"p"}
            self.assertTrue(hidlist.length_is(d, "input_report_byte_length", 65))
            self.assertFalse(hidlist.length_is(d, "output_report_byte_length", 65))
        hidlist._caps_cache.clear()
        with mock.patch.object(hidlist, "_query_caps", return_value=None):
            self.assertTrue(hidlist.length_is({"path": b"q"}, "input_report_byte_length", 65))

    def test_a_failed_lookup_is_retried_after_the_backoff(self):
        # review on #687: a transient failure must not stay cached for the app's lifetime
        clock = [100.0]
        d = {"path": b"p"}
        with mock.patch.object(hidlist, "_now", side_effect=lambda: clock[0]), \
                mock.patch.object(hidlist, "_query_caps",
                                  side_effect=[None, (65, 64, 0)]) as query:
            self.assertIsNone(hidlist.report_length(d, "input_report_byte_length"))
            clock[0] += hidlist._CAPS_RETRY_S - 1          # still backing off: not asked
            self.assertIsNone(hidlist.report_length(d, "input_report_byte_length"))
            self.assertEqual(1, query.call_count)
            clock[0] += 1                                   # backoff over: asked again
            self.assertEqual(65, hidlist.report_length(d, "input_report_byte_length"))
            self.assertEqual(2, query.call_count)
            clock[0] += 3600                                # a real answer is kept
            self.assertEqual(64, hidlist.report_length(d, "output_report_byte_length"))
            self.assertEqual(2, query.call_count)

    def test_no_path_means_unknown(self):
        self.assertIsNone(hidlist.report_length({}, "input_report_byte_length"))

    def test_a_path_that_does_not_open_is_unknown(self):
        self.assertIsNone(hidlist._query_caps(b"\\\\?\\hid#no-such-device"))


class NoZeroGateTests(unittest.TestCase):
    def test_no_reader_reads_a_missing_length_as_zero(self):
        pattern = re.compile(r'report_byte_length["\']\)\s*or\s*0\)|'
                             r'report_byte_length["\'],\s*0\)\s*[<>]')
        offenders = []
        folder = os.path.join(ROOT, "providers")
        for name in sorted(os.listdir(folder)):
            if not name.endswith(".py"):
                continue
            with open(os.path.join(folder, name), encoding="utf-8") as f:
                for number, line in enumerate(f, 1):
                    if pattern.search(line):
                        offenders.append(f"{name}:{number}")
        # barracuda_x only ranks collections with it and falls back to the page match;
        # aula_a7pro and maono only require that no feature report is declared
        self.assertEqual(["aula_a7pro.py:67", "barracuda_x.py:136", "barracuda_x.py:137",
                          "maono.py:99"], offenders)


class _Dev:
    def __init__(self):
        self.opened, self.writes = [], []

    def open_path(self, path):
        self.opened.append(path)

    def write(self, data):
        self.writes.append(bytes(data))
        return len(data)

    def read(self, length, timeout):
        return []

    def send_feature_report(self, data):
        return len(data)

    def get_feature_report(self, rid, length):
        return []

    def set_nonblocking(self, flag):
        pass

    def close(self):
        pass


class ReadersWithoutLengthsTests(unittest.TestCase):
    """hidapi 0.15-shaped entries (no lengths): the reader must still try."""

    def setUp(self):
        hidlist._caps_cache.clear()
        self.addCleanup(hidlist._caps_cache.clear)

    def run_poll(self, module, provider, infos, caps):
        dev = _Dev()
        saved = module.hid, module.hidlist
        self.addCleanup(lambda: setattr(module, "hid", saved[0]))
        self.addCleanup(lambda: setattr(module, "hidlist", saved[1]))
        module.hid = types.SimpleNamespace(device=lambda: dev)
        module.hidlist = types.SimpleNamespace(enumerate=lambda vid=0: list(infos))
        with mock.patch.object(hidlist, "_query_caps", return_value=caps):
            provider.poll()
        return dev

    def moondrop_entry(self):
        return {"vendor_id": MD.VID, "product_id": MD.PID, "interface_number": MD.IFACE,
                "usage_page": MD.PAGE, "path": b"\\\\?\\hid#vid_35d8&col01#moondrop"}

    def test_moondrop_is_queried_when_hidapi_gives_no_lengths(self):
        dev = self.run_poll(MD, MD.MoondropProvider(), [self.moondrop_entry()], None)
        self.assertTrue(dev.writes)

    def test_moondrop_uses_the_windows_lengths_when_available(self):
        dev = self.run_poll(MD, MD.MoondropProvider(), [self.moondrop_entry()], (8, 2, 0))
        self.assertEqual([], dev.writes)          # really too short: skipped

    def msi_entry(self):
        pid, (_, _, _, mode, page, usage) = next(
            (pid, model) for pid, model in MS.MODELS.items() if model[3] == "query")
        return {"vendor_id": MS.VID, "product_id": pid, "interface_number": MS.INTERFACE,
                "usage_page": page, "usage": usage, "path": b"msi-query"}

    def test_msi_query_model_is_opened_when_hidapi_gives_no_lengths(self):
        dev = self.run_poll(MS, MS.MsiProvider(), [self.msi_entry()], None)
        self.assertEqual([b"msi-query"], dev.opened[:1])

    def test_msi_query_model_with_windows_lengths(self):
        dev = self.run_poll(MS, MS.MsiProvider(), [self.msi_entry()], (65, 65, 0))
        self.assertEqual([b"msi-query"], dev.opened[:1])


if __name__ == "__main__":
    unittest.main()
