"""Tests for the Darmoshark Telink (248a) reader (#616).

The frames are the ones BatteryTray's own tests pin:
`dms_status(&h("51 06 01 00 34 34 33 D0 00 00 01 57 00"))` -> 87 % with the
mouse linked behind the receiver.
"""
import os
import sys
import unittest

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))

from providers import darmoshark_telink as D  # noqa: E402


RECEIVER = {"path": b"recv", "product_id": 0xFF30, "interface_number": 1,
            "usage_page": 0x008C, "usage": 0x0001,
            "feature_report_byte_length": 1001, "product_string": "RF Dongle"}
WIRED = {"path": b"wired", "product_id": 0xFF10, "interface_number": 1,
         "usage_page": 0x008C, "usage": 0x0001,
         "feature_report_byte_length": 1001, "product_string": "N3"}


def h(text):
    return [int(b, 16) for b in text.split()]


BOND = h("51 03 01 8A 24 10 FF 01 00 00 00 00 00 00 00 00 00 00 00 00 00")
STATUS = h("51 06 01 00 8A 24 10 FF 05 01 09 57 00 00 00 00 00 00 00 00 00")


class FakeDevice:
    """Answers report 51 with the frame belonging to the last command sent."""

    def __init__(self, frames=None, fail_size=None, echo=True):
        self.frames = frames or {}
        self.fail_size = fail_size
        self.echo = echo
        self.command = None
        self.sent = []

    def open_path(self, path):
        self.path = path

    def send_feature_report(self, data):
        self.command = data[1]
        self.sent.append(bytes(data))
        return len(data)

    def get_feature_report(self, report_id, size):
        if self.fail_size is not None and size == self.fail_size:
            raise OSError("(0x00000057) The parameter is incorrect.")
        frame = self.frames.get(self.command)
        if frame is None:
            return [report_id] + [0] * (size - 1)
        if not self.echo:
            return [report_id, 0x7F] + [0] * (size - 2)
        return list(frame)[:size] + [0] * max(0, size - len(frame))

    def close(self):
        pass


class FrameTests(unittest.TestCase):
    def test_a_status_reply_is_decoded(self):
        s = D.parse_status(STATUS)
        self.assertEqual((0x248A, 0xFF10), (s["vendor"], s["product"]))
        self.assertEqual(87, s["level"])
        self.assertEqual(1, s["mode"])
        self.assertTrue(s["linked"])
        self.assertEqual(0, s["power"])

    def test_the_charging_and_full_bytes(self):
        self.assertEqual(1, D.parse_status(h("51 06 01 00 8A 24 10 FF 05 01 01 4A 01"))["power"])
        self.assertEqual(2, D.parse_status(h("51 06 01 00 8A 24 10 FF 05 01 01 40 02"))["power"])

    def test_another_report_is_not_a_status(self):
        self.assertIsNone(D.parse_status(h("51 03 01 00 8A 24 10 FF 01")))
        self.assertIsNone(D.parse_status(h("51 06 00 00 34 34 33 D0 00 00 01 57 00")))
        self.assertIsNone(D.parse_status(h("51 06 01 00 34 34")))

    def test_bond_slots_are_read_from_byte_three(self):
        self.assertEqual([(0x248A, 0xFF10, 1)], D.parse_slots(BOND))

    def test_only_the_documented_collection_is_taken(self):
        other = dict(RECEIVER, usage_page=0x0001)
        self.assertIsNone(D.collection_of([other]))
        self.assertEqual(RECEIVER, D.collection_of([other, RECEIVER]))

    def test_a_collection_too_short_for_the_report_is_skipped(self):
        small = dict(RECEIVER, feature_report_byte_length=8)
        self.assertIsNone(D.collection_of([small]))


