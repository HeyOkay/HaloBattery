"""Tests for drop_bluetooth_duplicates() in halo_battery.pyw: one icon per device,
not one per transport. No tray, no hardware.

Run from the repository root:

    python -m unittest discover -s tests
"""
import os
import sys
import unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

from test_hide_rename import hb  # noqa: E402
from providers.base import DeviceStatus  # noqa: E402


def bt(name="Razer Barracuda Pro", level=80):
    return DeviceStatus("bt:" + name, name, level, False, True, "bluetooth", kind="headset")


def dongle(level=None, online=False):
    # what BarracudaProvider returns when the receiver is plugged in but the headset
    # does not answer on it (level None, online False)
    return DeviceStatus("barracuda:053a", "Razer Barracuda Pro (2.4 GHz)", level,
                        False, online, "barracuda", kind="headset")


def keys(results):
    return [st.key for st in results]


class BluetoothDuplicateTests(unittest.TestCase):
    def test_live_hid_reading_drops_the_bluetooth_copy(self):
        out = hb.drop_bluetooth_duplicates([dongle(75, True), bt()], set())
        self.assertEqual(keys(out), ["barracuda:053a"])

    def test_dongle_without_link_keeps_the_bluetooth_reading(self):
        # headset connected to the PC over Bluetooth, its 2.4 GHz receiver still plugged in
        out = hb.drop_bluetooth_duplicates([dongle(None, False), bt()], set())
        self.assertIn("bt:Razer Barracuda Pro", keys(out))

    def test_greyed_hid_entry_keeps_the_bluetooth_reading(self):
        # a mouse switched to its Bluetooth channel: the receiver entry keeps its last
        # value greyed out (online False) for a while
        mouse = DeviceStatus("razer:00b6:1", "Razer DeathAdder V3 Pro", 60, False, False,
                             "razer", kind="mouse")
        out = hb.drop_bluetooth_duplicates([mouse, bt("Razer DeathAdder V3 Pro", 61)], set())
        self.assertIn("bt:Razer DeathAdder V3 Pro", keys(out))

    def test_online_hid_entry_without_level_keeps_the_bluetooth_reading(self):
        out = hb.drop_bluetooth_duplicates([dongle(None, True), bt()], set())
        self.assertIn("bt:Razer Barracuda Pro", keys(out))



def phone_link(level=43, online=True, polling_stale=False, name="Kasparas's S26 Ultra"):
    return DeviceStatus("phone_link:11111111-1111-4111-8111-111111111111", name, level, False,
                        online, "phone_link", kind="phone", polling_stale=polling_stale)


def bt_phone(level=60, online=True, polling_stale=False, name="Kasparas's S26 Ultra"):
    return DeviceStatus("bt:A8D162906B27", name, level, False, online, "bluetooth", kind="phone",
                        polling_stale=polling_stale)


def merged(results):
    out = hb.drop_bluetooth_duplicates(results, set())
    return keys(hb.drop_phone_link_fallbacks(out, set()))


