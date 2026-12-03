"""Synthetic Phone Link cache tests; never read linked-device/private data."""
import json
import math
from pathlib import Path
import shutil
import unittest
from unittest import mock

import _sandbox
from providers import phone_link as P

_sandbox.install_guards()

ONE = "11111111-1111-4111-8111-111111111111"
TWO = "22222222-2222-4222-8222-222222222222"
NOW = 1800000000.0


def identity(name="Tablet", ident=ONE, os_name="Android", linked=True):
    return {"IsLinked": linked, "Metadata": {"Id": ident, "Metadata": {
        "DisplayName": name, "OsName": os_name, "ModelName": "test-model"}}}


def metadata(*entries):
    return {"DeviceMetadatas": {"shared-account-not-a-device": list(entries)}}


def card(level=46, *, name="Tablet", charging=False):
    label = f"Battery {level}% remaining" + (", charging" if charging else "")
    columns = [{"type": "Column"} for _ in range(8)]
    columns[4]["items"] = [{"type": "Image", "tooltip": label}]
    columns[6]["items"] = [{"type": "Container", "tooltip": label}]
    return {"type": "AdaptiveCard", "speak": name + " - Connected to your PC",
            "body": [{} for _ in range(5)] + [{"type": "ColumnSet", "columns": columns},
                {"type": "Container", "text": "PRIVATE-NOTIFICATION Battery 99% remaining",
                 "url": "https://private.invalid/DO-NOT-READ"}]}


def status_icon(rgb=(108, 202, 95), size=40):
    """A filled disc like Phone Link's connected status icon, as a PNG data URL."""
    import base64
    import io
    from PIL import Image, ImageDraw
    image = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    ImageDraw.Draw(image).ellipse((4, 4, size - 5, size - 5), fill=rgb + (255,))
    stream = io.BytesIO()
    image.save(stream, "PNG")
    return "data:image/png;base64," + base64.b64encode(stream.getvalue()).decode()


def localized(label, text, *, name="Tablet", connected="Verbunden mit Ihrem PC", icon=None):
    """A non-English card: battery row in another language, green connected icon."""
    value = card(name=name)
    value["speak"] = name + " - " + connected
    columns = value["body"][5]["columns"]
    columns[1]["items"] = [{"type": "Image", "tooltip": connected,
                            "url": status_icon() if icon is None else icon}]
    columns[4]["items"][0]["tooltip"] = label
    columns[6]["items"][0]["tooltip"] = label
    columns[6]["items"][0]["items"] = [{"type": "TextBlock", "text": text}]
    return value


def snapshot(value=None, identities=None, modified=NOW):
    return P.CacheSnapshot(value if value is not None else card(),
                           identities if identities is not None else metadata(identity()), modified)


