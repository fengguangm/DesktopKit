using Microsoft.Win32;
using System.Text.Json.Nodes;
using System.Diagnostics;
using DesktopKit.Capture;
using System.Drawing.Imaging;

namespace DesktopKit;

static class Checks
{
    static int cases;
    static void Require(bool ok,string label)
    {
        if(!ok) throw new Exception("FAILED: "+label);
        Console.WriteLine($"PASS  {++cases:00}  {label}");
    }
    sealed class Sample:IModule
    {
        public int Starts,Stops,Calls,Events;
        public bool ThrowStart,ThrowStop,ThrowCommand;
        public void Start(ModuleRun run)
        {
            Starts++;
            run.Command("probe",()=>{if(ThrowCommand)throw new Exception();Calls++;});
            run.OnTaskbarCreated(_=>Events++);
            if(ThrowStart)throw new InvalidOperationException();
        }
        public void Stop(){Stops++;if(ThrowStop)throw new InvalidOperationException();}
    }
    static void Config(string dir)
    {
        var path=Path.Combine(dir,"settings.json");
        var cfg=new Settings(dir);
        Require(cfg.FirstRun&&!cfg.Locked&&!cfg.Login,"fresh config does not auto-enable modules");
        cfg.Initialize();cfg.SetEnabled("a",true);cfg.SetEnabled("b",true);
        var again=new Settings(dir);
        Require(again.Enabled("a")&&again.Enabled("b"),"switches survive restart");
        File.WriteAllText(path,"{invalid");
        var backup=new Settings(dir);
        Require(backup.Enabled("a")&&!backup.Enabled("b")&&!backup.Locked,"recover last good file");
        string brokenCopy=File.ReadAllText(path);
        var probing=new Settings(dir);
        File.WriteAllText(path,"{\"schemaVersion\":2}");
        try{probing.SetEnabled("a",false);}catch(IOException){}
        Require(probing.Locked && File.ReadAllText(path)=="{\"schemaVersion\":2}","preserve newer config replaced during recovery");
        File.WriteAllText(path,brokenCopy);
        backup.SetEnabled("b",true);
        Require(new Settings(dir).Enabled("b")&&File.Exists(path+".damaged"),"save after recovery keeps damaged file");
        var good=File.ReadAllText(path);
        var next=JsonNode.Parse(good)!;next["schemaVersion"]=9;string payload=next.ToJsonString();
        File.WriteAllText(path,payload);var future=new Settings(dir);
        try{future.SetEnabled("b",false);}catch(InvalidOperationException){}
        Require(future.Locked&&File.ReadAllText(path)==payload,"future schema preserved even with valid backup");
        File.WriteAllText(path,"{");File.WriteAllText(path+".bak","broken");
        var broken=new Settings(dir);
        Require(broken.Locked&&!broken.Enabled("a"),"invalid primary and backup => tray only");
        File.WriteAllText(path,good);
        var extra=JsonNode.Parse(good)!;extra["modules"]!["a"]!["customField"]="kept";
        File.WriteAllText(path,extra.ToJsonString());
        new Settings(dir).SetEnabled("b",false);
        Require(File.ReadAllText(path).Contains("kept"),"preserve unrelated fields");
    }
    static void RegistryCheck(string dir)
    {
        string key=@"Software\DesktopKit-Check-"+Guid.NewGuid().ToString("N");
        var cfg=new Settings(dir);
        var reg=new LoginRegistration(key,"DesktopKit",key);
        // Test key only; this is never a Windows startup key.
        var other=new LoginRegistration(key,"DesktopKit",key+"-Approval");
        try{
            reg.Change(true,cfg);
            Require(reg.Ours && reg.Existing=="\""+Environment.ProcessPath+"\" --login" && new Settings(dir).Login,"quoted startup command and saved switch");
            other.Change(false,cfg);
            Require(!reg.Ours&&!new Settings(dir).Login,"remove only toolkit value");
            using var testKey=Registry.CurrentUser.CreateSubKey(key);
            testKey.SetValue("DesktopKit","foreign");
            try{reg.Change(true,cfg);}catch(InvalidOperationException){}
            Require(reg.Existing=="foreign","no overwrite of foreign startup item");
            testKey.DeleteValue("DesktopKit");
            using var approval=Registry.CurrentUser.CreateSubKey(key+"-Approval");
            approval.SetValue("DesktopKit",new byte[]{3,0,0,0},RegistryValueKind.Binary);
            try{other.Change(true,cfg);}catch(InvalidOperationException){}
            Require(!other.Ours && other.DisabledByWindows,"do not enable disabled startup entry");
        }finally{
            Registry.CurrentUser.DeleteSubKey(key,false);Registry.CurrentUser.DeleteSubKey(key+"-Approval",false);
        }
    }
    static void Modules(string dir)
    {
        var cfg=new Settings(dir);
        var stable=new Sample();var bad=new Sample{ThrowStart=true};
        Feature[] catalog=[new("a","A","",()=>stable),new("b","B","",()=>bad)];
        var host=new ModuleHost(cfg,new Journal(dir),new Shortcuts(0),catalog,()=>{},()=>{});
        host.StartEnabled();
        Require(stable.Starts==1&&bad.Starts==0 &&host.CommandCount==1,"only enabled modules start");
        var b=host.Slots[1];
        host.Switch(b);
        Require(b.NeedsRetry&&bad.Stops==1&&host.CommandCount==1,"partial startup cleaned up");
        host.TaskbarCreated();
        Require(stable.Events==1&&bad.Events==0,"notify running module only");
        bad.ThrowStart=false;host.Retry(b);
        Require(!b.NeedsRetry&&stable.Starts==1&&stable.Stops==0&&host.CommandCount==2,"retry failed module in isolation");
        var old=b.Run!.Commands.Single();
        host.Retry(b);old.Execute();
        Require(bad.Calls==0&&bad.Starts==3&&bad.Stops==2&&stable.Starts==1&&host.CommandCount==2,"one stop/start; stale command ignored");
        bad.ThrowStop=true;host.Retry(b);
        Require(bad.Starts==3&&b.NeedsRetry&&host.CommandCount==1,"failed stop prevents a second instance");
        bad.ThrowStop=false;host.Retry(b);
        bad.ThrowCommand=true;b.Run!.Commands.Single().Execute();
        Require(b.NeedsRetry&&new Settings(dir).Enabled("b"),"command exception does not disable preference");
        bad.ThrowCommand=false;
        for(int i=0;i<50;i++)host.Retry(b);
        host.TaskbarCreated();
        Require(bad.Events==1&&stable.Events==2&&host.CommandCount==2,"50 retries without duplicated commands or callbacks");
        host.Switch(b);host.End();host.End();
        Require(host.CommandCount==0&&host.RegisteredKeys==0&&stable.Stops==1,"idempotent shutdown");
    }
    static void CaptureTests(string dir)
    {
        var edge=new F1Edge(true);
        Require(!edge.Check(true,false)&&!edge.Check(false,false),"ignore F1 already down at helper start");
        Require(edge.Check(true,false)&&!edge.Check(true,false),"one request per F1 press");
        Require(!edge.Check(false,false)&&edge.Check(true,false),"release allows a new F1 press");
        edge.Check(false,true);
        Require(!edge.Check(true,true)&&!edge.Check(true,false),"modified F1 remains suppressed after modifier release");
        Require(!edge.Check(false,false)&&edge.Check(true,false),"bare F1 works after modified F1");
        Require(F1Link.Prefix(12)!=F1Link.Prefix(123)&&!F1Link.Prefix(123).StartsWith(F1Link.Prefix(12)),"F1 signals scoped to host process");
        Require(!F1Link.InstalledFor(Path.Combine(dir,"DesktopKit.exe")),"unrelated copy cannot start installed F1 helper");
        Selection s=new(new Rectangle(-800,-120,2720,1200));
        s.Begin(new(120,75),5);s.End(new(-120,-25));
        Require(s.Area==new Rectangle(-120,-25,240,100)&&s.Source==new Rectangle(680,95,240,100),"negative origin, inverse cross-screen drag");
        s.Begin(new(-120,-25),5);s.End(new(-200,-55));
        Require(s.Area==new Rectangle(-200,-55,320,130),"resize top-left corner");
        s.Begin(new(120,0),5);s.End(new(300,30));
        Require(s.Area==new Rectangle(-200,-55,500,130),"resize right edge without vertical drift");
        s.Begin(new(-110,10),5);s.End(new(-800,-120));
        Require(s.Area==new Rectangle(-800,-120,500,130),"move clipped to desktop, size unchanged");
        s.Begin(new(-300,-30),5);s.End(new(-400,-30));
        Require(s.Area.Right==-400&&s.Area.Left==-800,"move single edge after clamp");
        s.Begin(new(500,300),5);s.End(new(500,300));
        Require(!s.HasArea,"zero-area click");
        s.Begin(new(-800,-120),5);s.End(new(1919,1079));
        Require(s.Area==s.Desktop,"last physical screen pixel is selectable");
        s.Begin(new(1919,1079),5);s.End(new(1500,850));
        Require(s.Area.Right==1500&&s.Area.Bottom==850,"resize from far edge");
        using var image=new Bitmap(5,3,PixelFormat.Format32bppRgb);
        image.SetPixel(0,0,Color.FromArgb(0x12,0x34,0x56));image.SetPixel(4,2,Color.FromArgb(0xA1,0xB2,0xC3));
        var dib=ImageOutput.Dib(image);
        Require(dib.Length==124+5*3*4&&BitConverter.ToUInt32(dib,0)==124&&BitConverter.ToUInt16(dib,14)==32&&BitConverter.ToUInt32(dib,16)==3,"DIBV5 header and stride");
        Require(BitConverter.ToUInt32(dib,124+16)==0xFFA1B2C3&&BitConverter.ToUInt32(dib,124+40)==0xFF123456,"DIBV5 orientation, channels, alpha");
        using var ms=new MemoryStream(ImageOutput.Png(image));
        using var check=new Bitmap(ms);
        Require(check.GetPixel(0,0).ToArgb()==image.GetPixel(0,0).ToArgb() && check.Size==image.Size,"lossless PNG encoding");
        string path=Path.Combine(dir,"verify.png");
        ImageOutput.SavePng(image,path,CancellationToken.None);
        var contents=File.ReadAllBytes(path);
        Require(contents.SequenceEqual(ms.ToArray()),"file and clipboard PNG agree");
        try{ImageOutput.SavePng(image,path,new CancellationToken(true));}catch(OperationCanceledException){}
        Require(contents.SequenceEqual(File.ReadAllBytes(path))&&Directory.GetFiles(dir,".DesktopKit-*.tmp").Length==0,"cancelled save preserves file and leaves no temp file");
        var cfg=new Settings(dir);
        cfg.SetEnabled("capture",true);cfg.SaveCaptureFolder(dir);
        cfg.SetEnabled("capture",false);
        Require(new Settings(dir).CaptureFolder==dir,"remember directory across stop and restart");
    }
    [STAThread] static void Main()
    {
        var id=Guid.NewGuid().ToString("N");
        string dir=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"DesktopKitChecks-"+id)).FullName;
        try{
            Config(dir);RegistryCheck(dir);Modules(dir);CaptureTests(dir);
            DateTime? logon=Journal.SessionLoginUtc();
            Console.WriteLine($"WTS session logon (local): {logon?.ToLocalTime():yyyy-MM-dd HH:mm:ss.fff}");
            Require(logon!=null&&logon<=DateTime.UtcNow,"real Windows session timestamp available");
            var journal=new Journal(dir);
            var start=Process.GetCurrentProcess().StartTime.ToUniversalTime();
            journal.Startup(true,start);
            var timing=JsonNode.Parse(File.ReadAllText(Path.Combine(dir,"last-login.json")))!;
            Require(timing["elapsedMs"]!.GetValue<long>()==(long)(start-logon!.Value).TotalMilliseconds,"login measurement calculation in test directory");
            JsonNode ReadTiming()=>JsonNode.Parse(File.ReadAllText(Path.Combine(dir,"last-login.json")))!;
            journal.F1Registration(true,start.AddMilliseconds(175));
            var ready=ReadTiming();
            Require(ready["processToF1Ms"]!.GetValue<long>()==175 &&
                ready["loginToF1Ms"]!.GetValue<long>()==(long)(start.AddMilliseconds(175)-logon!.Value).TotalMilliseconds,
                "separate scheduling and hotkey registration times");
            journal.Startup(true,start);journal.F1Registration(false,start.AddMilliseconds(50));
            journal.EndStartup();journal.F1Registration(true,start.AddSeconds(2));
            Require(ReadTiming()["f1Registered"]!.GetValue<bool>()==false && ReadTiming()["loginToF1Ms"]==null,
                "conflict recorded once, later retry not counted as login latency");
            journal.Startup(false,start);journal.F1Registration(true,start.AddMilliseconds(75));
            Require(ReadTiming()["f1Registered"]!.GetValue<bool>()==false,"manual launch preserves login data");
            FanChecks.Run(dir,Require);
            Console.WriteLine($"Total {cases} checks passed");
        }finally {
            foreach(var file in Directory.EnumerateFiles(dir))File.Delete(file);
            Directory.Delete(dir);
        }
    }
}
