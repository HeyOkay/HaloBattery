using HaloBattery.Tray.Shell;

namespace HaloBattery.Tests;

public sealed class TrayShellTests
{
    private sealed class FakeShell : ITrayShellApi
    {
        public readonly List<(TrayOperation Operation, TrayEntry Entry, nint Icon)> Calls = [];
        public Func<TrayOperation, bool> Accept = _ => true;
        public bool Notify(TrayOperation operation, TrayEntry entry, nint icon = 0, string title = "", string body = "")
        { Calls.Add((operation, entry, icon)); return Accept(operation); }
    }
    [Fact]
    public void AddUsesVersion4ModifyThenDeleteWithoutRetainingHandles()
    {
        var api = new FakeShell();
        using (var manager = new TrayIconManager(api))
        {
            Assert.True(manager.Update("mouse", "50%", 123));
            Assert.True(manager.Update("mouse", "49%", 456));
            Assert.Equal(new[] { TrayOperation.Add, TrayOperation.SetVersion, TrayOperation.Modify }, api.Calls.Select(c => c.Operation));
            Assert.Equal(api.Calls[0].Entry.Id, api.Calls[2].Entry.Id);
            Assert.Equal("49%", Assert.Single(manager.Entries).Tooltip);
        }
        Assert.Equal(TrayOperation.Delete, api.Calls[^1].Operation);
    }
    [Fact]
    public void FailedAddAndModifyRetryAndDoNotBlockOtherDevices()
    {
        var api = new FakeShell { Accept = _ => false };
        using var manager = new TrayIconManager(api);
        Assert.False(manager.Update("bad", "", 1));
        api.Accept = _ => true;
        Assert.True(manager.Update("good", "", 2));
        Assert.True(manager.Update("bad", "", 3));
        api.Accept = operation => operation is not (TrayOperation.Modify or TrayOperation.Add);
        Assert.False(manager.Update("bad", "", 4));
        api.Accept = _ => true;
        Assert.True(manager.Update("bad", "", 5));
        Assert.Equal(TrayOperation.Modify, api.Calls[^1].Operation);
        Assert.NotEqual(manager.Find(1)!.Guid, manager.Find(2)!.Guid);
    }
    [Fact]
    public void MissingShellEntryRecoversByAddButSurvivingGuidCanStillModifyAfterTransientFailure()
    {
        var api = new FakeShell();
        using var manager = new TrayIconManager(api);
        Assert.True(manager.Update("mouse", "", 1));
        api.Accept = op => op != TrayOperation.Modify;
        Assert.True(manager.Update("mouse", "", 2));
        Assert.Equal(new[] { TrayOperation.Modify, TrayOperation.Add, TrayOperation.SetVersion }, api.Calls.TakeLast(3).Select(c => c.Operation));
        api.Accept = _ => false;
        Assert.False(manager.Update("mouse", "", 3));
        api.Accept = op => op != TrayOperation.Add; // GUID still exists, so Add would fail forever
        Assert.True(manager.Update("mouse", "", 4));
        Assert.Equal(TrayOperation.Modify, api.Calls[^1].Operation);
    }
    [Fact]
    public void ExplorerRestartForcesReAddWithSameIdentityAndNoResurrectionAfterStop()
    {
        var api = new FakeShell();
        var manager = new TrayIconManager(api);
        manager.Update("mouse", "", 1);
        var identity = Assert.Single(manager.Entries);
        manager.ExplorerRestarted();
        manager.Update("mouse", "", 2);
        Assert.Equal(TrayOperation.Add, api.Calls[^2].Operation);
        Assert.Equal(identity.Id, api.Calls[^2].Entry.Id);
        Assert.Equal(identity.Guid, api.Calls[^2].Entry.Guid);
        manager.Dispose(); manager.Dispose(); manager.ExplorerRestarted();
        Assert.Throws<ObjectDisposedException>(() => manager.Update("mouse", "", 3));
        Assert.Equal(2, api.Calls.Count(c => c.Operation == TrayOperation.Delete)); // rebind, then explicit disposal
    }
    [Fact]
    public void EarlyAnimationRecoveryBeforeTaskbarCreatedDoesNotLeaveDuplicateGuid()
    {
        var native = new HashSet<Guid>();
        var api = new FakeShell();
        api.Accept = operation =>
        {
            var entry = api.Calls[^1].Entry;
            return operation switch
            {
                TrayOperation.Add => native.Add(entry.Guid),
                TrayOperation.Delete => native.Remove(entry.Guid),
                _ => native.Contains(entry.Guid),
            };
        };
        using var manager = new TrayIconManager(api);
        Assert.True(manager.Update("charging", "46%", 1));
        var identity = Assert.Single(manager.Entries);
        native.Clear(); // Explorer goes away before its delayed broadcast.
        Assert.True(manager.UpdateImage("charging", 2)); // early Add/SetVersion succeeds
        Assert.Contains(identity.Guid, native);
        manager.ExplorerRestarted();
        Assert.Empty(native); // Delete the early recovered native GUID first.
        Assert.True(manager.Update("charging", "46%", 3));
        Assert.Equal(new[] { TrayOperation.Delete, TrayOperation.Add, TrayOperation.SetVersion }, api.Calls.TakeLast(3).Select(c => c.Operation));
        Assert.Equal(identity.Id, Assert.Single(manager.Entries).Id);
        Assert.Equal(identity.Guid, Assert.Single(manager.Entries).Guid);
        Assert.True(manager.UpdateImage("charging", 4));
        Assert.True(manager.UpdateImage("charging", 5));
        Assert.Equal(new nint[] { 4, 5 }, api.Calls.TakeLast(2).Select(c => c.Icon));
    }
    [Fact]
    public void FailedDeleteDuringBroadcastDoesNotLeaveSurvivingGuidStuckOnAdd()
    {
        bool nativeExists=false,rejectDelete=false;var api=new FakeShell();
        api.Accept=operation=>
        {
            if(operation==TrayOperation.Add){if(nativeExists)return false;nativeExists=true;return true;}
            if(operation==TrayOperation.Delete){if(rejectDelete){rejectDelete=false;return false;}nativeExists=false;return true;}
            return nativeExists;
        };
        using var manager=new TrayIconManager(api);Assert.True(manager.Update("charging","46%",1));
        rejectDelete=true;manager.ExplorerRestarted();Assert.True(nativeExists);
        Assert.True(manager.Update("charging","46%",2));
        Assert.Equal(new[]{TrayOperation.Add,TrayOperation.Delete,TrayOperation.Add,TrayOperation.SetVersion},api.Calls.TakeLast(4).Select(c=>c.Operation));
        Assert.True(manager.UpdateImage("charging",3));
    }
    [Fact]
    public void VersionFailureDeletesAndRetriesRatherThanMixingCallbackFormats()
    {
        var api = new FakeShell { Accept = op => op != TrayOperation.SetVersion };
        using var manager = new TrayIconManager(api);
        Assert.False(manager.Update("a", "", 1));
        Assert.Equal(TrayOperation.Delete, api.Calls[^1].Operation);
        api.Accept = _ => true;
        Assert.True(manager.Update("a", "", 2));
        Assert.Equal(TrayOperation.Add, api.Calls[^2].Operation);
    }
    [Fact]
    public void TooltipIsUtf16BoundedWithoutSplittingSurrogateOrNul()
    {
        Assert.Equal(126, TrayIconManager.TruncateTooltip(new string('x', 126) + "😀").Length);
        Assert.Equal("a b", TrayIconManager.TruncateTooltip("a\0b"));
        Assert.Equal(127, TrayIconManager.TruncateTooltip(new string('x', 500)).Length);
    }
    [Fact]
    public void AnimationUpdatesReuseRegisteredEntryAndTooltip()
    {
        var api = new FakeShell();
        using var manager = new TrayIconManager(api);
        manager.Update("charging", "Keyboard 46%", 1);
        var entry = Assert.Single(manager.Entries);
        for (int i=0;i<1000;i++) Assert.True(manager.UpdateImage("charging", i+2));
        Assert.Same(entry, Assert.Single(manager.Entries));
        Assert.Equal("Keyboard 46%", api.Calls[^1].Entry.Tooltip);
        Assert.Equal(TrayOperation.Image, api.Calls[^1].Operation);
    }
    [Fact]
    public void NativeAnimationPreservesStandardTooltipWithoutReplacingItsText()
    {
        var flags=NativeTrayShell.AnimationNotificationFlags;
        Assert.True(flags.HasFlag(Windows.Win32.UI.Shell.NOTIFY_ICON_DATA_FLAGS.NIF_SHOWTIP));
        Assert.True(flags.HasFlag(Windows.Win32.UI.Shell.NOTIFY_ICON_DATA_FLAGS.NIF_ICON));
        Assert.False(flags.HasFlag(Windows.Win32.UI.Shell.NOTIFY_ICON_DATA_FLAGS.NIF_GUID));
        Assert.False(flags.HasFlag(Windows.Win32.UI.Shell.NOTIFY_ICON_DATA_FLAGS.NIF_TIP));
        Assert.False(flags.HasFlag(Windows.Win32.UI.Shell.NOTIFY_ICON_DATA_FLAGS.NIF_INFO));
    }
    [Fact]
    public void ThinShellHandlesOnlyExplorerAndDpiWhileModernSourcesOwnThemeAndPower()
    {
        var policy = new TrayLifecycle(0xC123);
        Assert.Equal(TrayLifecycleAction.ExplorerRestarted, policy.Message(0xC123));
        Assert.Equal(TrayLifecycleAction.Redraw, policy.Message(0x02E0));
        Assert.Equal(TrayLifecycleAction.None, policy.Message(0x1234));
        Assert.Equal(TrayLifecycleAction.Redraw, policy.Signal(HaloBattery.Tray.Lifecycle.LifecycleSignal.ThemeChanged));
        Assert.Equal(TrayLifecycleAction.Suspend, policy.Signal(HaloBattery.Tray.Lifecycle.LifecycleSignal.Suspend));
        Assert.True(policy.Suspended);
        Assert.Equal(TrayLifecycleAction.None, policy.Signal(HaloBattery.Tray.Lifecycle.LifecycleSignal.Suspend));
        Assert.Equal(TrayLifecycleAction.Resume, policy.Signal(HaloBattery.Tray.Lifecycle.LifecycleSignal.Resume));
        Assert.Equal(TrayLifecycleAction.None, policy.Signal(HaloBattery.Tray.Lifecycle.LifecycleSignal.Resume));
        Assert.False(policy.Suspended);
    }
    [Fact]
    public void DebouncedDeviceWatcherSignalsAreNotDelayedOrReinterpretedAsNativeBroadcasts()
    {
        var policy = new TrayLifecycle(0);
        // The independently tested ModernLifecycleEvents coalesces 350 ms of events;
        // this boundary consumes its completed signal without adding a second delay.
        Assert.Equal(TrayLifecycleAction.DevicesChanged, policy.Signal(HaloBattery.Tray.Lifecycle.LifecycleSignal.DevicesChanged));
        Assert.Equal(TrayLifecycleAction.None, policy.Signal((HaloBattery.Tray.Lifecycle.LifecycleSignal)999));
        Assert.Equal(TrayLifecycleAction.None, policy.Message(0)); // Failed/unregistered broadcast ID is never Explorer restart.
        Assert.False(policy.Suspended);
    }
}
