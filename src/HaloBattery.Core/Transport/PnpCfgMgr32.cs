using System.Runtime.InteropServices;
using System.Text;
using System.ComponentModel;

namespace HaloBattery.Core.Transport;

/// <summary>Documented cfgmgr32 W APIs and property layouts from bluetooth_native.py, no HID opens.</summary>
public static unsafe partial class PnpCfgMgr32
{
    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey(Guid format, uint id) { public Guid Format = format; public uint Id = id; }
    private static readonly PropertyKey NameKey = new(new("B725F130-47EF-101A-A5F1-02608C9EEBAC"), 10);
    private static readonly PropertyKey BatteryKey = new(new("104EA319-6EE2-4701-BD47-8DDBF425BBE5"), 2);
    private static readonly PropertyKey ConnectionKey = new(new("83DA6326-97A6-4088-9453-A1923F573B29"), 15);
    // System.Devices.ChargingState (providers/bluetooth_native.py K_CHARGE, #608): optional.
    private static readonly PropertyKey ChargeKey = new(new("49CD1F76-5626-4B17-A4E8-18B4AA1A2213"), 11);
    // DEVPKEY_Device_ContainerId (DEVPROP_TYPE_GUID): the physical device Windows groups the node under (#774).
    private static readonly PropertyKey ContainerKey = new(new("8C7ED206-3F8A-4827-B3AB-AE9E1FAEFC6C"), 2);
    public static IReadOnlyList<BluetoothNode> ReadNodes(CancellationToken token = default)
    {
        var result = new List<BluetoothNode>();
        foreach (string enumerator in new[] { "BTHENUM", "BTHLE", "BTHLEDEVICE" })
        foreach (string id in DeviceIds(enumerator))
        {
            token.ThrowIfCancellationRequested();
            uint node;
            fixed (char* pointer = id) if (Locate(out node, pointer, 0) != 0) continue;
            uint status = GetStatus(out uint flags, out uint problem, node, 0);
            result.Add(new(id.ToUpperInvariant(), Property(node, NameKey) as string,
                status != 0 ? "Unknown" : (flags & 0x400) != 0 || problem != 0 ? "Error" : "OK",
                Property(node, BatteryKey), Property(node, ConnectionKey) as bool?, Property(node, ChargeKey),
                Property(node, ContainerKey) as Guid?));
        }
        return result;
    }
    private static string[] DeviceIds(string filter)
    {
        fixed (char* name = filter)
        for (int attempt = 0; attempt < 4; attempt++)
        {
            uint sizeResult = GetListSize(out uint size, name, 0x101);
            if (sizeResult != 0) throw EnumerationError("CM_Get_Device_ID_List_SizeW", filter, sizeResult);
            if (size > 1_048_576) throw new IOException("PnP device list too large.");
            char[] buffer = new char[size + 1];
            uint result;
            fixed (char* pointer = buffer) result = GetList(name, pointer, (uint)buffer.Length, 0x101);
            if (result == 0x1A) continue;
            if (result != 0) throw EnumerationError("CM_Get_Device_ID_ListW", filter, result);
            return new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries);
        }
        throw EnumerationError("CM_Get_Device_ID_ListW repeated CR_BUFFER_SMALL", filter, 0x1A);
    }
    private static IOException EnumerationError(string api, string filter, uint result) =>
        CreateEnumerationError(api, filter, result, unchecked((int)MapCrToWin32Error(result, 31)));

    internal static IOException CreateEnumerationError(string api, string filter, uint result, int win32)
    {
        var error = new IOException($"{api}({filter}) failed (CONFIGRET=0x{result:X8}; Win32={win32}).", new Win32Exception(win32));
        BluetoothNativeFailure.At(error, api + "(" + filter + ")");
        error.Data["CONFIGRET"] = result;
        return error;
    }
    private static object? Property(uint node, PropertyKey key)
    {
        uint size = 0;
        if (GetProperty(node, &key, out uint type, null, ref size, 0) != 0x1A || size == 0) return null;
        if (size > 65_536) throw new IOException("PnP property too large.");
        byte[] buffer = new byte[size];
        fixed (byte* pointer = buffer) if (GetProperty(node, &key, out type, pointer, ref size, 0) != 0) return null;
        return size > buffer.Length ? null : DecodeProperty(type, buffer.AsSpan(0, (int)size));
    }
    public static object? DecodeProperty(uint type, ReadOnlySpan<byte> buffer) => type switch
    {
        3 when buffer.Length >= 1 => (object)(int)buffer[0],
        7 when buffer.Length >= 4 => System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(buffer),
        0x11 when buffer.Length >= 1 => buffer[0] != 0,
        0x12 when buffer.Length % 2 == 0 => Encoding.Unicode.GetString(buffer).TrimEnd('\0'),
        0x2012 when buffer.Length % 2 == 0 => Encoding.Unicode.GetString(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries),
        0x0D when buffer.Length == 16 => new Guid(buffer),
        _ => null
    };
    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_ID_List_SizeW")]
    private static partial uint GetListSize(out uint size, char* filter, uint flags);
    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_ID_ListW")]
    private static partial uint GetList(char* filter, char* buffer, uint size, uint flags);
    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Locate_DevNodeW")]
    private static partial uint Locate(out uint node, char* id, uint flags);
    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Get_DevNode_Status")]
    private static partial uint GetStatus(out uint flags, out uint problem, uint node, uint reserved);
    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Get_DevNode_PropertyW")]
    private static partial uint GetProperty(uint node, PropertyKey* key, out uint type, byte* buffer, ref uint size, uint flags);
    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_MapCrToWin32Err")]
    private static partial uint MapCrToWin32Error(uint result, uint defaultError);
}
