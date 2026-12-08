// CPU adaptation of Microsoft Terminal's atlas/dwrite_helpers.cpp48-76,
// dwrite_helpers.hlsl12-83 and shader_ps.hlsl44-55. No shader/GPU/D2D code runs.
// https://github.com/microsoft/terminal/tree/main/src/renderer/atlas
// Copyright (c) Microsoft Corporation. Licensed under the MIT license.
//
// Permission is hereby granted, free of charge, to any person obtaining a copy
// of this software and associated documentation files (the "Software"), to deal
// in the Software without restriction, including without limitation the rights
// to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies
// of the Software, and to permit persons to whom the Software is furnished to do
// so, subject to the following conditions:
// The above copyright notice and this permission notice shall be included in all
// copies or substantial portions of the Software.
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
// SOFTWARE.
using SkiaSharp;

namespace HaloBattery.Host.Surfaces;

internal static class NativeDirectWriteAlphaCorrection
{
    internal readonly record struct Ratios(float X,float Y,float Z,float W);
    private readonly record struct Key(uint Color,float Gamma,float Contrast,bool Thin);
    private static readonly Dictionary<Key,byte[]> lookups=[];
    internal static long CacheBytes=>lookups.Count*256L;
    internal static void ClearCache()=>lookups.Clear();
    // Original encoded-target table, before the exact /4 normalization in the
    // source. These are native rendering constants, never screenshot-fitted.
    private static readonly Ratios[] table=
    [
        new(0,0,0,0),new(.0166f,-.0807f,.2227f,-.0751f),new(.0350f,-.1760f,.4325f,-.1370f),
        new(.0543f,-.2821f,.6302f,-.1876f),new(.0739f,-.3963f,.8167f,-.2287f),
        new(.0933f,-.5161f,.9926f,-.2616f),new(.1121f,-.6395f,1.1588f,-.2877f),
        new(.1300f,-.7649f,1.3159f,-.3080f),new(.1469f,-.8911f,1.4644f,-.3234f),
        new(.1627f,-1.0170f,1.6051f,-.3347f),new(.1773f,-1.1420f,1.7385f,-.3426f),
        new(.1908f,-1.2652f,1.8650f,-.3476f),new(.2031f,-1.3864f,1.9851f,-.3501f)
    ];
    internal static Ratios GammaRatios(float gamma)
    {
        if(!float.IsFinite(gamma)||gamma<=0)throw new ArgumentOutOfRangeException(nameof(gamma));
        int index=Math.Clamp((int)(gamma*10+.5f),10,22)-10;
        var value=table[index];
        float norm13=(float)(65536d/(255*255)*4),norm24=(float)(256d/255*4);
        return new(norm13*(value.X/4),norm24*(value.Y/4),norm13*(value.Z/4),norm24*(value.W/4));
    }
    // Same canonical English family list as Microsoft's source. Modern source
    // Google Sans, Segoe UI Variable and Fluent Icons are deliberately false.
    internal static bool IsThinFamily(string family)=>family is "Courier New" or "Fixed Miriam Transparent" or
        "Miriam Fixed" or "Rod" or "Rod Transparent" or "Simplified Arabic Fixed";
    internal static float Correct(float coverage,SKColor foreground,float gamma,float grayscaleContrast,bool thin=false)
        =>Correct(coverage,foreground,GammaRatios(gamma),grayscaleContrast,thin);
    private static float Correct(float coverage,SKColor color,Ratios ratios,float contrast,bool thin)
    {
        if(!float.IsFinite(contrast)||contrast<0)throw new ArgumentOutOfRangeException(nameof(contrast));
        float red=color.Red/255f,green=color.Green/255f,blue=color.Blue/255f;
        float boost=(thin ? .5f : 0)+contrast*Math.Clamp(3-4*(.30f*red+.59f*green+.11f*blue),0,1);
        float intensity=.25f*red+.5f*green+.25f*blue;
        float a=Math.Clamp(coverage,0,1);
        a=a*(boost+1)/(a*boost+1);
        return Math.Clamp(a+a*(1-a)*((ratios.X*intensity+ratios.Y)*a+(ratios.Z*intensity+ratios.W)),0,1);
    }
    internal static byte[] Lookup(SKColor color,float gamma,float contrast,bool thin)
    {
        var key=new Key((uint)color,gamma,contrast,thin);
        if(lookups.TryGetValue(key,out var result))return result;
        var ratios=GammaRatios(gamma);result=new byte[256];
        for(int i=0;i<256;i++)result[i]=(byte)MathF.Floor(Correct(i/255f,color,ratios,contrast,thin)*255+.5f);
        if(lookups.Count>=16)lookups.Clear();lookups.Add(key,result);return result;
    }
}
