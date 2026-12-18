using System.Text.Json;
namespace DesktopKit.Fans;

sealed record Curve(int[] Degrees,int[] Percent)
{
    public static Curve Default()=>new([0,40,55,70,80],[40,40,55,75,100]);
    public string? Error(){
        if(Degrees?.Length!=5||Percent?.Length!=5||Degrees[0]!=0||Percent[^1]!=100)
            return "需设置五个点，起点为 0 °C，最晚在 80 °C 满速。";
        for(int i=0;i<5;i++){
            if(Degrees[i] is <0 or >80||i>0&&Degrees[i]-Degrees[i-1]<3)return "控制点温度至少递增 3 °C。";
            if(Percent[i] is <40 or >100||i>0&&Percent[i]<Percent[i-1])return "转速范围 40% 到 100%，不能随温度升高而降低。";
        }
        if(At(60)<55||At(70)<70)return "请让 60 °C 时至少达到 55%，70 °C 时至少达到 70%。";
        return null;
    }
    public double Interpolate(double t){
        if(!double.IsFinite(t))throw new InvalidOperationException("无效温度。");
        int i=Array.FindLastIndex(Degrees,x=>x<=t);
        if(i<0)return Percent[0];
        if(i>=4)return Percent[^1];
        double fraction=(t-Degrees[i])/(Degrees[i+1]-Degrees[i]);
        return Percent[i]+fraction*(Percent[i+1]-Percent[i]);
    }
    public int At(double t)=>(int)Math.Round(Interpolate(t),MidpointRounding.AwayFromZero);
}
sealed record Presets(int SchemaVersion,Curve Case)
{
    public static Presets Defaults()=>new(1,Curve.Default());
    public string? Error()=>SchemaVersion!=1||Case==null?"预设格式不兼容。":Case.Error();
}

sealed class Store(string path)
{
    public bool Locked{get;private set;}
    public bool HasFile=>File.Exists(path);
    static readonly JsonSerializerOptions Format=new(){WriteIndented=true,PropertyNamingPolicy=JsonNamingPolicy.CamelCase};
    static Presets LoadFile(string file){
        var p=JsonSerializer.Deserialize<Presets>(File.ReadAllText(file),Format);
        if(p==null||p.Error()!=null)throw new InvalidDataException("预设文件不兼容或损坏，原文件已保留。");
        return p;
    }
    public Presets Load(){
        if(!File.Exists(path))return Presets.Defaults();
        try{return LoadFile(path);}catch{Locked=true;return Presets.Defaults();}
    }
    public void Save(Presets value){
        if(Locked||value.Error()!=null)throw new InvalidDataException("不能覆盖当前预设。");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            using(var f=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                JsonSerializer.Serialize(f,value,Format);f.Flush(true);
            }
            if(File.Exists(path)){
                LoadFile(path);
                File.Replace(tmp,path,null);
            }else File.Move(tmp,path);
        }finally{if(File.Exists(tmp))File.Delete(tmp);}
    }
}


