using HaloBattery.Host.Surfaces;

namespace HaloBattery.Tests;

[Collection("NativeRendering")]
public sealed class NativeMenuHintTests
{
    [Theory]
    [InlineData(1.25f)]
    [InlineData(1.5f)]
    public void HintMeasuresWithinItsMenuAndCreatesNoHiddenWindow(float scale)
    {
        NativeSurfaceText.ClearCache();
        try
        {
            using var hint = new NativeMenuHint(_ => { }, "Double-click to rename this device", scale, null, 180);
            Assert.InRange(hint.Width, 1, (int)Math.Ceiling(180 * scale));
            Assert.True(hint.Height > 0);
            Assert.Equal(0, hint.Handle);
            Assert.False(hint.IsVisible);
            var style = hint.SurfaceVisualDiagnostics();
            Assert.Equal(4, style["CornerRadiusDip"]!.GetValue<float>());
            Assert.Equal(120, style["OpenDurationMs"]!.GetValue<int>());
            Assert.False(style["NativeShadow"]!.GetValue<bool>());
        }
        finally { NativeSurfaceText.ClearCache(); }
    }
}
