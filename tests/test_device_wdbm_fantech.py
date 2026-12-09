"""Tests for providers/fantech.py. No hardware is needed."""
import os
import sys
import types
import unittest
from unittest import mock

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))

from providers import fantech as F  # noqa: E402
from providers import hidlist  # noqa: E402


def reply(level=64, charging=0, leading=True):
    r = [0x00] * 32
    if leading:
        r[0] = 0x04
        r[1] = 0x00
        r[5] = level
        r[6] = charging
    else:
        r[0] = 0x00
        r[1] = 0x04
        r[5] = level
        r[6] = charging
    r[16] = (0x55 - sum(r[:16])) & 0xFF
    return r


class FakeDevice:
    def __init__(self, replies):
        self.replies = list(replies)
        self.sent = []
        self.closed = 0

    def open_path(self, path):
        self.path = path

    def send_feature_report(self, data):
        self.sent.append(list(data))
        return len(data)

    def get_feature_report(self, report_id, length):
        return []

    def read(self, length, timeout):
        if not self.replies:
            return []
        return self.replies.pop(0)

    def close(self):
        self.closed += 1


def entry(pid):
    return {"vendor_id": F.VID, "product_id": pid, "feature_report_byte_length": 17,
            "input_report_byte_length": 65, "usage_page": 0x0001, "usage": 0x0000,
            "path": b"fantech-%04x" % pid, "product_string": "Fantech"}


def fake_hid(dev):
    return types.SimpleNamespace(device=lambda: dev)


class ParseTests(unittest.TestCase):
    def test_layouts(self):
        self.assertEqual(F.parse_reply(reply())[:2], (64, False))
        self.assertEqual(F.parse_reply(reply(level=8), tenths=True)[:2], (80, False))
        self.assertEqual(F.parse_reply(reply(level=50, charging=1))[1], True)

    def test_bad(self):
        self.assertIsNone(F.parse_reply([]))
        self.assertIsNone(F.parse_reply(reply(level=101)))
        bad = reply(); bad[16] ^= 1
        self.assertEqual(F.parse_reply(bad)[2], False)  # still plausible, checksum not valid


class PollTest(unittest.TestCase):
    def setUp(self):
        self._saved = (F.hid, F.hidlist)
        self.provider = F.FantechProvider()

    def tearDown(self):
        F.hid, F.hidlist = self._saved

    def poll(self, infos, dev):
        F.hid = fake_hid(dev)
        F.hidlist = types.SimpleNamespace(enumerate=lambda vid=0: list(infos))
        return self.provider.poll()

    def test_dongle(self):
        dev = FakeDevice([reply(64)])
        res = self.poll([entry(F.DONGLE)], dev)
        self.assertEqual([(r.key, r.level, r.via) for r in res],
                         [("fantech:fa7c", 64, "2.4 GHz receiver")])
        self.assertEqual(len(dev.sent[0]), 17)
        self.assertEqual(sum(dev.sent[0]) & 0xFF, 0x55)

    def test_the_vgn_f1_receiver_is_named_from_its_product_string(self):
        # #672: the VGN F1's 1K receiver lists itself as 'Compx' 'VGN F1'; the key
        # stays fantech:fa7c, so its owner's rename and history carry over
        vgn = dict(entry(F.DONGLE), product_string="VGN F1")
        res = self.poll([vgn], FakeDevice([reply(64)]))
        self.assertEqual([(r.key, r.name) for r in res], [("fantech:fa7c", "VGN F1")])
        other = dict(entry(F.DONGLE), product_string="2.4G Wireless Receiver")
        res = self.poll([other], FakeDevice([reply(64)]))
        self.assertEqual([r.name for r in res], ["Fantech Helios Go XD5"])

    def test_a_vgn_and_a_fantech_receiver_together_keep_the_generic_name(self):
        # PR #711 review: the reply cannot be tied to one of two receivers on the same
        # id, so a silent VGN F1 must not rename a Fantech mouse's reading
        vgn = dict(entry(F.DONGLE), product_string="VGN F1", path=b"vgn")
        fantech = dict(entry(F.DONGLE), product_string="Fantech", path=b"fantech")
        for order in ([vgn, fantech], [fantech, vgn]):
            res = self.poll(order, FakeDevice([reply(64)]))
            self.assertEqual([(r.key, r.name, r.level) for r in res],
                             [("fantech:fa7c", "Fantech Helios Go XD5", 64)])

    def test_one_vgn_receiver_with_a_nameless_collection_is_still_named(self):
        # a collection Windows lists without a product string says nothing either way
        vgn = dict(entry(F.DONGLE), product_string="VGN F1", path=b"vgn-1")
        blank = dict(entry(F.DONGLE), product_string="", path=b"vgn-2")
        res = self.poll([blank, vgn], FakeDevice([reply(64)]))
        self.assertEqual([r.name for r in res], ["VGN F1"])

    def test_the_vgn_f1_owners_charging_reply(self):
        # #672 diagnostics: `09 04 00 00 00 02 5f 01 ..` -> 95 %, charging, on the cable
        r = [0x09, 0x04, 0x00, 0x00, 0x00, 0x02, 0x5F, 0x01] + [0x00] * 8
        self.assertEqual(F.parse_reply(r)[:2], (95, True))

    def test_wired(self):
        dev = FakeDevice([reply(72)])
        res = self.poll([entry(F.WIRED)], dev)
        self.assertEqual([(r.level, r.via) for r in res], [(72, "USB cable")])

    def test_redragon_tenths(self):
        dev = FakeDevice([reply(8)])
        res = self.poll([entry(F.REDRAGON)], dev)
        self.assertEqual([(r.name, r.level) for r in res],
                         [("Redragon Invader Pro", 80)])


