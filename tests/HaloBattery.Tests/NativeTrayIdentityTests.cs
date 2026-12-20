using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using HaloBattery.Core.Rendering;
using HaloBattery.Tray.Shell;
using Windows.Win32.UI.Shell;

namespace HaloBattery.Tests;

public sealed class NativeTrayIdentityTests
{
    // Real owner HWNDs/message pump, fake Shell transport: never registers an
    // icon with Explorer and never reads/writes the user's tray preferences.
    private sealed class Shell
    {
        internal readonly ConcurrentQueue<TrayShellCall> Calls = new();
        internal readonly ConcurrentDictionary<nint, byte> Live = new();
        internal bool RejectRestore, RejectDelete;
        internal int BrandLoads, BrandDestroys;
        internal NativeTrayShell Create(Action<uint, nuint, nint> callback, Action<Exception> error) =>
            new(TrayWindow.CallbackMessage, callback, error, Send,
                () => { BrandLoads++; return 900; },
                icon => { Assert.Equal((nint)900, icon); BrandDestroys++; });
        private bool Send(TrayShellCall call)
        {
            Calls.Enqueue(call);
            return call.Command switch
            {
                0 => Live.TryAdd(call.Window, 0),
                1 => !RejectRestore && Live.ContainsKey(call.Window),
                2 => !RejectDelete && Live.TryRemove(call.Window, out _),
                4 => Live.ContainsKey(call.Window),
                _ => false,
            };
        }
    }

    [Fact]
    public void MultipleDevicesHaveIndependentHiddenOwnersButOneWirePreferenceIdentity()
    {
        var shell = new Shell(); using var renderer = new IconRenderer();
        using var icon = renderer.RenderHIcon(new(72, Size:20));
        using var host = new NativeTrayHost(testNativeShellFactory:shell.Create);
        Assert.True(host.UpdateStatic("mouse", "Mouse 72%", icon));
        Assert.True(host.UpdateStatic("headset", "Headset 72%", icon));
        var mouse = host.Entries.Single(e => e.Key == "mouse");
        var headset = host.Entries.Single(e => e.Key == "headset");
        nint first = host.GetIconOwnerHandle(mouse.Id);
        nint second = host.GetIconOwnerHandle("headset");
        Assert.NotEqual(0, first); Assert.NotEqual(first, second);
        Assert.NotEqual(host.WindowHandle, first);
        Assert.Equal(first, host.GetIconOwnerHandle("mouse"));
        Assert.Equal(second, host.GetIconOwnerHandle(headset.Id));
        Assert.True(host.GetIconOwner("missing").IsNull);
        foreach (nint owner in new[] { first, second })
        {
            Assert.False(IsWindowVisible(owner));
            nint style = GetWindowLongPtrW(owner, -20);
            Assert.NotEqual(0, (long)style & 0x80); // TOOLWINDOW, never TOPMOST.
            Assert.NotEqual(0, (long)style & 0x08000000); // NOACTIVATE.
            Assert.Equal(0, (long)style & 8);
            Assert.True(GetWindowRect(owner, out var rectangle));
            Assert.InRange(rectangle.Right - rectangle.Left, 0, 1);
            Assert.InRange(rectangle.Bottom - rectangle.Top, 0, 1);
            Assert.Equal(host.FrameStats.ThreadId, GetWindowThreadProcessId(owner, out _));
        }
        Assert.All(shell.Calls, call =>
        {
            Assert.Equal(TrayShellIdentity.SharedUid, call.Uid);
            Assert.InRange(call.Uid, 1u, ushort.MaxValue);
            Assert.Equal(Guid.Empty, call.Guid);
            Assert.False(call.Flags.HasFlag(NOTIFY_ICON_DATA_FLAGS.NIF_GUID));
        });
    }

