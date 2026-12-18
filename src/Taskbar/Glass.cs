#nullable disable
using System;
using System.Diagnostics;
using System.Threading;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Drawing;
using System.Windows.Forms;
using System.Collections.Generic;

namespace DesktopKit;
internal static class Glass {
    const string ClassName="DesktopKit.Glass.Taskbar.0B2FE9E6.v1";
    static readonly Guid Tap=new Guid("0b2fe9e6-6fd7-4204-a993-65363804dd61");
    static readonly string Native=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"DesktopKit.Xaml.dll");
    public static readonly int Self=Environment.ProcessId;
    public static readonly string LogFile=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"DesktopKit","Taskbar","Glass.log");
    public const uint Status=0x8141, On=0x8142, Off=0x8143;
    public static volatile int ShellId;
    static readonly object sync=new object();
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr FindWindow(string cls,string title);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr FindWindowEx(IntPtr parent,IntPtr last,string cls,string title);
    [DllImport("user32.dll")]static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr wnd,out int id);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr SendMessageTimeout(IntPtr wnd,uint msg,IntPtr wp,IntPtr lp,uint flags,uint timeout,out IntPtr value);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]public static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll")]public static extern bool SetProcessDpiAwarenessContext(IntPtr dpi);
    [DllImport("user32.dll")]public static extern int GetSystemMetrics(int item);
    [DllImport("Windows.UI.Xaml.dll",ExactSpelling=true,CharSet=CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern int InitializeXamlDiagnosticsEx(string connection,int explorerPid,string xaml,string component,Guid cls,string data);
    public static void Log(string message){
        lock(sync){
            try{
                Directory.CreateDirectory(Path.GetDirectoryName(LogFile));
                if(File.Exists(LogFile)&&new FileInfo(LogFile).Length>1024*1024) File.Copy(LogFile,LogFile+".last",true);
                string line=DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff")+"   "+Self+"   "+message+Environment.NewLine;
                if(File.Exists(LogFile)&&new FileInfo(LogFile).Length>1024*1024)File.WriteAllText(LogFile,line,Encoding.UTF8);
                else File.AppendAllText(LogFile,line,Encoding.UTF8);
            }catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }
    static int Pid(IntPtr hwnd){
        int n=0;if(hwnd!=IntPtr.Zero)GetWindowThreadProcessId(hwnd,out n);return n;
    }
    static bool Eq(string a,string b){return String.Equals(a,b,StringComparison.OrdinalIgnoreCase);}
    public static int CurrentShell(){
        int id=Pid(FindWindow("Shell_TrayWnd",null));
        return id==Pid(GetShellWindow())?id:0;
    }
    static IntPtr Bridge(int pid){
        IntPtr w=IntPtr.Zero;
        while((w=FindWindowEx(new IntPtr(-3),w,ClassName,null))!=IntPtr.Zero)if(Pid(w)==pid)return w;
        return IntPtr.Zero;
    }
    public static int Send(int pid,uint action){
        if(pid==0)return 0;
        IntPtr w=Bridge(pid), result;
        if(w==IntPtr.Zero)return 0;
        if(SendMessageTimeout(w,action,new IntPtr(Self),IntPtr.Zero,0x23,1800,out result)==IntPtr.Zero)return -1;
        return result.ToInt32();
    }
    public static int[] Trace(int pid){
        try{
            using(var map=MemoryMappedFile.OpenExisting(@"Local\DesktopKit.Glass."+pid+".0B2FE9E6",MemoryMappedFileRights.Read))
            using(var v=map.CreateViewAccessor(0,64,MemoryMappedFileAccess.Read)){
                int[] result=new int[16];v.ReadArray<int>(0,result,0,result.Length);return result;
            }
        }catch(Exception){return new int[16];}
    }
    public static string Counters(int pid){
        var a=Trace(pid);
        return String.Format("Explorer={0}  状态={1}  订阅={2}  节点={3}  背景组={4}  填充={5}  分隔线={6}  HRESULT=0x{7:X8}  UI线程={8}  扫描={9}  应用={10}  还原={11}  异常退出恢复={12}",
            pid,a[0],a[1],a[2],a[3],a[4],a[5],a[6],a[7],a[8],a[9],a[10],a[11])+
            String.Format("  框架={0}  匹配名称={1}  矩形={2}  跳过={3}",a[12],a[13],a[14],a[15]);
    }
    public static string Describe(int n){
        switch(n){
            case -1:return "任务栏响应超时，请稍后重试";
            case 0:return "未连接到透明组件";
            case 1:return "正在检查任务栏结构";
            case 2:return "已识别背景和分隔线";
            case 3:return "背景和分隔线的不透明度均已读回为零";
            case 4:return "已恢复原样式，组件休眠";
            case 5:return "原控制程序已结束，组件已自动还原";
            case 10:return "没有找到完整的背景和分隔线，已停止";
            case 11:return "任务栏元素不唯一，已停止";
            case 12:return "无法读取当前系统的任务栏元素";
            case 13:return "任务栏元素已失效";
            case 14:return "无法解除诊断订阅，未应用样式";
            case 15:return "样式写入或读回失败，请查看记录";
            case 16:return "未能确认样式已恢复，请再次停用";
            case 17:return "组件遇到异常，已停止操作";
            case 18:return "另一实例占用或组件路径不匹配";
            default:return "未知状态 "+n;
        }
    }
    static void CheckFile(){
        if(!File.Exists(Native))throw new IOException("找不到配套的 DesktopKit.Xaml.dll，请保留完整文件夹。");
        using(var sha=SHA256.Create())
        using(var file=File.OpenRead(Native)){
            if(!Eq(BitConverter.ToString(sha.ComputeHash(file)).Replace("-",""),Build.Hash))throw new IOException("配套组件校验不符，请使用同一版本的程序与组件。");
        }
    }
    public static int Preflight(out bool loaded){
        loaded=false;
        int id=CurrentShell();
        if(id==0)throw new InvalidOperationException("系统任务栏尚未就绪。");
        if(GetSystemMetrics(80)!=1)throw new InvalidOperationException("此版仅验证单屏，检测到多个显示器。");
        foreach(var p in Process.GetProcessesByName("TranslucentTB"))using(p){
            using(var self=Process.GetCurrentProcess())if(p.SessionId==self.SessionId)throw new InvalidOperationException("请从托盘退出 TranslucentTB，再检查环境。");
        }
        bool xaml=false;
        using(Process p=Process.GetProcessById(id)){
            if(!Eq(p.MainModule.FileName,Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe")))throw new InvalidOperationException("未识别 Windows 系统任务栏，已停止。");
            foreach(ProcessModule m in p.Modules){
                if(Eq(m.ModuleName,"ExplorerTAP.dll"))throw new InvalidOperationException("旧组件 ExplorerTAP.dll 仍在运行。请手动重启 Windows 资源管理器后重新检查。");
                if(Eq(m.ModuleName,"Taskbar.View.dll"))xaml=true;
                if(Eq(m.ModuleName,"DesktopKit.Xaml.dll")){
                    if(!Eq(m.FileName,Native))throw new InvalidOperationException("旧版透明组件仍驻留，请重启资源管理器一次。");
                    loaded=true;
                }
            }
        }
        if(!xaml)throw new InvalidOperationException("等待 Windows 11 的 XAML 任务栏就绪。");
        CheckFile();
        if(id!=CurrentShell())throw new InvalidOperationException("资源管理器正在重启。");
        return id;
    }
    static void Connect(int id){
        int hr=0;
        for(int i=1;i<=32;i++){
            if(CurrentShell()!=id)throw new InvalidOperationException("任务栏进程已变化。");
            hr=InitializeXamlDiagnosticsEx("VisualDiagConnection"+i,id,"",Native,Tap,null);
            if(hr!=unchecked((int)0x80070490))break;
        }
        Log("XAML Diagnostics 0x"+hr.ToString("X8")+"  Explorer="+id);
        if(hr<0)throw new InvalidOperationException("无法建立 XAML 诊断会话，错误 0x"+hr.ToString("X8")+"。");
    }
    public static int Start(CancellationToken cancellation){
        bool loaded;
        int id=Preflight(out loaded);ShellId=id;
        Log("检查通过，旧组件不存在。Explorer="+id+"  已驻留="+loaded);
        cancellation.ThrowIfCancellationRequested();if(!loaded && Bridge(id)==IntPtr.Zero)Connect(id);
        int n=0;
        for(int i=0;i<80;i++){
            if(id!=CurrentShell())throw new InvalidOperationException("检查期间任务栏已重启。");
            cancellation.ThrowIfCancellationRequested();int st=Trace(id)[0];if(st>=10){n=st;break;}
            n=Send(id,Status); if(n>1)break; Thread.Sleep(100);
        }
        cancellation.ThrowIfCancellationRequested(); if(n==2||n==4||n==5){
            bool resident;
            if(Preflight(out resident)!=id || !resident)throw new InvalidOperationException("任务栏状态已改变。");
            n=Send(id,On);
            if(n==3)n=Send(id,Status);
            if(n!=3)Send(id,Off);
        }
        Log(Describe(n)+"  "+Counters(id));
        return n;
    }
    public static int Stop(){
        int id=ShellId;
        if(id==0 || id!=CurrentShell())return 0;
        int n=Send(id,Off);
        Log("停用 "+Describe(n)+"  "+Counters(id));return n;
    }
}

