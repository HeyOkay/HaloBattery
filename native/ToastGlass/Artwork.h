#pragma once
// CPU layers for the native capsule. ToastData strings and font bytes are
// borrowed for Prepare only. All bitmaps are tightly packed premultiplied BGRA.
#include <wrl/client.h>
#include <d2d1.h>
#include <dwrite_3.h>
#include <wincodec.h>
#include <algorithm>
#include <cmath>
#include <vector>
#include <memory>
#include <emmintrin.h>
#pragma comment(lib, "d2d1.lib")
#pragma comment(lib, "dwrite.lib")
#pragma comment(lib, "windowscodecs.lib")
#pragma comment(lib, "ole32.lib")

class Artwork {
    template<class T> using Ptr = Microsoft::WRL::ComPtr<T>;
    using Byte = unsigned char;
    struct Pixel { Byte b,g,r,a; };
    static_assert(sizeof(Pixel)==4);

    int w{},h{},ox{},oy{},bw{},bh{};
    float s{},shift{};
    bool light{};
    std::vector<Pixel> lightning;
    std::vector<float> pass;
    static float sat(float a){ return std::clamp(a,0.f,1.f); }
    static Byte q(float v){ return static_cast<Byte>(std::clamp(v,0.f,255.f)); }
    static Pixel rgb(int ink,float opacity){
        float a=sat(opacity);
        return {q((ink&255)*a+.5f),q(((ink>>8)&255)*a+.5f),q(((ink>>16)&255)*a+.5f),q(255*a+.5f)};
    }
    static void over(Pixel& dst,Pixel src){
        auto mix=[&](int a,int b){return static_cast<Byte>(a+(b*(255-src.a)+127)/255);};
        dst={mix(src.b,dst.b),mix(src.g,dst.g),mix(src.r,dst.r),mix(src.a,dst.a)};
    }
    static void check(HRESULT hr){ if(FAILED(hr)) throw hr; }
    static float distance(float x,float y){
        float u=fabsf(x-140)-109,dy=y-31;
        if(u<=-14)return 31-fabsf(dy);
        if(u<14){float t=(u+14)/28;u=14*t*t*t*(2-t);}
        return 31-sqrtf(u*u+dy*dy);
    }
    static float cover(float d){return sat(d+.5f);}

    // High-pass rank dithering. A common threshold for all three channels
    // keeps the fine grain achromatic and anchored to the capsule.
    struct Grain {
        Byte threshold[16384];
        Grain(){
            struct Item { int value,index; };
            std::vector<Item> items(16384);
            unsigned seed=471;
            for(auto& n:threshold){seed=1664525u*seed+1013904223u;n=Byte(seed>>24);}
            auto p=[&](int x,int y){return threshold[(x&127)+128*(y&127)];};
            for(int i=0;i<16384;i++){
                int x=i&127,y=i>>7;
                items[i]={4*p(x,y)-p(x-1,y)-p(x+1,y)-p(x,y-1)-p(x,y+1),i};
            }
            std::sort(items.begin(),items.end(),[](auto a,auto b){return a.value<b.value;});
            for(int i=0;i<16384;i++)threshold[items[i].index]=Byte(i>>6);
        }
        float at(int x,int y) const {return (threshold[(x&127)+128*(y&127)]+.5f)/256;}
    };
    static const Grain& noise(){static const Grain map; return map;}

