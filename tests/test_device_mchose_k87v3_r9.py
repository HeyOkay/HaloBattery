"""The K87 V3 keyboard receiver (3837:1015) and the R9 headset (3837:6013), #618.

Both captures below are raw HID reads from the reporter's hardware, written down
literally: they are not built with the production request or checksum helper.
"""
from types import SimpleNamespace
import unittest
from unittest.mock import Mock, call, patch

from providers import mchose as M


# K87 V3 receiver on ff80:0001, answering the 0900 device-info read:
# 85 %, discharging, 0x14 in the length byte.
K87_CAPTURE = bytes.fromhex(
    "4d 01 01 14 00 09 00 00 37 38 23 20 03 02 00 00 00 10 02 00 55 00 0c e4 00 d5 6a 6c 6d")
# R9 headset on ff07:0222, answering the AA readBattery frame:
# awake, 44 %, bit 7 clear (on battery).
R9_CAPTURE = bytes.fromhex("55 aa 01 01 03 00 01 0b 01 2c 25")


def descriptor(pid, path, interface, page, usage, product="MCHOSE test device"):
    return dict(vendor_id=0x3837, product_id=pid, path=path,
                interface_number=interface, usage_page=page, usage=usage,
                product_string=product)


def k87(path=b"k87", product="MCHOSE K87 V3 2.4G"):
    return descriptor(0x1015, path, 2, 0xFF80, 0x0001, product)


def r9(path=b"r9", product="MCHOSE R9"):
    return descriptor(0x6013, path, 3, 0xFF07, 0x0222, product)


P_K87 = "MCHOSE K87 V3 2.4G"
P_R9 = "MCHOSE R9"


def k87_frame(level=85, charge=0):
    frame = bytearray(K87_CAPTURE)
    frame[19], frame[20] = charge, level
    frame[28] = 0
    for byte in frame[2:28]:
        frame[28] ^= byte
    return bytes(frame)


def r9_frame(payload0=0x01, percent=0x2C):
    frame = bytearray(R9_CAPTURE)
    frame[8], frame[9] = payload0, percent
    checksum = frame[3] ^ frame[4] ^ frame[5] ^ frame[6] ^ frame[7] ^ frame[8] ^ frame[9]
    frame[10] = checksum
    return bytes(frame)


class K87ParseTests(unittest.TestCase):
    def test_literal_capture_and_zero_padded_windows_buffer(self):
        self.assertEqual(M.parse_mc_info(K87_CAPTURE), (85, False))
        self.assertEqual(M.parse_mc_info(K87_CAPTURE + bytes(64 - len(K87_CAPTURE))), (85, False))

    def test_the_k87_trailer_after_the_checksum_is_accepted(self):
        # #618 test build: the K87 V3 appends 00 00 <checksum> after the checksum;
        # refusing it hid the keyboard. Built from the capture's shape, padded to 64.
        for level, charge in ((99, 0), (99, 1)):
            frame = k87_frame(level, charge)
            padded = frame + bytes([0, 0, frame[28]])
            padded += bytes(64 - len(padded))
            self.assertEqual(M.parse_mc_info(padded, k87_trailer=True), (level, bool(charge)))

    def test_any_other_trailer_is_still_refused(self):
        frame = k87_frame()
        cs = frame[28]
        for tail in (b"\x01", bytes([0, 0, cs, 1]), bytes([1, 0, cs]), bytes([0, cs]),
                     bytes([0, 0, cs, 0, 0, cs])):
            buf = frame + tail
            self.assertIsNone(M.parse_mc_info(buf + bytes(64 - len(buf)), k87_trailer=True),
                              tail.hex())

    def test_the_trailer_must_echo_the_checksum(self):
        # review on #688: the shape alone is not enough - the last byte repeats the
        # verified checksum, as captured (... | 5b | 00 00 5b)
        frame = k87_frame()
        for wrong in ((frame[28] + 1) & 0xFF, 0x5B if frame[28] != 0x5B else 0x5C):
            buf = frame + bytes([0, 0, wrong])
            self.assertIsNone(M.parse_mc_info(buf + bytes(64 - len(buf)), k87_trailer=True))

    def test_the_mouse_path_never_accepts_a_trailer(self):
        # review on #688: mc_payload() also serves the mouse receiver; only the K87
        # path takes the trailer
        frame = k87_frame()
        buf = frame + bytes([0, 0, frame[28]])
        buf += bytes(64 - len(buf))
        self.assertIsNone(M.parse_mc_info(buf))
        self.assertIsNone(M.mc_payload(buf))

    def test_level_bounds_and_unknown_charge(self):
        self.assertEqual(M.parse_mc_info(k87_frame(100, 1)), (100, True))
        for frame in (k87_frame(0), k87_frame(101), k87_frame(255), k87_frame(85, 7)):
            with self.subTest(frame=frame):
                self.assertIsNone(M.parse_mc_info(frame))

    def test_every_truncation_and_corruption_is_rejected(self):
        for length in range(len(K87_CAPTURE)):
            with self.subTest(length=length):
                self.assertIsNone(M.parse_mc_info(K87_CAPTURE[:length]))
        for at in (2, 3, 4, 8, 19, 20, 28):
            frame = bytearray(K87_CAPTURE)
            frame[at] ^= 1
            with self.subTest(at=at):
                self.assertIsNone(M.parse_mc_info(bytes(frame)))
        self.assertIsNone(M.parse_mc_info(K87_CAPTURE + b"\x01"))

    def test_the_receivers_other_frame_is_never_read_as_a_level(self):
        # One exchange delivered this 0700 frame before the 0900 answer.
        other = bytes.fromhex("4d 01 01 23 00 07 00 00 04 00 00 00 02") + bytes(51)
        self.assertIsNone(M.parse_mc_info(other))
        self.assertIsNone(M.mc_payload(other))


