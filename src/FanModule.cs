using System.ComponentModel;
using System.Diagnostics;
namespace DesktopKit;

internal sealed class FanModule(Action capture):IModule
{
    readonly string ticket=Guid.NewGuid().ToString("N");
    EventWaitHandle? show,stop,closed,active,shot,ready,problem;
    RegisteredWaitHandle? listener;
    readonly System.Windows.Forms.Timer watch=new(){Interval=900};
    ModuleRun? module;
    bool started,managed,launching;
    public void Start(ModuleRun run){
        module=run;
        string token=@"Local\DesktopKit.Fans."+ticket;
        show=new(false,EventResetMode.AutoReset,token+".show");
        stop=new(false,EventResetMode.ManualReset,token+".stop");
        closed=new(false,EventResetMode.AutoReset,token+".closed");
        active=new(false,EventResetMode.ManualReset,token+".active");
        shot=new(false,EventResetMode.AutoReset,token+".screenshot");
        ready=new(false,EventResetMode.ManualReset,token+".ready");
        problem=new(false,EventResetMode.ManualReset,token+".problem");
        listener=ThreadPool.RegisterWaitForSingleObject(shot,(_,_)=>{if(ReferenceEquals(module,run))capture();},null,Timeout.Infinite,false);
        watch.Tick+=(_,_)=>{
            if(closed.WaitOne(0)){watch.Stop();started=false;run.Status("按需打开");return;}
            bool error=problem.WaitOne(0);
            string text=error?"请打开风扇页检查":active.WaitOne(0)?"调速中":"预览中";
            if(run.Summary!=text)run.Status(text);
        };
        managed=FanSession.InstalledFor(Environment.ProcessPath)&&
            FileVersionInfo.GetVersionInfo(FanSession.Executable).ProductVersion==FileVersionInfo.GetVersionInfo(Environment.ProcessPath!).ProductVersion;
        run.Command("风扇面板",()=>Launch(false));
        run.Status("按需打开");
        if(managed&&File.Exists(FanSession.Approval))Launch(true);
    }
    async Task StartTask(bool quiet){
        var info=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"schtasks.exe")){
            UseShellExecute=false,CreateNoWindow=true,ArgumentList={"/Run","/TN",FanSession.TaskName}
        };
        File.WriteAllLines(FanSession.Link,[Environment.ProcessId.ToString(),ticket,quiet?"resume":"show"]);
        using var task=Process.Start(info)??throw new IOException();
        await task.WaitForExitAsync();
        if(module==null)return;
        if(task.ExitCode!=0)throw new InvalidOperationException("任务启动失败");
        for(int i=0;module!=null&&i<120;i++){
            if(ready!.WaitOne(0))return;
            await Task.Delay(150);
        }
        if(module!=null)throw new TimeoutException();
    }
    async void Launch(bool quiet){
        if(module==null)return;
        var run=module;
        try{
            if(launching||started&&!closed!.WaitOne(0)){if(!quiet)show!.Set();return;}
            watch.Stop();ready!.Reset();problem!.Reset();closed!.Reset();
            started=launching=true;
            if(managed){
                run.Status("等待风扇模块连接");
                await StartTask(quiet);
                if(ReferenceEquals(module,run)){run.Status("预览中");watch.Start();}
                return;
            }
            string file=Path.Combine(AppContext.BaseDirectory,"DesktopKit.Fans.exe");
            if(!File.Exists(file))throw new FileNotFoundException();
            var info=new ProcessStartInfo(file){
                UseShellExecute=true,Verb="runas",WorkingDirectory=AppContext.BaseDirectory,
                Arguments=$"{Environment.ProcessId} {ticket}"
            };
            run.Status("等待主板读取权限");
            bool full=await Task.Run(()=>{
                try{using var app=Process.Start(info)??throw new IOException();return true;}
                catch(Win32Exception ex) when(ex.NativeErrorCode==1223){
                    if(!ReferenceEquals(module,run))return false;
                    info.Verb="";info.UseShellExecute=false;
                    using var preview=Process.Start(info)??throw new IOException();return false;
                }
            });
            if(ReferenceEquals(module,run)){run.Status(full?"预览中":"仅显卡");watch.Start();}
        }catch(Exception){
            started=false;
            if(ReferenceEquals(module,run))run.Status(managed?"风扇任务未就绪，请重试":"面板启动失败，请检查程序文件",true);
        }finally{launching=false;}
    }
    public void Stop(){
        module=null;
        listener?.Unregister(null);shot?.Dispose();
        watch.Stop();watch.Dispose();active?.Dispose();
        stop?.Set();
        stop?.Dispose();show?.Dispose();closed?.Dispose();ready?.Dispose();problem?.Dispose();
    }
}
