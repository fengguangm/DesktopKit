using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using DesktopKit.Capture;

[assembly:DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

internal static class Program
{
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    static extern nint FindWindow(string? cls,string name);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(nint hwnd,out int pid);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);
    static bool Down(int vk)=>GetAsyncKeyState(vk)<0;
    static bool Modified()=>Down(0x10)||Down(0x11)||Down(0x12)||Down(0x5b)||Down(0x5c);

    static int Main(string[] args)
    {
        try{
            using var identity=WindowsIdentity.GetCurrent();
            if(args.Length!=0||!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator)
                ||!string.Equals(Environment.ProcessPath,F1Link.Executable,StringComparison.OrdinalIgnoreCase))return 2;
            nint window=FindWindow(null,F1Link.Window);
            if(window==0||GetWindowThreadProcessId(window,out int pid)==0)return 3;
            using var self=Process.GetCurrentProcess();
            using var host=Process.GetProcessById(pid);
            if(host.SessionId!=self.SessionId||!F1Link.InstalledFor(host.MainModule?.FileName))return 4;
            var prefix=F1Link.Prefix(pid);
            using var stop=EventWaitHandle.OpenExisting(prefix+"stop");
            using var press=EventWaitHandle.OpenExisting(prefix+"press");
            using var ready=EventWaitHandle.OpenExisting(prefix+"ready");
            using var closed=EventWaitHandle.OpenExisting(prefix+"closed");
            using var ended=new ManualResetEvent(false);
            // Wait on the host process itself, including when it is terminated.
            ended.SafeWaitHandle=new(host.Handle,ownsHandle:false);
            if(host.HasExited||stop.WaitOne(0))return 5;
            WaitHandle[] signals=[stop,ended];
            var edge=new F1Edge(Down(0x70));
            ready.Set();
            try{
                // The normal host retains RegisterHotKey. Only test the F1 down
                // edge and its modifiers; do not intercept or inject any input.
                while(WaitHandle.WaitAny(signals,12)==WaitHandle.WaitTimeout){
                    bool down=Down(0x70);
                    if(!edge.Check(down,down&&Modified()))continue;
                    if(host.HasExited||stop.WaitOne(0))break;
                    AllowSetForegroundWindow(pid);
                    press.Set();
                }
            }finally{ready.Reset();closed.Set();}
            return 0;
        }catch(Exception){return 6;}
    }
}
