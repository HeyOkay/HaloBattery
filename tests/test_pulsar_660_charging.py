"""#660: Pulsar X2 CrazyLight Medium on the LED 8K Dongle (3710:5502) and on its cable
(3710:3524), and the level shown while it charges (providers/pulsar.py).

No hardware is needed. Frames are built the way the mouse sends them: report 8,
command 0x04, level in byte 6, charging flag in byte 7, millivolts in bytes 8-9,
checksum 0x55 minus the sum.
"""
import os
import sys
import types
import unittest

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))

from providers import pulsar as P  # noqa: E402


def power(level, charging=False, mv=3800):
    frame = [0x08, 0x04, 0, 0, 0, 0x02, level, int(charging), mv >> 8, mv & 0xFF] + [0] * 6
    return bytes(frame + [(0x55 - sum(frame)) & 0xFF])


def model(mid):
    frame = [0x08, 0x10, 0, 0, 0, 0x03, 87, mid] + [0] * 8
    return bytes(frame + [(0x55 - sum(frame)) & 0xFF])


class Bus:
    """The dongle and, when plugged, the mouse on its cable; each answers its script."""

    def __init__(self):
        self.answers = {0x5502: {0x10: model(27)}, 0x3524: {0x10: model(27)}}
        self.present = {0x5502: True, 0x3524: False}
        self.sent = []
        self.pending = {}

    def path(self, pid):
        return b"\\\\?\\hid#vid_3710&pid_%04x#col05" % pid

    def enumerate(self, vid):
        if vid != 0x3710:
            return []
        return [{"path": self.path(pid), "interface_number": 1, "usage_page": 0xFF02,
                 "usage": 0x0002, "product_id": pid, "vendor_id": 0x3710}
                for pid, here in self.present.items() if here]

    def device_class(self):
        bus = self

        class FakeDevice:
            def open_path(self, path):
                self.pid = int(path.split(b"pid_")[1][:4], 16)
                if not bus.present[self.pid]:
                    raise OSError("device gone")

            def write(self, frame):
                bus.sent.append((self.pid, frame[1]))
                bus.pending[self.pid] = bus.answers[self.pid].get(frame[1], b"")

            def read(self, length, timeout_ms=0):
                return bus.pending.pop(self.pid, b"")

            def close(self):
                pass

        return FakeDevice


class PulsarChargeStartTest(unittest.TestCase):
    def test_app_js_start_rule(self):
        start = P.pulsar_charge_start
        self.assertIsNone(start(None, 90, 1000))                 # nothing on battery seen
        self.assertEqual(64, start((1000, 64), 90, 1030))         # under a minute: as stored
        self.assertEqual(81, start((1000, 64), 90, 1600))         # 64 + 0.028 * 600 = 80.8
        self.assertEqual(64, start((1000, 64), 70, 1600))         # within the bounds: as stored
        self.assertEqual(56, start((1000, 64), 10, 1600))         # 64 - 0.014 * 600 = 55.6
        self.assertIsNone(start((1000, 64), 90, 1000 + 1801))    # too old to start from


class PulsarVoltageLevelTest(unittest.TestCase):
    def test_app_js_table(self):
        level = P.pulsar_voltage_level
        for mv, expected in ((3000, 1), (3050, 1), (3480, 10), (3540, 16), (3600, 20),
                             (3700, 28), (3956, 64), (3960, 65), (4040, 85), (4052, 88),
                             (4056, 89), (4110, 100), (4200, 100)):
            with self.subTest(mv=mv):
                self.assertEqual(expected, level(mv))
        self.assertEqual(99, level(4200, True))


