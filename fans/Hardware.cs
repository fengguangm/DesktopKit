using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using LibreHardwareMonitor.Hardware;

namespace DesktopKit.Fans;

// Limit NVML lookup to the installed display driver in Windows System32.
internal sealed class Nvidia:IDisposable
{
    const string Dll="nvml.dll";
    [StructLayout(LayoutKind.Sequential)] struct Tach {public uint Version,Index,Rpm;}
    [DllImport(Dll)] static extern int nvmlInit_v2();
    [DllImport(Dll)] static extern int nvmlShutdown();
    [DllImport(Dll)] static extern int nvmlDeviceGetHandleByIndex_v2(uint i,out nint h);
    [DllImport(Dll)] static extern int nvmlDeviceGetNumFans(nint h,out uint n);
    [DllImport(Dll)] static extern int nvmlDeviceGetTemperature(nint h,uint type,out uint n);
    [DllImport(Dll)] static extern int nvmlDeviceGetName(nint h,[Out] byte[] name,uint length);
    [DllImport(Dll)] static extern int nvmlDeviceGetFanSpeedRPM(nint h,ref Tach rpm);
    [DllImport(Dll)] static extern int nvmlDeviceGetFanSpeed_v2(nint h,uint index,out uint percent);

    [DllImport(Dll)] static extern int nvmlDeviceGetFanControlPolicy_v2(nint h,uint index,out uint policy);


