using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.PawnIo;

namespace ByteBridge;

// Track sources individually. A working CPU package sensor must not hide a lost core,
// and a second working GPU source must not mask a stale first one.
internal sealed class ThermalWatch(Report report) {
    readonly Dictionary<string,string> required=new();
    readonly HashSet<string> current=[];
    public void Begin()=>current.Clear();
    public void Complete() {
        foreach(var item in required)
            if(!current.Contains(item.Key)) throw ThrottleMonitor.Lost(report,item.Value);
    }
    public double? Track(string key,double? value,string? label=null) {
        if(value is null||!double.IsFinite(value.Value))return null;
        current.Add(key);
        required.TryAdd(key,label??key);
        return value;
    }
    public double? Lhm(ISensor sensor,bool distance=false) {
        if(sensor.SensorType!=SensorType.Temperature || sensor.Value is not float value || !float.IsFinite(value))return null;
        // LHM 0.9.6 timestamps every fourth sample, including unchanged values.
        var age=DateTime.UtcNow-sensor.Values.LastOrDefault().Time;
        if(age.TotalSeconds is < -1 or > 5)return null;
        if(distance ? value is <0 or >127 : value is <5 or >145)return null;
        return Track(sensor.Identifier.ToString(),value,sensor.Name);
    }
    public static double? Maximum(double? a,double? b)=>a is double left && b is double right ? Math.Max(left,right) : a??b;

    public static double? Metric(IEnumerable<ISensor> sensors,SensorType type,Func<string,bool> match,double max) {
        double? result=null;
        foreach(var s in sensors) {
            if(s.SensorType!=type||!match(s.Name)||s.Value is not float value||!float.IsFinite(value)||value<0||value>max)continue;
            if(value==0 && type is SensorType.Clock or SensorType.Power)continue;
            if((DateTime.UtcNow-s.Values.LastOrDefault().Time).TotalSeconds is < -1 or > 5)continue;
            result=Maximum(result,value);
        }
        return result;
    }
}

internal sealed class ProcessorMonitor(Report report,Computer computer) : IDisposable {
    readonly ThermalWatch watch=new(report);
    readonly ThrottleMonitor throttle=new(report);
    readonly IHardware[] cpus=computer.Hardware.Where(h=>h.HardwareType==HardwareType.Cpu).ToArray();
    IntelMsr? module;
    readonly CpuThermometry profile=CpuThermometry.Detect();
    bool probed,started;
    int? directTarget;
    public string? Source {get;private set;}
    public string SensorState {get;private set;}="unavailable";
    public bool HasMargin {get;private set;}
    public Sample Read() {
        watch.Begin();
        foreach(var cpu in cpus)cpu.Update();
        var sensors=cpus.SelectMany(x=>x.Sensors).ToList();
        double? temperature=null,margin=null;
        SensorState=cpus.Length==0?"noCpu":"noChannel";
        bool package=false,ccd=false;
        int cores=0;
        foreach(var s in sensors.Where(x=>x.SensorType==SensorType.Temperature)) {
            if(s.Name.EndsWith("Distance to TjMax",StringComparison.OrdinalIgnoreCase)) {
                if(watch.Lhm(s,true) is double d)margin=Math.Min(margin??d,d);
                continue;
            }
            if(s.Name is "Core Max" or "Core Average" || s.Name.StartsWith("CCDs "))continue;
            if(!s.Name.Contains("Core")&&!s.Name.Contains("Package")&&!s.Name.Contains("Tdie")&&!s.Name.Contains("CPU"))continue;
            if(s.Value is float reading&&float.IsFinite(reading)){
                if(reading is <5 or >145){if(SensorState!="stale")SensorState="range";}
                else SensorState="stale";
            }else if(SensorState=="noChannel")SensorState="empty";
            var t=watch.Lhm(s);
            if(!t.HasValue)continue;
            temperature=ThermalWatch.Maximum(temperature,t);
            if(s.Name=="CPU Package")package=true;
            else if(s.Name.StartsWith("CCD"))ccd=true;
            else cores++;
        }
        bool fallback=!started && temperature==null && profile.DirectPackage && cpus.Length==1 && SensorState!="range";
        started=true;
        if(temperature.HasValue) {
            var names=new List<string>();
            if(cores>0)names.Add("ядра");
            if(package)names.Add("CPU Package");
            if(ccd)names.Add("CCD");
            Source="LibreHardwareMonitor · максимум · "+string.Join(", ",names);
        }
        // A direct channel can only be selected at startup. Never replace a lost sensor.
        if(!probed && (fallback || (report.Plan.Kind=="cpu" && package && cpus.Length==1 &&
            report.Vendor.Equals("GenuineIntel",StringComparison.OrdinalIgnoreCase)))) {
            probed=true;
            try { module=new IntelMsr(); } catch(Exception e) when(e is IOException or UnauthorizedAccessException or DllNotFoundException) {}
        }
        if(module!=null) {
            ThrottleFlags? flags=null;
            if(module.ReadMsr(0x1B1,out uint bits,out _) && (bits&0x80000000)!=0) {
                if(fallback || directTarget.HasValue) {
                    if(module.ReadMsr(0x1A2,out uint target,out _) &&
                       profile.Decode(target,bits,directTarget) is int value) {
                        directTarget=(int)(target>>16)&255;
                        temperature=ThermalWatch.Maximum(temperature,watch.Track("intel-dts",value,"Intel DTS"));
                        Source=(temperature>value?Source+" + ":"")+"Intel DTS · CPU Package";
                    }
                }
                flags=ThrottleFlags.IntelPackage(bits);
                double d=(bits>>16)&127;
                margin=Math.Min(margin??d,d);
            }
            throttle.Observe("Intel · IA32_PACKAGE_THERM_STATUS",flags);
        }
        watch.Complete();
        if(Source!=null)report.Field(report.Plan.Combined?"Датчик температуры CPU":"Датчик температуры",Source);
        if(margin.HasValue) {
            HasMargin=true;
            report.Results["minTjMarginC"]=Math.Min(report.Results.GetValueOrDefault("minTjMarginC",margin.Value),margin.Value);
            if(margin<=7)throw new Stop("До предельной температуры процессора осталось не более 7 °C.",protection:true);
        }
        return new(0,"",temperature,
            Mhz:ThermalWatch.Metric(sensors,SensorType.Clock,n=>n.Contains("Core")&&!n.Contains("Effective"),30000),
            Watts:ThermalWatch.Metric(sensors,SensorType.Power,n=>n.Contains("Package"),2000),
            Load:ThermalWatch.Metric(sensors,SensorType.Load,n=>n=="CPU Total",100));
    }
    public void Dispose()=>module?.Close();
}
