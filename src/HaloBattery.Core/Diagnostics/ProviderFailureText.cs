using System.ComponentModel;
using System.Text;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Diagnostics;

/// <summary>Bounded diagnostic text retains native context through the scheduling snapshot.</summary>
internal static class ProviderFailureText
{
    public static string Describe(Exception failure)
    {
        var text = new StringBuilder();
        var cleanup = new List<Exception>();
        for (int depth = 0; failure is not null && depth < 8; depth++, failure = failure.InnerException!)
        {
            if (failure.Data[BluetoothNativeFailure.CleanupFailuresKey] is IEnumerable<Exception> secondary)
                foreach (var item in secondary)
                {
                    if (cleanup.Count == 4) break;
                    cleanup.Add(item);
                }
            if (depth > 0) text.Append(" -> ");
            text.Append(failure.GetType().Name).Append(": ");
            string message = failure.Message;
            text.Append(message.AsSpan(0, Math.Min(message.Length, 256)));
            text.Append(" [Type=").Append(failure.GetType().FullName)
                .Append("; HRESULT=0x").Append(failure.HResult.ToString("X8", System.Globalization.CultureInfo.InvariantCulture));
            if (failure is Win32Exception native)
                text.Append("; Win32=").Append(native.NativeErrorCode);
            if (failure.Data[BluetoothNativeFailure.ApiStepKey] is string step)
                text.Append("; API=").Append(step.AsSpan(0, Math.Min(step.Length, 128)));
            text.Append(']');
            if (text.Length >= 1024) return text.ToString(0, 1024);
        }
        foreach (var secondary in cleanup)
        {
            text.Append("; cleanup: ").Append(BluetoothNativeFailure.Describe(secondary));
            if (text.Length >= 1024) return text.ToString(0, 1024);
        }
        return text.ToString();
    }
}