class R9ParseTests(unittest.TestCase):
    def test_literal_capture_awake_and_on_battery(self):
        self.assertEqual(M.parse_audio(R9_CAPTURE), (44, False))
        self.assertEqual(M.parse_audio(list(R9_CAPTURE)), (44, False))
        self.assertEqual(M.parse_audio(R9_CAPTURE + bytes(53)), (44, False))

    def test_charging_bit_and_a_full_battery(self):
        self.assertEqual(M.parse_audio(r9_frame(0x01, 0xAC)), (44, True))
        self.assertEqual(M.parse_audio(r9_frame(0x01, 0xE4)), (100, True))

    def test_an_asleep_headset_reports_no_level(self):
        self.assertEqual(M.parse_audio(r9_frame(0x00, 0x00)), (None, False))

    def test_out_of_range_levels_are_refused(self):
        for percent in (0x65, 0xFF):
            with self.subTest(percent=percent):
                self.assertIsNone(M.parse_audio(r9_frame(0x01, percent)))

    def test_short_garbage_and_bad_checksum_are_refused(self):
        for length in range(4):
            with self.subTest(length=length):
                self.assertIsNone(M.parse_audio(R9_CAPTURE[:length]))
        bad = bytearray(R9_CAPTURE)
        bad[10] ^= 1
        self.assertIsNone(M.parse_audio(bytes(bad)))
        self.assertIsNone(M.parse_audio(bytes.fromhex("65 01 2c 02")))
        self.assertIsNone(M.parse_audio(None))
        self.assertIsNone(M.parse_audio([]))

    def test_the_non_audio_status_frame_does_not_parse_an_aa_reply(self):
        self.assertIsNone(M.parse_status_55(R9_CAPTURE))