class PollTests(unittest.TestCase):
    def poll(self, device, infos=None):
        D.hid = type("HID", (), {"device": staticmethod(lambda: device)})
        D.hidlist = type("HL", (), {"enumerate": staticmethod(lambda vid=0: list(infos or [RECEIVER]))})
        provider = D.DarmosharkTelinkProvider()
        return provider.poll(), provider.diagnostics()

    def test_a_paired_mouse_behind_the_receiver_is_reported(self):
        out, _diag = self.poll(FakeDevice({0x03: BOND, 0x06: STATUS}))
        self.assertEqual(1, len(out))
        self.assertEqual(87, out[0].level)
        self.assertEqual("Darmoshark N3", out[0].name)
        self.assertEqual("darmoshark_telink:ff10", out[0].key)
        self.assertTrue(out[0].online)
        self.assertFalse(out[0].charging)

    def test_the_report_is_asked_for_at_its_own_length(self):
        device = FakeDevice({0x03: BOND, 0x06: STATUS})
        self.poll(device)
        self.assertTrue(all(len(s) == 21 for s in device.sent))
        self.assertEqual(0x06, device.command)

    def test_charging_sets_the_flag_and_full_sets_both(self):
        for power, charging, full in ((1, True, False), (2, True, True)):
            frame = h(f"51 06 01 00 8A 24 10 FF 05 01 09 4A 0{power}")
            out, _ = self.poll(FakeDevice({0x03: BOND, 0x06: frame}))
            self.assertEqual(charging, out[0].charging)
            self.assertEqual(full, out[0].full)

    def test_a_receiver_with_nothing_paired_reports_nothing(self):
        empty = h("51 03 01 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00")
        out, diag = self.poll(FakeDevice({0x03: empty}))
        self.assertEqual([], out)
        self.assertIn("no mouse paired", "\n".join(diag))

    def test_a_cleared_link_bit_is_no_current_reading(self):
        frame = h("51 06 01 00 8A 24 10 FF 05 01 01 57 00")   # [10] = 01: linked bit clear
        out, diag = self.poll(FakeDevice({0x03: BOND, 0x06: frame}))
        self.assertEqual([], out)
        self.assertIn("linked bit clear", "\n".join(diag))

    def test_a_sleeping_mouse_never_echoes_the_command(self):
        out, diag = self.poll(FakeDevice({0x03: BOND, 0x06: STATUS}, echo=False))
        self.assertEqual([], out)
        self.assertIn("no echo", "\n".join(diag))

    def test_an_unknown_model_is_not_named(self):
        frame = h("51 06 01 00 8A 24 99 FF 05 01 01 57 00")
        out, diag = self.poll(FakeDevice({0x03: BOND, 0x06: frame}))
        self.assertEqual([], out)
        self.assertIn("not a known model", "\n".join(diag))

    def test_a_level_above_100_is_not_a_reading(self):
        frame = h("51 06 01 00 8A 24 10 FF 05 01 01 65 00")
        out, _diag = self.poll(FakeDevice({0x03: BOND, 0x06: frame}))
        self.assertEqual([], out)

    def test_the_declared_size_is_tried_when_21_is_refused(self):
        device = FakeDevice({0x03: BOND, 0x06: STATUS}, fail_size=21)
        D.hid = type("HID", (), {"device": staticmethod(lambda: device)})
        D.hidlist = type("HL", (), {"enumerate": staticmethod(lambda vid=0: [RECEIVER])})
        provider = D.DarmosharkTelinkProvider()
        provider._bonded = lambda d: True        # the bond read is not under test here
        out = provider.poll()
        self.assertEqual(87, out[0].level)
        self.assertIn("in 21 bytes", "\n".join(provider.diagnostics()))

    def test_a_wired_mouse_needs_no_bond_check(self):
        device = FakeDevice({0x06: h("51 06 01 00 8A 24 10 FF 05 01 00 4A 00")})
        out, _diag = self.poll(device, [WIRED])
        self.assertEqual(74, out[0].level)
        self.assertEqual(0x06, device.command)          # the status was the first command sent
