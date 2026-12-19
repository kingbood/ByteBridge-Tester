using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.Hardware.Gpu;

namespace ByteBridge;

internal sealed class GpuMonitor(Report report,GenericGpu? gpu,Nvml ml,long? luid=null) {
    readonly ThermalWatch watch=new(report);
    readonly ThrottleMonitor throttle=new(report);
    readonly DriverReasons driver=new(gpu);
    readonly HashSet<string> loadSources=[];
    public GpuLink? Link {get;init;}
    public GpuCoreReadings? CrossCheck {get;init;}
    public bool Dedicated {get;init;}

    public Sample Read() {
        watch.Begin();
        gpu?.Update();
        var sensors=gpu?.Sensors??[];
        var windows=DirectXStress.WindowsSensors(luid);
        double? core=null,hot=null,memory=null;
        foreach(var s in sensors.Where(s=>s.SensorType==SensorType.Temperature)) {
            switch(s.Name) {
                case "GPU Core":core=ThermalWatch.Maximum(core,watch.Lhm(s)); break;
                case "GPU Hot Spot":case "GPU Hotspot":hot=ThermalWatch.Maximum(hot,watch.Lhm(s)); break;
                case "GPU Memory":case "GPU Memory Junction":memory=ThermalWatch.Maximum(memory,watch.Lhm(s)); break;
            }
        }
        double? nvC=watch.Track("NVML · GPU",ml.Temperature());
        double? wddm=watch.Track("WDDM · GPU",windows.Temp);
        memory=ThermalWatch.Maximum(memory,watch.Track("NVML · VRAM",ml.MemoryTemperature()));
        watch.Complete();
        CrossCheck?.Observe(core,nvC,wddm);
        var names=new List<string>();
        if(core.HasValue)names.Add("LibreHardwareMonitor");
        if(nvC.HasValue)names.Add("NVML");
        if(wddm.HasValue)names.Add("Windows WDDM");
        if(names.Count!=0)report.Field("Датчик температуры",string.Join(" + ",names));
        else report.Miss("Термодатчик выбранной видеокарты");
        var temp=ThermalWatch.Maximum(core,ThermalWatch.Maximum(nvC,wddm));
        if(ml.Ready)throttle.Observe("NVIDIA NVML",ml.Reasons());
        else throttle.Observe(driver.Source,driver.Read());

        double? Measure(SensorType type,string name,double max)=>ThermalWatch.Metric(sensors,type,n=>n==name,max);
        void Update(string key,double? value){
            if(value is double n&&double.IsFinite(n)&&n>=0) report.Results[key]=n;
            else report.Results.Remove(key);
        }
        var used=ml.Memory-ml.Free??Measure(SensorType.SmallData,"GPU Memory Used",1048576);
        var total=ml.Memory??Measure(SensorType.SmallData,"GPU Memory Total",1048576);
        Update("gpuUsedMiB",used);
        Update("gpuTotalMiB",total);
        GraphicsInfo.ObserveMemory(report,Dedicated,total,used);
        Link?.Observe();
        Update("gpuLimitW",ml.LimitWatts());
        for(uint i=0;i<2;i++){
            Update($"fan{i}Pct",ml.FanPct(i));
            Update($"fan{i}Rpm",ThermalWatch.Metric(sensors.Where(x=>x.Index==i),SensorType.Fan,_=>true,30000));
        }
        var usage=ml.Utilization();
        var coreLoad=usage.Core??Measure(SensorType.Load,"GPU Core",100);
        var load=coreLoad??Measure(SensorType.Load,"GPU Render/Compute",100);
        if(load!=null) {
            var source=usage.Core!=null?"NVML":coreLoad!=null?"LibreHardwareMonitor · GPU Core":"LibreHardwareMonitor · Render/Compute";
            loadSources.Add(source);
            report.Field("Источник загрузки GPU",string.Join(" + ",loadSources));
        }
        // LHM's "GPU Memory" may refer to allocated space. Only the explicit
        // memory controller channel is comparable with NVML memory utilization.
        GraphicsInfo.RecordPeaks(report,usage.Memory??Measure(SensorType.Load,"GPU Memory Controller",100),
            Measure(SensorType.Voltage,"GPU Core Voltage",2.5)??Measure(SensorType.Voltage,"GPU Core",2.5));
        return new Sample(0,"",temp,hot,memory,
            ml.Clock(0)??Measure(SensorType.Clock,"GPU Core",30000),
            ml.Clock(2)??Measure(SensorType.Clock,"GPU Memory",100000)??windows.MemoryMhz,
            ml.Watts()??Measure(SensorType.Power,"GPU Total",3000)??Measure(SensorType.Power,"GPU Package",3000)
                ??Measure(SensorType.Power,"GPU Power",3000)??Measure(SensorType.Power,"GPU PPT",3000)??Measure(SensorType.Power,"GPU Core",3000),
            ThermalWatch.Metric(sensors,SensorType.Fan,_=>true,30000)??windows.Rpm,
            load){CoreSources=CrossCheck==null?null:new CoreChannels(core,nvC,wddm)};
    }
}
