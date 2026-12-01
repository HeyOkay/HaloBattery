using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Windows.Devices.Bluetooth;
using Windows.Win32.Devices.Properties;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Devices.DeviceAndDriverInstallation;

namespace HaloBattery.Core.Transport;

public sealed record BluetoothNode(string InstanceId, string? Name, string Status, object? Battery, bool? Connected);
public sealed record BluetoothConnection(string Address, bool? Connected, string? Name = null, uint? Class = null, bool LowEnergy = false, bool Error = false);
public sealed record BluetoothSnapshot(IReadOnlyList<BluetoothNode> Nodes, IReadOnlyList<BluetoothConnection> Connections);
public interface IBluetoothSnapshotSource
{
    Task<BluetoothSnapshot> ReadAsync(CancellationToken cancellationToken);
}

/// <summary>Present per-node PnP properties and WinRT connection/classification, matching bluetooth_native.py.</summary>
public sealed class BluetoothNativeSource : IBluetoothSnapshotSource
{
    public async Task<BluetoothSnapshot> ReadAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var nodes = PnpCfgMgr32.ReadNodes(cancellationToken);
        var connections = new List<BluetoothConnection>();
        foreach (var root in nodes.Select(n => Regex.Match(n.InstanceId, @"^(BTHENUM|BTHLE)\\DEV_([0-9A-F]{12})", RegexOptions.IgnoreCase)).Where(m => m.Success).Select(m => (Le: m.Groups[1].Value.Equals("BTHLE", StringComparison.OrdinalIgnoreCase), Mac: m.Groups[2].Value.ToUpperInvariant())).Distinct())
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(3));
            ulong address = Convert.ToUInt64(root.Mac, 16);
            try
            {
                if (root.Le)
                {
                    using var device = await BluetoothLEDevice.FromBluetoothAddressAsync(address).AsTask(timeout.Token).ConfigureAwait(false);
                    connections.Add(device is null ? new(root.Mac, null, Error: true) : new(root.Mac, device.ConnectionStatus == BluetoothConnectionStatus.Connected, device.Name, device.Appearance.RawValue, true));
                }
                else
                {
                    using var device = await BluetoothDevice.FromBluetoothAddressAsync(address).AsTask(timeout.Token).ConfigureAwait(false);
                    connections.Add(device is null ? new(root.Mac, null, Error: true) : new(root.Mac, device.ConnectionStatus == BluetoothConnectionStatus.Connected, device.Name, device.ClassOfDevice.RawValue));
                }
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                connections.Add(new(root.Mac, null, LowEnergy: root.Le, Error: true));
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                connections.Add(new(root.Mac, null, LowEnergy: root.Le, Error: true));
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        return new(nodes, connections);
    }
}

// CsWin32-generated documented cfgmgr32 W APIs and DEVPROPKEY layout. Values match bluetooth_native.py.
public static unsafe partial class PnpCfgMgr32
{
    private static readonly DEVPROPKEY NameKey = new()
    {
        fmtid = new("B725F130-47EF-101A-A5F1-02608C9EEBAC"),
        pid = 10
    };
    private static readonly DEVPROPKEY BatteryKey = new()
    {
        fmtid = new("104EA319-6EE2-4701-BD47-8DDBF425BBE5"),
        pid = 2
    };
    private static readonly DEVPROPKEY ConnectionKey = new()
    {
        fmtid = new("83DA6326-97A6-4088-9453-A1923F573B29"),
        pid = 15
    };
    public static IReadOnlyList<BluetoothNode> ReadNodes(CancellationToken token = default)
    {
        var result = new List<BluetoothNode>();
        foreach (string enumerator in new[]
        {
            "BTHENUM",
            "BTHLE",
            "BTHLEDEVICE"
        }

        )
        {
            foreach (string id in DeviceIds(enumerator))
            {
                token.ThrowIfCancellationRequested();
                uint node;
                fixed (char* idPointer = id)
                    if (PInvoke.CM_Locate_DevNode(out node, new PWSTR(idPointer), 0) != 0)
                        continue;
                var statusResult = PInvoke.CM_Get_DevNode_Status(out CM_DEVNODE_STATUS_FLAGS flags, out CM_PROB problem, node, 0);
                result.Add(new(id.ToUpperInvariant(), Property(node, NameKey) as string, statusResult != 0 ? "Unknown" : (((uint)flags & 0x400) != 0 || problem != 0 ? "Error" : "OK"), Property(node, BatteryKey), Property(node, ConnectionKey) as bool? ));
            }
        }

        return result;
    }

    private static string[] DeviceIds(string filter)
    {
        for (int attempt = 0; attempt < 4; attempt++)
        {
            if (PInvoke.CM_Get_Device_ID_List_Size(out uint size, filter, 0x101) != 0)
                throw new IOException("CM_Get_Device_ID_List_Size failed.");
            if (size > 1048576)
                throw new IOException("PnP device list too large.");
            char[] buffer = new char[size + 1];
            uint code;
            fixed (char* p = buffer)
                code = (uint)PInvoke.CM_Get_Device_ID_List(filter, new PZZWSTR(p), (uint)buffer.Length, 0x101);
            if (code == 0x1A)
                continue;
            if (code != 0)
                throw new IOException("CM_Get_Device_ID_List failed.");
            return new string (buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries);
        }

        throw new IOException("PnP device list changed repeatedly.");
    }

    private static object? Property(uint node, DEVPROPKEY key)
    {
        uint size = 0;
        DEVPROPTYPE type;
        if ((uint)PInvoke.CM_Get_DevNode_Property(node, in key, out type, null, ref size, 0) != 0x1A || size == 0)
            return null;
        if (size > 65536)
            throw new IOException("PnP property too large.");
        byte[] buffer = new byte[size];
        fixed (byte* p = buffer)
            if ((uint)PInvoke.CM_Get_DevNode_Property(node, in key, out type, p, ref size, 0) != 0)
                return null;
        if (size > buffer.Length)
            return null;
        return (uint)type switch
        {
            3 when size >= 1 => (object)(int)buffer[0],
            7 when size >= 4 => BitConverter.ToUInt32(buffer),
            0x11 when size >= 1 => buffer[0] != 0,
            0x12 when size % 2 == 0 => Encoding.Unicode.GetString(buffer, 0, (int)size).TrimEnd('\0'),
            _ => null
        };
    }
}
