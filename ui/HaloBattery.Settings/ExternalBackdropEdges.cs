using System.Runtime.InteropServices;
using Microsoft.UI.Composition;

namespace HaloBattery.Settings;

internal static class ExternalBackdropEdges
{
    // The Windows-side backdrop has its own border mode. Changing the XAML
    // placement visual alone leaves this clip at its default Hard setting.
    // This documented interface is not in the stable managed projection yet:
    // https://learn.microsoft.com/windows/windows-app-sdk/api/winrt/microsoft.ui.content.contentexternalbackdroplink.externalbackdropbordermode?view=windows-app-sdk-2.0-experimental
    // ABI verified against the official InteractiveExperiences 2.1.10-experimental
    // Microsoft.UI.winmd: IInspectable, DispatcherQueue, get/put mode, PlacementVisual.
    private static readonly Guid InterfaceId = new("1054BF83-B35B-5FDE-8DD7-AC3BB3E6CE27");

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetMode(nint self, out int mode);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int PutMode(nint self, int mode);

    internal static bool TryEnable(ICompositionSupportsSystemBackdrop target)
    {
        nint pointer = 0, border = 0;
        try
        {
            pointer = WinRT.MarshalInterface<ICompositionSupportsSystemBackdrop>.FromManaged(target);
            if (Marshal.QueryInterface(pointer, in InterfaceId, out border) < 0) return false;
            var table = Marshal.ReadIntPtr(border);
            var get = Marshal.GetDelegateForFunctionPointer<GetMode>(Marshal.ReadIntPtr(table, 7 * IntPtr.Size));
            if (get(border, out int mode) < 0) return false;
            if (mode == (int)CompositionBorderMode.Soft) return true;
            var put = Marshal.GetDelegateForFunctionPointer<PutMode>(Marshal.ReadIntPtr(table, 8 * IntPtr.Size));
            return put(border, (int)CompositionBorderMode.Soft) >= 0
                && get(border, out mode) >= 0 && mode == (int)CompositionBorderMode.Soft;
        }
        catch (Exception error) when (error is COMException or InvalidCastException or NotSupportedException)
        {
            // Older runtimes can keep rendering their normal backdrop.
            System.Diagnostics.Debug.WriteLine(error);
            return false;
        }
        finally
        {
            if (border != 0) Marshal.Release(border);
            if (pointer != 0) Marshal.Release(pointer);
        }
    }
}
