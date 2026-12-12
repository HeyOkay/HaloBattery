using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using HaloBattery.Core.Rendering;
using HaloBattery.Settings.Controls;
using Microsoft.UI.Xaml.Media.Imaging;

namespace HaloBattery.Settings;

public sealed partial class MainWindow
{
    // Exists only in opt-in, nonshipping verification builds.
    private Func<string?, Task>? previewDecodeBarrier;
    [DllImport("user32.dll")] private static extern uint GetGuiResources(nint process, uint kind);
    private async Task VerifyDirectSettingsPreview(string destination, List<object> checks)
    {
        void Check(string name, bool pass)
        {
            checks.Add(new { name, passed = pass });
            if (!pass) throw new InvalidOperationException("Direct preview check failed: " + name);
        }
        async Task Ready()
        {
            for (int i = 0; previewPending && i < 500; i++) await Task.Delay(5);
            Check("current direct preview completes without a latched request", !previewPending);
            Check("direct reply decodes the original 80 physical pixels", previewImage?.Source is BitmapImage { PixelWidth: 80, PixelHeight: 80 });
        }
        void Select(string key)
        {
            var next = JsonSerializer.Deserialize(JsonSerializer.Serialize(State, SettingsJson.Context.UiState), SettingsJson.Context.UiState)!;
            next.SelectedDeviceKey = key; next.Revision++;
            ApplyState(next); previewTimer?.Stop(); root.UpdateLayout();
        }
        using var renderer = new SettingsPreviewRenderer();
        int requested = 0, transitionRequests = 0;
        Bridge.PreviewVerificationProvider = (key, transition) =>
        {
            Check("generation and pending are installed before the synchronous callback", previewPending && previewRequestGeneration == previewGeneration);
            requested++; if (transition) transitionRequests++;
            var d = State.Devices.Single(d => d.Key == key);
            return renderer.Render(new IconRenderOptions(d.Level, d.Charging == true, d.Online, Size: 80, Kind: d.Kind), transition);
        };
        TaskCompletionSource? aGate = null, bGate = null;
        try
        {
            Navigate("devices", false); previewTimer?.Stop();
            Select("a"); Check("first direct request is accepted", RequestCurrentPreview()); await Ready();
            var retained = previewPresenter!;
            Check("first frame settles without a fabricated selection animation", !retained.IsAnimating);
            Select("b"); Check("second direct request is accepted", RequestCurrentPreview()); await Ready();
            Check("original presenter survives a device rebuild", ReferenceEquals(retained, previewPresenter));
            Check("direct transition metadata starts the original Composition animation", retained.IsAnimating && retained.Arc.TryGetAnimationController("TrimEnd") is not null);
            await Task.Delay(80);
            Check("450 ms transition remains active beyond the first frame", retained.IsAnimating);
            await Task.Delay(500); Check("original animation settles to the full PNG", !retained.IsAnimating);

            // Hold both decodes deliberately: an old A finally must not release B.
            aGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            bGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var aEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var bEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            previewDecodeBarrier = key => { if (key == "a") { aEntered.TrySetResult(); return aGate.Task; } bEntered.TrySetResult(); return bGate.Task; };
            Select("a"); Check("A enters asynchronous decode", RequestCurrentPreview()); await aEntered.Task.WaitAsync(TimeSpan.FromSeconds(2));
            Select("b"); Check("B supersedes the older page", RequestCurrentPreview()); await bEntered.Task.WaitAsync(TimeSpan.FromSeconds(2));
            aGate.TrySetResult(); await Task.Delay(80);
            Check("stale A completion cannot unlock B", previewPending && previewDeviceKey == "b");
            bGate.TrySetResult(); await Ready(); previewDecodeBarrier = null;

            foreach (var key in new[] { "a", "b", "c", "a" }) { Select(key); Check("rapid device request accepted", RequestCurrentPreview()); }
            await Ready(); Check("rapid switching leaves only the last device current", previewDeviceKey == "a" && ReferenceEquals(retained, previewPresenter));
            await Task.Delay(550);
            var finalLevel = State.Devices.Single(d => d.Key == "a").Level!.Value;
            var expectedFraction = finalLevel >= 100 ? 1f : finalLevel > 0 ? Math.Max(finalLevel, 2) / 100f : 0f;
            Check("rapid switching settles the last device's actual arc, not a stale target",
                !retained.IsAnimating && Math.Abs(retained.Arc.TrimEnd - expectedFraction) < .00001f);
            await VerificationCapture(destination, "direct-preview");

            // Warm all native glyph/control paths before checking process handles.
            foreach (var key in new[] { "a", "b", "c" }) { Select(key); RequestCurrentPreview(); await Ready(); }
            await Task.Delay(550);
            using var process = Process.GetCurrentProcess();
            GC.Collect(); GC.WaitForPendingFinalizers(); await Task.Delay(100);
            uint gdi = GetGuiResources(process.Handle, 0), user = GetGuiResources(process.Handle, 1);
            for (int i = 0; i < 30; i++) { Select(new[] { "a", "b", "c" }[i % 3]); RequestCurrentPreview(); await Ready(); }
            await Task.Delay(550); GC.Collect(); GC.WaitForPendingFinalizers(); await Task.Delay(200);
            uint gdiAfter = GetGuiResources(process.Handle, 0), userAfter = GetGuiResources(process.Handle, 1);
            checks.Add(new { name = "direct preview handle samples", passed = true, gdi, user, gdiAfter, userAfter });
            Check("repeated direct switching has bounded GDI resources", gdiAfter <= gdi + 8);
            Check("repeated direct switching has bounded USER resources", userAfter <= user + 8);
            Check("dirty requests retain transition metadata", transitionRequests == requested);
            Navigate("general", false); Check("page departure disposes the original preview presenter", previewPresenter is null);
            Navigate("devices", false); previewTimer?.Stop(); Check("page re-entry creates a fresh presenter", previewPresenter is not null && !ReferenceEquals(retained, previewPresenter));
            RequestCurrentPreview(); await Ready();
        }
        finally
        {
            aGate?.TrySetResult(); bGate?.TrySetResult();
            previewDecodeBarrier = null; Bridge.PreviewVerificationProvider = null; previewTimer?.Stop();
        }
    }
}
