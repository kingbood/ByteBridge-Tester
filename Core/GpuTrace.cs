namespace ByteBridge;

// Derived only after the load has ended. The raw samples remain authoritative.
// A second with missing observations stays empty. No interpolation or zero fill.
public sealed record GpuTrace(
    string Api, double? ObservedSec, GpuTrace.Metrics Summary, GpuTrace.Reading[] Seconds,
    bool? ThermalThrottling, bool? HardwareSlowdown, bool? PowerLimited,
    double? CheckedPairs, double? FrameErrors, double? MismatchedPixels,
    double? InvalidPixels, double? ComputeErrors, double? DisplayResets,
    double? DxHresult, string[] Unavailable) {
    // Keep API-local timestamps (including warm-up) to reproduce load
    // evidence without mixing in the much sparser chart or its clock.
    public readonly record struct LoadPoint(double Sec,double? Load,bool Gap){
        internal static LoadPoint From(Sample s)=>new(s.Sec,s.Load,
            s.Phase!="render"||s.GpuTelemetryGap||s.GpuCooling);
    }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public LoadPoint[]? LoadPoints {get;init;}
    internal static GpuTrace? ForCycle(Report pass)=>pass.GpuTelemetry is {} trace
        ?trace with{LoadPoints=pass.Samples.SkipWhile(s=>s.Phase!="render").Select(LoadPoint.From).ToArray()}:null;

    public sealed record Metric(double? Average,double? Max,int Count);
    public sealed record Metrics(Metric LoadPct,Metric TempC,Metric HotspotC,Metric MemoryC,
        Metric Watts,Metric CoreMHz,Metric MemoryMHz,Metric FanRpm,Metric Fan0Rpm,Metric Fan1Rpm,
        Metric Fan0Pct,Metric Fan1Pct,Metric Fps);
    public sealed record Reading(int Second,int Samples,bool Gap,double? LoadPct,double? TempC,
        double? HotspotC,double? MemoryC,double? Watts,double? CoreMHz,double? MemoryMHz,
        double? FanRpm,double? Fan0Rpm,double? Fan1Rpm,double? Fan0Pct,double? Fan1Pct,double? Fps,
        bool? ThermalThrottling,bool? HardwareSlowdown,bool? PowerLimited);

    public static GpuTrace Build(Report report,List<Sample>? readings=null) {
        var v=report.Results;
        double? Get(string key)=>v.TryGetValue(key,out var value)&&double.IsFinite(value)?value:null;
        bool? Flag(string key)=>Get(key) is double n?n>0:null;
        int duration=report.Plan.Seconds;
        double origin=GpuTiming.Warmup(report);
        var rows=(readings??report.Samples).Where(s=>s.Phase=="render"&&double.IsFinite(s.Sec)&&
            s.Sec>=origin-.011&&s.Sec<=origin+duration+3).ToArray();
        Metrics Measure(IEnumerable<Sample> samples){
            Metric Read(Func<Sample,double?> select){
                double sum=0,peak=0;int count=0;
                foreach(var s in samples)if(select(s) is double n&&double.IsFinite(n)&&n>=0){
                    count++;sum+=n;peak=Math.Max(peak,n);
                }
                return count==0?new(null,null,0):new(Math.Round(sum/count,5),peak,count);
            }
            // Rate in the fixed DX11/GL monitor is verified pairs per second.
            return new(Read(x=>x.Load),Read(x=>x.Temp),Read(x=>x.Hotspot),Read(x=>x.MemoryC),
                Read(x=>x.Watts),Read(x=>x.Mhz),Read(x=>x.MemoryMhz),Read(x=>x.Rpm),
                Read(x=>x.Fans?.Rpm0),Read(x=>x.Fans?.Rpm1),Read(x=>x.Fans?.Pct0),Read(x=>x.Fans?.Pct1),
                Read(x=>x.Rate*2));
        }
        var summary=Measure(rows);
        var missing=new List<string>();
        foreach(var field in typeof(Metrics).GetProperties())
            if(field.GetValue(summary) is Metric {Count:0})
                missing.Add(System.Text.Json.JsonNamingPolicy.CamelCase.ConvertName(field.Name));
        var groups=rows.ToLookup(s=>Math.Clamp((int)Math.Floor(Math.Round(s.Sec-origin,3)),0,duration-1));
        int length=groups.Any()?groups.Max(g=>g.Key)+1:0;
        var seconds=new Reading[length];
        for(int i=0;i<length;i++){
            var group=groups[i];
            var m=Measure(group);
            bool? Any(Func<ThrottleFlags,bool?> flag){
                bool? seen=null;
                foreach(var x in group)if(x.Flags is {} f&&flag(f) is bool yes){
                    if(yes)return true;
                    seen=false;
                }
                return seen;
            }
            seconds[i]=new(i+1,group.Count(),!group.Any()||group.Any(x=>x.GpuTelemetryGap||x.GpuCooling),
                m.LoadPct.Average,m.TempC.Average,m.HotspotC.Average,m.MemoryC.Average,m.Watts.Average,
                m.CoreMHz.Average,m.MemoryMHz.Average,m.FanRpm.Average,m.Fan0Rpm.Average,m.Fan1Rpm.Average,
                m.Fan0Pct.Average,m.Fan1Pct.Average,m.Fps.Average,Any(f=>f.Thermal),Any(f=>f.Slowdown),Any(f=>f.Power));
        }
        double? pairs=Get("dxFrames");
        double? errors=pairs>0||Get("dxErrors")>0?Get("dxErrors"):null;
        if(errors==null)missing.Add("frameErrors");
        if(Get("displayResets")==null)missing.Add("displayResets");
        if(Get("thermalFlags")==null)missing.Add("thermalThrottling");
        if(Get("slowdownFlags")==null)missing.Add("hardwareSlowdown");
        if(Get("powerFlags")==null)missing.Add("powerLimited");
        missing.Add("computeErrors");
        return new(report.GraphicsApi??"unknown",Get("dxObservedSec"),summary,seconds,
            Flag("thermalFlags"),Flag("slowdownFlags"),Flag("powerFlags"),pairs,errors,
            Get("dxPairMismatch")??(errors==0?0:null),Get("dxRuleMismatch")??(errors==0?0:null),
            null,Get("displayResets"),Get("dxHresult"),missing.ToArray());
    }
}

public record FanSample(double? Rpm0,double? Rpm1,double? Pct0,double? Pct1);
