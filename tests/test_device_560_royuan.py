"""Tests for providers/royuan.py: the ROYUAN 2.4 GHz receiver (3151:4011).

No hardware. The frames follow dniminenn/sharkfin's PROTOCOL.md, whose status
reply was read on a 3151:4011 receiver with a paired keyboard:
`01 60 00 00 01 01 01 00 00 ...` - battery 0x60 = 96, keyboard online (byte 3
is 0), device type 1.

Run from the repository root:

    python -m unittest discover -s tests
"""
import os
import sys
import types
import unittest

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))

from providers import royuan as R  # noqa: E402


def payload(level=96, online=True, kind=1):
    p = bytearray(R.LENGTH)
    p[0] = 1
    p[1] = level
    p[3] = 0 if online else 1
    p[5] = 1
    p[6] = kind
    return p


def status(level=96, online=True, kind=1):
    """What hidapi returns: the report id, then the 64 payload bytes."""
    return [R.REPORT_ID] + list(payload(level, online, kind))


class FakeDevice:
    def __init__(self, replies=(), send_error=None, open_error=None):
        self.replies = list(replies)
        self.sent = []
        self.opened = []
        self.closed = 0
        self.send_error = send_error
        self.open_error = open_error

    def open_path(self, path):
        self.opened.append(path)
        if self.open_error is not None:
            raise self.open_error

    def send_feature_report(self, data):
        if self.send_error is not None:
            raise self.send_error
        self.sent.append(list(data))
        return len(data)

    def get_feature_report(self, report_id, length):
        return self.replies.pop(0) if self.replies else []

    def close(self):
        self.closed += 1


def entry(pid=R.PID, page=0xFFFF, usage=0x0002, iface=2, path=b"royuan"):
    return {"vendor_id": R.VID, "product_id": pid, "usage_page": page, "usage": usage,
            "interface_number": iface, "path": path,
            "product_string": "2.4G Wireless Keyboard"}


class ParseTests(unittest.TestCase):
    def test_the_captured_status_frame_reads(self):
        self.assertEqual((96, True), R.parse_status(status(96)))

    def test_the_payload_without_a_report_id_reads(self):
        self.assertEqual((88, True), R.parse_status(list(payload(88))))

    def test_offline_is_reported_as_such(self):
        self.assertEqual((96, False), R.parse_status(status(96, online=False)))

    def test_the_kind_must_carry_a_keyboard(self):
        self.assertIsNone(R.parse_status(status(kind=2)))
        self.assertIsNotNone(R.parse_status(status(kind=3)))

    def test_zero_and_out_of_range_levels_are_not_levels(self):
        self.assertIsNone(R.parse_status(status(level=0)))
        self.assertIsNone(R.parse_status(status(level=101)))
        self.assertIsNone(R.parse_status(status(level=255)))
        self.assertIsNone(R.parse_status([]))
        self.assertIsNone(R.parse_status([R.REPORT_ID] + [0] * 12))     # short

    def test_the_request_is_the_documented_frame(self):
        req = R.status_request()
        self.assertEqual(R.REPORT_LEN, len(req))
        self.assertEqual([R.REPORT_ID, R.STATUS_CMD], req[:2])
        self.assertEqual(0x08, req[1 + R.CHECKSUM_INDEX])              # 0xFF - 0xF7
        self.assertEqual(0, any(req[2:8]))
        self.assertEqual(0, any(req[9:]))


