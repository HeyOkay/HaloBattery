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
            # 100 of 1000 is refused on 6701 only; 109c's refused report is 1000/1000
            with self.subTest(vid=vid, pid=pid):
                self.assertEqual(10, self.report(vid=vid, pid=pid).level)


XBOX_MODE = dict(name='Xbox One Game Controller', vid=0x3537, pid=0x109C,
                 status='Discharging', remain=1000, full=1000, rate=None)


class G7ProXboxModeTests(unittest.TestCase):
    """The same pad in its Xbox mode (#665): 1000/1000 on every read at 89 %."""

    def report(self, **changes):
        return wgi.WgiController(dict(XBOX_MODE, **changes))

    def test_captured_placeholder_has_no_level(self):
        report = self.report()
        self.assertTrue(report.placeholder)
        self.assertIsNone(report.level)

    def test_other_values_on_this_identity_are_kept(self):
        for changes, expected in ((dict(remain=890), 89), (dict(remain=100), 10),
                                  (dict(status='Charging'), 100), (dict(rate=-250), 100)):
            with self.subTest(changes=changes):
                self.assertEqual(expected, self.report(**changes).level)

    def test_the_placeholder_on_other_ids_is_kept(self):
        for vid, pid in ((0x3537, 0x6701), (0x3537, 0x109B), (0x045E, 0x02EA)):
            with self.subTest(vid=vid, pid=pid):
                self.assertEqual(100, self.report(vid=vid, pid=pid).level)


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
        self.assertTrue(all(r.level != 10 for r in readings), readings)
        for r in readings:
            self.assertIsNone(r.level)

    def test_the_xbox_mode_placeholder_is_not_shown_as_100(self):
        self.reports = [dict(XBOX_MODE)]
        readings = xinput.XInputProvider().poll()
        self.assertTrue(all(r.level != 100 for r in readings), readings)

    def test_a_real_level_on_this_identity_is_still_shown(self):
        self.reports = [dict(CAPTURED, remain=890)]
        [reading] = xinput.XInputProvider().poll()
        self.assertEqual((89, False), (reading.level, reading.charging))


if __name__ == '__main__':
    unittest.main()
