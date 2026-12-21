namespace ByteBridge;

// All timestamps are monotonic seconds on the measurement clock. A poll
// starts aging before the driver call; its completion never renews its age.
// The renderer can drain submitted commands while waiting for fresh data.
public sealed class GpuSensorWindow {
    // A longer recovery window never extends the permission to submit GPU work.
    public const double MaxAge=.200,Timeout=2,PollPeriod=.070;
    public const string TimeoutMessage="Нет свежей температуры GPU за 2 с. Нагрузка снята.";
    double? lastFresh;
    double lastDecision;
    public double SubmitUntil {get;private set;}
    public double StopAt {get;private set;}
    public double WaitSeconds {get;private set;}
    public double RefreshAge {get;private set;}
    public bool Stale {get;private set;}

    public void Validate(double at,double now,double deadline){
        double previous=lastFresh??at;
        if(!double.IsFinite(at)||!double.IsFinite(now)||!double.IsFinite(deadline)||
           at<lastDecision||now<at||now>=previous+Timeout)
            throw new Stop(TimeoutMessage,protection:true);
        RefreshAge=now-previous;
        // Count only the uncovered part of the window, once, even if
        // several polls in a row return data older than the submission cap.
        WaitSeconds=Math.Max(0,Math.Min(now,deadline)-Math.Max(lastDecision,previous+MaxAge));
        lastDecision=now;
        Stale=now>=at+MaxAge;
        if(!Stale)lastFresh=at;
        else lastFresh??=at;
        SubmitUntil=Math.Min(deadline,lastFresh.Value+MaxAge);
        StopAt=Math.Min(deadline,lastFresh.Value+Timeout);
    }
}
