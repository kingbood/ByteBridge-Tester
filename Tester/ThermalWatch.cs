using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.PawnIo;

namespace ByteBridge;

// Track sources individually. A working CPU package sensor must not hide a lost core,
// and a second working GPU source must not mask a stale first one.
internal sealed class ThermalWatch(Report report) {
    readonly Dictionary<string,string> required=new();
    readonly HashSet<string> current=[];
    public void Begin()=>current.Clear();
    public bool Missing=>current.Count!=required.Count;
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

    public static double? Metric(IEnumerable<ISensor> sensors,SensorType type,Func<string,bool> match,double max,double maxAge=5) {
        double? result=null;
        foreach(var s in sensors) {
            if(s.SensorType!=type||!match(s.Name)||s.Value is not float value||!float.IsFinite(value)||value<0||value>max)continue;
            if(value==0 && type is SensorType.Clock or SensorType.Power)continue;
            double age=(DateTime.UtcNow-s.Values.LastOrDefault().Time).TotalSeconds;
            if(age< -1||age>maxAge)continue;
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
    int? directTarget,candidate,junctionCandidate;
    int confirmations;
    public int? CoolingTarget {get;private set;}
    // Intel's offset-adjusted TCC is a throttle notification. Only the
    // independently validated junction rating can lower the stress ceiling.
    public int? Junction {get;private set;}
    public double StressLimit(){
        if(CoolingTarget is int tcc)report.Results["cpuTccC"]=tcc;
        if(Junction is int tj)report.Results["cpuJunctionC"]=tj;
        return Guard.Limit("cpu",Junction);
    }
    AmdFamily17? amd;
    double? ReadControl() {
        // Share the PCI lock with LHM. Only THM_TCON_CUR_TMP is read.
        try {
            amd??=new AmdFamily17();
            using var bus=Mutex.OpenExisting(@"Global\Access_PCI");
            try { if(!bus.WaitOne(50))return null; }
            catch(AbandonedMutexException){bus.ReleaseMutex();return null;}
            try { return profile.DecodeZen(amd.ReadSmn(0x00059800)); }
            finally { bus.ReleaseMutex(); }
        } catch(Exception e) when(e is IOException or UnauthorizedAccessException or DllNotFoundException
            or WaitHandleCannotBeOpenedException or InvalidOperationException or System.ComponentModel.Win32Exception) {return null;}
    }
    public string? Source {get;private set;}
    public string SensorState {get;private set;}="unavailable";
    public bool HasMargin {get;private set;}
    internal ThrottleFlags? Flags {get;private set;}
    internal double? Margin {get;private set;}
    readonly HardwareBridge? bridge=HardwareBridge.Active?new HardwareBridge():null;
    public HardwareBridge.Timing[][]? Spd()=>bridge?.Ask<HardwareBridge.Timing[][]>(9);
    public Sample Read() {
        if(bridge!=null){
            var packet=bridge.Cpu();
            if(started&&packet.Sensor.Temp==null)throw ThrottleMonitor.Lost(report,"CPU");
            started=true;
            SensorState=packet.State;CoolingTarget=packet.Target;Junction=packet.Junction;
            if(packet.Source!=null){
                Source=packet.Source+" · ByteBridge Hardware";
                report.Field(report.Plan.Combined?"Датчик температуры CPU":"Датчик температуры",Source);
            }
            if(packet.Margin is double m){
                HasMargin=true;
                report.Results["minTjMarginC"]=Math.Min(report.Results.GetValueOrDefault("minTjMarginC",m),m);
            }
            throttle.Observe("Intel · IA32_PACKAGE_THERM_STATUS",packet.Flags);
            return packet.Sensor;
        }
        if(started)return Poll();
        // Confirm live channels before the caller can start a workload.
        var first=Poll();
        if(first.Temp==null)return first;
        double? peak=first.Temp;
        for(int i=0;i<2;i++) {
            Thread.Sleep(100);
            first=Poll();
            if(first.Temp==null)throw ThrottleMonitor.Lost(report,"CPU");
            peak=ThermalWatch.Maximum(peak,first.Temp);
        }
        return first with {Temp=peak};
    }
    Sample Poll() {
        watch.Begin();
        foreach(var cpu in cpus)cpu.Update();
        var sensors=cpus.SelectMany(x=>x.Sensors).ToList();
        double? temperature=null,margin=null,packageReading=null;
        SensorState=cpus.Length==0?"noCpu":"noChannel";
        bool package=false,ccd=false,control=false,die=false,combined=false,invalid=false;
        int cores=0;
        foreach(var s in sensors.Where(x=>x.SensorType==SensorType.Temperature)) {
            if(s.Name.EndsWith("Distance to TjMax",StringComparison.OrdinalIgnoreCase)) {
                if(watch.Lhm(s,true) is double d)margin=Math.Min(margin??d,d);
                continue;
            }
            var channel=profile.Channel(s.Name);
            if(channel==CpuChannel.Ignore)continue;

            if(s.Value is float reading&&float.IsFinite(reading)){
                if(reading is <5 or >145){invalid=true;SensorState="range";}
                else if(!invalid)SensorState="stale";
            }else if(SensorState=="noChannel")SensorState="empty";
            var t=watch.Lhm(s);
            if(!t.HasValue)continue;
            temperature=ThermalWatch.Maximum(temperature,t);
            switch(channel) {
                case CpuChannel.Package:package=true;packageReading=t;break;
                case CpuChannel.Chiplet:ccd=true;break;
                case CpuChannel.Control:control=true;break;
                case CpuChannel.Die:die=true;break;
                case CpuChannel.Combined:combined=true;break;
                default:cores++;break;
            }
        }
        bool fallback=!started && temperature==null && profile.DirectPackage && cpus.Length==1 && !invalid;
        if(profile.UnsupportedAmd && temperature==null)SensorState="legacyAmd";
        // An individual CCD cannot establish coverage of the entire processor.
        if(amd!=null || (!started && profile.DirectZen && cpus.Length==1 && !invalid && !control && !combined && !die)) {
            if(watch.Track("zen-control",ReadControl(),"AMD Tctl") is double bound) {
                temperature=ThermalWatch.Maximum(temperature,bound);
                control=true;
            }
        }
        if(profile.Zen && !control && !combined && !die)temperature=null;
        started=true;
        if(temperature.HasValue) {
            var names=new List<string>();
            if(cores>0)names.Add("ядра");
            if(package)names.Add("CPU Package");
            if(combined)names.Add("Tctl/Tdie");
            if(control)names.Add(amd==null?"Tctl":"Tctl (PawnIO)");
            if(die)names.Add("Tdie");
            if(ccd)names.Add("CCD");
            Source="LibreHardwareMonitor · максимум · "+string.Join(", ",names);
        }
        // A direct channel can only be selected at startup. Never replace a lost sensor.
        if(!probed && (fallback || (report.Plan.Kind=="cpu" && package && cpus.Length==1 &&
            report.Vendor.Equals("GenuineIntel",StringComparison.OrdinalIgnoreCase)))) {
            probed=true;
            try { module=new IntelMsr(); } catch(Exception e) when(e is IOException or UnauthorizedAccessException or DllNotFoundException) {}
        }
        int? verified=null,junction=null;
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
                if(profile.DirectPackage && packageReading.HasValue &&
                   module.ReadMsr(0x1A2,out uint raw,out _))
                {
                    verified=profile.CoolingTarget(raw,bits,packageReading,confirmations<3);
                    if(verified.HasValue)junction=(int)((raw>>16)&255);
                }
                flags=ThrottleFlags.IntelPackage(bits);
                double d=(bits>>16)&127;
                margin=Math.Min(margin??d,d);
            }
            Flags=flags;
            throttle.Observe("Intel · IA32_PACKAGE_THERM_STATUS",flags);
        }
        watch.Complete();
        // Pin only during the three initial samples. A changed or missing
        // target must never cause a more permissive threshold under load.
        if(confirmations<3) {
            candidate=confirmations==0?verified:candidate==verified?candidate:null;
            junctionCandidate=confirmations==0?junction:junctionCandidate==junction?junctionCandidate:null;
            if(++confirmations==3){CoolingTarget=candidate;Junction=junctionCandidate;}
        } else if(CoolingTarget.HasValue && verified!=CoolingTarget||Junction.HasValue && junction!=Junction)
            throw ThrottleMonitor.Lost(report,"Intel TjMax");
        if(Source!=null)report.Field(report.Plan.Combined?"Датчик температуры CPU":"Датчик температуры",Source);
        Margin=margin;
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
    public void Dispose(){bridge?.Dispose();module?.Close();amd?.Close();}
}
