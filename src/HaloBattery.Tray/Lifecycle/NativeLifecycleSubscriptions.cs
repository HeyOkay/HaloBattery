using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace HaloBattery.Tray.Lifecycle;

/// <summary>Native HID interface membership and ordinary Windows power/theme broadcasts.</summary>
internal sealed class NativeLifecycleSubscriptions : IDisposable
{
    private readonly Action<LifecycleSignal> sink;
    private CfgMgrDeviceNotifications? devices;
    private int disposed;

    internal NativeLifecycleSubscriptions(Action<LifecycleSignal> sink, Action<DeviceInterfaceChange?> interfaceChanged)
    {
        this.sink = sink;
        try
        {
            SystemEvents.UserPreferenceChanged += PreferencesChanged;
            SystemEvents.PowerModeChanged += PowerChanged;
            // TrayApplication starts its first poll immediately after subscribing.
            devices = new CfgMgrDeviceNotifications(DeviceEvents.Interfaces, interfaceChanged);
        }
        catch { Dispose(); throw; }
    }

    private void PreferencesChanged(object sender, UserPreferenceChangedEventArgs args) => Publish(LifecycleSignal.ThemeChanged);
    private void PowerChanged(object sender, PowerModeChangedEventArgs args)
    {
        if (args.Mode == PowerModes.Suspend) Publish(LifecycleSignal.Suspend);
        else if (args.Mode == PowerModes.Resume) Publish(LifecycleSignal.Resume);
    }
    private void Publish(LifecycleSignal signal)
    {
        if (Volatile.Read(ref disposed) == 0) sink(signal);
    }
    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        SystemEvents.UserPreferenceChanged -= PreferencesChanged;
        SystemEvents.PowerModeChanged -= PowerChanged;
        devices?.Dispose(); devices = null;
    }
}