    [Fact]
    public void DeviceUidIsStableInTheUpperHalfAndTheApplicationIconKeepsTheSharedIdentity()
    {
        // Windows stores an icon's position and visibility per executable path and UID. These
        // values are that stored identity: changing the derivation forgets every user's choices.
        Assert.Equal(TrayShellIdentity.DeviceUid("logitech:1234"), TrayShellIdentity.DeviceUid("logitech:1234"));
        Assert.NotEqual(TrayShellIdentity.DeviceUid("logitech:1234"), TrayShellIdentity.DeviceUid("logitech:1235"));
        foreach (string key in new[] { "", "a", "demo:mouse", "bluetooth:00:11:22:33:44:55", new string('x', 4096) })
        {
            uint uid = TrayShellIdentity.DeviceUid(key);
            Assert.InRange(uid, 0x8000u, 0xFFFFu);
            Assert.Equal(uid, TrayShellIdentity.WireUid(key, separate: true));
            Assert.Equal(TrayShellIdentity.SharedUid, TrayShellIdentity.WireUid(key, separate: false));
        }
        Assert.Equal(0xBBBAu, TrayShellIdentity.DeviceUid("demo:mouse"));
        Assert.Equal(0xBE97u, TrayShellIdentity.DeviceUid("demo:keyboard"));
        Assert.Equal(TrayShellIdentity.SharedUid, TrayShellIdentity.WireUid(TrayShellIdentity.ApplicationKey, separate: true));
    }

    [Fact]
    public void SeparateIdentitiesRegisterEachDeviceUnderItsOwnUidWithItsOwnSnapshot()
    {
        var shell = new Shell(); using var renderer = new IconRenderer();
        using var icon = renderer.RenderHIcon(new(72, Size:20));
        using var host = new NativeTrayHost(testNativeShellFactory:shell.Create);
        host.SetSeparateIdentities(true);
        Assert.True(host.UpdateStatic("mouse", "Mouse 72%", icon));
        Assert.True(host.UpdateStatic("headset", "Headset 72%", icon));
        Assert.True(host.UpdateStatic(TrayShellIdentity.ApplicationKey, "No devices", icon));
        nint mouse = host.GetIconOwnerHandle("mouse"), headset = host.GetIconOwnerHandle("headset"),
            application = host.GetIconOwnerHandle(TrayShellIdentity.ApplicationKey);
        var calls = shell.Calls.ToArray();
        Assert.All(calls.Where(c => c.Window == mouse), c => Assert.Equal(TrayShellIdentity.DeviceUid("mouse"), c.Uid));
        Assert.All(calls.Where(c => c.Window == headset), c => Assert.Equal(TrayShellIdentity.DeviceUid("headset"), c.Uid));
        Assert.All(calls.Where(c => c.Window == application), c => Assert.Equal(TrayShellIdentity.SharedUid, c.Uid));
        Assert.NotEqual(TrayShellIdentity.DeviceUid("mouse"), TrayShellIdentity.DeviceUid("headset"));
        // Windows lists a device by the icon and tooltip of its first ADD: the device's own,
        // with no branded snapshot and therefore no restoring MODIFY.
        var added = calls.Where(c => c.Window == mouse).ToArray();
        Assert.Equal(new[] { 0u, 4u }, added.Select(c => c.Command));
        Assert.Equal("Mouse 72%", added[0].Tooltip);
        Assert.Equal(icon.DangerousGetHandle(), added[0].Icon);
        // The application icon is still the one branded "HaloBattery" preference.
        var app = calls.Where(c => c.Window == application).ToArray();
        Assert.Equal(new[] { 0u, 1u, 4u }, app.Select(c => c.Command));
        Assert.Equal(TrayShellIdentity.ApplicationTooltip, app[0].Tooltip);
        Assert.All(calls, c => { Assert.Equal(Guid.Empty, c.Guid); Assert.False(c.Flags.HasFlag(NOTIFY_ICON_DATA_FLAGS.NIF_GUID)); });

        // Shell_NotifyIconGetRect finds an icon by hWnd + uID: the flyout and the context menu
        // anchor on that pair, so it must be the UID the icon is registered under.
        Assert.Equal(((Windows.Win32.Foundation.HWND)mouse, TrayShellIdentity.DeviceUid("mouse")), host.GetIconIdentity("mouse"));
        Assert.Equal(((Windows.Win32.Foundation.HWND)headset, TrayShellIdentity.DeviceUid("headset")), host.GetIconIdentity("headset"));
        Assert.Equal(((Windows.Win32.Foundation.HWND)application, TrayShellIdentity.SharedUid), host.GetIconIdentity(TrayShellIdentity.ApplicationKey));
        Assert.Equal(default, host.GetIconIdentity("missing"));

        var callbacks = new ConcurrentQueue<uint>();
        host.Message += (message, _, packed) =>
        { if (message == TrayWindow.CallbackMessage) callbacks.Enqueue((uint)(nuint)packed >> 16); };
        SendMessageW(mouse, TrayWindow.CallbackMessage, 0, (nint)((TrayShellIdentity.SharedUid << 16) | 0x0202));
        SendMessageW(mouse, TrayWindow.CallbackMessage, 0, (nint)((TrayShellIdentity.DeviceUid("headset") << 16) | 0x0202));
        Assert.Empty(callbacks); // Only the UID this owner registered is its click.
        SendMessageW(mouse, TrayWindow.CallbackMessage, 0, (nint)((TrayShellIdentity.DeviceUid("mouse") << 16) | 0x0202));
        Assert.Equal(host.Entries.Single(e => e.Key == "mouse").Id, Assert.Single(callbacks));
    }