    // Sample a DIP-space field with one physical-pixel evaluation per sample.
    template<int W,int H> struct Field {
        float data[H][W]{};
        float at(float x,float y) const {
            x=std::clamp(x,0.f,float(W-1));y=std::clamp(y,0.f,float(H-1));
            int i=(std::min)(int(x),W-2),j=(std::min)(int(y),H-2);
            x-=i;y-=j;
            auto sample=[&](int row){return data[row][i]*(1-x)+data[row][i+1]*x;};
            return sample(j)*(1-y)+sample(j+1)*y;
        }
    };
    // Two separable float convolutions, sigma 28, truncation at 80 DIP.
    // The source is nonzero only in the rectangle about (220.5,44).
    struct Wash : Field<211,63> {
        Wash(){
            float k[161],sum=0;
            for(int j=-80;j<=80;j++)sum+=(k[j+80]=expf(-j*j/(2.f*28*28)));
            for(float& a:k)a/=sum;
            for(int y=-16;y<=104;y++){
                float horizontal[211]{};
                for(int x=150;x<=291;x++){
                    float a=1-hypotf(x-220.5f,float(y-44))/70.56f;
                    if(a<=0)continue;
                    for(int i=x-150;i<=210 && i<=x+10;i++)horizontal[i]+=a*k[i+150-x];
                }
                for(int j=(std::max)(0,y-80);j<=62 && j<=y+80;j++)
                    for(int i=0;i<211;i++)data[j][i]+=horizontal[i]*k[j-y+80];
            }
        }
    };
    // A horizontal integral of the Gaussian over each round-rect scanline,
    // followed by the vertical Gaussian. Both axes are symmetric about the
    // capsule centre. Only the half nearest the curved edge needs a table.
    struct Shadow : Field<104,96> {
        explicit Shadow(float sigma){
            float cdf[257];
            for(int i=0;i<=256;i++)cdf[i]=.5f+.5f*erff((i-128)/32.f/1.41421356f);
            for(int j=0;j<62;j++){
                float y=j-30.5f,x0=31-sqrtf(31*31-y*y),row[104];
                for(int x=0;x<104;x++){
                    float p=std::clamp((x-64-x0)*32/sigma+128,0.f,255.f);
                    int n=int(p);
                    row[x]=cdf[n]+(cdf[n+1]-cdf[n])*(p-n);
                }
                for(int i=0;i<96;i++){
                    float t=(i-y)/sigma,a=expf(-.5f*t*t)*.39894228f/sigma;
                    for(int x=0;x<104;x++)data[i][x]+=a*row[x];
                }
            }
        }
    };
    void material(Pixel* dst,int tint,bool solid){
        static const Wash wash;
        // These two temporary tables are also released when Prepare returns.
        auto shadows=std::make_unique<ShadowPair>(light);
        const auto& grain=noise();
        float base=solid?1.f:light?.82f:.78f;
        for(int j=0;j<h;j++){
            float y=(j-oy+.5f+shift)/s;
            for(int i=0;i<w;i++){
                float x=(i-ox+.5f)/s;
                float a=cover(distance(x,y)*s);
                auto& p=dst[j*w+i];
                if(a<1){
                    float u=64+140-fabsf(x-140);
                    float nearA=shadows->innerShadow.at(u,fabsf(y-33))*(light?.13f:.26f);
                    float farA=shadows->big.at(u,fabsf(y-(light?43:45)))*(light?.23f:.46f);
                    p=rgb(light?0x0f172a:0,(nearA+farA*(1-nearA))*(1-a));
                }
                if(a<=0)continue;
                float glow=wash.at(x-70,y)*(light?.255f:.2f),bg=base*(1-glow);
                float threshold=.5f+1.35f*(grain.at(i-ox,j-oy+(shift>0))-.5f);
                Pixel film{q(((light?252:33)*bg+(tint&255)*glow)*a+threshold),
                           q(((light?249:29)*bg+((tint>>8)&255)*glow)*a+threshold),
                           q(((light?248:28)*bg+((tint>>16)&255)*glow)*a+threshold),
                           q(255*(bg+glow)*a+.5f)};
                over(p,film);
                if(fabsf(x-249)<21 && fabsf(y-31)<21){
                    float mask=cover((1.3f-fabsf(hypotf(x-249,y-31)-18))*s);
                    over(p,rgb(light?0:0xffffff,(light?.10f:.13f)*mask));
                }
            }
        }
    }
    struct ShadowPair {
        Shadow innerShadow,big;
        explicit ShadowPair(bool bright):innerShadow(bright?3.f:4.f),big(bright?18.f:19.f){}
    };

    // The compact path reader is for reviewed NativeDayLucide paths only.
    // The host separates independently positioned paths with '|'.
    static Ptr<ID2D1PathGeometry> path(ID2D1Factory* d2d,const wchar_t* p){
        Ptr<ID2D1PathGeometry> shape;
        Ptr<ID2D1GeometrySink> sink;
        check(d2d->CreatePathGeometry(&shape)); check(shape->Open(&sink));
        D2D1_POINT_2F pos{},start{};
        bool open=false;
        wchar_t op=0;
        auto skip=[&]{while(*p==L' '||*p==L',')++p;};
        auto number=[&]{
            skip(); bool neg=*p==L'-'; if(neg)++p;
            const wchar_t* first=p;
            float v=0;
            while(*p>=L'0'&&*p<=L'9')v=v*10+(*p++-L'0');
            if(*p==L'.'){
                ++p;float k=.1f;
                while(*p>=L'0'&&*p<=L'9'){v+=(*p++-L'0')*k;k*=.1f;}
            }
            if(first==p)throw HRESULT(E_INVALIDARG);
            return neg?-v:v;
        };
        auto end=[&](bool closed){
            if(open)sink->EndFigure(closed?D2D1_FIGURE_END_CLOSED:D2D1_FIGURE_END_OPEN);
            open=false;
        };
        while(*p){
            skip(); if(!*p)break;
            if(*p==L'|'){end(false);pos={};op=0;++p;continue;}
            if(*p>=L'A')op=*p++;
            D2D1_POINT_2F base=op>=L'a'?pos:D2D1_POINT_2F{};
            auto point=[&]()->D2D1_POINT_2F{return {base.x+number(),base.y+number()};};
            switch(op&~32){
            case 'M':
                end(false);start=pos=point();sink->BeginFigure(pos,D2D1_FIGURE_BEGIN_FILLED);open=true;
                op=op=='m'?'l':'L';break;
            case 'L': sink->AddLine(pos=point());break;
            case 'H': pos.x=base.x+number();sink->AddLine(pos);break;
            case 'V': pos.y=base.y+number();sink->AddLine(pos);break;
            case 'C':{
                D2D1_BEZIER_SEGMENT b{point(),point(),point()};
                pos=b.point3;sink->AddBezier(b);break;
            }
            case 'A':{
                D2D1_ARC_SEGMENT a{};
                a.size={number(),number()};a.rotationAngle=number();
                a.arcSize=number()?D2D1_ARC_SIZE_LARGE:D2D1_ARC_SIZE_SMALL;
                a.sweepDirection=number()?D2D1_SWEEP_DIRECTION_CLOCKWISE:D2D1_SWEEP_DIRECTION_COUNTER_CLOCKWISE;
                pos=a.point=point();sink->AddArc(a);break;
            }
            case 'Z':end(true);pos=start;op=0;break;
            default:throw HRESULT(E_INVALIDARG);
            }
        }
        end(false);check(sink->Close());return shape;
    }

