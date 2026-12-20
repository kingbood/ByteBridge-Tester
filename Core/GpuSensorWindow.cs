namespace ByteBridge;

// All timestamps are monotonic seconds on the measurement clock. A poll
// starts aging before the driver call; its completion never renews its age.
// The renderer can drain submitted commands while waiting for fresh data.
public sealed class GpuSensorWindow {
    public const double MaxAge=.200,Timeout=.650,PollPeriod=.070;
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
            throw new Stop("Нет свежей температуры GPU за 650 мс. Нагрузка снята.",protection:true);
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
