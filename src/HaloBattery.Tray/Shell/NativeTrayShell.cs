using System.ComponentModel;
using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Shell;

namespace HaloBattery.Tray.Shell;

internal readonly record struct TrayShellCall(uint Command, nint Window, uint Uid,
    NOTIFY_ICON_DATA_FLAGS Flags, nint Icon, string Tooltip, uint Version, Guid Guid);

internal sealed unsafe partial class NativeTrayShell : ITrayShellApi, IDisposable
{
    private readonly uint callbackMessage;
    private readonly Action<uint, nuint, nint> callback;
    private readonly Action<Exception> reportError;
    private readonly Func<TrayShellCall, bool>? testNotify;
    private readonly Func<nint>? testLoadBrand;
    private readonly Action<nint>? testDestroyBrand;
    private readonly Dictionary<uint, Owner> owners = [];
    private readonly Dictionary<string, Owner> reservations = new(StringComparer.Ordinal);
    private readonly LinkedList<Owner> inactiveOwners = new();
    internal const int MaximumInactiveOwners = 64;
    private nint brandIcon;
    private bool brandAttempted, disposed;

    internal NativeTrayShell(uint callbackMessage, Action<uint, nuint, nint> callback,
        Action<Exception> reportError, Func<TrayShellCall, bool>? testNotify = null,
        Func<nint>? testLoadBrand = null, Action<nint>? testDestroyBrand = null)
    {
        this.callbackMessage = callbackMessage; this.callback = callback; this.reportError = reportError;
        this.testNotify = testNotify; this.testLoadBrand = testLoadBrand; this.testDestroyBrand = testDestroyBrand;
    }

    /// <summary>#447: register each device under its own wire UID. Takes effect at the next ADD;
    /// the host deletes and re-adds every icon when this changes.</summary>
    internal bool SeparateIdentities { get; set; }

    internal HWND GetIconOwner(uint logicalId) => owners.TryGetValue(logicalId, out var owner)
        ? owner.Window.Handle : default;
    internal (HWND Window, uint Uid) GetIconIdentity(uint logicalId) => owners.TryGetValue(logicalId, out var owner)
        ? (owner.Window.Handle, owner.Uid) : default;

    private Owner CreateOwner(TrayEntry entry)
    {
        if (reservations.Remove(entry.Key, out var reserved))
        {
            inactiveOwners.Remove(reserved.Reservation!);
            reserved.Reservation = null;
            reserved.LogicalId = entry.Id;
            reserved.LastDeleteSucceeded = false;
            owners.Add(entry.Id, reserved);
            return reserved;
        }
        var window = new TrayWindow(compactOwner: true);
        // A new HWND has no registration to clear: it starts under the current mode's UID.
        var owner = new Owner(window, entry.Key, entry.Id) { Uid = TrayShellIdentity.WireUid(entry.Key, SeparateIdentities) };
        window.Message += (message, wParam, lParam) =>
        {
            // Only the central host observes TaskbarCreated/DPI and owns timers.
            // HWND, not the shared wire UID, selects the logical device callback.
            if (message == callbackMessage && TrayShellIdentity.TryNormalizeCallback(owner.LogicalId, owner.Uid, lParam, out var normalized))
                callback(message, wParam, normalized);
        };
        window.Error += reportError;
        owners.Add(entry.Id, owner);
        return owner;
    }

