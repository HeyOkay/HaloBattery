"""Tests for the hidlist fix, item 8 of the review in #62.

hidapi opens every device it lists to read its attributes, so a collection it could not open
at that moment is missing from the result - with the path set unchanged, so the short list
would be served from the cache until the device is replugged. A result shorter than the
vendor's present interfaces is now re-read: immediately once, then at most every SHORT_RETRY
so that a permanently unopenable collection cannot turn every call into an enumeration.

No hardware: hid.enumerate and interface_paths are stubbed.

Run from the repository root:

    python -m unittest discover -s tests
"""
import os
import sys
import threading
import time
import types
import unittest

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))

from providers import hidlist  # noqa: E402

VID = 0x1532
PATHS = frozenset("\\?\hid#vid_1532&pid_0000&col%d#{abcd}" % i for i in range(10))
ALL = sorted(PATHS)


class HidlistTest(unittest.TestCase):
    def setUp(self):
        self._saved = (hidlist.hid, hidlist.interface_paths, hidlist.SHORT_RETRY)
        self.enumerations = 0
        self.script = []

        def enum(vid=0):
            self.enumerations += 1
            got = self.script.pop(0) if self.script else ALL[:9]
            return [{"path": p, "product_id": vid} for p in got]

        hidlist.hid = types.SimpleNamespace(enumerate=enum)
        hidlist.interface_paths = lambda: PATHS
        hidlist._cache.clear()
        hidlist._short_at.clear()
        hidlist._stats.update({"hidapi": 0, "cached": 0, "skipped": 0, "short": 0})

    def tearDown(self):
        hidlist.hid, hidlist.interface_paths, hidlist.SHORT_RETRY = self._saved

    def test_a_short_list_is_re_read_and_the_missing_collection_comes_back(self):
        self.script = [ALL[:9], ALL]
        self.assertEqual(len(hidlist.enumerate(VID)), 9)
        self.assertEqual(len(hidlist.enumerate(VID)), 10)        # retried, complete now
        self.assertEqual(self.enumerations, 2)

    def test_a_permanently_short_list_is_re_read_once_then_rate_limited(self):
        self.script = [ALL[:9]]                                  # always short
        self.assertEqual(len(hidlist.enumerate(VID)), 9)
        self.assertEqual(len(hidlist.enumerate(VID)), 9)         # the immediate retry
        hidlist.SHORT_RETRY = 3600.0
        self.assertEqual(len(hidlist.enumerate(VID)), 9)         # rate-limited, served cached
        self.assertEqual(self.enumerations, 2)

    def test_a_complete_list_is_still_cached(self):
        self.script = [ALL]
        self.assertEqual(len(hidlist.enumerate(VID)), 10)
        self.assertEqual(len(hidlist.enumerate(VID)), 10)
        self.assertEqual(self.enumerations, 1)

    def test_paths_for_counts_the_vendors_present_interfaces(self):
        self.assertEqual(len(hidlist.paths_for(PATHS, VID)), 10)
        self.assertEqual(hidlist.paths_for(PATHS, 0x054C), [])

    def test_the_short_retry_is_well_clear_of_the_poll_interval(self):
        self.assertGreaterEqual(self._saved[2], 10.0)


# #660: plugging a Pulsar mouse's cable in froze the SteelSeries headset's icon as well.
# hidapi opens every HID device to build any list, a device Windows is still setting up can
# hold that call for seconds, and every reader's list was re-read on any device change.
STEEL = ["\\?\\hid#vid_1038&pid_227e&mi_03&col01#{abcd}",
         "\\?\\hid#vid_1038&pid_227e&mi_05#{abcd}"]
DONGLE = ["\\?\\hid#vid_3710&pid_5502&mi_01&col0%d#{abcd}" % i for i in range(1, 4)]
CABLE = ["\\?\\hid#vid_3710&pid_3524&mi_01&col0%d#{abcd}" % i for i in range(1, 4)]
BLE = ["\\?\\hid#{00001812-0000-1000-8000-00805f9b34fb}_dev_vid&02045e_pid&0b13#{abcd}",
       "\\?\\bthledevice#dev_a1b2c3d4e5f6#{abcd}"]


