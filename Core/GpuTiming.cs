using System.Text.Json;

namespace ByteBridge;

// The requested duration stays in the signed plan. Warm-up advances the
// sample clock but cannot replace any of the measured Direct3D window.
public static class GpuTiming {
    public const int MaxWarmupSec=60;
    public static int Maximum(Plan p)=>p.Seconds+(p.Kind=="gpu"&&!p.DxProbe&&!p.Combined?MaxWarmupSec:0);
    // The supervisor spans both runs. Sensor freshness and device
    // watchdogs remain per pass and are not extended by this limit.
    public static int WorkerSeconds(Plan p)=>Maximum(p)*(p.FlowTenMinutes&&p.SingleApi==null?2:1)+300;
    public static int WorkerMessageLimit(Plan p)=>p.LocalGpu is "dx" or "gl" or "dx12" or "auto"?16_000_000:p.FlowTenMinutes?(p.SingleApi==null?24_000_000:12_000_000):8_000_000;
    // Place the *first* render reading just before (or on) the scheduled
    // window. The final sensor read brackets its other end. This never
    // extends evidence past either actual observation.
    public static double MeasurementOffset(double elapsed)=>
        Math.Min(MaxWarmupSec,Math.Ceiling(elapsed*100)/100);
    // At millisecond precision a late first reading or an early last
    // reading must not round outward to a full, unobserved window.
    internal static double RenderStamp(Report report,double at){
        long start=(report.Plan.DxOnly?0:report.Plan.Seconds*300L)+(long)Math.Round(Warmup(report)*1000);
        long end=start+report.Plan.Seconds*(report.Plan.DxOnly?1000L:500L);
        double stamp=Math.Round(at,3);
        if(at>start/1000d&&stamp<=start/1000d)return (start+1)/1000d;
        if(at<end/1000d&&stamp>=end/1000d)return (end-1)/1000d;
        return stamp;
    }
    public static bool ValidWarmup(double value)=>value is >=0 and <=MaxWarmupSec && Math.Round(value,2)==value;
    public static double Warmup(Report r) {
        double seconds=r.Results.GetValueOrDefault("dxWarmupSec");
        return r.Plan.Kind=="gpu"&&ValidWarmup(seconds)?seconds:0;
    }

    // A final sensor read can overrun the deadline by at most the watchdog interval.
    static bool Complete(Plan p,double elapsed,double extra)=>p.Kind=="gpu"&&ValidWarmup(extra)&&
        elapsed>=p.Seconds+extra&&elapsed<=p.Seconds+extra+3;
    public static bool Complete(Report r){
        bool timed=r.Results.TryGetValue("dxWarmupSec",out double extra);
        if(extra==0&&r.Samples.Any(s=>s.Phase=="gpuWarmup"))return false;
        return !timed||Complete(r.Plan,r.Elapsed,extra);
    }
    public static bool Complete(Plan p,JsonElement report,JsonElement counters)=>
        !counters.TryGetProperty("dxWarmupSec",out var extra)||
        (extra.ValueKind==JsonValueKind.Number&&extra.TryGetDouble(out double seconds)&&
         report.TryGetProperty("elapsed",out var elapsed)&&elapsed.ValueKind==JsonValueKind.Number&&
         elapsed.TryGetDouble(out double t)&&Complete(p,t,seconds));
}
