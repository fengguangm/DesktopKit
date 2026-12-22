using System.Diagnostics;

namespace DesktopKit.Capture;

// A per-host signal, available only while this module actually owns F1.
internal sealed class F1Relay(HostWindow host,Journal log,Action capture) : IDisposable
{
    readonly string prefix=F1Link.Prefix(Environment.ProcessId);
    EventWaitHandle? stop,press,ready,closed;
    RegisteredWaitHandle? listener;
    bool disposed;

    internal async void Start()
    {
        try{
            if(!F1Link.InstalledFor(Environment.ProcessPath))return;
            stop=new(false,EventResetMode.ManualReset,prefix+"stop");
            press=new(false,EventResetMode.AutoReset,prefix+"press");
            ready=new(false,EventResetMode.ManualReset,prefix+"ready");
            closed=new(false,EventResetMode.ManualReset,prefix+"closed");
            stop.Reset();press.Reset();closed.Reset();
            listener=ThreadPool.RegisterWaitForSingleObject(press,(_,_)=>{
                long request=Environment.TickCount64;
                try{host.BeginInvoke(()=>{
                    if(!disposed&&Environment.TickCount64-request<350)capture();
                });}catch(InvalidOperationException){}
            },null,Timeout.Infinite,false);
            using var task=Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"schtasks.exe")){
                UseShellExecute=false,CreateNoWindow=true,ArgumentList={"/Run","/TN",F1Link.TaskName}
            })??throw new IOException();
            await task.WaitForExitAsync();
            if(disposed)return;
            if(task.ExitCode==0){
                for(int i=0;i<50&&!disposed;i++){
                    if(ready.WaitOne(0)){log.Add("capture · F1 助手就绪");return;}
                    await Task.Delay(100);
                }
            }
            if(!disposed)log.Add("capture · F1 助手未就绪，普通热键仍有效");
        }catch(Exception ex){
            if(!disposed)log.Add("capture · F1 助手未启动，普通热键仍有效 "+ex.GetType().Name);
        }
    }
    public void Dispose()
    {
        disposed=true;
        listener?.Unregister(null);
        stop?.Set();
        if(ready?.WaitOne(0)==true)closed?.WaitOne(300);
        stop?.Dispose();press?.Dispose();ready?.Dispose();closed?.Dispose();
    }
}