    Ptr<ID2D1Factory> d2d;
    Ptr<IWICImagingFactory> wic;
    Ptr<IDWriteFactory5> dw;
    Ptr<IDWriteInMemoryFontFileLoader> loader;
    Ptr<IDWriteFontFace> google;
    void factories(const ToastData& d){
        if(!d2d)check(D2D1CreateFactory(D2D1_FACTORY_TYPE_SINGLE_THREADED,d2d.GetAddressOf()));
        if(!wic)check(CoCreateInstance(CLSID_WICImagingFactory,nullptr,CLSCTX_INPROC_SERVER,IID_PPV_ARGS(&wic)));
        if(!dw)check(DWriteCreateFactory(DWRITE_FACTORY_TYPE_SHARED,__uuidof(IDWriteFactory5),
            reinterpret_cast<IUnknown**>(dw.GetAddressOf())));
        if(!loader){
            Ptr<IDWriteInMemoryFontFileLoader> tmp;
            check(dw->CreateInMemoryFontFileLoader(&tmp));check(dw->RegisterFontFileLoader(tmp.Get()));loader=tmp;
        }
        if(!google && d.level>=0){
            Ptr<IDWriteFontFile> font;
            // DirectWrite copies the bytes when ownerObject is null.
            check(loader->CreateInMemoryFontFileReference(dw.Get(),d.font,d.fontSize,nullptr,&font));
            check(dw->CreateFontFace(DWRITE_FONT_FACE_TYPE_TRUETYPE,1,font.GetAddressOf(),0,
                DWRITE_FONT_SIMULATIONS_NONE,&google));
        }
    }

