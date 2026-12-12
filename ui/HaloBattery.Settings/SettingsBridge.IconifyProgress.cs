using System.Text.Json;
using System.Text.Json.Nodes;

namespace HaloBattery.Settings;

public sealed partial class SettingsBridge
{
    // Each callback belongs to one admitted search. It carries verified PNGs,
    // never placeholder or unreviewed sources, and cannot outlive its operation.
    internal void ReportCatalogProgress(JsonObject response)
    {
        if (disposed || !acceptingCatalog || response["partial"] is not JsonValue partial ||
            !partial.TryGetValue<bool>(out bool isPartial) || !isPartial ||
            response["id"] is not JsonValue requestId || !requestId.TryGetValue<long>(out long id) ||
            response["action"]?.GetValue<string>() != "search" ||
            !catalogOperations.TryGetValue(id, out var operation) || operation.Action != "search" ||
            operation.Cancel.IsCancellationRequested ||
            response["deviceKey"]?.GetValue<string>() != operation.Key || window is not { } owner) return;
        using var document = JsonDocument.Parse(response.ToJsonString(SettingsJson.Options));
        var message = document.RootElement.Clone();
        TryEnqueueOnUi(owner,() =>
        {
            if (!disposed && acceptingCatalog && !operation.Cancel.IsCancellationRequested &&
                ReferenceEquals(window, owner) && !owner.IsClosingSettings && !owner.IsSettingsWindowHidden &&
                catalogOperations.TryGetValue(id, out var current) && ReferenceEquals(current.Cancel, operation.Cancel))
                owner.ApplyIconCatalogResponse(message);
        });
    }
}
