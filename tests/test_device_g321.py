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


class PollTests(unittest.TestCase):
    def poll(self, reports, infos=None, provider=None):
        dev = FakeDevice(reports)
        G.hid = type("HID", (), {"device": staticmethod(lambda: dev)})
        G.hidlist = type("HL", (), {"enumerate": staticmethod(
            lambda vid=0: list(infos if infos is not None else [entry()]))})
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

    def test_a_read_error_does_not_escape(self):
        dev = FakeDevice([])
        dev.send_feature_report = mock.Mock(side_effect=OSError("native I/O failed"))
        G.hid = type("HID", (), {"device": staticmethod(lambda: dev)})
        G.hidlist = type("HL", (), {"enumerate": staticmethod(lambda vid=0: [entry()])})
        out = G.LogitechG321Provider().poll()
        self.assertEqual([(None, False)], [(s.level, s.online) for s in out])

    def test_no_receiver_means_no_status(self):
        out, _, _ = self.poll([], infos=[])
        self.assertEqual([], out)


if __name__ == "__main__":
    unittest.main()
