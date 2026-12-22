using System.ComponentModel;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace DesktopKit.Capture;

internal sealed class CaptureModule(HostWindow host,Settings config,Journal log) : IModule
{
    CaptureSession? current;
    ModuleRun? registration;
    bool pending;
    readonly System.Windows.Forms.Timer keyCheck=new(){Interval=32};
    F1Relay? relay;
    bool held;
    long lastTrigger=-1000;
    public void Start(ModuleRun run)
    {
        registration=run;
        run.Status("按 F1 冻结画面并框选");
        run.Command("立即截图",()=>Begin("快捷键或命令"),Keys.F1);
        log.F1Registration(!run.NeedsRetry,DateTime.UtcNow);
        // Keep both fallback paths off if another application owns F1.
        if(!run.NeedsRetry){
            held=Native.F1Down();
            keyCheck.Tick+=CheckF1;keyCheck.Start();
            relay=new F1Relay(host,log,()=>Begin("F1 助手"));
            relay.Start();
        }
    }
    void CheckF1(object? sender,EventArgs e){
        bool down=Native.F1Down();
        bool pressed=down&&!held;
        held=down;
        if(pressed&&Control.ModifierKeys==Keys.None&&!Native.WinDown()&&registration!=null
            &&current==null&&!pending&&Environment.TickCount64-lastTrigger>230){
            Begin("F1 状态检测");
        }
    }
    async void Begin(string via)
    {
        if(registration==null)return;
        if(pending)return;
        if(Environment.TickCount64-lastTrigger<180)return;
        if(current!=null){
            if(!current.LostFocus)return;
            current.Cancel(false);
        }
        lastTrigger=Environment.TickCount64;
        held=Native.F1Down();
        pending=true;
        try{
            // The tray menu posts the command after its own dismissal. If our panel
            // is on screen, let its hide animation settle before freezing the desktop.
            bool hidden=host.PrepareCapture();
            if(hidden)await Task.Delay(150);
            if(registration==null)return;
            if(hidden)Native.DwmFlush();
            current=new CaptureSession(host,config,log,()=>current=null);
            current.Begin();
            log.Add($"capture · {via} · 遮罩已显示");
        }catch(Exception ex){
            current?.Cancel();
            log.Add($"capture · 取图失败 {ex.GetType().Name} 0x{ex.HResult:X8}");
            MessageBox.Show("没有取得桌面画面，请返回可见桌面后重试。","桌面工具箱",MessageBoxButtons.OK,MessageBoxIcon.Warning);
        }finally{pending=false;}
    }
    public void Stop(){
        registration=null;
        relay?.Dispose();relay=null;
        keyCheck.Stop();keyCheck.Dispose();current?.Cancel();
    }
}

internal static class Native
{
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
    internal static bool F1Down()=>GetAsyncKeyState(0x70)<0;
    internal static bool WinDown()=>GetAsyncKeyState(0x5b)<0||GetAsyncKeyState(0x5c)<0;
    [DllImport("user32.dll")] internal static extern nint GetDC(nint h);
    [DllImport("user32.dll")] internal static extern int ReleaseDC(nint h,nint dc);
    [DllImport("gdi32.dll",SetLastError=true)] internal static extern bool BitBlt(nint dest,int x,int y,int w,int h,nint dc,int sx,int sy,uint op);
    [DllImport("user32.dll")] internal static extern bool SetForegroundWindow(nint handle);
    [DllImport("user32.dll")] internal static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] internal static extern bool IsWindowVisible(nint handle);
    [DllImport("user32.dll")] internal static extern bool SetWindowPos(nint h,nint z,int x,int y,int w,int hgt,uint flags);
    [DllImport("user32.dll")] internal static extern nint GetLastActivePopup(nint owner);
    [DllImport("user32.dll")] internal static extern bool PostMessage(nint h,int msg,nint wp,nint lp);
    [DllImport("wtsapi32.dll")] internal static extern bool WTSRegisterSessionNotification(nint hwnd,uint flags);
    [DllImport("wtsapi32.dll")] internal static extern bool WTSUnRegisterSessionNotification(nint hwnd);
    [DllImport("dwmapi.dll")] internal static extern int DwmFlush();
}

internal sealed class CaptureSession(HostWindow host,Settings config,Journal log,Action completed)
{
    readonly List<Overlay> views=[];
    readonly CancellationTokenSource lifetime=new();
    Bitmap? frame;
    nint previous;
    Overlay? saveOwner;
    bool closing,busy,dialog;
    readonly System.Windows.Forms.Timer focusCheck=new(){Interval=50};
    int attempts;
    bool activated;
    bool Owns(nint window)=>views.Any(x=>x.IsHandleCreated&&x.Handle==window);
    public bool LostFocus=>!closing&&!busy&&!dialog&&!Selection.Dragging&&!Owns(Native.GetForegroundWindow());
    public string? Notice { get; private set; }
    public bool CanDrag=>!closing&&!busy;
    public Selection Selection {get;private set;}=null!;
    public Overlay? HintScreen {get;private set;}

