namespace ByteBridge;

// Duration evidence for the scheduled DirectX phase. Keep the existing
// sample mean (dxLoad) separate. Neither an isolated peak nor the requested
// profile says how long the card actually stayed busy.
public static class GpuLoadEvidence {
    const long MaxGapMs=2000;

    public static void Summarize(Report report) {
        var plan=report.Plan;
        if(plan.Kind!="gpu"||plan.DxProbe||plan.Combined||!plan.Valid())return;
        var (low,high)=plan.SelectedMode switch {
            1=>(40,60), 2=>(70,85), 3=>(90,report.Results.GetValueOrDefault("dxAdaptive")==1?100:95),
            _=>throw new InvalidOperationException("Неизвестный режим GPU.")
        };
        var values=report.Results;
        values.Remove("dxObservedSec");
        values.Remove("dxHighSec");
        values.Remove("dxTargetSec");
        values.Remove("dxLongestHighSec");

        values.Remove("dx70Sec");
        values.Remove("dx70LongestSec");
        long adaptive=0,run=0,best=0;
        long observed=0,busy=0,target=0,longest=0,streak=0;
        long previous=-1,latest=-1;
        double previousLoad=0;
        foreach(var sample in report.Samples) {
            // Samples use millisecond timestamps. Subtract integer ticks so
            // that a gap of precisely two seconds is handled consistently.
            if(!double.IsFinite(sample.Sec)||sample.Sec<0||sample.Sec>plan.Seconds+3){
                previous=-1;streak=run=0;
                continue;
            }
            long now=(long)Math.Round(sample.Sec*1000,MidpointRounding.AwayFromZero);
            bool rewind=now<latest;
            latest=Math.Max(latest,now);
            if(rewind||sample.Phase!="render"||sample.Load is not (>=0 and <=100)) {
                previous=-1;streak=run=0;
                continue;
            }
            double load=sample.Load.Value;
            long dt=now-previous;
            if(previous>=0&&dt is >0 and <=MaxGapMs) {
                observed+=dt;
                // Require both endpoints. Never interpolate a threshold
                // crossing or bridge across missing/out-of-phase readings.
                if(previousLoad>=90&&load>=90) {
                    busy+=dt;
                    streak+=dt;
                    longest=Math.Max(longest,streak);
                } else streak=0;
                if(previousLoad>=70&&load>=70) {
                    adaptive+=dt;
                    run+=dt;
                    best=Math.Max(best,run);
                } else run=0;
                if(previousLoad>=low&&previousLoad<=high&&load>=low&&load<=high)target+=dt;
            } else streak=run=0;
            previous=now;
            previousLoad=load;
        }
        // No evidence is different from an observed interval at 0% load.
        // Truncate once, after summing, so 59.999 s never becomes 60 s.
        if(observed==0)return;
        static double Seconds(long ms)=>(ms/10)/100d;
        // Presence (including zero attempts) identifies automatic limited-sensor runs.
        if(plan.SelectedMode==2&&values.ContainsKey("dxPulseCount")){
            values["dx70Sec"]=Seconds(adaptive);
            values["dx70LongestSec"]=Seconds(best);
        }
        values["dxObservedSec"]=Seconds(observed);
        values["dxHighSec"]=Seconds(busy);
        values["dxTargetSec"]=Seconds(target);
        values["dxLongestHighSec"]=Seconds(longest);
    }

    // The denominator is the full planned graphics window, even if the
    // sensor was unavailable. Evaluate only after Report.Finish sets State.
    public static bool Sustained(Report report) {
        var plan=report.Plan;
        if(report.State!="completed"||plan.Kind!="gpu"||plan.DxProbe||plan.Combined||!plan.Valid())return false;
        var m=report.Results;
        int seconds=RenderControl.Schedule(plan.Seconds).Render;
        return m.TryGetValue("dxObservedSec",out var observed)&&observed>=seconds*.9&&observed<=seconds
            &&m.TryGetValue("dxHighSec",out var busy)&&busy>=seconds*.8&&busy<=observed
            &&m.TryGetValue("dxLongestHighSec",out var longest)&&longest>=60&&longest<=busy;
    }
}
