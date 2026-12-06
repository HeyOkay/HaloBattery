"""GameSir G7 Pro as 3537:6701: Windows.Gaming.Input's constant 10 % (#665).

The captured report is the owner's, from the diagnostics in HeyOkay/HaloBattery#665:
'HID-compliant game controller' 3537:6701 status=Discharging remain=100 full=1000
rate=None, on every read, while GameSir Nexus showed 89 %. XInput reported the slot
as type "disconnected", level 0. Other variations are synthetic boundary checks.
"""
import unittest
from unittest import mock

import test_xinput_identity as identity
from providers import wgi, xinput

CAPTURED = dict(name='HID-compliant game controller', vid=0x3537, pid=0x6701,
                status='Discharging', remain=100, full=1000, rate=None)


class G7ProReportTests(unittest.TestCase):
    def report(self, **changes):
        return wgi.WgiController(dict(CAPTURED, **changes))

    def test_captured_report_has_no_level(self):
        report = self.report()
        self.assertIsNone(report.level)
        self.assertFalse(report.charging)
        self.assertEqual("GameSir controller", report.name)

    def test_other_values_on_this_identity_are_kept(self):
        for changes, expected in ((dict(remain=890), 89), (dict(remain=0), 0),
                                  (dict(remain=1000), 100), (dict(remain=100, full=100), 100),
                                  (dict(rate=-250), 10), (dict(status='Charging'), 10)):
            with self.subTest(changes=changes):
                self.assertEqual(expected, self.report(**changes).level)

    def test_the_same_report_on_other_ids_is_kept(self):
        for vid, pid in ((0x3537, 0x109C), (0x3537, 0x1098), (0x045E, 0x028E), (0x1234, 0x6701)):
            with self.subTest(vid=vid, pid=pid):
                self.assertEqual(10, self.report(vid=vid, pid=pid).level)


class G7ProXboxModeTests(unittest.TestCase):
    """The same pad in its Xbox mode, 3537:109c: Windows' report there moves.

    The #665 owner's second diagnostics (test build 1) log it over two days as
    remain 700, 700, 400, 1000, 1000, 1000 of full=1000, Discharging, rate=None, with
    GameSir Nexus at 91 % at the last 1000. In PC mode (6701) the report stayed at
    100 of 1000 on all ten reads in the same log, so only that one is refused.
    """

    def test_the_logged_xbox_mode_levels_are_shown(self):
        for remain, expected in ((700, 70), (400, 40), (1000, 100)):
            with self.subTest(remain=remain):
                report = wgi.WgiController(dict(CAPTURED, name='Xbox One Game Controller',
                                                pid=0x109C, remain=remain))
                self.assertEqual(expected, report.level)


class G7ProFusionTests(unittest.TestCase):
    def setUp(self):
        identity.ControllerIdentityTests.setUp(self)
        self.dll.slots = {0: (0, 0)}  # the captured XInput slot: type disconnected, level 0
        for module in (xinput.flydigi, xinput.beitong):
            patcher = mock.patch.object(module, 'read_connected', side_effect=AssertionError('device I/O'))
            patcher.start()
            self.addCleanup(patcher.stop)

    def test_the_constant_10_percent_is_not_shown(self):
        self.reports = [dict(CAPTURED)]
        readings = xinput.XInputProvider().poll()
        # the pad stays visible: one entry, connected, with no level (HeyOkay's review)
        self.assertEqual(1, len(readings), readings)
        [reading] = readings
        self.assertEqual("xinput:0", reading.key)
        self.assertTrue(reading.online)
        self.assertEqual("gamepad", reading.kind)
        self.assertIsNone(reading.level)
        self.assertFalse(reading.charging)

    def test_a_real_level_on_this_identity_is_still_shown(self):
        self.reports = [dict(CAPTURED, remain=890)]
        [reading] = xinput.XInputProvider().poll()
        self.assertEqual((89, False), (reading.level, reading.charging))


if __name__ == '__main__':
    unittest.main()
