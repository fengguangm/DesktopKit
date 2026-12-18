using DesktopKit.Fans;
namespace DesktopKit;
static class FanChecks
{
    sealed class Fake:IThermalIO
    {
        public Reading Read()=>throw new NotSupportedException("Tests supply explicit samples");
        public readonly Dictionary<string,int> Written=new();
        public string Broken="";
        public int DeniedRestores,Sets;
        public void Set(string id,int value){
            Sets++;Written[id]=value;
            if(id==Broken)throw new InvalidOperationException("test write failure");
        }
        public void Restore(string id){
            if(DeniedRestores>0){DeniedRestores--;throw new IOException();}
            Written.Remove(id);
        }
        public void Dispose(){}
    }
    static bool Blocked(Action check){try{check();return false;}catch(InvalidOperationException){return true;}}
    public static void Run(string folder,Action<bool,string> check){
        var s=Presets.Defaults();
        var gpu=new Channel("gpu/0","GPU",true,817,30,false);
        var cpu=new Channel("mb/2","CPU 风扇 #2",false,920,25,true,Role:FanRole.Cpu);
        var box=new Channel("mb/1","机箱风扇 #1",false,750,31,true,Role:FanRole.Case);
        var box2=box with{Id="mb/5",Name="机箱风扇 #5"};
        var u=new Channel("mb/3","主板风扇 #3",false,860,33,true,Role:FanRole.Shared);
        var v=u with{Id="mb/4",Name="主板风扇 #4",Rpm=1200};
        var pump=u with{Id="mb/6",Name="AIO Pump",Role=FanRole.ReadOnly};
        var r=new Reading(60,45,[gpu,cpu,box,u,v,box2,pump],"RTX","board","",false);
        var d=new Fake();var ctl=new Regulator(d);
        var plan=Plan.From(r,s);
        bool Prevent(Reading rr,Plan p)=>Blocked(()=>ctl.Begin(rr,p,0))&&d.Written.Count==0;
        bool Role(string f,string c,FanRole role)=>FanRouting.Classify(f,c)==role;
        check(Role("CPU Fan","CPU Fan PWM Control",FanRole.Cpu),"CPU label and PWM output");
        check(Role("CPU_OPT","CPU Optional Fan",FanRole.Cpu),"optional CPU fan");
        check(Role("CHA_FAN1","Chassis Fan #1 Control",FanRole.Case),"chassis header");
        check(Role("SYS_FAN2","System Fan #2",FanRole.Case),"system fan");
        check(Role("Fan #1","Fan Control #1",FanRole.Shared)&&Role("Fan #2","PWM #2",FanRole.Shared),"number alone gives no role");
        check(Role("CPU Fan","Fan #2",FanRole.Cpu),"a named tachometer can identify a generic output");
        check(Role("Fan #3","System Fan",FanRole.Case),"a named control can identify a generic tachometer");
        check(Role("CPU Fan","System Fan",FanRole.ReadOnly),"conflicting labels ignored");
        check(Role("Chassis Fan #2","Chassis Fan #3",FanRole.ReadOnly),"conflicting channel numbers ignored");
        check(Role("Fan #1","AIO Pump",FanRole.ReadOnly)&&Role("CPU Fan #2 / Pump","CPU Fan",FanRole.ReadOnly),"pump excluded on either side");
        check(Role("AIO_PUMP","PWM",FanRole.ReadOnly)&&Role("Flow","PWM",FanRole.ReadOnly),"water cooling excluded");
        check(Role("GPU Fan","Fan #1",FanRole.ReadOnly)&&Role("VRM","MOS Fan",FanRole.ReadOnly),"non-case auxiliary devices excluded");
        var groups=FanGroup.Build(r.Fans);
        check(groups.Length==4&&groups.Count(g=>g.Role==FanRole.Case)==2,"separate curves for every known port");
        check(groups.Single(g=>g.Role==FanRole.Shared).Members.Length==2,"mixed setup links only unknown fans");
        check(FanGroup.Build([u,v]).Length==1&&FanGroup.Build([box,cpu]).Length==2,"all unknown and all identified layouts");
        check(FanGroup.Build([gpu,pump,u with{CanSet=false}]).Length==0,"missing PWM or unsupported output ignored");
        check(plan.Members.Length==5&&!plan.Members.Any(m=>m.Id==gpu.Id||m.Id==pump.Id),"GPU and pump never targeted");
        check(Prevent(r,new(s,r.Board,true,[])),"empty approval cannot start");
        check(Prevent(r,plan with{Members=[new(gpu.Id,FanRole.Cpu,"GPU")]}),"reject forged approval");
        check(!(gpu with{CanSet=true,Gpu=false,Role=FanRole.Shared}).Eligible,"GPU namespace is read only");
        check(!(box with{Gpu=true}).Eligible,"GPU property is read only");
        check(Prevent(r with{Fans=[cpu,box,box,u,v,box2]},plan),"duplicate IDs rejected");
        check(Prevent(r with{Conflict=true},plan),"other fan app blocks takeover");
        check(Prevent(r with{Cpu=null},plan)&&Prevent(r with{Cpu=double.NaN},plan),"CPU feedback required");
        check(Prevent(r with{Gpu=null},plan)&&Prevent(r with{Gpu=121},plan),"GPU loss or invalid reading prevents linked control");
        check(Prevent(r with{Issue="bad sensor"},plan),"hardware error blocks writes");
        Reading Replace(Channel fan)=>r with{Fans=r.Fans.Select(x=>x.Id==fan.Id?fan:x).ToArray()};
        check(Prevent(Replace(cpu with{Rpm=0}),plan),"no zero RPM takeover");
        check(Prevent(Replace(v with{Duty=null}),plan),"missing duty feedback blocks entire group");
        check(Prevent(Replace(u with{Automatic=false}),plan),"already controlled output blocked");
        check(Prevent(Replace(cpu with{CanSet=false}),plan),"lost control invalidates plan");
        check(Prevent(Replace(v with{Role=FanRole.Case}),plan),"role change requires confirmation");
        check(Prevent(r with{Fans=[..r.Fans,v with{Id="extra"}]},plan),"new fan cannot silently join");
        check(Prevent(r with{Board="replacement"},plan),"board changes blocked");
        var basic=Curve.Default();
        check(s.Error()==null&&basic.At(35)==40,"defaults and low plateau");
        check(basic.At(55)==55&&basic.At(70)==75&&basic.At(80)==100&&basic.At(96)==100,"linear anchors and saturation");
        check(basic.At(60)==62&&basic.At(65)==68&&basic.At(75)==88,"interpolation and percent rounding");
        check(Math.Abs(basic.Interpolate(62.5)-65)<0.0001,"fractional input");
        check((basic with{Degrees=[0,40,40,70,80]}).Error()!=null&&(basic with{Percent=[39,40,60,80,100]}).Error()!=null,"minimum speed and point spacing");
        check((basic with{Percent=[40,50,45,75,100]}).Error()!=null&&(basic with{Percent=[40,45,60,75,99]}).Error()!=null,"monotone output and final guard");
        var fast=basic with{Percent=[55,55,70,90,100]};
        var custom=s.With(box2.Key,new(true,fast)).With(u.Key,new(true,fast));
        var expected=Plan.From(r,custom);
        ctl.Begin(r,expected,0);
        check(d.Written.Count==5&&d.Written[cpu.Id]==45&&d.Written[box.Id]==62,"CPU follows CPU package while case follows GPU");
        check(d.Written[box2.Id]==77&&d.Written[box2.Id]!=d.Written[box.Id],"independent case curves");
        check(d.Written[u.Id]==77&&d.Written[v.Id]==77,"unknowns share duty despite different RPM");
        check(ctl.Targets().Count==5&&!d.Written.ContainsKey(gpu.Id)&&!d.Written.ContainsKey(pump.Id),"only eligible headers written");
        Reading Echo(Reading data)=>data with{Fans=data.Fans.Select(f=>d.Written.TryGetValue(f.Id,out var duty)?f with{Duty=duty,Automatic=false}:f).ToArray()};
        int writes=d.Sets;
        ctl.Tick(Echo(r with{Fans=r.Fans.Reverse().ToArray()}),1000);
        check(d.Sets==writes,"sample ordering independent, stable goals skip writes");
        ctl.Tick(Echo(r with{Gpu=85}),2000);
        check(d.Written[cpu.Id]==45&&d.Written[u.Id]==100&&d.Written[box.Id]==100,"hot GPU affects linked and case only");
        ctl.Tick(Echo(r with{Cpu=86}),3000);
        check(d.Written.Values.All(x=>x==100),"hot CPU drives all groups to maximum");
        check(ctl.Stop()&&d.Written.Count==0,"all outputs released");
        var off=custom.With(cpu.Key,new(false,basic)).With(u.Key,new(false,basic));
        ctl.Begin(r,Plan.From(r,off),0);
        check(d.Written.Count==2&&d.Written.ContainsKey(box.Id)&&d.Written.ContainsKey(box2.Id),"leave CPU and shared group on motherboard");
        ctl.Stop();
        var noGpu=r with{Gpu=null,Fans=[cpu,box,u,v]};
        ctl.Begin(noGpu,Plan.From(noGpu,s),0);
        check(d.Written.Count==4&&d.Written.Values.All(x=>x==45),"CPU source when GPU absent at confirmation");
        check(Blocked(()=>ctl.Tick(r,1000))&&d.Written.Count==0,"temperature source change requires approval");
        var linked=r with{Fans=[u,v,gpu]};
        ctl.Begin(linked,Plan.From(linked,s),0);
        check(d.Written.Count==2&&d.Written[u.Id]==62&&d.Written[v.Id]==62,"unlabelled board works without prior wiring");
        ctl.Stop();
        bool Trip(Reading bad,long time=1000){
            ctl.Begin(r,plan,0);
            return Blocked(()=>ctl.Tick(bad,time))&&!ctl.Active&&d.Written.Count==0;
        }
        check(Trip(r with{Conflict=true}),"late conflict restores all");
        check(Trip(r with{Cpu=null})&&Trip(r with{Gpu=null}),"sensor loss restores all");
        check(Trip(r with{Fans=[gpu,box,cpu,u,box2]}),"disconnected member restores its peers");
        check(Trip(Replace(cpu with{Rpm=0}))&&Trip(Replace(u with{Rpm=null})),"CPU or group stall immediately restores");
        check(Trip(r,5000),"late sample restores control");
        d.Broken=v.Id;
        check(Prevent(r,plan)&&!ctl.Active,"late write failure rolls back earlier writes and failed output");
        d.Broken="";ctl.Begin(r,plan,0);d.DeniedRestores=1;
        check(!ctl.Stop()&&ctl.Pending&&d.Written.Count==1&&Blocked(()=>ctl.Begin(r,plan,0))&&ctl.Stop()&&d.Written.Count==0,"retry only failed restore");
        ctl.Begin(r,plan,0);
        var mismatch=Echo(r);mismatch=mismatch with{Fans=mismatch.Fans.Select(x=>x.Id==v.Id?x with{Duty=1}:x).ToArray()};
        for(int i=1;i<4;i++)ctl.Tick(mismatch,i*1000);
        check(Blocked(()=>ctl.Tick(mismatch,4000))&&d.Written.Count==0,"single output PWM failure restores all");
        ctl.Begin(r,plan,0);bool equal=true;
        for(int t=1;t<=100;t++){
            ctl.Tick(Echo(r with{Cpu=t,Gpu=1}),t*1000);
            equal&=d.Written.Count==5&&d.Written.Values.All(x=>x==basic.At(t));
        }
        check(equal&&ctl.Stop(),"preview and every output agree from 1 to 100 C");
        var file=Path.Combine(folder,"approval.json");
        CurveApproval.Remember(file,expected);
        var consent=CurveApproval.Load(file)!;
        check(consent.Matches(Environment.MachineName,custom),"new profile approval can resume");
        check(!consent.Matches("different",custom),"another machine cannot resume");
        check(!consent.Matches(Environment.MachineName,off),"membership changes require confirmation");
        check(!consent.Matches(Environment.MachineName,custom.With(box2.Key,new(true,basic))),"curve changes require confirmation");
        check(!(consent with{Version=1}).Matches(Environment.MachineName,custom),"legacy approval never expands");
        File.WriteAllText(file,"{\"Version\":1,\"Header\":\"mb/1\"}");
        check(!CurveApproval.Load(file)!.Matches(Environment.MachineName,s),"old case-only JSON ignored");
        var gate=new ResumeCheck(consent);
        check(gate.Inspect(r)==null&&gate.Inspect(r)==null,"two startup samples insufficient");
        check(Blocked(()=>gate.Inspect(r with{Cpu=null}))&&gate.Inspect(r)==null,"bad reading resets gate");
        check(Blocked(()=>gate.Inspect(r with{Conflict=true})),"other controller prevents resume");
        check(Blocked(()=>gate.Inspect(Replace(box with{Role=FanRole.Shared}))),"new role cannot resume");
        check(Blocked(()=>gate.Inspect(r with{Fans=[..r.Fans,v with{Id="extra"}]})),"new header cannot join on resume");
        check(gate.Inspect(r)==null&&gate.Inspect(r)==null&&gate.Inspect(r)?.Members.Length==5,"three valid readings authorize exact plan");
        File.WriteAllText(file,"{");
        check(CurveApproval.Load(file)==null,"damaged approval ignored");
        string path=Path.Combine(folder,"fan-profiles.json");var store=new Store(path);
        store.Save(custom);
        check(store.Load().SameAs(custom)&&!File.ReadAllText(path).Contains("Computer"),"profiles persisted without authority");
        File.WriteAllText(path,"{\"schemaVersion\":3}");
        store.Load();try{store.Save(custom);}catch(InvalidDataException){}
        check(store.Locked&&File.ReadAllText(path)=="{\"schemaVersion\":3}","future fan settings protected");
    }
}
