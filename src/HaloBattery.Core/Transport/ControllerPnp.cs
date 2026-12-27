using System.Globalization;
using System.Runtime.InteropServices;

namespace HaloBattery.Core.Transport;

internal readonly record struct ControllerId(ushort Vendor, ushort Product)
{
    internal static ControllerId? Parse(string instance)
    {
        // Only the hardware component, never the instance suffix (which may contain a serial).
        var parts = instance.Split('\\', 3);
        if (parts.Length != 3) return null;
        var id = parts[1].AsSpan();
        if (id.Length < 17 || !id.StartsWith("VID_", StringComparison.OrdinalIgnoreCase) ||
            !id[8..].StartsWith("&PID_", StringComparison.OrdinalIgnoreCase) || (id.Length > 17 && id[17] != '&') ||
            !ushort.TryParse(id[4..8], NumberStyles.AllowHexSpecifier, null, out var vid) ||
            !ushort.TryParse(id[13..17], NumberStyles.AllowHexSpecifier, null, out var pid) ||
            vid == 0 || pid == 0) return null;
        return new(vid, pid);
    }
}

internal sealed record ControllerNode(string? Parent, string? Product, string? Service, bool BootKeyboard);
internal sealed record ControllerDevice(ControllerId Interface, ControllerId Physical, string? Name, bool Keyboard);

internal static class ControllerPnp
{
    private static bool Is(string id, string prefix) => id.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    private static bool Has(string id, string part) => id.Contains(part, StringComparison.OrdinalIgnoreCase);

    // Walk XInput HID collections towards their physical parent, not towards a shared hub.
    // The HID id may be Microsoft's compatibility id even on a third-party controller.
    internal static ControllerDevice[] Build(string[] hid, Func<string, ControllerNode?> read)
    {
        var devices = new Dictionary<string, ControllerDevice>(StringComparer.OrdinalIgnoreCase);
        foreach (var id in hid)
        {
            if (!Has(id, "&IG_") || ControllerId.Parse(id) is not { } input) continue;
            string? parent = read(id)?.Parent;
            bool xusb = false;
            for (int i = 0; i < 6 && parent is not null; i++)
            {
                if (!(Is(parent, @"HID\") || Is(parent, @"USB\") || Is(parent, @"BTH"))) break;
                if (read(parent) is not { } node) break;
                if (Is(parent, @"USB\") && Has(parent, "&MI_") &&
                    node.Service?.StartsWith("xusb", StringComparison.OrdinalIgnoreCase) == true)
                    xusb = true;
                if (Is(parent, @"HID\") || Has(parent, "&IG_") || Has(parent, "&MI_"))
                {
                    parent = node.Parent;
                    continue;
                }

                bool bluetooth = Is(parent, @"BTH");
                if (!bluetooth && ControllerId.Parse(parent) is null) break;
                var physical = ControllerId.Parse(parent) ?? input;
                var name = CleanName(node.Product);
                bool keyboard = xusb && !bluetooth && !ControllerOrReceiver(name) &&
                    HasBootKeyboard(hid, read, parent, physical);
                devices.TryAdd(parent + "/" + input, new(input, physical, name, keyboard));
                break;
            }
        }
        return devices.Values.ToArray();
    }

    private static bool HasBootKeyboard(string[] hid, Func<string, ControllerNode?> read, string root, ControllerId physical)
    {
        foreach (var id in hid)
        {
            if (!Has(id, "&MI_") || ControllerId.Parse(id) != physical || read(id) is not { Parent: { } path } key ||
                !string.Equals(key.Service, "kbdhid", StringComparison.OrdinalIgnoreCase) || !Is(path, @"USB\") ||
                !Has(path, "&MI_")) continue;
            if (read(path) is { BootKeyboard: true } usb &&
                string.Equals(usb.Parent, root, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    // Macro keys, a keyboard on another port, and shared receivers are not proof.
    private static bool ControllerOrReceiver(string? name) => name is null ||
        new[] { "controller", "gamepad", "game pad", "joystick", "xbox", "dualshock", "dualsense",
            "receiver", "dongle", "adapter" }.Any(part => Has(name, part));

    internal static string? CleanName(string? raw)
    {
        string? text = raw?.Trim();
        if (string.IsNullOrEmpty(text) || text.Length > 128 || text.Any(char.IsControl)) return null;
        return text.ToLowerInvariant() switch
        {
            "usb input device" or "usb composite device" or "xinput compatible hid device" or "hid-compliant game controller"
            or "xbox gaming device" or "xbox 360 controller for windows" or "xbox one game controller"
            or "controller" or "gamepad" or "wireless controller" or "bluetooth xinput compatible input device" => null,
            _ => text
        };
    }

    internal static ControllerDevice? Match(ControllerId? id, IReadOnlyList<ControllerDevice> devices)
    {
        if (id is null) return null;
        ControllerDevice? match = null;
        foreach (var device in devices)
        {
            if (id != device.Interface && id != device.Physical) continue;
            if (match is not null) return null;
            match = device;
        }
        return match;
    }
}

public static unsafe partial class PnpCfgMgr32
{
    // Windows SDK devpkey.h. Use only present devnodes and never open a gamepad or keyboard.
    private static readonly PropertyKey ControllerParent = new(new("4340A6C5-93FA-4706-972C-7B648008A5A7"), 8);
    private static readonly PropertyKey BusDescription = new(new("540B947E-8B40-45BC-A8A2-6A0B894CBDA2"), 4);
    private static readonly Guid DeviceProperties = new("A45C254E-DF1C-4EFD-8020-67D146A850E0");

    internal static ControllerDevice[] ReadControllers(CancellationToken token)
    {
        var nodes = new Dictionary<string, ControllerNode?>(StringComparer.OrdinalIgnoreCase);
        return ControllerPnp.Build(DeviceIds("HID"), Read);

        ControllerNode? Read(string id)
        {
            token.ThrowIfCancellationRequested();
            if (nodes.TryGetValue(id, out var cached)) return cached;
            uint node;
            fixed (char* pointer = id) if (Locate(out node, pointer, 0) != 0) return null;
            bool isInterface = id.StartsWith(@"USB\", StringComparison.OrdinalIgnoreCase) && id.Contains("&MI_", StringComparison.OrdinalIgnoreCase);
            bool boot = isInterface && Property(node, new(DeviceProperties, 4)) is string[] compatible &&
                compatible.Any(s => s.EndsWith(@"Class_03&SubClass_01&Prot_01", StringComparison.OrdinalIgnoreCase));
            string? product = null;
            if (!isInterface && !id.StartsWith(@"HID\", StringComparison.OrdinalIgnoreCase) && !id.Contains("&IG_", StringComparison.OrdinalIgnoreCase))
                product = ControllerPnp.CleanName(Property(node, BusDescription) as string) ??
                    ControllerPnp.CleanName(Property(node, new(DeviceProperties, 14)) as string);
            return nodes[id] = new(Property(node, ControllerParent) as string, product,
                Property(node, new(DeviceProperties, 6)) as string, boot);
        }
    }
}
