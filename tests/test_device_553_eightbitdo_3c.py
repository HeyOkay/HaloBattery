"""Tests for the 8BitDo Ultimate 3C+ dongle reader (#553).

The first 32 bytes are the reporter's own probe output at 57 %:

    02 05 00 00 c0 00 2e 00 21 50 2e 00 00 00 00 00 00 00 66 20 00 39 64 00 00 00 d6 02 4c ad f8 50

The probe prints only that prefix, so the rest of the 46-byte payload is not
known here and the CRC cannot be reproduced from it: the tail is zero-filled and
the CRC recomputed in `full()`. Byte positions - the payload length, the pad pid
0x2066, the level 0x39 and the CRC pair 0x5021 in the printed bytes - are the
probe's. The CRC routine itself is pinned separately against a known vector.
"""
import os
import sys
import unittest
from unittest import mock

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))

from providers import eightbitdo_3c as C  # noqa: E402


def h(text):
    return [int(b, 16) for b in text.split()]


# The 32 bytes the probe printed, then zeroes to the 64-byte report.
PREFIX = h("02 05 00 00 c0 00 2e 00 21 50 2e 00 00 00 00 00 00 00 "
           "66 20 00 39 64 00 00 00 d6 02 4c ad f8 50")


def full(prefix=None, level=None, crc=None):
    r = list(prefix or PREFIX) + [0] * (64 - len(PREFIX))
    if level is not None:
        r[21] = level
    body = bytes(r[18:18 + r[6]])
    stored = C.crc16_modbus(body) if crc is None else crc
    r[8], r[9] = stored & 0xFF, stored >> 8
    return r


REPLY = full()


def with_level(level, crc=None):
    r = list(REPLY)
    r[21] = level
    body = bytes(r[18:18 + r[6]])
    stored = C.crc16_modbus(body) if crc is None else crc
    r[8], r[9] = stored & 0xFF, stored >> 8
    return r


class FakeDevice:
    def __init__(self, replies):
        self.replies = list(replies)
        self.opened = []
        self.written = []

    def open_path(self, path):
        self.opened.append(path)

    def write(self, data):
        self.written.append(bytes(data))
        return len(data)

    def read(self, size, timeout=None):
        return self.replies.pop(0) if self.replies else []

    def close(self):
        pass


class FrameTests(unittest.TestCase):
    def test_the_probe_reply_is_a_reading(self):
        got = C.parse_answer(REPLY)
        self.assertIsNotNone(got)
        self.assertEqual(57, got.level)
        self.assertEqual("8BitDo Ultimate 3C+", got.name)
        self.assertFalse(got.charging)
        self.assertFalse(got.charging_known)

    def test_the_bytes_the_probe_printed_are_read_at_the_same_offsets(self):
        self.assertEqual(0x2E, REPLY[6])                 # payload length
        self.assertEqual([0x66, 0x20], REPLY[18:20])     # the pad's own pid
        self.assertEqual(0x39, REPLY[21])                # 57 %
        self.assertEqual([0x21, 0x50], PREFIX[8:10])     # the CRC the probe stored
        self.assertEqual(0x2066, C.pad_pid(REPLY))

    def test_the_crc_is_crc16_modbus(self):
        # the standard check value for "123456789"
        self.assertEqual(0x4B37, C.crc16_modbus(b"123456789"))

    def test_a_corrupt_reply_is_refused(self):
        bad = with_level(57, crc=0x1234)
        self.assertIsNone(C.parse_answer(bad))

    def test_a_payload_that_does_not_cover_the_level_is_refused(self):
        # declared 3 bytes: the CRC would only cover the pid, leaving byte 21 unverified
        short_crc = list(REPLY)
        short_crc[6] = 3
        body = bytes(short_crc[18:21])
        stored = C.crc16_modbus(body)
        short_crc[8], short_crc[9] = stored & 0xFF, stored >> 8
        self.assertIsNone(C.parse_answer(short_crc))

    def test_a_truncated_read_is_refused(self):
        # declares the full payload but the read stopped before byte 24
        self.assertIsNone(C.parse_answer(list(REPLY)[:22]))
        cut = list(REPLY)
        cut[6] = 46
        self.assertIsNone(C.parse_answer(cut[:40]))

    def test_a_level_outside_one_to_one_hundred_is_not_a_reading(self):
        self.assertIsNone(C.parse_answer(with_level(0)))
        self.assertIsNone(C.parse_answer(with_level(101)))

    def test_both_answer_ids_are_accepted(self):
        for rid in (0x04, 0x05):
            r = list(REPLY)
            r[1] = rid
            self.assertIsNotNone(C.parse_answer(r))

    def test_another_frame_is_not_an_answer(self):
        self.assertIsNone(C.parse_answer(h("02 04 04 00 21 01 06 00 00 00")))
        self.assertIsNone(C.parse_answer([]))

    def test_the_request_is_the_byte_sequence_v2_sends(self):
        self.assertEqual(bytes([0x81, 0x85, 0xC0]) + bytes(61), C.frame(C.QUERY))


class PollTests(unittest.TestCase):
    def run_read(self, replies, infos=None):
        device = FakeDevice([[]] + list(replies))   # nothing queued: the drain stops at once
        hid = mock.patch.object(C, "hid", type("HID", (), {"device": staticmethod(lambda: device)}))
        enum = mock.patch.object(C, "hidlist", type(
            "HL", (), {"enumerate": staticmethod(
                lambda vid=0: list(infos if infos is not None else [COLLECTION]))}))
        diag = []
        with hid, enum:
            return C.read_connected(diag), diag, device

    def test_a_live_controller_is_read(self):
        got, diag, device = self.run_read([REPLY])
        self.assertEqual(57, got.level)
        self.assertEqual(1, len(device.written))
        self.assertEqual(64, len(device.written[0]))
        self.assertIn("controller pid 0x2066", "\n".join(diag))

    def test_a_silent_dongle_reports_nothing(self):
        got, diag, _ = self.run_read([])
        self.assertIsNone(got)
        self.assertIn("no answer within", "\n".join(diag))

    def test_an_idle_dongle_has_no_collection(self):
        idle = dict(COLLECTION, product_id=C.IDLE_PID)
        got, diag, _ = self.run_read([REPLY], [idle])
        self.assertIsNone(got)
        self.assertIn("no 0xFFA0:0x0001 collection", "\n".join(diag))

    def test_unrelated_frames_are_skipped(self):
        got, diag, _ = self.run_read([h("02 01 00 00 00 00"), REPLY])
        self.assertEqual(57, got.level)
        self.assertIn("other frame skipped", "\n".join(diag))

    def test_the_xinput_collection_is_never_opened(self):
        xinput = dict(COLLECTION, usage_page=0x0001, usage=0x0005, path=b"xinput")
        got, _diag, device = self.run_read([REPLY], [xinput, COLLECTION])
        self.assertEqual([COLLECTION["path"]], device.opened)
        self.assertEqual(57, got.level)


COLLECTION = {"path": b"vendor", "product_id": C.PID, "interface_number": 1,
              "usage_page": C.PAGE, "usage": C.USAGE, "feature_report_byte_length": 0,
              "product_string": "8BitDo Ultimate 3C+ Wireless Controller"}
