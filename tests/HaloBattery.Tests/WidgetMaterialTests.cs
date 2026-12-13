using HaloBattery.Host.Surfaces;
using SkiaSharp;

namespace HaloBattery.Tests;

public sealed class WidgetMaterialTests
{
    private const int Width = 512, Height = 60, Margin = 5;
    private static readonly SKColor Tint = new(70, 65, 60);

    [Fact]
    public void RecoversTheTextureUnderAnIconAndNeverRelearnsFromTheRings()
    {
        var source = Enumerable.Repeat(Tint, Width * Height).ToArray();
        int a = 30 * Width + 40, b = a + 256;
        source[a] = SKColors.Red;
        source[b] = new(72, 67, 62);
        var material = new WidgetMaterial(Width, Height);
        material.Update(source, Margin, true, true);
        Assert.True(material.Calibrated);
        Assert.Equal(source[b], material.Colors[a]);
        Assert.Equal(source[b], material.Colors[b]);

        Array.Fill(source, new SKColor(80, 75, 70));
        Array.Fill(source, SKColors.White, Margin * Width, (Height - 2 * Margin) * Width);
        material.Update(source, Margin, true, false);
        Assert.Equal(new SKColor(82, 77, 72), material.Colors[a]);
        Assert.Equal(new SKColor(80, 75, 70), material.Colors[a + 1]);
    }

    [Theory]
    [InlineData(53)]
    [InlineData(237)]
    [InlineData(331)]
    public void FullyOccludedPixelsUseOnlyBoundedTextureFromTheMargin(int width)
    {
        var source = Enumerable.Repeat(Tint, width * Height).ToArray();
        Array.Fill(source, SKColors.Blue, Margin * width, (Height - 2 * Margin) * width);
        var material = new WidgetMaterial(width, Height);
        material.Update(source, Margin, true, true);
        for (int i = Margin * width; i < (Height - Margin) * width; i++)
            Assert.Equal(Tint, material.Colors[i]);
    }

    [Fact]
    public void SingleNoisyScanlineDoesNotTurnIntoVerticalStripes()
    {
        var source = Enumerable.Repeat(Tint, Width * Height).ToArray();
        for (int x = 0; x < Width; x++)
            source[2 * Width + x] = (x / 8) % 2 == 0 ? new(73, 68, 63) : new(67, 62, 57);
        var material = new WidgetMaterial(Width, Height);
        material.Update(source, Margin, true, true);
        for (int x = 0; x < Width; x++)
            Assert.Equal(Tint, material.Colors[10 * Width + x]);
    }

    [Fact]
    public void OpaqueModeDropsPreviouslyLearnedNoise()
    {
        var source = Enumerable.Repeat(Tint, Width * Height).ToArray();
        int i = 30 * Width + 5;
        source[i] = new(68, 63, 58);
        var material = new WidgetMaterial(Width, Height);
        material.Update(source, Margin, true, true);
        Assert.Equal(source[i], material.Colors[i]);
        material.Update(source, Margin, false, false);
        Assert.False(material.Calibrated);
        Assert.Equal(Tint, material.Colors[i]);
    }
}
