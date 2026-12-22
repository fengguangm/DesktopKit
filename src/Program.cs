using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace DesktopKit;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        bool login=args is ["--login"];
        bool install=args is ["--install"];
        if(args.Length!=0&&!login&&!install)return 64;
        var folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"DesktopKit");
        Journal log=new(folder);
        string suffix=WindowsIdentity.GetCurrent().User?.Value??"user";
        using var signal=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\DesktopKit.Activate."+suffix);
        using var guard=new Mutex(false,@"Local\DesktopKit.Host."+suffix);
        bool owns;
        try{owns=guard.WaitOne(0);}catch(AbandonedMutexException){owns=true;}
        if(!owns){if(!login)signal.Set();return 0;}
        try {
            using var proc=Process.GetCurrentProcess();
            DateTime start=proc.StartTime.ToUniversalTime();
            ApplicationConfiguration.Initialize();
            var config=new Settings(folder);
            var startup=new LoginRegistration();
            string timing=log.Startup(login,start);
            if(!config.Locked) {
                if(install && !startup.DisabledByWindows&&!startup.Foreign){
                    startup.Change(true,config);log.Add("部署 · 当前账户登录启动已登记");
                }
                else if(config.FirstRun)config.Initialize();
            }
            using var host=new HostWindow(config,startup,log,timing);
            var wait=ThreadPool.RegisterWaitForSingleObject(signal,(_,_)=>{
                try{host.BeginInvoke(host.OpenPanel);}catch(InvalidOperationException){}
            },null,Timeout.Infinite,false);
            try {
                host.Initialize(!login&&!install);
                log.Add($"框架就绪 · 从进程创建起 {(DateTime.UtcNow-start).TotalMilliseconds:0} ms");
                Application.Run();
            } finally {wait.Unregister(null);}
            return 0;
        }catch(Exception e){
            log.Add($"无法启动 · {e.GetType().Name} · 0x{e.HResult:X8}");
            if(!login)MessageBox.Show("框架启动失败，请检查配置目录和程序权限。"+Environment.NewLine+e.Message,
                                     "桌面工具箱",MessageBoxButtons.OK,MessageBoxIcon.Error);
            return 1;
        }finally{guard.ReleaseMutex();}
    }
}

