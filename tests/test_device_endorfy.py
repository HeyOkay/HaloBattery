"""Tests for providers/endorfy.py. No hardware is needed.

The wire shapes are BatteryHub 1.1.2 src/drivers/endorfy.cpp (Airoha RACE on
the stock dongle layout); the level byte and the valid-window rule match the
AKG N9 reader that already ships.
"""
import os
import sys
import unittest
from unittest import mock

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))

from providers import endorfy as E  # noqa: E402


class FakeHid:
    def __init__(self, inputs=()):
        self.inputs = list(inputs)
        self.written = None
        self.closed = False

    def open_path(self, path):
        pass

    def write(self, data):
        self.written = list(data)
        return len(data)

    def get_input_report(self, report_id, length):
        value = self.inputs.pop(0) if self.inputs else []
        if isinstance(value, Exception):
            raise value
        return value

    def close(self):
        self.closed = True


def report(level=57):
    b = bytearray(62)
    b[0], b[1], b[2] = 0x07, 9, 0x80
    b[3:12] = bytes([0x05, 0x5D, 0x05, 0x00, 0xD6, 0x0C, 0x00, 0x00, level])
    return bytes(b)


def entries(pid=None, iface=3, in_len=62, out_len=62):
    return [{"path": b"viro", "product_id": E.PID if pid is None else pid,
             "interface_number": iface, "usage_page": 0xFF13, "usage": 1,
             "input_report_byte_length": in_len, "output_report_byte_length": out_len}]


def run(infos, fake):
    with mock.patch.object(E.hid, "device", return_value=fake), \
            mock.patch.object(E.hidlist, "enumerate", return_value=infos):
        return E.EndorfyProvider().poll()


class ParseTest(unittest.TestCase):
    def test_the_request_is_the_airodha_battery_ask(self):
        self.assertEqual(E.make_request()[:10],
                         [0x06, 0x07, 0x80, 0x05, 0x5A, 0x03, 0x00, 0xD6, 0x0C, 0x00])
        self.assertEqual(len(E.make_request()), 62)

    def test_the_level_is_read_inside_the_valid_window(self):
        self.assertEqual(E.find_level(report(57)), 57)
        stale = bytearray(report(99))
        stale[1] = 0
        self.assertIsNone(E.find_level(bytes(stale)))

    def test_a_foreign_report_or_level_is_refused(self):
        self.assertIsNone(E.find_level(bytes([0x06]) + bytes(61)))
        self.assertIsNone(E.find_level(report(101)))
        self.assertIsNone(E.find_level(b""))


class PollTest(unittest.TestCase):
    def test_poll_names_the_headset_and_says_charging_is_unknown(self):
        [found] = run(entries(), FakeHid(inputs=[report(64)]))
        self.assertEqual((found.key, found.name, found.level, found.charging,
                          found.charging_known, found.kind),
                         ("endorfy:viro", "ENDORFY Viro Wireless", 64, False,
                          False, "headset"))

    def test_another_device_on_the_vendor_id_is_left_alone(self):
        fake = FakeHid(inputs=[report(64)])
        self.assertEqual(run(entries(pid=0x00BB), fake), [])
        self.assertIsNone(fake.written)

    def test_another_collection_is_not_opened(self):
        infos = entries()
        infos[0]["usage_page"] = 0xFF00
        fake = FakeHid(inputs=[report(64)])
        self.assertEqual(run(infos, fake), [])
        self.assertIsNone(fake.written)

    def test_a_read_that_is_not_ready_yet_is_retried(self):
        fake = FakeHid(inputs=[OSError("not ready"), OSError("not ready"), report(43)])
        [found] = run(entries(), fake)
        self.assertEqual(found.level, 43)

    def test_no_answer_shows_nothing(self):
        self.assertEqual(run(entries(), FakeHid(inputs=[])), [])


if __name__ == "__main__":
    unittest.main()