    public void Begin()
    {
        previous=Native.GetForegroundWindow();
        var screens=Screen.AllScreens.Select(s=>s.Bounds).ToArray();
        var desktop=screens.Aggregate(Rectangle.Union);
        Selection=new(desktop);
        frame=new Bitmap(desktop.Width,desktop.Height,PixelFormat.Format32bppRgb);
        using(var g=Graphics.FromImage(frame)){
            nint src=Native.GetDC(0);
            if(src==0)throw new Win32Exception();
            try{
                var dest=g.GetHdc();
                try {
                    if(!Native.BitBlt(dest,0,0,desktop.Width,desktop.Height,src,desktop.Left,desktop.Top,0x40CC0020))
                        throw new Win32Exception();
                }finally{g.ReleaseHdc(dest);}
            }finally{Native.ReleaseDC(0,src);}
        }
        var cursor=Cursor.Position;
        foreach(var box in screens)views.Add(new Overlay(this,box,frame));
        HintScreen=views.FirstOrDefault(v=>v.MonitorArea.Contains(cursor))??views[0];
        foreach(var view in views)if(view!=HintScreen)view.Present(false);
        HintScreen.Present(true);
        activated=Owns(Native.GetForegroundWindow());
        focusCheck.Tick+=VerifyFocus;
        if(!activated)focusCheck.Start();
    }
    public void Redraw(Point? current=null)
    {
        if(closing)return;
        if(current!=null) HintScreen=views.FirstOrDefault(v=>v.MonitorArea.Contains(current.Value))??HintScreen;
        foreach(var view in views)view.Invalidate();
    }
    public void PointAt(Point p)
    {
        if(HintScreen?.MonitorArea.Contains(p)!=true)Redraw(p);
    }
    public void ClearNotice()=>Notice=null;
    public void Cancel(bool restoreFocus=true)
    {
        if(closing)return;
        closing=true;focusCheck.Dispose();lifetime.Cancel();
        if(dialog && saveOwner?.IsHandleCreated==true){
            nint popup=Native.GetLastActivePopup(saveOwner.Handle);
            if(popup!=0&&popup!=saveOwner.Handle)Native.PostMessage(popup,0x0010,0,0);
        }
        bool wasForeground=Owns(Native.GetForegroundWindow());
        foreach(var v in views){if(v.IsHandleCreated)v.Hide();v.Dispose();}
        views.Clear();frame?.Dispose();frame=null;lifetime.Dispose();
        completed();
        if(restoreFocus&&wasForeground&&previous!=0&&Native.IsWindowVisible(previous))
            Native.SetForegroundWindow(previous);
    }

    public async void Output(bool save,Overlay requester)
    {
        if(closing||busy||Selection.Dragging||frame==null)return;
        if(!Selection.HasArea){Notice="请先拖动鼠标框选区域";Redraw();return;}
        var ct=lifetime.Token;
        busy=true;Notice=null;
        try {
            string? path=null;
            if(save){
                string? dir=config.CaptureFolder;
                if(!Directory.Exists(dir))dir=Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
                using var picker=new SaveFileDialog{
                    Title="另存为 PNG",FileName=$"截图_{DateTime.Now:yyyyMMdd_HHmmss}.png",
                    InitialDirectory=dir,Filter="PNG 图片 (*.png)|*.png",DefaultExt="png",
                    AddExtension=true,OverwritePrompt=true,CheckPathExists=true,
                    RestoreDirectory=true,AddToRecent=false,ClientGuid=new Guid("9b4a23a5-3be0-43a8-9070-32a31afec83c")
                };
                picker.FileOk+=(_,e)=>{
                    if(!Path.GetExtension(picker.FileName).Equals(".png",StringComparison.OrdinalIgnoreCase)){
                        e.Cancel=true;
                        MessageBox.Show(requester,"请使用 .png 文件扩展名。","另存为 PNG",MessageBoxButtons.OK,MessageBoxIcon.Information);
                    }
                };
                saveOwner=requester;dialog=true;
                try{
                    if(picker.ShowDialog(requester)!=DialogResult.OK||closing)return;
                    path=picker.FileName;
                }finally{dialog=false;saveOwner=null;}
            }
            ct.ThrowIfCancellationRequested();
            var crop=frame.Clone(Selection.Source,PixelFormat.Format32bppRgb);
            if(path==null){
                Notice=await ImageOutput.CopyAsync(host.Handle,crop,ct);
                if(Notice!=null)return;
            }else{
                await Task.Run(()=>{using(crop)ImageOutput.SavePng(crop,path,ct);});
                if(closing)return;
                try{config.SaveCaptureFolder(Path.GetDirectoryName(path)!);}
                catch(Exception ex){
                    log.Add("capture · PNG 已保存，目录偏好写入失败 "+ex.GetType().Name);
                    Cancel();
                    MessageBox.Show("PNG 已保存，但未能记住这次的目录。","桌面工具箱");return;
                }
            }
            Cancel();
        }catch(OperationCanceledException) when(ct.IsCancellationRequested){}
        catch(Exception ex){
            log.Add($"capture · 输出失败 {ex.GetType().Name} 0x{ex.HResult:X8}");
            Notice=save?"无法保存，请按 Ctrl+S 选择可写目录":"复制失败，请再按 Ctrl+C 或另存";
        }finally{
            busy=false;
            if(!closing){
                if(!requester.IsDisposed && save){requester.Activate();requester.Focus();CheckFocus();}
                Redraw();
            }
        }
    }
    public void CheckFocus()
    {
        if(!closing&&!dialog)focusCheck.Start();
    }
    void VerifyFocus(object? sender,EventArgs e)
    {
        if(closing||dialog){focusCheck.Stop();return;}
        nint active=Native.GetForegroundWindow();
        if(Owns(active)){activated=true;attempts=0;focusCheck.Stop();return;}
        // Give initial activation a short grace period. Once active, respect Alt+Tab.
        // Never take focus away from a newly chosen window or a save dialog.
        if(++attempts<=5){
            if(active==0)return;
            if(!activated&&active==previous&&HintScreen is {IsHandleCreated:true} view){
                Native.SetForegroundWindow(view.Handle);
                return;
            }
        }
        if(!activated)log.Add("capture · 未取得前台焦点，已释放遮罩");
        Cancel(false);
    }
}
