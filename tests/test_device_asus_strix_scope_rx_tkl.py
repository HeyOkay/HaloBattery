"""Tests for the ROG Strix Scope RX TKL Wireless on its own dongle (providers/asus.py).
No hardware is needed.

Independent wire fixtures, from G-Helper app/Peripherals/Keyboard/AsusKeyboard.cs
(ReadBattery: request 00 12 01 in 65 bytes; ParseBattery: level at byte 6, charging
at byte 9, counted with report id 0) and Models/StrixScopeRX.cs (0B05:1A07). The
collections are the ones a reporter's Halo Battery 1.18.0 diagnostics listed for
"ROG STRIX SCOPE RX TKL WIRELESS DELUXE".

Run from the repository root:

    python -m unittest discover -s tests
"""
import os
import sys
import types
import unittest

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))

from providers import asus as A  # noqa: E402

PID = 0x1A07
NAME = "ROG Strix Scope RX TKL Wireless"
PRODUCT = "ROG STRIX SCOPE RX TKL WIRELESS DELUXE"
REQUEST = [0x00, 0x12, 0x01]


def reply(level, charging=0, report_id=False):
    # without report id 0: 12 01 .. .. .. <level> .. .. <charging>
    r = [0x12, 0x01, 0x00, 0x00, 0x00, level, 0x05, 0x00, charging] + [0] * 55
    return ([0x00] + r) if report_id else r


def entries():
    # the dongle's collections in the reporter's diagnostics
    def e(iface, page, usage, path):
        return {"product_id": PID, "interface_number": iface, "usage_page": page,
                "usage": usage, "path": path, "product_string": PRODUCT}
    return [e(0, 0x0001, 0x0006, b"if0-kbd"), e(1, 0xFF00, 0x0001, b"if1-ff00"),
            e(2, 0x000C, 0x0001, b"if2-consumer"), e(2, 0x0001, 0x0080, b"if2-system"),
            e(2, 0xFFC0, 0x0001, b"if2-ffc0"), e(3, 0x0001, 0x0006, b"if3-kbd")]


class FakeKeyboard:
    """mode: "answer", "error" (ff aa), "asleep" (12 01 with ff aa at the level),
    "zeros", "silent", "short" (a short 12 01 report first), "gone" (read raises)."""

    def __init__(self, level=64, charging=0, mode="answer", report_id=False):
        self.level, self.charging, self.mode, self.report_id = level, charging, mode, report_id
        self.writes = []
        self.queue = [[0x70, 0x01, 0x02]]          # a stale event report, to be drained
        self.opened = 0

    def on_write(self, data):
        self.writes.append(list(data))
        if list(data[:3]) != REQUEST:
            return
        if self.mode == "answer":
            self.queue.append(reply(self.level, self.charging, self.report_id))
        elif self.mode == "short":
            self.queue += [[0x12, 0x01, 0x00, 0x04], reply(self.level, self.charging)]
        elif self.mode == "error":
            self.queue.append([0xFF, 0xAA] + [0] * 62)
        elif self.mode == "asleep":
            self.queue.append([0x12, 0x01, 0, 0, 0, 0xFF, 0xAA] + [0] * 57)
        elif self.mode == "zeros":
            self.queue.append([0] * 64)

    def on_read(self):
        if self.mode == "gone" and self.writes:
            raise OSError("device disconnected")
        return self.queue.pop(0) if self.queue else []


class FakeBus:
    def __init__(self, devices):
        self.devices = devices

    def device_class(self):
        bus = self

        class FakeDevice:
            def open_path(self, path):
                self.k = bus.devices[path]
                self.k.opened += 1

            def set_nonblocking(self, on):
                pass

            def write(self, data):
                self.k.on_write(data)
                return len(data)

            def read(self, n, timeout=None):
                return self.k.on_read()

            def close(self):
                pass

        return FakeDevice


