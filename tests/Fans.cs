using DesktopKit.Fans;
namespace DesktopKit;
static class FanChecks
{
    sealed class Fake:IThermalIO
    {
        public Reading Read()=>throw new NotSupportedException("Tests supply explicit samples");
        public readonly Dictionary<string,int> Written=new();
        public string Broken="";
        public int DeniedRestores;
        public void Set(string id,int value){
            Written[id]=value;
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
        var board2=new Channel("mb/2","Header 2",false,920,25,false,Role:FanRole.Cpu);
        var board1=new Channel("mb/1","Header 1",false,750,31,true,Role:FanRole.CaseCandidate);
        var r=new Reading(46,63,[gpu,board2,board1],"RTX","board","",false);
        var d=new Fake();var ctl=new Regulator(d);
        var plan=new Plan(s,"mb/1");
        bool Prevent(Reading rr,Plan p)=>Blocked(()=>ctl.Begin(rr,p,0))&&d.Written.Count==0;
        check(s.Error()==null&&s.Case.At(35)==40,"valid defaults and low plateau");
        check(Prevent(r,new(s,"")),"no default motherboard assignment");
        check(Prevent(r,new(s,"gpu/0")),"no GPU control even with a crafted target");
        check(Prevent(r with{Fans=[board2,gpu with {CanSet=true,Gpu=false,Role=FanRole.CaseCandidate}]},new(s,"gpu/0")),"GPU id guard independent of UI");
        var wiring=new Wiring(1,"thispc",Wiring.Model,Wiring.Chip,2);
        FanRole Role(int index)=>wiring.Identify("thispc",Wiring.Model,Wiring.Chip,index);
        check(Role(1)==FanRole.Cpu&&Role(0)==FanRole.CaseCandidate&&Role(2)==FanRole.Unknown,"CPU header 2 is protected and header 1 is a candidate only");
        check(wiring.Identify("other",Wiring.Model,Wiring.Chip,0)==FanRole.Unknown&&
              wiring.Identify("thispc","other",Wiring.Chip,0)==FanRole.Unknown&&
              wiring.Identify("thispc",Wiring.Model,"wrong",0)==FanRole.Unknown,"wiring scoped to this machine, board and chip");
        check((wiring with{SchemaVersion=2}).Identify("thispc",Wiring.Model,Wiring.Chip,0)==FanRole.Unknown&&
              (wiring with{CpuHeader=1}).Identify("thispc",Wiring.Model,Wiring.Chip,0)==FanRole.Unknown,"invalid wiring fails closed");
        string wiringPath=Path.Combine(folder,"wiring.json");
        File.WriteAllText(wiringPath,"{}");
        check(Wiring.Load(wiringPath)?.Identify("thispc",Wiring.Model,Wiring.Chip,0)==FanRole.Unknown,"incomplete wiring ignored");
        File.WriteAllText(wiringPath,"invalid");
        check(Wiring.Load(wiringPath)==null&&Wiring.Load(wiringPath+".missing")==null,"broken or absent wiring ignored");
        check(Prevent(r with{Fans=[board1,board2 with{CanSet=true}]},new(s,"mb/2")),"CPU header denied despite an erroneous write capability");
        var wrong=board1 with{Id=Wiring.Model+Wiring.Chip+"/fan/1"};
        check(Prevent(r with{Fans=[wrong,board2]},new(s,wrong.Id)),"physical CPU identifier denied regardless of role");
        check(Prevent(r with{Fans=[board2,board1 with{Role=FanRole.Unknown}]},plan),"unknown assignments cannot be written");
        check(Prevent(r with{Fans=[board1]},plan)&&Prevent(r with{Fans=[board1,board2 with{Rpm=0}]},plan),"CPU feedback required before enabling");
        ctl.Begin(r,plan,0);
        check(Blocked(()=>ctl.Tick(r with{Fans=[board1,board2 with{Rpm=null}]},1000))&&d.Written.Count==0,"loss of CPU tachometer restores case fan");
        check(Prevent(r with{Conflict=true},plan),"other fan app blocks takeover");
        check(Prevent(r with{Gpu=null},plan)&&Prevent(r with{Cpu=null},plan),"both temperatures required");
        check(Prevent(r with{Cpu=double.NaN},plan)&&Prevent(r with{Gpu=140},plan),"invalid temperatures rejected");
        check(Prevent(r with{Fans=[board2,board1 with{CanSet=false}]},plan),"unpaired header");
        check(Prevent(r with{Fans=[board2,board1 with{Rpm=0}]},plan),"no zero-RPM takeover");
        check(Prevent(r with{Fans=[board2,board1 with{Duty=null}]},plan),"valid feedback required");
        check(Prevent(r with{Fans=[board2,board1 with{Automatic=false}]},plan),"unavailable channel");
        check(s.Case.At(55)==55&&s.Case.At(70)==75&&s.Case.At(80)==100&&s.Case.At(96)==100,"linear anchors and saturation");
        check(s.Case.At(60)==62&&s.Case.At(65)==68&&s.Case.At(75)==88,"interpolation and percent rounding");
        check(Math.Abs(s.Case.Interpolate(62.5)-65)<0.0001,"fractional input");
        check((s.Case with{Degrees=[0,40,40,70,80]}).Error()!=null&&(s.Case with{Percent=[39,40,60,80,100]}).Error()!=null,"minimum speed and point spacing");
        check((s.Case with{Percent=[40,50,45,75,100]}).Error()!=null&&(s.Case with{Percent=[40,45,60,75,99]}).Error()!=null,"monotone output and final guard");
        ctl.Begin(r,plan,0);
        check(d.Written.Count==1&&d.Written["mb/1"]==66,"CPU is hotter, only selected case fan adjusted");
        ctl.Tick(r with{Gpu=85},1000);
        check(d.Written.Count==1&&d.Written["mb/1"]==100,"GPU is hotter, case fan reaches maximum");
        ctl.Tick(r with{Gpu=60,Cpu=35},2000);
        check(d.Written["mb/1"]==62,"downward motion follows curve");
        check(Blocked(()=>ctl.Tick(r with{Conflict=true},3000))&&d.Written.Count==0,"late conflict restores selected header");
        ctl.Begin(r,plan,0);
        check(Blocked(()=>ctl.Tick(r with{Cpu=null},1000))&&d.Written.Count==0,"sensor loss restores control");
        ctl.Begin(r,plan,0);
        check(Blocked(()=>ctl.Tick(r with{Fans=[gpu,board2]},500))&&d.Written.Count==0,"disconnected channel stops control");
        ctl.Begin(r,plan,0);
        check(Blocked(()=>ctl.Tick(r,5555))&&d.Written.Count==0,"late sample restores control");
        d.Broken="mb/1";
        check(Prevent(r,plan)&&!ctl.Active,"partial write rollback");
        d.Broken="";ctl.Begin(r,plan,0);d.DeniedRestores=1;
        check(!ctl.Stop()&&ctl.Pending&&Blocked(()=>ctl.Begin(r,plan,0))&&ctl.Stop()&&d.Written.Count==0,"restore retry blocks takeover");
        ctl.Begin(r,plan,0);
        var stalled=r with{Fans=[board2,board1 with {Rpm=0,Duty=66}]};
        ctl.Tick(stalled,1000);ctl.Tick(stalled,2000);
        check(Blocked(()=>ctl.Tick(stalled,3000))&&d.Written.Count==0,"stall guard");
        ctl.Begin(r,plan,0);
        for(int i=1;i<4;i++)ctl.Tick(r,i*1000);
        check(Blocked(()=>ctl.Tick(r,4000))&&d.Written.Count==0,"PWM feedback guard");
        var low=r with{Cpu=1,Gpu=1};
        ctl.Begin(low,plan,0);
        bool equal=true;
        for(int t=2;t<=100;t++){
            ctl.Tick(low with{Cpu=t,Fans=[board2,board1 with{Duty=d.Written["mb/1"]}]},t*1000);
            equal&=d.Written["mb/1"]==s.Case.At(t)&&d.Written.Count==1;
        }
        check(equal&&ctl.Stop(),"preview and single-channel controller agree at 1 through 100 degrees");
        var file=Path.Combine(folder,"approval.json");
        var saved=new Plan(s,CurveApproval.Output);
        CurveApproval.Remember(file,saved);
        var consent=CurveApproval.Load(file)!;
        check(consent.Matches(Environment.MachineName,s),"confirmed curve can be resumed");
        check(!consent.Matches("unrelated-computer",s),"different machine cannot resume");
        check(!consent.Matches(Environment.MachineName,s with{Case=new Curve([0,40,55,70,80],[41,41,56,75,100])}),"edited curve must be reconfirmed");
        check(!(consent with{Header=CurveApproval.CpuInput}).Matches(Environment.MachineName,s),"CPU approval rejected");
        check(!(consent with{Version=2}).Matches(Environment.MachineName,s),"future approval ignored");
        check(Blocked(()=>CurveApproval.Remember(file,new Plan(s,CurveApproval.CpuInput))),"cannot remember a different header");
        var gate=new ResumeCheck(consent);
        var sample=r with{Board=Wiring.Model,Fans=[gpu,board1 with{Id=CurveApproval.Output},board2 with{Id=CurveApproval.CpuInput}]};
        check(gate.Inspect(sample)==null&&gate.Inspect(sample)==null,"two startup samples are insufficient");
        check(Blocked(()=>gate.Inspect(sample with{Cpu=null}))&&gate.Inspect(sample)==null,"bad reading restarts the check");
        check(Blocked(()=>gate.Inspect(sample with{Conflict=true})),"another controller prevents resume");
        check(Blocked(()=>gate.Inspect(sample with{Board="replacement"})),"replacement board prevents resume");
        check(Blocked(()=>gate.Inspect(sample with{Issue="driver error"})),"reported sensor failure prevents resume");
        check(Blocked(()=>gate.Inspect(sample with{Fans=[sample.Fans[1],board2]})),"verified CPU header required");
        check(gate.Inspect(sample)==null&&gate.Inspect(sample)==null&&gate.Inspect(sample)?.CaseHeader==CurveApproval.Output,"three valid readings authorize only case header 1");
        File.WriteAllText(file,"{");
        check(CurveApproval.Load(file)==null,"damaged approval ignored");
        string path=Path.Combine(folder,"case-fan.json");var store=new Store(path);
        s.Case.Percent[1]=43;store.Save(s);
        check(store.Load().Case.Percent[1]==43&&!File.ReadAllText(path).Contains("mb/1"),"persist curve only, no selection or authorization");
        File.WriteAllText(path,"{\"schemaVersion\":2}");
        store.Load();try{store.Save(s);}catch(InvalidDataException){}
        check(store.Locked&&File.ReadAllText(path)=="{\"schemaVersion\":2}","future fan settings protected");
    }
}