    struct Box {int l,t,r,b;};
    Box digits(ID2D1RenderTarget* rt,ID2D1Brush* brush,int level){
        // Generated from SettingsPreviewArtwork n/0..100/{r,a,w}. Each pair
        // is the enclosing width/height of pixels with alpha >= 115 at 80px.
        // The dark and light variants have identical bounds.
        static constexpr Byte sizes[][2]={
            {26,38},{16,38},{25,38},{24,38},{28,36},{23,38},{25,38},{26,36},{26,38},{26,38},
            {43,32},{38,31},{42,31},{42,32},{44,31},{42,32},{43,32},{43,31},{43,32},{43,32},
            {46,32},{41,31},{45,31},{45,32},{47,31},{45,32},{46,32},{46,31},{46,32},{46,32},
            {45,32},{40,32},{44,32},{44,32},{46,32},{44,32},{45,32},{45,32},{45,32},{45,32},
            {47,32},{42,31},{46,31},{46,32},{48,30},{46,31},{47,32},{47,30},{47,32},{47,32},
            {45,32},{40,32},{44,32},{44,32},{46,31},{44,31},{45,32},{45,31},{45,32},{45,32},
            {46,32},{41,32},{45,32},{45,32},{47,32},{45,32},{46,32},{46,32},{46,32},{46,32},
            {46,32},{41,31},{45,31},{45,32},{47,30},{45,31},{46,32},{46,30},{46,32},{46,32},
            {46,32},{41,32},{45,32},{45,32},{47,32},{45,32},{46,32},{46,32},{46,32},{46,32},
            {46,32},{41,32},{45,32},{45,32},{47,32},{45,32},{46,32},{46,32},{46,32},{46,32},
            {46,20}
        };
        UINT32 chars[3]={L'1',UINT32(L'0'+level/10%10),UINT32(L'0'+level%10)};
        UINT32 count=level==100?3:level>=10?2:1;
        UINT16 indices[3]{};
        check(google->GetGlyphIndices(chars+3-count,count,indices));
        DWRITE_GLYPH_METRICS gm[3]{};
        DWRITE_FONT_METRICS fm{};
        google->GetMetrics(&fm);
        check(google->GetDesignGlyphMetrics(indices,count,gm));
        float advances[3]{};
        for(UINT32 i=0;i<count;i++){
            advances[i]=float(gm[i].advanceWidth)/fm.designUnitsPerEm;
        }
        Ptr<ID2D1PathGeometry> outline;
        Ptr<ID2D1GeometrySink> sink;
        check(d2d->CreatePathGeometry(&outline));check(outline->Open(&sink));
        check(google->GetGlyphRunOutline(1,indices,advances,nullptr,count,FALSE,FALSE,sink.Get()));
        check(sink->Close());
        D2D1_RECT_F bounds{};
        check(outline->GetBounds(nullptr,&bounds));
        float ratio=38.6f/78.75f;
        float em=s*(std::min)({17.6f,ratio*sizes[level][0]/(bounds.right-bounds.left),
                                       ratio*sizes[level][1]/(bounds.bottom-bounds.top)});
        const float cx=249*s,cy=31*s-shift;
        // Rasterize directly at the intended centre. A post-pass measures the
        // visible ink and resolves remaining subpixel rounding.
        // Gently hint each extent toward its nearest pixel boundary when the
        // centre constrains the parity of the number of covered pixels.
        auto axis=[&](float n,float c){
            const auto frac=fabsf(roundf(c)-c);
            if(frac>=.249f && frac<=.251f)return em;
            const float edge=c+n*em*.5f;
            const float snap=roundf(edge)-edge;
            return em+std::clamp(snap,-.30f,.30f)*2/n;
        };
        float ex=axis(bounds.right-bounds.left,cx),ey=axis(bounds.bottom-bounds.top,cy);
        D2D1_MATRIX_3X2_F m={ex,0,0,ey,cx-ex*(bounds.left+bounds.right)/2,cy-ey*(bounds.top+bounds.bottom)/2};
        rt->SetTransform(m);rt->FillGeometry(outline.Get(),brush);rt->SetTransform(D2D1::Matrix3x2F::Identity());
        return {int(225*s),int(10*s),int(273*s),int(52*s)};
    }
    void bolt(ID2D1RenderTarget* rt,int top){
        // Original path and boltGlass stops from assets/app-icon-header-{dark,light}.svg.
        auto shape=path(d2d.Get(),L"M578 300 C588 286 610 291 606 310 L566 455 L637 453 C650 453 655 465 647 476 "
            L"L439 745 C428 760 414 752 419 737 L462 567 L383 570 C370 571 365 558 375 547 Z");
        D2D1_GRADIENT_STOP stops[]={
            {0,D2D1::ColorF(light?0x88ae98:0xd4e8e0,light?1.f:.98f)},
            {.5f,D2D1::ColorF(light?0xaacbb7:0xe1f1e9,light?1.f:.98f)},
            {1,D2D1::ColorF(light?0x90b69e:0xd8ece3,light?1.f:.98f)}
        };
        Ptr<ID2D1GradientStopCollection> gradient;
        Ptr<ID2D1LinearGradientBrush> brush;
        check(rt->CreateGradientStopCollection(stops,3,&gradient));
        check(rt->CreateLinearGradientBrush({{407,375},{606,676}},gradient.Get(),&brush));
        const float f=19*s/480;
        rt->SetTransform({f,0,0,f,.5f*bw-512*f,top+.5f*bh-524*f});
        rt->FillGeometry(shape.Get(),brush.Get());rt->SetTransform(D2D1::Matrix3x2F::Identity());
    }
    bool line(ID2D1RenderTarget* rt,ID2D1Brush* ink,const wchar_t* text,bool heading,float room){
        if(!text||!*text)return false;
        Ptr<IDWriteTextFormat> format;Ptr<IDWriteTextLayout> layout;
        check(dw->CreateTextFormat(L"Segoe UI",nullptr,heading?DWRITE_FONT_WEIGHT_SEMI_BOLD:DWRITE_FONT_WEIGHT_NORMAL,
            DWRITE_FONT_STYLE_NORMAL,DWRITE_FONT_STRETCH_NORMAL,(heading?13.f:11.5f)*s,L"",&format));
        check(format->SetWordWrapping(DWRITE_WORD_WRAPPING_NO_WRAP));
        check(dw->CreateTextLayout(text,UINT32(wcsnlen(text,1024)),format.Get(),room,40*s,&layout));
        DWRITE_TEXT_METRICS m{};check(layout->GetMetrics(&m));
        DWRITE_LINE_METRICS first{};UINT32 lines{};
        HRESULT hr=layout->GetLineMetrics(&first,1,&lines);
        if(FAILED(hr)&&hr!=E_NOT_SUFFICIENT_BUFFER)check(hr);
        // Match B8: snap the baseline down in physical pixels after the
        // fractional capsule offset, keeping horizontal advances fractional.
        float y=floorf((heading?25.85f:44.9f)*s-shift);
        rt->PushAxisAlignedClip({50*s,y-(heading?15.f:13.f)*s,50*s+room,y+(heading?4.f:5.f)*s},D2D1_ANTIALIAS_MODE_ALIASED);
        rt->DrawTextLayout({50*s,y-first.baseline},layout.Get(),ink);
        rt->PopAxisAlignedClip();
        return m.widthIncludingTrailingWhitespace>room;
    }

    // Source-over in linear sRGB for bright text on dark translucent
    // material. Coverage comes directly from DirectWrite. Only the RGB
    // components go through the sRGB transfer functions, never alpha.
    static void lightInk(Pixel& dst,int color,float coverage){
        auto linear=[](float c){return c<=.04045f?c/12.92f:powf((c+.055f)/1.055f,2.4f);};
        auto encode=[](float c){return c<=.0031308f?12.92f*c:1.055f*powf(c,1.f/2.4f)-.055f;};
        if(!dst.a || coverage>=1){dst=rgb(color,coverage);return;}
        float bg=(1-coverage)*dst.a/255.f,out=coverage+bg;
        auto mix=[&](int before,int ink){
            float c=linear(float(before)/dst.a)*bg+linear(ink/255.f)*coverage;
            return q(encode(c/out)*out*255+.5f);
        };
        dst={mix(dst.b,color&255),mix(dst.g,(color>>8)&255),mix(dst.r,color>>16),q(255*out+.5f)};
    }