class PhoneLinkTests(unittest.TestCase):
    def poll(self, value):
        provider = P.PhoneLinkProvider(snapshot_reader=lambda: value, clock=lambda: NOW)
        return provider.poll(), provider

    def test_only_selected_second_entry_gets_its_per_device_key(self):
        values, _ = self.poll(snapshot(identities=metadata(identity("Phone", TWO), identity(),
                                                         identity("PC", os_name="Windows"))))
        self.assertEqual([(s.key, s.name, s.level, s.kind, s.online) for s in values],
                         [("phone_link:" + ONE, "Tablet", 46, "phone", True)])

    def test_zero_and_full_are_valid_without_inventing_charging(self):
        for level in (0, 46, 100):
            values, _ = self.poll(snapshot(card(level)))
            self.assertEqual(values[0].level, level)
            self.assertFalse(values[0].charging)
            self.assertFalse(values[0].charging_known)
        values, _ = self.poll(snapshot(card(100, charging=True)))
        self.assertTrue(values[0].charging)
        self.assertTrue(values[0].charging_known)

    def test_expired_connected46_is_unknown_offline_identity_not_a_percentage(self):
        for modified in (NOW - P.INITIAL_CACHE_MAX_AGE - 1, NOW - 32 * 86400, NOW + 6):
            values, provider = self.poll(snapshot(modified=modified))
            self.assertEqual(len(values), 1)
            value = values[0]
            self.assertEqual((value.key, value.level, value.online, value.charging_known),
                             ("phone_link:" + ONE, None, False, False))
            self.assertEqual(value.ui_message, "state.phone_link_stale")
            self.assertFalse(value.polling_stale)
            self.assertNotIn("46", value.approx)
            self.assertNotIn("PRIVATE", " ".join(provider.diagnostics()))

    def test_unchanged_file_retains_level_without_becoming_a_fresh_measurement(self):
        now = [NOW]
        provider = P.PhoneLinkProvider(snapshot_reader=lambda: snapshot(), clock=lambda: now[0])
        self.assertEqual(provider.poll()[0].level, 46)
        now[0] += 301
        for elapsed in (0, 4 * 3600, 24 * 3600):
            now[0] += elapsed
            status = provider.poll()[0]
            self.assertEqual(status.level, 46)
            self.assertFalse(status.online)
            self.assertFalse(status.charging)
            self.assertFalse(status.charging_known)
            self.assertFalse(status.polling_paused)
            self.assertEqual(status.ui_message, "state.phone_link_last_reported")
            self.assertEqual(status.approx, "")
        other = P.PhoneLinkProvider(snapshot_reader=lambda: snapshot(), clock=lambda: now[0])
        self.assertIsNone(other.poll()[0].level, "an old cache must not seed a new session")

    def test_initial_cache_age_boundaries_keep_recent_last_reported_level(self):
        for age, online, level in ((300, True, 46), (301, False, 46),
                                    (10800, False, 46), (10801, False, None)):
            with self.subTest(age=age):
                values, _ = self.poll(snapshot(modified=NOW-age))
                self.assertEqual((values[0].level, values[0].online), (level, online))

    def test_old_changed_signature_cannot_borrow_previous_admission(self):
        changes = [snapshot(card(12)), snapshot(card(charging=True)),
                   snapshot(modified=NOW+1),
                   snapshot(card(name="Phone"), metadata(identity("Phone", TWO)))]
        for changed in changes:
            now = [NOW]; current = [snapshot()]
            provider = P.PhoneLinkProvider(snapshot_reader=lambda: current[0], clock=lambda: now[0])
            self.assertEqual(provider.poll()[0].level, 46)
            now[0] += 4*3600; current[0] = changed
            self.assertIsNone(provider.poll()[0].level)
            current[0] = snapshot()
            self.assertIsNone(provider.poll()[0].level, "a rejected selection must clear prior admission")

    def test_missing_invalid_and_unlinked_cache_clear_retention(self):
        invalid = [None, snapshot(identities=metadata(identity(linked=False))),
                   snapshot(identities=metadata(identity(), identity(ident=TWO))),
                   snapshot(card("oops")), snapshot(modified=math.nan), snapshot(modified=NOW+6)]
        for value in invalid:
            now = [NOW]; current = [snapshot()]
            provider = P.PhoneLinkProvider(snapshot_reader=lambda: current[0], clock=lambda: now[0])
            provider.poll(); current[0] = value; provider.poll()
            current[0] = snapshot(); now[0] += 4*3600
            self.assertIsNone(provider.poll()[0].level)
        reader = mock.Mock(side_effect=[snapshot(), OSError("locked"), snapshot()])
        now = [NOW]; provider = P.PhoneLinkProvider(snapshot_reader=reader, clock=lambda: now[0])
        provider.poll(); provider.poll(); now[0] += 4*3600
        self.assertIsNone(provider.poll()[0].level)

    def test_selection_changes_never_transfer_level_or_key(self):
        current = [snapshot()]
        provider = P.PhoneLinkProvider(snapshot_reader=lambda: current[0], clock=lambda: NOW)
        first = provider.poll()[0]
        current[0] = snapshot(card(12, name="Phone"), metadata(identity("Phone", TWO)),
                              NOW - P.INITIAL_CACHE_MAX_AGE - 1)
        second = provider.poll()[0]
        self.assertNotEqual(first.key, second.key)
        self.assertEqual(second.name, "Phone")
        self.assertIsNone(second.level)
        current[0] = snapshot(card(12, name="Phone"), metadata(identity("Phone", TWO)))
        self.assertEqual(provider.poll()[0].level, 12)

    def test_name_change_preserves_uuid_key(self):
        a, _ = self.poll(snapshot())
        b, _ = self.poll(snapshot(card(name="Renamed"), metadata(identity("Renamed"))))
        self.assertEqual(a[0].key, b[0].key)

    def test_shared_or_invalid_identity_and_unlinked_pc_never_become_a_phone(self):
        cases = [metadata(identity(), identity(ident=TWO)), metadata(identity(os_name="Windows")),
                 metadata(identity(os_name=None)), metadata(identity(linked=1)),
                 metadata(identity(linked=False)), metadata(identity(ident="not-a-uuid")),
                 metadata(identity(ident="00000000-0000-0000-0000-000000000000")),
                 metadata(identity(name="Other")), {"DeviceMetadatas": []}]
        for identities in cases:
            with self.subTest(identities=identities):
                self.assertEqual(self.poll(snapshot(identities=identities))[0], [])

    def test_duplicate_identical_registration_is_one_identity(self):
        values, _ = self.poll(snapshot(identities=metadata(identity(), identity())))
        self.assertEqual(len(values), 1)

    def test_regional_space_before_percent_is_read(self):
        # Phone Link formats the number with the Windows region; lt-LT, fr-FR,
        # de-DE and others write "52 %" (space, no-break or narrow no-break).
        for space in (" ", "\u00a0", "\u202f"):
            for charging in (False, True):
                with self.subTest(space=repr(space), charging=charging):
                    value = card()
                    label = f"Battery 52{space}% remaining" + (", charging" if charging else "")
                    for index in (4, 6):
                        value["body"][5]["columns"][index]["items"][0]["tooltip"] = label
                    values, _ = self.poll(snapshot(value))
                    self.assertEqual((values[0].level, values[0].online), (52, True))
                    self.assertEqual(values[0].charging, charging)
                    self.assertEqual(values[0].charging_known, charging)

    def test_percent_sign_before_number_and_arabic_percent_are_read(self):
        # Windows regional formats for 24%: tr-TR "%24", eu-ES "% 24",
        # ur-IN/ar-SO "24\u066a" (Arabic percent sign).
        for text in ("%52", "% 52", "%\u00a052", "52\u066a", "52 \u066a", "\u066a52"):
            with self.subTest(text=text):
                value = card()
                for index in (4, 6):
                    value["body"][5]["columns"][index]["items"][0]["tooltip"] = \
                        f"Battery {text} remaining, charging"
                values, _ = self.poll(snapshot(value))
                self.assertEqual((values[0].level, values[0].charging, values[0].charging_known),
                                 (52, True, True))

    def test_power_saving_keeps_level_with_charging_unknown(self):
        for text in ("52%", "52 %", "%52"):
            with self.subTest(text=text):
                value = card()
                for index in (4, 6):
                    value["body"][5]["columns"][index]["items"][0]["tooltip"] = \
                        f"Battery {text} remaining, power saving"
                values, _ = self.poll(snapshot(value))
                self.assertEqual((values[0].level, values[0].online), (52, True))
                self.assertFalse(values[0].charging)
                self.assertFalse(values[0].charging_known)

    def test_any_language_level_is_read_with_charging_unknown(self):
        cases = (("Akku: 52 % verbleibend", "52 %", "Verbunden mit Ihrem PC"),
                 ("\u7535\u6c60\u5269\u4f59 52%", "52%", "\u5df2\u8fde\u63a5\u5230\u4f60\u7684\u7535\u8111"),
                 ("\u7535\u6c60\u5269\u4f59 52%\uff0c\u6b63\u5728\u5145\u7535", "52%", "\u5df2\u8fde\u63a5"),
                 ("\u30d0\u30c3\u30c6\u30ea\u30fc \u6b8b\u91cf 52%", "52%", "PC \u306b\u63a5\u7d9a\u3057\u307e\u3057\u305f"),
                 ("Pil %52 kald\u0131", "%52", "Bilgisayar\u0131n\u0131za ba\u011fl\u0131"),
                 ("\u0627\u0644\u0628\u0637\u0627\u0631\u064a\u0629 \u0665\u0662\u066a", "\u0665\u0662\u066a", "\u0645\u062a\u0635\u0644"),
                 ("\uBC30\uD130\uB9AC 52\uff05 \ub0a8\uc74c", "52\uff05", "PC\uc5d0 \uc5f0\uacb0\ub428"))
        for label, text, connected in cases:
            with self.subTest(label=label):
                values, _ = self.poll(snapshot(localized(label, text, connected=connected)))
                self.assertEqual(len(values), 1)
                value = values[0]
                self.assertEqual((value.key, value.name, value.level, value.online),
                                 ("phone_link:" + ONE, "Tablet", 52, True))
                self.assertFalse(value.charging)
                self.assertFalse(value.charging_known)

    def test_any_language_name_must_be_one_linked_phone_before_the_dash(self):
        value = localized("Akku: 52 % verbleibend", "52 %", name="Kasparas's S26 Ultra")
        values, _ = self.poll(snapshot(value, metadata(identity("Kasparas's S26 Ultra"))))
        self.assertEqual(values[0].name, "Kasparas's S26 Ultra")
        # Two linked names that both fit the start of the card are ambiguous.
        value = localized("Akku: 52 % verbleibend", "52 %", name="Tab - A")
        both = metadata(identity("Tab"), identity("Tab - A", TWO))
        self.assertEqual(self.poll(snapshot(value, both))[0], [])
        for speak in ("Tablet", "Tablet -", "Other - Verbunden", " - Verbunden"):
            value = localized("Akku: 52 % verbleibend", "52 %")
            value["speak"] = speak
            with self.subTest(speak=speak):
                self.assertEqual(self.poll(snapshot(value))[0], [])

    def test_any_language_needs_the_green_connected_icon(self):
        for icon in (status_icon((128, 128, 128)), status_icon((196, 43, 28)), "", "data:image/png;base64,AAAA",
                     "data:image/png;base64,!!", "https://example.invalid/icon.png", status_icon(size=400)):
            with self.subTest(icon=icon[:40]):
                value = localized("Akku: 52 % verbleibend", "52 %", icon=icon)
                self.assertEqual(self.poll(snapshot(value))[0], [])
        value = localized("Akku: 52 % verbleibend", "52 %")
        value["body"][5]["columns"][1]["items"][0]["type"] = "TextBlock"
        self.assertEqual(self.poll(snapshot(value))[0], [])

    def test_any_language_battery_text_must_hold_one_agreeing_percentage(self):
        cases = [("Akku: 52 % verbleibend", "51 %"), ("Akku: 52 verbleibend", "52"),
                 ("Akku 52 % verbleibend, 3 Std.", "52 %"), ("Akku: 152 % verbleibend", "152 %"),
                 ("Akku: 5\u0662 % verbleibend", "5\u0662 %"), ("Akku: 0052 % verbleibend", "0052 %"),
                 ("Akku: 52 % verbleibend", ""), ("Akku: 52 %  verbleibend", "52 % 1")]
        for label, text in cases:
            with self.subTest(label=label, text=text):
                values, _ = self.poll(snapshot(localized(label, text)))
                self.assertIsNone(values[0].level)
                self.assertEqual(values[0].ui_message, "state.phone_link_unavailable")
        value = localized("Akku: 52 % verbleibend", "52 %")
        del value["body"][5]["columns"][6]["items"][0]["items"]
        self.assertIsNone(self.poll(snapshot(value))[0][0].level)

    def test_any_language_negative_percentages_are_refused(self):
        # Review of #622: the digit scanner used to drop the minus sign, so "-5 %" read as 5.
        negatives = ("Akku -5 % verbleibend", "Akku \u22125 % verbleibend",
                     "Akku \uff0d5 % verbleibend", "Pil -%5 kald\u0131", "Pil -% 5 kald\u0131",
                     "Akku -\u200e5 % verbleibend", "\u0627\u0644\u0628\u0637\u0627\u0631\u064a\u0629 \u061c-\u0665\u066a")
        for label in negatives:
            with self.subTest(label=label):
                self.assertIsNone(P._level_any_language(label))
        for label, text in (("Akku -5 % verbleibend", "-5 %"), ("Akku \u22125 % verbleibend", "\u22125 %"),
                            ("Pil -%5 kald\u0131", "-%5")):
            with self.subTest(provider=label):
                values, _ = self.poll(snapshot(localized(label, text)))
                self.assertIsNone(values[0].level)
                self.assertEqual(values[0].ui_message, "state.phone_link_unavailable")
        # A hyphen elsewhere in the label is not a sign.
        self.assertEqual(P._level_any_language("Akku-Ladestand: 52 % verbleibend"), 52)
        self.assertEqual(P._level_any_language("Pil %52 - kald\u0131"), 52)

    def test_english_negative_percentage_is_refused(self):
        value = card()
        for index in (4, 6):
            value["body"][5]["columns"][index]["items"][0]["tooltip"] = "Battery -5% remaining"
        self.assertIsNone(self.poll(snapshot(value))[0][0].level)

    def test_only_one_regional_space_is_accepted(self):
        for label in ("Battery 52  % remaining", "Battery 52\t% remaining",
                      "Battery 52 %remaining", "Battery 52 % remaining , charging",
                      "Battery %52% remaining", "Battery 52%% remaining", "Battery % % remaining",
                      "Battery 52 % remaining, power saving, charging",
                      "Battery 52 % remaining, charging, power saving"):
            with self.subTest(label=label):
                value = card()
                for index in (4, 6):
                    value["body"][5]["columns"][index]["items"][0]["tooltip"] = label
                values, _ = self.poll(snapshot(value))
                self.assertIsNone(values[0].level)
                self.assertEqual(values[0].ui_message, "state.phone_link_unavailable")

    def test_missing_bad_or_conflicting_battery_has_unknown_selected_identity(self):
        cases = [card(level) for level in (-1, 101, 255, True, 46.0, "oops")]
        bad = card(); bad["body"][5]["columns"][4]["items"][0]["type"] = "TextBlock"; cases.append(bad)
        bad = card(); bad["body"][5]["columns"][6]["items"][0]["tooltip"] = "Battery 12% remaining"; cases.append(bad)
        bad = card(); bad["body"][5]["columns"][4]["items"][0]["tooltip"] = "Batterie 46 % restante"; cases.append(bad)
        bad = card(); bad["body"] = []; cases.append(bad)
        for value in cases:
            with self.subTest(value=value):
                values, _ = self.poll(snapshot(value))
                self.assertIsNone(values[0].level)
                self.assertFalse(values[0].online)
                self.assertEqual(values[0].ui_message, "state.phone_link_unavailable")

    def test_unrecognized_connection_or_root_is_not_fuzzy_matched(self):
        for speak in ("Tablet - Disconnected", "Tablet - Not Connected to your PC", "Tablet", None, 4):
            value = card(); value["speak"] = speak
            self.assertEqual(self.poll(snapshot(value))[0], [])
        value = card(); value["type"] = "Other"
        self.assertEqual(self.poll(snapshot(value))[0], [])

    def test_notification_percentage_never_substitutes_for_status_row(self):
        value = card()
        for index in (4, 6):
            value["body"][5]["columns"][index]["items"][0]["tooltip"] = "Unavailable"
        value["body"][6]["text"] = "Battery 99% remaining"
        values, provider = self.poll(snapshot(value))
        self.assertIsNone(values[0].level)
        self.assertNotIn("99", " ".join(provider.diagnostics()))

    def test_invalid_time_never_accepts_a_level(self):
        for modified in (None, True, math.nan, math.inf, "today"):
            values, _ = self.poll(snapshot(modified=modified))
            self.assertIsNone(values[0].level)

    def test_exceptions_are_generic_and_sandbox_assertions_are_not_swallowed(self):
        for error in (OSError("PRIVATE-DATA"), ValueError("PRIVATE-DATA"), RecursionError("PRIVATE")):
            provider = P.PhoneLinkProvider(snapshot_reader=mock.Mock(side_effect=error))
            self.assertEqual(provider.poll(), [])
            self.assertNotIn("PRIVATE", " ".join(provider.diagnostics()))
        with self.assertRaisesRegex(AssertionError, "real Phone Link"):
            P.PhoneLinkProvider().poll()

    def test_construction_does_not_read_state_and_diagnostics_are_copied(self):
        reader = mock.Mock()
        provider = P.PhoneLinkProvider(snapshot_reader=reader)
        reader.assert_not_called()
        values, provider = self.poll(snapshot())
        self.assertEqual(values[0].source, "phone_link")
        provider.diagnostics().clear()
        self.assertTrue(provider.diagnostics())
        self.assertEqual(provider.legacy_key_aliases(), {})


