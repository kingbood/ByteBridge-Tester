namespace ByteBridge;

// Duration evidence for the scheduled 3D phase. Keep the existing
// sample mean (dxLoad) separate. Neither an isolated peak nor the requested
// profile says how long the card actually stayed busy.
public static class GpuLoadEvidence {
    const long MaxGapMs=2000;

    // Three 17-bit pair counts per exact JSON integer. Saved with the other
    // checkpoint counters. The site checks the sum against dxFrames.
    static readonly string[] PairKeys=Enumerable.Range(0,15).Select(i=>"fpsBin"+i).ToArray();
    public static void RecordPair(Report report,double elapsed,int duration) {
        if(!double.IsFinite(elapsed)||elapsed<0||duration<=0||duration>2700)return;
        int minute=Math.Min((int)(Math.Min(elapsed,duration)/60),(duration-1)/60);
        string key=PairKeys[minute/3];
        int shift=17*(minute%3);
        long block=(long)report.Results.GetValueOrDefault(key);
        // Never carry into the next minute. Overflow invalidates the chart only.
        if(((block>>shift)&131071)<131071)report.Results[key]=block+(1L<<shift);
    }

    // Seven 7-bit entries per exact JSON integer keep the encrypted return URL small.
    // 0 is missing, 1..101 encode 0..100%. Use the active clock retained on resume.
    static void MinuteLoads(Report report) {
        var seconds=report.Plan.Seconds;
        if(seconds is not (1200 or 1800 or 2700 or 5400))return;
        var schedule=RenderControl.Schedule(seconds);
        var warmup=GpuTiming.Warmup(report);
        var start=schedule.Vram+schedule.Compute+warmup;
        var count=(schedule.Render+59)/60;
        var clocks=new (double sum,int count)[count];
        var peaks=new int[(int)Math.Ceiling((seconds+warmup)/60)];
        foreach(var s in report.Samples){
            if(!double.IsFinite(s.Sec)||s.Sec<0||s.Sec>seconds+warmup||s.Phase=="idle")continue;
            int k=Math.Min(peaks.Length-1,(int)(s.Sec/60));
            if(s.Temp is >0 and <=255)peaks[k]=Math.Max(peaks[k],(int)Math.Round(s.Temp.Value));
            double t=s.Sec-start;
            if(s.Phase=="render"&&t>=0&&t<schedule.Render&&s.Mhz is >0 and <=8191){
                ref var clock=ref clocks[(int)(t/60)];
                clock.sum+=s.Mhz.Value;clock.count++;
            }
        }
        // Keep each integer within 52 bits for lossless JSON/JavaScript round trips.
        void Pack(string prefix,int bits,int size,int length,Func<int,long> read){
            for(int i=0;i<length;i+=size){
                long n=0;
                for(int j=i;j<Math.Min(i+size,length);j++)n|=read(j)<<(bits*(j-i));
                string key=prefix+i/size;
                if(n>0)report.Results[key]=n;
                else report.Results.Remove(key);
            }
        }
        if(report.Results.ContainsKey("gpuProof")){
            Pack("mhzBin",13,4,count,i=>clocks[i].count>0?(long)Math.Round(clocks[i].sum/clocks[i].count):0);
            if(seconds>1800)Pack("tBin",8,6,peaks.Length,i=>peaks[i]);
        }
        var sums=new double[count];
        var samples=new int[count];
        foreach(var s in report.Samples) {
            if(s.Phase!="render"||s.Load is not (>=0 and <=100)||!double.IsFinite(s.Sec))continue;
            var t=s.Sec-start;
            if(t<0||t>=schedule.Render)continue;
            int i=(int)(t/60);
            sums[i]+=s.Load.Value;
            samples[i]++;
        }
        for(int i=0;i<count;i+=7) {
            long block=0;
            for(int j=i;j<Math.Min(i+7,count);j++)
                if(samples[j]>0)block|=(1L+(long)Math.Floor(sums[j]/samples[j]+0.5))<<(7*(j-i));
            var key="dxMin"+(i/7);
            if(block==0)report.Results.Remove(key);
            else report.Results[key]=block;
        }
    }

