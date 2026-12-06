"""Tests for the Darmoshark Telink (248a) reader (#616).

The frames are the ones BatteryTray's own tests pin:
`dms_status(&h("51 06 01 00 34 34 33 D0 00 00 01 57 00"))` -> 87 % with the
mouse linked behind the receiver.

The two module-level fakes are installed with `mock.patch.object` for the length
of each test, so a later test that uses the registered provider cannot inherit a
fake device (review on #682).
"""
import os
import sys
import unittest
from unittest import mock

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
BOND_EMPTY = h("51 03 01 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00")
STATUS = h("51 06 01 00 8A 24 10 FF 05 01 09 57 00 00 00 00 00 00 00 00 00")


class FakeDevice:
    """Answers report 51 per path: `frames[path][command]`, falling back to `default`."""

    def __init__(self, frames, default=None, echo=True, fail_size=None):
        self.frames = frames
        self.default = default or {}
        self.echo = echo               # False: a sleeping mouse, which never echoes
        self.fail_size = fail_size     # a read at this size raises, as Windows does
        self.path = None
        self.command = None
        self.sent = []
        self.asked = []                # (path, command), in order

    def open_path(self, path):
        self.path = path

    def send_feature_report(self, data):
        self.command = data[1]
        self.sent.append(bytes(data))
        self.asked.append((self.path, data[1]))
        return len(data)

    def get_feature_report(self, report_id, size):
        if self.fail_size is not None and size == self.fail_size:
            raise OSError("(0x00000057) The parameter is incorrect.")
        by_path = self.frames.get(self.path, {})
        frame = by_path.get(self.command, self.default.get(self.command))
        if frame is None:
            return [report_id] + [0] * (size - 1)
        if not self.echo:
            return [report_id, 0x7F] + [0] * (size - 2)
        return (list(frame) + [0] * size)[:size]

    def close(self):
        pass