    internal int LastError { get; private set; }
    public bool Notify(TrayOperation operation, TrayEntry entry, nint icon = 0, string title = "", string body = "")
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!owners.TryGetValue(entry.Id, out var owner))
        {
            if (operation != TrayOperation.Add) return false;
            owner = CreateOwner(entry);
        }
        // A throwing/failed DELETE is never mistaken for a safe reservation.
        if (operation == TrayOperation.Delete) owner.LastDeleteSucceeded = false;
        if (operation == TrayOperation.Add)
        {
            uint wanted = TrayShellIdentity.WireUid(owner.Key, SeparateIdentities);
            if (owner.Uid != wanted)
            {
                // The identity mode changed since this HWND last registered. Clear anything a
                // rejected DELETE left under the old UID; this owner then holds exactly one icon.
                var stale = new NOTIFYICONDATAW { cbSize = (uint)sizeof(NOTIFYICONDATAW),
                    hWnd = owner.Window.Handle, uID = owner.Uid };
                Send(2, in stale);
                owner.PendingRestore = false; owner.Uid = wanted;
            }
        }
        var data = new NOTIFYICONDATAW
        {
            cbSize = (uint)sizeof(NOTIFYICONDATAW), hWnd = owner.Window.Handle,
            uID = owner.Uid, uCallbackMessage = callbackMessage,
        };
        uint command;
        switch (operation)
        {
            case TrayOperation.Add:
            case TrayOperation.Modify:
                command = operation == TrayOperation.Add ? 0u : 1u;
                data.uFlags = FullNotificationFlags;
                data.hIcon = new(icon);
                Copy(entry.Tooltip, data.szTip.AsSpan());
                break;
            case TrayOperation.Delete: command = 2; break;
            case TrayOperation.SetVersion: command = 4; data.Anonymous.uVersion = 4; break;
            case TrayOperation.Image:
                command = 1;
                data.uFlags = AnimationNotificationFlags;
                data.hIcon = new(icon);
                break;
            default: throw new ArgumentOutOfRangeException(nameof(operation));
        }
        bool success;
        if (operation == TrayOperation.Add)
        {
            // A rejected compensating DELETE may have left our branded ADD live.
            // Repair it in place before attempting another ADD against this HWND.
            if (owner.PendingRestore)
            {
                if (Send(1, in data)) { owner.PendingRestore = false; return true; }
                var deletion = data; deletion.uFlags = 0;
                if (!Send(2, in deletion)) return false;
                owner.PendingRestore = false;
            }
            var branded = data;
            // Windows keeps the icon and tooltip of the first ADD as the entry it lists in Settings.
            // The one shared preference is listed as the application. A device with its own
            // preference is listed by its own icon and its name alone: a tooltip with a reading
            // ("Mouse: 72%") would stay there long after that reading was true.
            bool ownIdentity = owner.Uid != TrayShellIdentity.SharedUid;
            bool restore = true;
            if (!ownIdentity)
            {
                nint brand = GetBrandIcon();
                if (brand != 0) branded.hIcon = new(brand);
                Copy(TrayShellIdentity.ApplicationTooltip, branded.szTip.AsSpan());
            }
            else if (entry.Label.Length != 0 && entry.Label != entry.Tooltip) Copy(entry.Label, branded.szTip.AsSpan());
            else restore = false; // Already the exact device HICON and tooltip.
            success = Send(0, in branded);
            if (success && restore)
            {
                owner.PendingRestore = true;
                success = Send(1, in data); // Immediately restore the exact device HICON and tooltip.
                if (success) owner.PendingRestore = false;
                else
                {
                    int restoreError = LastError;
                    var deletion = data; deletion.uFlags = 0;
                    if (Send(2, in deletion)) owner.PendingRestore = false;
                    LastError = restoreError;
                }
            }
        }
        else
        {
            success = Send(command, in data);
            if (operation == TrayOperation.Delete)
            {
                owner.LastDeleteSucceeded = success;
                if (success) owner.PendingRestore = false;
            }
        }
        if(operation is TrayOperation.Add or TrayOperation.SetVersion || !success && operation != TrayOperation.Image)
            Diagnostics.TrayTrace.Log($"Shell notify operation={operation} id={entry.Id} success={success} lastError={LastError}");
        return success;
    }
    private bool Send(uint command, in NOTIFYICONDATAW data)
    {
        bool success = testNotify is null
            ? PInvoke.Shell_NotifyIcon((NOTIFY_ICON_MESSAGE)command, in data)
            : testNotify(new(command, (nint)data.hWnd.Value, data.uID, data.uFlags,
                (nint)data.hIcon.Value, data.szTip.AsSpan().ToString().TrimEnd('\0'), data.Anonymous.uVersion, data.guidItem));
        LastError = success ? 0 : Marshal.GetLastPInvokeError();
        return success;
    }

    // Borrowed by the native owner only. The Shell retains this handle until disposal.
    internal nint GetBrandIcon()
    {
        if (brandAttempted) return brandIcon;
        brandAttempted = true;
        try
        {
            if (testLoadBrand is not null) brandIcon = testLoadBrand();
            else if (testNotify is null)
                brandIcon = LoadBrandImage(0, Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"), 1, 32, 32, 0x10);
        }
        catch (Exception error)
        {
            // Branding failure must not prevent real device icons from starting.
            try { reportError(error); } catch (Exception) { }
        }
        return brandIcon;
    }

    // Explorer rebinds retain active owners. A successfully removed device keeps
    // its HWND reservation for reuse by the SAME key in this process only. The
    // inactive LRU is bounded; eviction destroys the oldest inactive HWND. This
    // does not promise Windows preserves placement after NIM_DELETE/NIM_ADD.
    internal void ReleaseOwner(uint logicalId)
    {
        if (!owners.Remove(logicalId, out var owner)) return;
        owner.LogicalId = 0; // Ignore late callbacks while no device owns this HWND.
        if (!owner.LastDeleteSucceeded)
        {
            owner.Window.Dispose(); // Never reserve an uncertain Shell registration.
            return;
        }
        owner.Reservation = inactiveOwners.AddLast(owner);
        reservations.Add(owner.Key, owner);
        if (inactiveOwners.Count > MaximumInactiveOwners)
        {
            var oldest = inactiveOwners.First!.Value;
            inactiveOwners.RemoveFirst();
            reservations.Remove(oldest.Key);
            oldest.Reservation = null;
            oldest.Window.Dispose();
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Exception? failure = null;
        try
        {
            foreach (var owner in owners.Values)
            {
                var deletion = new NOTIFYICONDATAW { cbSize = (uint)sizeof(NOTIFYICONDATAW),
                    hWnd = owner.Window.Handle, uID = owner.Uid };
                try { Send(2, in deletion); }
                catch (Exception error) { failure ??= error; }
                finally { owner.Window.Dispose(); }
            }
        }
        finally
        {
            owners.Clear();
            foreach (var owner in inactiveOwners)
            {
                try { owner.Window.Dispose(); }
                catch (Exception error) { failure ??= error; }
            }
            inactiveOwners.Clear(); reservations.Clear();
            if (brandIcon != 0)
            {
                if (testDestroyBrand is not null) testDestroyBrand(brandIcon);
                else DestroyBrandIcon(brandIcon);
                brandIcon = 0;
            }
        }
        if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private sealed class Owner(TrayWindow window, string key, uint logicalId)
    {
        internal TrayWindow Window { get; } = window;
        internal string Key { get; } = key;
        internal uint LogicalId = logicalId;
        // The wire UID this HWND is, or was last, registered under.
        internal uint Uid = TrayShellIdentity.SharedUid;
        internal bool PendingRestore, LastDeleteSucceeded;
        internal LinkedListNode<Owner>? Reservation;
    }

    private const NOTIFY_ICON_DATA_FLAGS FullNotificationFlags = NOTIFY_ICON_DATA_FLAGS.NIF_MESSAGE |
        NOTIFY_ICON_DATA_FLAGS.NIF_ICON | NOTIFY_ICON_DATA_FLAGS.NIF_TIP | NOTIFY_ICON_DATA_FLAGS.NIF_SHOWTIP;
    // NIF_SHOWTIP is a behavior flag for VERSION_4; keep it on image-only
    // modifications as well. NIF_TIP is intentionally absent: no text reset.
    // https://learn.microsoft.com/windows/win32/api/shellapi/ns-shellapi-notifyicondataw
    internal static NOTIFY_ICON_DATA_FLAGS AnimationNotificationFlags =>
        NOTIFY_ICON_DATA_FLAGS.NIF_ICON | NOTIFY_ICON_DATA_FLAGS.NIF_SHOWTIP;
    [LibraryImport("user32.dll", EntryPoint = "LoadImageW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial nint LoadBrandImage(nint instance, string path, uint kind, int width, int height, uint flags);
    [LibraryImport("user32.dll", EntryPoint = "DestroyIcon")]
    [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DestroyBrandIcon(nint icon);
    internal static void Copy(string value, Span<char> destination)
    {
        destination.Clear();
        int length = Math.Min(value.Length, destination.Length - 1);
        if (length > 0 && char.IsHighSurrogate(value[length - 1])) length--;
        value.AsSpan(0, length).CopyTo(destination);
    }
    public static int TrayPixels() => TaskbarMetrics().Pixels;
    public static (uint Dpi,int Pixels) TaskbarMetrics() => TryTaskbarMetrics(out var metrics)
        ? (metrics.Dpi,metrics.Pixels) : (96,16);
    internal static bool TryTaskbarMetrics(out TrayShellMetrics metrics)
    {
        // Resolve a fresh Shell HWND on every attempt. A missing/new Explorer
        // taskbar is unavailable, not evidence that the actual monitor is96DPI.
        metrics = default;
        var taskbar=PInvoke.FindWindow("Shell_TrayWnd",null);
        if(taskbar.IsNull)return false;
        nint monitor=MonitorFromWindow((nint)taskbar.Value,2);
        if(monitor==0)return false;
        // PMv2-aware query of the actual Shell window. Do not query the hidden
        // callback HWND, which can remain on a different monitor.
        // https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-getdpiforwindow
        uint dpi=PInvoke.GetDpiForWindow(taskbar);
        string source="GetDpiForWindow";
        if(dpi==0)
        {
            if(GetDpiForMonitor(monitor,0,out dpi,out _) < 0 || dpi==0)return false;
            source="GetDpiForMonitor/fallback";
        }
        int metric=PInvoke.GetSystemMetricsForDpi((Windows.Win32.UI.WindowsAndMessaging.SYSTEM_METRICS_INDEX)49,dpi);
        if(metric<=0)return false;
        metrics=new(dpi,Math.Clamp(metric,1,256),(nint)taskbar.Value,monitor,source);
        return true;
    }
    [LibraryImport("user32.dll")] private static partial nint MonitorFromWindow(nint window,uint flags);
    [LibraryImport("shcore.dll")] private static partial int GetDpiForMonitor(nint monitor,int kind,out uint dpiX,out uint dpiY);
    public static bool LightTaskbar()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("SystemUsesLightTheme") is int value && value != 0;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        { return false; }
    }
}
