using System.Runtime.InteropServices;
using System.Text;

namespace HaloBattery.Core.Transport;

/// <summary>The USB device a HID collection belongs to (#816). Windows gives the collections on
/// different interfaces of one receiver unrelated HID instance ids (`mi_03#8&amp;hashA` and
/// `mi_04#8&amp;hashB`), so the receiver is found in the device tree instead: HID collection ->
/// USB interface (`USB\VID_x&amp;PID_y&amp;MI_nn\...`) -> the composite USB device
/// (`USB\VID_x&amp;PID_y\&lt;serial or port id&gt;`). Documented cfgmgr32 W APIs only; never opens a
/// device. Every failure is "unknown" (null).</summary>
public static unsafe partial class HidPhysicalParent
{
    private const int MaxDepth = 8;
    private const int MaxDeviceIdLength = 200;   // MAX_DEVICE_ID_LEN

    /// <summary>The device instance id in a Windows HID interface path, e.g.
    /// <c>\\?\hid#vid_0c45&amp;pid_fefe&amp;mi_03#8&amp;2a1b3c&amp;0&amp;0000#{4d1e55b2-...}</c> ->
    /// <c>HID\VID_0C45&amp;PID_FEFE&amp;MI_03\8&amp;2A1B3C&amp;0&amp;0000</c>. Null for anything else.</summary>
    public static string? InstanceIdFromPath(string? path)
    {
        if (path is null || !(path.StartsWith(@"\\?\", StringComparison.Ordinal) || path.StartsWith(@"\\.\", StringComparison.Ordinal))) return null;
        string body = path[4..];
        int classGuid = body.LastIndexOf("#{", StringComparison.Ordinal);
        if (classGuid <= 0) return null;
        string[] parts = body[..classGuid].Split('#');
        if (parts.Length != 3 || parts.Any(part => part.Length == 0)) return null;
        return string.Join('\\', parts).ToUpperInvariant();
    }

    /// <summary>The composite USB device from a collection's ancestors, nearest first: USB
    /// interface nodes (<c>&amp;MI_</c>) are passed over, the first other <c>USB\</c> node is the
    /// device. Null when a non-USB node comes first (Bluetooth, a virtual bus): an adapter or hub
    /// further up is shared by unrelated devices, never a receiver of its own.</summary>
    public static string? PickComposite(IEnumerable<string> ancestors)
    {
        foreach (string id in ancestors)
        {
            if (!id.StartsWith(@"USB\", StringComparison.OrdinalIgnoreCase)) return null;
            if (id.Contains("&MI_", StringComparison.OrdinalIgnoreCase)) continue;
            return id.ToUpperInvariant();
        }
        return null;
    }

    public static string? Resolve(byte[] path)
    {
        if (!OperatingSystem.IsWindows() || path is null) return null;
        string? id = InstanceIdFromPath(Encoding.UTF8.GetString(path).TrimEnd('\0'));
        if (id is null) return null;
        try
        {
            uint node;
            fixed (char* pointer = id) if (Locate(out node, pointer, 0) != 0) return null;
            var ancestors = new List<string>();
            for (int depth = 0; depth < MaxDepth; depth++)
            {
                if (GetParent(out uint parent, node, 0) != 0) break;
                var buffer = new char[MaxDeviceIdLength + 1];
                fixed (char* pointer = buffer) if (GetDeviceId(parent, pointer, MaxDeviceIdLength, 0) != 0) break;
                ancestors.Add(new string(buffer).Split('\0')[0]);
                node = parent;
            }
            return PickComposite(ancestors);
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException) { return null; }
    }

    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Locate_DevNodeW")]
    private static partial uint Locate(out uint node, char* id, uint flags);
    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Get_Parent")]
    private static partial uint GetParent(out uint parent, uint child, uint flags);
    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_IDW")]
    private static partial uint GetDeviceId(uint node, char* buffer, uint length, uint flags);
}
