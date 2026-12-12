using System.Runtime.InteropServices;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace HaloBattery.Settings;

internal sealed record ShellMaterialProbeResult(bool Connected, bool BrushAvailable, bool QueryAttempted,
    int? HResult, string? HResultHex, string? BrushType, bool OsBrushSupported, bool TimedOut, string? Error);

/// <summary>Capability probe only. It never assigns an external backdrop target,
/// disables the production controller or builds a custom composition effect graph.</summary>
internal static class ShellBuiltInAcrylicProbe
{
    private static readonly Guid OsBrushInterface = new("AB0D7608-30C0-40E9-B568-B60A6BD1FB46");

    internal static ShellProbeAcrylicBrush CreateBaseBrush(bool light)
    {
        var brush = new ShellProbeAcrylicBrush();
        ApplyBaseTheme(brush, light);
        return brush;
    }

    internal static void ApplyBaseTheme(ShellProbeAcrylicBrush brush, bool light)
    {
        brush.TintColor = light ? Color.FromArgb(255, 243, 243, 243) : Color.FromArgb(255, 32, 32, 32);
        brush.TintOpacity = light ? 0 : .5;
        brush.FallbackColor = light ? Color.FromArgb(255, 238, 238, 238) : Color.FromArgb(255, 28, 28, 28);
        // Leave TintLuminosityOpacity UNSET: V1 Base selects the built-in
        // automatic luminosity/tint-modifier path, rather than a guessed value.
    }
    internal static async Task<ShellMaterialProbeResult> RunAsync(Grid root, bool light, CancellationToken cancellationToken)
    {
        if (!root.DispatcherQueue.HasThreadAccess)
            throw new InvalidOperationException("Probe the built-in Acrylic brush on the surface UI thread.");
        var probe = CreateBaseBrush(light);
        var donor = new Border
        {
            Width = 4, Height = 4, Margin = new(8, 8, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            IsHitTestVisible = false, Background = probe,
            RequestedTheme = light ? ElementTheme.Light : ElementTheme.Dark,
        };
        // A collapsed/opacity-zero donor could be culled without connecting its
        // brush. This tiny explicit diagnostic donor sits inside existing padding.
        root.Children.Add(donor);
        try
        {
            try
            {
                await probe.Connected.Task.WaitAsync(TimeSpan.FromMilliseconds(500), cancellationToken);
            }
            catch (TimeoutException)
            {
                return new(probe.ConnectedObserved, false, false, null, null, null, false, true,
                    "No completed built-in Acrylic OnConnected callback within500ms; no ABI conclusion.");
            }
            cancellationToken.ThrowIfCancellationRequested();
            CompositionBrush? graph = probe.NativeGraph;
            if (graph is null)
                return new(probe.ConnectedObserved, false, false, null, null, null, false, false,
                    "OnConnected completed without a composition brush; no ABI conclusion.");
            nint pointer = 0, osBrush = 0;
            string type = graph.GetType().FullName ?? graph.GetType().Name;
            try
            {
                pointer = WinRT.MarshalInterface<CompositionBrush>.FromManaged(graph);
                int result = Marshal.QueryInterface(pointer, in OsBrushInterface, out osBrush);
                return new(probe.ConnectedObserved, true, true, result, $"0x{result:X8}", type,
                    result >= 0 && osBrush != 0, false, null);
            }
            finally
            {
                if (osBrush != 0) Marshal.Release(osBrush);
                if (pointer != 0) Marshal.Release(pointer);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new(probe.ConnectedObserved, false, false, null, null, null, false, false, "Surface retired during capability probe.");
        }
        catch (Exception error)
        {
            return new(probe.ConnectedObserved, false, false, null, null, null, false, false,
                $"{error.GetType().Name}: {error.Message} (0x{error.HResult:X8})");
        }
        finally
        {
            // Disconnection belongs to the XAML/UI owner. Never Close/Dispose the
            // borrowed native graph: the built-in AcrylicBrush owns that graph.
            donor.Background = null;
            root.Children.Remove(donor);
        }
    }
}

[WinRT.GeneratedWinRTExposedType]
internal sealed partial class ShellProbeAcrylicBrush : AcrylicBrush
{
    internal readonly TaskCompletionSource<bool> Connected = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal bool ConnectedObserved { get; private set; }
    internal CompositionBrush? NativeGraph => CompositionBrush;

    protected override void OnConnected()
    {
        ConnectedObserved = true;
        try
        {
            base.OnConnected();
            Connected.TrySetResult(true);
        }
        catch (Exception error)
        {
            // Never unwind a managed exception through the native brush callback.
            Connected.TrySetException(error);
        }
    }

    protected override void OnDisconnected()
    {
        try { base.OnDisconnected(); }
        catch (Exception error) { UiEventLog.Write("Built-in Acrylic probe disconnection failed", error); }
    }
}
