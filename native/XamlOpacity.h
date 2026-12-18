#pragma once
// The small subset of the documented Windows.UI.Xaml WinRT ABI needed here.
// Names/ordering follow Windows SDK windows.ui.xaml.h, Windows 11 x64.
// Only a weak reference survives a deactivation, never a live UI tree.
namespace xaml {
const GUID ui={0x676d0be9,0xb65c,0x41c6,{0xba,0x40,0x58,0xcf,0x87,0xf2,0x01,0xc1}};
const GUID dep={0x5c526665,0xf60e,0x4912,{0xaf,0x59,0x5f,0xe0,0x68,0x0f,0x08,0x9d}};
const GUID weakSrc={0x38,0,0,{0xc0,0,0,0,0,0,0,0x46}};
const GUID uiStat={0x58d3573b,0xf52c,0x45be,{0x98,0x8b,0xa5,0x86,0x95,0x64,0x87,0x3c}};
const GUID depStat={0x49e5f28f,0x8259,0x4d5c,{0xaa,0xe0,0x83,0xd5,0x6d,0xbb,0x68,0xd9}};
struct Weak: IUnknown {
    virtual HRESULT STDMETHODCALLTYPE Resolve(REFIID,IInspectable**)=0;
};
struct Source: IUnknown {
    virtual HRESULT STDMETHODCALLTYPE GetWeakReference(Weak**)=0;
};
struct UI: IInspectable {
    virtual HRESULT STDMETHODCALLTYPE get_DesiredSize(void*)=0;
    virtual HRESULT STDMETHODCALLTYPE get_AllowDrop(BYTE*)=0;
    virtual HRESULT STDMETHODCALLTYPE put_AllowDrop(BYTE)=0;
    virtual HRESULT STDMETHODCALLTYPE get_Opacity(double*)=0;
    virtual HRESULT STDMETHODCALLTYPE put_Opacity(double)=0;
};
struct Dependency: IInspectable {
    virtual HRESULT STDMETHODCALLTYPE GetValue(IInspectable*,IInspectable**)=0;
    virtual HRESULT STDMETHODCALLTYPE SetValue(IInspectable*,IInspectable*)=0;
    virtual HRESULT STDMETHODCALLTYPE ClearValue(IInspectable*)=0;
    virtual HRESULT STDMETHODCALLTYPE ReadLocalValue(IInspectable*,IInspectable**)=0;
};
struct UIStatics: IInspectable {
#define MEMBER(name) virtual HRESULT STDMETHODCALLTYPE get_##name(IInspectable**)=0
    MEMBER(KeyDownEvent); MEMBER(KeyUpEvent); MEMBER(PointerEnteredEvent);
    MEMBER(PointerPressedEvent); MEMBER(PointerMovedEvent); MEMBER(PointerReleasedEvent);
    MEMBER(PointerExitedEvent); MEMBER(PointerCaptureLostEvent); MEMBER(PointerCanceledEvent);
    MEMBER(PointerWheelChangedEvent); MEMBER(TappedEvent); MEMBER(DoubleTappedEvent);
    MEMBER(HoldingEvent); MEMBER(RightTappedEvent); MEMBER(ManipulationStartingEvent);
    MEMBER(ManipulationInertiaStartingEvent); MEMBER(ManipulationStartedEvent);
    MEMBER(ManipulationDeltaEvent); MEMBER(ManipulationCompletedEvent);
    MEMBER(DragEnterEvent); MEMBER(DragLeaveEvent); MEMBER(DragOverEvent); MEMBER(DropEvent);
    MEMBER(AllowDropProperty); MEMBER(OpacityProperty);
#undef MEMBER
};
struct DPStatics: IInspectable {
    virtual HRESULT STDMETHODCALLTYPE get_UnsetValue(IInspectable**)=0;
};
template<typename T> inline void drop(T*& p){
    T* v=p; p=nullptr;if(v)v->Release();
}
inline HRESULT statics(const wchar_t* name,REFIID id,void** out){
    HSTRING hs=nullptr;
    HRESULT r=WindowsCreateString(name,(UINT32)wcslen(name),&hs);
    if(SUCCEEDED(r))r=RoGetActivationFactory(hs,id,out);
    if(hs)WindowsDeleteString(hs);
    return r;
}
inline bool sameObject(IInspectable* a,IInspectable* b){
    if(a==b)return true;if(!a || !b)return false;
    IUnknown *x=nullptr,*y=nullptr;
    a->QueryInterface(IID_IUnknown,(void**)&x);
    b->QueryInterface(IID_IUnknown,(void**)&y);
    bool same=x && x==y;drop(x);drop(y);return same;
}
}
struct Element {
    xaml::Weak* weak=nullptr;
    xaml::UI* live=nullptr;
    xaml::Dependency* obj=nullptr;
    IInspectable *property=nullptr,*localValue=nullptr;
    bool modified=false;
    double before=1;
    bool known()const{return weak!=nullptr;}
    HRESULT capture(IInspectable* e){
        xaml::Source* src=nullptr;
        HRESULT hr=e->QueryInterface(xaml::weakSrc,(void**)&src);
        if(SUCCEEDED(hr) && src)hr=src->GetWeakReference(&weak);
        xaml::drop(src);
        return weak?S_OK:FAILED(hr)?hr:E_NOINTERFACE;
    }
    HRESULT snapshot(){
        if(!weak || live)return E_UNEXPECTED;
        HRESULT hr=weak->Resolve(xaml::ui,(IInspectable**)&live);
        if(FAILED(hr) || !live)return FAILED(hr)?hr:E_POINTER;
        hr=live->get_Opacity(&before);
        if(FAILED(hr)) return hr;
        hr=live->QueryInterface(xaml::dep,(void**)&obj);
        if(FAILED(hr))return hr;
        xaml::UIStatics* ui=nullptr;
        xaml::DPStatics* dp=nullptr;
        IInspectable* unset=nullptr;
        hr=xaml::statics(L"Windows.UI.Xaml.UIElement",xaml::uiStat,(void**)&ui);
        if(SUCCEEDED(hr))hr=ui->get_OpacityProperty(&property);
        xaml::drop(ui);
        if(SUCCEEDED(hr))hr=xaml::statics(L"Windows.UI.Xaml.DependencyProperty",xaml::depStat,(void**)&dp);
        if(SUCCEEDED(hr))hr=dp->get_UnsetValue(&unset);
        xaml::drop(dp);
        if(SUCCEEDED(hr))hr=obj->ReadLocalValue(property,&localValue);
        if(SUCCEEDED(hr) && xaml::sameObject(localValue,unset)) xaml::drop(localValue);
        xaml::drop(unset);return hr;
    }
    HRESULT hide(){
        if(!live || !property)return E_POINTER;
        if(before==0.)return S_OK;
        modified=true;return live->put_Opacity(0.);
    }
    bool transparent(){
        double d=1;
        return live && SUCCEEDED(live->get_Opacity(&d)) && d==0.;
    }
    HRESULT restore(){
        HRESULT hr=S_OK;
        if(modified && live && obj && property){
            double now=-1;
            hr=live->get_Opacity(&now);
            // Leave any intervening external value alone.
            if(SUCCEEDED(hr) && now==0.){
                hr=localValue?obj->SetValue(property,localValue):obj->ClearValue(property);
                if(SUCCEEDED(hr)){
                    hr=live->get_Opacity(&now);
                    if(SUCCEEDED(hr) && now!=before)hr=E_FAIL;
                }
            }
            if(FAILED(hr))return hr;
        }
        modified=false;
        xaml::drop(localValue);xaml::drop(property);xaml::drop(obj);xaml::drop(live);
        return hr;
    }
};
