namespace DesktopKit;

// No window owns the taskbar setting. Only the module lifetime and the shell matter.
internal sealed class TaskbarModule : IModule
{
    const string Guard=@"Local\DesktopKit.Glass.Host.0B2FE9E6";
    ModuleRun? session;
    CancellationTokenSource? cancel;
    Mutex? owner;
    Task<int>? work;
    bool again;
    int revision;
    public void Start(ModuleRun run){
        owner=new Mutex(true,Guard,out bool first);
        if(!first){owner.Dispose();owner=null;throw new InvalidOperationException("已有原型运行。");}
        session=run;
        cancel=new CancellationTokenSource();
        run.OnTaskbarCreated(_=>Check(true));
        run.Command("核对状态",()=>Check(false));
        Check(false);
    }
    async void Check(bool recreated){
        if(session is not {} run||cancel==null)return;
        if(work is { IsCompleted:false }){again=true;return;}
        int current=++revision;
        var token=cancel.Token;
        run.Status(recreated?"正在连接新的任务栏":"正在核对任务栏");
        try{
            int n=0;
            for(int attempt=0;attempt<8;attempt++){
                if(attempt!=0)await Task.Delay(Math.Min(2500,attempt*500),token);
                if(current!=revision||token.IsCancellationRequested)return;
                try{
                    work=Task.Run(()=>Glass.Start(token),token);
                    n=await work;
                    if(n!=0&&n!=1)break;
                }catch(InvalidOperationException ex) when(attempt<7&&
                    (ex.Message.Contains("尚未就绪")||ex.Message.Contains("重启。")||ex.Message.Contains("等待 Windows")||ex.Message.Contains("进程已变化"))){
                    run.Status("等待系统任务栏就绪");
                }
            }
            if(current!=revision||token.IsCancellationRequested)return;
            if(n==3)run.Status("背景与顶部分隔线已隐藏");
            else run.Status(Glass.Describe(n),true);
        }catch(OperationCanceledException) when(token.IsCancellationRequested){}
        catch(Exception ex){
            if(current==revision&&!token.IsCancellationRequested){
                Glass.Log("透明模块 · "+ex.Message);
                run.Status(ex is InvalidOperationException or IOException?ex.Message:"透明组件暂不可用，请重试",true);
            }
        }finally{
            if(current==revision&&again&&!token.IsCancellationRequested){again=false;Check(false);}
        }
    }
    public void Stop(){
        session=null;revision++;again=false;
        if(owner==null)return;
        cancel?.Cancel();
        try{
            if(work!=null){
                // The worker never waits for the UI. Finish a possible in-flight apply before restoring.
                try{work.GetAwaiter().GetResult();}catch(Exception){}
                work=null;
            }
            int result=Glass.Stop();
            if(result is -1 or 3 or 16){
                if(Glass.Stop() is -1 or 3 or 16)throw new InvalidOperationException("未确认恢复原样式。");
            }
        }finally{
            cancel?.Dispose();cancel=null;
        }
        owner.ReleaseMutex();owner.Dispose();owner=null;
    }
}
