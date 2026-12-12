using HaloBattery.Host.Surfaces;
using SkiaSharp;

namespace HaloBattery.Tests;

[Collection("NativeRendering")]
public sealed class NativeDirectWriteAlphaCorrectionTests
{
    [Fact]
    public void DefaultGammaRatiosMatchMicrosoftTerminalDocumentedConstants()
    {
        var value=NativeDirectWriteAlphaCorrection.GammaRatios(1.8f);
        Assert.Equal(.148054421f,value.X,.0000001f);
        Assert.Equal(-.894594550f,value.Y,.0000001f);
        Assert.Equal(1.47590804f,value.Z,.0000002f);
        Assert.Equal(-.324668258f,value.W,.0000001f);
        Assert.Equal(NativeDirectWriteAlphaCorrection.GammaRatios(1),NativeDirectWriteAlphaCorrection.GammaRatios(.5f));
        Assert.Equal(NativeDirectWriteAlphaCorrection.GammaRatios(2.2f),NativeDirectWriteAlphaCorrection.GammaRatios(4));
    }
    [Theory]
    [InlineData(0,.25f,.23619854128f)]
    [InlineData(26,.5f,.49766309924f)]
    [InlineData(102,.25f,.38357100289f)]
    [InlineData(183,.5f,.60919104046f)]
    [InlineData(243,.25f,.41751408194f)]
    [InlineData(243,.75f,.84687276358f)]
    [InlineData(255,.5f,.69449242938f)]
    public void QueriedDefaultParametersFollowIndependentShaderReferenceVectors(int grey,float alpha,float expected)
    {
        // Direct substitution into the published shader with its documented
        // 1.8 ratios and grayscaleContrast1; no values fitted to any screenshot.
        Assert.Equal(expected,NativeDirectWriteAlphaCorrection.Correct(alpha,new((byte)grey,(byte)grey,(byte)grey),1.8f,1),.000001f);
    }
    [Theory]
    [InlineData(1f)]
    [InlineData(1.8f)]
    [InlineData(2.2f)]
    public void TransferPreservesEndpointsAndMonotonicCoverageForActualBrushColors(float gamma)
    {
        foreach(var color in new[]{new SKColor(26,26,26),new SKColor(102,102,102),new SKColor(183,183,183),new SKColor(243,243,243),new SKColor(210,230,245)})
        {
            Assert.Equal(0,NativeDirectWriteAlphaCorrection.Correct(0,color,gamma,1));
            Assert.Equal(1,NativeDirectWriteAlphaCorrection.Correct(1,color,gamma,1));
            float previous=0;
            for(int i=1;i<=255;i++)
            {
                float current=NativeDirectWriteAlphaCorrection.Correct(i/255f,color,gamma,1);
                Assert.InRange(current,previous,1);previous=current;
            }
        }
    }
    [Fact]
    public void GammaOneWithoutContrastIsIdentityAndBrushOpacityIsNotAppliedTwice()
    {
        for(int i=0;i<256;i++)Assert.Equal(i/255f,NativeDirectWriteAlphaCorrection.Correct(i/255f,new(40,100,240),1,0));
        try
        {
            var opaque=NativeDirectWriteAlphaCorrection.Lookup(new(243,243,243,255),1.8f,1,false);
            var translucent=NativeDirectWriteAlphaCorrection.Lookup(new(243,243,243,128),1.8f,1,false);
            Assert.Equal(opaque,translucent); // Paint/layer still owns opacity.
            Assert.Equal(0,opaque[0]);Assert.Equal(255,opaque[255]);
        }
        finally{NativeDirectWriteAlphaCorrection.ClearCache();}
    }
    [Theory]
    [InlineData("Courier New",true)]
    [InlineData("Fixed Miriam Transparent",true)]
    [InlineData("Miriam Fixed",true)]
    [InlineData("Rod",true)]
    [InlineData("Rod Transparent",true)]
    [InlineData("Simplified Arabic Fixed",true)]
    [InlineData("Google Sans",false)]
    [InlineData("Google Sans Medium",false)]
    [InlineData("Segoe UI Variable Text",false)]
    [InlineData("Segoe Fluent Icons",false)]
    public void ThinFontPolicyUsesTheExactCanonicalFamilyList(string family,bool expected)=>Assert.Equal(expected,NativeDirectWriteAlphaCorrection.IsThinFamily(family));
    [Fact]
    public void ColorLookupCacheIsBoundedAndReleasesAllTransientBuffers()
    {
        try
        {
            for(int i=0;i<40;i++)
            {
                NativeDirectWriteAlphaCorrection.Lookup(new((byte)i,70,200),1.8f,1,false);
                Assert.InRange(NativeDirectWriteAlphaCorrection.CacheBytes,256,16*256);
            }
        }
        finally{NativeDirectWriteAlphaCorrection.ClearCache();}
        Assert.Equal(0,NativeDirectWriteAlphaCorrection.CacheBytes);
    }
}