    // ClearType requires an opaque target. Resolve the three subpixel
    // coverages to one achromatic sample for the transparent toast.
    void captions(const ToastData& d,Pixel* dst,Byte* occupied,int width,int height){
        Ptr<IWICBitmap> bitmap;
        check(wic->CreateBitmap(width,height,GUID_WICPixelFormat32bppBGR,WICBitmapCacheOnLoad,&bitmap));
        Ptr<ID2D1RenderTarget> rt;
        auto props=D2D1::RenderTargetProperties(D2D1_RENDER_TARGET_TYPE_SOFTWARE,
            D2D1::PixelFormat(DXGI_FORMAT_B8G8R8A8_UNORM,D2D1_ALPHA_MODE_IGNORE),96,96);
        check(d2d->CreateWicBitmapRenderTarget(bitmap.Get(),props,&rt));
        // Keep all system calibration. Override only rendering and grid fit.
        Ptr<IDWriteRenderingParams> system;
        Ptr<IDWriteRenderingParams1> params;
        Ptr<IDWriteRenderingParams3> rendering;
        check(dw->CreateRenderingParams(&system));
        check(system.As(&params));
        check(dw->CreateCustomRenderingParams(params->GetGamma(),params->GetEnhancedContrast(),
            params->GetGrayscaleEnhancedContrast(),params->GetClearTypeLevel(),params->GetPixelGeometry(),
            DWRITE_RENDERING_MODE1_NATURAL_SYMMETRIC,DWRITE_GRID_FIT_MODE_ENABLED,&rendering));
        rt->SetTextRenderingParams(rendering.Get());
        rt->SetTextAntialiasMode(D2D1_TEXT_ANTIALIAS_MODE_CLEARTYPE);
        Ptr<ID2D1SolidColorBrush> brush;
        // Use the luminance of the actual light-theme inks for DirectWrite's
        // contrast calculation. Decode each ramp against its own endpoints.
        constexpr int nameInk=23,statusInk=80;
        auto gray=[](int v){return D2D1::ColorF(v/255.f,v/255.f,v/255.f);};
        check(rt->CreateSolidColorBrush(gray(light?nameInk:255),&brush));
        rt->BeginDraw();rt->Clear(gray(light?255:0));
        float room=((d.flags&2)&&!(d.flags&4)&&d.level!=100?155:168)*s;
        bool clip[2];
        clip[0]=line(rt.Get(),brush.Get(),d.name,true,room);
        if(light)brush->SetColor(gray(statusInk));
        clip[1]=line(rt.Get(),brush.Get(),d.detail,false,room);
        check(rt->EndDraw());rt.Reset();
        Ptr<IWICBitmapLock> lock;
        check(bitmap->Lock(nullptr,WICBitmapLockRead,&lock));
        UINT size{},pitch{};Byte* bytes=nullptr;
        check(lock->GetDataPointer(&size,&bytes));check(lock->GetStride(&pitch));
        for(int j=0;j<height;j++){
            int k=j<30*s-shift?0:1;
            float span=3.f*(light?255-(k?statusInk:nameInk):255);
            for(int i=int(49*s);i<50*s+room;i++){
                const auto p=bytes+j*pitch+i*4;
                int sum=p[0]+p[1]+p[2];
                float coverage=sat((light?765-sum:sum)/span);
                if(!coverage)continue;
                if(clip[k])coverage*=sat((50*s+room-i-.5f)/(19*s));
                auto& pixel=dst[(oy+j)*w+ox+i];
                if(light)over(pixel,rgb(k?0x1b1c1f:0x16171a,coverage*(k?173.f/255.f:1.f)));
                else lightInk(pixel,k?0xc1c1c1:0xf5f5f7,coverage);
                occupied[j*width+i]=255;
            }
        }
    }