    [Fact]
    public void SeparateDeviceIsFirstAddedUnderItsNameAloneAndThenShowsItsRealTooltip()
    {
        // Windows keeps the first ADD's tooltip as the entry's name in Settings. A reading in it
        // ("Mouse: 72%") would stay there long after it was true.
        var shell = new Shell(); using var renderer = new IconRenderer();
        using var icon = renderer.RenderHIcon(new(72, Size:20));
        using var host = new NativeTrayHost(testNativeShellFactory:shell.Create);
        host.SetSeparateIdentities(true);
        Assert.True(host.UpdateStatic("mouse", "MX Master 3S: 72%", icon, "MX Master 3S"));
        var calls = shell.Calls.ToArray();
        Assert.Equal(new[] { 0u, 1u, 4u }, calls.Select(c => c.Command));
        Assert.Equal("MX Master 3S", calls[0].Tooltip);
        Assert.Equal(icon.DangerousGetHandle(), calls[0].Icon); // Its own icon, not the brand.
        Assert.Equal("MX Master 3S: 72%", calls[1].Tooltip);
        Assert.All(calls, c => Assert.Equal(TrayShellIdentity.DeviceUid("mouse"), c.Uid));
        Assert.Equal(0, shell.BrandLoads);
        // A later reading is an ordinary MODIFY with the real tooltip.
        shell.Calls.Clear();
        Assert.True(host.UpdateStatic("mouse", "MX Master 3S: 71%", icon, "MX Master 3S"));
        var update = Assert.Single(shell.Calls);
        Assert.Equal((1u, "MX Master 3S: 71%"), (update.Command, update.Tooltip));
        // Re-registration after an Explorer restart has no label argument and still uses the name.
        shell.Calls.Clear();
        host.ExplorerRestarted();
        Assert.True(host.UpdateStatic("mouse", "MX Master 3S: 71%", icon));
        Assert.Equal("MX Master 3S", shell.Calls.First(c => c.Command == 0).Tooltip);
    }

    [Fact]
    public void SharedIdentityStillAddsTheBrandedSnapshotWhateverLabelIsSupplied()
    {
        var shell = new Shell(); using var renderer = new IconRenderer();
        using var icon = renderer.RenderHIcon(new(72, Size:20));
        using var host = new NativeTrayHost(testNativeShellFactory:shell.Create);
        Assert.True(host.UpdateStatic("mouse", "MX Master 3S: 72%", icon, "MX Master 3S"));
        var calls = shell.Calls.ToArray();
        Assert.Equal(new[] { 0u, 1u, 4u }, calls.Select(c => c.Command));
        Assert.Equal(TrayShellIdentity.ApplicationTooltip, calls[0].Tooltip);
        Assert.Equal((nint)900, calls[0].Icon);
        Assert.Equal("MX Master 3S: 72%", calls[1].Tooltip);
        Assert.Equal(((Windows.Win32.Foundation.HWND)host.GetIconOwnerHandle("mouse"), TrayShellIdentity.SharedUid), host.GetIconIdentity("mouse"));
    }

