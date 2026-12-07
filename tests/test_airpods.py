"""#40: AirPods from Apple's proximity-pairing advertisement (providers/airpods.py) and the
in-process advertisement watcher's COM plumbing (providers/ble_adverts.py).

No radio is needed: messages are built byte by byte from the documented layout, and the
watcher is replaced by a fake that the test feeds.
"""
import ctypes
import os
import sys
import unittest
from unittest import mock

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))

from providers import airpods as A  # noqa: E402
from providers import ble_adverts as B  # noqa: E402
from halo.provider_policy import OPT_IN_PROVIDERS  # noqa: E402

# The start of a real AirPods 3 advertisement captured on this project's test PC (#40):
# 07 19 01 13 20 2b 98 8f; the remaining bytes (lid, colour, encrypted part) are zeros here.
CAPTURE = bytes.fromhex("07 19 01 13 20 2b 98 8f") + bytes(19)


def message(model=0x2013, status=0x2B, pods=0x98, flags=0x8F, prefix=0x01, length=0x19):
    body = bytes([prefix, model & 0xFF, model >> 8, status, pods, flags]) + bytes(length - 6)
    return bytes([0x07, length]) + body


class ParseTest(unittest.TestCase):
    def test_the_captured_airpods_3(self):
        p = A.parse_proximity(CAPTURE)
        self.assertEqual("AirPods 3", p["model"])
        # status bit 5 set: the left earbud broadcasts, so it is the low nibble
        self.assertEqual((80, 90, None), (p["left"], p["right"], p["case"]))
        self.assertEqual((False, False, False),
                         (p["left_charging"], p["right_charging"], p["case_charging"]))
        self.assertEqual((True, True), (p["left_in_ear"], p["right_in_ear"]))   # 0x2B: both in ears

    def test_the_right_earbud_broadcasting_swaps_the_nibbles_and_charge_bits(self):
        p = A.parse_proximity(message(status=0x0B, pods=0x47, flags=0x16))
        self.assertEqual((40, 70), (p["left"], p["right"]))
        self.assertEqual((False, True), (p["left_charging"], p["right_charging"]))  # primary = right
        self.assertEqual(60, p["case"])

    def test_case_and_charging_bits(self):
        p = A.parse_proximity(message(status=0x75, pods=0x55, flags=0x73))
        self.assertEqual((50, 50, 30), (p["left"], p["right"], p["case"]))
        self.assertEqual((True, True, True),
                         (p["left_charging"], p["right_charging"], p["case_charging"]))
        self.assertTrue(p["in_case"])

    def test_level_nibbles(self):
        for nibble, level in ((0x0, 0), (0x9, 90), (0xA, 100), (0xB, None), (0xE, None), (0xF, None)):
            with self.subTest(nibble=nibble):
                p = A.parse_proximity(message(pods=nibble, flags=0x80 | nibble))
                self.assertEqual(level, p["left"])
                self.assertEqual(level, p["case"])

    def test_the_pairing_message_may_follow_another_one(self):
        nearby = bytes.fromhex("10 05 01 18 00 00 00")       # a Nearby Info message first
        self.assertEqual(80, A.parse_proximity(nearby + CAPTURE)["left"])

    def test_anything_else_is_refused(self):
        self.assertIsNone(A.parse_proximity(b""))
        self.assertIsNone(A.parse_proximity(bytes.fromhex("10 05 01 18 00 00 00")))
        self.assertIsNone(A.parse_proximity(CAPTURE[:20]))                  # cut short
        self.assertIsNone(A.parse_proximity(message(length=0x12)))           # other length
        self.assertIsNone(A.parse_proximity(message(prefix=0x00)))           # pairing mode
        self.assertIsNone(A.parse_proximity(message(model=0x200A))["model"])  # AirPods Max: not here


class FakeWatcher:
    instances = []

    def __init__(self, company_id, on_advert, service_uuid16=None):
        self.company_id, self.on_advert = company_id, on_advert
        self.service_uuid16 = service_uuid16
        self.status, self.error, self.heard = "started", None, 0
        self.alive = True
        self.idle = None
        self.stopped = False
        FakeWatcher.instances.append(self)

    def start(self):
        return self

    def wait_started(self, timeout):
        return True

    def stop(self):
        self.stopped = True