enum FanRole { Unknown, Cpu, CaseCandidate }
// User-observed wiring applies only to this machine, board and controller.
// The file records a protected CPU header. It never grants permission to start a curve.
sealed record Wiring(int SchemaVersion,string Computer,string Board,string Controller,int CpuHeader)
{
    public const string Model="ASUS PRIME B660M-K D4";
    public const string Chip="/lpc/nct6798d/0";
    public static Wiring? Load(string file){
        try{return JsonSerializer.Deserialize<Wiring>(File.ReadAllText(file));}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException){return null;}
    }
    public FanRole Identify(string machine,string board,string controller,int sensorIndex){
        if(SchemaVersion!=1||CpuHeader!=2||!string.Equals(machine,Computer,StringComparison.OrdinalIgnoreCase)||
           Board!=Model||board!=Model||Controller!=Chip||controller!=Chip)return FanRole.Unknown;
        return sensorIndex switch{1=>FanRole.Cpu,0=>FanRole.CaseCandidate,_=>FanRole.Unknown};
    }
    public static bool ProtectedId(string id)=>id.EndsWith(Chip+"/fan/1",StringComparison.OrdinalIgnoreCase);
}
sealed record Channel(string Id,string Name,bool Gpu,int? Rpm,int? Duty,bool CanSet,bool Automatic=true,FanRole Role=FanRole.Unknown);
sealed record Reading(double? Gpu,double? Cpu,Channel[] Fans,string Graphics,string Board,string Issue,bool Conflict)
{
    public double? Temperature=>Cpu is >=1 and <=120&&Gpu is >=1 and <=120?Math.Max(Cpu.Value,Gpu.Value):null;
}
interface IThermalIO:IDisposable
{
    Reading Read();
    void Set(string id,int value);
    void Restore(string id);
}
sealed record Plan(Presets Settings,string CaseHeader);
sealed class Regulator(IThermalIO device)
{
    Plan? plan;
    string? changed;
    long lastPoll;
    int? lastValue;
    int missed,stall;
    public bool Active=>plan!=null;
    public bool Pending=>changed!=null&&!Active;
    public Dictionary<string,int> Targets()=>plan!=null&&lastValue.HasValue?new(){[plan.CaseHeader]=lastValue.Value}:new();
    static void Require(bool test,string error){if(!test)throw new InvalidOperationException(error);}
    static Channel Header(Reading r,Plan p){
        Require(!r.Conflict,"Fan Control 正在运行。已阻止接管。");
        Require(!string.IsNullOrWhiteSpace(p.CaseHeader),"请先确认机箱接口。");
        var ch=r.Fans.SingleOrDefault(c=>c.Id==p.CaseHeader)??throw new InvalidOperationException("机箱风扇已断开。");
        Require(!ch.Gpu&&!ch.Id.StartsWith("gpu/",StringComparison.OrdinalIgnoreCase)&&ch.CanSet&&
                ch.Role==FanRole.CaseCandidate&&!Wiring.ProtectedId(ch.Id),"该通道仅供监测。");
        Require(r.Fans.Any(f=>!f.Gpu&&f.Role==FanRole.Cpu&&f.Rpm is >0 and <30000),"CPU 风扇转速不可用。");
        Require(ch.Duty is >=0 and <=100&&ch.Rpm is >=0 and <30000,"机箱风扇反馈异常。");
        Require(r.Temperature.HasValue,"CPU 或显卡温度不可用。");
        return ch;
    }
    public static void Validate(Reading r,Plan p){
        Require(p.Settings.Error()==null,"请检查机箱曲线。");
        var ch=Header(r,p);
        Require(ch.Automatic&&ch.Rpm>0,"该接口没有转速，或已被其他程序接管。");
    }
    public void Begin(Reading r,Plan p,long now){
        Require(!Active&&!Pending,"请先恢复自动控制。");
        Validate(r,p);
        plan=p;lastPoll=now;lastValue=null;missed=stall=0;
        Tick(r,now);
    }
    public void Tick(Reading r,long now){
        if(plan==null)return;
        try{
            Require(now>=lastPoll&&now-lastPoll<=4500,"采样超时。");
            lastPoll=now;
            var ch=Header(r,plan);
            stall=ch.Rpm==0?stall+1:0;
            Require(stall<3,"机箱风扇连续无转速。");
            missed=lastValue.HasValue&&Math.Abs(ch.Duty!.Value-lastValue.Value)>6?missed+1:0;
            Require(missed<4,"控制值未生效。");
            int speed=plan.Settings.Case.At(r.Temperature!.Value);
            Require(speed is >=40 and <=100,"曲线超出调速范围。");
            if(lastValue!=speed){
                changed=ch.Id;
                device.Set(ch.Id,speed);
                lastValue=speed;
            }
        }catch{Stop();throw;}
    }
    public bool Stop(){
        plan=null;lastValue=null;
        if(changed!=null){
            try{device.Restore(changed);changed=null;}catch{return false;}
        }
        return true;
    }
}


// Only the protected, installed fan program can create this record after the
// user accepts a particular curve. A change in curve or machine invalidates it.
sealed record CurveApproval(int Version,string Computer,string Header,Presets Settings)
{
    public const string Output=Wiring.Model+Wiring.Chip+"/fan/0";
    public const string CpuInput=Wiring.Model+Wiring.Chip+"/fan/1";
    public static CurveApproval? Load(string path){
        try{return JsonSerializer.Deserialize<CurveApproval>(File.ReadAllText(path));}
        catch(Exception e)when(e is IOException or UnauthorizedAccessException or JsonException){return null;}
    }
    public bool Matches(string machine,Presets saved){
        return Version==1&&Computer==machine&&Header==Output&&Settings!=null&&Settings.Error()==null&&saved.Error()==null&&
            Settings.Case.Degrees.SequenceEqual(saved.Case.Degrees)&&Settings.Case.Percent.SequenceEqual(saved.Case.Percent);
    }
    public static void Remember(string path,Plan plan){
        if(plan.CaseHeader!=Output||plan.Settings.Error()!=null)throw new InvalidOperationException("接口或曲线无效。");
        var consent=new CurveApproval(1,Environment.MachineName,Output,plan.Settings);
        var scratch=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            File.WriteAllText(scratch,JsonSerializer.Serialize(consent));
            File.Move(scratch,path,true);
        }finally{if(File.Exists(scratch))File.Delete(scratch);}
    }
}
sealed class ResumeCheck(CurveApproval permission)
{
    int count;
    public Plan? Inspect(Reading data){
        try{
            if(data.Board!=Wiring.Model||data.Issue!=""||permission.Header!=CurveApproval.Output||
               !data.Fans.Any(x=>x.Id==CurveApproval.CpuInput&&!x.Gpu&&x.Role==FanRole.Cpu&&x.Rpm is >0 and <30000))
                throw new InvalidOperationException("接线或 CPU 风扇反馈与原记录不符。");
            var plan=new Plan(permission.Settings,permission.Header);
            Regulator.Validate(data,plan);
            return ++count>=3?plan:null;
        }catch{count=0;throw;}
    }
    public void Reset()=>count=0;
}
