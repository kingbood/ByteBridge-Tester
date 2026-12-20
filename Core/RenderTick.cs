namespace ByteBridge;

// One poll retires at most one comparison. Workload-only draws are never
// reported as pairs. Empty also includes the private CPU comparison.
public readonly record struct RenderTick(bool Verified,bool Empty,double PairSeconds=0);

public enum RenderJob { Wait, Draw, Pair }

// Charge elapsed time with graphics work outstanding once, irrespective of
// the number of GPU commands, CPU comparisons or polls. This is a conservative
// scheduler budget, not evidence of GPU utilization. Never bank idle credit.
public sealed class RenderBudget {
    double last,owed,mandatoryIdle,previousDuty=1;
    bool started,paused;
    double pausedIdle;
    void Account(double now,bool pending) {
        if(!double.IsFinite(now)||now<last)throw new ArgumentOutOfRangeException(nameof(now));
        double dt=now-last;
        owed=pending ? owed+dt*(1/previousDuty-1) : Math.Max(0,owed-dt);
        if(!pending)mandatoryIdle=Math.Max(0,mandatoryIdle-dt);
        if(paused&&!pending)pausedIdle+=dt;
        last=now;
    }
    // A hold is not a full-power sample. Charge queued work at its actual
    // grant. Only time with no GPU work can satisfy the drop interlock.
    public void Pause(double now,bool pending){
        Account(now,pending);
        paused=true;
    }
    public void Advance(double now,bool pending,double duty,bool continuousClearance=false) {
        if(!double.IsFinite(duty)||duty is <=0 or >1)throw new ArgumentOutOfRangeException(nameof(duty));
        Account(now,pending);
        // A sharp thermal/power cut must take effect before issuing another
        // full pair, even when the previous budget allowed continuous work.
        if(started&&previousDuty-duty>=.15){
            mandatoryIdle=Math.Max(mandatoryIdle,.12-pausedIdle);
            owed=Math.Max(owed,mandatoryIdle);
        }
        // A fresh full clearance supersedes pacing from a previous ramp.
        // Pausing/draining never grants clearance.
        // Full clearance can cancel ordinary pacing but never the minimum
        // empty-queue interval required after a sharp safety cut.
        if(continuousClearance&&duty==1)owed=mandatoryIdle;
        started=true;
        previousDuty=duty;
        paused=false;
        pausedIdle=0;
    }
    public bool CanSubmit(int pending,bool overlap) =>
        !paused&&mandatoryIdle<=0&&(pending==0 ? owed<=0 : pending==1&&overlap&&owed<.018);
    // A lower duty restricts the GPU queue to one command, not the
    // CPU worker. A draw needs neither staging buffer nor CPU pixel array.
    // Always give a due verification priority once those buffers are free.
    public RenderJob Choose(int pending,bool overlap,bool paced,bool busy,bool due,bool singleOnly){
        if(!CanSubmit(pending,overlap))return RenderJob.Wait;
        if(!singleOnly&&!busy&&(due||!overlap&&!paced))return RenderJob.Pair;
        return overlap||paced||singleOnly ? RenderJob.Draw : RenderJob.Wait;
    }
    // A millisecond sleep can consume an entire Windows scheduler tick.
    // Yield only for the short tail, re-checking debt and permit every poll.
    public bool ShortWait(double duty)=>!paused&&duty is >=.8 and <1&&owed is >0 and <=.002;

    // The FPS stopwatch starts at zero after warm-up. Never forgive the
    // cooling time owed by a draw just because the clock origin changed.
    public void RebaseClock()=>last=0;
    public double Remaining=>owed;
}