class ProviderTest(unittest.TestCase):
    def setUp(self):
        FakeWatcher.instances = []
        self.t = 1000.0
        self.p = A.AirPodsProvider(watcher_factory=FakeWatcher, clock=lambda: self.t, listen_first=0)
        self.p.allow_listening()                                     # the app: the type is on

    def hear(self, data, rssi=-50, address=0xAABBCCDDEEFF):
        FakeWatcher.instances[-1].on_advert(address, rssi, data)

    def rows(self):
        return [(s.key, s.name, s.level, s.charging, s.online) for s in self.p.poll()]

    def test_off_until_turned_on(self):
        self.assertIn("airpods", OPT_IN_PROVIDERS)

    def test_listens_for_apple_only_and_shows_the_weaker_earbud(self):
        self.assertEqual([], self.rows())                    # the first poll starts listening
        self.assertEqual(A.APPLE, FakeWatcher.instances[0].company_id)
        self.hear(CAPTURE)
        [buds] = self.p.poll()
        self.assertEqual(("airpods:2013", "AirPods 3", 80, False, True, "headset", "about 80%"),
                         (buds.key, buds.name, buds.level, buds.charging, buds.online, buds.kind,
                          buds.approx))
        self.assertEqual(("state.approx", {"level": 80}), (buds.ui_message, buds.ui_params))

    def test_the_case_is_an_entry_of_its_own_and_stays_greyed_while_the_earbuds_are_out(self):
        self.p.poll()
        self.hear(message(status=0x75, pods=0x99, flags=0x76))     # both in the open case, charging
        self.assertEqual([("airpods:2013", "AirPods 3", 90, True, True),
                          ("airpods:2013:case", "AirPods 3 case", 60, True, True)], self.rows())
        self.t += 30
        self.hear(CAPTURE)                                          # in the ears: no case level
        self.assertEqual([("airpods:2013", "AirPods 3", 80, False, True),
                          ("airpods:2013:case", "AirPods 3 case", 60, False, False)], self.rows())

    def test_a_pair_too_far_away_is_ignored(self):
        self.p.poll()
        self.hear(CAPTURE, rssi=-80)
        self.assertEqual([], self.rows())
        self.assertTrue(any("weaker than -70 dBm" in line for line in self.p.diagnostics()))

    def test_of_two_pairs_of_one_model_the_closer_one_wins(self):
        self.p.poll()
        self.hear(message(pods=0x33), rssi=-60, address=1)          # someone else's, 30 %
        self.hear(message(pods=0x88), rssi=-45, address=2)          # yours, 80 %
        self.hear(message(pods=0x22), rssi=-62, address=1)          # theirs again: ignored
        self.assertEqual(80, self.p.poll()[0].level)
        self.hear(message(pods=0x77), rssi=-50, address=2)          # yours, a little weaker now
        self.assertEqual(70, self.p.poll()[0].level)

    def test_unknown_models_are_not_guessed(self):
        self.p.poll()
        self.hear(message(model=0x200A))                             # AirPods Max: one battery
        self.assertEqual([], self.rows())
        self.assertTrue(any("0x200A" in line for line in self.p.diagnostics()))

    def test_silence_greys_then_drops_and_never_keeps_a_charging_flag(self):
        self.p.poll()
        self.hear(message(status=0x75, pods=0x99, flags=0x76))
        self.t += A.FRESH_S + 1
        self.assertEqual([("airpods:2013", "AirPods 3", 90, False, False),
                          ("airpods:2013:case", "AirPods 3 case", 60, False, False)], self.rows())
        self.t += A.KEEP_S
        self.assertEqual([], self.rows())

    def test_a_failed_listener_is_retried_after_a_minute(self):
        self.p.poll()
        w = FakeWatcher.instances[0]
        w.alive, w.status, w.error = False, "aborted", "the watcher is aborted (Bluetooth off?)"
        self.assertEqual([], self.rows())
        self.assertEqual(1, len(FakeWatcher.instances))              # not at once
        self.assertTrue(any("aborted" in line for line in self.p.diagnostics()))
        self.t += A.RETRY_S + 1
        self.p.poll()
        self.assertEqual(2, len(FakeWatcher.instances))

    # ---- #699 review: two pairs, the shared diagnostics, turning the type off

    def test_a_new_winning_pair_does_not_inherit_the_previous_pairs_case(self):
        self.p.poll()
        self.hear(message(status=0x75, pods=0x99, flags=0x01), rssi=-60, address=1)  # A: case 10 %
        self.assertIn(("airpods:2013:case", "AirPods 3 case", 10, False, True), self.rows())
        self.hear(message(pods=0x88), rssi=-50, address=2)          # B, closer, says no case
        self.assertEqual([("airpods:2013", "AirPods 3", 80, False, True)], self.rows())
        self.t += A.FRESH_S + 1                                      # greyed: still B's, no case
        self.assertEqual([("airpods:2013", "AirPods 3", 80, False, False)], self.rows())
        self.hear(message(status=0x75, pods=0x88, flags=0x04), rssi=-50, address=2)
        self.assertIn(("airpods:2013:case", "AirPods 3 case", 40, False, True), self.rows())

    def test_the_diagnostics_show_decoded_values_but_no_address_or_raw_bytes(self):
        self.p.poll()
        self.hear(CAPTURE, rssi=-52, address=0xA1B2C3D4E5F6)
        self.p.poll()
        diag = "\n".join(self.p.diagnostics())
        self.assertIn("AirPods 3 -52 dBm", diag)
        self.assertIn("left 80%, right 90%, case ?", diag)
        for secret in ("a1b2c3d4e5f6", "a1:b2", CAPTURE.hex(" "), CAPTURE.hex(), "20 2b 98 8f"):
            self.assertNotIn(secret, diag.lower())

    def test_stop_listening_stops_the_watcher_forgets_readings_and_drops_late_events(self):
        self.p.poll()
        old = FakeWatcher.instances[0]
        self.hear(message(status=0x75, pods=0x99, flags=0x76))
        self.assertEqual(2, len(self.rows()))
        self.p.stop_listening()                                      # the type was turned off
        self.assertTrue(old.stopped)
        old.on_advert(0xAABBCCDDEEFF, -50, CAPTURE)                   # already on its way
        self.p.allow_listening()
        self.assertEqual([], self.rows())                            # turned on again: nothing kept
        self.assertEqual(1, len(FakeWatcher.instances))              # the old one has not ended
        self.assertTrue(any("still stopping" in line for line in self.p.diagnostics()))
        old.alive = False
        self.assertEqual([], self.rows())
        self.assertEqual(2, len(FakeWatcher.instances))              # now a new one listens
        old.on_advert(0xAABBCCDDEEFF, -50, CAPTURE)                   # still not let in
        self.assertEqual([], self.rows())
        self.hear(CAPTURE)                                           # the new watcher's
        self.assertEqual([("airpods:2013", "AirPods 3", 80, False, True)], self.rows())
        self.p.stop_listening()
        self.p.stop_listening()                                      # again: harmless
        self.assertTrue(FakeWatcher.instances[1].stopped)

    def test_listening_is_off_until_the_app_allows_it(self):
        p = A.AirPodsProvider(watcher_factory=FakeWatcher, clock=lambda: self.t, listen_first=0)
        self.assertEqual([], p.poll())
        self.assertEqual([], FakeWatcher.instances)
        self.assertTrue(any("turned off" in line for line in p.diagnostics()))

    def test_a_poll_claimed_before_the_type_was_turned_off_but_run_after_starts_nothing(self):
        # HeyOkay's second #699 review: the scheduler claims the job, releases its lock, the
        # user turns the type off, and only then does the worker enter poll()
        self.p.stop_listening()
        self.assertEqual([], self.rows())
        self.assertEqual([], FakeWatcher.instances)
        self.p.poll()                                                # and again, still off
        self.assertEqual([], FakeWatcher.instances)

    def test_a_poll_already_running_when_the_type_is_turned_off_starts_nothing(self):
        began_with = self.p._generation                              # the poll has begun ...
        self.p.stop_listening()                                      # ... the user turns it off
        self.assertFalse(self.p._ensure_watcher(began_with))         # ... and the poll goes on
        self.assertEqual([], FakeWatcher.instances)

    def test_off_and_on_again_during_a_poll_starts_no_listener_tied_to_the_old_state(self):
        began_with = self.p._generation                              # the poll has begun ...
        self.p.stop_listening()
        self.p.allow_listening()                                     # ... off and on again
        self.assertFalse(self.p._ensure_watcher(began_with))         # its callbacks would be stale
        self.assertEqual([], FakeWatcher.instances)
        self.p.poll()                                                # the next poll starts one ...
        self.hear(CAPTURE)                                           # ... whose events count
        self.assertEqual([("airpods:2013", "AirPods 3", 80, False, True)], self.rows())

    def test_the_listener_stops_itself_once_nobody_polls(self):
        self.p.poll()
        idle = FakeWatcher.instances[0].idle
        self.t += A.IDLE_STOP_S - 1
        self.assertFalse(idle())
        self.t += 2
        self.assertTrue(idle())                                      # the type was turned off


