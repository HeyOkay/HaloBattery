using HaloBattery.Host.Surfaces;
using SkiaSharp;
using System.Reflection;
using System.Runtime.InteropServices;

namespace HaloBattery.Tests;

[Collection("NativeRendering")]
public sealed class NativeSurfaceTextTests
{
    [Fact]
    public void MissingOptionalFontTableIsAnEmptyBlobRatherThanNativeCallbackException()
    {
        using var face=SKTypeface.FromFamilyName("Segoe UI");
        using var table=NativeSurfaceText.ReadTable(face,0x5a5a5a5a); // Deliberately absent ZZZZ table.
        Assert.Equal(0,table.Length);
        Assert.True(NativeSurfaceText.Measure("Optional font tables",face,13)>0);
        NativeSurfaceText.ClearCache();
    }
    [Theory]
    [InlineData(0x68656164u)] // head
    [InlineData(0x636d6170u)] // cmap
    [InlineData(0x6e616d65u)] // name
    public void FontTableBlobOwnsItsBytesAcrossManagedCompaction(uint tag)
    {
        using var face=SKTypeface.FromFamilyName("Segoe UI");byte[] expected=face.GetTableData(tag);
        using var table=NativeSurfaceText.ReadTable(face,tag);Assert.Equal(expected,table.AsSpan().ToArray());
        for(int i=0;i<32;i++)GC.KeepAlive(new byte[64*1024+i]);
        // Unit-test ownership proof only. No live application trim policy is changed.
        GC.Collect(GC.MaxGeneration,GCCollectionMode.Forced,blocking:true,compacting:true);
        Assert.Equal(expected,table.AsSpan().ToArray());
        Assert.True(NativeSurfaceText.Measure("Copied table roundtrip",face,13)>0);NativeSurfaceText.ClearCache();
    }
    [Fact]
    public void ImmersiveAccentOrdinalsRetainTheirIncompatibleNativeSignatures()
    {
        var type=typeof(NativeSurfaceInterop);
        var name=type.GetMethod("GetImmersiveColorTypeFromName",BindingFlags.NonPublic|BindingFlags.Static)!;
        var preference=type.GetMethod("GetImmersiveUserColorSetPreference",BindingFlags.NonPublic|BindingFlags.Static)!;
        Assert.Equal("#96",name.GetCustomAttribute<DllImportAttribute>()!.EntryPoint);
        Assert.Equal(CharSet.Unicode,name.GetCustomAttribute<DllImportAttribute>()!.CharSet);
        Assert.Equal(typeof(string),Assert.Single(name.GetParameters()).ParameterType);
        Assert.Equal("#98",preference.GetCustomAttribute<DllImportAttribute>()!.EntryPoint);
        Assert.Equal(new[]{typeof(bool),typeof(bool)},preference.GetParameters().Select(parameter=>parameter.ParameterType));
        foreach(string method in new[]{"GetImmersiveColorTypeFromName","GetImmersiveColorFromColorSetEx","GetImmersiveUserColorSetPreference"})
            Assert.True(type.GetMethod(method,BindingFlags.NonPublic|BindingFlags.Static)!.GetCustomAttribute<DllImportAttribute>()!.ExactSpelling);
    }
}
