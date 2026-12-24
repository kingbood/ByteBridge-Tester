namespace ByteBridge;

enum ThermalResponse { Stable, Watch, Hold, Cut }

// Both graphics governors use the nearest limit (core, hotspot or memory).
// A 3–4 C jump far from any limit gets an immediate, temporary cut. Only
// a fresh return to within one degree can cancel the pending escalation.
sealed class RenderReserve {
    double last=double.NaN,baseline=double.NaN,coolSince=double.NaN,coolMargin,holdUntil;
    double beforeJump=double.NaN;
    public ThermalResponse Observe(double sec,double margin,double rise) {
        bool gap=!double.IsFinite(last)||sec<=last||sec-last>2;
        last=sec;
        bool rising=rise>=3;
        bool confirmed=double.IsFinite(beforeJump)&&(gap||margin<beforeJump-1);
        bool watch=rising&&rise<5&&margin>12&&!gap&&!confirmed;
        beforeJump=watch?margin+rise:double.NaN;
        bool trend=baseline-margin>=2;
        // A single cooler reading must not re-arm the same two-degree
        // peak. Rebase immediately on heating, but only after five seconds
        // continuously cooler on recovery. Use the warmest of those readings.
        if(gap||trend||rising){
            baseline=margin;
            coolSince=double.NaN;
        }else if(margin<=baseline){
            coolSince=double.NaN;
        }else if(double.IsNaN(coolSince)){
            coolSince=sec;
            coolMargin=margin;
        }else{
            coolMargin=Math.Min(coolMargin,margin);
            if(sec-coolSince>=5){
                baseline=coolMargin;
                coolSince=double.NaN;
            }
        }
        if(watch)return ThermalResponse.Watch;
        if(confirmed||rising||margin<=9||(margin<=12&&(gap||trend)))holdUntil=sec+5;
        if(confirmed||rising)return ThermalResponse.Cut;
        return sec<holdUntil?ThermalResponse.Hold:ThermalResponse.Stable;
    }
}

// One decision per sensor interval. A target describes measured GPU utilization,
// not the fraction of wall time spent inside a render call (which also reads
// back, verifies and previews the pair). Only retired pairs feed the controller.
public sealed class LegacyRenderControl {
    readonly int mode, low, high, maxIterations;
    readonly double ceiling;
    public double Duty {get;private set;}=.18;
    public int Iterations {get;private set;}=96;
    public bool Cooling {get;private set;}
    double lastAdjustment=double.NegativeInfinity;
    double previousMargin=double.NaN;
    readonly RenderReserve reserve=new();
    bool shaderHeadroom;
    bool slow, paced, stalled;
    int stablePairs, slowStreak, fastStreak;
    double stableSince=double.NaN, blockUntil;
    public bool CanCreditSleep {get;private set;}
    void ResetWindow(){
        stablePairs=0;
        stableSince=double.NaN;
    }
    public LegacyRenderControl(int mode) {
        this.mode=mode;
        (low,high,ceiling,maxIterations)=mode switch{
            1=>(40,60,.78,96),
            2=>(70,85,.90,288),
            3=>(100,100,1d,576),
            _=>throw new ArgumentOutOfRangeException(nameof(mode))
        };
    }