    bool opened;
    nint device;
    uint count;
    public bool Available=>device!=0;
    public string Model{get;private set;}="未检测到 NVIDIA 显卡";
    public void Open(){
        if(nvmlInit_v2()!=0)return;
        opened=true;
        if(nvmlDeviceGetHandleByIndex_v2(0,out var h)!=0)return;
        device=h;
        byte[] title=new byte[128];
        if(nvmlDeviceGetName(device,title,(uint)title.Length)==0)
            Model=Encoding.UTF8.GetString(title).Split('\0')[0].Replace("NVIDIA ","");
        if(nvmlDeviceGetNumFans(device,out count)!=0||count>12)count=0;

    }
    public double? Read(List<Channel> fans){
        if(device==0)return null;
        for(uint i=0;i<count;++i){
            Tach rpm=new(){Version=(1u<<24)|(uint)Marshal.SizeOf<Tach>(),Index=i};
            int? speed=nvmlDeviceGetFanSpeedRPM(device,ref rpm)==0?(int)rpm.Rpm:null;
            int? duty=nvmlDeviceGetFanSpeed_v2(device,i,out var pct)==0?(int)pct:null;
            bool policy=nvmlDeviceGetFanControlPolicy_v2(device,i,out var mode)==0;
            fans.Add(new("gpu/"+i,i<26?$"显卡风扇 {(char)(65+i)}":$"显卡风扇 {i+1}",true,speed,duty,false,policy&&mode==0));
        }
        return nvmlDeviceGetTemperature(device,0,out var value)==0&&value is >0 and <=120?value:null;
    }
    public void Dispose(){if(opened){nvmlShutdown();opened=false;}}
}
internal sealed class Machine:IThermalIO
{
    // LHM 0.9.6 raises ControlModeChanged before SoftwareControlValueChanged.
    // Seed the initial software value to 100% so the first transition never emits 0%.
    sealed class Initial:ISettings
    {
        public bool Contains(string name)=>name.EndsWith("/control/value",StringComparison.Ordinal);
        public string GetValue(string name,string other)=>Contains(name)?"100":other;
        public void Remove(string name){}
        public void SetValue(string name,string value){}
    }
    readonly Dictionary<string,IControl> controls=new();
    readonly HashSet<string> writable=new();
    readonly HashSet<string> seen=new();
    readonly Nvidia gpu=new();
    readonly Computer board=new(new Initial()){IsCpuEnabled=true,IsMotherboardEnabled=true};
    bool initialized,open,graphics;
    string boardName="主板读数需要管理员权限";
    public static bool Admin=>new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);
    static bool OtherController()
    {
        var list=Process.GetProcessesByName("FanControl");
        foreach(var p in list)p.Dispose();
        return list.Length>0;
    }
    void Open(){
        initialized=true;
        try{gpu.Open();graphics=gpu.Available;}catch{graphics=false;}
        if(!Admin)return;
        try{
            board.Open();open=true;
            boardName=board.Hardware.FirstOrDefault(x=>x.HardwareType==HardwareType.Motherboard)?.Name??"主板未识别";
        }catch{boardName="主板探测失败";}
    }
    static IEnumerable<IHardware> Visit(IHardware h){
        yield return h;
        foreach(var child in h.SubHardware)foreach(var entry in Visit(child))yield return entry;
    }
    public Reading Read(){
        if(!initialized)Open();
        var fans=new List<Channel>();
        writable.Clear();
        double? graphicsC=null,package=null;
        string issue="";
        try{if(graphics)graphicsC=gpu.Read(fans);}catch{graphicsC=null;}
        if(open){
            int chip=0;
            foreach(var h in board.Hardware.SelectMany(Visit)){
                h.Update();
                if(h.HardwareType==HardwareType.Cpu){
                    foreach(var t in h.Sensors.Where(s=>s.SensorType==SensorType.Temperature&&
                        s.Name is "CPU Package" or "Core (Tctl/Tdie)" or "CPU (Tctl/Tdie)" or "Core (Tdie)" or "CPU Tctl/Tdie")){
                        if(t.Value is >=1 and <=120)package=Math.Max(package??0,t.Value.Value);
                    }
                }
                if(h.HardwareType!=HardwareType.SuperIO)continue;
                chip++;
                foreach(var s in h.Sensors.Where(x=>x.SensorType==SensorType.Fan).OrderBy(x=>x.Index)){
                    string key=boardName+s.Identifier;
                    bool present=s.Value is >0 and <30000;
                    if(!present&&!seen.Contains(key))continue;
                    seen.Add(key);
                    // Only a unique tach/control pair on this very same Super I/O chip is eligible.
                    var matches=h.Sensors.Where(x=>x.SensorType==SensorType.Control&&x.Index==s.Index).ToArray();
                    var ctrl=matches.Length==1?matches[0]:null;
                    var output=ctrl?.Control;
                    var role=ctrl==null?FanRole.ReadOnly:FanRouting.Classify(s.Name,ctrl.Name);
                    bool paired=role!=FanRole.ReadOnly&&output!=null&&output.SoftwareValue>0&&ctrl?.Value is >=0 and <=100&&
                        output.MinSoftwareValue<=40&&output.MaxSoftwareValue>=100&&
                        h.Sensors.Count(x=>x.SensorType==SensorType.Fan&&x.Index==s.Index)==1;
                    if(paired){
                        if(controls.TryGetValue(key,out var current)&&!ReferenceEquals(current,output))
                            throw new InvalidOperationException("控制通道已更换。");
                        controls[key]=output!;
                        writable.Add(key);
                    }
                    int? duty=ctrl?.Value is >=0 and <=100?(int)Math.Round(ctrl.Value.Value):null;
                    int? rpm=s.Value is >=0 and <30000?(int)Math.Round(s.Value.Value):null;
                    string port=chip==1?$"#{s.Index+1}":$"{chip}·#{s.Index+1}";
                    string label=role switch{
                        FanRole.Cpu=>"CPU 风扇 "+port,FanRole.Case=>"机箱风扇 "+port,
                        FanRole.Shared=>"主板风扇 "+port,_=>s.Name+" "+port
                    };
                    fans.Add(new(key,label,false,rpm,duty,paired,output?.ControlMode!=ControlMode.Software,role));
                }
            }
        }
        if(!Admin)issue="当前为只读预览。读取主板请重新打开面板并允许管理员权限。";
        else if(!open||package==null||!fans.Any(f=>!f.Gpu))issue="主板转速或 CPU 温度不可用，请检查 PawnIO。";
        return new(graphicsC,package,fans.ToArray(),gpu.Model,boardName,issue,OtherController(),graphics);
    }
    public void Set(string id,int value){
        if(OtherController())throw new InvalidOperationException("检测到 Fan Control。");
        if(!writable.Contains(id)||!controls.ContainsKey(id)||id.StartsWith("gpu/",StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("仅允许操作本次识别的主板风扇。");
        if(value is <40 or >100)throw new InvalidOperationException("主板调速越界。");
        controls[id].SetSoftware(value);
    }
    public void Restore(string id){
        if(!controls.ContainsKey(id))throw new InvalidOperationException("仅允许操作已识别的主板风扇接口。");
        controls[id].SetDefault();
    }
    public void Dispose(){try{if(open)board.Close();}finally{gpu.Dispose();}}
}