class PerVendorCacheTest(unittest.TestCase):
    def setUp(self):
        self._saved = (hidlist.hid, hidlist.interface_paths)
        self.paths = frozenset(p.lower() for p in STEEL + DONGLE)
        self.calls = []
        self.block = None                   # an Event the 0x3710 enumeration waits on

        def enum(vid=0):
            self.calls.append(vid)
            if vid == 0x3710 and self.block is not None:
                self.block.wait(5)
            return [{"path": p, "vendor_id": vid} for p in self.paths
                    if vid == 0 or vid in hidlist._path_vids(p)]

        hidlist.hid = types.SimpleNamespace(enumerate=enum)
        hidlist.interface_paths = lambda: self.paths
        hidlist._cache.clear()
        hidlist._short_at.clear()

    def tearDown(self):
        hidlist.hid, hidlist.interface_paths = self._saved

    def plug(self, paths):
        self.paths = self.paths | {p.lower() for p in paths}

    def test_another_vendors_device_arriving_keeps_this_vendors_list_cached(self):
        hidlist.enumerate(0x1038)
        hidlist.enumerate(0x3710)
        self.calls.clear()
        self.plug(CABLE)                                         # the mouse's cable goes in
        self.assertEqual(2, len(hidlist.enumerate(0x1038)))       # the headset's: from the cache
        self.assertEqual([], self.calls)
        self.assertEqual(6, len(hidlist.enumerate(0x3710)))       # the mouse's: read again
        self.assertEqual([0x3710], self.calls)

    def test_this_vendors_own_interfaces_changing_reads_its_list_again(self):
        hidlist.enumerate(0x3710)
        self.paths = frozenset(p.lower() for p in STEEL + CABLE)   # dongle out, cable in
        self.assertEqual(sorted(p.lower() for p in CABLE),
                         sorted(d["path"] for d in hidlist.enumerate(0x3710)))
        self.assertEqual([0x3710, 0x3710], self.calls)

    def test_a_path_that_names_no_vendor_reads_every_vendors_list_again(self):
        hidlist.enumerate(0x1038)
        self.plug(BLE[1:])                                        # a Bluetooth LE device: anyone's
        hidlist.enumerate(0x1038)
        self.assertEqual([0x1038, 0x1038], self.calls)

    def test_the_list_of_everything_is_read_again_on_any_change(self):
        hidlist.enumerate(0)
        self.plug(CABLE)
        hidlist.enumerate(0)
        self.assertEqual([0, 0], self.calls)

    def test_a_held_up_enumeration_does_not_hold_back_the_cached_vendors(self):
        hidlist.enumerate(0x1038)
        self.plug(CABLE)
        self.block = threading.Event()
        stuck = threading.Thread(target=hidlist.enumerate, args=(0x3710,), daemon=True)
        stuck.start()
        while 0x3710 not in self.calls:                           # inside hidapi, waiting
            time.sleep(0.001)
        started = time.monotonic()
        self.assertEqual(2, len(hidlist.enumerate(0x1038)))       # meanwhile: at once
        self.assertLess(time.monotonic() - started, 0.5)
        self.assertTrue(stuck.is_alive())
        self.block.set()
        stuck.join(5)
        self.assertFalse(stuck.is_alive())
        self.assertEqual(6, len(hidlist.enumerate(0x3710)))       # and its result is cached
        self.assertEqual(1, self.calls.count(0x3710))

    def test_depends_on(self):
        paths = frozenset(p.lower() for p in STEEL + DONGLE + BLE)
        self.assertEqual(paths, hidlist.depends_on(paths, 0))
        self.assertEqual({p.lower() for p in STEEL + BLE[1:]}, hidlist.depends_on(paths, 0x1038))
        self.assertEqual({p.lower() for p in BLE}, hidlist.depends_on(paths, 0x045E))


if __name__ == "__main__":
    unittest.main()
