namespace ByteBridge;

// The second pass has its own cold-start checks. Wait for a cool,
// stable baseline instead of guessing it from the first idle sample.
public sealed class GpuCooldown(GpuThermals limits) {
    readonly Queue<Sample> recent=new();
    public int Target=>Math.Min(60,limits.RegulationC-16);
    public bool Ready(Sample s){
        limits.Check(s);
        if(recent.TryPeek(out _)&&s.Sec-recent.Last().Sec is <=0 or >1.5)
            throw new Stop("Прерван опрос при охлаждении.",protection:true);
        if(s.Temp>Target||limits.Margin(s)<16||limits.CoreReadings is not {Channels:>=1,Spread:<=4}
            ||s.Load is not (>=0 and <=25)||s.Mhz is not (>0 and <=30000)){
            recent.Clear();
            return false;
        }
        recent.Enqueue(s);
        while(recent.Count>1&&s.Sec-recent.Peek().Sec>5)recent.Dequeue();
        if(recent.Count<6||s.Sec-recent.Peek().Sec<3||s.Sec<5||s.Temp>recent.Peek().Temp||
            recent.Max(x=>x.Temp)-recent.Min(x=>x.Temp)>3||
            s.Hotspot>recent.Peek().Hotspot||s.MemoryC>recent.Peek().MemoryC)return false;
        limits.Check(s,true);
        return true;
    }
}
