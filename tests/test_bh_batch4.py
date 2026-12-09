"""Tests for the single-model batch: AKG, Alienware AW920H, AULA A7Pro, PULSE Explore."""
import os
import sys
import unittest
from unittest import mock

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))

from providers import akg as A  # noqa: E402
from providers import alienware_aw920h as W  # noqa: E402
from providers import aula_a7pro as U  # noqa: E402
from providers import pslink as P  # noqa: E402


class FakeHid:
    def __init__(self, replies=(), inputs=(), features=()):
        self.replies = list(replies)
        self.inputs = list(inputs)
        self.features = list(features)
        self.written = False

    def open_path(self, path):
        pass

    def write(self, data):
        self.written = True
        return len(data)

    def read(self, size, timeout):
        return self.replies.pop(0) if self.replies else []

    def get_input_report(self, report_id, length):
        value = self.inputs.pop(0) if self.inputs else []
        if isinstance(value, Exception):
            raise value
        return value

    def get_feature_report(self, report_id, length):
        return self.features.pop(0) if self.features else b""

    def close(self):
        pass


def run(module, provider_cls, infos, fake):
    with mock.patch.object(module.hid, "device", return_value=fake), \
            mock.patch.object(module.hidlist, "enumerate", return_value=infos):
        return provider_cls().poll()


def akg_report(level=50):
    b = bytearray(62)
    b[0], b[1], b[2] = 0x07, 9, 0x80
    b[3:12] = bytes([0x05, 0x5D, 0x05, 0x00, 0xD6, 0x0C, 0x00, 0x00, level])
    return bytes(b)


class AkgTest(unittest.TestCase):
    def test_find_level_respects_valid_window(self):
        self.assertEqual(A.find_level(akg_report(50)), 50)
        stale = bytearray(akg_report(99))
        stale[1] = 0  # valid window no longer covers the old frame
        self.assertIsNone(A.find_level(bytes(stale)))

    def test_poll(self):
        infos = [{"path": b"a", "product_id": A.PID, "interface_number": 3,
                  "usage_page": 0xFF13, "usage": 1,
                  "input_report_byte_length": 62, "output_report_byte_length": 62}]
        found = run(A, A.AkgProvider, infos, FakeHid(inputs=[akg_report(61)]))
        self.assertEqual((found[0].level, found[0].charging_known), (61, False))

    def test_read_error_is_retried_until_the_reply_arrives(self):
        infos = [{"path": b"a", "product_id": A.PID, "interface_number": 3,
                  "usage_page": 0xFF13, "usage": 1,
                  "input_report_byte_length": 62, "output_report_byte_length": 62}]
        fake = FakeHid(inputs=[OSError("not ready"), OSError("not ready"), akg_report(42)])
        found = run(A, A.AkgProvider, infos, fake)
        self.assertEqual(found[0].level, 42)

    def test_repeated_reports_are_logged_once(self):
        infos = [{"path": b"a", "product_id": A.PID, "interface_number": 3,
                  "usage_page": 0xFF13, "usage": 1,
                  "input_report_byte_length": 62, "output_report_byte_length": 62}]
        idle = bytes([0x07, 0, 0x80]) + bytes(59)
        provider = A.AkgProvider()
        with mock.patch.object(A.hid, "device", return_value=FakeHid(inputs=[idle] * 5)), \
                mock.patch.object(A.hidlist, "enumerate", return_value=infos):
            self.assertEqual(provider.poll(), [])
        self.assertEqual(sum(line.startswith("  report:") for line in provider.diagnostics()), 1)


def alienware_reply(level=95, charging=False):
    b = bytearray(62)
    b[0:4] = bytes([0x07, 0xC0, 0x0A, 0x09])
    b[4], b[5], b[6], b[7] = 0, 1, level, 1 if charging else 0
    b[8], b[9], b[10], b[11], b[12] = 0, 0x1C, 0x10, level, 0x02
    check = 0
    for value in b[3:13]:
        check ^= value
    b[13] = check
    return bytes(b)


