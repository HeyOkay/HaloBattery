using System.ComponentModel;
using System.Globalization;

namespace HaloBattery.Core.Transport;

/// <summary>Preserves the original native exception while adding the failing ABI step.</summary>
public static class BluetoothNativeFailure
{
    public const string ApiStepKey = "BluetoothApiStep";
    public const string CleanupFailuresKey = "BluetoothCleanupFailures";

    internal static void At(Exception error, string step)
    {
        // The innermost ABI boundary knows more than an outer snapshot/watch boundary.
        if (!error.Data.Contains(ApiStepKey)) error.Data[ApiStepKey] = step;
    }

    internal static string Describe(Exception error)
    {
        string code = error is Win32Exception native ? "; Win32=" + native.NativeErrorCode.ToString(CultureInfo.InvariantCulture) : "";
        string step = error.Data[ApiStepKey] as string ?? "Bluetooth native read";
        return $"{step}: {error.GetType().FullName} (HRESULT=0x{error.HResult:X8}{code}): {error.Message}";
    }

    internal static bool PreserveCleanup(ref Exception? primary, Exception cleanup, string step)
    {
        At(cleanup, step);
        if (primary is null)
        {
            // False lets the original cleanup exception propagate with its own stack.
            // Remember it before subsequent finally clauses execute and fail as well.
            primary = cleanup;
            return false;
        }
        if (ReferenceEquals(primary, cleanup)) return true;
        if (primary.Data[CleanupFailuresKey] is not List<Exception> failures)
            primary.Data[CleanupFailuresKey] = failures = [];
        if (failures.Count < 4) failures.Add(cleanup);
        return true;
    }
}
