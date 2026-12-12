using HaloBattery.Settings;

namespace HaloBattery.Tests;

public sealed class SettingsResizeUnderlayTests
{
    private const int Unsupported = unchecked((int)0x80070057), Failure = unchecked((int)0x80004005);
    private const uint Alpha = 39, Dark = 20, Backdrop = 38;
    private static readonly nint Window = (nint)123;

    [Theory]
    [InlineData(Alpha)]
    [InlineData(Dark)]
    [InlineData(Backdrop)]
    public void FailedOriginalReadPreventsEveryMutation(uint attribute)
    {
        var native = new FakeNative { FailGet = attribute };
        var underlay = new SettingsResizeUnderlay(Window, native);
        underlay.Apply(true);
        Assert.False(underlay.Enabled);
        Assert.Equal(Unsupported, underlay.LastError);
        Assert.DoesNotContain(native.Calls, call => call.StartsWith("set", StringComparison.Ordinal));
        if (attribute == Alpha) Assert.Equal(new[] { "own", "get39" }, native.Calls);
        native.Calls.Clear();
        underlay.Restore();
        Assert.Empty(native.Calls);
    }

    [Fact]
    public void UnsupportedAlphaWriteNeverMutatesThemeOrBackdrop()
    {
        var native = new FakeNative { FailSetNumber = 1, MutateBeforeFailure = true };
        var underlay = new SettingsResizeUnderlay(Window, native);
        underlay.Apply(true);
        Assert.False(underlay.Enabled);
        Assert.Equal(Failure, underlay.LastError);
        Assert.Equal(new[] { "own", "get39", "get20", "get38", "set39=1", "set39=0" }, native.Calls);
        AssertOriginal(native);
        native.Calls.Clear();
        underlay.Restore();
        Assert.Empty(native.Calls);
    }

