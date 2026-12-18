using System.Runtime.InteropServices;

namespace DesktopKit;

internal interface IModule
{
    void Start(ModuleRun run);
    void Stop();
}
internal sealed record Feature(string Id,string Name,string Description,Func<IModule> Create);
internal sealed record MenuAction(string Name,Action Execute);
internal sealed class Slot(Feature info)
{
    public Feature Info { get; }=info;
    public bool Enabled { get; internal set; }
    public string Failure { get; internal set; }="";
    public ModuleRun? Run { get; internal set; }
    public bool Busy { get; internal set; }
    public string Summary => Failure!=""?Failure:Run?.Summary??Info.Description;
    public bool NeedsRetry => Enabled && (Failure!=""||Run?.NeedsRetry==true);
}

internal sealed class Shortcuts(nint hwnd)
{
    [DllImport("user32.dll",SetLastError=true)] static extern bool RegisterHotKey(nint hwnd,int id,uint mods,uint key);
    [DllImport("user32.dll",SetLastError=true)] static extern bool UnregisterHotKey(nint hwnd,int id);
    readonly Dictionary<int,Action> callbacks=new();
    int next;
    public int Count=>callbacks.Count;
    public (int id,int error) Bind(Keys chord,Action action)
    {
        uint modifiers=0x4000; // MOD_NOREPEAT
        if(chord.HasFlag(Keys.Control))modifiers|=2;
        if(chord.HasFlag(Keys.Shift))modifiers|=4;
        if(chord.HasFlag(Keys.Alt))modifiers|=1;
        do {next=next%0xBFFF+1;} while(callbacks.ContainsKey(next));
        if(!RegisterHotKey(hwnd,next,modifiers,(uint)(chord&Keys.KeyCode)))return (0,Marshal.GetLastWin32Error());
        callbacks.Add(next,action);
        return (next,0);
    }
    public void Invoke(int id){if(callbacks.TryGetValue(id,out var callback))callback();}
    public bool Free(int id)=>!callbacks.Remove(id)||UnregisterHotKey(hwnd,id);
}

internal sealed class ModuleRun(Slot slot,IModule module,Shortcuts keys,Journal log,Action update,Action focus)
{
    readonly List<int> tokens=[];
    readonly List<MenuAction> commands=[];
    Action<bool>? recreated;
    bool accepting=true;
    public string Summary {get;private set;}=slot.Info.Description;
    public bool NeedsRetry {get;private set;}
    public IReadOnlyList<MenuAction> Commands=>commands;
    public void Start()=>module.Start(this);
    public void Status(string text,bool retry=false)
    {
        if(!accepting)return;
        Summary=text;NeedsRetry=retry;
        update();
    }
    public void ShowPanel(){if(accepting)focus();}
    public void Command(string label,Action callback,Keys shortcut=Keys.None)
    {
        if(!accepting)throw new ObjectDisposedException(nameof(ModuleRun));
        if(commands.Any(c=>c.Name==label))throw new InvalidOperationException("命令已注册。");
        Action invoke=()=>Invoke(callback);
        commands.Add(new MenuAction(label,invoke));
        if(shortcut==Keys.None)return;
        var (id,err)=keys.Bind(shortcut,invoke);
        if(err==0)tokens.Add(id);
        else{
            Status(err==1409?(shortcut==Keys.F1?"F1 已占用，可从托盘截图":"快捷键已占用，菜单命令仍可用"):$"快捷键注册失败（{err}）",true);
            log.Add($"{slot.Info.Id} · RegisterHotKey 错误 {err}");
        }
    }
    public void OnTaskbarCreated(Action<bool> handler)
    {
        if(!accepting)throw new ObjectDisposedException(nameof(ModuleRun));
        recreated=handler;
    }
    internal void DeliverTaskbarCreated(bool simulated=false)
    {
        if(recreated is { } listener)Invoke(()=>listener(simulated));
    }
    void Invoke(Action callback)
    {
        if(!accepting||slot.Run!=this||slot.Busy)return;
        try{callback();}
        catch(Exception ex){ log.Add($"{slot.Info.Id} · 命令异常 {ex.GetType().Name}");Status("命令未完成，请重试",true); }
    }
    internal void Stop()
    {
        accepting=false;recreated=null;
        try{module.Stop();}
        finally {
            foreach(var token in tokens)
                if(!keys.Free(token))log.Add($"{slot.Info.Id} · 热键已移出分发列表，系统未确认注销");
            tokens.Clear();commands.Clear();
        }
    }
}

