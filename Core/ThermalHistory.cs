namespace ByteBridge;

// The 3 s thermal history is independent of the 99% evidence clock.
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
    public void Add(Sample s)=>samples.Enqueue(s);
}
