using System.Text.Json;
using System.Text.Json.Nodes;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;

namespace HaloBattery.Tests.Golden;

/// <summary>Full named fixture phases rebuilt from test_phone_link.py, never from golden outputs.</summary>
internal static class PhoneLinkWaveOneFixtures
{
    internal const double Now = 1_800_000_000;
    internal const string One = "11111111-1111-4111-8111-111111111111", Two = "22222222-2222-4222-8222-222222222222";
    internal static JsonObject Identity(string name = "Tablet", string id = One, string? platform = "Android", object? linked = null) => new()
    {
        ["IsLinked"] = JsonSerializer.SerializeToNode(linked ?? true),
        ["Metadata"] = new JsonObject { ["Id"] = id, ["Metadata"] = new JsonObject { ["DisplayName"] = name, ["OsName"] = platform, ["ModelName"] = "test-model" } }
    };
    internal static JsonObject Metadata(params JsonObject[] identities) => new() { ["DeviceMetadatas"] = new JsonObject { ["shared-account-not-a-device"] = new JsonArray(identities.Cast<JsonNode?>().ToArray()) } };
    internal static JsonObject Card(object? level = null, string name = "Tablet", bool charging = false)
    {
        string number = level switch { null => "46", bool boolean => boolean ? "True" : "False", double real => real.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture), _ => level.ToString()! };
        string label = "Battery " + number + "% remaining" + (charging ? ", charging" : "");
        var columns = new JsonArray(Enumerable.Range(0, 8).Select(_ => (JsonNode?)new JsonObject { ["type"] = "Column" }).ToArray());
        columns[4]!["items"] = new JsonArray(new JsonObject { ["type"] = "Image", ["tooltip"] = label });
        columns[6]!["items"] = new JsonArray(new JsonObject { ["type"] = "Container", ["tooltip"] = label });
        return new JsonObject
        {
            ["type"] = "AdaptiveCard", ["speak"] = name + " - Connected to your PC",
            ["body"] = new JsonArray(new JsonObject(), new JsonObject(), new JsonObject(), new JsonObject(), new JsonObject(),
                new JsonObject { ["type"] = "ColumnSet", ["columns"] = columns },
                new JsonObject { ["type"] = "Container", ["text"] = "PRIVATE-NOTIFICATION Battery 99% remaining", ["url"] = "https://private.invalid/DO-NOT-READ" })
        };
    }
    internal static PhoneLinkSnapshot Snapshot(JsonObject? card = null, JsonObject? metadata = null, double modified = Now) =>
        new(JsonSerializer.SerializeToElement(card ?? Card()), JsonSerializer.SerializeToElement(metadata ?? Metadata(Identity())), modified);

    /// <summary>test_phone_link.status_icon: a filled disc like Phone Link's connected status icon
    /// (PIL ImageDraw.ellipse((4, 4, size - 5, size - 5)) on a transparent canvas) as a PNG data URL.</summary>
    internal static string StatusIcon(byte r = 108, byte g = 202, byte b = 95, int size = 40)
    {
        using var bitmap = new SkiaSharp.SKBitmap(new SkiaSharp.SKImageInfo(size, size, SkiaSharp.SKColorType.Rgba8888, SkiaSharp.SKAlphaType.Unpremul));
        using (var canvas = new SkiaSharp.SKCanvas(bitmap))
        using (var paint = new SkiaSharp.SKPaint { Color = new SkiaSharp.SKColor(r, g, b, 255), IsAntialias = false, Style = SkiaSharp.SKPaintStyle.Fill })
        {
            canvas.Clear(SkiaSharp.SKColors.Transparent);
            canvas.DrawOval(new SkiaSharp.SKRect(4, 4, size - 4, size - 4), paint);
        }
        using var image = SkiaSharp.SKImage.FromBitmap(bitmap);
        using var png = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        return "data:image/png;base64," + Convert.ToBase64String(png.ToArray());
    }

    /// <summary>test_phone_link.localized: battery row in another language, green connected icon.</summary>
    internal static JsonObject Localized(string label, string text, string name = "Tablet", string connected = "Verbunden mit Ihrem PC", string? icon = null)
    {
        var value = Card(name: name);
        value["speak"] = name + " - " + connected;
        var columns = value["body"]![5]!["columns"]!;
        columns[1]!["items"] = new JsonArray(new JsonObject { ["type"] = "Image", ["tooltip"] = connected, ["url"] = icon ?? StatusIcon() });
        columns[4]!["items"]![0]!["tooltip"] = label;
        columns[6]!["items"]![0]!["tooltip"] = label;
        columns[6]!["items"]![0]!["items"] = new JsonArray(new JsonObject { ["type"] = "TextBlock", ["text"] = text });
        return value;
    }

    private static JsonObject Labelled(string label)
    {
        var value = Card();
        foreach (int index in new[] { 4, 6 }) value["body"]![5]!["columns"]![index]!["items"]![0]!["tooltip"] = label;
        return value;
    }
    internal static async Task<IReadOnlyList<IReadOnlyList<DeviceStatus>>> ReplayAsync(string fullTest)
    {
        var results = new List<IReadOnlyList<DeviceStatus>>();
        async Task Fresh(PhoneLinkSnapshot? snapshot)
        {
            var provider = new PhoneLinkProvider(() => snapshot, new OsWaveOneAdapters.Clock());
            results.Add(await provider.PollAsync());
        }
        async Task Poll(PhoneLinkProvider provider) => results.Add(await provider.PollAsync());
        switch (fullTest.Split('.')[^1])
        {
            case "test_only_selected_second_entry_gets_its_per_device_key":
                await Fresh(Snapshot(metadata: Metadata(Identity("Phone", Two), Identity(), Identity("PC", platform: "Windows")))); break;
            case "test_zero_and_full_are_valid_without_inventing_charging":
                foreach (int level in new[] { 0, 46, 100 }) await Fresh(Snapshot(Card(level)));
                await Fresh(Snapshot(Card(100, charging: true))); break;
            case "test_expired_connected46_is_unknown_offline_identity_not_a_percentage":
                foreach (double modified in new[] { Now - 10_801, Now - 32 * 86400, Now + 6 }) await Fresh(Snapshot(modified: modified)); break;
            case "test_unchanged_file_retains_level_without_becoming_a_fresh_measurement":
            {
                var clock = new OsWaveOneAdapters.Clock();
                var provider = new PhoneLinkProvider(() => Snapshot(), clock);
                await Poll(provider); clock.UnixSeconds += 301;
                foreach (int elapsed in new[] { 0, 4 * 3600, 24 * 3600 }) { clock.UnixSeconds += elapsed; await Poll(provider); }
                await Poll(new PhoneLinkProvider(() => Snapshot(), clock)); break;
            }
            case "test_initial_cache_age_boundaries_keep_recent_last_reported_level":
                foreach (int age in new[] { 300, 301, 10_800, 10_801 }) await Fresh(Snapshot(modified: Now - age)); break;
            case "test_old_changed_signature_cannot_borrow_previous_admission":
                foreach (var changed in new[] { Snapshot(Card(12)), Snapshot(Card(charging: true)), Snapshot(modified: Now + 1), Snapshot(Card(name: "Phone"), Metadata(Identity("Phone", Two))) })
                {
                    var clock = new OsWaveOneAdapters.Clock(); PhoneLinkSnapshot current = Snapshot();
                    var provider = new PhoneLinkProvider(() => current, clock);
                    await Poll(provider); clock.UnixSeconds += 4 * 3600; current = changed; await Poll(provider); current = Snapshot(); await Poll(provider);
                }
                break;
            case "test_missing_invalid_and_unlinked_cache_clear_retention":
                foreach (var invalid in new[] { null, Snapshot(metadata: Metadata(Identity(linked: false))), Snapshot(metadata: Metadata(Identity(), Identity(id: Two))), Snapshot(Card("oops")), Snapshot(modified: double.NaN), Snapshot(modified: Now + 6) })
                {
                    var clock = new OsWaveOneAdapters.Clock(); PhoneLinkSnapshot? current = Snapshot();
                    var provider = new PhoneLinkProvider(() => current, clock);
                    await Poll(provider); current = invalid; await Poll(provider); current = Snapshot(); clock.UnixSeconds += 4 * 3600; await Poll(provider);
                }
                {
                    var clock = new OsWaveOneAdapters.Clock(); int call = 0;
                    var provider = new PhoneLinkProvider(() => ++call == 2 ? throw new IOException("locked") : Snapshot(), clock);
                    await Poll(provider); await Poll(provider); clock.UnixSeconds += 4 * 3600; await Poll(provider);
                }
                break;
            case "test_selection_changes_never_transfer_level_or_key":
            {
                var current = Snapshot(); var provider = new PhoneLinkProvider(() => current, new OsWaveOneAdapters.Clock());
                await Poll(provider); current = Snapshot(Card(12, "Phone"), Metadata(Identity("Phone", Two)), Now - 10_801); await Poll(provider);
                current = Snapshot(Card(12, "Phone"), Metadata(Identity("Phone", Two))); await Poll(provider); break;
            }
            case "test_name_change_preserves_uuid_key":
                await Fresh(Snapshot()); await Fresh(Snapshot(Card(name: "Renamed"), Metadata(Identity("Renamed")))); break;
            case "test_shared_or_invalid_identity_and_unlinked_pc_never_become_a_phone":
                foreach (var metadata in new[] { Metadata(Identity(), Identity(id: Two)), Metadata(Identity(platform: "Windows")), Metadata(Identity(platform: null)), Metadata(Identity(linked: 1)), Metadata(Identity(linked: false)), Metadata(Identity(id: "not-a-uuid")), Metadata(Identity(id: "00000000-0000-0000-0000-000000000000")), Metadata(Identity("Other")), new JsonObject { ["DeviceMetadatas"] = new JsonArray() } }) await Fresh(Snapshot(metadata: metadata)); break;
            case "test_duplicate_identical_registration_is_one_identity":
                await Fresh(Snapshot(metadata: Metadata(Identity(), Identity()))); break;
            case "test_missing_bad_or_conflicting_battery_has_unknown_selected_identity":
            {
                var cards = new List<JsonObject>();
                foreach (var level in new object[] { -1, 101, 255, true, 46.0, "oops" }) cards.Add(Card(level));
                var bad = Card(); bad["body"]![5]!["columns"]![4]!["items"]![0]!["type"] = "TextBlock"; cards.Add(bad);
                bad = Card(); bad["body"]![5]!["columns"]![6]!["items"]![0]!["tooltip"] = "Battery 12% remaining"; cards.Add(bad);
                bad = Card(); bad["body"]![5]!["columns"]![4]!["items"]![0]!["tooltip"] = "Batterie 46 % restante"; cards.Add(bad);
                bad = Card(); bad["body"] = new JsonArray(); cards.Add(bad);
                foreach (var card in cards) await Fresh(Snapshot(card)); break;
            }
            case "test_unrecognized_connection_or_root_is_not_fuzzy_matched":
                foreach (var speak in new object?[] { "Tablet - Disconnected", "Tablet - Not Connected to your PC", "Tablet", null, 4 })
                { var card = Card(); card["speak"] = JsonSerializer.SerializeToNode(speak); await Fresh(Snapshot(card)); }
                { var card = Card(); card["type"] = "Other"; await Fresh(Snapshot(card)); } break;
            case "test_notification_percentage_never_substitutes_for_status_row":
            {
                var card = Card(); foreach (int index in new[] { 4, 6 }) card["body"]![5]!["columns"]![index]!["items"]![0]!["tooltip"] = "Unavailable";
                card["body"]![6]!["text"] = "Battery 99% remaining"; await Fresh(Snapshot(card)); break;
            }
            case "test_invalid_time_never_accepts_a_level":
                foreach (double modified in new[] { double.NaN, double.PositiveInfinity }) await Fresh(Snapshot(modified: modified)); break;
            case "test_exceptions_are_generic_and_sandbox_assertions_are_not_swallowed":
                foreach (var error in new Exception[] { new IOException("PRIVATE-DATA"), new InvalidDataException("PRIVATE-DATA") })
                    await Poll(new PhoneLinkProvider(() => throw error)); break;
            case "test_construction_does_not_read_state_and_diagnostics_are_copied": await Fresh(Snapshot()); break;
            case "test_regional_space_before_percent_is_read":
                foreach (string space in new[] { " ", "\u00a0", "\u202f" })
                    foreach (bool charging in new[] { false, true })
                        await Fresh(Snapshot(Labelled("Battery 52" + space + "% remaining" + (charging ? ", charging" : ""))));
                break;
            case "test_percent_sign_before_number_and_arabic_percent_are_read":
                foreach (string text in new[] { "%52", "% 52", "%\u00a052", "52\u066a", "52 \u066a", "\u066a52" })
                    await Fresh(Snapshot(Labelled("Battery " + text + " remaining, charging")));
                break;
            case "test_power_saving_keeps_level_with_charging_unknown":
                foreach (string text in new[] { "52%", "52 %", "%52" }) await Fresh(Snapshot(Labelled("Battery " + text + " remaining, power saving")));
                break;
            case "test_any_language_level_is_read_with_charging_unknown":
                foreach (var (label, text, connected) in new[]
                {
                    ("Akku: 52 % verbleibend", "52 %", "Verbunden mit Ihrem PC"),
                    ("\u7535\u6c60\u5269\u4f59 52%", "52%", "\u5df2\u8fde\u63a5\u5230\u4f60\u7684\u7535\u8111"),
                    ("\u7535\u6c60\u5269\u4f59 52%\uff0c\u6b63\u5728\u5145\u7535", "52%", "\u5df2\u8fde\u63a5"),
                    ("\u30d0\u30c3\u30c6\u30ea\u30fc \u6b8b\u91cf 52%", "52%", "PC \u306b\u63a5\u7d9a\u3057\u307e\u3057\u305f"),
                    ("Pil %52 kald\u0131", "%52", "Bilgisayar\u0131n\u0131za ba\u011fl\u0131"),
                    ("\u0627\u0644\u0628\u0637\u0627\u0631\u064a\u0629 \u0665\u0662\u066a", "\u0665\u0662\u066a", "\u0645\u062a\u0635\u0644"),
                    ("\uBC30\uD130\uB9AC 52\uff05 \ub0a8\uc74c", "52\uff05", "PC\uc5d0 \uc5f0\uacb0\ub428"),
                }) await Fresh(Snapshot(Localized(label, text, connected: connected)));
                break;
            case "test_any_language_name_must_be_one_linked_phone_before_the_dash":
            {
                await Fresh(Snapshot(Localized("Akku: 52 % verbleibend", "52 %", "Kasparas's S26 Ultra"), Metadata(Identity("Kasparas's S26 Ultra"))));
                // Two linked names that both fit the start of the card are ambiguous.
                await Fresh(Snapshot(Localized("Akku: 52 % verbleibend", "52 %", "Tab - A"), Metadata(Identity("Tab"), Identity("Tab - A", Two))));
                foreach (string speak in new[] { "Tablet", "Tablet -", "Other - Verbunden", " - Verbunden" })
                { var value = Localized("Akku: 52 % verbleibend", "52 %"); value["speak"] = speak; await Fresh(Snapshot(value)); }
                break;
            }
            case "test_any_language_needs_the_green_connected_icon":
            {
                foreach (string icon in new[] { StatusIcon(128, 128, 128), StatusIcon(196, 43, 28), "", "data:image/png;base64,AAAA",
                    "data:image/png;base64,!!", "https://example.invalid/icon.png", StatusIcon(size: 400) })
                    await Fresh(Snapshot(Localized("Akku: 52 % verbleibend", "52 %", icon: icon)));
                var value = Localized("Akku: 52 % verbleibend", "52 %"); value["body"]![5]!["columns"]![1]!["items"]![0]!["type"] = "TextBlock";
                await Fresh(Snapshot(value)); break;
            }
            case "test_any_language_battery_text_must_hold_one_agreeing_percentage":
            {
                foreach (var (label, text) in new[] { ("Akku: 52 % verbleibend", "51 %"), ("Akku: 52 verbleibend", "52"),
                    ("Akku 52 % verbleibend, 3 Std.", "52 %"), ("Akku: 152 % verbleibend", "152 %"),
                    ("Akku: 5\u0662 % verbleibend", "5\u0662 %"), ("Akku: 0052 % verbleibend", "0052 %"),
                    ("Akku: 52 % verbleibend", ""), ("Akku: 52 %  verbleibend", "52 % 1") })
                    await Fresh(Snapshot(Localized(label, text)));
                var value = Localized("Akku: 52 % verbleibend", "52 %"); value["body"]![5]!["columns"]![6]!["items"]![0]!.AsObject().Remove("items");
                await Fresh(Snapshot(value)); break;
            }
            case "test_any_language_negative_percentages_are_refused":
                foreach (var (label, text) in new[] { ("Akku -5 % verbleibend", "-5 %"), ("Akku \u22125 % verbleibend", "\u22125 %"), ("Pil -%5 kald\u0131", "-%5") })
                    await Fresh(Snapshot(Localized(label, text)));
                break;
            case "test_english_negative_percentage_is_refused": await Fresh(Snapshot(Labelled("Battery -5% remaining"))); break;
            case "test_only_one_regional_space_is_accepted":
                foreach (string label in new[] { "Battery 52  % remaining", "Battery 52\t% remaining", "Battery 52 %remaining", "Battery 52 % remaining , charging",
                    "Battery %52% remaining", "Battery 52%% remaining", "Battery % % remaining", "Battery 52 % remaining, power saving, charging",
                    "Battery 52 % remaining, charging, power saving" })
                    await Fresh(Snapshot(Labelled(label)));
                break;
            // test_bt_duplicates.PhoneFallbackTests: a card admitted at 12% and left unchanged for
            // FRESH_CACHE_AGE + 24 hours stays last-reported (bcd34784).
            case "test_frozen_phone_link_card_past_freshness_limit_stays_last_reported":
            {
                const string phone = "Kasparas's S26 Ultra";
                var identities = new JsonObject { ["DeviceMetadatas"] = new JsonObject { ["account"] = new JsonArray(Identity(phone)) } };
                var frozen = Snapshot(Card(12, phone), identities);
                var clock = new OsWaveOneAdapters.Clock();
                var provider = new PhoneLinkProvider(() => frozen, clock);
                await Poll(provider); clock.UnixSeconds += PhoneLinkProvider.FreshCacheAge + 24 * 3600; await Poll(provider); break;
            }
            default: throw new InvalidOperationException("Missing independently authored Phone Link fixture " + fullTest);
        }
        return results;
    }
}
