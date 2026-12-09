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
from unittest import mock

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
        self.block_next = []                # Events: one per 0x3710 call, in call order

        def enum(vid=0):
            self.calls.append(vid)
            seen = self.paths                   # the devices present when the call started
            if vid == 0x3710 and self.block_next:
                self.block_next.pop(0).wait(5)
            elif vid == 0x3710 and self.block is not None:
                self.block.wait(5)
            return [{"path": p, "vendor_id": vid} for p in seen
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

    def wait_for_calls(self, vid, count):
        deadline = time.monotonic() + 5
        while self.calls.count(vid) < count and time.monotonic() < deadline:
            time.sleep(0.001)
        self.assertEqual(count, self.calls.count(vid))

    def test_an_older_refresh_finishing_last_does_not_replace_the_newer_list(self):
        # PR #718 review: two readers of one vendor refresh at once; the older call
        # (dongle only) stalls, the newer one (cable in) caches, then the older returns
        older = threading.Event()
        self.block_next = [older]
        first = threading.Thread(target=hidlist.enumerate, args=(0x3710,), daemon=True)
        first.start()
        self.wait_for_calls(0x3710, 1)
        self.plug(CABLE)
        self.assertEqual(6, len(hidlist.enumerate(0x3710)))       # the newer list
        older.set()
        first.join(5)
        self.assertFalse(first.is_alive())
        self.calls.clear()
        self.assertEqual(6, len(hidlist.enumerate(0x3710)))       # still the newer list,
        self.assertEqual([], self.calls)                          # served from the cache

    def watch_joins(self):
        """An Event that is set once a reader actually waits on a running refresh."""
        joined = threading.Event()

        class Done(threading.Event):
            def wait(self, timeout=None):
                joined.set()
                return super().wait(timeout)

        class Refresh(hidlist._Refresh):
            def __init__(self, *a, **k):
                super().__init__(*a, **k)
                self.done = Done()

        patcher = mock.patch.object(hidlist, "_Refresh", Refresh)
        patcher.start()
        self.addCleanup(patcher.stop)
        return joined

    def test_two_misses_for_the_same_devices_share_one_enumeration(self):
        # PR #718 review: a second reader asking while the same list is being read waits
        # for that call instead of starting another slow one
        gate = threading.Event()
        self.block_next = [gate]
        joined = self.watch_joins()
        results = []
        readers = [threading.Thread(target=lambda: results.append(hidlist.enumerate(0x3710)),
                                    daemon=True) for _ in range(2)]
        readers[0].start()
        self.wait_for_calls(0x3710, 1)
        readers[1].start()
        self.assertTrue(joined.wait(5))                           # the follower is waiting
        self.assertEqual(1, self.calls.count(0x3710))
        gate.set()
        for t in readers:
            t.join(5)
            self.assertFalse(t.is_alive())
        self.assertEqual([3, 3], [len(r) for r in results])
        self.assertEqual(1, self.calls.count(0x3710))

    def test_a_failed_refresh_reaches_the_reader_waiting_on_it(self):
        gate = threading.Event()
        boom = OSError("native transport busy or at capacity")

        def enum(vid=0):
            self.calls.append(vid)
            gate.wait(5)
            raise boom
        hidlist.hid = types.SimpleNamespace(enumerate=enum)
        joined = self.watch_joins()
        errors = []

        def read():
            try:
                hidlist.enumerate(0x3710)
            except OSError as e:
                errors.append(e)
        readers = [threading.Thread(target=read, daemon=True) for _ in range(2)]
        readers[0].start()
        self.wait_for_calls(0x3710, 1)
        readers[1].start()
        self.assertTrue(joined.wait(5))                           # the follower is waiting
        gate.set()
        for t in readers:
            t.join(5)
        self.assertEqual([boom, boom], errors)
        self.assertEqual(1, self.calls.count(0x3710))
        self.assertNotIn(0x3710, hidlist._cache)                  # nothing cached from it

    def test_depends_on(self):
        paths = frozenset(p.lower() for p in STEEL + DONGLE + BLE)
        self.assertEqual(paths, hidlist.depends_on(paths, 0))
        self.assertEqual({p.lower() for p in STEEL + BLE[1:]}, hidlist.depends_on(paths, 0x1038))
        self.assertEqual({p.lower() for p in BLE}, hidlist.depends_on(paths, 0x045E))


if __name__ == "__main__":
    unittest.main()
