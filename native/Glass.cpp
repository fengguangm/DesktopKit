// DesktopKit: Windows 11 single-monitor XAML taskbar appearance experiment.
// x64 only. No arbitrary XAML selector, target process, script or payload.
#define WIN32_LEAN_AND_MEAN
#define UNICODE
#define _UNICODE
#include <windows.h>
#include <ole2.h>
#include <ocidl.h>
#include <roapi.h>
#include <winstring.h>
#include <initguid.h>
#include <xamlom.h>
#include <wchar.h>
#include <stdint.h>
#include "XamlOpacity.h"

namespace {
const GUID GlassClass = {0x0b2fe9e6,0x6fd7,0x4204,{0xa9,0x93,0x65,0x36,0x38,0x04,0xdd,0x61}};
const wchar_t bridge[] = L"DesktopKit.Glass.Taskbar.0B2FE9E6.v1";
const UINT Query=WM_APP+321, Enable=WM_APP+322, Disable=WM_APP+323;
enum State { Searching=1, Ready=2, Active=3, Sleeping=4, Recovered=5,
             Missing=10, Ambiguous=11, NotCallable=12, LostTarget=13,
             UnsubFailed=14, WriteFailed=15, RestoreFailed=16, Fault=17, Denied=18 };
HINSTANCE self;
HWND gate;
HANDLE owner;
volatile LONG scanStarted, finished, stage=Searching;
volatile LONG matchCount[2];
IXamlDiagnostics* diagnostics;
IVisualTreeService* service;
Element elements[2];
DWORD targetThread;
InstanceHandle parentPair;
DWORD ownerId;
bool busy;
// Counters only; the explorer component never consumes data from the mapping.
struct Trace { volatile LONG phase, advised, count, background, fill, stroke, error, uiThread, scans, applied, restored, ownerGone, frames, names, rectangles, skipped; };
Trace local;
Trace* trace=&local;
HANDLE traceHandle=nullptr;
void state(LONG n) { InterlockedExchange(&stage,n); InterlockedExchange(&trace->phase,n); }
void note(HRESULT err) { InterlockedExchange(&trace->error,err); }
void fault() { note(E_UNEXPECTED); state(Fault); }
void openTrace(){
    wchar_t name[96];
    swprintf_s(name,96,L"Local\\DesktopKit.Glass.%lu.0B2FE9E6",GetCurrentProcessId());
    HANDLE map=CreateFileMappingW(INVALID_HANDLE_VALUE,nullptr,PAGE_READWRITE,0,4096,name);
    if(map) {
        void* data=MapViewOfFile(map,FILE_MAP_WRITE,0,0,4096);
        if(data) {
            traceHandle=map; // Keep the name available to subsequent controller processes.
            trace=static_cast<Trace*>(data);
            ZeroMemory(trace,sizeof(Trace));
        } else CloseHandle(map);
    }
}
bool shellProcess(){
    DWORD pid=0;
    HWND tray=FindWindowW(L"Shell_TrayWnd",nullptr);
    if(!tray || !GetWindowThreadProcessId(tray,&pid) || pid!=GetCurrentProcessId()) return false;
    wchar_t expected[MAX_PATH], path[MAX_PATH];
    UINT n=GetWindowsDirectoryW(expected,MAX_PATH);
    return n && n<MAX_PATH-15 && !wcscat_s(expected,MAX_PATH,L"\\explorer.exe") &&
        GetModuleFileNameW(nullptr,path,MAX_PATH) && !_wcsicmp(expected,path);
}
HANDLE checkOwner(DWORD pid){
    if(!pid || pid==GetCurrentProcessId()) return nullptr;
    HANDLE h=OpenProcess(SYNCHRONIZE|PROCESS_QUERY_LIMITED_INFORMATION,FALSE,pid);
    if(!h) return nullptr;
    wchar_t path[MAX_PATH],expected[MAX_PATH];
    DWORD n=MAX_PATH;
    DWORD k=GetModuleFileNameW(self,expected,MAX_PATH);
    wchar_t* slash=(k && k<MAX_PATH) ? wcsrchr(expected,L'\\') : nullptr;
    if(slash && !wcscpy_s(slash+1,MAX_PATH-(slash+1-expected),L"DesktopKit.exe") &&
       QueryFullProcessImageNameW(h,0,path,&n) && !_wcsicmp(path,expected) &&
       WaitForSingleObject(h,0)==WAIT_TIMEOUT) return h;
    CloseHandle(h);return nullptr;
}
bool restore(bool lost){
    bool ok=true;
    for(int i=1;i>=0;--i){
        HRESULT hr=elements[i].restore();
        if(FAILED(hr)){ok=false;note(hr);}
    }
    if(!ok){state(RestoreFailed);return false;}
    if(owner){
        KillTimer(gate,1);
        CloseHandle(owner);owner=nullptr;ownerId=0;
        InterlockedIncrement(&trace->restored);
        if(lost) InterlockedIncrement(&trace->ownerGone);
    }
    state(lost?Recovered:Sleeping);
    return true;
}
LONG run(UINT msg,DWORD pid){
    if(!finished || busy) return Searching;
    if(owner && WaitForSingleObject(owner,0)!=WAIT_TIMEOUT){
        busy=true;
        restore(true);
        busy=false;
    }
    if(msg==Query) {
        if(stage==Active && (!elements[0].transparent() || !elements[1].transparent())) return WriteFailed;
        return stage;
    }
    if(msg==Disable){
        if(owner && ownerId==pid){
            busy=true;restore(false);busy=false;
        }
        return stage;
    }
    if(msg!=Enable) return stage;
    if(owner) return ownerId==pid?stage:Denied;
    if(stage!=Ready && stage!=Sleeping && stage!=Recovered) return stage;
    if(!shellProcess() || GetModuleHandleW(L"ExplorerTAP.dll"))return Denied;
    HANDLE next=checkOwner(pid);
    if(!next)return Denied;
    busy=true;
    owner=next;ownerId=pid;
    // The timer is live only while the style is held. No periodic writes.
    HRESULT hr=SetTimer(gate,1,700,nullptr)?S_OK:E_FAIL;
    if(SUCCEEDED(hr))hr=elements[0].snapshot();
    if(SUCCEEDED(hr))hr=elements[1].snapshot();
    if(SUCCEEDED(hr))hr=elements[0].hide();
    if(SUCCEEDED(hr))hr=elements[1].hide();
    if(SUCCEEDED(hr) && (!elements[0].transparent() || !elements[1].transparent()))hr=E_FAIL;
    LONG result=Active;
    if(FAILED(hr)){
        note(hr);
        result=restore(false)?WriteFailed:RestoreFailed;
    }else{
        InterlockedIncrement(&trace->applied); state(Active);
    }
    busy=false;
    return result;
}
LRESULT CALLBACK windowProc(HWND w,UINT msg,WPARAM wp,LPARAM lp){
    __try{
        if(msg==WM_CLOSE) return 0;
        if(msg==WM_TIMER && wp==1){
            if(!busy && owner && WaitForSingleObject(owner,0)!=WAIT_TIMEOUT){
                busy=true;restore(true);busy=false;
            }
            return 0;
        }
        if(msg==Query || msg==Enable || msg==Disable)return run(msg,(DWORD)wp);
        if(msg==WM_DESTROY && owner && !busy){busy=true;restore(true);busy=false;}
    }__except(EXCEPTION_EXECUTE_HANDLER){
        busy=false;fault();return Fault;
    }
    return DefWindowProcW(w,msg,wp,lp);
}
void buildGate(){
    if(gate)return;
    WNDCLASSW wc={};wc.lpfnWndProc=windowProc;wc.hInstance=self;wc.lpszClassName=bridge;
    if(!RegisterClassW(&wc) && GetLastError()!=ERROR_CLASS_ALREADY_EXISTS){state(NotCallable);return;}
    gate=CreateWindowExW(0,bridge,L"",0,0,0,0,0,HWND_MESSAGE,nullptr,self,nullptr);
    if(!gate)state(NotCallable);
}

// Track only the TaskbarBackground subtree. No titles, text, screens or input.
struct Node { InstanceHandle handle; int depth; };
Node nodes[2048];
int nodeCount=0;
SRWLOCK treeLock=SRWLOCK_INIT;
bool eq(PCWSTR a,PCWSTR b){return a && wcscmp(a,b)==0;}
void scan(ParentChildRelation rel,VisualElement item,VisualMutationType op){
    if(op!=Add || finished || !item.Handle)return;
    InterlockedIncrement(&trace->count);
    int depth=-1;
    if(eq(item.Name,L"BackgroundFill")||eq(item.Name,L"BackgroundStroke"))InterlockedIncrement(&trace->names);
    if(eq(item.Type,L"Windows.UI.Xaml.Shapes.Rectangle"))InterlockedIncrement(&trace->rectangles);
    if(eq(item.Type,L"Taskbar.TaskbarBackground") || eq(item.Type,L"TaskbarBackground")){
        depth=0;InterlockedIncrement(&trace->background);
    }else if(eq(item.Type,L"Taskbar.TaskbarFrame") || eq(item.Type,L"TaskbarFrame")){
        depth=0;InterlockedIncrement(&trace->frames);
    }else{
        for(int i=nodeCount-1;i>=0;--i)if(nodes[i].handle==rel.Parent){depth=nodes[i].depth+1;break;}
    }
    if(depth<0 || depth>8)return;
    if(nodeCount<2048)nodes[nodeCount++]={item.Handle,depth};
    int slot=eq(item.Name,L"BackgroundFill")?0:eq(item.Name,L"BackgroundStroke")?1:-1;
    if(slot<0 || !(eq(item.Type,L"Windows.UI.Xaml.Shapes.Rectangle")||eq(item.Type,L"Rectangle")))return;
    LONG n=InterlockedIncrement(&matchCount[slot]);
    InterlockedExchange(slot?&trace->stroke:&trace->fill,n);
    if(n!=1 || (parentPair && parentPair!=rel.Parent) ||
       (targetThread && targetThread!=GetCurrentThreadId())){state(Ambiguous);return;}
    targetThread=GetCurrentThreadId();trace->uiThread=targetThread;
    parentPair=rel.Parent;
    IInspectable* instance=nullptr;
    HRESULT hr=diagnostics->GetIInspectableFromHandle(item.Handle,&instance);
    if(SUCCEEDED(hr) && instance) {
        hr=elements[slot].capture(instance);
        instance->Release();
    }else hr=E_NOINTERFACE;
    if(FAILED(hr)){note(hr);state(NotCallable);return;}
    buildGate();
}
class Listener final:public IVisualTreeServiceCallback2 {
public:
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID iid,void** out) override{
        if(!out)return E_POINTER;*out=nullptr;
        if(iid!=IID_IUnknown && iid!=IID_IVisualTreeServiceCallback && iid!=IID_IVisualTreeServiceCallback2)return E_NOINTERFACE;
        *out=static_cast<IVisualTreeServiceCallback*>(this);AddRef();return S_OK;
    }
    ULONG STDMETHODCALLTYPE AddRef() override {return 2;}
    ULONG STDMETHODCALLTYPE Release() override {return 1;}
    HRESULT STDMETHODCALLTYPE OnElementStateChanged(InstanceHandle,VisualElementState,LPCWSTR) override{return S_OK;}
    HRESULT STDMETHODCALLTYPE OnVisualTreeChange(ParentChildRelation rel,VisualElement item,VisualMutationType change) override {
        if(finished)return S_OK;
        if(!TryAcquireSRWLockExclusive(&treeLock)){InterlockedIncrement(&trace->skipped);return S_OK;}
        __try {scan(rel,item,change);}__except(EXCEPTION_EXECUTE_HANDLER){fault();}
        ReleaseSRWLockExclusive(&treeLock);
        return S_OK;
    }
};
Listener listener;
DWORD WINAPI discover(void*){
    HRESULT init=RoInitialize(RO_INIT_MULTITHREADED);
    __try{
        InterlockedIncrement(&trace->scans);
        HRESULT hr=service->AdviseVisualTreeChange(&listener);
        if(FAILED(hr)){note(hr);state(NotCallable);}
        else {
            trace->advised=1;
            // Only subscribe for discovery. Never set a property while subscribed.
            for(int n=0;n<40 && (!matchCount[0] || !matchCount[1]);n++)Sleep(50);
            Sleep(100);
            hr=service->UnadviseVisualTreeChange(&listener);
            if(FAILED(hr)){note(hr);state(UnsubFailed);}
            else trace->advised=0;
        }
        AcquireSRWLockExclusive(&treeLock);
        if(stage==Searching) {
            if(matchCount[0]!=1 || matchCount[1]!=1 || !gate || !elements[0].known() || !elements[1].known())state(Missing);
            else state(Ready);
        }
        InterlockedExchange(&finished,1);
        ReleaseSRWLockExclusive(&treeLock);
    }__except(EXCEPTION_EXECUTE_HANDLER){fault();}
    if(SUCCEEDED(init))RoUninitialize();
    return 0;
}
// XAML Diagnostics owns the connection. One process-lifetime site per Explorer.
// Never unload native code under an outstanding XAML/Win32 callback.
class Site final:public IObjectWithSite {
public:
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID iid,void** out) override{
        if(!out)return E_POINTER;*out=nullptr;
        if(iid!=IID_IUnknown && iid!=IID_IObjectWithSite)return E_NOINTERFACE;
        *out=static_cast<IObjectWithSite*>(this);AddRef();return S_OK;
    }
    ULONG STDMETHODCALLTYPE AddRef() override{return 2;}
    ULONG STDMETHODCALLTYPE Release() override{return 1;}
    HRESULT STDMETHODCALLTYPE SetSite(IUnknown* src) override {
        __try{
            if(!src)return S_OK;
            if(!shellProcess() || GetModuleHandleW(L"ExplorerTAP.dll"))return E_ACCESSDENIED;
            if(InterlockedCompareExchange(&scanStarted,1,0))return S_OK;
            openTrace();state(Searching);
            HRESULT hr=src->QueryInterface(IID_IXamlDiagnostics,(void**)&diagnostics);
            if(SUCCEEDED(hr)) hr=src->QueryInterface(IID_IVisualTreeService,(void**)&service);
            if(FAILED(hr)){note(hr);state(NotCallable);return hr;}
            HMODULE pin=nullptr;
            if(!GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS|GET_MODULE_HANDLE_EX_FLAG_PIN,
                 (LPCWSTR)&discover,&pin)){state(NotCallable);return E_FAIL;}
            HANDLE t=CreateThread(nullptr,0,discover,nullptr,0,nullptr);
            if(!t){state(NotCallable);return E_FAIL;}
            CloseHandle(t);return S_OK;
        }__except(EXCEPTION_EXECUTE_HANDLER){fault();return E_UNEXPECTED;}
    }
    HRESULT STDMETHODCALLTYPE GetSite(REFIID iid,void** out) override{
        if(!out)return E_POINTER; *out=nullptr;
        __try{return diagnostics?diagnostics->QueryInterface(iid,out):E_FAIL;}
        __except(EXCEPTION_EXECUTE_HANDLER){return E_UNEXPECTED;}
    }
};
Site site;
class Factory final:public IClassFactory {
public:
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID iid,void** out) override{
        if(!out)return E_POINTER;*out=nullptr;
        if(iid!=IID_IUnknown && iid!=IID_IClassFactory)return E_NOINTERFACE;
        *out=static_cast<IClassFactory*>(this);AddRef();return S_OK;
    }
    ULONG STDMETHODCALLTYPE AddRef() override{return 2;}
    ULONG STDMETHODCALLTYPE Release() override{return 1;}
    HRESULT STDMETHODCALLTYPE CreateInstance(IUnknown* outer,REFIID iid,void** out) override {
        if(outer)return CLASS_E_NOAGGREGATION;
        return site.QueryInterface(iid,out);
    }
    HRESULT STDMETHODCALLTYPE LockServer(BOOL) override{return S_OK;}
};
Factory factory;
}
extern "C" __declspec(dllexport) HRESULT WINAPI DllGetClassObject(REFCLSID cls,REFIID iid,void** out){
    __try{
        if(cls!=GlassClass || !shellProcess())return CLASS_E_CLASSNOTAVAILABLE;
        return factory.QueryInterface(iid,out);
    }__except(EXCEPTION_EXECUTE_HANDLER){return E_UNEXPECTED;}
}
extern "C" __declspec(dllexport) HRESULT WINAPI DllCanUnloadNow(){return S_FALSE;}
BOOL WINAPI DllMain(HINSTANCE h,DWORD reason,void*){
    if(reason==DLL_PROCESS_ATTACH)self=h;
    return TRUE;
}

