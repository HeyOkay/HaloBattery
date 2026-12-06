"""Tests for providers/hyperx_haste.py. No hardware is needed.

Frame and reply layout: BatteryHub 1.1.2 src/drivers/hyperx.cpp (`HasteOriginal`)
and docs/hyperx_pulsefire_haste.md.
"""
import os
import sys
import types
import unittest

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))

from providers import hyperx_haste as H  # noqa: E402


class FakeDevice:
    def __init__(self, replies=()):
        self.replies = list(replies)
        self.sent = []
        self.closed = 0

    def open_path(self, path):
        self.path = path

    def write(self, data):
        self.sent.append(list(data))
        return len(data)

    def read(self, length, timeout_ms):
        return self.replies.pop(0) if self.replies else []

    def close(self):
        self.closed += 1


def reply(level=76, state=0):
    return [0x51, 0x00, 0x00, 0x03, level, state] + [0] * 59


def entry(pid=H.RECEIVER_PID, iface=H.IFACE, page=H.PAGE, usage=H.USAGE, out_len=65):
    return {"vendor_id": H.VID, "product_id": pid, "interface_number": iface,
            "usage_page": page, "usage": usage, "output_report_byte_length": out_len,
            "input_report_byte_length": out_len, "path": b"haste",
            "product_string": "HyperX Pulsefire Haste Wireless"}


class ParseTest(unittest.TestCase):
    def test_the_request_is_get_battery_on_report_zero(self):
        self.assertEqual(H.make_request()[0], 0x00)
        self.assertEqual(H.make_request()[1], 0x51)
        self.assertEqual(len(H.make_request()), 65)

    def test_the_reply_level_and_state(self):
        self.assertEqual(H.parse_reply(reply(76, 0)), (76, False))
        self.assertEqual(H.parse_reply(reply(76, 1)), (76, True))
        self.assertEqual(H.parse_reply(reply(76, 2)), (76, True))

    def test_unavailable_levels_are_not_zero_percent(self):
        self.assertEqual(H.parse_reply(reply(0, 0)), (None, False))
        self.assertEqual(H.parse_reply(reply(0xFF, 0)), (None, False))

    def test_a_foreign_reply_is_ignored(self):
        self.assertIsNone(H.parse_reply([0x50, 0, 0, 3, 50, 0] + [0] * 59))
        self.assertIsNone(H.parse_reply([]))


class PollTest(unittest.TestCase):
    def setUp(self):
        self._saved = (H.hid, H.hidlist)
        self.provider = H.HyperxHasteProvider()

    def tearDown(self):
        H.hid, H.hidlist = self._saved

    def poll(self, infos, dev):
        H.hid = types.SimpleNamespace(device=lambda: dev)
        H.hidlist = types.SimpleNamespace(enumerate=lambda vid=0: list(infos))
        return self.provider.poll()

    def test_the_receiver_is_read(self):
        dev = FakeDevice([reply(76, 0)])
        res = self.poll([entry()], dev)
        self.assertEqual([(s.key, s.name, s.level, s.charging, s.kind) for s in res],
                         [("hyperx:haste", "HyperX Pulsefire Haste Wireless", 76,
                           False, "mouse")])
        self.assertEqual(len(dev.sent[0]), 65)

    def test_the_cable_identity_is_read_too(self):
        dev = FakeDevice([reply(100, 2)])
        res = self.poll([entry(pid=H.CABLE_PID)], dev)
        self.assertEqual([(s.level, s.charging) for s in res], [(100, True)])

    def test_another_collection_or_pid_is_not_opened(self):
        for infos in ([entry(page=0xFF13, usage=0x0001)],
                      [entry(pid=0x0F98)],
                      [entry(out_len=64)]):
            with self.subTest(infos=infos):
                dev = FakeDevice()
                self.assertEqual(self.poll(infos, dev), [])
                self.assertEqual(dev.sent, [])

    def test_a_reply_without_a_level_still_shows_the_device(self):
        dev = FakeDevice([reply(0, 0)])
        res = self.poll([entry()], dev)
        self.assertEqual([(s.level, s.online, s.charging_known) for s in res],
                         [(None, True, True)])

    def test_silence_keeps_the_last_reading_offline(self):
        good = FakeDevice([reply(64, 0)])
        [first] = self.poll([entry()], good)
        self.assertEqual((first.level, first.online), (64, True))
        [late] = self.poll([entry()], FakeDevice())
        self.assertEqual((late.level, late.online), (64, False))


if __name__ == "__main__":
    unittest.main()


class TransportOrderTest(unittest.TestCase):
    """Review on #686: a silent receiver listed first must not hide the live cable."""

    def setUp(self):
        self._saved = (H.hid, H.hidlist)
        self.provider = H.HyperxHasteProvider()

    def tearDown(self):
        H.hid, H.hidlist = self._saved

    def poll(self, infos, devices):
        opened = []

        class Routed:
            def open_path(inner, path):
                opened.append(path)
                inner.dev = devices[path]
                inner.dev.open_path(path)

            def __getattr__(inner, name):
                return getattr(inner.dev, name)

        H.hid = types.SimpleNamespace(device=Routed)
        H.hidlist = types.SimpleNamespace(enumerate=lambda vid=0: list(infos))
        return self.provider.poll(), opened

    def receiver_and_cable(self):
        return [dict(entry(), path=b"rf"), dict(entry(pid=H.CABLE_PID), path=b"usb")]

    def test_a_silent_receiver_listed_first_does_not_hide_the_cable(self):
        res, opened = self.poll(self.receiver_and_cable(),
                                {b"rf": FakeDevice(), b"usb": FakeDevice([reply(93, 1)])})
        self.assertEqual([(s.key, s.level, s.charging, s.online) for s in res],
                         [("hyperx:haste", 93, True, True)])
        self.assertEqual(opened, [b"usb"])          # the cable is asked first

    def test_a_silent_cable_falls_back_to_the_receiver(self):
        res, opened = self.poll(self.receiver_and_cable(),
                                {b"rf": FakeDevice([reply(71, 0)]), b"usb": FakeDevice()})
        self.assertEqual([(s.key, s.level, s.charging) for s in res],
                         [("hyperx:haste", 71, False)])
        self.assertEqual(opened, [b"usb", b"rf"])

    def test_a_zero_report_length_is_unknown_not_short(self):
        dev = FakeDevice([reply(55, 0)])
        res, _ = self.poll([dict(entry(out_len=0), path=b"rf")], {b"rf": dev})
        self.assertEqual([s.level for s in res], [55])