    void lettering(const ToastData& d,Pixel* dst,Byte* occupied){
        factories(d);
        int width=int(ceilf(280*s)),height=int(ceilf(62*s));
        bw=int(ceilf(40*s));bh=int(ceilf(46*s));
        Ptr<IWICBitmap> bitmap;
        check(wic->CreateBitmap(width,height+bh,GUID_WICPixelFormat32bppPBGRA,WICBitmapCacheOnLoad,&bitmap));
        Ptr<ID2D1RenderTarget> rt;
        auto props=D2D1::RenderTargetProperties(D2D1_RENDER_TARGET_TYPE_SOFTWARE,
            D2D1::PixelFormat(DXGI_FORMAT_B8G8R8A8_UNORM,D2D1_ALPHA_MODE_PREMULTIPLIED),96,96);
        check(d2d->CreateWicBitmapRenderTarget(bitmap.Get(),props,&rt));
        Ptr<ID2D1SolidColorBrush> white;
        check(rt->CreateSolidColorBrush(D2D1::ColorF(0xffffffu),&white));
        rt->BeginDraw();rt->Clear(D2D1::ColorF(0,0.f));
        if(d.glyph && *d.glyph){
            auto shape=path(d2d.Get(),d.glyph);
            Ptr<ID2D1StrokeStyle> stroke;
            check(d2d->CreateStrokeStyle(D2D1::StrokeStyleProperties(D2D1_CAP_STYLE_ROUND,D2D1_CAP_STYLE_ROUND,
                D2D1_CAP_STYLE_ROUND,D2D1_LINE_JOIN_ROUND),nullptr,0,&stroke));
            rt->SetTransform({20*s/24,0,0,20*s/24,20*s,roundf(21*s)-1});
            rt->DrawGeometry(shape.Get(),white.Get(),1.75f,stroke.Get());
            rt->SetTransform(D2D1::Matrix3x2F::Identity());
        }
        Box box{};
        if(d.level>=0&&d.level<=100)box=digits(rt.Get(),white.Get(),d.level);
        bolt(rt.Get(),height);
        check(rt->EndDraw());rt.Reset();
        Ptr<IWICBitmapLock> lock;
        check(bitmap->Lock(nullptr,WICBitmapLockRead,&lock));
        UINT size{},pitch{};Byte* bytes=nullptr;
        check(lock->GetDataPointer(&size,&bytes));check(lock->GetStride(&pitch));
        lightning.resize(bw*bh);
        for(int j=0;j<bh;j++)memcpy(lightning.data()+j*bw,bytes+(height+j)*pitch,bw*4);
        for(int j=0;j<height;j++)for(int i=0;i<46*s;i++){
            float a=bytes[j*pitch+i*4+3]/255.f;
            if(a)over(dst[(oy+j)*w+ox+i],rgb(light?0x16171a:0xffffff,a*(light?209.f:219.f)/255));
        }
        captions(d,dst,occupied,width,height);
        digitDx=digitDy=0;
        if(box.r>0)placeDigits(bytes,pitch,box,dst,occupied,width,height);
    }

    void placeDigits(const Byte* src,UINT pitch,Box box,Pixel* dst,Byte* occupied,int width,int height){
        float cx=249*s,cy=31*s-shift;
        float table[256];
        for(int i=0;i<256;i++){
            float v=i/255.f;
            // Google Sans is a D2D outline. A finite slope at zero avoids
            // amplifying barely covered pixels along the inside of a digit.
            float contrast=light?1.08f:.35f;
            table[i]=v/(contrast+(1-contrast)*v)*(light?224:231);
        }
        auto alpha=[&](int i,int j){
            const auto p=src+j*pitch+i*4+3;
            return .82f*table[*p]+.09f*(table[p[-4]]+table[p[4]]);
        };
        auto value=[&](int i,int j,float x,float y){
            int dx=x<0?-1:1,dy=y<0?-1:1;
            x=fabsf(x);y=fabsf(y);
            float a=alpha(i,j)*(1-x)+alpha(i+dx,j)*x;
            float b=alpha(i,j+dy)*(1-x)+alpha(i+dx,j+dy)*x;
            return q(a*(1-y)+b*y+.5f);
        };
        // Odd/even raster bounds can make the nearest integer translation err
        // by half a pixel. Select a subpixel sample phase first when needed.
        float bx=0,by=0,best=100;
        int offsetX=0,offsetY=0;
        constexpr float phases[]={0,.25f,-.25f,.5f,-.5f,.125f,-.125f,.375f,-.375f};
        for(float fy:phases){
            for(float fx:phases){
                Box ink{box.r,box.b,0,0};
                for(int y=box.t;y<box.b;y++)for(int x=box.l;x<box.r;x++){
                    if(value(x,y,fx,fy)<120)continue;
                    ink.l=(std::min)(ink.l,x);ink.r=(std::max)(ink.r,x);
                    ink.t=(std::min)(ink.t,y);ink.b=(std::max)(ink.b,y);
                }
                float x=cx-.5f*(ink.l+ink.r+1),y=cy-.5f*(ink.t+ink.b+1);
                float dx=roundf(x)-x,dy=roundf(y)-y;
                float residual=(std::max)(fabsf(dx),fabsf(dy));
                if(residual<best){
                    digitDx=dx;digitDy=dy;best=residual;
                    bx=fx;by=fy;offsetX=int(roundf(x));offsetY=int(roundf(y));
                }
                if(best<=.25f)break;
            }
            if(best<=.25f)break;
        }
        for(int y=box.t;y<box.b;y++)for(int x=box.l;x<box.r;x++){
            int i=ox+x+offsetX,j=oy+y+offsetY;
            if(i<0||j<0||i>=w||j>=h)continue;
            Byte ink=value(x,y,bx,by);
            if(!ink)continue;
            over(dst[j*w+i],rgb(light?0x16171a:0xffffff,ink/255.f));
            if(i>=ox && i<ox+width && j>=oy && j<oy+height)occupied[(j-oy)*width+i-ox]=255;
        }
    }

