using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using HaloBattery.Host.Surfaces;
using SkiaSharp;

namespace HaloBattery.Tests;

[Collection("NativeRendering")]
public sealed class NativeDirectWriteTextTests
{
    [Fact]
    public void AbiStructuresAndExplicitGrayscaleModesMatchTheInstalledSdk()
    {
        Assert.Equal(48,Marshal.SizeOf<NativeDirectWriteTextRasterizer.GlyphRun>());
        Assert.Equal(24,Marshal.SizeOf<NativeDirectWriteTextRasterizer.Matrix>());
        Assert.Equal(8,Marshal.SizeOf<NativeDirectWriteTextRasterizer.Offset>());
        Assert.Equal(8,Marshal.SizeOf<NativeDirectWriteTextRasterizer.Axis>());
        Assert.Equal(20,Marshal.SizeOf<NativeDirectWriteTextRasterizer.FontMetrics>());
        Assert.Equal(0,NativeDirectWriteTextRasterizer.RenderingMode); // Requested AUTO, resolved before analysis.
        Assert.Equal(0,NativeDirectWriteTextRasterizer.MeasuringMode); // NATURAL
        Assert.Equal(0,NativeDirectWriteTextRasterizer.GridFitMode); // Requested AUTO, never passed unresolved to Factory2.
        Assert.Equal(1,NativeDirectWriteTextRasterizer.AntialiasMode); // GRAYSCALE
        Assert.Equal(0,NativeDirectWriteTextRasterizer.TextureType); // 1x1, never averaged3x1 ClearType
    }
    [Theory]
    [InlineData("GoogleSans-400.ttf")]
    [InlineData("GoogleSans-500.ttf")]
    public void AssetFaceUsesExactSourceBytesAndVerifiedGlyphIds(string filename)
    {
        NativeSurfaceText.ClearCache();
        try
        {
            string path=Path.Combine(RepositoryRoot(),"ui","HaloBattery.Settings","Assets","OriginalDayFonts",filename);
            using var face=SKTypeface.FromFile(path);NativeSurfaceText.RegisterSource(face,path);
            using var bitmap=new SKBitmap(new SKImageInfo(350,70,SKColorType.Bgra8888,SKAlphaType.Premul));
            using var canvas=new SKCanvas(bitmap);canvas.Clear(SKColors.Transparent);canvas.Scale(1.25f);
            NativeSurfaceText.Draw(canvas,"Demo mouse 72%",face,13,12,30,SKColors.White);
            var diagnostics=NativeDirectWriteTextRasterizer.Diagnostics();
            Assert.Equal("DirectWriteCPU",diagnostics["Backend"]!.GetValue<string>());
            var entry=Assert.Single(diagnostics["Faces"]!.AsArray());
            Assert.Equal(Path.GetFullPath(path),entry!["Source"]!.GetValue<string>());
            Assert.Equal(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))),entry["SourceSHA256"]!.GetValue<string>());
            Assert.True(entry["GlyphIdentityVerified"]!.GetValue<bool>());
            Assert.Equal(1,NativeDirectWriteTextRasterizer.LiveFaceCount);
            Assert.Contains(bitmap.Pixels,pixel=>pixel.Alpha>0&&pixel.Alpha<255);
        }
        finally {NativeSurfaceText.ClearCache();}
        Assert.Equal(0,NativeDirectWriteTextRasterizer.LiveFaceCount);
        Assert.False(NativeDirectWriteTextRasterizer.HasRenderingParameters);
    }
    [Theory]
    [InlineData(1.25f,13)]
    [InlineData(1.5f,36)]
    public void AutoResolvesTheActualPhysicalTransformAndSnapsOnlyBaselineY(float scale,float size)
    {
        NativeSurfaceText.ClearCache();
        try
        {
            using var face=SKTypeface.FromFamilyName("Segoe UI Variable Text",SKFontStyle.Normal);
            using var bitmap=new SKBitmap(new SKImageInfo(450,100,SKColorType.Bgra8888,SKAlphaType.Premul));
            using var canvas=new SKCanvas(bitmap);canvas.Clear(SKColors.Transparent);canvas.Scale(scale);canvas.Translate(.3f,.2f);
            NativeSurfaceText.Draw(canvas,"Natural source 72%",face,size,12.2f,20.37f,SKColors.White);
            var diagnostics=NativeDirectWriteTextRasterizer.Diagnostics();
            Assert.Equal("Auto",diagnostics["RenderingMode"]!.GetValue<string>());
            Assert.Equal("Auto",diagnostics["GridFitMode"]!.GetValue<string>());
            Assert.Equal(96,diagnostics["RecommendationDpi"]!.GetValue<int>());
            Assert.True(diagnostics["DpiInPhysicalMatrix"]!.GetValue<bool>());
            var entry=Assert.Single(diagnostics["Faces"]!.AsArray());
            var resolved=Assert.Single(entry!["Resolved"]!.AsArray())!;
            Assert.Equal("Auto",resolved["Requested"]!.GetValue<string>());
            Assert.InRange(resolved["RenderingMode"]!.GetValue<int>(),1,5);
            Assert.Contains(resolved["GridFitMode"]!.GetValue<int>(),new[]{1,2});
            Assert.Equal(scale,resolved["PhysicalScaleX"]!.GetValue<float>());
            Assert.Equal(scale,resolved["PhysicalScaleY"]!.GetValue<float>());
            Assert.Equal(MathF.Floor(.2f*scale+20.37f*scale+.5f),resolved["BaselinePhysicalY"]!.GetValue<float>());
            Assert.Equal(.3f*scale+12.2f*scale,resolved["BaselinePhysicalX"]!.GetValue<float>());
            var parameters=diagnostics["RenderingParameters"]!;
            Assert.InRange(parameters["Gamma"]!.GetValue<float>(),float.Epsilon,256);
            Assert.True(parameters["EnhancedContrast"]!.GetValue<float>()>=0);
            Assert.Equal("Factory.CreateRenderingParams/current-user",parameters["Source"]!.GetValue<string>());
            Assert.Equal(1,NativeDirectWriteTextRasterizer.LiveFaceCount);
        }
        finally {NativeSurfaceText.ClearCache();}
        Assert.Equal(0,NativeDirectWriteTextRasterizer.LiveFaceCount);
        Assert.False(NativeDirectWriteTextRasterizer.HasRenderingParameters);
    }
    [Fact]
    public void WrongAssetMappingIsRejectedBeforeHarfBuzzGlyphIdsAreDrawn()
    {
        NativeSurfaceText.ClearCache();
        try
        {
            string path=Path.Combine(RepositoryRoot(),"ui","HaloBattery.Settings","Assets","OriginalDayFonts","GoogleSans-400.ttf");
            using var face=SKTypeface.FromFamilyName("Segoe UI");NativeSurfaceText.RegisterSource(face,path);
            using var bitmap=new SKBitmap(300,60);using var canvas=new SKCanvas(bitmap);
            Assert.Throws<InvalidOperationException>(()=>NativeSurfaceText.Draw(canvas,"Guard glyph IDs",face,13,10,30,SKColors.White));
            Assert.Equal(0,NativeDirectWriteTextRasterizer.LiveFaceCount);
        }
        finally {NativeSurfaceText.ClearCache();}
    }
    [Fact]
    public void LargeEmOutlineRecommendationHasAnExplicitBoundedAlphaFallback()
    {
        NativeSurfaceText.ClearCache();
        try
        {
            string path=Path.Combine(RepositoryRoot(),"ui","HaloBattery.Settings","Assets","OriginalDayFonts","GoogleSans-500.ttf");
            using var face=SKTypeface.FromFile(path);NativeSurfaceText.RegisterSource(face,path);
            using var bitmap=new SKBitmap(new SKImageInfo(450,240,SKColorType.Bgra8888,SKAlphaType.Premul));
            using var canvas=new SKCanvas(bitmap);canvas.Clear(SKColors.Transparent);canvas.Scale(5);
            NativeSurfaceText.Draw(canvas,"72%",face,36,2,40,SKColors.White);
            var diagnostics=NativeDirectWriteTextRasterizer.Diagnostics();
            var entry=Assert.Single(diagnostics["Faces"]!.AsArray());
            var resolved=Assert.Single(entry!["Resolved"]!.AsArray())!;
            Assert.Equal(6,resolved["RecommendedRenderingMode"]!.GetValue<int>());
            Assert.Equal(5,resolved["RenderingMode"]!.GetValue<int>());
            Assert.Equal(1,resolved["GridFitMode"]!.GetValue<int>());
            Assert.Contains("Alpha8 backend",resolved["RasterFallback"]!.GetValue<string>());
            Assert.True(entry["GlyphIdentityVerified"]!.GetValue<bool>());
            Assert.Contains(bitmap.Pixels,pixel=>pixel.Alpha>0&&pixel.Alpha<255);
        }
        finally{NativeSurfaceText.ClearCache();}
        Assert.Equal(0,NativeDirectWriteTextRasterizer.LiveFaceCount);
        Assert.Equal(0,NativeSurfaceText.PhysicalScratchBytes);
    }
    [Fact]
    public void WrongStaticWeightFileIsRejectedEvenWhenGlyphOrderMatches()
    {
        NativeSurfaceText.ClearCache();
        try
        {
            string directory=Path.Combine(RepositoryRoot(),"ui","HaloBattery.Settings","Assets","OriginalDayFonts");
            using var face=SKTypeface.FromFile(Path.Combine(directory,"GoogleSans-500.ttf"));
            NativeSurfaceText.RegisterSource(face,Path.Combine(directory,"GoogleSans-400.ttf"));
            using var bitmap=new SKBitmap(300,60);using var canvas=new SKCanvas(bitmap);
            Assert.Throws<InvalidOperationException>(()=>NativeSurfaceText.Draw(canvas,"Weight identity",face,13,10,30,SKColors.White));
            Assert.Equal(0,NativeDirectWriteTextRasterizer.LiveFaceCount);
        }
        finally {NativeSurfaceText.ClearCache();}
    }
    private static string RepositoryRoot([CallerFilePath] string file="")=>Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!,"..",".."));
}
