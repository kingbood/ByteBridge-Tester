namespace ByteBridge;

// The first idle reading is a comparison target, never a safety limit.
// Both the preferred path and the timed fallback must pass the same
// independent checks for low load and stable cooling.
public sealed class GpuCooldown(GpuThermals limits,double? firstIdleC=null) {
    readonly Queue<Sample> recent=new();
    public double? ReferenceC {get;}=firstIdleC is >=5 and <GpuThermals.EmergencyC?firstIdleC:null;
    public int Target=>Math.Min(60,limits.RegulationC-16);
    public double Preferred=>Math.Min(Target,(ReferenceC+5)??Target);
    public bool Fallback {get;private set;}
    bool Safe(Sample s)=>s.Temp<=Target&&limits.Margin(s)>=16&&
        limits.CoreReadings is {Channels:>=1,Spread:<=4}&&
        s.Load is >=0 and <=25&&s.Mhz is >0 and <=30000;
    public bool Ready(Sample s){
        Fallback=false;
        limits.Check(s);
        if(recent.TryPeek(out _)&&s.Sec-recent.Last().Sec is <=0 or >1.5)
            throw new Stop("Прерван опрос при охлаждении.",protection:true);
        if(!Safe(s)){
            recent.Clear();
            return false;
        }
        recent.Enqueue(s);
        while(recent.Count>1&&s.Sec-recent.Peek().Sec>5)recent.Dequeue();
        if(recent.Count<6||s.Sec-recent.Peek().Sec<3||s.Sec<5||s.Temp>recent.Peek().Temp||
            recent.Max(x=>x.Temp)-recent.Min(x=>x.Temp)>3||
            s.Hotspot>recent.Peek().Hotspot||s.MemoryC>recent.Peek().MemoryC)return false;
        limits.Check(s,true);
        // Keep the entire original stability window for the fallback.
        // At least three seconds of that window must be cool enough to
        // claim a matched start. A transient dip is not sufficient.
        if(ReferenceC!=null){
            var start=recent.Reverse().TakeWhile(x=>x.Temp<=Preferred).LastOrDefault();
            if(start==null||s.Sec-start.Sec<3){
                if(s.Sec<55)return false;
                Fallback=true;
            }
        }
        return true;
    }
    public void ConfirmStart(Sample s){
        limits.Check(s,true);
        if(!Safe(s))throw new Stop("Перед запуском OpenGL не удалось подтвердить охлаждение и низкую загрузку GPU. Дайте карте остыть и закройте другие нагрузки.",protection:true);
    }
    public static void RecordComparison(Report r){
        var stats=r.Results;
        // Compare the actual pre-warmup samples, after context creation.
        if(!stats.TryGetValue("cooldownReferenceC",out var first)||
            !stats.TryGetValue("idleC",out var second))return;
        double delta=Math.Round(second-first,2);
        stats["cooldownIdleDeltaC"]=delta;
        stats["cooldownMismatch"]=Math.Abs(delta)>5||stats.GetValueOrDefault("cooldownFallback")==1?1:0;
    }
}