    void focus(Pixel* dst,float t){
        if(t<=0||lightning.empty())return;
        float f=t*t*(3-2*t),alpha=sqrtf(f),sigma=4*s*(1-f);
        int r=sigma>.1f?(std::min)(int(ceilf(sigma*3)),64):0;
        float k[129]{},sum=0;
        for(int i=-r;i<=r;i++)sum+=(k[64+i]=r?expf(-i*i/(2*sigma*sigma)):1);
        for(int i=-r;i<=r;i++)k[64+i]/=sum;
        if(r){
            pass.resize(bw*bh*4);
            for(int y=0;y<bh;y++)for(int x=0;x<bw;x++){
                __m128 p=_mm_setzero_ps();
                for(int i=(std::max)(0,x-r);i<bw&&i<=x+r;i++){
                    int bgra;memcpy(&bgra,&lightning[y*bw+i],4);
                    auto v=_mm_unpacklo_epi8(_mm_cvtsi32_si128(bgra),_mm_setzero_si128());
                    auto a=_mm_cvtepi32_ps(_mm_unpacklo_epi16(v,_mm_setzero_si128()));
                    p=_mm_add_ps(p,_mm_mul_ps(a,_mm_set1_ps(k[i-x+64])));
                }
                _mm_storeu_ps(pass.data()+4*(y*bw+x),p);
            }
        }
        int left=ox+int(roundf(216*s-bw*.5f)),top=oy+int(roundf(31*s-bh*.5f));
        for(int y=0;y<bh;y++)for(int x=0;x<bw;x++){
            if(x+left<0||x+left>=w||y+top<0||y+top>=h)continue;
            Pixel p=lightning[y*bw+x];
            if(r){
                __m128 v=_mm_setzero_ps();
                for(int i=(std::max)(0,y-r);i<bh&&i<=y+r;i++){
                    auto src=_mm_loadu_ps(pass.data()+4*(i*bw+x));
                    v=_mm_add_ps(v,_mm_mul_ps(src,_mm_set1_ps(k[i-y+64])));
                }
                float a[4];_mm_storeu_ps(a,v);
                for(int c=0;c<4;c++)reinterpret_cast<Byte*>(&p)[c]=q(a[c]*alpha+.5f);
            }else if(alpha<1){
                Byte* data=reinterpret_cast<Byte*>(&p);
                for(int c=0;c<4;c++)data[c]=q(data[c]*alpha+.5f);
            }
            if(p.a)over(dst[(top+y)*w+left+x],p);
        }
    }
    struct Beam {float x,y,a,inv;};
    // The width and curvature are fixed for the lifetime of a raster. Only
    // the beam positions and the (possibly dissolving) text mask move.
    struct Interior { int begin,end; };
    std::vector<Interior> spans;
    std::vector<float> horizontal[3];
    void prepareSpans(){
        int width=int(ceilf(280*s)),height=int(ceilf(62*s));
        spans.resize(height+1);
        for(auto& row:horizontal)row.resize(width);
        for(int j=-1;j<height;j++){
            float y=(j+.5f+shift)/s;
            int first=0,last=width;
            if(distance(140,y)*s>s+1){
                while(first<width && distance((first+.5f)/s,y)*s<=s+1)++first;
                while(last>first && distance((last-.5f)/s,y)*s<=s+1)--last;
            }else first=last=0;
            spans[j+1]={ox+first,ox+last};
        }
    }

    // Four horizontally adjacent pixels. Preserve the scalar order of the
    // opacity operations and the same per-pixel dither in all three channels.
    void interior(Pixel* dst,const Byte* mask,int j,float y,Interior span,const Beam* beams,int count){
        if(!count)return;
        float dy2[3]{};
        for(int b=0;b<count;++b){
            float dy=(beams[b].y-y)*beams[b].inv;
            dy2[b]=dy*dy;
        }
        const auto& grain=noise();
        const int row=j-oy+67+(shift>0);
        const auto zero=_mm_setzero_ps(),one=_mm_set1_ps(1.f);
        // Every interior row crosses the entire straight part of the capsule.
        // Overlap the last group to avoid reading past the right edge.
        for(int x=span.begin;x<span.end;x+=4){
            int i=(std::min)(x,span.end-4)-ox;
            __m128 opacity=zero;
            for(int b=0;b<count;++b){
                auto d2=_mm_add_ps(_mm_loadu_ps(horizontal[b].data()+i),_mm_set1_ps(dy2[b]));
                auto t=_mm_div_ps(d2,_mm_set1_ps(.95f*.95f));
                if(!_mm_movemask_ps(_mm_cmplt_ps(t,one)))continue;
                auto u=_mm_max_ps(zero,_mm_sub_ps(one,t));
                auto a=_mm_mul_ps(_mm_mul_ps(_mm_sub_ps(one,opacity),_mm_set1_ps(.01f)),_mm_set1_ps(beams[b].a));
                auto v=_mm_mul_ps(_mm_mul_ps(_mm_mul_ps(a,u),u),u);
                opacity=_mm_add_ps(opacity,_mm_div_ps(v,_mm_add_ps(one,_mm_mul_ps(_mm_set1_ps(.70f),t))));
            }
            if(!_mm_movemask_ps(_mm_cmpgt_ps(opacity,zero)))continue;
            auto z=_mm_set_ps(grain.at(i+56,row),grain.at(i+55,row),grain.at(i+54,row),grain.at(i+53,row));
            auto channel=[&](float k){return _mm_cvttps_epi32(_mm_add_ps(_mm_mul_ps(opacity,_mm_set1_ps(k)),z));};
            auto a=channel(255);
            auto bg=_mm_or_si128(light?channel(42):a,_mm_slli_epi32(light?channel(34):a,8));
            auto ra=_mm_or_si128(light?channel(30):a,_mm_slli_epi32(a,8));
            int bits;memcpy(&bits,mask+i,4);
            auto m=_mm_cvtsi32_si128(bits);
            m=_mm_unpacklo_epi8(m,m);
            m=_mm_cmpeq_epi32(_mm_unpacklo_epi16(m,m),_mm_setzero_si128());
            _mm_storeu_si128(reinterpret_cast<__m128i*>(dst+i),_mm_and_si128(m,_mm_or_si128(bg,_mm_slli_epi32(ra,16))));
        }
    }
    static Beam head(float t,float a){
        constexpr float pi=3.141592654f,arc=31*pi;
        float d=(t-floorf(t))*2*(218+arc);
        if(d<218)return {31+d,.5f,a,1.f/138};
        d-=218;
        if(d<arc)return {249+31*sinf(d/31),31-31*cosf(d/31),a,1.f/138};
        d-=arc;
        if(d<218)return {249-d,61.5f,a,1.f/138};
        d-=218;
        return {31-31*sinf(d/31),31+31*cosf(d/31),a,1.f/138};
    }
    static float ramp(float t,float v,float m,float stop){
        return t<stop?v+(m-v)*t/stop:(std::max)(0.f,m*(1-t)/(1-stop));
    }
public:
    static bool Contains(float x,float y){return distance(x,y)>=0;}
    float digitDx{},digitDy{};
    ~Artwork(){
        google.Reset();
        if(loader)dw->UnregisterFontFileLoader(loader.Get());
    }
    Artwork()=default;
    Artwork(const Artwork&)=delete;
    Artwork& operator=(const Artwork&)=delete;