class LocalReaderTests(unittest.TestCase):
    def setUp(self):
        self.root = Path(_sandbox.mkdtemp(prefix="phone-link-fixture-"))
        self.addCleanup(shutil.rmtree, self.root)
        for relative, value in ((P.CARD_PATH, card()), (P.IDENTITY_PATH, metadata(identity()))):
            path = self.root / relative
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_text(json.dumps(value), encoding="utf-8-sig")

    def test_reader_only_uses_explicit_temporary_package_and_accepts_bom(self):
        result = P._read_snapshot(self.root)
        self.assertIsInstance(result, P.CacheSnapshot)
        self.assertEqual(P.battery_from_card(result.card), (46, None))
        self.assertEqual(P.selected_identity(result.card, result.metadata)[0], "phone_link:" + ONE)

    def test_missing_file_is_an_ordinary_unavailable_snapshot(self):
        (self.root / P.CARD_PATH).unlink()
        self.assertIsNone(P._read_snapshot(self.root))

    def test_invalid_duplicate_nonfinite_and_oversize_json_is_refused(self):
        for raw in (b"", b"{", b'{"type":"one","type":"two"}', b'{"x":NaN}',
                    b" " * (P.MAX_BYTES + 1), b"\xff"):
            (self.root / P.CARD_PATH).write_bytes(raw)
            with self.subTest(length=len(raw)), self.assertRaises((ValueError, UnicodeError)):
                P._read_snapshot(self.root)

    def test_structural_limits_do_not_depend_on_forbidden_content(self):
        value = {}
        for _ in range(26):
            value = {"x": value}
        (self.root / P.CARD_PATH).write_text(json.dumps(value), encoding="utf-8")
        with self.assertRaises(ValueError):
            P._read_snapshot(self.root)
        with self.assertRaises(ValueError):
            P._bounded_shape([0] * 12001)

    def test_stat_race_retries_at_most_once(self):
        with mock.patch.object(P, "_read_document", side_effect=OSError("producer replacement")) as reader:
            with self.assertRaises(OSError):
                P._read_snapshot(self.root)
        self.assertEqual(reader.call_count, 2)

    def test_sandbox_rejects_default_or_unrelated_explicit_paths(self):
        with self.assertRaises(AssertionError):
            P._read_snapshot()
        with self.assertRaises(AssertionError):
            P._read_snapshot(Path.home())


if __name__ == "__main__":
    unittest.main()
