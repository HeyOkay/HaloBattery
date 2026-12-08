using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

public sealed partial class AsusProvider
{
    private IReadOnlyList<(string Name, string Kind, (int Level, bool Charging, string Approx) Reading)> PollOmni(IReadOnlyList<HidDeviceInfo> infos, CancellationToken token)
    {
        var receivers = new Dictionary<string, Dictionary<ushort, byte[]>>(StringComparer.Ordinal);
        foreach (var d in infos)
        {
            if (d.ProductId != 0x1ace || d.InterfaceNumber != 2) continue;
            string instance = Instance(d.Path);
            if (!receivers.TryGetValue(instance, out var cols)) receivers[instance] = cols = [];
            cols[d.UsagePage] = d.Path;
        }
        var output = new List<(string Name, string Kind, (int Level, bool Charging, string Approx) Reading)>();
        foreach (var cols in receivers.Values)
        {
            token.ThrowIfCancellationRequested(); if (!cols.TryGetValue(0xff02, out var control)) continue;
            Note("[ASUS] ROG OMNI receiver pid=1ace");
            var response = Ask(control, [1, 0xa0, 0, 0], AsusReplyKind.Pairs, 64, token);
            var pids = ParsePairs(response);
            Note("  paired: " + (pids.Length == 0 ? "none" : string.Join(" ", pids.Select(pid => pid.ToString("x4")))));
            int mouse = pids.FirstOrDefault(pid => OmniMice.ContainsKey((ushort)pid));
            if (mouse != 0 && cols.TryGetValue(0xff01, out var mousePath))
            {
                Note($"  mouse {OmniMice[(ushort)mouse]} pid={mouse:x4}");
                response = Ask(mousePath, [3, 0x12, 7], AsusReplyKind.OmniMouse, 64, token);
                var parsed = Parsed(response, r => ParseOmniMouse(r));
                if (parsed is { } got) output.Add((OmniMice[(ushort)mouse], "mouse", got));
            }
            int keyboard = pids.FirstOrDefault(pid => OmniKeyboards.ContainsKey((ushort)pid));
            if (keyboard != 0 && cols.TryGetValue(0xff00, out var keyboardPath))
            {
                var model = OmniKeyboards[(ushort)keyboard];
                Note($"  keyboard {model.Name} pid={keyboard:x4}");
                response = Ask(keyboardPath, [2, 0x12, 1], AsusReplyKind.OmniKeyboard, 64, token);
                var parsed = Parsed(response, r => ParseOmniKeyboard(r, model.BatteryByte));
                if (parsed is { } got) output.Add((model.Name, "keyboard", got));
            }
        }
        return output;
    }
    private (IReadOnlyList<(string Name, string Kind, (int Level, bool Charging, string Approx) Reading)> Readings, IReadOnlySet<string> KeyboardReceivers)
        PollSpeedNovaKeyboard(IReadOnlyList<HidDeviceInfo> infos, CancellationToken token)
    {
        var receivers = new Dictionary<string, Dictionary<ushort, byte[]>>(StringComparer.Ordinal);
        foreach (var d in infos)
        {
            if (d.ProductId != 0x1ad0 || d.InterfaceNumber != 2 || d.Usage != 1 || d.UsagePage is not (0xff02 or 0xff00)) continue;
            string instance = Instance(d.Path);
            if (!receivers.TryGetValue(instance, out var cols)) receivers[instance] = cols = [];
            cols[d.UsagePage] = d.Path;
        }
        var output = new List<(string Name, string Kind, (int Level, bool Charging, string Approx) Reading)>();
        var keyboardReceivers = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in receivers)
        {
            token.ThrowIfCancellationRequested(); var cols = row.Value; if (!cols.TryGetValue(0xff02, out var control)) continue;
            Note("[ASUS] ROG SpeedNova receiver pid=1ad0");
            var response = Ask(control, [1, 0xa0, 0, 0], AsusReplyKind.Pairs, 64, token);
            var pids = response is { Length: 64 } ? ParsePairs(response) : [];
            Note("  paired: " + (pids.Length == 0 ? "none" : string.Join(" ", pids.Select(pid => pid.ToString("x4")))));
            if (!pids.Contains(0x1c12)) continue;
            keyboardReceivers.Add(row.Key);
            if (!cols.TryGetValue(0xff00, out var keyboardPath)) continue;
            Note("  keyboard ROG Azoth 96 HE pid=1c12");
            response = Ask(keyboardPath, [2, 0x12, 1], AsusReplyKind.OmniKeyboard, 64, token);
            var parsed = Parsed(response, r => ParseOmniKeyboard(r, 6));
            if (parsed is { } got) output.Add(("ROG Azoth 96 HE", "keyboard", got));
        }
        return (output, keyboardReceivers);
    }
}
