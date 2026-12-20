namespace ByteBridge;

// The 3 s thermal history is independent of both measured load clocks.
// Compare peaks on disjoint time windows: one cool sample after a
// throttled draw is not a new baseline. Never average away a hot poll.
internal sealed class ThermalHistory {
    readonly Queue<Sample> samples=new();
    public IEnumerable<Sample> Samples=>samples;
    public double PriorPeak {get;private set;}
    public double RecentPeak {get;private set;}
    public double AuxiliaryRise {get;private set;}
    public bool HasBaseline {get;private set;}
    public bool Stable {get;private set;}
    public void Measure(Sample current){
        while(samples.TryPeek(out var oldest)&&current.Sec-oldest.Sec>3)samples.Dequeue();
        PriorPeak=AuxiliaryRise=0;
        RecentPeak=current.Temp!.Value;
        int older=0,recent=0;
        bool clean=true;
        double lastTime=double.NaN;
        foreach(var p in samples){
            if(current.Sec-p.Sec<.70){
                RecentPeak=Math.Max(RecentPeak,p.Temp!.Value);
                recent++;
            }else{
                PriorPeak=Math.Max(PriorPeak,p.Temp!.Value);
                older++;
            }
            if(p.Phase!="render"||p.GpuCooling||p.CoreSources==null||p.Sec-lastTime>.35||
               p.Load is not (>=85 and <=100)||current.Mhz<p.Mhz*.95)clean=false;
            lastTime=p.Sec;
            AuxiliaryRise=Math.Max(AuxiliaryRise,Math.Max(current.Hotspot-p.Hotspot??0,current.MemoryC-p.MemoryC??0));
        }
        HasBaseline=older>=2;
        Stable=clean&&HasBaseline&&recent>=2&&RecentPeak<=PriorPeak+1&&AuxiliaryRise==0&&
            current.Sec-lastTime<=.16&&current.Sec-samples.Peek().Sec>=1.25;
    }
    // A prior maximum must exclude the sample being judged. The split in
    // Measure() is useful for detecting rising peaks, but would otherwise
    // hide a maximum that is just under 700 ms old. Require nearby readings
    // on the same paths. Neither a single outlier nor a cooling stop qualifies.
    public bool Supports(Sample s,bool edge) {
        double previous=double.NaN,first=double.NaN;
        int near=0;
        bool seen=false,changed=false;
        var current=s.CoreSources!;
        foreach(var p in samples){
            if(s.Sec-p.Sec>(edge?1.65:1.35))continue;
            if(p.Phase!="render"||p.GpuCooling||p.Load is not (>=95 and <=100)||
               p.CoreSources is not {BeforeRetry:null} c||p.Sec-previous>.35||
               c.Nvml.HasValue!=current.Nvml.HasValue||c.Lhm.HasValue!=current.Lhm.HasValue||
               c.Wddm.HasValue!=current.Wddm.HasValue||s.Mhz<p.Mhz*.95||
               s.Hotspot>p.Hotspot||s.MemoryC>p.MemoryC)return false;
            if(double.IsNaN(first))first=p.Sec;
            previous=p.Sec;
            double gap=s.Temp!.Value-p.Temp!.Value;
            if(gap<0||gap>(edge?4:5)||edge&&gap==0)return false;
            if(gap>1)changed=true;
            bool agreed=!(p.Temp-c.Lhm>1||p.Temp-c.Nvml>1||p.Temp-c.Wddm>1);
            if(edge&&!agreed||p.Temp-c.Lhm>3||p.Temp-c.Nvml>3||p.Temp-c.Wddm>3)return false;
            if(agreed&&gap<=1)near++;
            if(gap==(edge?1:0))seen=true;
        }
        // Do not renew an expired edge on a frozen sensor value.
        return seen&&changed&&near>=3&&s.Sec-previous<=.30&&s.Sec-first>=(edge?1.25:1);
    }
    public void Add(Sample s)=>samples.Enqueue(s);
}