    public void Observe(Sample s,double limit,GpuThermals? limits=null) {
        limits?.Check(s);
        Guard.Check(s,limit);
        // Preserve the historical secondary limits used by the margin below.
        // This reference implementation is linked only by test projects.
        if(s.Hotspot>=92||s.MemoryC>=88)
            throw new Stop("Legacy secondary temperature limit",protection:true);
        RenderControl.CheckSensors(mode,s);
        double margin=limits?.Margin(s)??Math.Min(limit-s.Temp!.Value,Math.Min(92-(s.Hotspot??0),88-(s.MemoryC??0)));
        var action=reserve.Observe(s.Sec,margin,previousMargin-margin);
        previousMargin=margin;
        Cooling=action!=ThermalResponse.Stable;
        bool rising=action==ThermalResponse.Cut;
        shaderHeadroom=margin>=14&&!Cooling;
        if(!shaderHeadroom){Iterations=96;ExtraDraws=0;}
        Duty=Math.Min(Duty,GpuThermals.DutyCeiling(margin,true));
        // Long readback/verification time is normal on some mobile GPUs.
        // Never treat a single slow frame as proof of sustained headroom.
        if(stalled){blockUntil=s.Sec+5;stalled=false;}
        CanCreditSleep=!Cooling&&s.Sec>=blockUntil&&s.Load is >=0&&s.Load<low;
        if(paced){
            if(margin<14)Iterations=96;
            if(!CanCreditSleep||margin<14||Duty<ceiling)ResetWindow();
            else if(double.IsNaN(stableSince))stableSince=s.Sec;
        }
        if(Cooling){
            // Back off immediately, including when load is below the target.
            if(margin<=12||rising)Duty=Math.Min(Duty,Math.Clamp((margin-2)*.055,.08,.60));
            if(rising)Duty=Math.Max(.08,Duty*.65);
            Iterations=96;
            lastAdjustment=s.Sec;
            return;
        }
        // Keep the last temperature-bounded request through a gap. A missing
        // reading is neither a zero-load sample nor a reason to block work.
        if(s.Load is not (>=0 and <=100))return;
        if(s.Load>high){
            Duty=Math.Max(.08,Duty-.06);
            Iterations=Math.Max(96,Iterations-32);
            lastAdjustment=s.Sec;
        }else if(s.Load<low && s.Sec-lastAdjustment>=1.5){
            if(shaderHeadroom&&Duty>=ceiling&&s.Sec>=blockUntil){
                if(paced){
                    // Slow path: a small step only after multiple independently
                    // verified pairs and fresh below-target sensor samples.
                    if(stablePairs>=4&&s.Sec-stableSince>=2){
                        Iterations=Math.Min(128,Iterations+8);
                        ResetWindow();
                    }
                }else if(!slow)Iterations=Math.Min(maxIterations,Iterations+32);
            }
            Duty=Math.Min(GpuThermals.DutyCeiling(margin,true),Math.Min(ceiling,Duty+.04));
            lastAdjustment=s.Sec;
        }
        slow=false;
    }

    // Extra offscreen draws are never counted as verified frames. Grow only
    // after a fast, verified pair and collapse immediately on a slow batch.
    public int ExtraDraws {get;private set;}
    public int DrawBudget(bool allowed) {
        if(!allowed || !shaderHeadroom || mode==1 || !CanCreditSleep || Cooling || stalled)ExtraDraws=0;
        return ExtraDraws;
    }
    public bool PulseBlocked(double time)=>Cooling||stalled||time<blockUntil;
    int queueReady;
    // Allow a second pair during a stable ramp. The scheduler still charges
    // all measured work, and the engine checks sensor freshness and limits.
    public bool CanOverlap(double time,double duty,double margin) =>
        mode>1 && !PulseBlocked(time) && margin>=11 && duty>=.60 && queueReady>=4;
    public void PairCompleted(double seconds) {
        queueReady=seconds is >0 and <.190 ? Math.Min(4,queueReady+1) : 0;
        if(seconds>=.075)ExtraDraws=0;
        else if(seconds<.045 && shaderHeadroom && mode>1 && CanCreditSleep && !Cooling)
            ExtraDraws=Math.Min(32,ExtraDraws+1);
        if(seconds>=.035){
            slow=true;
            // Don't classify a fast GPU by its first (cold) frame.
            fastStreak=0;
            if(mode>1&&Iterations==96&&seconds<.225){
                if(++slowStreak>=3)paced=true;
            }else slowStreak=0;
        }else{
            slowStreak=0;
            if(paced&&Iterations==96&&++fastStreak>=8){
                paced=false;
                ResetWindow();
            }
        }
        if(seconds>=.225||(!paced&&seconds>=.080)){
            Iterations=96;
            stalled=true;
            CanCreditSleep=false;
            ResetWindow();
        }else if(seconds>=.190){
            ResetWindow();
        }else if(paced&&!double.IsNaN(stableSince)){
            stablePairs++;
        }
    }
}