class PollTests(unittest.TestCase):
    def poll(self, device, infos=None):
        hid = mock.patch.object(D, "hid", type("HID", (), {"device": staticmethod(lambda: device)}))
        enum = mock.patch.object(D, "hidlist", type(
            "HL", (), {"enumerate": staticmethod(lambda vid=0: list(infos or [RECEIVER]))}))
        with hid, enum:
            provider = D.DarmosharkTelinkProvider()
            return provider.poll(), provider.diagnostics()

    def test_a_paired_mouse_behind_the_receiver_is_reported(self):
        out, _diag = self.poll(FakeDevice({b"recv": {0x03: BOND, 0x06: STATUS}}))
        self.assertEqual(1, len(out))
        self.assertEqual(87, out[0].level)
        self.assertEqual("Darmoshark N3", out[0].name)
        self.assertEqual("darmoshark_telink:ff10", out[0].key)
        self.assertTrue(out[0].online)
        self.assertFalse(out[0].charging)

    def test_the_report_is_asked_for_at_its_own_length(self):
        device = FakeDevice({b"recv": {0x03: BOND, 0x06: STATUS}})
        self.poll(device)
        self.assertTrue(all(len(s) == 21 for s in device.sent))
        self.assertEqual(0x06, device.command)

    def test_charging_sets_the_flag_and_full_sets_both(self):
        for power, charging, full in ((1, True, False), (2, True, True)):
            frame = h(f"51 06 01 00 8A 24 10 FF 05 01 09 4A 0{power}")
            out, _ = self.poll(FakeDevice({b"recv": {0x03: BOND, 0x06: frame}}))
            self.assertEqual(charging, out[0].charging)
            self.assertEqual(full, out[0].full)

    def test_a_receiver_with_nothing_paired_reports_nothing(self):
        out, diag = self.poll(FakeDevice({b"recv": {0x03: BOND_EMPTY}}))
        self.assertEqual([], out)
        self.assertIn("no mouse paired", "\n".join(diag))

    def test_a_cleared_link_bit_is_no_current_reading(self):
        frame = h("51 06 01 00 8A 24 10 FF 05 01 01 57 00")   # [10] = 01: linked bit clear
        out, diag = self.poll(FakeDevice({b"recv": {0x03: BOND, 0x06: frame}}))
        self.assertEqual([], out)
        self.assertIn("linked bit clear", "\n".join(diag))

    def test_a_sleeping_mouse_never_echoes_the_command(self):
        device = FakeDevice({b"recv": {0x03: BOND, 0x06: STATUS}}, echo=False)
        out, diag = self.poll(device)
        self.assertEqual([], out)
        self.assertIn("no echo", "\n".join(diag))

    def test_an_unknown_model_is_not_named(self):
        frame = h("51 06 01 00 8A 24 99 FF 05 01 09 57 00")
        out, diag = self.poll(FakeDevice({b"recv": {0x03: BOND, 0x06: frame}}))
        self.assertEqual([], out)
        self.assertIn("not a known model", "\n".join(diag))

    def test_a_level_above_100_is_not_a_reading(self):
        frame = h("51 06 01 00 8A 24 10 FF 05 01 09 65 00")
        out, _diag = self.poll(FakeDevice({b"recv": {0x03: BOND, 0x06: frame}}))
        self.assertEqual([], out)

    def test_the_declared_size_is_tried_when_21_is_refused(self):
        device = FakeDevice({b"recv": {0x03: BOND, 0x06: STATUS}}, fail_size=21)
        hid = mock.patch.object(D, "hid", type("HID", (), {"device": staticmethod(lambda: device)}))
        enum = mock.patch.object(D, "hidlist", type(
            "HL", (), {"enumerate": staticmethod(lambda vid=0: [RECEIVER])}))
        with hid, enum:
            provider = D.DarmosharkTelinkProvider()
            provider._bonded = lambda d: True        # the bond read is not under test here
            out = provider.poll()
        self.assertEqual(87, out[0].level)
        self.assertIn("in 21 bytes", "\n".join(provider.diagnostics()))

    def test_a_wired_mouse_needs_no_bond_check(self):
        device = FakeDevice({b"wired": {0x06: h("51 06 01 00 8A 24 10 FF 05 01 00 4A 00")}})
        out, _diag = self.poll(device, [WIRED])
        self.assertEqual(74, out[0].level)
        self.assertEqual(0x06, device.command)          # the status was the first command sent

    # --- review on #682: a dongle left plugged in must not hide the mouse on its cable

    def test_the_mouse_on_its_cable_is_read_while_an_unlinked_dongle_is_plugged_in(self):
        device = FakeDevice({b"recv": {0x03: BOND_EMPTY},
                             b"wired": {0x06: h("51 06 01 00 8A 24 10 FF 05 01 00 4A 00")}})
        out, diag = self.poll(device, [RECEIVER, WIRED])
        self.assertEqual([("Darmoshark N3", 74)], [(d.name, d.level) for d in out])
        self.assertIn("no mouse paired to this receiver", "\n".join(diag))

    def test_both_transports_reporting_give_one_reading(self):
        device = FakeDevice({b"recv": {0x03: BOND, 0x06: STATUS},
                             b"wired": {0x06: h("51 06 01 00 8A 24 10 FF 05 01 00 4A 00")}})
        out, diag = self.poll(device, [RECEIVER, WIRED])
        self.assertEqual(1, len(out))
        self.assertEqual(74, out[0].level)          # the body on its cable is read first
        self.assertIn("already read on the other transport", "\n".join(diag))

    def test_a_silent_first_collection_does_not_stop_the_second(self):
        # review on #684: the wired collection gives no status reply at all, so only the
        # live receiver can supply the level - and its status query must have been sent
        device = FakeDevice({b"recv": {0x03: BOND, 0x06: STATUS}, b"wired": {}})
        out, _diag = self.poll(device, [WIRED, RECEIVER])   # wired first, and silent
        self.assertEqual([("Darmoshark N3", 87)], [(d.name, d.level) for d in out])
        self.assertIn((b"wired", 0x06), device.asked)       # the cable was tried first
        self.assertIn((b"recv", 0x06), device.asked)        # then the receiver was asked


class CollectionTests(unittest.TestCase):
    def test_every_matching_collection_is_returned_wired_first(self):
        self.assertEqual([WIRED, RECEIVER], D.collections_of([RECEIVER, WIRED]))

    def test_only_the_documented_collection_is_taken(self):
        other = dict(RECEIVER, usage_page=0x0001)
        self.assertEqual([RECEIVER], D.collections_of([other, RECEIVER]))

    def test_a_collection_too_short_for_the_report_is_skipped(self):
        small = dict(RECEIVER, feature_report_byte_length=8)
        self.assertEqual([], D.collections_of([small]))

    def test_nothing_matching_gives_an_empty_list(self):
        self.assertEqual([], D.collections_of([dict(RECEIVER, product_id=0x1234)]))