internal sealed class ModuleHost
{
    readonly Settings config;
    readonly Journal log;
    readonly Shortcuts keys;
    readonly Action update,focus;
    public Slot[] Slots {get;}
    public int RegisteredKeys => keys.Count;
    public int CommandCount=>Slots.Sum(s=>s.Run?.Commands.Count??0);
    public ModuleHost(Settings config,Journal log,Shortcuts keys,Feature[] list,Action update,Action focus)
    {
        this.config=config;this.log=log;this.keys=keys;this.update=update;this.focus=focus;
        if(list.Select(x=>x.Id).Distinct().Count()!=list.Length)throw new ArgumentException("重复模块标识");
        Slots=list.Select(x=>new Slot(x){Enabled=config.Enabled(x.Id)}).ToArray();
    }
    public void StartEnabled(){foreach(var s in Slots)if(s.Enabled)Apply(s,false);}
    public void Switch(Slot slot)
    {
        if(slot.Busy)return;
        config.SetEnabled(slot.Info.Id,!slot.Enabled);
        slot.Enabled=!slot.Enabled;Apply(slot,false);
    }
    public void Retry(Slot slot)
    {
        if(slot.Enabled&&!slot.Busy) Apply(slot,true);
    }
    public void OpenOnDemand(Slot slot)
    {
        if(slot.Busy)return;
        if(!slot.Enabled){
            if(!config.Locked)config.SetEnabled(slot.Info.Id,true);
            slot.Enabled=true;Apply(slot,false);
        }
        else if(slot.NeedsRetry)Retry(slot);
        slot.Run?.Commands.FirstOrDefault()?.Execute();
    }
    void Apply(Slot slot,bool retry)
    {
        if(slot.Busy)return;
        slot.Busy=true;
        try{
            slot.Failure="";
            if(slot.Run!=null&&!Stop(slot))return;
            if(!slot.Enabled)return;
            try{
                slot.Run=new ModuleRun(slot,slot.Info.Create(),keys,log,update,focus);
                slot.Run.Start();
                log.Add($"{slot.Info.Id} · {(retry?"重试":"启动")} · 命令 {CommandCount} · 热键 {RegisteredKeys}");
            }catch(Exception e){
                log.Add($"{slot.Info.Id} · 启动失败 {e.GetType().Name}");
                if(Stop(slot))slot.Failure="启动失败，请重试";
            }
        }finally{slot.Busy=false;update();}
    }
    bool Stop(Slot slot)
    {
        if(slot.Run==null)return true;
        try {
            slot.Run.Stop();
            slot.Run=null;
            log.Add($"{slot.Info.Id} · 停止 · 命令 {CommandCount} · 热键 {RegisteredKeys}");
            return true;
        }catch(Exception ex){
            slot.Failure="停止未完成，未启动新实例";
            log.Add($"{slot.Info.Id} · 停止异常 {ex.GetType().Name}");
            return false;
        }
    }
    public void TaskbarCreated()
    {
        foreach(var s in Slots) if(s.Enabled)s.Run?.DeliverTaskbarCreated();
    }
    public void End(){foreach(var s in Slots.Reverse())Stop(s);}
}

internal static class Catalog
{
    public static Feature[] BuiltIn(Func<IModule> capture,Action shot) => [
        new("capture","F1 截图","开启后按 F1 冻结画面",capture),
        new("taskbar","透明任务栏","使用系统默认样式",()=>new TaskbarModule()),
        new("fans","风扇控制","主板风扇独立或联动调速，显卡只读",()=>new FanModule(shot))
    ];
}
