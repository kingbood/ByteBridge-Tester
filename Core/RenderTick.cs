namespace ByteBridge;

// One poll retires at most one comparison. Workload-only draws are never
// reported as pairs. Empty also includes the private CPU comparison.
public readonly record struct RenderTick(bool Verified,bool Empty,double PairSeconds=0);

// Charge elapsed time with graphics work outstanding once, irrespective of
// the number of GPU commands, CPU comparisons or polls. This is a conservative
// scheduler budget, not evidence of GPU utilization. Never bank idle credit.
public sealed class RenderBudget {
    double last,owed,previousDuty=1;
    bool started;
    public void Advance(double now,bool pending,double duty,bool continuousClearance=false) {
        if(!double.IsFinite(now)||now<last||!double.IsFinite(duty)||duty is <=0 or >1)
            throw new ArgumentOutOfRangeException();
        double dt=now-last;
        owed=pending ? owed+dt*(1/previousDuty-1) : Math.Max(0,owed-dt);
        // A sharp thermal/power cut must take effect before issuing another
        // full pair, even when the previous budget allowed continuous work.
        if(started&&previousDuty-duty>=.15)owed=Math.Max(owed,.12);
        // A fresh full clearance supersedes pacing from a previous ramp.
        // Pausing/draining also passes duty=1 but never receives clearance.
        if(continuousClearance&&duty==1)owed=0;
        started=true;
        previousDuty=duty;
        last=now;
    }
    public bool CanSubmit(int pending,bool overlap) =>
        pending==0 ? owed<=0 : pending==1&&overlap&&owed<.018;
    // The FPS stopwatch starts at zero after warm-up. Never forgive the
    // cooling time owed by a draw just because the clock origin changed.
    public void RebaseClock()=>last=0;
    public double Remaining=>owed;
}