// An invisible top-level window (not HWND_MESSAGE) receives shell broadcasts.
internal sealed class HostWindow : Form
{
    const int Callback=0x8000+432, WM_HOTKEY=0x0312, WM_ENDSESSION=0x0016;
    readonly uint recreated=Native.RegisterWindowMessage("TaskbarCreated");
    readonly Icon icon;
    readonly Shortcuts keys;
    readonly Journal log;
    internal readonly Settings Config;
    internal readonly LoginRegistration Startup;
    internal readonly ModuleHost Modules;
    internal readonly string Timing;
    readonly ContextMenuStrip menu=new(){ShowImageMargin=false,ShowCheckMargin=true};
    readonly System.Windows.Forms.Timer retryTray=new(){Interval=1200};
    bool shuttingDown;
    Dashboard? dashboard;
    public HostWindow(Settings cfg,LoginRegistration registration,Journal journal,string timing)
    {
        Config=cfg;Startup=registration;log=journal;Timing=timing;
        Text=DesktopKit.Capture.F1Link.Window;
        ShowInTaskbar=false;FormBorderStyle=FormBorderStyle.None;
        icon=Icon.ExtractAssociatedIcon(Environment.ProcessPath!)??(Icon)SystemIcons.Application.Clone();
        keys=new Shortcuts(Handle);
        Modules=new(cfg,log,keys,Catalog.BuiltIn(()=>new Capture.CaptureModule(this,cfg,log),OnFanCapture),RefreshPanel,OpenPanel);
        menu.Font=SystemFonts.MenuFont!;
        menu.Closed+=(_,_)=>{if(!shuttingDown)Native.PostMessage(Handle,0,0,0);};
        retryTray.Tick+=(_,_)=>RegisterTray();
    }
    internal void Initialize(bool show)
    {
        RegisterTray();
        Modules.StartEnabled();
        log.EndStartup();
        if(Config.Notice!="")log.Add(Config.Notice);
        if(show)BeginInvoke(OpenPanel);
    }
    void RegisterTray()
    {
        if(shuttingDown)return;
        bool fresh=Native.IconAction(Handle,icon,0);
        bool ok=fresh||Native.IconAction(Handle,icon,1);
        if(!ok&&!retryTray.Enabled)log.Add("托盘尚未就绪，稍后重试");
        retryTray.Enabled=!ok;
        if(ok)log.Add("托盘图标已注册");
    }
    internal void OpenPanel()
    {
        if(shuttingDown)return;
        dashboard??=new Dashboard(this,icon);
        RefreshPanel();
        dashboard.Reveal();
    }
    internal bool PrepareCapture()
    {
        bool hide=menu.Visible||dashboard?.IsVisible==true;
        if(menu.Visible)menu.Close();
        if(dashboard?.IsVisible==true)dashboard.Hide();
        return hide;
    }
    internal void RefreshPanel(){if(!shuttingDown)dashboard?.RefreshStatus();}
    void OnFanCapture(){
        try{
            BeginInvoke(()=>{
                if(shuttingDown)return;
                var cap=Modules.Slots.FirstOrDefault(s=>s.Info.Id=="capture");
                if(cap is {Enabled:true,NeedsRetry:false})cap.Run?.Commands.FirstOrDefault()?.Execute();
            });
        }catch(InvalidOperationException){}
    }
    internal void Run(Action action)
    {
        try{action();}
        catch(Exception e){
            log.Add($"操作失败 · {e.GetType().Name} · 0x{e.HResult:X8}");
            MessageBox.Show(e.Message,"桌面工具箱",MessageBoxButtons.OK,MessageBoxIcon.Warning);
        }
        RefreshPanel();
    }
    internal void ToggleLogin()
    {
        Run(()=>{
            if(Startup.DisabledByWindows){
                Process.Start(new ProcessStartInfo("ms-settings:startupapps"){UseShellExecute=true});return;
            }
            Startup.Change(!Startup.IsOn,Config);
            log.Add("登录启动 · "+(Startup.IsOn?"开启":"关闭"));
        });
    }
    internal void OpenLog()=>Run(()=>Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"notepad.exe")){
        UseShellExecute=false,ArgumentList={log.FilePath}}));
    internal void OpenConfig()=>Run(()=>Process.Start(new ProcessStartInfo(Config.DirectoryPath){UseShellExecute=true}));

    void ShowMenu()
    {
        if(menu.Visible)return;
        while(menu.Items.Count>0)menu.Items[0].Dispose();
        ToolStripMenuItem Add(string name,Action action,bool check=false,bool enabled=true){
            var item=new ToolStripMenuItem(name){Checked=check,Enabled=enabled};
            item.Click+=(_,_)=>action();
            menu.Items.Add(item);return item;
        }
        Add("打开桌面工具箱",OpenPanel);
        menu.Items.Add(new ToolStripSeparator());
        if(Config.Locked)Add("配置受保护，打开配置目录",OpenConfig);
        foreach(var slot in Modules.Slots){
            Add(slot.Info.Name,()=>Run(()=>Modules.Switch(slot)),slot.Enabled,!Config.Locked);
            if(slot.Run!=null){
                foreach(var cmd in slot.Run.Commands)Add("    "+cmd.Name,()=>BeginInvoke(cmd.Execute));
            }
            if(slot.NeedsRetry)Add("    重试"+slot.Info.Name,()=>Run(()=>Modules.Retry(slot)));
        }
        menu.Items.Add(new ToolStripSeparator());
        Add(Startup.DisabledByWindows?"在系统设置中管理启动":"开机启动",ToggleLogin,Startup.IsOn,!Config.Locked&&!Startup.Foreign);
        Add("查看运行记录",OpenLog);
        Add("退出工具箱",ExitHost);
        Native.SetForegroundWindow(Handle);
        menu.Show(Cursor.Position);
    }
    internal void ExitHost(){Shutdown();Application.ExitThread();}
    void Shutdown()
    {
        if(shuttingDown)return;
        shuttingDown=true;
        retryTray.Stop();Modules.End();
        Native.IconAction(Handle,icon,2);
        dashboard?.Finish();
        log.Add("已退出 · 剩余热键 "+keys.Count);
    }
    protected override void WndProc(ref Message m)
    {
        if(!shuttingDown && recreated!=0 && m.Msg==recreated && Modules!=null){
            log.Add("TaskbarCreated · 重新登记托盘并通知运行中的模块");
            RegisterTray();Modules.TaskbarCreated();return;
        }
        if(!shuttingDown && m.Msg==Callback && m.WParam==1){
            int evt=(int)m.LParam&0xffff;
            if(evt==0x0202 || evt==0x0400 || evt==0x0401)OpenPanel();
            if(evt==0x0205 || evt==0x007B)ShowMenu();
            return;
        }
        if(m.Msg==WM_HOTKEY&&!shuttingDown){keys.Invoke((int)m.WParam);return;}
        if(m.Msg==WM_ENDSESSION&&m.WParam!=0)Shutdown();
        base.WndProc(ref m);
    }
    protected override void Dispose(bool disposing)
    {
        if(disposing){
            Shutdown();menu.Dispose();icon.Dispose();retryTray.Dispose();
        }
        base.Dispose(disposing);
    }
    static class Native
    {
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        struct IconData {
            public int Size; public nint Window; public uint Id, Flags, Message; public nint Icon;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst=128)]public string Tip;
            public uint State,Mask;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst=256)]public string Info;
            public uint Timeout;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst=64)]public string InfoTitle;
            public uint InfoFlags; public Guid GuidItem; public nint BalloonIcon;
        }
        [DllImport("shell32.dll",CharSet=CharSet.Unicode)] static extern bool Shell_NotifyIconW(uint op,ref IconData data);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] internal static extern uint RegisterWindowMessage(string msg);
        [DllImport("user32.dll")] internal static extern bool SetForegroundWindow(nint hwnd);
        [DllImport("user32.dll")] internal static extern bool PostMessage(nint h,int msg,nint wp,nint lp);
        internal static bool IconAction(nint window,Icon icon,uint op){
            IconData data=new(){Size=Marshal.SizeOf<IconData>(),Window=window,Id=1,Message=Callback,
                Flags=1|2|4,Icon=icon.Handle,Tip="桌面工具箱",Info="",InfoTitle=""};
            return Shell_NotifyIconW(op,ref data);
        }
    }
}
