"""Tests for providers/logitech_g321.py (Logitech G321 LIGHTSPEED, 046D:0B39).

No hardware here: the frame follows G321 Studio's `LightspeedConnection.cs` (MIT)
and the recorded reply in the BatteryHub-family Rust reader (`logitech_g321.rs`).
"""
import os
import sys
import time
import unittest
from unittest import mock

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))

from providers import logitech_g321 as G  # noqa: E402

PATH = b"\\\\?\\hid#vid_046d&pid_0b39&mi_03&col02#test"
RECORDED = [0x27, 0x2B, 0x00, 0x0B, 0, 0, 0, 0, 0, 0, 1, 1, 1, 0, 0x4D]


def reply(level: int) -> list:
    frame = list(RECORDED) + [0] * (61 - len(RECORDED))
    frame[G.PERCENT_AT] = level
    return frame


def entry(pid=G.PID, iface=G.INTERFACE, page=G.PAGE, usage=G.USAGE, path=PATH):
    return {"path": path, "product_id": pid, "interface_number": iface,
            "usage_page": page, "usage": usage,
            "input_report_byte_length": 61, "feature_report_byte_length": 67,
            "product_string": "G321 LIGHTSPEED"}


class FakeDevice:
    def __init__(self, reports):
        self.reports = list(reports)
        self.sent = []
        self.opened = []
        self.closed = False

    def open_path(self, path):
        self.opened.append(path)

    def set_nonblocking(self, flag):
        pass

    def send_feature_report(self, data):
        self.sent.append(bytes(data))
        return len(data)

    def read(self, size, timeout=None):
        return self.reports.pop(0) if self.reports else []

    def close(self):
        self.closed = True


class ParseTests(unittest.TestCase):
    def test_the_recorded_reply_reads_77_percent(self):
        self.assertEqual(77, G.parse_reply(reply(77)))

    def test_other_reports_are_refused(self):
        bad = reply(50)
        bad[0] = 0x24
        self.assertIsNone(G.parse_reply(bad))
        bad = reply(50)
        bad[1] = 0x2C
        self.assertIsNone(G.parse_reply(bad))
        self.assertIsNone(G.parse_reply(reply(101)))
        self.assertIsNone(G.parse_reply(reply(50)[:G.PERCENT_AT]))
        self.assertIsNone(G.parse_reply([]))

    def test_only_the_battery_collection_is_a_candidate(self):
        others = [entry(page=0xFF0B, usage=0x0101), entry(iface=0, page=0x000C, usage=1),
                  entry(pid=0x0B21)]
        self.assertEqual([PATH], [d["path"] for d in G.candidates([entry()] + others)])

    def test_an_unreported_input_length_is_unknown_not_zero(self):
        # #654 test1: Windows left the length out, so the only collection was refused
        for value in (None, 0):
            weak = entry()
            weak["input_report_byte_length"] = value
            self.assertEqual([PATH], [d["path"] for d in G.candidates([weak])])

    def test_a_reported_length_too_short_for_the_reply_is_refused(self):
        short = entry()
        short["input_report_byte_length"] = G.PERCENT_AT
        self.assertEqual([], G.candidates([short]))


