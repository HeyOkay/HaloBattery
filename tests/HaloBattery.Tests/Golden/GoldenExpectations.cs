namespace HaloBattery.Tests.Golden;

/// <summary>
/// The one place for adapter-dependent golden counts. Corpus counts are not here: they come
/// from GoldenIndex (tests/golden/index.json, pinned by the provenance manifest). A branch that
/// adds or changes an adapter, or whose new Python vectors join a grouped scenario, edits its
/// line here; one key per line so parallel branches merge cleanly.
/// </summary>
public static class GoldenExpectations
{
    /// <summary>
    /// Family name (GoldenCoverageHarness) to the number of records its ReplayGroupsAsync claims,
    /// records listed in golden-pending.json included. Every family with grouped scenarios needs a line.
    /// </summary>
    public static IReadOnlyDictionary<string, int> GroupedRecords { get; } = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["ControllerWaveOne"] = 48,
        ["OsWaveOne"] = 236,
        ["VendorWaveOne"] = 2,
        ["LogitechHidpp"] = 3,
        ["LogitechCenturion"] = 2,
        ["LogitechG435"] = 18,
        ["RazerMain"] = 66,
        ["RazerBarracuda"] = 33,
        ["RazerMtkV3XKraken"] = 7,
        ["WLmouse"] = 40,
        ["FeatureStatus"] = 22,
        ["OutputInput"] = 56,
        ["LinksRetention"] = 124,
        ["Corsair"] = 44,
        ["Mchose"] = 192,
        ["Asus"] = 604,
        ["SteelSeries"] = 70,
        ["TurtleBeach"] = 29,
        ["Pulsar"] = 77,
        ["CompxBatchOne"] = 61,
        ["HyperXBatchTwo"] = 53,
        ["KeyboardTransactions"] = 87,
        ["KeyboardReceivers"] = 201,
        ["VendorReceiverSelectors"] = 100,
        ["AudioLinkStates"] = 26,
        ["AudioTransportDialects"] = 56,
        ["ControllerStreams"] = 43,
        ["AuroraSinowealth"] = 136,
        ["MouseActivity"] = 35,
        ["VendorMouseQueries"] = 7,
        ["HeldStatefulMouse"] = 17,
        ["ReceiverPush"] = 61,
        ["SingleModelReaders"] = 26,
        ["SmallVendorReaders"] = 57,
    };

    /// <summary>Grouped records of single providers inside a family.</summary>
    public static IReadOnlyDictionary<string, int> GroupedRecordsByProvider { get; } = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["steelseries"] = 23,
        ["steelseries_elite"] = 47,
    };

    /// <summary>Family name to the number of distinct Python tests its grouped records come from.</summary>
    public static IReadOnlyDictionary<string, int> GroupedTests { get; } = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["WLmouse"] = 14,
    };

    /// <summary>Per-record adapter name to the observations it replays (listed pending ones excluded).</summary>
    public static IReadOnlyDictionary<string, int> ReplayedByAdapter { get; } = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["base.hexdump"] = 3814,
        ["base.is_coarse_reading"] = 10,
        ["bluetooth._battery_level"] = 50,
        ["bluetooth.kind_from_class"] = 44,
        ["bluetooth.mac_of"] = 28,
        ["wgi.capacity_level"] = 141,
    };
}