// cfgmgr32.h:1312-1364. CM_NOTIFY_EVENT_DATA contains two DWORDs followed by
// DeviceInterface.ClassGuid and a variable-length, NUL-terminated UTF-16 link.
// Only routing hints leave the native callback. A link can contain a serial number.
internal readonly record struct DeviceInterfaceChange(ushort VendorId, ushort ProductId, bool Arrived, bool IsHid)
{
    internal static DeviceInterfaceChange? Parse(uint action, ReadOnlySpan<byte> data)
    {
        const int linkOffset = 24;
        if (action > 1 || data.Length < linkOffset + 2 || data.Length % 2 != 0 ||
            MemoryMarshal.Read<uint>(data) != 0) return null;
        Guid type = new(data[8..linkOffset]);
        if (type != DeviceEvents.Hid && type != DeviceEvents.Usb) return null;

        var link = MemoryMarshal.Cast<byte, char>(data[linkOffset..]);
        int end = link.IndexOf('\0');
        if (end < 0) return null;
        link = link[..end];
        // Restrict parsing to the hardware component, never the instance/serial.
        int separator = link.IndexOf('#');
        if (separator < 0) return null;
        var id = link[(separator + 1)..];
        if (id.Length < 18 || !id.StartsWith("VID_", StringComparison.OrdinalIgnoreCase) ||
            !id[8..].StartsWith("&PID_", StringComparison.OrdinalIgnoreCase) || id[17] is not ('&' or '#') ||
            !ushort.TryParse(id.Slice(4, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var vid) || vid == 0 ||
            !ushort.TryParse(id.Slice(13, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var pid))
            return null;
        return new DeviceInterfaceChange(vid, pid, action == 0, type == DeviceEvents.Hid);
    }
}

// ABI source: Windows SDK 10.0.26100.0 um/cfgmgr32.h:55 (MAX_DEVICE_ID_LEN=200),
// 1274-1306 CM_NOTIFY_FILTER,1312-1333 CM_NOTIFY_ACTION,1368-1381 callback,
// 4657-4669 registration/unregistration. CM_NOTIFY_FILTER's largest union member
// is WCHAR[200], following four DWORDs:416 bytes. GUID_DEVINTERFACE_HID is the
// SDK shared/hidclass.h interface class; halo/device_events.py (#569) also listens
// for GUID_DEVINTERFACE_USB_DEVICE (usbiodef.h) and GUID_BTHPORT_DEVICE_INTERFACE
// (bthdef.h). No request is sent to any device.
internal sealed unsafe partial class CfgMgrDeviceNotifications : IDisposable
{
    [StructLayout(LayoutKind.Explicit, Size = 416)]
    private struct Filter
    {
        [FieldOffset(0)] public uint Size;
        [FieldOffset(8)] public uint Type;
        [FieldOffset(16)] public Guid ClassGuid;
    }

    private readonly Action<DeviceInterfaceChange?> changed;
    private readonly Queue<DeviceInterfaceChange?> pending = new();
    private GCHandle context;
    private readonly List<nint> registrations = [];
    private int disposed;
    private bool queued;

    internal CfgMgrDeviceNotifications(IReadOnlyList<Guid> interfaces, Action changed)
        : this(interfaces, _ => changed()) { }

    internal CfgMgrDeviceNotifications(IReadOnlyList<Guid> interfaces, Action<DeviceInterfaceChange?> changed)
    {
        this.changed = changed;
        context = GCHandle.Alloc(this);
        uint failure = 0;
        foreach (var classGuid in interfaces)
        {
            // Like DeviceEventWatcher: each interface class is optional; the watcher
            // runs while at least one registration was accepted.
            var filter = new Filter { Size = (uint)sizeof(Filter), Type = 0, ClassGuid = classGuid };
            uint result = CM_Register_Notification(&filter, GCHandle.ToIntPtr(context), &Callback, out nint registration);
            if (result == 0) registrations.Add(registration);
            else failure = result;
        }
        if (registrations.Count == 0)
        {
            context.Free();
            throw new IOException("CM_Register_Notification failed: " + failure);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint Callback(nint notification, nint context, uint action, nint data, uint dataSize)
    {
        try
        {
            if (GCHandle.FromIntPtr(context).Target is CfgMgrDeviceNotifications owner && action <= 1)
            {
                // Never execute consumer code in a cfgmgr32 callback: consumers may
                // dispose the owner, and unregister must not wait on its own callback.
                ReadOnlySpan<byte> payload = data != 0 && dataSize <= 65536
                    ? new ReadOnlySpan<byte>((void*)data, (int)dataSize) : default;
                var change = DeviceInterfaceChange.Parse(action, payload);
                lock (owner.pending)
                {
                    if (Volatile.Read(ref owner.disposed) != 0) return 0;
                    owner.pending.Enqueue(change);
                    if (!owner.queued)
                        owner.queued = ThreadPool.UnsafeQueueUserWorkItem(static state => state.Deliver(), owner, preferLocal: false);
                }
            }
        }
        catch (Exception) { /* A managed exception must never unwind into cfgmgr32. */ }
        return 0;
    }

    private void Deliver()
    {
        // A dock can report several different interfaces before this worker runs.
        while (Volatile.Read(ref disposed) == 0)
        {
            DeviceInterfaceChange? change;
            lock (pending)
            {
                if (!pending.TryDequeue(out change)) { queued = false; return; }
            }
            try { changed(change); } catch (Exception) { }
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        uint failure = 0;
        foreach (nint registration in registrations)
        {
            uint result = CM_Unregister_Notification(registration);
            if (result != 0) failure = result;
        }
        registrations.Clear();
        if (failure != 0)
        {
            // A failed unregister is not permission to free a live callback context.
            // Keep the rooted inert owner rather than expose a native use-after-free.
            throw new IOException("CM_Unregister_Notification failed: " + failure);
        }
        context.Free();
    }

    [LibraryImport("cfgmgr32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint CM_Register_Notification(Filter* filter, nint context,
        delegate* unmanaged[Stdcall]<nint, nint, uint, nint, uint, uint> callback, out nint registration);
    [LibraryImport("cfgmgr32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint CM_Unregister_Notification(nint registration);
}
