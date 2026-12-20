// Windows Composition lives only in the short-lived --toast-overlay mode.
#define NOMINMAX
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <windowsx.h>
#include <dwmapi.h>
#pragma comment(lib,"gdi32.lib")
#include <d3d11.h>
#include <d2d1_1.h>
#include <dispatcherqueue.h>
#include <windows.ui.composition.interop.h>
#include <winrt/Windows.Foundation.h>
#include <winrt/Windows.Foundation.Collections.h>
#include <winrt/Windows.System.h>
#include <winrt/Windows.Graphics.Effects.h>
#include <winrt/Windows.Graphics.DirectX.h>
#include <winrt/Windows.UI.Composition.h>
#include <winrt/Windows.UI.Composition.Desktop.h>
#include <algorithm>
#include <vector>
#include <cmath>
#include <chrono>
#include <emmintrin.h>
#include <memory>

struct ToastData {
    const wchar_t *name,*detail,*glyph;
    const unsigned char *font;
    int fontSize,level,tint,flags;
    float scale;
};
#include "Artwork.h"

extern "C" HRESULT __stdcall CreateBlur(IUnknown*,float,float,void**);
namespace toast {
using namespace winrt;
using namespace winrt::Windows::UI::Composition;
namespace abi = ABI::Windows::UI::Composition;
namespace dx = winrt::Windows::Graphics::DirectX;
using winrt::Windows::Foundation::Numerics::float2;
using winrt::Windows::Foundation::Numerics::float3;
using Bytes = std::vector<unsigned char>;
using namespace std::chrono_literals;
constexpr UINT FrameMessage=WM_APP+12;
constexpr int Light=1, Charging=2, Full=4, Solid=8, Game=16, Static=32, Left=64, FromTop=128, FromBottom=256;

struct Engine {
    winrt::Windows::System::DispatcherQueueController queue{nullptr};
    Compositor compositor{nullptr};
    CompositionGraphicsDevice graphics{nullptr};
    Engine() {
        init_apartment(apartment_type::single_threaded);
        DispatcherQueueOptions options{sizeof(options),DQTYPE_THREAD_CURRENT,DQTAT_COM_NONE};
        check_hresult(CreateDispatcherQueueController(options,
            reinterpret_cast<ABI::Windows::System::IDispatcherQueueController**>(put_abi(queue))));
        compositor=Compositor();
        com_ptr<ID3D11Device> d3;
        HRESULT hr=D3D11CreateDevice(nullptr,D3D_DRIVER_TYPE_HARDWARE,nullptr,D3D11_CREATE_DEVICE_BGRA_SUPPORT,
            nullptr,0,D3D11_SDK_VERSION,d3.put(),nullptr,nullptr);
        if(FAILED(hr)) check_hresult(D3D11CreateDevice(nullptr,D3D_DRIVER_TYPE_WARP,nullptr,D3D11_CREATE_DEVICE_BGRA_SUPPORT,
            nullptr,0,D3D11_SDK_VERSION,d3.put(),nullptr,nullptr));
        com_ptr<ID2D1Device> d2;
        check_hresult(D2D1CreateDevice(d3.as<IDXGIDevice>().get(),nullptr,d2.put()));
        check_hresult(compositor.as<abi::ICompositorInterop>()->CreateGraphicsDevice(d2.get(),
            reinterpret_cast<abi::ICompositionGraphicsDevice**>(put_abi(graphics))));
    }
};
static std::unique_ptr<Engine> engine;

struct Layer {
    CompositionDrawingSurface surface{nullptr};
    com_ptr<abi::ICompositionDrawingSurfaceInterop> draw;
    com_ptr<ID2D1Bitmap> bitmap;
    int w=0,h=0,sourcePitch=0,sourceOffset=0;
    void Init(ContainerVisual const& root,int width,int height,int left=0,int top=0,int stride=0) {
        w=width; h=height;
        sourcePitch=4*(stride?stride:w);
        sourceOffset=top*sourcePitch+left*4;
        auto& c=engine->compositor;
        surface=engine->graphics.CreateDrawingSurface({float(w),float(h)},
            dx::DirectXPixelFormat::B8G8R8A8UIntNormalized,dx::DirectXAlphaMode::Premultiplied);
        draw=surface.as<abi::ICompositionDrawingSurfaceInterop>();
        auto v=c.CreateSpriteVisual();
        v.Size({float(w),float(h)});
        v.Offset({float(left),float(top),0});
        v.Brush(c.CreateSurfaceBrush(surface));
        root.Children().InsertAtTop(v);
        bitmap=nullptr;
    }
    void Upload(Bytes const& bytes) {
        POINT p{};
        com_ptr<ID2D1DeviceContext> dc;
        check_hresult(draw->BeginDraw(nullptr,__uuidof(ID2D1DeviceContext),dc.put_void(),&p));
        HRESULT hr=S_OK;
        auto src=bytes.data()+sourceOffset;
        if(!bitmap){
            auto prop=D2D1::BitmapProperties(D2D1::PixelFormat(DXGI_FORMAT_B8G8R8A8_UNORM,D2D1_ALPHA_MODE_PREMULTIPLIED));
            hr=dc->CreateBitmap({UINT(w),UINT(h)},src,sourcePitch,&prop,bitmap.put());
        } else hr=bitmap->CopyFromMemory(nullptr,src,sourcePitch);
        dc->Clear(D2D1::ColorF(0,0.f));
        if(SUCCEEDED(hr)) dc->DrawBitmap(bitmap.get(),D2D1::RectF(float(p.x),float(p.y),float(p.x+w),float(p.y+h)));
        check_hresult(draw->EndDraw());
        check_hresult(hr);
    }
};
static float smooth(float x){x=std::clamp(x,0.f,1.f);return x*x*(3-2*x);}
// Interpolate all four premultiplied channels in parallel. Equal pixels stay exact.
static void Blend(Bytes& out,Bytes const& a,Bytes const& b,float t) {
    int k=int(256*t+.5f);
    __m128i x=_mm_set1_epi16(short(256-k)),y=_mm_set1_epi16(short(k)),zero=_mm_setzero_si128();
    auto mix=[&](__m128i l,__m128i r){
        return _mm_srli_epi16(_mm_add_epi16(_mm_set1_epi16(128),_mm_add_epi16(_mm_mullo_epi16(l,x),_mm_mullo_epi16(r,y))),8);
    };
    size_t i=0;
    for(;i+16<=out.size();i+=16){
        auto l=_mm_loadu_si128((__m128i const*)&a[i]),r=_mm_loadu_si128((__m128i const*)&b[i]);
        auto low=mix(_mm_unpacklo_epi8(l,zero),_mm_unpacklo_epi8(r,zero));
        auto high=mix(_mm_unpackhi_epi8(l,zero),_mm_unpackhi_epi8(r,zero));
        _mm_storeu_si128((__m128i*)&out[i],_mm_packus_epi16(low,high));
    }
    for(;i<out.size();i++)out[i]=(a[i]*(256-k)+b[i]*k+128)>>8;
}

struct Card {
    HWND hwnd{};
    Desktop::DesktopWindowTarget target{nullptr};
    ContainerVisual root{nullptr};
    CompositionEllipseGeometry arc{nullptr};
    CompositionColorBrush ink{nullptr};
    ShapeVisual indicator{nullptr};
    Layer base,fx;
    Artwork art;
    Bytes current,previous,next,effects;
    int w=0,h=0,padX=0,padY=0,flags=0,cycles=0;
    float s=1,hover=0,mx=0,my=0,bolt=0,fromBolt=0,toBolt=0;
    bool inside=false,requested=false,fading=false,closing=false,shown=false;
    double born=0,changed=0,expires=0,moved=0;
    static double Now(){
        return std::chrono::duration<double,std::milli>(std::chrono::steady_clock::now().time_since_epoch()).count();
    }
    int x=0,y=0,startY=0,endY=0;
    HRESULT error=S_OK;

