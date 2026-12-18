using System.Diagnostics;
using System.Runtime.InteropServices;

[assembly:DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
namespace DesktopKit.Fans;

static class Program
{
    [STAThread]
    public static int Main(string[] args){
        ApplicationConfiguration.Initialize();
        try{
            string dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"DesktopKit");
            var store=new Store(Path.Combine(dir,"fan-profiles.json"));
            using var owner=Owner.Attach(args);
            if(args.Length!=0&&owner==null)return 3;
            if(owner?.Stopping==true)return 0;
            using var single=new Mutex(true,@"Local\DesktopKit.Fans.Panel",out bool first);
            if(!first){MessageBox.Show("已有风扇面板，请先关闭原窗口。","桌面工具箱");return 0;}
            owner?.Ready();
            using var window=new FanWindow(owner,store);
            Application.Run(window);
            return 0;
        }catch(Exception ex){MessageBox.Show("风扇面板未打开。"+ex.GetType().Name,"桌面工具箱");return 1;}
    }
}
sealed class Owner(Process host,EventWaitHandle show,EventWaitHandle stop,EventWaitHandle closed,EventWaitHandle active,EventWaitHandle shot,EventWaitHandle ready,EventWaitHandle problem,bool managed,bool resume):IDisposable
{
    public static Owner? Attach(string[] args){
        bool installed=args is ["--managed"],quiet=false;
        if(installed){
            if(!Machine.Admin||!string.Equals(Environment.ProcessPath,FanSession.Executable,StringComparison.OrdinalIgnoreCase)
                ||!File.Exists(FanSession.Link))return null;
            var request=File.ReadAllLines(FanSession.Link);
            if(request.Length!=3||request[2] is not ("resume" or "show"))return null;
            args=request[..2];quiet=request[2]=="resume";
        }
        if(args.Length!=2||!int.TryParse(args[0],out int pid)||!Guid.TryParseExact(args[1],"N",out _))return null;
        var host=Process.GetProcessById(pid);
        if(host.SessionId!=Process.GetCurrentProcess().SessionId)return null;
        if(installed?!FanSession.InstalledFor(host.MainModule?.FileName):
            !string.Equals(host.MainModule?.FileName,Path.Combine(AppContext.BaseDirectory,"DesktopKit.exe"),StringComparison.OrdinalIgnoreCase))return null;
        var key=@"Local\DesktopKit.Fans."+args[1];
        return new(host,EventWaitHandle.OpenExisting(key+".show"),EventWaitHandle.OpenExisting(key+".stop"),EventWaitHandle.OpenExisting(key+".closed"),EventWaitHandle.OpenExisting(key+".active"),EventWaitHandle.OpenExisting(key+".screenshot"),EventWaitHandle.OpenExisting(key+".ready"),EventWaitHandle.OpenExisting(key+".problem"),installed,quiet);
    }
    public bool Managed=>managed;
    public bool Resume=>resume;
    public void Ready()=>ready.Set();
    public void Problem(bool error){if(error)problem.Set();else problem.Reset();}
    public bool Stopping=>stop.WaitOne(0)||host.HasExited;
    public bool Reveal()=>show.WaitOne(0);
    public void Signal(bool working){if(working)active.Set();else active.Reset();}
    [DllImport("user32.dll")]static extern bool AllowSetForegroundWindow(int id);
    public void RequestShot(){
        if(Stopping)return;
        AllowSetForegroundWindow(host.Id);shot.Set();
    }
    public void Dispose(){problem.Dispose();ready.Dispose();shot.Dispose();active.Reset();active.Dispose();closed.Set();closed.Dispose();show.Dispose();stop.Dispose();host.Dispose();}
}
sealed record View(Reading? Data,Dictionary<string,int> Targets,bool Pending,string Message);
sealed class ControlLoop(Owner? owner,Action<View> publish,Action finished)
{
    readonly object gate=new();
    readonly AutoResetEvent wake=new(false);
    volatile bool shutdown;
    bool release,forget;
    Plan? apply;
    public void Start()=>new Thread(Run){IsBackground=false,Name="DesktopKit.FanLoop"}.Start();
    public void Apply(Plan plan){
        lock(gate){if(owner==null||shutdown||release)return;apply=plan;}
        wake.Set();
    }
    public void Release(bool disableAuto=false){
        lock(gate){apply=null;release=true;forget|=disableAuto;}
        wake.Set();
    }
    public void End(){shutdown=true;Release();}
    bool Stopping=>shutdown||owner?.Stopping==true;
    void Run(){
        using var machine=new Machine();
        var control=new Regulator(machine);
        string message="";
        try{
            while(!Stopping){
                try{
                    bool stop,disable;
                    lock(gate){stop=release;disable=forget;release=forget=false;}
                    if(stop||control.Pending){
                        message=control.Stop()?"已请求恢复硬件自动控制。":"存在未恢复的风扇，正在逐路重试。";
                    }
                    if(disable&&owner?.Managed==true){
                        try{File.Delete(FanSession.Approval);}
                        catch{message="已请求交还主板，但取消自动恢复失败，请在托盘停用风扇模块。";}
                    }
                    long started=Environment.TickCount64;
                    var data=machine.Read();
                    if(Stopping)break;
                    Plan? plan;
                    lock(gate){if(release)continue;plan=apply;apply=null;}
                    try{
                        long now=Environment.TickCount64;
                        if(now-started>4000)throw new InvalidOperationException("硬件响应超时。");
                        if(plan!=null){
                            control.Begin(data,plan,now);message="";
                            if(owner?.Managed==true){
                                try{CurveApproval.Remember(FanSession.Approval,plan);}
                                catch{message="本次调速有效，未能记住自动恢复设置。";}
                            }
                        }
                        else control.Tick(data,now);
                    }catch(Exception ex){control.Stop();message=ex is InvalidOperationException?ex.Message:"调速中断，请检查设备。";}
                    owner?.Signal(control.Active||control.Pending);
                    publish(new(data,control.Targets(),control.Pending,message));
                }catch(Exception){
                    lock(gate)apply=null;
                    control.Stop();message="传感器读取失败，已中止调速。";
                    owner?.Signal(control.Pending);publish(new(null,new(),control.Pending,message));
                }
                wake.WaitOne(1000);
            }
        }finally{
            for(int n=0;n<4&&!control.Stop();n++)Thread.Sleep(160);
            if(owner?.Managed==true&&forget)try{File.Delete(FanSession.Approval);}catch{}
            if(control.Pending)MessageBox.Show("未能确认自动控制已恢复。请立即检查散热，必要时正常重启电脑。","风扇控制",MessageBoxButtons.OK,MessageBoxIcon.Warning);
            finished();
        }
    }
}
