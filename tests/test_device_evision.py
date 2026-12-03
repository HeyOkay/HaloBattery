"""Tests for providers/evision.py. No hardware is needed.

Wire shapes: BatteryHub 1.1.2 src/drivers/redragon_evision.cpp (Redragon K1NG
M999, USB capture), ajazz_ak992.cpp and akko.cpp (checksum variant).
"""
import os
import sys
import types
import unittest

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))

from providers import evision as E  # noqa: E402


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


def seq_reply(sequence, level=97, state=0):
    r = [0x00] * 64
    r[0], r[1], r[2], r[3] = 0x04, sequence & 0xFF, (sequence >> 8) & 0xFF, 0x1A
    r[4], r[5], r[6] = 0x02, 0x00, 0x00
    r[8], r[9] = level, state
    return r


def sum_reply(level=74, state=1):
    r = [0x00] * 64
    r[0], r[3] = 0x04, 0x1A
    r[8], r[9] = level, state
    return r


def entry(vid, pid, iface=1, in_len=64, out_len=64, page=0xFF1C, usage=0x0092):
    return {"vendor_id": vid, "product_id": pid, "interface_number": iface,
            "usage_page": page, "usage": usage,
            "input_report_byte_length": in_len, "output_report_byte_length": out_len,
            "path": f"path-{vid:04x}-{pid:04x}".encode(), "product_string": "receiver"}


class ParseTest(unittest.TestCase):
    def test_the_m999_request_is_the_captured_frame(self):
        self.assertEqual(E.seq_request(1, 0x02, 32)[:6], [0x04, 0x01, 0x00, 0x1A, 0x02, 0x00])
        self.assertEqual(len(E.seq_request(1, 0x02, 32)), 32)

    def test_the_akko_request_carries_its_checksum(self):
        frame = E.sum_request(64)
        self.assertEqual((frame[0], frame[3], frame[4], frame[7]), (0x04, 0x1A, 0x03, 0x55))
        total = sum(frame[3:]) & 0xFFFF
        self.assertEqual(frame[1] | (frame[2] << 8), total)

    def test_the_seq_reply_must_echo_the_request_and_the_zero_bytes(self):
        self.assertEqual(E.parse_seq(seq_reply(7, 97, 1), 7), (97, True))
        self.assertEqual(E.parse_seq(seq_reply(7, 50, 2), 7), (50, True))
        self.assertEqual(E.parse_seq(seq_reply(7, 50, 0), 7), (50, False))
        wrong = seq_reply(8, 50, 0)
        self.assertIsNone(E.parse_seq(wrong, 7))
        for index in (5, 6):
            bad = seq_reply(7, 50, 0)
            bad[index] = 1
            self.assertIsNone(E.parse_seq(bad, 7))
        self.assertIsNone(E.parse_seq(seq_reply(7, 101, 0), 7))
        self.assertIsNone(E.parse_seq(seq_reply(7, 50, 3), 7))

    def test_the_sum_reply_needs_the_status_type_and_a_level(self):
        self.assertEqual(E.parse_sum(sum_reply(74, 1)), (74, True))
        self.assertEqual(E.parse_sum(sum_reply(74, 0)), (74, False))
        self.assertIsNone(E.parse_sum(sum_reply(101, 0)))
        bad = sum_reply()
        bad[3] = 0x1B
        self.assertIsNone(E.parse_sum(bad))


class PollTest(unittest.TestCase):
    def setUp(self):
        self._saved = (E.hid, E.hidlist, E.time)
        self.now = [1000.0]

        def monotonic():
            self.now[0] += 0.2      # each read iteration moves the deadline forward
            return self.now[0]

        E.time = types.SimpleNamespace(sleep=lambda s: None, time=lambda: self.now[0],
                                       monotonic=monotonic)

    def tearDown(self):
        E.hid, E.hidlist, E.time = self._saved

    def poll(self, infos, dev):
        E.hid = types.SimpleNamespace(device=lambda: dev)
        E.hidlist = types.SimpleNamespace(enumerate=lambda vid=0: [e for e in infos
                                                                   if e["vendor_id"] == vid])
        return E.EvisionProvider().poll()

    def test_the_redragon_receiver_is_named_as_a_mouse(self):
        dev = FakeDevice([seq_reply(1, 97, 0)])
        res = self.poll([entry(0x320F, 0x226F, iface=0, in_len=32, out_len=32)], dev)
        self.assertEqual([(s.key, s.name, s.level, s.charging, s.kind) for s in res],
                         [("evision:320f:226f", "Redragon wireless mouse", 97, False, "mouse")])
        self.assertEqual(dev.sent[0][:5], [0x04, 0x01, 0x00, 0x1A, 0x02])
        self.assertEqual(len(dev.sent[0]), 32)

    def test_the_ak992_is_a_keyboard_and_uses_flag_zero(self):
        dev = FakeDevice([seq_reply(1, 80, 1)])
        res = self.poll([entry(0x320F, 0x50C3, iface=1)], dev)
        self.assertEqual([(s.name, s.level, s.charging, s.kind) for s in res],
                         [("AJAZZ AK992", 80, True, "keyboard")])
        self.assertEqual(dev.sent[0][4], 0x00)

    def test_the_akko_receivers_use_the_checksum_frame(self):
        for pid, name in ((0x000C, "Akko V9 Dash Pro"), (0x000F, "Akko Dash V9 Ultra")):
            with self.subTest(pid=pid):
                dev = FakeDevice([sum_reply(66, 0)])
                res = self.poll([entry(0x38EE, pid)], dev)
                self.assertEqual([(s.key, s.name, s.level, s.kind) for s in res],
                                 [(f"akko:38ee:{pid:04x}", name, 66, "mouse")])
                self.assertEqual(dev.sent[0][3:8], [0x1A, 0x03, 0x00, 0x00, 0x55])

    def test_another_collection_is_not_opened(self):
        dev = FakeDevice()
        self.assertEqual(self.poll([entry(0x320F, 0x226F, page=0xFF00)], dev), [])
        self.assertEqual(dev.sent, [])

    def test_silence_keeps_the_last_level_greyed_then_drops_it(self):
        provider = E.EvisionProvider()
        E.hid = types.SimpleNamespace(device=lambda: FakeDevice([seq_reply(1, 55, 0)]))
        E.hidlist = types.SimpleNamespace(
            enumerate=lambda vid=0: [entry(0x320F, 0x226F, iface=0, in_len=32, out_len=32)] if vid == 0x320F else [])
        [first] = provider.poll()
        self.assertEqual((first.level, first.online), (55, True))
        E.hid = types.SimpleNamespace(device=lambda: FakeDevice())
        [late] = provider.poll()
        self.assertEqual((late.level, late.online), (55, False))
        self.now[0] += E.ASLEEP_KEEP + 1
        self.assertEqual(provider.poll(), [])


if __name__ == "__main__":
    unittest.main()