class CommandCollectionTests(unittest.TestCase):
    """Review on #687: a verified feature collection is tried before an unknown one."""

    def setUp(self):
        hidlist._caps_cache.clear()
        self.addCleanup(hidlist._caps_cache.clear)

    def lookup(self, caps_by_path):
        return mock.patch.object(hidlist, "_query_caps",
                                 side_effect=lambda path: caps_by_path.get(path))

    def test_a_known_feature_report_goes_before_an_unknown_first_entry(self):
        unknown = {"product_id": F.DONGLE, "usage_page": 0xFF02, "path": b"a"}
        verified = {"product_id": F.DONGLE, "usage_page": 0xFF02, "path": b"b"}
        with self.lookup({b"a": None, b"b": (17, 17, 17)}):
            self.assertEqual([verified, unknown], F.command_candidates([unknown, verified]))

    def test_an_unknown_length_is_tried_only_on_a_vendor_page(self):
        generic = {"product_id": F.DONGLE, "usage_page": 0x0001, "path": b"a"}
        vendor = {"product_id": F.DONGLE, "usage_page": 0xFF02, "path": b"b"}
        none = {"product_id": F.DONGLE, "usage_page": 0xFF02, "path": b"c"}
        with self.lookup({b"a": None, b"b": None, b"c": (65, 65, 0)}):   # c: no feature report
            self.assertEqual([vendor], F.command_candidates([generic, vendor, none]))

    def test_a_failing_first_candidate_does_not_stop_the_next(self):
        first = {"product_id": F.DONGLE, "usage_page": 0xFF02, "path": b"a",
                 "feature_report_byte_length": 17}
        second = {"product_id": F.DONGLE, "usage_page": 0xFF02, "path": b"b"}
        asked = []

        def read(cmd_entry, entries, tenths):
            asked.append(cmd_entry["path"])
            return (64, False, True) if cmd_entry is second else None

        provider = F.FantechProvider()
        with self.lookup({b"b": None}), \
                mock.patch.object(F, "hid", types.SimpleNamespace(device=None)), \
                mock.patch.object(F, "hidlist", types.SimpleNamespace(
                    enumerate=lambda vid=0: [first, second])), \
                mock.patch.object(provider, "_read", side_effect=read):
            res = provider.poll()
        self.assertEqual([b"a", b"b"], asked)
        self.assertEqual([("fantech:fa7c", 64)], [(r.key, r.level) for r in res])


if __name__ == "__main__":
    unittest.main()
