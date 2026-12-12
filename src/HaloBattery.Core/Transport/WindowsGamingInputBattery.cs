using System.Text.Json;

namespace HaloBattery.Core.Transport;

public sealed record WgiSnapshot(IReadOnlyList<WgiReading> Reports, IReadOnlyList<string> Errors);

/// <summary>In-process WinRT boundary, plus the legacy diagnostic JSON envelope parser.</summary>
public static class WindowsGamingInputBattery
{
    public static Task<WgiSnapshot> ReadAsync(CancellationToken cancellationToken) =>
        WindowsGamingInputNative.ReadAsync(new WindowsGamingInputAbi(), cancellationToken);
    // The in-process reader bypasses Parse, so render successful WinRT reports
    // through the normal diagnostic channel as well. Keep raw identity and
    // capacities even when the policy rejects a model-specific placeholder.
    public static IReadOnlyList<string> ReportDiagnostics(IReadOnlyList<WgiReading> reports)
    {
        if (reports.Count == 0) return ["[WGI] no controllers listed"];
        return reports.Select(report => $"[WGI] {Describe(report)} -> {(report.Level is int level ? level + "%" : "no level")}{(report.Charging ? " charging" : "")}").ToArray();
    }
    public static string Describe(WgiReading report)
    {
        static string Value(object? value) => value is null ? "None" : Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? "None";
        return $"'{report.Name}' {report.VendorId:x4}:{report.ProductId:x4} status={Value(report.Status)} remain={Value(report.Remaining)} full={Value(report.Full)} rate={Value(report.Rate)}";
    }
    public static IReadOnlyList<WgiReading>? Parse(string raw, List<string> diag)
    {
        if (string.IsNullOrEmpty(raw)) { diag.Add("[WGI] empty PowerShell output"); return null; }
        try
        {
            using var document = JsonDocument.Parse(raw);
            var data = document.RootElement;
            if (data.ValueKind != JsonValueKind.Object) { diag.Add("[WGI] output is not an object"); return null; }
            if (data.TryGetProperty("error",out var error) && error.ValueKind is not (JsonValueKind.Null or JsonValueKind.False) && error.ToString().Length > 0) { diag.Add("[WGI] unavailable: " + error); return null; }
            if (!data.TryGetProperty("controllers",out var items) || items.ValueKind == JsonValueKind.Null) { diag.Add("[WGI] no controllers listed"); return []; }
            var rows = items.ValueKind == JsonValueKind.Object ? new[] {items} : items.ValueKind == JsonValueKind.Array ? items.EnumerateArray().ToArray() : null;
            if (rows is null) { diag.Add("[WGI] invalid controller list"); return null; }
            var output = new List<WgiReading>();
            foreach (var row in rows)
            {
                if (row.ValueKind != JsonValueKind.Object) { diag.Add("[WGI] ignored invalid controller entry"); continue; }
                var report = FromRaw(row);
                output.Add(report);
                diag.Add($"[WGI] {Describe(row)} -> {(report.Level is int level ? level + "%" : "no level")}{(report.Charging ? " charging" : "")}");
            }
            if (output.Count == 0) diag.Add("[WGI] no controllers listed");
            return output;
        }
        catch (JsonException) { diag.Add("[WGI] could not parse the output"); return null; }
    }
    public static WgiReading FromRaw(JsonElement row)
    {
        string Text(string key) => row.TryGetProperty(key,out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";
        ushort Id(string key) => row.TryGetProperty(key,out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetUInt16(out ushort id) ? id : (ushort)0;
        object? Capacity(string key) => row.TryGetProperty(key,out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int integer) && !value.GetRawText().Contains('.') && !value.GetRawText().Contains('e',StringComparison.OrdinalIgnoreCase) ? integer : null;
        return new(Id("vid"),Id("pid"),Text("name"),row.TryGetProperty("wireless",out var wireless) && wireless.ValueKind == JsonValueKind.True,Text("status"),Capacity("remain"),Capacity("full"), row.TryGetProperty("rate",out var rate) && rate.ValueKind != JsonValueKind.Null ? rate.Clone() : null);
    }
    // Raw values are retained for diagnostic rendering even when their normalized identity is invalid.
    public static string Describe(JsonElement raw)
    {
        var report = FromRaw(raw);
        string Value(string key) => !raw.TryGetProperty(key,out var value) || value.ValueKind == JsonValueKind.Null ? "None" : value.ValueKind == JsonValueKind.String ? value.GetString()! : value.ValueKind == JsonValueKind.True ? "True" : value.ValueKind == JsonValueKind.False ? "False" : value.GetRawText();
        return $"'{Value("name")}' {report.VendorId:x4}:{report.ProductId:x4} status={Value("status")} remain={Value("remain")} full={Value("full")} rate={Value("rate")}";
    }
}
