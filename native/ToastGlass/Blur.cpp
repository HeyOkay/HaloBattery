#include <windows.h>
#include <wrl.h>
#include <wrl/wrappers/corewrappers.h>
#include <windows.graphics.effects.interop.h>
#include <windows.ui.composition.h>
#include <initguid.h>
#include <d2d1effects.h>
using namespace Microsoft::WRL;
using namespace Microsoft::WRL::Wrappers;
using namespace ABI::Windows::Graphics::Effects;
using namespace ABI::Windows::Foundation;

class Blur final : public RuntimeClass<RuntimeClassFlags<WinRtClassicComMix>, IGraphicsEffect, IGraphicsEffectSource, IGraphicsEffectD2D1Interop, FtmBase> {
    InspectableClass(L"HaloBattery.ToastBlur",BaseTrust);
public:
    ComPtr<IGraphicsEffectSource> source;
    float sigma = 16;bool sat=false;
    HRESULT STDMETHODCALLTYPE get_Name(HSTRING* out) override { return WindowsCreateString(sat?L"Tone":L"Blur",4,out); }
    HRESULT STDMETHODCALLTYPE put_Name(HSTRING) override { return S_OK; }
    HRESULT STDMETHODCALLTYPE GetEffectId(GUID* out) override { *out=sat?CLSID_D2D1Saturation:CLSID_D2D1GaussianBlur;return S_OK; }
    HRESULT STDMETHODCALLTYPE GetNamedPropertyMapping(LPCWSTR,UINT*,GRAPHICS_EFFECT_PROPERTY_MAPPING*) override { return E_INVALIDARG; }
    HRESULT STDMETHODCALLTYPE GetPropertyCount(UINT* out) override { *out=sat?1:3;return S_OK; }
    HRESULT STDMETHODCALLTYPE GetProperty(UINT n,IPropertyValue** out) override {
        ComPtr<IPropertyValueStatics> values;
        auto hr=RoGetActivationFactory(HStringReference(RuntimeClass_Windows_Foundation_PropertyValue).Get(),IID_PPV_ARGS(&values));
        if(FAILED(hr))return hr;
        ComPtr<IInspectable> box;
        hr=n==0?values->CreateSingle(sigma,&box):values->CreateUInt32(1,&box);
        return FAILED(hr)?hr:box.CopyTo(out);
    }
    HRESULT STDMETHODCALLTYPE GetSource(UINT n,IGraphicsEffectSource** out) override { return n?E_INVALIDARG:source.CopyTo(out); }
    HRESULT STDMETHODCALLTYPE GetSourceCount(UINT* out) override { *out=1;return S_OK; }
};
extern "C" __declspec(dllexport) HRESULT __stdcall CreateBlur(IUnknown* input,float sigma,float saturation,IGraphicsEffect** output){
    auto effect=Make<Blur>();
    if(!effect)return E_OUTOFMEMORY;
    effect->sigma=sigma;
    auto hr=input->QueryInterface(IID_PPV_ARGS(&effect->source));
    if(FAILED(hr))return hr;
    auto chroma=Make<Blur>();
    if(!chroma)return E_OUTOFMEMORY;
    chroma->sat=true;chroma->sigma=saturation;
    hr=effect.As(&chroma->source);
    return FAILED(hr)?hr:chroma.CopyTo(output);
}
