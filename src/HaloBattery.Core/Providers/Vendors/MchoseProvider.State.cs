namespace HaloBattery.Core.Providers.Vendors;

public sealed record MchoseCachedReading(int? Level, bool Charging, double When);
public sealed record MchoseProviderState(
    IReadOnlyDictionary<string, MchoseCachedReading> Last,
    IReadOnlyDictionary<string, string> Names,
    IReadOnlyDictionary<string, int> Models,
    IReadOnlyDictionary<string, string> Kinds,
    IReadOnlyList<int> G7Samples, double? G7SeenAt, double? G7SampleAt,
    int G7Startup80, double? G780At, (int Level, double When)? G7Low)
{
    /// <summary>mchose.py _wake_keys: keys whose greyed icon a keypress refreshes (K87 V3).</summary>
    public IReadOnlyCollection<string> WakeKeys { get; init; } = [];
}

// Typed source-fixture seam. Production supplies no overrides. An override may
// model an unplug/error directly, as the immutable Python tests patch readers;
// it never derives transport or returned values from golden Expected results.
public sealed record MchoseReaderOverrides
{
    public Func<byte[], CancellationToken, Task<(int Level, int Charging, int Model, int Flags)?>>? Collection { get; init; }
    public Func<byte[], int, CancellationToken, Task<(int? Level, bool Charging)?>>? Headset { get; init; }
}

public sealed partial class MchoseProvider
{
    private readonly Dictionary<string, MchoseCachedReading> last = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> names = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> models = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> kinds = new(StringComparer.Ordinal);
    private readonly HashSet<string> wakeKeys = new(StringComparer.Ordinal);
    private readonly Queue<int> g7Samples = new(5);
    private double? g7SeenAt, g7SampleAt, g780At;
    private int g7Startup80;
    private (int Level, double When)? g7Low;
    public MchoseProviderState SnapshotState() => new(
        new Dictionary<string, MchoseCachedReading>(last), new Dictionary<string, string>(names),
        new Dictionary<string, int>(models), new Dictionary<string, string>(kinds),
        g7Samples.ToArray(), g7SeenAt, g7SampleAt, g7Startup80, g780At, g7Low) { WakeKeys = wakeKeys.ToArray() };
    private void RestoreState(MchoseProviderState state)
    {
        last.Clear(); foreach (var row in state.Last) last[row.Key] = row.Value;
        names.Clear(); foreach (var row in state.Names) names[row.Key] = row.Value;
        models.Clear(); foreach (var row in state.Models) models[row.Key] = row.Value;
        kinds.Clear(); foreach (var row in state.Kinds) kinds[row.Key] = row.Value;
        wakeKeys.Clear(); wakeKeys.UnionWith(state.WakeKeys);
        g7Samples.Clear(); foreach (int value in state.G7Samples) g7Samples.Enqueue(value);
        g7SeenAt = state.G7SeenAt; g7SampleAt = state.G7SampleAt; g7Startup80 = state.G7Startup80; g780At = state.G780At; g7Low = state.G7Low;
    }
    private void AppendG7(int level) { if (g7Samples.Count == 5) g7Samples.Dequeue(); g7Samples.Enqueue(level); }
    private double? G7Median()
    {
        if (g7Samples.Count == 0) return null; var sorted = g7Samples.Order().ToArray(); int middle = sorted.Length / 2;
        return sorted.Length % 2 == 0 ? (sorted[middle - 1] + sorted[middle]) / 2.0 : sorted[middle];
    }
    public int? SmoothG7(int level, bool charging)
    {
        double now = monotonicSeconds();
        if (charging || g7SeenAt is null || !(now - g7SeenAt.Value >= 0 && now - g7SeenAt.Value < 600))
        { g7Samples.Clear(); g7SampleAt = null; g7Startup80 = 0; g780At = null; g7Low = null; }
        g7SeenAt = now;
        if (charging) { AppendG7(level); g7SampleAt = now; }
        else if (level == 80 && g7Samples.Count == 0)
        {
            if (g780At is null || now - g780At.Value >= 5)
            { g7Startup80++; g780At = now; if (g7Startup80 >= 5) { AppendG7(80); g7SampleAt = now; } }
        }
        else
        {
            g7Startup80 = 0; g780At = null; double? centre = G7Median();
            if (level == 80 && centre is not null && Math.Abs(centre.Value - 80) >= 10) g7Low = null;
            else if (g7SampleAt is null || now - g7SampleAt.Value >= 5)
            {
                if (centre is not null && centre.Value - level > 20)
                {
                    var pending = g7Low;
                    if (pending is not null && Math.Abs(pending.Value.Level - level) <= 5 && now - pending.Value.When >= 5)
                    { g7Samples.Clear(); AppendG7(pending.Value.Level); g7Low = null; }
                    else g7Low = (level, now);
                }
                else g7Low = null;
                AppendG7(level); g7SampleAt = now;
            }
            else if (g7Low is not null && (centre is null || centre.Value - level <= 20 || Math.Abs(g7Low.Value.Level - level) > 5)) g7Low = null;
        }
        double? median = G7Median(); return median is null ? null : (int)Math.Round(median.Value, MidpointRounding.ToEven);
    }
    public string DisplayName(string key)
    {
        int model = models.GetValueOrDefault(key);
        if (model == 0x31) return "MCHOSE M7 Ultra";
        // read only after its firmware id matched, so the model is known whatever the product string says
        if (IsT520Key(key)) return "AJAZZ T520 Max";
        string name = names.GetValueOrDefault(key, "").Trim(); if (name.Length != 0) return name;
        if (key == DeviceKey(0x3837, V9TurboHeadsetPid)) return "MCHOSE V9 Turbo Headset";
        if (key == DeviceKey(0x3837, V9TurboPid)) return "MCHOSE V9 Turbo";
        return model != 0 ? $"MCHOSE mouse (0x{model:x4})" : "MCHOSE mouse";
    }
}
