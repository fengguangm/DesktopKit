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

// A group is one positively identified header, or all unlabelled fan headers.
sealed record Profile(bool Included,Curve Line);
sealed record Presets(int SchemaVersion,Dictionary<string,Profile> Groups)
{
    public static Presets Defaults()=>new(2,new());
    public Profile For(string key)=>Groups.GetValueOrDefault(key)??new(true,Curve.Default());
    public Presets With(string key,Profile value)=>new(2,new(Groups){[key]=value});
    public string? Error(){
        if(SchemaVersion!=2||Groups==null||Groups.Count>128)return "预设版本或数量异常。";
        foreach(var (key,p) in Groups){
            if(string.IsNullOrWhiteSpace(key)||p?.Line==null)return "预设格式不兼容。";
            if(p.Line.Error() is {} error)return error;
        }
        return null;
    }
    public bool SameAs(Presets saved)=>Error()==null&&saved.Error()==null&&Groups.Count==saved.Groups.Count&&
        Groups.All(x=>saved.Groups.TryGetValue(x.Key,out var p)&&x.Value.Included==p.Included&&
            x.Value.Line.Degrees.SequenceEqual(p.Line.Degrees)&&x.Value.Line.Percent.SequenceEqual(p.Line.Percent));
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


enum FanRole { ReadOnly, Cpu, Case, Shared }

static class FanRouting
{
    // Both names are supplied by the Super I/O driver, never inferred from an RPM or an index.
    static (FanRole role,string number) Parse(string name){
        string label=System.Text.RegularExpressions.Regex.Replace(name.ToUpperInvariant(),@"[\s_#-]+","");
        if(label.Contains("PUMP")||label.Contains("AIO")||label.Contains("GPU")||label.Contains("WATER")||
           label.Contains("FLOW")||label.Contains("水泵"))return (FanRole.ReadOnly,"");
        var match=System.Text.RegularExpressions.Regex.Match(label,@"^(CPU(?:OPTIONAL|OPT)?(?:FAN)?|(?:CHASSIS|CHA|CASE|SYSTEM|SYS)(?:FAN)?|FAN|PWM)(?:CONTROL)?(\d*)(?:PWM|DC)?(?:CONTROL)?$");
        if(!match.Success)return (FanRole.ReadOnly,"");
        string prefix=match.Groups[1].Value;
        return (prefix.StartsWith("CPU",StringComparison.Ordinal)?FanRole.Cpu:
               prefix is "FAN" or "PWM"?FanRole.Shared:FanRole.Case,match.Groups[2].Value);
    }
    public static FanRole Classify(string tach,string control){
        var a=Parse(tach);var b=Parse(control);
        if(a.role==FanRole.ReadOnly||b.role==FanRole.ReadOnly)return FanRole.ReadOnly;
        // A generic "PWM #n" neither identifies a purpose nor overrides a named fan.
        if(a.role==FanRole.Shared&&b.role!=FanRole.Shared)return b.role;
        if(b.role==FanRole.Shared&&a.role!=FanRole.Shared)return a.role;
        if(a.role!=b.role)return FanRole.ReadOnly;
        if(a.number!=""&&b.number!=""&&a.number!=b.number)return FanRole.ReadOnly;
        return a.role;
    }
}
sealed record Channel(string Id,string Name,bool Gpu,int? Rpm,int? Duty,bool CanSet,bool Automatic=true,FanRole Role=FanRole.ReadOnly)
{
    public bool Eligible=>!Gpu&&CanSet&&!string.IsNullOrWhiteSpace(Id)&&!Id.StartsWith("gpu/",StringComparison.OrdinalIgnoreCase)
        &&Role is FanRole.Cpu or FanRole.Case or FanRole.Shared;
    public string Key=>Role==FanRole.Shared?"shared":Role+"/"+Id;
}
sealed record FanGroup(string Key,string Name,FanRole Role,Channel[] Members)
{
    public double? Source(Reading sample)=>Role==FanRole.Cpu?sample.Cpu:sample.Temperature;
    public static FanGroup[] Build(IEnumerable<Channel> channels)=>channels.Where(f=>f.Eligible)
        .GroupBy(f=>f.Key,StringComparer.Ordinal)
        .Select(g=>new FanGroup(g.Key,g.First().Role==FanRole.Shared?$"联动风扇 · {g.Count()} 路":g.First().Name,g.First().Role,g.ToArray()))
        .OrderBy(g=>g.Role).ThenBy(g=>g.Key,StringComparer.Ordinal).ToArray();
}
sealed record Reading(double? Gpu,double? Cpu,Channel[] Fans,string Graphics,string Board,string Issue,bool Conflict,bool GpuDetected=false)
{
    public bool UsesGpu=>GpuDetected||Gpu.HasValue||Fans.Any(f=>f.Gpu);
    public double? Temperature=>Cpu is >=1 and <=120 ?
        !UsesGpu?Cpu:Gpu is >=1 and <=120?Math.Max(Cpu.Value,Gpu.Value):null:null;
}
interface IThermalIO:IDisposable
{
    Reading Read();
    void Set(string id,int value);
    void Restore(string id);
}
sealed record Binding(string Id,FanRole Role,string Label);
sealed record Plan(Presets Settings,string Board,bool UseGpu,Binding[] Members)
{
    public static Plan From(Reading data,Presets settings)=>new(settings,data.Board,data.UsesGpu,
        data.Fans.Where(c=>c.Eligible&&settings.For(c.Key).Included)
        .Select(c=>new Binding(c.Id,c.Role,c.Name)).OrderBy(x=>x.Id,StringComparer.Ordinal).ToArray());
    public bool SameHardware(Plan current)=>Members is {Length:>0}&&Board==current.Board&&UseGpu==current.UseGpu&&Members.SequenceEqual(current.Members);
    public Dictionary<string,int> Goals(Reading data,bool starting){
        static void Require(bool ok,string error){
            if(!ok)throw new InvalidOperationException(error);
        }
        Require(!data.Conflict,"检测到 Fan Control，请先退出其他调速程序。");
        Require(string.IsNullOrEmpty(data.Issue),data.Issue);
        Require(Settings.Error()==null,"请检查调速曲线。");
        Require(Members is {Length:>0},"没有参与调速的风扇。");
        Require(!string.IsNullOrWhiteSpace(Board)&&SameHardware(From(data,Settings)),"控制接口、分组或温度源已变化，请重新确认。");
        Require(data.Cpu is >=1 and <=120,"CPU 温度不可用。");
        Require(data.Fans.Select(f=>f.Id).Distinct(StringComparer.Ordinal).Count()==data.Fans.Length,"检测到重复接口。");
        var goals=new Dictionary<string,int>();
        foreach(var group in FanGroup.Build(data.Fans)){
            var profile=Settings.For(group.Key);
            if(!profile.Included)continue;
            double? temp=group.Source(data);
            Require(temp is >=1 and <=120,"温度读数不可用，请检查传感器。");
            int goal=profile.Line.At(temp!.Value);
            Require(goal is >=40 and <=100,"调速超出范围。");
            foreach(var fan in group.Members){
                Require(fan.Rpm is >0 and <30000&&fan.Duty is >=0 and <=100,fan.Name+" 转速或控制反馈异常。");
                Require(!starting||fan.Automatic,fan.Name+" 已由其他程序调速。");
                goals.Add(fan.Id,goal);
            }
        }
        return goals;
    }
}

sealed class Regulator(IThermalIO device)
{
    Plan? plan;
    long lastPoll;
    readonly HashSet<string> changed=new();
    readonly Dictionary<string,int> last=new(),misses=new();
    public bool Active=>plan!=null;
    public bool Pending=>changed.Count>0&&!Active;
    public Dictionary<string,int> Targets()=>Active?new(last):new();
    public static void Validate(Reading r,Plan p)=>p.Goals(r,true);
    public void Begin(Reading r,Plan p,long now){
        if(Active||Pending)throw new InvalidOperationException("请先恢复主板控制。");
        Validate(r,p);
        plan=p;lastPoll=now;
        Tick(r,now);
    }
    public void Tick(Reading r,long now){
        if(plan==null)return;
        try{
            if(now<lastPoll||now-lastPoll>4500)throw new InvalidOperationException("采样超时。");
            lastPoll=now;
            var goals=plan.Goals(r,false);
            // Validate *all* feedback before writing the first output.
            foreach(var fan in r.Fans){
                if(!last.TryGetValue(fan.Id,out int previous))continue;
                int count=Math.Abs(fan.Duty!.Value-previous)>6?misses.GetValueOrDefault(fan.Id)+1:0;
                misses[fan.Id]=count;
                if(count>=4)throw new InvalidOperationException(fan.Name+" 控制值未生效。");
            }
            foreach(var (id,goal) in goals){
                if(last.TryGetValue(id,out int value)&&value==goal)continue;
                changed.Add(id); // A driver may throw after touching the device.
                device.Set(id,goal);
                last[id]=goal;
            }
        }catch{Stop();throw;}
    }
    public bool Stop(){
        plan=null;last.Clear();misses.Clear();
        foreach(string id in changed.ToArray()){
            try{device.Restore(id);changed.Remove(id);}catch{/* Retry outstanding outputs independently. */}
        }
        return changed.Count==0;
    }
}

sealed record CurveApproval(int Version,string Computer,Plan Plan)
{
    public static CurveApproval? Load(string path){
        try{return JsonSerializer.Deserialize<CurveApproval>(File.ReadAllText(path));}
        catch(Exception e)when(e is IOException or UnauthorizedAccessException or JsonException){return null;}
    }
    public bool Matches(string machine,Presets saved)=>Version==2&&Computer==machine&&
        Plan?.Settings!=null&&Plan.Members is {Length:>0}&&Plan.Settings.SameAs(saved);
    public static void Remember(string path,Plan plan){
        if(plan.Members.Length==0||plan.Settings.Error()!=null)throw new InvalidOperationException("接口或曲线无效。");
        var consent=new CurveApproval(2,Environment.MachineName,plan);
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
            var plan=permission.Plan;
            if(permission.Version!=2||plan==null)throw new InvalidOperationException("请重新确认调速范围。");
            Regulator.Validate(data,plan);
            return ++count>=3?plan:null;
        }catch{count=0;throw;}
    }
    public void Reset()=>count=0;
}