class PollTests(unittest.TestCase):
    def setUp(self):
        self._saved = (R.hid, R.hidlist, R.time)
        self.now = [1000.0]
        R.time = types.SimpleNamespace(time=lambda: self.now[0], sleep=lambda s: None)
        self.dev = FakeDevice()
        self.provider = R.RoyuanProvider()

    def tearDown(self):
        R.hid, R.hidlist, R.time = self._saved

    def poll(self, infos, dev=None):
        dev = dev or self.dev
        R.hid = types.SimpleNamespace(device=lambda: dev)
        R.hidlist = types.SimpleNamespace(enumerate=lambda vid=0: list(infos))
        return self.provider.poll()

    def test_the_keyboard_is_read_from_the_receiver_status(self):
        dev = FakeDevice([status(96)])
        out = self.poll([entry()], dev)
        self.assertEqual([(s.key, s.name, s.level, s.charging, s.online,
                           s.charging_known, s.kind, s.source) for s in out],
                         [("royuan:4011", "ROYUAN 2.4G keyboard", 96, False, True,
                           False, "keyboard", "royuan")])
        self.assertEqual([R.status_request()], dev.sent)
        self.assertEqual([b"royuan"], dev.opened)
        self.assertIn("-> 96%", "\n".join(self.provider.diagnostics()))

    def test_the_5038_receiver_is_read_with_the_same_request(self):
        dev = FakeDevice([status(80)])
        out = self.poll([entry(pid=0x5038)], dev)
        self.assertEqual([(s.name, s.level, s.online, s.kind) for s in out],
                         [("Epomaker 2.4G keyboard", 80, True, "keyboard")])
        self.assertEqual([R.status_request()], dev.sent)
        self.assertIn("pid=5038", "\n".join(self.provider.diagnostics()))

    def test_both_receivers_are_read_with_their_own_keys(self):
        dev = FakeDevice([status(80), status(60)])
        out = self.poll([entry(pid=0x5038, path=b"a"), entry(path=b"b")], dev)
        # the 4011 receiver is read first, then 5038, whatever the enumeration order
        self.assertEqual([("royuan:4011", 80), ("royuan:5038", 60)],
                         [(s.key, s.level) for s in out])

    def test_the_4015_cable_does_not_mark_the_5038_keyboard_as_charging(self):
        dev = FakeDevice([status(80)])
        out = self.poll([entry(pid=R.CABLE_PID, path=b"cable"),
                         entry(pid=0x5038, path=b"a")], dev)
        by_key = {s.key: s for s in out}
        self.assertEqual((80, False, False), (by_key["royuan:5038"].level,
                                              by_key["royuan:5038"].charging,
                                              by_key["royuan:5038"].charging_known))
        self.assertTrue(by_key["royuan:4011"].charging)       # the TH80 on its cable

    def test_the_5030_cable_marks_the_5038_keyboard_as_charging_not_the_4011(self):
        dev = FakeDevice([status(80), status(60)])
        out = self.poll([entry(pid=0x5030, path=b"cable"),
                         entry(pid=0x5038, path=b"a"), entry(path=b"b")], dev)
        by_key = {s.key: s for s in out}
        self.assertEqual((True, True), (by_key["royuan:5038"].charging,
                                        by_key["royuan:5038"].charging_known))
        self.assertEqual((False, False), (by_key["royuan:4011"].charging,
                                          by_key["royuan:4011"].charging_known))

    def test_the_5038_level_is_not_shown_while_it_charges_on_its_cable(self):
        dev = FakeDevice([status(63)])
        out = self.poll([entry(pid=0x5030, path=b"cable"), entry(pid=0x5038, path=b"a")], dev)
        self.assertEqual([("royuan:5038", None, True, True)],
                         [(s.key, s.level, s.online, s.charging) for s in out])
        self.assertEqual("state.charging_level_unknown", out[0].ui_message)
        self.assertIn("charging", out[0].approx)

    def test_the_cable_state_renders_as_charging_not_as_a_lost_link(self):
        sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
        from test_hide_rename import hb
        out = self.poll([entry(pid=0x5030, path=b"cable"), entry(pid=0x5038, path=b"a")],
                        FakeDevice([status(63)]))
        self.assertIn("charging", hb.device_state(out[0], language="en"))
        for language in ("en", "uk"):
            self.assertNotEqual(hb.i18n.translate("state.no_link", language=language),
                                hb.device_state(out[0], language=language))
        self.assertEqual(hb.i18n.translate("state.charging_level_unknown", language="uk"),
                         hb.device_state(out[0], language="uk"))

    def test_a_charging_reading_is_never_the_5038_fallback_level(self):
        self.poll([entry(pid=0x5038, path=b"a")], FakeDevice([status(45)]))
        cable = [entry(pid=0x5030, path=b"cable"), entry(pid=0x5038, path=b"a")]
        self.poll(cable, FakeDevice([status(63)]))                 # inflated while charging
        out = self.poll(cable, FakeDevice([]))                     # then a poll with no answer
        self.assertEqual([("royuan:5038", 45, True)],
                         [(s.key, s.level, s.charging) for s in out])
        out = self.poll([entry(pid=0x5038, path=b"a")], FakeDevice([]))   # cable removed, asleep
        self.assertEqual([("royuan:5038", 45, False)],
                         [(s.key, s.level, s.online) for s in out])

    def test_the_4011_level_is_still_shown_on_its_cable(self):
        out = self.poll([entry(pid=R.CABLE_PID, path=b"cable"), entry()],
                        FakeDevice([status(88)]))
        self.assertEqual([("royuan:4011", 88, True)],
                         [(s.key, s.level, s.charging) for s in out])

    def test_a_5030_cable_without_its_receiver_shows_nothing(self):
        self.assertEqual([], self.poll([entry(pid=0x5030, path=b"cable")], FakeDevice([])))

    def test_a_5030_cable_keeps_the_recent_level_when_the_receiver_is_unplugged(self):
        self.poll([entry(pid=0x5038, path=b"a")], FakeDevice([status(80)]))
        out = self.poll([entry(pid=0x5030, path=b"cable")], FakeDevice([]))
        self.assertEqual([("royuan:5038", 80, True, True)],
                         [(s.key, s.level, s.online, s.charging) for s in out])

    def test_a_silent_5038_does_not_show_the_4011_keyboards_level(self):
        self.poll([entry()], FakeDevice([status(96)]))
        out = self.poll([entry(pid=0x5038, path=b"a")], FakeDevice([]))
        self.assertEqual([("royuan:5038", None, False)],
                         [(s.key, s.level, s.online) for s in out])

    def test_the_interface_two_collection_is_tried_first(self):
        first = entry(iface=1, path=b"first")
        second = entry(iface=2, path=b"second")
        dev = FakeDevice([status(77)])
        out = self.poll([first, second], dev)
        self.assertEqual(77, out[0].level)
        self.assertEqual([b"second"], dev.opened)

    def test_another_collection_is_not_written(self):
        dev = FakeDevice([status(96)])
        self.assertEqual([], self.poll([entry(page=0xFFFF, usage=0x0001)], dev))
        self.assertEqual([], dev.sent)
        self.assertEqual(0, dev.closed)

    def test_another_product_is_ignored(self):
        self.assertEqual([], self.poll([entry(pid=0x4012)], FakeDevice([status(96)])))

    def test_the_cable_keyboard_marks_the_receiver_as_charging(self):
        # #560: with a USB-C data cable in, the keyboard itself appears as
        # 3151:4015 and the receiver reports it offline with its last level.
        dev = FakeDevice([status(81, online=False)])
        out = self.poll([entry(pid=R.CABLE_PID, path=b"cable"), entry()], dev)
        self.assertEqual(1, len(out))
        s = out[0]
        self.assertEqual((81, True, True, True, "keyboard"),
                         (s.level, s.charging, s.online, s.charging_known, s.kind))
        self.assertEqual([b"royuan"], dev.opened)     # the cable entry is not opened
        self.assertIn("cable keyboard 4015 is present", "\n".join(self.provider.diagnostics()))

    def test_an_offline_keyboard_keeps_the_last_level_greyed(self):
        self.poll([entry()], FakeDevice([status(88)]))
        self.now[0] += 60
        out = self.poll([entry()], FakeDevice([status(88, online=False)]))
        self.assertEqual([(s.level, s.online) for s in out], [(88, False)])
        self.assertIn("keyboard offline", "\n".join(self.provider.diagnostics()))

    def test_the_greyed_level_expires(self):
        self.poll([entry()], FakeDevice([status(88)]))
        self.now[0] += R.ASLEEP_KEEP + 1
        out = self.poll([entry()], FakeDevice())
        self.assertEqual([(s.level, s.online) for s in out], [(None, False)])

    def test_a_silent_receiver_is_offline_without_a_level(self):
        out = self.poll([entry()], FakeDevice())
        self.assertEqual([(s.level, s.online) for s in out], [(None, False)])
        self.assertIn("no 0xF7 answer", "\n".join(self.provider.diagnostics()))

    def test_a_send_error_does_not_raise(self):
        dev = FakeDevice(send_error=OSError("busy"))
        out = self.poll([entry()], dev)
        self.assertEqual([(s.level, s.online) for s in out], [(None, False)])
        self.assertIn("send: busy", "\n".join(self.provider.diagnostics()))

    def test_an_open_error_does_not_raise(self):
        dev = FakeDevice(open_error=OSError("busy"))
        out = self.poll([entry()], dev)
        self.assertEqual([(s.level, s.online) for s in out], [(None, False)])
        self.assertIn("open: busy", "\n".join(self.provider.diagnostics()))


if __name__ == "__main__":  # pragma: no cover
    unittest.main()
