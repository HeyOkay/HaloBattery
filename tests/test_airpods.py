"""#40: AirPods from Apple's proximity-pairing advertisement (providers/airpods.py) and the
in-process advertisement watcher's COM plumbing (providers/ble_adverts.py).

No radio is needed: messages are built byte by byte from the documented layout, and the
watcher is replaced by a fake that the test feeds.
"""
import ctypes
import os
import sys
import unittest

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

    def test_the_listener_stops_itself_once_nobody_polls(self):
        self.p.poll()
        idle = FakeWatcher.instances[0].idle
        self.t += A.IDLE_STOP_S - 1
        self.assertFalse(idle())
        self.t += 2
        self.assertTrue(idle())                                      # the type was turned off


class HandlerTest(unittest.TestCase):
    """The COM delegate Windows calls; exercised through its own vtable."""

    def setUp(self):
        self.handler = B._acquire_handler()
        self.addCleanup(B._return_handler, self.handler)

    def call(self, slot, *args, argtypes=()):
        return B._call(self.handler.pointer, slot, *args, argtypes=argtypes)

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
        handler = self.handler
        got = []
        handler.retarget(got.append)
        try:
            self.assertEqual(B.S_OK, self.call(3, None, ctypes.c_void_p(1234),
                                               argtypes=(ctypes.c_void_p, ctypes.c_void_p)))
            self.assertEqual([1234], got)
            handler.retarget(lambda args: 1 / 0)
            self.assertEqual(B.S_OK, self.call(3, None, ctypes.c_void_p(1),
                                               argtypes=(ctypes.c_void_p, ctypes.c_void_p)))
        finally:
            handler.retarget(None)


if __name__ == "__main__":
    unittest.main()
