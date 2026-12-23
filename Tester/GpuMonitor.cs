using System.Diagnostics;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.Hardware.Gpu;

namespace ByteBridge;

internal sealed class GpuMonitor(Report report,GenericGpu? gpu,Nvml ml,long? luid=null) : IDisposable {
    readonly DirectXStress.WindowsSensorSession session=new(luid);
    public void Dispose()=>session.Dispose();
    int displayGroup;
    void PeakMs(string key,long start){
        double ms=Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        report.Results[key]=Math.Max(report.Results.GetValueOrDefault(key),Math.Round(ms,3));
    }
    readonly ThermalWatch watch=new(report);
    readonly ThrottleMonitor throttle=new(report);
    readonly DriverReasons driver=new(gpu);
    readonly HashSet<string> loadSources=[];
    long lastDisplayPoll;
    public GpuLink? Link {get;init;}
    public GpuCoreReadings? CrossCheck {get;set;}
    public bool Dedicated {get;init;}
    public double? FreeMiB {get;private set;}

    readonly GpuTemperatureWindow temperatures=new(report);
    public GpuThermals? Limits {get;set;}
    public void BeginWindow()=>temperatures.BeginWindow();
    public Sample Read() {
        var s=Limits==null?Poll():temperatures.Read(Limits,Poll,()=>watch.Missing);
        if(CrossCheck==null)return s;
        if(Limits!=null&&report.Plan.FixedFlow)return CrossCheck.Resolve(s,Limits,Poll);
        var c=s.CoreSources!;
        CrossCheck.Observe(c.Lhm,c.Nvml,c.Wddm);
        return s;
    }
    Sample Poll() {
        watch.Begin();
        long start=Stopwatch.GetTimestamp();
        gpu?.Update();
        long updated=Stopwatch.GetTimestamp();
        // Keep WDDM and auxiliary queries out of the LHM/NVML interval.
        long nvStart=Stopwatch.GetTimestamp();
        var nvReading=ml.Temperature();
        long sampled=Stopwatch.GetTimestamp();
        double? nvC=watch.Track("NVML · GPU",nvReading);
        var sensors=gpu?.Sensors??[];
        var windows=session.Read();
        bool localRing=report.Plan.LocalGpu is "dx" or "gl" or "auto" or "dx12";
        bool streaming=Limits?.FullQueueActive==true||localRing;
        if(streaming){
            PeakMs("dxWindowsQueryMaxMs",sampled);
            PeakMs("dxCorePollMaxMs",start);
        }
        double? core=null,hot=null,memory=null;
        foreach(var s in sensors.Where(s=>s.SensorType==SensorType.Temperature)) {
            switch(s.Name) {
                case "GPU Core":core=ThermalWatch.Maximum(core,watch.Lhm(s)); break;
                case "GPU Hot Spot":case "GPU Hotspot":hot=ThermalWatch.Maximum(hot,watch.Lhm(s)); break;
                case "GPU Memory":case "GPU Memory Junction":memory=ThermalWatch.Maximum(memory,watch.Lhm(s)); break;
            }
        }
        double? wddm=watch.Track("WDDM · GPU",windows.Temp);
        memory=ThermalWatch.Maximum(memory,watch.Track("NVML · VRAM",ml.MemoryTemperature()));
        var temp=ThermalWatch.Maximum(core,ThermalWatch.Maximum(nvC,wddm));
        if(Limits==null)watch.Complete();
        else if(temp==null||watch.Missing){
            // Return partial temperatures before slow optional queries. The
            // watchdog checks heat, revokes the grant and retries this poll.
            return new Sample(0,"",temp,hot,memory){CoreSources=new(core,nvC,wddm)};
        }

        long telemetry=Stopwatch.GetTimestamp();
        var names=new List<string>();
        if(core.HasValue)names.Add("LibreHardwareMonitor");
        if(nvC.HasValue)names.Add("NVML");
        if(wddm.HasValue)names.Add("Windows WDDM");
        if(names.Count!=0)report.Field("Датчик температуры",string.Join(" + ",names));
        else report.Miss("Термодатчик выбранной видеокарты");
        if(Limits!=null)CrossCheck?.CheckBeforeTelemetry(Limits,temp,hot,memory);
        long queryStart=Stopwatch.GetTimestamp();
        var flags=ml.Ready?ml.Reasons():driver.Read();
        if(streaming)PeakMs("dxReasonsMaxMs",queryStart);
        throttle.Observe(ml.Ready?"NVIDIA NVML":driver.Source,flags);

        double? Measure(SensorType type,string name,double max)=>ThermalWatch.Metric(sensors,type,n=>n==name,max);
        void Update(string key,double? value){
            if(value is double n&&double.IsFinite(n)&&n>=0) report.Results[key]=n;
            else report.Results.Remove(key);
        }
        // Read VRAM once per poll, outside the two core temperature reads.
        queryStart=Stopwatch.GetTimestamp();
        bool dx12=localRing&&report.GraphicsApi=="DirectX 12"&&Dedicated&&ml.Memory>0;
        double? Vram(string name)=>dx12?ThermalWatch.Metric(sensors,SensorType.SmallData,n=>n==name,1048576,.5):null;
        var used=Vram("GPU Memory Used");
        var total=Vram("GPU Memory Total");
        // The same adapter's LHM update already queries physical VRAM.
        // Use the tighter free count only for a complete, matching set.
        // DXGI process budget is still checked independently on every poll.
        if(dx12&&GraphicsInfo.PhysicalFreeMiB(ml.Memory,total,used,Vram("GPU Memory Free")) is double available){
            FreeMiB=available;
            report.Results["dxMemorySensorReads"]=report.Results.GetValueOrDefault("dxMemorySensorReads")+1;
        }else{
            ml.UpdateMemory();
            FreeMiB=ml.Free;
            used=ml.Memory-ml.Free??Measure(SensorType.SmallData,"GPU Memory Used",1048576);
            total=ml.Memory??Measure(SensorType.SmallData,"GPU Memory Total",1048576);
        }
        if(streaming)PeakMs("dxMemoryMaxMs",queryStart);
        Update("gpuUsedMiB",used);
        Update("gpuTotalMiB",total);
        GraphicsInfo.ObserveMemory(report,Dedicated,total,used);
        // Avoid slow display-only driver calls on every safety poll.
        // Temperatures, driver alarms, utilization, clocks and the VRAM
        // availability check still run for every measurement.
        // Stagger the three display-only groups. Defer them altogether
        // when this poll has already spent its normal scheduling interval.
        FanSample? fans=null;
        if(!streaming||((lastDisplayPoll==0||Stopwatch.GetElapsedTime(lastDisplayPoll).TotalSeconds>=.33)
                &&Stopwatch.GetElapsedTime(start).TotalSeconds<GpuSensorWindow.PollPeriod)){
            long displayStart=Stopwatch.GetTimestamp();
            if(!streaming||displayGroup==0)Link?.Observe();
            if(!streaming||displayGroup==1)Update("gpuLimitW",ml.LimitWatts());
            if(!streaming||displayGroup==2){
                for(uint i=0;i<2;i++){
                    Update($"fan{i}Pct",ml.FanPct(i));
                    Update($"fan{i}Rpm",ThermalWatch.Metric(sensors.Where(x=>x.Index==i),SensorType.Fan,_=>true,30000));
                }
                double? Fan(string key)=>report.Results.TryGetValue(key,out var n)?n:null;
                if(report.Plan.FlowTenMinutes)
                    fans=new(Fan("fan0Rpm"),Fan("fan1Rpm"),Fan("fan0Pct"),Fan("fan1Pct"));
            }
            if(streaming){
                PeakMs("dxDisplayPollMaxMs",displayStart);
                displayGroup=(displayGroup+1)%3;
                lastDisplayPoll=Stopwatch.GetTimestamp();
            }
        }
        queryStart=Stopwatch.GetTimestamp();
        var usage=ml.Utilization();
        if(streaming)PeakMs("dxUtilizationMaxMs",queryStart);
        var coreLoad=usage.Core??Measure(SensorType.Load,"GPU Core",100);
        var load=coreLoad??Measure(SensorType.Load,"GPU Render/Compute",100);
        if(load!=null) {
            var source=usage.Core!=null?"NVML":coreLoad!=null?"LibreHardwareMonitor · GPU Core":"LibreHardwareMonitor · Render/Compute";
            loadSources.Add(source);
            report.Field("Источник загрузки GPU",string.Join(" + ",loadSources));
        }
        // LHM's "GPU Memory" may refer to allocated space. Only the explicit
        // memory controller channel is comparable with NVML memory utilization.
        var volts=Measure(SensorType.Voltage,"GPU Core Voltage",2.5)??Measure(SensorType.Voltage,"GPU Core",2.5);
        Update("headerGpuV",volts is >0?volts:null);
        GraphicsInfo.RecordPeaks(report,usage.Memory??Measure(SensorType.Load,"GPU Memory Controller",100),volts);
        CoreChannels? sources=null;
        if(CrossCheck!=null){
            sources=new CoreChannels(core,nvC,wddm);
            if(report.Plan.DxOnly&&core.HasValue&&nvC.HasValue){
                double ms=Math.Round(Stopwatch.GetElapsedTime(updated,sampled).TotalMilliseconds,3);
                sources=sources with{LhmMs=Math.Round(Stopwatch.GetElapsedTime(start,updated).TotalMilliseconds,3),
                    NvmlMs=Math.Round(Stopwatch.GetElapsedTime(nvStart,sampled).TotalMilliseconds,3),ReadGapMs=ms};
                report.Results["dxMaxReadGapMs"]=Math.Max(report.Results.GetValueOrDefault("dxMaxReadGapMs"),ms);
            }
        }
        queryStart=Stopwatch.GetTimestamp();
        var coreClock=ml.Clock(0) is >0 and <=30000 and double mhz?mhz:Measure(SensorType.Clock,"GPU Core",30000);
        var memoryClock=ml.Clock(2)??Measure(SensorType.Clock,"GPU Memory",100000);
        var watts=ml.Watts()??Measure(SensorType.Power,"GPU Total",3000)??Measure(SensorType.Power,"GPU Package",3000)
                ??Measure(SensorType.Power,"GPU Power",3000)??Measure(SensorType.Power,"GPU PPT",3000)??Measure(SensorType.Power,"GPU Core",3000);
        if(streaming)PeakMs("dxClockPowerMaxMs",queryStart);
        var sample=new Sample(0,"",temp,hot,memory,coreClock,memoryClock??windows.MemoryMhz,watts,
            ThermalWatch.Metric(sensors,SensorType.Fan,_=>true,30000)??windows.Rpm,
            load){CoreSources=sources,Fans=fans,Flags=report.Plan.FlowTenMinutes?flags:null};
        if(streaming)PeakMs("dxTelemetryMaxMs",telemetry);
        return sample;
    }
}
