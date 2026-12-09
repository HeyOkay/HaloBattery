"""Tests for providers/compx_mice.py. No hardware is needed.

Wire shapes: BatteryHub 1.1.2 src/drivers/dareu.cpp (Sharkoon 260D:1125, the
EM901X feature/input pair) and src/drivers/zenith.cpp (Zenith Pro, output
report on the same collection).
"""
import os
import sys
import types
import unittest

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))

from providers import compx_mice as C  # noqa: E402


class FakeDevice:
    def __init__(self, replies=()):
        self.replies = list(replies)
        self.sent = []
        self.sent_feature = []
        self.closed = 0

    def open_path(self, path):
        self.path = path

    def write(self, data):
        self.sent.append(list(data))
        return len(data)

    def send_feature_report(self, data):
        self.sent_feature.append(list(data))
        return len(data)

    def read(self, length, timeout_ms):
        return self.replies.pop(0) if self.replies else []

    def close(self):
        self.closed += 1


def reply09(level=63, charging=0):
    r = [0x09, 0x04, 0x00] + [0] * 14
    r[6], r[7] = level, charging
    return r


def reply08(level=71, charging=1):
    r = [0x08, 0x04] + [0] * 15
    r[6], r[7] = level, charging
    r[8], r[9] = 0x0F, 0xA0
    r[16] = (0x55 - sum(r[:16])) & 0xFF
    return r


def entries(pid, *, feature=True, in_len=17, out_len=17, feat_len=17):
    base = {"vendor_id": C.VID, "product_id": pid, "interface_number": C.IFACE,
            "path": f"p-{pid:04x}-{feature}".encode(), "product_string": "2.4G Receiver"}
    if feature:
        return [dict(base, usage_page=C.CMD_PAGE, usage=C.CMD_USAGE,
                     feature_report_byte_length=feat_len),
                dict(base, usage_page=C.REP_PAGE, usage=C.REP_USAGE,
                     input_report_byte_length=in_len, path=b"rep")]
    return [dict(base, usage_page=C.CMD_PAGE, usage=C.CMD_USAGE,
                 input_report_byte_length=in_len, output_report_byte_length=out_len)]


def fake_hid(*devices):
    it = iter(devices)
    return types.SimpleNamespace(device=lambda: next(it))


class ParseTest(unittest.TestCase):
    def test_the_sharkoon_reply(self):
        self.assertEqual(C.parse_reply_09(reply09(63, 1)), (63, True))
        self.assertIsNone(C.parse_reply_09(reply09(101)))
        self.assertIsNone(C.parse_reply_09([0x08, 0x04, 0] + [0] * 14))
        self.assertIsNone(C.parse_reply_09([]))


class PollTest(unittest.TestCase):
    def setUp(self):
        self._saved = (C.hid, C.hidlist, C.time)
        self.now = [1000.0]
        def monotonic():
            self.now[0] += 0.2      # each read iteration moves the deadline forward
            return self.now[0]

        C.time = types.SimpleNamespace(time=lambda: self.now[0], monotonic=monotonic)
        self.provider = C.CompxMiceProvider()

    def tearDown(self):
        C.hid, C.hidlist, C.time = self._saved

    def poll(self, infos, *devices):
        C.hid = fake_hid(*devices)
        C.hidlist = types.SimpleNamespace(enumerate=lambda vid=0: list(infos))
        return self.provider.poll()

    def test_the_sharkoon_is_read_through_its_feature_report(self):
        cmd, rep = FakeDevice(), FakeDevice([reply09(63, 0)])
        res = self.poll(entries(C.SHARKOON_PID), cmd, rep)
        self.assertEqual([(s.key, s.name, s.level, s.charging) for s in res],
                         [("compx:1125", "Sharkoon Skiller SGM50W", 63, False)])
        self.assertEqual(cmd.sent_feature[0][:2], [0x08, 0x04])
        self.assertEqual(len(cmd.sent_feature[0]), 17)

    def test_the_zenith_reply_must_carry_the_sum(self):
        dev = FakeDevice([reply08(71, 1)])
        res = self.poll(entries(C.ZENITH_RECEIVER_PID, feature=False), dev)
        self.assertEqual([(s.key, s.name, s.level, s.charging) for s in res],
                         [("compx:zenith", "Zenith Pro", 71, True)])
        self.assertEqual(dev.sent[0][:2], [0x08, 0x04])

        bad = reply08()
        bad[16] ^= 1
        self.provider._last.clear()      # a checksum-failing reply is not a reading
        self.assertEqual(self.poll(entries(C.ZENITH_RECEIVER_PID, feature=False),
                                   FakeDevice([bad])), [])

    def test_the_zenith_cable_wins_and_is_read_once(self):
        cable = FakeDevice([reply08(80, 1)])
        receiver = FakeDevice([reply08(75, 0)])
        infos = entries(C.ZENITH_CABLE_PID, feature=False) + \
            entries(C.ZENITH_RECEIVER_PID, feature=False)
        res = self.poll(infos, cable, receiver)
        self.assertEqual([(s.level, s.charging) for s in res], [(80, True)])
        self.assertEqual(receiver.sent, [])

    def test_ambiguous_collections_are_not_opened(self):
        cmd, rep = FakeDevice(), FakeDevice([reply09()])
        infos = entries(C.SHARKOON_PID) + entries(C.SHARKOON_PID)
        self.assertEqual(self.poll(infos, cmd, rep), [])

    def test_another_pid_is_left_alone(self):
        self.assertEqual(self.poll(entries(0x1074), FakeDevice()), [])

    def test_silence_keeps_the_last_level_greyed(self):
        dev = FakeDevice([reply08(64, 0)])
        [first] = self.poll(entries(C.ZENITH_RECEIVER_PID, feature=False), dev)
        self.assertEqual((first.level, first.online), (64, True))
        [late] = self.poll(entries(C.ZENITH_RECEIVER_PID, feature=False), FakeDevice())
        self.assertEqual((late.level, late.online), (64, False))
        self.now[0] += C.ASLEEP_KEEP + 1
        self.assertEqual(self.poll(entries(C.ZENITH_RECEIVER_PID, feature=False),
                                   FakeDevice()), [])


if __name__ == "__main__":
    unittest.main()