class AlienwareTest(unittest.TestCase):
    def test_parse(self):
        self.assertEqual(W.parse_reply(alienware_reply(95)), (95, False))
        self.assertEqual(W.parse_reply(alienware_reply(80, True)), (80, True))
        bad = bytearray(alienware_reply(95))
        bad[13] ^= 0xFF
        self.assertIsNone(W.parse_reply(bytes(bad)))

    def test_poll(self):
        infos = [{"path": b"w", "product_id": W.PID, "interface_number": 5,
                  "usage_page": 0xFF13, "usage": 1,
                  "input_report_byte_length": 62, "output_report_byte_length": 62}]
        found = run(W, W.AlienwareAw920hProvider, infos,
                    FakeHid(replies=[alienware_reply(88, True)]))
        self.assertEqual((found[0].level, found[0].charging), (88, True))

    def test_silent_headset_keeps_last_reading_then_drops(self):
        infos = [{"path": b"w", "product_id": W.PID, "interface_number": 5,
                  "usage_page": 0xFF13, "usage": 1,
                  "input_report_byte_length": 62, "output_report_byte_length": 62}]
        provider = W.AlienwareAw920hProvider()
        clock = [1000.0]

        def advance(seconds):
            clock[0] += seconds

        def poll(fake):
            with mock.patch.object(W.hid, "device", return_value=fake), \
                    mock.patch.object(W.hidlist, "enumerate", return_value=infos), \
                    mock.patch.object(W.time, "monotonic", side_effect=lambda: clock[0]), \
                    mock.patch.object(W.time, "sleep", side_effect=advance):
                return provider.poll()

        fresh = poll(FakeHid(replies=[alienware_reply(70, True)]))
        self.assertFalse(fresh[0].polling_stale)
        clock[0] += 30
        held = poll(FakeHid())
        self.assertEqual((held[0].level, held[0].polling_stale), (70, True))
        self.assertEqual((held[0].charging, held[0].charging_known), (False, False))
        clock[0] += W.HOLD_S
        self.assertEqual(poll(FakeHid()), [])


class AulaTest(unittest.TestCase):
    def test_parse(self):
        self.assertEqual(U.parse_reply(bytes([0x55, 0x65, 80, 0]) + bytes(60)), (80, 0))
        self.assertIsNone(U.parse_reply(bytes([0x55, 0x65, 101, 0]) + bytes(60)))
        self.assertIsNone(U.parse_reply(bytes([0x55, 0x65, 80, 1]) + bytes(60)))

    def test_poll(self):
        infos = [{"path": b"u", "product_id": U.PID, "product_string": "AULA-A7Pro",
                  "interface_number": 0, "usage_page": 0xFF90, "usage": 1,
                  "input_report_byte_length": 64, "output_report_byte_length": 64}]
        found = run(U, U.AulaA7ProProvider, infos,
                    FakeHid(replies=[[], bytes([0x55, 0x65, 100, 0]) + bytes(60)]))
        self.assertEqual((found[0].level, found[0].charging), (100, False))
        self.assertTrue(found[0].full)
        self.assertEqual(found[0].approx, "")

    def test_cable_below_full_is_charging(self):
        infos = [{"path": b"u", "product_id": U.PID, "product_string": "AULA-A7Pro",
                  "interface_number": 0, "usage_page": 0xFF90, "usage": 1,
                  "input_report_byte_length": 64, "output_report_byte_length": 64}]
        cable = run(U, U.AulaA7ProProvider, infos,
                    FakeHid(replies=[[], bytes([0x55, 0x65, 80, 0]) + bytes(60)]))
        battery = run(U, U.AulaA7ProProvider, infos,
                      FakeHid(replies=[[], bytes([0x55, 0x65, 80, 2]) + bytes(60)]))
        self.assertTrue(cable[0].charging)
        self.assertFalse(battery[0].charging)
        self.assertFalse(cable[0].full or battery[0].full)
        full_on_battery = run(U, U.AulaA7ProProvider, infos,
                              FakeHid(replies=[[], bytes([0x55, 0x65, 100, 2]) + bytes(60)]))
        self.assertFalse(full_on_battery[0].full)

    def test_a700_is_not_claimed(self):
        infos = [{"path": b"u", "product_id": U.PID, "product_string": "AULA-A700",
                  "interface_number": 0, "usage_page": 0xFF90, "usage": 1,
                  "input_report_byte_length": 64, "output_report_byte_length": 64}]
        self.assertEqual(run(U, U.AulaA7ProProvider, infos, FakeHid()), [])