    [Fact]
    public void FailedRestoreOfASeparateDeviceDeletesItsNameOnlyRegistrationAndRetries()
    {
        var shell = new Shell { RejectRestore = true }; using var renderer = new IconRenderer();
        using var icon = renderer.RenderHIcon(new(72, Size:20));
        using var host = new NativeTrayHost(testNativeShellFactory:shell.Create);
        host.SetSeparateIdentities(true);
        Assert.False(host.UpdateStatic("mouse", "Mouse: 72%", icon, "Mouse"));
        nint owner = host.GetIconOwnerHandle("mouse");
        bool noLiveIcon = false;
        OnOwner(host, () => noLiveIcon = shell.Live.IsEmpty);
        Assert.True(noLiveIcon);
        Assert.Contains(shell.Calls, c => c.Command == 2 && c.Window == owner && c.Uid == TrayShellIdentity.DeviceUid("mouse"));
        OnOwner(host, () => shell.RejectRestore = false);
        Assert.True(host.UpdateStatic("mouse", "Mouse: 72%", icon, "Mouse"));
        Assert.Equal(owner, host.GetIconOwnerHandle("mouse"));
    }

    [Fact]
    public void TrayApplicationLooksUpIconRectanglesByTheRegisteredIdentityAndSuppliesTheDeviceName()
    {
        // TrayApplication has no test harness; these are the call sites the behaviour above depends on.
        string source = File.ReadAllText(Path.Combine(ProviderContractTests.FindRepository(), "src", "HaloBattery.Tray", "Shell", "TrayApplication.cs"));
        int rectangle = source.IndexOf("private unsafe TrayAnchor? IconRectangle(TrayEntry entry)", StringComparison.Ordinal);
        string lookup = source[rectangle..source.IndexOf("Shell_NotifyIconGetRect", rectangle, StringComparison.Ordinal)];
        // Read once, so hWnd and uID describe the same registration, and passed through unchanged.
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(lookup, "GetIconIdentity"));
        Assert.Contains("var (owner,uid)=icons.GetIconIdentity(entry.Key);", lookup, StringComparison.Ordinal);
        Assert.Contains("hWnd=owner,uID=uid}", lookup, StringComparison.Ordinal);
        Assert.DoesNotContain("SharedUid", lookup, StringComparison.Ordinal);
        Assert.Contains("icons.UpdateAnimated(status.Key, tooltip, frames, DisplayName(status))", source, StringComparison.Ordinal);
        Assert.Contains("icons.UpdateStatic(status.Key, tooltip, icon, DisplayName(status))", source, StringComparison.Ordinal);
    }

    [Fact]
    public void SwitchingIdentityModeDeletesUnderTheOldUidAndReAddsUnderTheNewOneOnTheSameOwners()
    {
        var shell = new Shell(); using var renderer = new IconRenderer();
        using var icon = renderer.RenderHIcon(new(72, Size:20));
        using var host = new NativeTrayHost(testNativeShellFactory:shell.Create);
        Assert.True(host.UpdateStatic("mouse", "Mouse", icon));
        Assert.True(host.UpdateStatic("keyboard", "Keyboard", icon));
        nint mouse = host.GetIconOwnerHandle("mouse"), keyboard = host.GetIconOwnerHandle("keyboard");
        foreach (bool separate in new[] { true, false })
        {
            shell.Calls.Clear();
            host.SetSeparateIdentities(separate);
            host.SetSeparateIdentities(separate); // Unchanged: no second re-registration.
            Assert.True(host.UpdateStatic("mouse", "Mouse", icon));
            Assert.True(host.UpdateStatic("keyboard", "Keyboard", icon));
            Assert.Equal(2, host.RegisteredCount);
            Assert.Equal(mouse, host.GetIconOwnerHandle("mouse"));
            Assert.Equal(keyboard, host.GetIconOwnerHandle("keyboard"));
            foreach (var (window, key) in new[] { (mouse, "mouse"), (keyboard, "keyboard") })
            {
                uint before = TrayShellIdentity.WireUid(key, !separate), after = TrayShellIdentity.WireUid(key, separate);
                var calls = shell.Calls.Where(c => c.Window == window).ToArray();
                int deleted = Array.FindIndex(calls, c => c.Command == 2 && c.Uid == before);
                int added = Array.FindIndex(calls, c => c.Command == 0);
                Assert.True(deleted >= 0 && added > deleted);
                Assert.Equal(after, calls[added].Uid);
                Assert.Equal(1, calls.Count(c => c.Command == 0)); // Exactly one live icon per owner.
                Assert.All(calls.Skip(added), c => Assert.Equal(after, c.Uid));
            }
            Assert.Equal(2, shell.Live.Count);
        }
    }

    [Fact]
    public void ActualOwnerWindowSelectsLogicalDeviceWhileCoordinatesAndClickActionSurvive()
    {
        var shell = new Shell(); using var renderer = new IconRenderer();
        using var icon = renderer.RenderHIcon(new(46, Size:20));
        using var host = new NativeTrayHost(testNativeShellFactory:shell.Create);
        host.UpdateStatic("mouse", "Mouse", icon); host.UpdateStatic("keyboard", "Keyboard", icon);
        var callbacks = new ConcurrentQueue<(uint Id, uint Action, nuint Point)>();
        host.Message += (message, point, packed) =>
        {
            if (message == TrayWindow.CallbackMessage)
                callbacks.Enqueue(((uint)(nuint)packed >> 16, (uint)(nuint)packed & 0xFFFF, point));
        };
        nuint coordinates = unchecked((nuint)((uint)(ushort)-45 | ((uint)(ushort)1240 << 16)));
        foreach (var entry in host.Entries)
        {
            nint owner = host.GetIconOwnerHandle(entry.Id);
            SendMessageW(owner, TrayWindow.CallbackMessage, coordinates,
                (nint)((TrayShellIdentity.SharedUid << 16) | 0x0202));
            Assert.Equal((entry.Id, 0x0202u, coordinates), callbacks.Last());
            SendMessageW(owner, TrayWindow.CallbackMessage, coordinates, (nint)((3u << 16) | 0x0202));
            SendMessageW(owner, TrayWindow.CallbackMessage, coordinates,
                (nint)((TrayShellIdentity.SharedUid << 16) | 0x0200));
        }
        Assert.Equal(2, callbacks.Count); // Foreign UID and hover never escape.
    }

    [Fact]
    public void UpdatesThemeDpiAndExplorerRebindRetainOwnersAndSuccessfulRemovalReservesThem()
    {
        var shell = new Shell(); using var renderer = new IconRenderer();
        using var icon = renderer.RenderHIcon(new(46, Size:20));
        var environment = new NativeTrayEnvironment((nint)10, (nint)20, 120, 20, false, false);
        using var host = new NativeTrayHost(testNativeShellFactory:shell.Create, environmentProbe:() => environment);
        host.UpdateStatic("mouse", "Mouse", icon); host.UpdateStatic("keyboard", "Keyboard", icon);
        nint mouse = host.GetIconOwnerHandle("mouse");
        nint keyboard = host.GetIconOwnerHandle("keyboard");
        shell.Calls.Clear();
        environment = environment with { Dpi = 144, PhysicalPixels = 24, LightSystemTheme = true, LightAppTheme = true };
        SendMessageW(host.WindowHandle, 0x001A, 0, 0);
        Assert.True(host.UpdateStatic("mouse", "Mouse changed", icon));
        Assert.All(shell.Calls, call => Assert.Equal(1u, call.Command));
        host.ExplorerRestarted();
        Assert.True(host.UpdateStatic("mouse", "Mouse changed", icon));
        Assert.True(host.UpdateStatic("keyboard", "Keyboard", icon));
        Assert.Equal(mouse, host.GetIconOwnerHandle("mouse"));
        Assert.Equal(keyboard, host.GetIconOwnerHandle("keyboard"));
        host.Remove("mouse");
        Assert.True(IsWindow(mouse)); Assert.True(IsWindow(keyboard));
        Assert.True(host.GetIconOwner("mouse").IsNull);
        Assert.False(shell.Live.ContainsKey(mouse));
        Assert.True(shell.Live.ContainsKey(keyboard));
    }

    [Fact]
    public void BrandingIsOnlyTheAddSnapshotAndItsOwnedHandleRetiresExactlyOnce()
    {
        var shell = new Shell(); using var renderer = new IconRenderer();
        using var icon = renderer.RenderHIcon(new(72, Size:20));
        var host = new NativeTrayHost(testNativeShellFactory:shell.Create);
        nint mouse, keyboard;
        try
        {
            Assert.True(host.UpdateStatic("mouse", "Mouse 72%", icon));
            var first = shell.Calls.ToArray();
            Assert.Equal(new[] { 0u, 1u, 4u }, first.Select(c => c.Command));
            Assert.Equal(TrayShellIdentity.ApplicationTooltip, first[0].Tooltip);
            Assert.Equal((nint)900, first[0].Icon);
            Assert.Equal("Mouse 72%", first[1].Tooltip);
            Assert.Equal(icon.DangerousGetHandle(), first[1].Icon);
            Assert.Equal(4u, first[2].Version);
            host.UpdateStatic("keyboard", "Keyboard", icon);
            mouse = host.GetIconOwnerHandle("mouse");
            keyboard = host.GetIconOwnerHandle("keyboard");
            host.UpdateStatic("mouse", "Mouse 71%", icon);
            Assert.Equal(icon.DangerousGetHandle(), shell.Calls.Last().Icon);
            Assert.Equal(1, shell.BrandLoads); Assert.Equal(0, shell.BrandDestroys);
            host.Remove("mouse"); Assert.Equal(0, shell.BrandDestroys);
        }
        finally { host.Dispose(); }
        host.Dispose();
        Assert.False(IsWindow(mouse)); Assert.False(IsWindow(keyboard));
        Assert.Empty(shell.Live); Assert.Equal(1, shell.BrandDestroys);
    }

    [Fact]
    public void ReconnectedDeviceReusesItsReservedWindowWithNewLogicalIdAndNoRetainedImage()
    {
        var shell = new Shell(); using var renderer = new IconRenderer();
        using var host = new NativeTrayHost(testNativeShellFactory:shell.Create);
        var initialIcon = renderer.RenderHIcon(new(72, Size:20));
        Assert.True(host.UpdateStatic("mouse", "Mouse", initialIcon));
        uint initialId = Assert.Single(host.Entries).Id;
        nint owner = host.GetIconOwnerHandle("mouse");
        initialIcon.Dispose(); // The host's lease is now the sole HICON owner.
        host.Remove("mouse");
        Assert.True(IsWindow(owner)); Assert.Empty(host.Entries);
        Assert.Equal(0, host.FrameStats.RetainedHIcons);
        Assert.Throws<System.ComponentModel.Win32Exception>(() => initialIcon.Inspect());

        var callbacks = new ConcurrentQueue<uint>();
        host.Message += (message, _, packed) =>
        { if (message == TrayWindow.CallbackMessage) callbacks.Enqueue((uint)(nuint)packed >> 16); };
        nint nativeClick = (nint)((TrayShellIdentity.SharedUid << 16) | 0x0202);
        SendMessageW(owner, TrayWindow.CallbackMessage, 0, nativeClick);
        Assert.Empty(callbacks); // Inactive reservations never route a click.

        using var returnedIcon = renderer.RenderHIcon(new(71, Size:20));
        Assert.True(host.UpdateStatic("mouse", "Mouse returned", returnedIcon));
        uint returnedId = Assert.Single(host.Entries).Id;
        Assert.NotEqual(initialId, returnedId);
        Assert.True(host.GetIconOwner(initialId).IsNull);
        Assert.Equal(owner, host.GetIconOwnerHandle(returnedId));
        SendMessageW(owner, TrayWindow.CallbackMessage, 0, nativeClick);
        Assert.Equal(returnedId, Assert.Single(callbacks));
    }

    [Fact]
    public void InactiveOwnerReservationsAreBoundedAndEvictTheLeastRecentlyUsedKey()
    {
        var shell = new Shell(); using var renderer = new IconRenderer();
        using var icon = renderer.RenderHIcon(new(72, Size:20));
        using var host = new NativeTrayHost(testNativeShellFactory:shell.Create);
        var windows = new List<nint>();
        for (int i = 0; i < NativeTrayShell.MaximumInactiveOwners; i++)
        {
            string key = "device:" + i;
            Assert.True(host.UpdateStatic(key, key, icon));
            windows.Add(host.GetIconOwnerHandle(key));
            host.Remove(key);
        }
        // Reusing the oldest reservation makes it the newest inactive owner.
        Assert.True(host.UpdateStatic("device:0", "Device zero returned", icon));
        Assert.Equal(windows[0], host.GetIconOwnerHandle("device:0"));
        host.Remove("device:0");
        Assert.True(host.UpdateStatic("new-device", "New device", icon));
        windows.Add(host.GetIconOwnerHandle("new-device"));
        host.Remove("new-device");
        Assert.False(IsWindow(windows[1]));
        Assert.True(IsWindow(windows[0]));
        Assert.Equal(NativeTrayShell.MaximumInactiveOwners, windows.Count(IsWindow));
        Assert.Empty(host.Entries); Assert.Equal(0, host.FrameStats.RetainedHIcons);
        host.Dispose();
        Assert.All(windows, window => Assert.False(IsWindow(window)));
    }

    [Fact]
    public void FailedRemoveDeleteRetiresTheUncertainOwnerInsteadOfReservingIt()
    {
        var shell = new Shell(); using var renderer = new IconRenderer();
        using var icon = renderer.RenderHIcon(new(72, Size:20));
        using var host = new NativeTrayHost(testNativeShellFactory:shell.Create);
        Assert.True(host.UpdateStatic("mouse", "Mouse", icon));
        nint owner = host.GetIconOwnerHandle("mouse");
        OnOwner(host, () => shell.RejectDelete = true);
        host.Remove("mouse");
        Assert.False(IsWindow(owner));
        Assert.True(host.GetIconOwner("mouse").IsNull);
        Assert.Equal(0, host.FrameStats.RetainedHIcons);
        Assert.Contains(shell.Calls, call => call.Command == 2 && call.Window == owner);
    }

    [Fact]
    public void FailedLiveRestoreDeletesBrandedRegistrationAndRetriesWithSameOwner()
    {
        var shell = new Shell { RejectRestore = true }; using var renderer = new IconRenderer();
        using var icon = renderer.RenderHIcon(new(72, Size:20));
        using var host = new NativeTrayHost(testNativeShellFactory:shell.Create);
        Assert.False(host.UpdateStatic("mouse", "Mouse", icon));
        nint owner = host.GetIconOwnerHandle("mouse");
        bool noLiveIcon = false;
        OnOwner(host, () => noLiveIcon = shell.Live.IsEmpty);
        Assert.True(noLiveIcon);
        Assert.Contains(shell.Calls, c => c.Command == 2 && c.Window == owner);
        OnOwner(host, () => shell.RejectRestore = false);
        Assert.True(host.UpdateStatic("mouse", "Mouse", icon));
        Assert.Equal(owner, host.GetIconOwnerHandle("mouse"));
        Assert.Equal(1, shell.BrandLoads);
    }

    [Fact]
    public void FailedCompensatingDeleteRepairsSurvivingBrandedIconWithoutReplacingItsOwner()
    {
        var shell = new Shell { RejectRestore = true, RejectDelete = true }; using var renderer = new IconRenderer();
        using var icon = renderer.RenderHIcon(new(72, Size:20));
        using var host = new NativeTrayHost(testNativeShellFactory:shell.Create);
        Assert.False(host.UpdateStatic("mouse", "Mouse", icon));
        nint owner = host.GetIconOwnerHandle("mouse");
        Assert.True(shell.Live.ContainsKey(owner));
        OnOwner(host, () => { shell.RejectRestore = false; shell.RejectDelete = false; shell.Calls.Clear(); });
        Assert.True(host.UpdateStatic("mouse", "Mouse", icon));
        // The native recovery timer may repair it before the explicit update.
        // Either route must modify in place, never DELETE/ADD the surviving owner.
        Assert.All(shell.Calls, call => Assert.True(call.Command is 1 or 4));
        Assert.Contains(shell.Calls, call => call.Command == 4);
        Assert.Equal(owner, host.GetIconOwnerHandle("mouse"));
        Assert.Equal(icon.DangerousGetHandle(), shell.Calls.First().Icon);
        Assert.Equal("Mouse", shell.Calls.First().Tooltip);
    }

    private static void OnOwner(NativeTrayHost host, Action action)
    {
        void Callback(uint message, nuint point, nint packed)
        { if (message == TrayWindow.CallbackMessage) action(); }
        host.Message += Callback;
        try { SendMessageW(host.WindowHandle, TrayWindow.CallbackMessage, 0, unchecked((nint)((0xFFFFu << 16) | 0x0202u))); }
        finally { host.Message -= Callback; }
    }

    [StructLayout(LayoutKind.Sequential)] private struct Rectangle { internal int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] [return:MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindow(nint window);
    [DllImport("user32.dll")] [return:MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern nint GetWindowLongPtrW(nint window, int index);
    [DllImport("user32.dll")] [return:MarshalAs(UnmanagedType.Bool)] private static extern bool GetWindowRect(nint window, out Rectangle rectangle);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint process);
    [DllImport("user32.dll")] private static extern nint SendMessageW(nint window, uint message, nuint wparam, nint lparam);
}