class Pulsar660Test(unittest.TestCase):
    def setUp(self):
        saved = (P.hid, P.hidlist, P.output_length, P.me5_awake_seconds)
        self.addCleanup(lambda: setattr(P, "hid", saved[0]) or setattr(P, "hidlist", saved[1])
                        or setattr(P, "output_length", saved[2])
                        or setattr(P, "me5_awake_seconds", saved[3]))
        self.bus = Bus()
        self.t = 5000.0
        P.output_length = lambda path: 17
        P.hidlist = types.SimpleNamespace(enumerate=self.bus.enumerate)
        P.hid = types.SimpleNamespace(device=self.bus.device_class())
        P.me5_awake_seconds = lambda: self.t
        self.provider = P.PulsarProvider()

    def poll(self):
        found = [d for d in self.provider.poll() if d.key.startswith("pulsar:3710")]
        self.assertEqual(1, len(found), found)
        return found[0]

    def test_on_battery_the_voltage_level_is_shown_not_the_byte(self):
        # #660 test build 3: the byte said 95 % (5 % steps) while Pulsar showed 88 %
        self.bus.answers[0x5502][0x04] = power(95, False, 4052)
        self.assertEqual((88, False), (self.poll().level, self.poll().charging))

    def test_on_battery_the_level_falls_one_point_per_10_seconds_and_never_climbs(self):
        self.bus.answers[0x5502][0x04] = power(95, False, 4052)
        self.assertEqual(88, self.poll().level)
        self.bus.answers[0x5502][0x04] = power(90, False, 4020)    # voltage level 80
        self.t += 10
        self.assertEqual(87, self.poll().level)
        self.t += 30
        self.assertEqual(84, self.poll().level)
        self.bus.answers[0x5502][0x04] = power(95, False, 4052)    # back up to 88
        self.t += 60
        self.assertEqual(84, self.poll().level)

    def test_the_byte_at_zero_and_at_15(self):
        self.bus.answers[0x5502][0x04] = power(20, False, 3620)    # voltage level 22
        self.assertEqual(22, self.poll().level)
        self.bus.answers[0x5502][0x04] = power(15, False, 3620)
        self.assertEqual(15, self.poll().level)                    # once per discharge
        self.bus.answers[0x5502][0x04] = power(0, False, 3400)
        self.assertEqual(0, self.poll().level)

    def test_other_pulsar_dongles_keep_the_byte_on_battery(self):
        self.bus.present = {0x5502: False, 0x3524: False}
        self.bus.present[0x5406] = True
        self.bus.answers[0x5406] = {0x04: power(95, False, 4052), 0x10: model(26)}
        self.assertEqual(95, self.poll().level)

    def test_power_bank_charge_starts_from_the_level_on_battery(self):
        # #660: on a power bank the byte read 90 % while Pulsar's driver showed 64-65 %
        self.bus.answers[0x5502][0x04] = power(65, False, 3956)
        d = self.poll()
        self.assertEqual((64, False), (d.level, d.charging))
        self.t += 30
        self.bus.answers[0x5502][0x04] = power(90, True, 4060)
        d = self.poll()
        self.assertEqual(("pulsar:37105502", 64, True), (d.key, d.level, d.charging))
        self.t += 30                     # three 10-second ticks, voltage level far above
        self.assertEqual(67, self.poll().level)

    def test_unplugged_it_carries_on_from_the_charge_and_falls_to_the_voltage_level(self):
        self.bus.answers[0x5502][0x04] = power(65, False, 3956)
        self.poll()
        self.t += 30
        self.bus.answers[0x5502][0x04] = power(90, True, 4060)
        self.poll()
        self.t += 30
        self.assertEqual(67, self.poll().level)
        self.bus.answers[0x5502][0x04] = power(65, False, 3952)    # voltage level 63
        self.assertEqual((67, False), (self.poll().level, self.poll().charging))
        self.t += 40
        self.assertEqual(63, self.poll().level)

    def test_the_cable_reads_the_mouse_under_the_dongle_key(self):
        # #660: on the cable the mouse enumerates as 3710:3524 and the dongle goes quiet
        self.bus.answers[0x5502][0x04] = power(65, False, 3956)
        self.assertEqual("Pulsar X2 CrazyLight Medium (2.4 GHz)", self.poll().name)
        self.t += 40
        self.bus.present[0x3524] = True
        self.bus.answers[0x5502][0x04] = b""
        self.bus.answers[0x3524][0x04] = power(88, True, 4100)
        d = self.poll()
        self.assertEqual(("pulsar:37105502", "Pulsar X2 CrazyLight Medium (wired)", 64, True, True),
                         (d.key, d.name, d.level, d.charging, d.online))
        self.assertIn((0x3524, 0x04), self.bus.sent)
        self.t += 20
        self.assertEqual(66, self.poll().level)
        self.bus.present[0x3524] = False
        self.bus.answers[0x5502][0x04] = power(70, False, 3964)    # voltage level 66
        self.t += 60
        d = self.poll()
        self.assertEqual(("Pulsar X2 CrazyLight Medium (2.4 GHz)", 66, False),
                         (d.name, d.level, d.charging))

    def test_a_long_silent_gap_with_the_receiver_attached_restarts_the_level(self):
        # review on #694: 64 % on battery, then over 30 minutes of silence with the
        # receiver still plugged in while the mouse was charged elsewhere - the next
        # reading (4052 mV, 88 %) must not stay pinned at the old 64 %
        self.bus.answers[0x5502][0x04] = power(65, False, 3956)
        self.assertEqual(64, self.poll().level)
        self.bus.answers[0x5502][0x04] = b""
        self.t += 60
        self.assertFalse(self.poll().online)          # greyed, receiver still enumerated
        self.t += P.PULSAR_ANCHOR_S
        self.bus.answers[0x5502][0x04] = power(95, False, 4052)
        d = self.poll()
        self.assertEqual((88, False, True), (d.level, d.charging, d.online))
        self.t += 10                                  # and it falls from there, as before
        self.bus.answers[0x5502][0x04] = power(90, False, 4020)
        self.assertEqual(87, self.poll().level)

    def test_a_shorter_silence_keeps_the_falling_level(self):
        self.bus.answers[0x5502][0x04] = power(65, False, 3956)
        self.assertEqual(64, self.poll().level)
        self.bus.answers[0x5502][0x04] = b""
        self.t += 600
        self.poll()
        self.bus.answers[0x5502][0x04] = power(95, False, 4052)
        self.t += 10
        self.assertEqual(64, self.poll().level)       # within 30 minutes: it only falls

    def test_charging_progresses_when_the_cable_and_the_dongle_both_answer(self):
        # review on #694: the dongle says discharging while the cable says charging;
        # the cable's reply must win before the shared tracker is touched
        self.bus.answers[0x5502][0x04] = power(65, False, 3956)
        self.assertEqual(64, self.poll().level)
        self.t += 40
        self.bus.present[0x3524] = True
        self.bus.answers[0x3524][0x04] = power(88, True, 4100)
        d = self.poll()                               # both transports answer now
        self.assertEqual((64, True), (d.level, d.charging))
        self.t += 20
        self.assertEqual((66, True), (self.poll().level, self.poll().charging))
        self.t += 30
        self.assertEqual(69, self.poll().level)

    def test_started_on_the_charger_shows_charging_without_a_level(self):
        # #660: started while charging, the voltage read 99 % while the mouse was at 89 %
        self.bus.present = {0x5502: True, 0x3524: True}
        self.bus.answers[0x3524][0x04] = power(99, True, 4150)
        d = self.poll()
        self.assertEqual(("pulsar:37105502", None, True, True, "state.cable"),
                         (d.key, d.level, d.charging, d.online, d.ui_message))
        self.t += 600
        self.assertIsNone(self.poll().level)          # still nothing to start from
        # off the charger: the voltage level, which a later charge starts from
        self.bus.present[0x3524] = False
        self.bus.answers[0x5502][0x04] = power(90, False, 4056)
        self.t += 60
        d = self.poll()
        self.assertEqual((89, False), (d.level, d.charging))
        self.bus.present[0x3524] = True
        self.t += 30
        d = self.poll()
        self.assertEqual((89, True), (d.level, d.charging))

    def test_a_charging_mouse_that_falls_asleep_keeps_no_level(self):
        self.bus.answers[0x5502][0x04] = power(99, True, 4150)
        self.assertIsNone(self.poll().level)
        self.bus.answers[0x5502][0x04] = b""
        d = self.poll()
        self.assertEqual((None, False, False), (d.level, d.charging, d.online))

    def test_silence_while_charging_is_not_counted_as_charge(self):
        self.bus.answers[0x5502][0x04] = power(65, False, 3956)
        self.poll()
        self.t += 30
        self.bus.answers[0x5502][0x04] = power(90, True, 4060)
        self.assertEqual(64, self.poll().level)
        self.bus.answers[0x5502][0x04] = b""
        self.t += 600
        self.assertFalse(self.poll().online)
        self.bus.answers[0x5502][0x04] = power(90, True, 4060)
        self.t += 5
        self.assertEqual(64, self.poll().level)  # the 10 silent minutes did not add 60 points
        self.t += 10
        self.assertEqual(65, self.poll().level)

    def test_from_85_percent_one_point_a_minute(self):
        self.bus.answers[0x5502][0x04] = power(85, False, 4040)
        self.poll()
        self.t += 30
        self.bus.answers[0x5502][0x04] = power(99, True, 4100)   # voltage level 98
        self.assertEqual(85, self.poll().level)
        self.t += 10
        self.assertEqual(86, self.poll().level)
        self.t += 59
        self.assertEqual(86, self.poll().level)
        self.t += 1
        self.assertEqual(87, self.poll().level)

    def test_other_pulsar_dongles_keep_the_raw_byte_while_charging(self):
        self.bus.present = {0x5502: False, 0x3524: False}
        self.bus.present[0x5406] = True
        self.bus.answers[0x5406] = {0x04: power(90, True, 4060), 0x10: model(26)}
        self.assertEqual(90, self.poll().level)


if __name__ == "__main__":
    unittest.main()