class PollTests(unittest.TestCase):
    def setUp(self):
        self.provider = M.MchoseProvider()

    def poll(self, entries, replies):
        dev = Mock()
        dev.write.return_value = 64
        dev.close.return_value = None

        def open_path(path):
            dev.current = path

        dev.open_path.side_effect = open_path
        dev.read.side_effect = lambda *a, **k: replies.get(dev.current, [])
        self.dev = dev
        with patch.object(M, "hid", SimpleNamespace(device=lambda: dev)), \
                patch.object(M.hidlist, "enumerate", side_effect=lambda vid: [
                    row for row in entries if row["vendor_id"] == vid]):
            return self.provider.poll()

    def test_the_k87_v3_receiver_is_read_on_its_own_collection_only(self):
        entries = [descriptor(0x1015, b"wrong-interface", 1, 0xFF80, 0x0001, P_K87),
                   descriptor(0x1015, b"sibling-ff70", 3, 0xFF70, 0x0071, P_K87),
                   descriptor(0x1015, b"sibling-ff81", 4, 0xFF81, 0x0001, P_K87),
                   k87()]
        result = self.poll(entries, {b"k87": K87_CAPTURE})
        self.assertEqual([(s.key, s.name, s.level, s.charging, s.online, s.kind)
                          for s in result],
                         [("mchose:3837:1015", P_K87, 85, False, True, "keyboard")])
        self.dev.open_path.assert_called_once_with(b"k87")
        self.dev.write.assert_called_once_with(M.make_mc_request())
        self.dev.send_feature_report.assert_not_called()

    def test_the_k87_answers_with_its_trailer_end_to_end(self):
        frame = k87_frame(99, 1)
        buf = frame + bytes([0, 0, frame[28]])
        result = self.poll([k87()], {b"k87": buf + bytes(64 - len(buf))})
        self.assertEqual([(s.level, s.charging, s.online) for s in result], [(99, True, True)])

    def test_an_awake_then_silent_k87_keeps_its_input_refresh(self):
        # review on #688: the cached, greyed K87 status must keep wake_on_input, or a
        # keypress waits for the next regular poll instead of refreshing at once
        [awake] = self.poll([k87()], {b"k87": K87_CAPTURE})
        self.assertTrue(awake.wake_on_input)
        [silent] = self.poll([k87()], {})
        self.assertEqual((silent.key, silent.level, silent.online, silent.wake_on_input),
                         ("mchose:3837:1015", 85, False, True))

    def test_a_silent_k87_receiver_gets_no_placeholder_and_no_legacy_frame(self):
        self.assertEqual(self.poll([k87()], {}), [])
        self.dev.write.assert_called_once_with(M.make_mc_request())
        self.assertEqual(self.dev.read.call_count, 5)
        self.dev.send_feature_report.assert_not_called()

    def test_the_r9_answers_the_aa_frame_and_never_the_status_frame(self):
        entries = [descriptor(0x6013, b"wrong-usage", 3, 0xFF07, 0x0223, P_R9),
                   descriptor(0x6013, b"audio-page", 3, 0x000B, 0x0005, P_R9),
                   r9()]
        result = self.poll(entries, {b"r9": R9_CAPTURE})
        self.assertEqual([(s.key, s.name, s.level, s.charging, s.online, s.kind)
                          for s in result],
                         [("mchose:3837:6013", P_R9, 44, False, True, "headset")])
        self.dev.open_path.assert_called_once_with(b"r9")
        self.assertEqual(self.dev.write.call_args_list,
                         [call(bytes([M.AUDIO_REPORT]) + M.AUDIO_REQUEST)])
        self.dev.send_feature_report.assert_not_called()

    def test_an_asleep_r9_invents_no_level(self):
        self.assertEqual(self.poll([r9()], {b"r9": r9_frame(0x00, 0x00)}), [])
        self.assertIn("asleep", "\n".join(self.provider.diagnostics()))

    def test_k87_r9_and_a_wired_mouse_stay_three_icons(self):
        a7_reply = bytes.fromhex(
            "4d 01 01 10 00 09 00 00 37 38 26 40 04 00 00 00 00 10 02 00 55 00 08 e4 de")
        entries = [k87(), r9(),
                   descriptor(0x1018, b"a7", 2, 0xFF01, 0x0001, "MCHOSE A7 V3 Ultra+")]
        result = self.poll(entries, {b"k87": K87_CAPTURE, b"r9": R9_CAPTURE, b"a7": a7_reply})
        self.assertEqual(sorted((s.key, s.kind) for s in result),
                         [("mchose:3837", "mouse"), ("mchose:3837:1015", "keyboard"),
                          ("mchose:3837:6013", "headset")])

    def test_a_vanishing_k87_does_not_hide_the_r9(self):
        entries = [k87(), r9()]
        dev = Mock()
        dev.write.return_value = 64
        dev.close.return_value = None

        def open_path(path):
            if path == b"k87":
                raise OSError(1167, "The device is not connected.")
            dev.current = path

        dev.open_path.side_effect = open_path
        dev.read.side_effect = lambda *a, **k: R9_CAPTURE
        with patch.object(M, "hid", SimpleNamespace(device=lambda: dev)), \
                patch.object(M.hidlist, "enumerate", side_effect=lambda vid: [
                    row for row in entries if row["vendor_id"] == vid]):
            result = self.provider.poll()
        self.assertEqual([(s.key, s.level) for s in result],
                         [("mchose:3837:6013", 44)])
        self.assertIn("Errno 1167", "\n".join(self.provider.diagnostics()))


if __name__ == "__main__":
    unittest.main()
