using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Win32;

namespace DesktopKit;

internal sealed class Settings
{
    readonly string file;
    readonly string backup;
    JsonObject data = Empty();
    bool usingBackup;
    public bool Locked { get; private set; }
    public string Notice { get; private set; } = "";
    public bool FirstRun { get; }
    public string DirectoryPath => Path.GetDirectoryName(file)!;

    static JsonObject Empty() => new() {
        ["schemaVersion"]=1, ["host"]=new JsonObject { ["startAtLogin"]=false },
        ["modules"]=new JsonObject()
    };

    static JsonObject Read(string filename)
    {
        var root=JsonNode.Parse(File.ReadAllText(filename)) as JsonObject ?? throw new InvalidDataException();
        int n=root["schemaVersion"]?.GetValue<int>() ?? throw new InvalidDataException();
        if(n>1) throw new FutureVersion();
        if(n!=1 || root["host"]?["startAtLogin"]?.GetValue<bool>() is null ||
           root["modules"] is not JsonObject modules) throw new InvalidDataException();
        foreach(var entry in modules)
            if(entry.Value?["enabled"]?.GetValue<bool>() is null) throw new InvalidDataException();
        return root;
    }
    sealed class FutureVersion : Exception { }

    public Settings(string directory)
    {
        file=Path.Combine(directory,"settings.json");
        backup=file+".bak";
        FirstRun=!File.Exists(file)&&!File.Exists(backup);
        if(FirstRun)return;
        try {
            try {data=Read(file);}
            catch(FutureVersion){throw;}
            catch(Exception) {
                data=Read(backup);usingBackup=true;
                Notice="主配置无法读取，已使用上次可用的备份。";
            }
        }
        catch(FutureVersion) { Locked=true;Notice="配置版本较新，原文件已保留。请使用新版工具箱。"; }
        catch(Exception) { Locked=true;Notice="配置和备份无法读取。请打开配置目录检查文件。"; }
    }

    public bool Login => data["host"]!["startAtLogin"]!.GetValue<bool>();
    public bool Enabled(string id) => data["modules"]![id]?["enabled"]?.GetValue<bool>()==true;
    public string? CaptureFolder => data["modules"]!["capture"]?["lastSaveDirectory"] is JsonValue v &&
        v.TryGetValue<string>(out var path) ? path : null;
    public void SaveCaptureFolder(string directory)
    {
        if(String.Equals(CaptureFolder,directory,StringComparison.OrdinalIgnoreCase))return;
        Commit(copy=>{
            var modules=copy["modules"]!.AsObject();
            modules["capture"]??=new JsonObject { ["enabled"]=false };
            modules["capture"]!["lastSaveDirectory"]=directory;
        });
    }
    public void SetEnabled(string id,bool enabled) => Commit(copy => {
        var modules=copy["modules"]!.AsObject();
        if(modules[id]==null) modules[id]=new JsonObject();
        modules[id]!["enabled"]=enabled;
    });
    public void SetLogin(bool enabled) => Commit(copy=>copy["host"]!["startAtLogin"]=enabled);
    public void Initialize() => Commit(_=>{});
    void Commit(Action<JsonObject> edit)
    {
        if(Locked)throw new InvalidOperationException(Notice);
        var staged=(JsonObject)data.DeepClone();edit(staged);
        Directory.CreateDirectory(DirectoryPath);
        string temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        try {
            using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                JsonSerializer.Serialize(stream,staged,new JsonSerializerOptions {WriteIndented=true});
                stream.Flush(true);
            }
            if(File.Exists(file)) {
                try { Read(file); }
                catch(FutureVersion) {Locked=true;Notice="发现更高版本的配置，已停止写入。";throw new IOException(Notice);}
                catch(Exception) when(usingBackup) { /* Preserve the known broken primary separately. */ }
                File.Replace(temp,file,usingBackup ? file+".damaged" : backup);
            } else File.Move(temp,file);
            data=staged;usingBackup=false;Notice="";
        } finally { if(File.Exists(temp)) File.Delete(temp); }
    }
}

internal sealed class LoginRegistration
{
    const string RunKey=@"Software\Microsoft\Windows\CurrentVersion\Run";
    const string ApprovalKey=@"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    readonly string command="\""+Environment.ProcessPath+"\" --login";
    readonly string runKey, name,approvalKey;
    public LoginRegistration(string key=RunKey,string value="DesktopKit",string approval=ApprovalKey)
       =>(runKey,name,approvalKey)=(key,value,approval);
    public bool DisabledByWindows {
        get {
            using var key=Registry.CurrentUser.OpenSubKey(approvalKey);
            return key?.GetValue(name) is byte[] {Length:>0} b && b[0] is 3 or 7;
        }
    }
    public string? Existing {
        get { using var key=Registry.CurrentUser.OpenSubKey(runKey);return key?.GetValue(name)?.ToString(); }
    }
    public bool Ours => string.Equals(Existing,command,StringComparison.OrdinalIgnoreCase);
    public bool IsOn => Ours&&!DisabledByWindows;
    public bool Foreign => Existing!=null&&!Ours;

