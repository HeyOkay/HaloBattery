using System.Runtime.InteropServices;

namespace HaloBattery.Settings;

internal interface ISettingsResizeUnderlayNativeApi
{
    bool IsOwnedWindow(nint window);
    int GetAttribute(nint window, uint attribute, out int value);
    int SetAttribute(nint window, uint attribute, int value);
}

/// <summary>Keep a supported native Mica underlay on the owned Settings parent.</summary>
internal sealed partial class SettingsResizeUnderlay
{
    internal const uint ImmersiveDarkMode = 20, SystemBackdropType = 38, RedirectionBitmapAlpha = 39;
    private const int MainWindowBackdrop = 2;
    private const int InvalidHandle = unchecked((int)0x80070006);
    private const int InvalidArgument = unchecked((int)0x80070057);
    private const int NativeFailure = unchecked((int)0x80004005);
    private readonly nint window;
    private readonly ISettingsResizeUnderlayNativeApi native;
    private Attributes original;
    private bool originalCaptured, restoreNeeded, alphaUnsupported;

    internal bool Enabled { get; private set; }
    internal int LastError { get; private set; }
    internal int RollbackError { get; private set; }
    internal bool EffectiveDark { get; private set; }
    internal long ApplyCount { get; private set; }

    internal SettingsResizeUnderlay(nint window, ISettingsResizeUnderlayNativeApi? native = null)
    {
        this.window = window;
        // Default backend contract: this is our own Settings HWND, attribute 39
        // has kept its documented default since window creation, and this one
        // helper owns every subsequent write to that set-only attribute.
        this.native = native ?? new NativeApi(window);
    }

    internal void Apply(bool dark)
    {
        if (alphaUnsupported) return;
        if (Enabled && EffectiveDark == dark) { LastError = RollbackError = 0; return; }
        // A previous failed restore must not be overwritten by a new snapshot.
        if (!Enabled && restoreNeeded)
        {
            Restore();
            if (restoreNeeded) return;
        }
        LastError = RollbackError = 0;
        if (!CanUseWindow()) { Enabled = false; return; }

        // SetAttribute(39) is the capability gate. Its original value is tracked
        // by the owned backend, not queried through the unsupported DWM getter.
        // Capture all original values before the first mutation.
        Attributes before;
        if (!originalCaptured)
        {
            if (!TryRead(out before)) return;
            original = before;
            originalCaptured = true;
        }
        else before = new() { Alpha = 1, Dark = EffectiveDark ? 1 : 0, Backdrop = MainWindowBackdrop };
        var wasEnabled = Enabled;
        var previousDark = EffectiveDark;
        var previouslyNeededRestore = restoreNeeded;
        var attempted = 0;
        restoreNeeded = true;

        // A failed native call can still have partially changed its attribute.
        // Include that attempted attribute in the reverse rollback as well.
        attempted = 1;
        var error = Set(RedirectionBitmapAlpha, 1);
        if (error >= 0)
        {
            attempted = 2;
            error = Set(ImmersiveDarkMode, dark ? 1 : 0);
        }
        if (error >= 0)
        {
            attempted = 3;
            error = Set(SystemBackdropType, MainWindowBackdrop);
        }
        if (error < 0)
        {
            // An unsupported setter cannot become supported during later
            // applications to this HWND. Avoid repeating that failure.
            if (attempted == 1 && error == InvalidArgument) alphaUnsupported = true;
            LastError = error;
            RollbackError = Restore(before, attempted);
            restoreNeeded = previouslyNeededRestore || RollbackError < 0;
            if (!restoreNeeded) originalCaptured = false;
            Enabled = wasEnabled && RollbackError >= 0;
            EffectiveDark = previousDark;
            return;
        }

        Enabled = true;
        EffectiveDark = dark;
        ApplyCount++;
    }

    // Theme application also initializes an underlay that has not yet been
    // enabled. The native parent remains themed across resize and hide/show.
    internal void RefreshTheme(bool dark) => Apply(dark);

    private bool CanUseWindow()
    {
        if (window == 0) { LastError = InvalidHandle; return false; }
        try
        {
            if (native.IsOwnedWindow(window)) return true;
            LastError = InvalidHandle;
        }
        catch (Exception error) { LastError = ErrorCode(error); }
        return false;
    }

    private bool TryRead(out Attributes values)
    {
        values = default;
        var error = Get(RedirectionBitmapAlpha, out var alpha);
        if (error >= 0) error = Get(ImmersiveDarkMode, out values.Dark);
        if (error >= 0) error = Get(SystemBackdropType, out values.Backdrop);
        values.Alpha = alpha;
        if (error >= 0) return true;
        LastError = error;
        return false;
    }

    private int Get(uint attribute, out int value)
    {
        try { return native.GetAttribute(window, attribute, out value); }
        catch (Exception error) { value = 0; return ErrorCode(error); }
    }