class PollTest(unittest.TestCase):
    def setUp(self):
        self._saved = (A.hid, A.hidlist)

    def tearDown(self):
        A.hid, A.hidlist = self._saved

    def poll(self, devices, ents=None):
        A.hid = types.SimpleNamespace(device=FakeBus(devices).device_class())
        A.hidlist = types.SimpleNamespace(
            enumerate=lambda vid=0: list(entries() if ents is None else ents))
        return A.AsusProvider().poll()

    def all_paths(self, **kw):
        return {e["path"]: FakeKeyboard(**kw) for e in entries()}

    def test_level_and_charging(self):
        for charging in (0, 1):
            kb = FakeKeyboard(level=64, charging=charging)
            res = self.poll({b"if1-ff00": kb})
            self.assertEqual([(r.key, r.name, r.level, r.charging, r.kind, r.source) for r in res],
                             [("asus:rog-strix-scope-rx-tkl-wireless", NAME, 64, bool(charging),
                               "keyboard", "asus")])

    def test_the_request_is_the_g_helper_power_query(self):
        kb = FakeKeyboard()
        self.poll({b"if1-ff00": kb})
        self.assertEqual(len(kb.writes), 1)
        self.assertEqual(len(kb.writes[0]), 65)
        self.assertEqual(kb.writes[0][:3], REQUEST)
        self.assertEqual(set(kb.writes[0][3:]), {0})

    def test_only_the_vendor_collection_is_opened(self):
        devices = self.all_paths()
        self.poll(devices)
        self.assertEqual({p: k.opened for p, k in devices.items() if k.opened}, {b"if1-ff00": 1})

    def test_report_id_in_front(self):
        res = self.poll({b"if1-ff00": FakeKeyboard(level=100, report_id=True)})
        self.assertEqual([r.level for r in res], [100])

    def test_short_report_is_skipped(self):
        res = self.poll({b"if1-ff00": FakeKeyboard(level=42, mode="short")})
        self.assertEqual([r.level for r in res], [42])

    def test_no_reading_gives_no_icon(self):
        for mode in ("error", "asleep", "zeros", "silent", "gone"):
            kb = FakeKeyboard(mode=mode)
            self.assertEqual(self.poll({b"if1-ff00": kb}), [], mode)
            self.assertLessEqual(len(kb.writes), A.WRITE_ATTEMPTS, mode)

    def test_zero_and_out_of_range(self):
        for charging in (0, 1):
            with self.subTest(charging=charging):
                [reading] = self.poll({b"if1-ff00": FakeKeyboard(level=0, charging=charging)})
                self.assertEqual((0, bool(charging)), (reading.level, reading.charging))
        self.assertEqual(self.poll({b"if1-ff00": FakeKeyboard(level=101)}), [])

    def test_cable_id_is_not_opened(self):
        ents = [dict(e, product_id=0x1A05) for e in entries()]
        devices = self.all_paths()
        self.assertEqual(self.poll(devices, ents), [])
        self.assertEqual(sum(k.opened for k in devices.values()), 0)


class ParseTest(unittest.TestCase):
    def test_the_reporters_keyboard(self):
        # #693: --probe on a Deluxe, `12 01 00 00 00 47 04 01 00 0a 47 81` -> 71 %, not charging
        r = [0x12, 0x01, 0x00, 0x00, 0x00, 0x47, 0x04, 0x01, 0x00, 0x0A, 0x47, 0x81] + [0] * 52
        self.assertEqual(A.parse_direct_keyboard(r), (71, False, ""))

    def test_the_reporters_keyboard_charging(self):
        # #693: on a wall charger through its cable, still on the dongle:
        # `12 01 00 00 00 44 04 01 01 0a 44 61` -> 68 %, charging
        r = [0x12, 0x01, 0x00, 0x00, 0x00, 0x44, 0x04, 0x01, 0x01, 0x0A, 0x44, 0x61] + [0] * 52
        self.assertEqual(A.parse_direct_keyboard(r), (68, True, ""))

    def test_charging_only_when_the_byte_is_1(self):
        # G-Helper reads charging as response[9] == 1 (byte 8 here, without report id 0)
        self.assertEqual(A.parse_direct_keyboard(reply(77, 2)), (77, False, ""))

    def test_parse(self):
        self.assertEqual(A.parse_direct_keyboard(reply(77, 1)), (77, True, ""))
        self.assertEqual(A.parse_direct_keyboard(reply(77, report_id=True)), (77, False, ""))

    def test_garbage(self):
        for r in ([], [0x12], [0x12, 0x01, 0, 0, 0, 50], [0x12, 0x07] + [50] * 20,
                  [0xFF, 0xAA] + [0] * 20, [0x00] * 64):
            self.assertIsNone(A.parse_direct_keyboard(r), r)


if __name__ == "__main__":
    unittest.main()