    public void Change(bool on,Settings config)
    {
        if(config.Locked)throw new InvalidOperationException(config.Notice);
        if(Foreign)throw new InvalidOperationException("已有其他同名启动项，未覆盖。");
        if(on && DisabledByWindows)throw new InvalidOperationException("Windows 已停用此启动项。请在系统的启动应用中恢复。");
        if(on && command.Length>260)throw new InvalidOperationException("当前启动路径过长。");
        using var key=Registry.CurrentUser.CreateSubKey(runKey);
        string? before=key.GetValue(name) as string;
        try {
            if(on) key.SetValue(name,command,RegistryValueKind.String);
            else key.DeleteValue(name,false);
            if(Ours!=on)throw new IOException("启动项校验失败。");
            config.SetLogin(on);
        } catch {
            if(before==null)key.DeleteValue(name,false);
            else key.SetValue(name,before,RegistryValueKind.String);
            throw;
        }
    }
}

internal sealed class Journal(string folder)
{
    DateTime? launchUtc,loginUtc;
    public string FilePath {get;}=Path.Combine(folder,"DesktopKit.log");
    public void Add(string text)
    {
        try {
            Directory.CreateDirectory(folder);
            if(File.Exists(FilePath)&&new FileInfo(FilePath).Length>512*1024)
                File.Move(FilePath,FilePath+".1",true);
            File.AppendAllText(FilePath,$"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}   {Environment.ProcessId}   {text}\r\n",Encoding.UTF8);
        } catch(IOException) {} catch(UnauthorizedAccessException) {}
    }

    // Read the current session's WTSINFOW.LogonTime without logging any account information.
    [DllImport("wtsapi32.dll",EntryPoint="WTSQuerySessionInformationW",ExactSpelling=true)]
    static extern bool Query(nint server,int session,int info,out nint bytes,out int size);
    [DllImport("wtsapi32.dll")] static extern void WTSFreeMemory(nint ptr);
    public static DateTime? SessionLoginUtc()
    {
        if(!Query(0,-1,24,out var ptr,out int length))return null;
        try {
            // x64 WTSINFOW has 8 DWORDs, 70 UTF-16 chars, 4 bytes padding, then 5 LARGE_INTEGERs.
            if(length<216)return null;
            long ft=Marshal.ReadInt64(ptr,200);
            return ft>0?DateTime.FromFileTimeUtc(ft):null;
        }catch(ArgumentException){return null;}
        finally{WTSFreeMemory(ptr);}
    }
    public string Startup(bool login, DateTime processUtc)
    {
        launchUtc=processUtc;
        loginUtc=null;
        string file=Path.Combine(folder,"last-login.json");
        if(!login) {
            Add($"手动启动 · 进程创建 {processUtc.ToLocalTime():HH:mm:ss.fff}");
            try {
                if(File.Exists(file)){
                    var obj=JsonNode.Parse(File.ReadAllText(file));
                    if(obj?["elapsedMs"]?.GetValue<long>() is long ms)return $"上次登录后 {ms/1000.0:0.00} 秒启动";
                }
            } catch(Exception){}
            return "下次登录后记录启动耗时";
        }
        var stamp=SessionLoginUtc();
        if(stamp==null || stamp>processUtc){ Add("登录启动 · 无法获得有效的会话登录时间");return "未获取到登录时间"; }
        loginUtc=stamp;
        long elapsed=(long)(processUtc-stamp.Value).TotalMilliseconds;
        Add($"登录启动 · 登录 {stamp.Value.ToLocalTime():yyyy-MM-dd HH:mm:ss.fff} · 进程 {processUtc.ToLocalTime():HH:mm:ss.fff} · 延迟 {elapsed} ms");
        try {
            Directory.CreateDirectory(folder);
            File.WriteAllText(file,JsonSerializer.Serialize(new {logonUtc=stamp,processUtc,elapsedMs=elapsed}));
        } catch(IOException){}catch(UnauthorizedAccessException){}
        return $"本次登录后 {elapsed/1000.0:0.00} 秒启动";
    }
    public void EndStartup(){launchUtc=null;loginUtc=null;}
    public void F1Registration(bool success,DateTime timeUtc)
    {
        if(launchUtc is not DateTime start){
            Add(success?"capture · F1 就绪":"capture · F1 未就绪，保留托盘截图");return;
        }
        bool valid=success && timeUtc>=start;
        long? init=valid?(long)(timeUtc-start).TotalMilliseconds:null;
        Add(valid?$"capture · F1 就绪 · 距进程启动 {init} ms":
            success?"capture · F1 就绪，系统时钟变化":"capture · F1 注册未成功，未计入启动耗时");
        if(loginUtc is not DateTime login)return;
        long elapsed=(long)(start-login).TotalMilliseconds;
        long? total=valid?(long)(timeUtc-login).TotalMilliseconds:null;
        if(valid)Add($"登录至 F1 可用 {total} ms · 系统调度 {elapsed} ms · 模块就绪 {init} ms");
        var summary=new {logonUtc=login,processUtc=start,elapsedMs=elapsed,
            f1Registered=success,f1ReadyUtc=valid?(DateTime?)timeUtc:null,processToF1Ms=init,loginToF1Ms=total};
        try{File.WriteAllText(Path.Combine(folder,"last-login.json"),JsonSerializer.Serialize(summary));}
        catch(IOException){}catch(UnauthorizedAccessException){}
    }
}
