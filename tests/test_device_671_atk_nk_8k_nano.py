"""#671: the ATK "NK mouse 8K NANO dongle" (373b:11dc) is read like the NK NANO (373b:1216).

The fake receiver has the collections the #671 diagnostics list for 11dc (the same as
1216's in #291). ATK HUB 3.2.35 lists both ids in its BITMOUSE receiver filters on usage
ff05:0001. The reply is atk-tool PR #15's capture from 1216 (90 %), built here
independently of the provider's constants. No hardware.
"""
import os
import sys
import types
import unittest

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))

from providers import atk_bitmouse as A, pulsar as P  # noqa: E402

VID, PID = 0x373B, 0x11DC
SHAPE = [(0, 0x0001, 0x0002), (1, 0xFFB3, 0x0001), (2, 0x000C, 0x0001),
         (2, 0xFFB1, 0x0001), (2, 0xFF05, 0x0001), (2, 0x0001, 0x0006)]


def reply(command, *payload):
    frame = [0x08, 0x72, 0x00, 0x05, 0x01, command, len(payload)] + list(payload)
    return frame + [0] * (64 - len(frame))


class Receiver:
    def __init__(self, battery, charging):
        self.answers = {0x07: battery, 0x0F: charging}
        self.written = []

    def enumerate(self, vid):
        if vid != VID:
            return []
        return [{"path": b"col%d" % i, "interface_number": iface, "usage_page": page,
                 "usage": usage, "product_id": PID, "vendor_id": VID,
                 "product_string": "NK mouse 8K NANO dongle"}
                for i, (iface, page, usage) in enumerate(SHAPE)]

    def device_class(self):
        rx = self

        class Device:
            def open_path(self, path):
                self.col = SHAPE[int(path[3:])]
                self.pending = []

            def write(self, frame):
                rx.written.append((self.col[1], self.col[2], list(frame)))
                answer = rx.answers.get(frame[6]) if self.col[1:] == (0xFF05, 0x0001) else None
                self.pending = [answer] if answer else []
                return len(frame)

            def read(self, length, timeout_ms=0):
                return self.pending.pop(0) if self.pending else []

            def close(self):
                pass

        return Device


class Nk8kNanoTest(unittest.TestCase):
    def setUp(self):
        saved = (P.hidlist, A.hid, A.REPLY_TIMEOUT_S)
        self.addCleanup(lambda: (setattr(P, "hidlist", saved[0]), setattr(A, "hid", saved[1]),
                                 setattr(A, "REPLY_TIMEOUT_S", saved[2])))
        A.REPLY_TIMEOUT_S = 0.01

    def poll(self, battery=reply(0x07, 0x5A), charging=reply(0x0F, 0)):
        self.rx = Receiver(battery, charging)
        P.hidlist = types.SimpleNamespace(enumerate=self.rx.enumerate)
        A.hid = types.SimpleNamespace(device=self.rx.device_class())
        return P.PulsarProvider().poll()

    def test_the_receiver_is_read_on_its_configuration_channel(self):
        res = self.poll()
        self.assertEqual([(s.key, s.name, s.level, s.charging, s.kind) for s in res],
                         [("pulsar:373b11dc", "ATK VXE NK mouse (8K receiver)", 90, False, "mouse")])
        self.assertEqual({w[:2] for w in self.rx.written}, {(0xFF05, 0x0001)})

    def test_battery_and_charging_requests_are_the_bitmouse_frames(self):
        self.poll()
        frames = [w[2] for w in self.rx.written]
        self.assertEqual([A.make_request(0x07), A.make_request(0x0F)], frames)
        self.assertEqual([0x08, 0x7D, 0x72, 0x02, 0x00, 0x01, 0x07, 0x01], frames[0][:8])

    def test_charging_from_its_own_command(self):
        self.assertTrue(self.poll(charging=reply(0x0F, 1))[0].charging)

    def test_the_owners_replies_read_45_charging(self):
        # #671 test build 1, on the A9 Pro Max 3.0 NK with its cable in: the
        # diagnostics' first ten bytes of each reply (the rest padded here)
        battery = [0x08, 0x72, 0x00, 0x05, 0x00, 0x07, 0x01, 0x2D, 0xFA, 0x0E] + [0] * 54
        charging = [0x08, 0x72, 0x00, 0x05, 0x00, 0x0F, 0x01, 0x01, 0xFA, 0x0E] + [0] * 54
        res = self.poll(battery=battery, charging=charging)
        self.assertEqual([(s.level, s.charging) for s in res], [(45, True)])

    def test_no_answer_shows_no_level(self):
        # PR #714 review: the battery request really went to ff05:0001 and timed out,
        # and nothing was emitted on that first poll (not a skipped receiver)
        res = self.poll(battery=None, charging=None)
        self.assertEqual(res, [])
        self.assertEqual([(w[0], w[1], w[2]) for w in self.rx.written],
                         [(0xFF05, 0x0001, A.make_request(0x07))])


if __name__ == "__main__":
    unittest.main()