    private int Set(uint attribute, int value)
    {
        try { return native.SetAttribute(window, attribute, value); }
        catch (Exception error) { return ErrorCode(error); }
    }

    private int Restore(Attributes values, int attempted)
    {
        var firstError = 0;
        void Record(int error) { if (error < 0 && firstError >= 0) firstError = error; }
        if (attempted >= 3) Record(Set(SystemBackdropType, values.Backdrop));
        if (attempted >= 2) Record(Set(ImmersiveDarkMode, values.Dark));
        if (attempted >= 1) Record(Set(RedirectionBitmapAlpha, values.Alpha));
        return firstError;
    }

    // Optional retirement cleanup, never an action for resize exit or hiding.
    internal void Restore()
    {
        Enabled = false;
        if (!originalCaptured || !restoreNeeded || !CanUseWindow()) return;
        RollbackError = Restore(original, 3);
        LastError = RollbackError < 0 ? RollbackError : 0;
        restoreNeeded = RollbackError < 0;
        if (!restoreNeeded) originalCaptured = false;
    }

    private static int ErrorCode(Exception error) => error.HResult < 0 ? error.HResult : NativeFailure;
    private struct Attributes { internal int Alpha, Dark, Backdrop; }

    // Per-helper owned state, never a global HWND map. The injectable raw layer
    // lets tests model a working setter with an unavailable OS getter.
    internal sealed partial class NativeApi : ISettingsResizeUnderlayNativeApi
    {
        private readonly nint ownedWindow;
        private readonly ISettingsResizeUnderlayNativeApi dwm;
        private int knownAlpha; // Documented default FALSE for the set-only DWM attribute.
        private bool alphaUncertain;

        internal NativeApi(nint ownedWindow, ISettingsResizeUnderlayNativeApi? dwm = null)
        {
            this.ownedWindow = ownedWindow;
            this.dwm = dwm ?? new DwmApi();
        }

        public bool IsOwnedWindow(nint window) => window == ownedWindow && dwm.IsOwnedWindow(window);

        public int GetAttribute(nint window, uint attribute, out int value)
        {
            value = 0;
            if (window != ownedWindow) return InvalidHandle;
            if (attribute != RedirectionBitmapAlpha) return dwm.GetAttribute(window, attribute, out value);
            value = knownAlpha;
            // After a potentially partial native failure, the last confirmed
            // value alone is not sufficient to capture a new original state.
            return alphaUncertain ? NativeFailure : 0;
        }

        public int SetAttribute(nint window, uint attribute, int value)
        {
            if (window != ownedWindow) return InvalidHandle;
            if (attribute != RedirectionBitmapAlpha) return dwm.SetAttribute(window, attribute, value);
            // On a failed initial capability probe, restoring the unchanged
            // known FALSE is a no-op, not another unsupported native call.
            if (value == knownAlpha && !alphaUncertain) return 0;
            var wasUncertain = alphaUncertain;
            // Set before entering native code, so a thrown interop exception
            // also forces a real restoration write rather than a false no-op.
            alphaUncertain = true;
            var result = dwm.SetAttribute(window, attribute, value);
            if (result == 0) { knownAlpha = value; alphaUncertain = false; }
            else if (result == InvalidArgument) alphaUncertain = wasUncertain;
            return result > 0 ? NativeFailure : result;
        }
    }

    private sealed partial class DwmApi : ISettingsResizeUnderlayNativeApi
    {
        public bool IsOwnedWindow(nint window) => GetWindowThreadProcessId(window, out var process) != 0 && process == (uint)Environment.ProcessId;
        public int GetAttribute(nint window, uint attribute, out int value) => DwmGetWindowAttribute(window, attribute, out value, sizeof(int));
        public int SetAttribute(nint window, uint attribute, int value) => DwmSetWindowAttribute(window, attribute, ref value, sizeof(int));

        // NativeApi queries only 20/38 through DwmGet. Attribute 39 is set-only;
        // its DwmSet HRESULT, not an OS getter or version guess, gates support.
        // https://learn.microsoft.com/windows/win32/api/dwmapi/ne-dwmapi-dwmwindowattribute
        // https://learn.microsoft.com/windows/win32/api/dwmapi/ne-dwmapi-dwm_systembackdrop_type
        [DllImport("dwmapi.dll", ExactSpelling = true)]
        private static extern int DwmGetWindowAttribute(nint window, uint attribute, out int value, int size);
        [DllImport("dwmapi.dll", ExactSpelling = true)]
        private static extern int DwmSetWindowAttribute(nint window, uint attribute, ref int value, int size);
        [DllImport("user32.dll", ExactSpelling = true)]
        private static extern uint GetWindowThreadProcessId(nint window, out uint process);
    }
}