    // Flow99 remains the wire identifier. Only the fixed-queue beta uses
    // a 95% profile. Keep the independent 99% evidence for comparisons.
    public static int SaturationTarget(Plan plan)=>plan.FixedFlow?95:99;
    public static void Summarize(Report report) => Measure(report);
    public static bool ProfileReached(Report report) => Measure(report);
    static bool Measure(Report report) {
        var plan=report.Plan;
        if(plan.Kind!="gpu"||plan.LocalGpu!=null||plan.DxProbe||plan.Combined||!plan.Valid())return false;
        if(!plan.DxOnly)MinuteLoads(report);
        var (low,high)=plan.SelectedMode switch {
            1=>(40,60), 2=>(70,85), 3=>(90,report.Results.GetValueOrDefault("dxAdaptive")==1?100:95),
            _=>throw new InvalidOperationException("Неизвестный режим GPU.")
        };
        var values=report.Results;
        bool saturation=values.GetValueOrDefault("dxFlow99")==1;
        int minimum=SaturationTarget(plan);
        bool shortBeta=minimum==95;
        if(saturation)(low,high)=(minimum,100);
        if(shortBeta)values["dxTargetMin"]=minimum;
        values.Remove("dx95Sec");
        values.Remove("dx95LongestSec");
        values.Remove("dxProfileSec");
        values.Remove("dxProfileLongestSec");
        values.Remove("dxObservedSec");
        values.Remove("dxHighSec");
        values.Remove("dx99Sec");
        values.Remove("dx99LongestSec");
        long maxLoadTime=0,maxLoadRun=0,maxLoadBest=0;
        values.Remove("dxTargetSec");
        values.Remove("dxLongestHighSec");

        values.Remove("dx70Sec");
        values.Remove("dx70LongestSec");
        long adaptive=0,run=0,best=0;
        long observed=0,busy=0,target=0,longest=0,streak=0;
        long previous=-1,latest=-1;
        double previousLoad=0;
        var warmup=GpuTiming.Warmup(report);
        bool timed=values.TryGetValue("dxWarmupSec",out var offset);
        // A beta report must never use the legacy unanchored window or
        // fall back to a normal load profile if preflight did not finish.
        if(shortBeta&&!saturation)return false;
        if(saturation&&(!timed||!GpuTiming.ValidWarmup(offset)||plan.SelectedMode is not (2 or 3)))return false;
        // For a dual cycle, use the original DX pass with its own time
        // origin but the outer plan's thresholds, never the beta profile.
        var raw=report.GpuTelemetry?.LoadPoints;
        long begin=(plan.DxOnly||raw!=null?0:plan.Seconds*300L)+(long)Math.Round(warmup*1000),end=begin+plan.Seconds*(plan.DxOnly?1000L:500L);
        IEnumerable<GpuTrace.LoadPoint> points=raw??report.Samples.Select(GpuTrace.LoadPoint.From);
        foreach(var sample in points) {
            // Samples use millisecond timestamps. Subtract integer ticks so
            // that a gap of precisely two seconds is handled consistently.
            if(!double.IsFinite(sample.Sec)||sample.Sec<0||sample.Sec>plan.Seconds+warmup+3){
                previous=-1;streak=run=maxLoadRun=0;
                continue;
            }
            long now=(long)Math.Round(sample.Sec*1000,MidpointRounding.AwayFromZero);
            bool rewind=now<latest;
            latest=Math.Max(latest,now);
            if(rewind||sample.Gap||sample.Load is not (>=0 and <=100)) {
                previous=-1;streak=run=maxLoadRun=0;
                continue;
            }
            double load=sample.Load.Value;
            long dt=now-previous;
            if(previous>=0&&dt is >0 and <=MaxGapMs) {
                if(timed)dt=Math.Max(0,Math.Min(end,now)-Math.Max(begin,previous));
                observed+=dt;
                // Require both endpoints. Never interpolate a threshold
                // crossing or bridge across missing/out-of-phase readings.
                // Only the local Flow 99 diagnostic requires saturation.
                // Ordinary test profiles retain their original thresholds.
                if(previousLoad>=99&&load>=99) {
                    maxLoadTime+=dt;
                    maxLoadRun+=dt;
                    maxLoadBest=Math.Max(maxLoadBest,maxLoadRun);
                } else maxLoadRun=0;
                if(previousLoad>=90&&load>=90) {
                    busy+=dt;
                    streak+=dt;
                    longest=Math.Max(longest,streak);
                } else streak=0;
                if(previousLoad>=low&&load>=low) {
                    adaptive+=dt;
                    run+=dt;
                    best=Math.Max(best,run);
                } else run=0;
                if(previousLoad>=low&&previousLoad<=high&&load>=low&&load<=high)target+=dt;
            } else streak=run=maxLoadRun=0;
            previous=now;
            previousLoad=load;
        }
        // No evidence is different from an observed interval at 0% load.
        // Truncate once, after summing, so 59.999 s never becomes 60 s.
        if(observed==0)return false;
        static double Seconds(long ms)=>(ms/10)/100d;
        // Presence (including zero attempts) identifies automatic limited-sensor runs.
        if(!saturation&&plan.SelectedMode==2&&values.ContainsKey("dxPulseCount")){
            values["dx70Sec"]=Seconds(adaptive);
            values["dx70LongestSec"]=Seconds(best);
        }
        values["dxProfileSec"]=Seconds(adaptive);
        values["dxProfileLongestSec"]=Seconds(best);
        if(shortBeta){
            // The profile counters already use both endpoints, the exact
            // render window and all gap/hold exclusions at this threshold.
            values["dx95Sec"]=Seconds(adaptive);
            values["dx95LongestSec"]=Seconds(best);
        }
        values["dxObservedSec"]=Seconds(observed);
        values["dxHighSec"]=Seconds(busy);
        values["dx99Sec"]=Seconds(maxLoadTime);
        values["dx99LongestSec"]=Seconds(maxLoadBest);
        values["dxTargetSec"]=Seconds(target);
        values["dxLongestHighSec"]=Seconds(longest);
        long duration=end-begin;
        if(saturation)return best==duration&&observed==duration;
        return observed>=duration*.9 && observed<=duration+2000 &&
            adaptive>=duration*.8 && best>=60000;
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
