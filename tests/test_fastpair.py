"""Google Fast Pair earbuds from their battery notification (providers/fastpair.py).

Service data is built from Google's specification (service/provider "Advertising: When not
discoverable" and extensions/batterynotification); the radio is replaced by the fake
watcher of tests/test_airpods.py.
"""
import os
import sys
import unittest

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

from providers import fastpair as F  # noqa: E402
from halo.provider_policy import OPT_IN_PROVIDERS  # noqa: E402
from test_airpods import FakeWatcher  # noqa: E402

FILTER = bytes([0x40]) + bytes.fromhex("0a 1b 2c 3d")      # account key filter, 4 bytes, show UI
SALT = bytes([0x21]) + bytes.fromhex("5e 77")                # salt, 2 bytes


def account_data(*battery, kind=F.T_BATTERY_SHOW):
    out = bytes([0x00]) + FILTER + SALT
    if battery:
        out += bytes([len(battery) << 4 | kind]) + bytes(battery)
    return out


# Heard on this project's test PC on 2026-12-06 from somebody's earbuds two rooms away
# (-90 dBm): filter 00 08 69 80, salt ce 7a, battery "show": left unknown (0xff: the
# charging bit over 0x7f), right 85 %, case 90 %.
LIVE = bytes.fromhex("00 40 00 08 69 80 21 ce 7a 33 ff 55 5a")


class ParseTest(unittest.TestCase):
    def test_a_live_advertisement(self):
        p = F.parse_fast_pair(LIVE)
        self.assertEqual([(None, False), (85, False), (90, False)], p["values"])
        self.assertTrue(p["shown"])

    def test_left_right_case_with_charging_and_unknown(self):
        p = F.parse_fast_pair(account_data(0x55, 0x80 | 64, 0x7F))
        self.assertEqual([(85, False), (64, True), (None, False)], p["values"])
        self.assertTrue(p["shown"])

    def test_the_hide_ui_type_still_carries_the_values(self):
        p = F.parse_fast_pair(account_data(50, 51, 90, kind=F.T_BATTERY_HIDE))
        self.assertEqual([(50, False), (51, False), (90, False)], p["values"])
        self.assertFalse(p["shown"])

    def test_no_battery_field_pairing_mode_or_damage_is_nothing(self):
        self.assertIsNone(F.parse_fast_pair(account_data()))             # account data only
        self.assertIsNone(F.parse_fast_pair(bytes.fromhex("12 34 56")))  # model id, pairing mode
        self.assertIsNone(F.parse_fast_pair(account_data(50, 51, 90)[:-1]))   # cut short
        self.assertIsNone(F.parse_fast_pair(bytes([0x10]) + account_data(50)[1:]))  # version 1
        self.assertIsNone(F.parse_fast_pair(b""))

    def test_a_value_over_100_is_unknown(self):
        self.assertEqual([(None, False)], F.parse_fast_pair(account_data(0x80 | 101))["values"])


class ProviderTest(unittest.TestCase):
    def setUp(self):
        FakeWatcher.instances = []
        self.t = 1000.0
        self.p = F.FastPairProvider(watcher_factory=FakeWatcher, clock=lambda: self.t,
                                    listen_first=0)
        self.p.allow_listening()                                     # the app: the type is on
        self.p.poll()

    def hear(self, data, rssi=-50, address=0x112233445566):
        FakeWatcher.instances[-1].on_advert(address, rssi, data)

    def rows(self):
        return [(s.key, s.name, s.level, s.charging, s.online, s.approx) for s in self.p.poll()]

    def test_off_until_turned_on_and_listens_for_the_fast_pair_service(self):
        self.assertIn("fastpair", OPT_IN_PROVIDERS)
        w = FakeWatcher.instances[0]
        self.assertEqual((None, 0xFE2C), (w.company_id, w.service_uuid16))

    def test_earbuds_and_case_at_full_resolution(self):
        self.hear(account_data(0x55, 0x80 | 64, 0x80 | 37))
        self.assertEqual([("fastpair:earbuds", "Fast Pair earbuds", 64, True, True, ""),
                          ("fastpair:earbuds:case", "Fast Pair earbuds case", 37, True, True, "")],
                         self.rows())

    def test_a_single_battery_is_a_headphone(self):
        self.hear(account_data(72))
        self.assertEqual([("fastpair:headphones", "Fast Pair headphones", 72, False, True, "")],
                         self.rows())

    def test_advertisements_without_batteries_are_only_counted(self):
        self.hear(account_data())
        self.hear(bytes.fromhex("12 34 56"))
        self.assertEqual([], self.rows())
        diag = "\n".join(self.p.diagnostics())
        self.assertIn("advertisement without battery values: 1", diag)
        self.assertIn("pairing-mode advertisement (model id only, no battery): 1", diag)

    def test_weak_signals_are_ignored(self):
        self.hear(account_data(50, 50, 50), rssi=-85)
        self.assertEqual([], self.rows())


if __name__ == "__main__":
    unittest.main()