    [Theory]
    [InlineData(2, "set20=0,set39=0")]
    [InlineData(3, "set38=0,set20=0,set39=0")]
    public void PartialFailureRestoresEvenFailedAttributeInReverseOrder(int failedCall, string rollback)
    {
        var native = new FakeNative { FailSetNumber = failedCall, MutateBeforeFailure = true };
        var underlay = new SettingsResizeUnderlay(Window, native);
        underlay.Apply(true);
        Assert.False(underlay.Enabled);
        Assert.Equal(Failure, underlay.LastError);
        Assert.Equal(0, underlay.RollbackError);
        Assert.Equal(rollback, string.Join(',', native.Calls.Skip(4 + failedCall)));
        AssertOriginal(native);
        Assert.Equal(0, underlay.ApplyCount);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public void ApplyUsesCapturedOriginalsThenAlphaGateThenEffectiveTheme(bool dark, int expectedDark)
    {
        var native = new FakeNative();
        var underlay = new SettingsResizeUnderlay(Window, native);
        underlay.Apply(dark);
        Assert.True(underlay.Enabled);
        Assert.Equal(dark, underlay.EffectiveDark);
        Assert.Equal(0, underlay.LastError);
        Assert.Equal(1, underlay.ApplyCount);
        Assert.Equal(new[] { "own", "get39", "get20", "get38", "set39=1", $"set20={expectedDark}", "set38=2" }, native.Calls);
        Assert.Equal(1, native.Values[Alpha]);
        Assert.Equal(expectedDark, native.Values[Dark]);
        Assert.Equal(2, native.Values[Backdrop]);
        underlay.Restore();
        AssertOriginal(native);
    }

    [Fact]
    public void DuplicateApplyAndSameThemeRefreshDoNotCallNativeOrIncrementCount()
    {
        var native = new FakeNative();
        var underlay = new SettingsResizeUnderlay(Window, native);
        underlay.Apply(true);
        native.Calls.Clear();
        underlay.Apply(true);
        underlay.RefreshTheme(true);
        Assert.Empty(native.Calls);
        Assert.Equal(1, underlay.ApplyCount);
    }

    [Fact]
    public void PersistentThemeUpdatesKeepFirstOriginalSnapshotAndRestoreRestoresIt()
    {
        var native = new FakeNative();
        native.Values[Dark] = 1; native.Values[Backdrop] = 4;
        var underlay = new SettingsResizeUnderlay(Window, native);
        underlay.Apply(false);
        native.Calls.Clear();
        underlay.RefreshTheme(true);
        Assert.True(underlay.EffectiveDark);
        Assert.Equal(2, underlay.ApplyCount);
        Assert.Equal(new[] { "own", "set39=1", "set20=1", "set38=2" }, native.Calls);
        native.Calls.Clear();
        underlay.Restore();
        Assert.False(underlay.Enabled);
        Assert.Equal(new[] { "own", "set38=4", "set20=1", "set39=0" }, native.Calls);
        Assert.Equal(0, native.Values[Alpha]);
        Assert.Equal(1, native.Values[Dark]);
        Assert.Equal(4, native.Values[Backdrop]);
        native.Calls.Clear();
        underlay.Restore();
        Assert.Empty(native.Calls);
    }

    [Fact]
    public void ExplicitRestoreThenReapplyCapturesCurrentNativeAttributesAgain()
    {
        var native = new FakeNative();
        var underlay = new SettingsResizeUnderlay(Window, native);
        underlay.Apply(true);
        underlay.Restore();
        native.Values[Dark] = 1; native.Values[Backdrop] = 4;
        underlay.Apply(false);
        underlay.Restore();
        Assert.Equal(0, native.Values[Alpha]);
        Assert.Equal(1, native.Values[Dark]);
        Assert.Equal(4, native.Values[Backdrop]);
        Assert.Equal(2, underlay.ApplyCount);
    }

    [Fact]
    public void FailedActiveThemeUpdatePreservesPreviousWorkingUnderlayAndOriginals()
    {
        var native = new FakeNative();
        var underlay = new SettingsResizeUnderlay(Window, native);
        underlay.Apply(false);
        native.FailSetNumber = native.SetCount + 3;
        native.MutateBeforeFailure = true;
        underlay.RefreshTheme(true);
        Assert.True(underlay.Enabled);
        Assert.False(underlay.EffectiveDark);
        Assert.Equal(Failure, underlay.LastError);
        Assert.Equal(1, underlay.ApplyCount);
        Assert.Equal(1, native.Values[Alpha]);
        Assert.Equal(0, native.Values[Dark]);
        Assert.Equal(2, native.Values[Backdrop]);
        underlay.Restore();
        AssertOriginal(native);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NullOrUnownedHandleCannotReadOrMutateDwmAttributes(bool nullHandle)
    {
        var native = new FakeNative { Owned = false };
        var underlay = new SettingsResizeUnderlay(nullHandle ? 0 : Window, native);
        underlay.Apply(true);
        Assert.False(underlay.Enabled);
        Assert.True(underlay.LastError < 0);
        Assert.Equal(nullHandle ? Array.Empty<string>() : new[] { "own" }, native.Calls);
    }

    [Fact]
    public void LostOwnershipPreventsRestoringAttributesOnAnotherWindow()
    {
        var native = new FakeNative();
        var underlay = new SettingsResizeUnderlay(Window, native);
        underlay.Apply(true);
        native.Owned = false;
        native.Calls.Clear();
        underlay.Restore();
        Assert.False(underlay.Enabled);
        Assert.Equal(new[] { "own" }, native.Calls);
        Assert.True(underlay.LastError < 0);
    }

    [Theory]
    [InlineData("own")]
    [InlineData("get39")]
    [InlineData("set20=1")]
    public void NativeExceptionsAreContainedAndPartialWritesAreRestored(string operation)
    {
        var native = new FakeNative { ThrowOperation = operation };
        var underlay = new SettingsResizeUnderlay(Window, native);
        Assert.Null(Record.Exception(() => underlay.Apply(true)));
        Assert.False(underlay.Enabled);
        Assert.True(underlay.LastError < 0);
        AssertOriginal(native);
    }

    [Fact]
    public void FailedRestoreRetainsOriginalsForRetryAndAttemptsRemainingAttributes()
    {
        var native = new FakeNative();
        var underlay = new SettingsResizeUnderlay(Window, native);
        underlay.Apply(true);
        native.FailSetNumber = native.SetCount + 1;
        native.Calls.Clear();
        underlay.Restore();
        Assert.False(underlay.Enabled);
        Assert.Equal(Failure, underlay.LastError);
        Assert.Equal(Failure, underlay.RollbackError);
        Assert.Equal(new[] { "own", "set38=0", "set20=0", "set39=0" }, native.Calls);
        Assert.Equal(0, native.Values[Dark]);
        Assert.Equal(0, native.Values[Alpha]);
        underlay.Restore();
        Assert.Equal(0, underlay.LastError);
        AssertOriginal(native);
    }

    [Fact]
    public void FailedRollbackMustRestoreOriginalsBeforeApplyingAgain()
    {
        var native = new FakeNative { FailSetNumber = 3, SecondFailSetNumber = 4, MutateBeforeFailure = true };
        var underlay = new SettingsResizeUnderlay(Window, native);
        underlay.Apply(true);
        Assert.False(underlay.Enabled);
        Assert.Equal(Failure, underlay.RollbackError);
        native.Calls.Clear();
        underlay.Apply(false);
        Assert.Equal(new[] { "own", "set38=0", "set20=0", "set39=0", "own", "get39", "get20", "get38", "set39=1", "set20=0", "set38=2" }, native.Calls);
        underlay.Restore();
        AssertOriginal(native);
    }

    [Fact]
    public void RestoreContainsNativeExceptionAndStillRestoresOtherAttributes()
    {
        var native = new FakeNative();
        var underlay = new SettingsResizeUnderlay(Window, native);
        underlay.Apply(true);
        native.ThrowOperation = "set38=0";
        native.Calls.Clear();
        Assert.Null(Record.Exception(underlay.Restore));
        Assert.False(underlay.Enabled);
        Assert.True(underlay.LastError < 0);
        Assert.Equal(new[] { "own", "set38=0", "set20=0", "set39=0" }, native.Calls);
        Assert.Equal(0, native.Values[Dark]);
        Assert.Equal(0, native.Values[Alpha]);
        underlay.Restore();
        AssertOriginal(native);
    }

    [Fact]
    public void RestoreBeforeFirstApplyNeverCallsNativeApi()
    {
        var native = new FakeNative();
        var underlay = new SettingsResizeUnderlay(Window, native);
        underlay.Restore();
        underlay.Restore();
        Assert.Empty(native.Calls);
        Assert.False(underlay.Enabled);
        Assert.Equal(0, underlay.ApplyCount);
    }

    [Fact]
    public void ThemeRefreshInitializesPersistentUnderlayAndCanRetryAnInitialReadFailure()
    {
        var native = new FakeNative { FailGet = Dark };
        var underlay = new SettingsResizeUnderlay(Window, native);
        underlay.RefreshTheme(false);
        Assert.False(underlay.Enabled);
        Assert.Equal(Unsupported, underlay.LastError);
        native.FailGet = null;
        native.Calls.Clear();
        underlay.RefreshTheme(true);
        Assert.True(underlay.Enabled);
        Assert.True(underlay.EffectiveDark);
        Assert.Equal(1, underlay.ApplyCount);
        Assert.Equal(new[] { "own", "get39", "get20", "get38", "set39=1", "set20=1", "set38=2" }, native.Calls);
        native.Calls.Clear();
        underlay.RefreshTheme(true);
        Assert.Empty(native.Calls);
        Assert.True(underlay.Enabled);
        Assert.Equal(1, native.Values[Alpha]);
        Assert.Equal(1, native.Values[Dark]);
        Assert.Equal(2, native.Values[Backdrop]);
        underlay.Restore();
        AssertOriginal(native);
    }

    [Fact]
    public void NativeBackendUsesWorkingSetOnlyAlphaWithoutCallingUnavailableOsGetter()
    {
        var dwm = new FakeNative { FailGet = Alpha };
        var underlay = new SettingsResizeUnderlay(Window, new SettingsResizeUnderlay.NativeApi(Window, dwm));
        underlay.Apply(true);
        Assert.True(underlay.Enabled);
        Assert.Equal(1, underlay.ApplyCount);
        Assert.Equal(new[] { "own", "get20", "get38", "set39=1", "set20=1", "set38=2" }, dwm.Calls);
        underlay.Restore();
        AssertOriginal(dwm);
        underlay.Apply(false);
        underlay.Restore();
        AssertOriginal(dwm);
        Assert.Equal(2, underlay.ApplyCount);
        Assert.DoesNotContain("get39", dwm.Calls);
    }

    [Fact]
    public void UnsupportedNativeAlphaSetterIsCachedWithoutThemeOrBackdropMutation()
    {
        var dwm = new FakeNative { FailGet = Alpha, FailSetNumber = 1, SetFailure = Unsupported };
        var underlay = new SettingsResizeUnderlay(Window, new SettingsResizeUnderlay.NativeApi(Window, dwm));
        for (int i = 0; i < 100; i++) underlay.Apply(true);
        Assert.False(underlay.Enabled);
        Assert.Equal(Unsupported, underlay.LastError);
        Assert.Equal(0, underlay.ApplyCount);
        Assert.Equal(new[] { "own", "get20", "get38", "set39=1" }, dwm.Calls);
        AssertOriginal(dwm);
        underlay.Restore();
        underlay.Apply(false);
        Assert.Equal(4, dwm.Calls.Count);
    }

    [Fact]
    public void OwnedAlphaStateIsPerInstanceAndChangesOnlyAfterSuccessfulSetter()
    {
        var dwm = new FakeNative { FailGet = Alpha, FailSetNumber = 1 };
        var backend = new SettingsResizeUnderlay.NativeApi(Window, dwm);
        Assert.Equal(Failure, backend.SetAttribute(Window, Alpha, 1));
        Assert.Equal(Failure, backend.GetAttribute(Window, Alpha, out var failedValue));
        Assert.Equal(0, failedValue);
        Assert.Equal(0, backend.SetAttribute(Window, Alpha, 1));
        Assert.Equal(0, backend.GetAttribute(Window, Alpha, out var appliedValue));
        Assert.Equal(1, appliedValue);
        var another = new SettingsResizeUnderlay.NativeApi(Window, new FakeNative { FailGet = Alpha });
        Assert.Equal(0, another.GetAttribute(Window, Alpha, out var anotherValue));
        Assert.Equal(0, anotherValue);
        Assert.DoesNotContain("get39", dwm.Calls);
    }

    [Fact]
    public void FailedAlphaRestoreKeepsOwnedStateForSuccessfulRestoreRetry()
    {
        var dwm = new FakeNative { FailGet = Alpha };
        var backend = new SettingsResizeUnderlay.NativeApi(Window, dwm);
        var underlay = new SettingsResizeUnderlay(Window, backend);
        underlay.Apply(true);
        dwm.FailSetNumber = dwm.SetCount + 3;
        underlay.Restore();
        Assert.Equal(Failure, underlay.LastError);
        Assert.Equal(Failure, backend.GetAttribute(Window, Alpha, out var failedValue));
        Assert.Equal(1, failedValue);
        underlay.Restore();
        Assert.Equal(0, underlay.LastError);
        backend.GetAttribute(Window, Alpha, out var restoredValue);
        Assert.Equal(0, restoredValue);
        AssertOriginal(dwm);
    }

    [Theory]
    [InlineData(Failure)]
    [InlineData(1)]
    public void PotentiallyPartialAlphaFailureForcesNativeRollbackDespiteUnchangedTrackedValue(int failure)
    {
        var dwm = new FakeNative { FailGet = Alpha, FailSetNumber = 1, SetFailure = failure, MutateBeforeFailure = true };
        var backend = new SettingsResizeUnderlay.NativeApi(Window, dwm);
        var underlay = new SettingsResizeUnderlay(Window, backend);
        underlay.Apply(true);
        Assert.False(underlay.Enabled);
        Assert.Equal(Failure, underlay.LastError);
        Assert.Equal(0, underlay.RollbackError);
        Assert.Equal(new[] { "own", "get20", "get38", "set39=1", "set39=0" }, dwm.Calls);
        AssertOriginal(dwm);
        Assert.Equal(0, backend.GetAttribute(Window, Alpha, out var restoredValue));
        Assert.Equal(0, restoredValue);
        underlay.Restore();
        AssertOriginal(dwm);
    }

    private static void AssertOriginal(FakeNative native)
    {
        Assert.Equal(0, native.Values[Alpha]);
        Assert.Equal(0, native.Values[Dark]);
        Assert.Equal(0, native.Values[Backdrop]);
    }

    private sealed class FakeNative : ISettingsResizeUnderlayNativeApi
    {
        internal readonly Dictionary<uint, int> Values = new() { [Alpha] = 0, [Dark] = 0, [Backdrop] = 0 };
        internal readonly List<string> Calls = new();
        internal bool Owned = true, MutateBeforeFailure;
        internal uint? FailGet;
        internal int FailSetNumber, SecondFailSetNumber, SetCount, SetFailure = Failure;
        internal string? ThrowOperation;
        public bool IsOwnedWindow(nint window) { Track("own"); Assert.Equal(Window, window); return Owned; }
        public int GetAttribute(nint window, uint attribute, out int value)
        {
            Track($"get{attribute}"); Assert.Equal(Window, window);
            value = Values[attribute];
            return FailGet == attribute ? Unsupported : 0;
        }
        public int SetAttribute(nint window, uint attribute, int value)
        {
            Track($"set{attribute}={value}"); Assert.Equal(Window, window);
            var failure = ++SetCount == FailSetNumber || SetCount == SecondFailSetNumber;
            if (!failure || MutateBeforeFailure) Values[attribute] = value;
            return failure ? SetFailure : 0;
        }
        private void Track(string operation)
        {
            Calls.Add(operation);
            if (ThrowOperation == operation) { ThrowOperation = null; throw new InvalidOperationException("native failure"); }
        }
    }
}