class HandlerTest(unittest.TestCase):
    """The COM delegate Windows calls; exercised through its own vtable. Watchers are stood
    in for by other handler objects: real COM objects with an IUnknown of their own."""

    def setUp(self):
        self.handler = B._acquire_handler()
        self.addCleanup(B._return_handler, self.handler)

    def call(self, slot, *args, argtypes=()):
        return B._call(self.handler.pointer, slot, *args, argtypes=argtypes)

    @staticmethod
    def invoke(handler, sender, args):
        return B._call(handler.pointer, 3, ctypes.c_void_p(sender), ctypes.c_void_p(args),
                       argtypes=(ctypes.c_void_p, ctypes.c_void_p))

    def test_the_delegate_iid_follows_the_winrt_rule(self):
        self.assertEqual(B.RECEIVED_HANDLER_IID.strip("{}").lower(),
                         str(B.pinterface_iid(B.RECEIVED_HANDLER_SIGNATURE)))

    def test_query_interface(self):
        for iid, ok in ((B.IID_IUnknown, True), (B.IID_IAgileObject, True),
                        (B.IID_ReceivedHandler, True), (B.IID_IBuffer, False)):
            out = ctypes.c_void_p()
            hr = self.call(0, ctypes.byref(iid), ctypes.byref(out),
                           argtypes=(ctypes.POINTER(B.GUID), ctypes.POINTER(ctypes.c_void_p)))
            self.assertEqual((B.S_OK if ok else B.E_NOINTERFACE, bool(out.value)), (hr, ok))
            if ok:
                B._release(out.value)

    def test_invoke_reaches_the_current_target_and_swallows_its_errors(self):
        handler, watcher = self.handler, B._ReceivedHandler()
        got = []
        handler.retarget(got.append, B._identity(watcher.pointer))
        try:
            self.assertEqual(B.S_OK, self.invoke(handler, watcher.pointer, 1234))
            self.assertEqual([1234], got)
            handler.retarget(lambda args: 1 / 0, B._identity(watcher.pointer))
            self.assertEqual(B.S_OK, self.invoke(handler, watcher.pointer, 1))
        finally:
            handler.retarget(None)

    def test_a_target_without_a_watcher_serves_nobody(self):
        got = []
        self.handler.retarget(got.append)                  # no sender identity given
        self.invoke(self.handler, B._ReceivedHandler().pointer, 5)
        self.assertEqual([], got)

    def test_a_reused_handler_drops_late_events_from_the_watcher_it_served_before(self):
        # ahmedkhursheed23's sequence on #699: a stopped watcher's handler goes back to the
        # pool, a new watcher reuses it, and an event from the stopped watcher arrives late.
        t = [100.0]
        old_watcher, new_watcher = B._ReceivedHandler(), B._ReceivedHandler()
        with mock.patch.object(B, "_idle_handlers", []), mock.patch.object(B, "_now", lambda: t[0]):
            handler = B._acquire_handler()
            got_old, got_new = [], []
            handler.retarget(got_old.append, B._identity(old_watcher.pointer))
            self.invoke(handler, old_watcher.pointer, 11)
            B._return_handler(handler)                     # the old watcher stopped
            self.invoke(handler, old_watcher.pointer, 12)  # late, while in the pool
            self.assertIsNot(handler, B._acquire_handler())  # still resting: a new one instead
            t[0] += B.REUSE_AFTER_S
            self.assertIs(handler, B._acquire_handler())     # rested: reused
            handler.retarget(got_new.append, B._identity(new_watcher.pointer))
            self.invoke(handler, old_watcher.pointer, 13)  # the old watcher's, later still
            self.invoke(handler, new_watcher.pointer, 14)
            handler.retarget(None)
        self.assertEqual([11], got_old)
        self.assertEqual([14], got_new)
        self.assertEqual(1, handler.stray)

    def test_identity_is_the_iunknown_of_the_object(self):
        watcher = B._ReceivedHandler()
        self.assertEqual(watcher.pointer, B._identity(watcher.pointer))
        self.assertEqual(0, B._identity(0))


if __name__ == "__main__":
    unittest.main()