class PollTests(unittest.TestCase):
    def fake(self, dev, infos=None):
        # patched for this test only, so a later test of the registered provider
        # cannot inherit the last fake receiver (PR #717 review)
        for name, value in (
                ("hid", type("HID", (), {"device": staticmethod(lambda: dev)})),
                ("hidlist", type("HL", (), {"enumerate": staticmethod(
                    lambda vid=0: list(infos if infos is not None else [entry()]))}))):
            patcher = mock.patch.object(G, name, value)
            patcher.start()
            self.addCleanup(patcher.stop)

    def poll(self, reports, infos=None, provider=None):
        dev = FakeDevice(reports)
        self.fake(dev, infos)
        provider = provider or G.LogitechG321Provider()
        out = provider.poll()
        return out, dev, provider

    def test_the_g321_is_read_with_one_feature_report(self):
        out, dev, _ = self.poll([reply(77)])
        self.assertEqual([(G.KEY, "Logitech G321 LIGHTSPEED", 77, True, False)],
                         [(s.key, s.name, s.level, s.online, s.charging) for s in out])
        self.assertEqual([PATH], dev.opened)
        [sent] = dev.sent
        self.assertEqual(67, len(sent))
        self.assertEqual([0x24, 0x2B, 0x00], list(sent[:3]))
        self.assertEqual([0] * 64, list(sent[3:]))
        self.assertTrue(dev.closed)

    def test_charging_is_unknown_and_no_flag_is_invented(self):
        out, _, _ = self.poll([reply(40)])
        self.assertFalse(out[0].charging)
        self.assertFalse(out[0].charging_known)

    def test_no_reply_keeps_the_last_level_greyed(self):
        provider = G.LogitechG321Provider()
        out, _, provider = self.poll([reply(66)], provider=provider)
        self.assertEqual(66, out[0].level)
        out, _, _ = self.poll([], provider=provider)
        self.assertEqual([(66, False)], [(s.level, s.online) for s in out])
        self.assertIn("no reply", "\n".join(provider.diagnostics()))

    def test_a_receiver_with_no_headset_answer_shows_no_level_first_time(self):
        out, _, _ = self.poll([])
        self.assertEqual([(None, False)], [(s.level, s.online) for s in out])

    def test_an_old_level_is_dropped_after_the_keep_window(self):
        provider = G.LogitechG321Provider()
        self.poll([reply(66)], provider=provider)
        provider._last = (66, time.time() - G.ASLEEP_KEEP - 1)
        out, _, _ = self.poll([], provider=provider)
        self.assertEqual([(None, False)], [(s.level, s.online) for s in out])

    def test_the_owners_reply_reads_41_percent(self):
        # #654 test build 3: the reply in its owner's diagnostics, with synthetic
        # address bytes - parsing does not depend on them
        real = [0x27, 0x2B, 0x00, 0x0B, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5, 0xA6, 0x01, 0x01,
                0x01, 0x00, 0x29, 0x00] + [0] * 45
        self.assertEqual(41, G.parse_reply(real))

    def test_back_from_bluetooth_the_next_poll_reads_again(self):
        # #654: on Bluetooth the receiver stays listed but gets no reply (greyed); back
        # on the dongle, the next poll reads it - no restart, no cached failure
        provider = G.LogitechG321Provider()
        out, _, provider = self.poll([reply(50)], provider=provider)
        self.assertEqual([(50, True)], [(s.level, s.online) for s in out])
        out, _, _ = self.poll([], provider=provider)
        self.assertEqual([(50, False)], [(s.level, s.online) for s in out])
        out, dev, _ = self.poll([reply(41)], provider=provider)
        self.assertEqual([(41, True)], [(s.level, s.online) for s in out])
        self.assertEqual(1, len(dev.sent))

    def test_diagnostics_never_show_the_headset_address(self):
        frame = reply(41)
        frame[4:10] = [0xA1, 0xA2, 0xA3, 0xA4, 0xA5, 0xA6]
        out, _, provider = self.poll([frame])
        self.assertEqual([41], [s.level for s in out])
        diag = "\n".join(provider.diagnostics())
        for b in ("a1", "a2", "a3", "a4", "a5", "a6"):
            self.assertNotIn(b, diag)
        self.assertIn("27 2b 00 0b xx xx xx xx xx xx 01 01 01 00 29", diag)
        self.assertIn("-> 41%", diag)

    def test_a_read_error_does_not_escape(self):
        dev = FakeDevice([])
        dev.send_feature_report = mock.Mock(side_effect=OSError("native I/O failed"))
        self.fake(dev)
        out = G.LogitechG321Provider().poll()
        self.assertEqual([(None, False)], [(s.level, s.online) for s in out])

    def test_a_receiver_without_the_collection_says_why(self):
        out, dev, provider = self.poll([], infos=[entry(iface=0, page=0x000C, usage=1)])
        self.assertEqual([], out)
        self.assertEqual([], dev.opened)
        [line] = provider.diagnostics()
        self.assertIn("present but no ff00:0212", line)
        self.assertIn("if=0 000c:0001", line)

    def test_no_receiver_means_no_status(self):
        out, _, _ = self.poll([], infos=[])
        self.assertEqual([], out)


class IsolationTests(unittest.TestCase):
    def test_a_poll_test_leaves_no_fake_receiver_behind(self):
        before = (G.hid, G.hidlist)
        for name in ("test_the_g321_is_read_with_one_feature_report",
                     "test_a_read_error_does_not_escape"):
            result = unittest.TestResult()
            PollTests(name).run(result)
            self.assertTrue(result.wasSuccessful(), result.failures + result.errors)
            self.assertEqual(before, (G.hid, G.hidlist), name)


if __name__ == "__main__":
    unittest.main()