class PhoneFallbackTests(unittest.TestCase):
    PL = "phone_link:11111111-1111-4111-8111-111111111111"
    BT = "bt:A8D162906B27"

    def test_live_phone_link_wins_over_bluetooth(self):
        self.assertEqual(merged([phone_link(), bt_phone()]), [self.PL])

    def test_unreadable_phone_link_falls_back_to_live_bluetooth(self):
        for entry in (phone_link(None, False), phone_link(None, True),
                      phone_link(43, True, polling_stale=True)):
            with self.subTest(level=entry.level, online=entry.online, stale=entry.polling_stale):
                self.assertEqual(merged([entry, bt_phone()]), [self.BT])

    def test_bluetooth_fallback_level_is_shown_as_approximate(self):
        source = bt_phone(60)
        out = hb.drop_phone_link_fallbacks(
            hb.drop_bluetooth_duplicates([phone_link(None, False), source], set()), set())
        self.assertEqual(keys(out), [self.BT])
        self.assertEqual((out[0].level, out[0].approx, out[0].ui_message, out[0].ui_params),
                         (60, "about 60%", "state.approx", {"level": 60}))
        self.assertTrue(hb.is_coarse_reading(out[0]))
        self.assertEqual(hb.device_state(out[0]), "about 60%")
        self.assertEqual(hb.device_state(out[0], language="fr"), "environ 60 %")
        self.assertEqual(source.approx, "")         # the provider's object is not changed

    def test_bluetooth_phone_alone_keeps_its_plain_level(self):
        # Without a Phone Link entry for it, nothing about the Bluetooth phone changes.
        out = hb.drop_phone_link_fallbacks([bt_phone(60)], set())
        self.assertEqual((out[0].level, out[0].approx), (60, ""))

    def test_last_reported_phone_link_keeps_its_marker_while_bluetooth_is_connected(self):
        # Not charging: Phone Link's card is older than five minutes (grey, 42%), and
        # Bluetooth still reports an old 60%. One icon: Phone Link's 42%, still marked
        # as last reported, because a Bluetooth connection says nothing about its age.
        last = phone_link(42, False)
        last.charging_known = False                 # as the provider emits it
        last.ui_message = "state.phone_link_last_reported"
        last.ui_params = {"level": 42}
        out = hb.drop_phone_link_fallbacks(
            hb.drop_bluetooth_duplicates([last, bt_phone(60)], set()), set())
        self.assertEqual(keys(out), [self.PL])
        self.assertEqual((out[0].level, out[0].online, out[0].charging_known,
                          out[0].ui_message, out[0].ui_params),
                         (42, False, False, "state.phone_link_last_reported", {"level": 42}))

    def test_frozen_phone_link_card_past_freshness_limit_stays_last_reported(self):
        # Review of #622: a card admitted at 12% and then left unchanged for 24 hours,
        # beside a connected Bluetooth reading of 80%, must not turn into a current 12%.
        from providers import phone_link as P
        from test_phone_link import NOW, card, snapshot
        now = [NOW]
        identities = {"DeviceMetadatas": {"account": [{"IsLinked": True, "Metadata": {
            "Id": "11111111-1111-4111-8111-111111111111", "Metadata": {
                "DisplayName": "Kasparas's S26 Ultra", "OsName": "Android",
                "ModelName": "test-model"}}}]}}
        frozen = snapshot(card(12, name="Kasparas's S26 Ultra"), identities, modified=NOW)
        provider = P.PhoneLinkProvider(snapshot_reader=lambda: frozen, clock=lambda: now[0])
        first = provider.poll()
        self.assertEqual((first[0].level, first[0].online), (12, True))   # admitted fresh
        now[0] += P.FRESH_CACHE_AGE + 24 * 3600
        polled = provider.poll() + [bt_phone(80)]
        self.assertEqual((polled[0].level, polled[0].online, polled[0].ui_message),
                         (12, False, "state.phone_link_last_reported"))
        out = hb.drop_phone_link_fallbacks(hb.drop_bluetooth_duplicates(polled, set()), set())
        self.assertEqual(keys(out), [self.PL])                  # one icon, not two
        self.assertEqual((out[0].level, out[0].online, out[0].charging_known),
                         (12, False, False))
        self.assertEqual(hb.device_state(out[0]), "12% (last reported by Phone Link)")

    def test_phone_link_stays_when_bluetooth_has_nothing_live(self):
        for copy in (bt_phone(None), bt_phone(60, False), bt_phone(60, polling_stale=True)):
            with self.subTest(level=copy.level, online=copy.online, stale=copy.polling_stale):
                self.assertIn(self.PL, merged([phone_link(None, False), copy]))

    def test_only_the_same_phone_is_replaced(self):
        out = merged([phone_link(None, False), bt_phone(name="Galaxy Tab S9")])
        self.assertEqual(sorted(out), sorted([self.PL, self.BT]))
        # A Bluetooth headset with a matching name is not a phone copy.
        headset = DeviceStatus("bt:headset", "Kasparas's S26 Ultra", 70, False, True,
                               "bluetooth", kind="headset")
        self.assertIn(self.PL, merged([phone_link(None, False), headset]))

    def test_dropping_is_logged_once(self):
        logged = set()
        with self.assertLogs(hb.log, "INFO") as seen:
            for _ in range(3):
                hb.drop_phone_link_fallbacks([phone_link(None, False), bt_phone()], logged)
        self.assertEqual(len([m for m in seen.output if "Phone Link" in m]), 1)


if __name__ == "__main__":
    unittest.main()