class PsLinkTest(unittest.TestCase):
    def reply(self, report_id, payload):
        b = bytearray(64)
        b[0] = report_id
        b[1:1 + len(payload)] = payload
        return bytes(b)

    def test_levels(self):
        status = bytearray(self.reply(P.STATUS_ID, b""))
        status[P.LEVELS_AT] = 0xAE
        self.assertEqual(P.parse_levels(bytes(status)), (93, 67))
        self.assertEqual(P.nibble_to_percent(15), 100)
        self.assertEqual(P.ascii_name(self.reply(P.NAME_ID, b"PULSE Explore")), "PULSE Explore")
        # bytes after the terminator are leftovers, not part of the name
        self.assertEqual(P.ascii_name(self.reply(P.NAME_ID, b"PULSE Explore\x00xyz")),
                         "PULSE Explore")

    def test_poll(self):
        infos = [{"path": b"p", "product_id": P.PID, "interface_number": 3,
                  "usage_page": 0xFF01, "usage": 0x20, "feature_report_byte_length": 64}]
        status = bytearray(self.reply(P.STATUS_ID, b""))
        status[P.LEVELS_AT] = 0xAE
        fake = FakeHid(features=[self.reply(P.LINK_ID, b"\x01"),
                                 self.reply(P.NAME_ID, b"PULSE Explore"),
                                 bytes(status)])
        found = run(P, P.PsLinkProvider, infos, fake)
        self.assertEqual((found[0].level, found[0].charging_known), (67, False))
        self.assertEqual(found[0].approx, "")

    def test_poll_name_with_trailing_bytes(self):
        infos = [{"path": b"p", "product_id": P.PID, "interface_number": 3,
                  "usage_page": 0xFF01, "usage": 0x20, "feature_report_byte_length": 64}]
        status = bytearray(self.reply(P.STATUS_ID, b""))
        status[P.LEVELS_AT] = 0xFF
        fake = FakeHid(features=[self.reply(P.LINK_ID, b"\x01"),
                                 self.reply(P.NAME_ID, b"PULSE Explore\x00\x01Q7"),
                                 bytes(status)])
        found = run(P, P.PsLinkProvider, infos, fake)
        self.assertEqual(found[0].level, 100)

    def test_elite_level_is_bounded(self):
        for raw, level in [(0, 0), (9, 60), (15, 100), (16, None), (255, None)]:
            with self.subTest(raw=raw):
                self.assertEqual(P.parse_elite_level(bytes([P.LINK_ID, 1, 0, raw])), level)
        for invalid in [b"", b"\x82", b"\x82\x01\x00", b"\x82\x00\x00\x0f",
                        b"\x81\x01\x00\x0f", b"\x82\x02\x00\x0f"]:
            self.assertIsNone(P.parse_elite_level(invalid))

    def test_elite_does_not_need_earbud_report(self):
        infos = [{"path": b"p", "product_id": P.PID, "interface_number": 3,
                  "usage_page": 0xFF01, "usage": 0x20, "feature_report_byte_length": 64}]
        fake = FakeHid(features=[self.reply(P.LINK_ID, b"\x01\x00\x0f"),
                                 self.reply(P.NAME_ID, b"PULSE Elite")])
        found = run(P, P.PsLinkProvider, infos, fake)
        self.assertEqual((found[0].key, found[0].level, found[0].charging_known),
                         (P.ELITE_KEY, 100, False))
        self.assertFalse(fake.written)

    def test_elite_keeps_its_identity_on_disconnect(self):
        infos = [{"path": b"p", "product_id": P.PID, "interface_number": 3,
                  "usage_page": 0xFF01, "usage": 0x20, "feature_report_byte_length": 64}]
        fake = FakeHid(features=[self.reply(P.LINK_ID, b"\x01\x00\x09"),
                                 self.reply(P.NAME_ID, b"PULSE Elite"),
                                 self.reply(P.LINK_ID, b"\x00")])
        provider = P.PsLinkProvider()
        with mock.patch.object(P.hid, "device", return_value=fake), \
                mock.patch.object(P.hidlist, "enumerate", return_value=infos):
            online, = provider.poll()
            offline, = provider.poll()
            self.assertEqual(provider.poll(), [])
        self.assertEqual((online.key, online.level), (P.ELITE_KEY, 60))
        self.assertEqual((offline.key, offline.level, offline.online, offline.charging_known),
                         (P.ELITE_KEY, None, False, False))

    def test_earbuds_off_is_offline(self):
        infos = [{"path": b"p", "product_id": P.PID, "interface_number": 3,
                  "usage_page": 0xFF01, "usage": 0x20, "feature_report_byte_length": 64}]
        found = run(P, P.PsLinkProvider, infos,
                    FakeHid(features=[self.reply(P.LINK_ID, b"\x00")]))
        self.assertEqual((found[0].level, found[0].online), (None, False))


if __name__ == "__main__":
    unittest.main()