    void Prepare(const ToastData& d,int width,int height,int padX,int padY,Byte* pixels,Byte* occupied){
        if(!pixels||!occupied||width<=0||height<=0||!(d.scale>=.5f&&d.scale<=8.f))throw HRESULT(E_INVALIDARG);
        w=width;h=height;ox=padX;oy=padY;s=d.scale;shift=62*s-floorf(62*s+1e-5f);light=(d.flags&1)!=0;
        auto dst=reinterpret_cast<Pixel*>(pixels);
        material(dst,d.tint,(d.flags&8)!=0);
        lettering(d,dst,occupied);
        prepareSpans();
    }

    void Effects(Byte* pixels,const Byte* occupied,float sweep,float hover,float mouseX,float mouseY,float boltPhase){
        auto dst=reinterpret_cast<Pixel*>(pixels);
        Beam beams[3]{};int n=0;
        if(sweep>=0 && sweep<1){
            float a=sat((std::min)(sweep/.12f,(1-sweep)/.22f))*(1-.75f*hover);
            float z=1-sweep;
            float u=.9f*(sweep<.5f?4*sweep*sweep*sweep:1-4*z*z*z);
            if(a>.004f){beams[n++]=head(u,a);beams[n++]=head(u+.5f,a);}
        }
        if(hover>.004f)beams[n++]={mouseX,mouseY,hover,1.f/127.5f};
        int stride=int(ceilf(280*s));
        for(int b=0;b<n;b++)for(int x=0;x<stride;x++){
            float dx=(beams[b].x-(x+.5f)/s)*beams[b].inv;
            horizontal[b][x]=dx*dx;
        }
        int right=(std::min)(w,ox+stride),bottom=(std::min)(h,oy+int(ceilf(62*s)));
        for(int j=(std::max)(0,oy-1);j<bottom;j++){
            float y=(j-oy+.5f+shift)/s;
            auto span=spans[j-oy+1];
            if(j>=oy && span.end-span.begin>=4)
                interior(dst+j*w+ox,occupied+(j-oy)*stride,j,y,span,beams,n);
            for(int i=(std::max)(0,ox);i<right;i++){
                if(i==span.begin && span.end>i)i=span.end;
                if(i>=right)break;
                float x=(i-ox+.5f)/s,d=distance(x,y)*s;
                if(d<-.5f)continue;
                Pixel& out=dst[j*w+i];
                float a=cover(d),base=(a-cover(d-s))*(light?.13f:.085f),rest=1;
                float halo=a-cover(d-1.05f*s),core=a-cover(d-1.1f*s);
                for(int b=0;b<n;b++){
                    auto& p=beams[b];float dx=p.x-x,dy=p.y-y,t=sqrtf(dx*dx+dy*dy)*p.inv;
                    if(t>=1)continue;
                    float peak=.25f*p.a*(light?.666f:.68f);
                    rest*=(1-halo*peak*ramp(t,.85f,.30f,.45f))*(1-core*peak*ramp(t/.48f,1,.22f,.55f));
                }
                auto mix=[&](float bg,float fg){return q(bg*base*rest+fg*(1-rest)+.5f);};
                Byte alpha=mix(255,255);
                out=light?Pixel{mix(42,42),mix(23,34),mix(15,30),alpha}:Pixel{alpha,alpha,alpha,alpha};
            }
        }
        focus(dst,boltPhase);
    }
};