    static void CALLBACK Wait(PTP_CALLBACK_INSTANCE,void* raw,PTP_WORK) {
        auto hwnd=static_cast<HWND>(raw);
        if(FAILED(DwmFlush())) Sleep(16);
        PostMessageW(hwnd,FrameMessage,0,0);

    }
    PTP_WORK work=nullptr;
    void Schedule(){
        if(!requested && shown){requested=true;SubmitThreadpoolWork(work);}
    }
    static LRESULT CALLBACK Procedure(HWND wnd,UINT m,WPARAM wp,LPARAM lp) noexcept {
        auto self=reinterpret_cast<Card*>(GetWindowLongPtrW(wnd,GWLP_USERDATA));
        if(!self)return DefWindowProcW(wnd,m,wp,lp);
        try{return self->Message(m,wp,lp);}
        catch(...){self->error=to_hresult();self->Hide();return 0;}
    }
    bool Contains(int px,int py) const {
        return Artwork::Contains((px-padX+.5f)/s,(py-padY+.5f+fmodf(62*s,1.f))/s);
    }
    void Leave(){
        if(inside){inside=false;expires=Now()+2200;Schedule();}
    }
    // WM_NCHITTEST alone only passes hits through to windows on this thread.
    // Composition draws the card and shadow. USER32 sees a separate alpha mask
    // under the visual, with zero coverage in the padding and rounded corners.
    void InputMask(){
        BITMAPINFO info{};
        auto& bi=info.bmiHeader;
        bi.biSize=sizeof(bi);bi.biWidth=w;bi.biHeight=-h;
        bi.biPlanes=1;bi.biBitCount=32;bi.biCompression=BI_RGB;
        void* raw=nullptr;
        auto map=CreateDIBSection(nullptr,&info,DIB_RGB_COLORS,&raw,nullptr,0);
        if(!map)throw_hresult(E_OUTOFMEMORY);
        auto dc=CreateCompatibleDC(nullptr);
        if(!dc){DeleteObject(map);throw_hresult(E_OUTOFMEMORY);}
        auto prev=SelectObject(dc,map);
        if(!prev){DeleteDC(dc);DeleteObject(map);throw_hresult(E_FAIL);}
        auto pixels=static_cast<DWORD*>(raw);
        std::fill_n(pixels,w*h,0u);
        for(int j=padY-1;j<padY+int(ceilf(62*s));++j)
            for(int i=padX;i<padX+int(ceilf(280*s));++i)
                if(Contains(i,j))pixels[j*w+i]=0x01000000u;
        POINT origin{};SIZE extent{w,h};
        BLENDFUNCTION blend{AC_SRC_OVER,0,255,AC_SRC_ALPHA};
        BOOL ok=UpdateLayeredWindow(hwnd,nullptr,nullptr,&extent,dc,&origin,0,&blend,ULW_ALPHA);
        auto err=GetLastError();
        SelectObject(dc,prev);DeleteDC(dc);DeleteObject(map);
        if(!ok)throw_hresult(err?HRESULT_FROM_WIN32(err):E_FAIL);
    }
    LRESULT Message(UINT m,WPARAM wp,LPARAM lp){
        switch(m){
        case WM_MOUSEACTIVATE:return MA_NOACTIVATE;
        case WM_NCHITTEST:{
            if((flags&Game)||closing)return HTTRANSPARENT;
            POINT p{GET_X_LPARAM(lp),GET_Y_LPARAM(lp)};ScreenToClient(hwnd,&p);
            return Contains(p.x,p.y)?HTCLIENT:HTTRANSPARENT;
        }
        case WM_MOUSEMOVE:
            if(!(flags&Game)&&!closing&&Contains(GET_X_LPARAM(lp),GET_Y_LPARAM(lp))){
                if(!inside){TRACKMOUSEEVENT t{sizeof(t),TME_LEAVE,hwnd,0};TrackMouseEvent(&t);}
                inside=true;mx=(GET_X_LPARAM(lp)-padX)/s;my=(GET_Y_LPARAM(lp)-padY)/s;Schedule();
            }else Leave();
            return 0;
        case WM_MOUSELEAVE:
            Leave();
            return 0;
        case WM_LBUTTONUP:
            if(!(flags&Game)&&Contains(GET_X_LPARAM(lp),GET_Y_LPARAM(lp)))Close();
            return 0;
        case WM_CLOSE:Close();return 0;
        case WM_DPICHANGED:case WM_SETTINGCHANGE:case WM_THEMECHANGED:case WM_DISPLAYCHANGE:
            dirty=true; return 0;
        case WM_TIMER:
            if(wp==2&&closing)Hide();
            else if(wp==1&&!closing&&!inside&&Now()>=expires)Close();
            return 0;
        case FrameMessage:requested=false;if(shown)Frame();return 0;
        }
        return DefWindowProcW(hwnd,m,wp,lp);
    }
    bool dirty=false;
    void Create(){
        if(!engine)engine=std::make_unique<Engine>();
        WNDCLASSW cls{};cls.lpfnWndProc=Procedure;cls.hInstance=GetModuleHandleW(nullptr);
        cls.lpszClassName=L"HaloBattery.ToastGlass";cls.hCursor=LoadCursorW(nullptr,IDC_ARROW);
        RegisterClassW(&cls);
        hwnd=CreateWindowExW(WS_EX_LAYERED|WS_EX_NOACTIVATE|WS_EX_TOOLWINDOW|WS_EX_TOPMOST,
            cls.lpszClassName,L"",WS_POPUP,0,0,1,1,nullptr,nullptr,cls.hInstance,nullptr);
        if(!hwnd)throw_last_error();
        SetWindowLongPtrW(hwnd,GWLP_USERDATA,reinterpret_cast<LONG_PTR>(this));
        work=CreateThreadpoolWork(Wait,hwnd,nullptr);
        if(!work)throw_last_error();
        BOOL enable=TRUE;
        DwmSetWindowAttribute(hwnd,17,&enable,sizeof(enable));
        int corner=1;DwmSetWindowAttribute(hwnd,33,&corner,sizeof(corner));
        check_hresult(engine->compositor.as<abi::Desktop::ICompositorDesktopInterop>()->CreateDesktopWindowTarget(
            hwnd,TRUE,reinterpret_cast<abi::Desktop::IDesktopWindowTarget**>(put_abi(target))));
    }
    ~Card(){
        if(work){WaitForThreadpoolWorkCallbacks(work,TRUE);CloseThreadpoolWork(work);}
        if(hwnd){SetWindowLongPtrW(hwnd,GWLP_USERDATA,0);DestroyWindow(hwnd);}
    }
    void Hide(){
        KillTimer(hwnd,1);KillTimer(hwnd,2);ShowWindow(hwnd,SW_HIDE);
        SetWindowPos(hwnd,HWND_NOTOPMOST,0,0,0,0,SWP_NOMOVE|SWP_NOSIZE|SWP_NOACTIVATE);
        shown=closing=inside=false;
    }
    void Close(){
        if(closing||!shown)return;
        if(flags&Static){Hide();return;}
        closing=true;KillTimer(hwnd,1);
        Motion(false);SetTimer(hwnd,2,180,nullptr);
    }
    void Glass(){
        auto& c=engine->compositor;
        winrt::Windows::Graphics::Effects::IGraphicsEffect effect{nullptr};
        CompositionEffectSourceParameter screen(L"screen");
        check_hresult(CreateBlur((IUnknown*)get_abi(screen),26*s,flags&Light?1.7f:1.65f,put_abi(effect)));
        auto brush=c.CreateEffectFactory(effect).CreateBrush();
        brush.SetSourceParameter(L"screen",c.CreateHostBackdropBrush());
        auto v=c.CreateSpriteVisual();
        v.Size({280*s,62*s});v.Offset({float(padX),float(padY)-fmodf(62*s,1.f),0});
        auto mask=c.CreateRoundedRectangleGeometry();mask.Size(v.Size());mask.CornerRadius({31*s,31*s});
        v.Clip(c.CreateGeometricClip(mask));v.Brush(brush);root.Children().InsertAtTop(v);
    }
    void Build(){
        auto& c=engine->compositor;
        // Allow at least three sigma for the 19 DIP shadow shifted down 14 DIP.
        padX=int(ceilf(60*s));padY=int(ceilf(52*s));
        w=int(ceilf(280*s))+2*padX;h=int(ceilf(62*s))+padY+int(ceilf(76*s));
        InputMask();
        root=c.CreateContainerVisual();root.Size({float(w),float(h)});
        root.CenterPoint({padX+140*s,padY+31*s,0});
        if(!(flags&Solid)){
            try{Glass();}
            catch(winrt::hresult_error const&){flags|=Solid;}
        }
        base.Init(root,w,h);
        indicator=c.CreateShapeVisual();indicator.Size(root.Size());
        indicator.Properties().InsertScalar(L"Pulse",1);
        indicator.Properties().InsertScalar(L"Strength",0);
        arc=c.CreateEllipseGeometry();arc.Center({padX+249*s,padY+31*s-fmodf(62*s,1.f)});
        arc.Radius({18*s,18*s});arc.TrimEnd(0);
        auto stroke=c.CreateSpriteShape(arc);
        ink=c.CreateColorBrush();stroke.StrokeBrush(ink);stroke.StrokeThickness(2.6f*s);
        stroke.StrokeStartCap(CompositionStrokeCap::Round);stroke.StrokeEndCap(CompositionStrokeCap::Round);
        indicator.Shapes().Append(stroke);
        root.Children().InsertAtTop(indicator);
        // Only the static base contains the outer shadows. Keep one transparent
        // texel around the moving artwork for bilinear filtering during motion,
        // including the fractional top row at non-integral DPI.
        fx.Init(root,int(ceilf(280*s))+2,int(ceilf(62*s))+3,padX-1,padY-2,w);
        effects.resize(w*h*4);
    }
    void Motion(bool enter){
        auto& c=engine->compositor;
        auto ease=enter?c.CreateCubicBezierEasingFunction({.22f,1.42f},{.36f,1}):c.CreateCubicBezierEasingFunction({.4f,0},{1,1});
        auto a=c.CreateScalarKeyFrameAnimation();
        auto offset=c.CreateVector3KeyFrameAnimation(),scale=c.CreateVector3KeyFrameAnimation();
        auto duration=enter?1100ms:180ms;
        a.Duration(duration);offset.Duration(duration);scale.Duration(duration);
        float end=enter?.62f:1;
        float3 zero{},one{1,1,1};
        float3 delta=(flags&(FromTop|FromBottom))
            ? float3{0,(flags&FromTop?-32.f:32.f)*s,0}
            : float3{(flags&Left?-64.f:64.f)*s,0,0};
        if(enter){
            a.InsertKeyFrame(0,0);offset.InsertKeyFrame(0,delta);scale.InsertKeyFrame(0,{.91f,.91f,1});
            a.InsertKeyFrame(1,1);offset.InsertKeyFrame(1,zero);scale.InsertKeyFrame(1,one);
        } else {
            a.InsertExpressionKeyFrame(0,L"this.StartingValue");
            offset.InsertExpressionKeyFrame(0,L"this.StartingValue");
            scale.InsertExpressionKeyFrame(0,L"this.StartingValue");
        }
        a.InsertKeyFrame(end,enter?1.f:0.f,ease);
        offset.InsertKeyFrame(end,enter?zero:delta,ease);
        scale.InsertKeyFrame(end,enter?one:float3{.97f,.97f,1},ease);
        root.StartAnimation(L"Opacity",a);root.StartAnimation(L"Offset",offset);root.StartAnimation(L"Scale",scale);
    }
    void Ring(int level,bool change,bool animate){
        bool light=flags&Light;
        // Match IconRenderer.ArcColor and Devices in both themes. The wash keeps its own palette.
        int rgb=(flags&(Full|Charging))?0x10C450:
            level<=10?(light?0xdc2626:0xef4444):level<=20?(light?0xd97706:0xf59e0b):(light?0x1f2937:0xe5e7eb);
        winrt::Windows::UI::Color color{255,BYTE(rgb>>16),BYTE(rgb>>8),BYTE(rgb)};
        float length=std::clamp(level/100.f,0.f,1.f);
        if(!animate){
            arc.StopAnimation(L"TrimEnd");ink.StopAnimation(L"Color");indicator.StopAnimation(L"Opacity");
            arc.TrimEnd(length);ink.Color(color);indicator.Opacity(level>0?1.f:0.f);
            if(flags&Static)return;
        }
        auto& c=engine->compositor;
        auto ease=c.CreateCubicBezierEasingFunction({1.f/3,0},{2.f/3,1});
        if(animate){
            auto fill=c.CreateScalarKeyFrameAnimation();fill.Duration(change?230ms:720ms);
            fill.InsertExpressionKeyFrame(0,L"this.StartingValue");
            fill.InsertKeyFrame(1,length,change?ease:c.CreateCubicBezierEasingFunction({.22f,1},{.36f,1}));
            arc.StartAnimation(L"TrimEnd",fill);
            if(change){
                auto tint=c.CreateColorKeyFrameAnimation();tint.Duration(230ms);
                tint.InterpolationColorSpace(CompositionColorSpace::Rgb);
                tint.InsertExpressionKeyFrame(0,L"this.StartingValue");tint.InsertKeyFrame(1,color,ease);
                ink.StartAnimation(L"Color",tint);
            }else ink.Color(color);
        }
        auto props=indicator.Properties();
        props.StopAnimation(L"Pulse");props.StopAnimation(L"Strength");
        auto alpha=c.CreateScalarKeyFrameAnimation();
        alpha.InsertExpressionKeyFrame(0,L"this.StartingValue");
        if(level>0&&(flags&Charging)&&!(flags&Full)){
            // Hover can extend the notification indefinitely. The compositor owns
            // the repeating beat even when no CPU glint/transition is scheduled.
            props.InsertScalar(L"Pulse",1);props.InsertScalar(L"Strength",0);
            auto beat=c.CreateScalarKeyFrameAnimation();
            beat.Duration(3000ms);beat.IterationBehavior(AnimationIterationBehavior::Forever);
            auto linear=c.CreateLinearEasingFunction();
            for(int i=0;i<=60;i++){
                float phase=i/60.f;
                float breath=.12f+.88f*powf(.5f+.5f*cosf(phase*6.2831853f),.7f);
                beat.InsertKeyFrame(phase,breath,linear);
            }
            auto gain=c.CreateScalarKeyFrameAnimation();
            gain.DelayTime(change?230ms:720ms);gain.Duration(490ms);
            gain.InsertKeyFrame(0,0);gain.InsertKeyFrame(1,1,ease);
            props.StartAnimation(L"Pulse",beat);
            props.StartAnimation(L"Strength",gain);
            auto pulse=c.CreateExpressionAnimation(L"1.0 + p.Strength * (p.Pulse - 1.0)");
            pulse.SetReferenceParameter(L"p",props);
            indicator.StartAnimation(L"Opacity",pulse);
            return;
        }else{alpha.Duration(230ms);alpha.InsertKeyFrame(1,level>0?1.f:0.f,ease);}
        indicator.StartAnimation(L"Opacity",alpha);
    }
    void Frame(){
        auto now=Now();
        float t=std::min(1.f,float(now-changed)/230);
        if(fading){
            Blend(current,previous,next,smooth(t));base.Upload(current);
            if(t>=1){fading=false;previous.clear();next.clear();}
        }
        bolt=fromBolt+(toBolt-fromBolt)*t;
        float phase=float(now-born)/2200;
        bool sweeping=phase<cycles && !(flags&Static);
        float dest=inside?1.f:0.f;
        hover+=.2f*(dest-hover);
        if(fabsf(dest-hover)<.003f || (flags&Static))hover=dest;
        if(moved){
            float u=std::min(1.f,float(now-moved)/230);
            y=startY+int(roundf((endY-startY)*smooth(u)));
            SetWindowPos(hwnd,nullptr,x,y,0,0,SWP_NOACTIVATE|SWP_NOSIZE|SWP_NOZORDER);
            if(u>=1)moved=0;
        }
        std::fill_n(effects.data()+size_t(padY-2)*w*4,size_t(fx.h)*w*4,0);
        art.Effects(effects.data(),current.data()+size_t(w)*h*4,sweeping?phase-floorf(phase):-1,hover,mx,my,bolt);
        fx.Upload(effects);
        if(sweeping||moved||fading||hover!=dest||bolt!=toBolt)Schedule();
    }
    void Style(int bits){
        flags=bits;
        auto ex=GetWindowLongPtrW(hwnd,GWL_EXSTYLE);
        SetWindowLongPtrW(hwnd,GWL_EXSTYLE,(flags&Game)?ex|WS_EX_TRANSPARENT:ex&~WS_EX_TRANSPARENT);
        if(flags&Game){if(inside)expires=Now()+2200;inside=false;hover=0;}
    }
    void Move(int left,int top,bool animate){
        x=left-padX;int dest=top-padY;
        if(animate && shown && !(flags&Static) && dest!=endY){
            startY=y;endY=dest;moved=Now();Schedule();return;
        }
        y=endY=dest;moved=0;
        SetWindowPos(hwnd,HWND_TOPMOST,x,y,w,h,SWP_NOACTIVATE|SWP_SHOWWINDOW);
    }
    void Present(ToastData const& data,int left,int top,bool refresh){
        bool enter=!shown||closing;
        bool rebuild=enter || s!=data.scale || ((data.flags^flags)&(Light|Solid|Static));
        s=data.scale;Style(data.flags);
        if(rebuild)Build();
        auto now=Now();
        if(enter){born=now;inside=false;hover=0;moved=0;}
        if(!refresh||enter)expires=now+4800;
        cycles=data.level>=0&&data.level<=14&&!(flags&Charging)?2:1;
        // Interpolate the caption mask alongside the premultiplied pixels so
        // both sides of a dissolve always occlude the moving background grain.
        next.assign(size_t(w)*h*4+size_t(ceilf(280*s))*size_t(ceilf(62*s)),0);
        auto rasterData=data;
        rasterData.flags=flags;
        art.Prepare(rasterData,w,h,padX,padY,next.data(),next.data()+size_t(w)*h*4);
        fading=!rebuild&&!refresh&&!(flags&Static);
        if(fading)previous=current;
        else{current.swap(next);base.Upload(current);}
        toBolt=(flags&Charging)&&!(flags&Full)&&data.level!=100?1.f:0.f;
        fromBolt=flags&Static?toBolt:enter?0:bolt;
        changed=Now();
        Ring(data.level,!enter,!refresh&&!(flags&Static));
        closing=false;shown=true;
        Frame();
        if(enter&&!(flags&Static))Motion(true);
        if(rebuild)target.Root(root);
        Move(left,top,false);
        KillTimer(hwnd,2);SetTimer(hwnd,1,40,nullptr);
        dirty=false;
    }
};
}
#define API extern "C" __declspec(dllexport)
API HRESULT __stdcall ToastPresent(toast::Card** slot,ToastData const* data,int left,int top,int refresh) noexcept {
    try{
        if(!*slot){auto c=std::make_unique<toast::Card>();c->Create();*slot=c.release();}
        (*slot)->Present(*data,left,top,refresh!=0);return S_OK;
    } catch(HRESULT hr){return hr;}catch(...){return winrt::to_hresult();}
}
API int __stdcall ToastState(toast::Card* c,HWND* hwnd,float* dx,float* dy) noexcept {
    *hwnd=c->hwnd;*dx=c->art.digitDx;*dy=c->art.digitDy;
    return (c->shown?1:0)|(c->closing?2:0)|(c->dirty?4:0)|(FAILED(c->error)?8:0)|
        (IsWindowVisible(c->hwnd)?16:0)|((GetWindowLongPtrW(c->hwnd,GWL_EXSTYLE)&WS_EX_TOPMOST)?32:0);
}
API void __stdcall ToastMove(toast::Card* c,int left,int top) noexcept {c->Move(left,top,true);}
API void __stdcall ToastClose(toast::Card* c) noexcept {try{c->Close();}catch(...){c->Hide();}}
API void __stdcall ToastFree(toast::Card* c) noexcept {delete c;}
API void __stdcall ToastShutdown() noexcept {
    if(!toast::engine)return;
    try{
        // Release all WinRT objects on their owner before the CRT/DLL teardown.
        auto queue=toast::engine->queue;
        toast::engine->graphics=nullptr;
        toast::engine->compositor.Close();
        toast::engine.reset();
        auto stopped=queue.ShutdownQueueAsync();
        auto limit=GetTickCount64()+1500;
        while(stopped.Status()==winrt::Windows::Foundation::AsyncStatus::Started&&GetTickCount64()<limit){
            MSG msg;
            while(PeekMessageW(&msg,nullptr,0,0,PM_REMOVE)){
                TranslateMessage(&msg);DispatchMessageW(&msg);
            }
            MsgWaitForMultipleObjectsEx(0,nullptr,10,QS_ALLINPUT,MWMO_INPUTAVAILABLE);
        }
    }catch(...){toast::engine.reset();}
    RoUninitialize();
}
