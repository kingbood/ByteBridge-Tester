namespace ByteBridge;

// Short excursions only for automatic DirectX tests with missing auxiliary
// thermometers. A pulse is a requested budget, never proof of measured load.
public sealed class GpuPulse(double? idle=null) {
    double previous=double.NaN,baseline=idle??double.NaN,clock,stableSince=double.NaN;
    double changed=double.NegativeInfinity,start=double.NaN,next,low,high,lastTemp;
    int samples;
    public int Count {get;private set;}
    public bool Active=>double.IsFinite(start);
    public double Budget(double now)=>!Active||now<start||now-start>=8 ? 0 :
        Math.Min(1,initial+.045*(now-start));
    double initial;
    public void Cancel(double now) {
        if(Active)next=now+45;
        start=stableSince=double.NaN;
        samples=0;
    }
    public void Observe(Sample s,GpuThermals limits,double duty,bool inhibited) {
        double now=s.Sec;
        bool gap=!double.IsFinite(previous)||now<=previous||now-previous>1.5;
        previous=now;
        if(!double.IsFinite(now)||s.Phase!="render"||s.Temp is not (>=5 and <=145)||
           s.Load is not (>=0 and <=100)||s.Mhz is not (>0 and <=30000)||
           s.Hotspot!=null&&s.MemoryC!=null||inhibited||
           limits.Margin(s)<(limits.Platform==GpuPlatform.Desktop?16:18)) {
            Cancel(now);return;
        }
        double t=s.Temp.Value;
        if(double.IsNaN(baseline))baseline=t;
        if(Math.Abs(t-baseline)>=1){changed=now;baseline=t;}
        if(gap||t-lastTemp>=2||s.Load<60||s.Mhz<clock*.85) {
            Cancel(now);clock=s.Mhz.Value;lastTemp=t;return;
        }
        lastTemp=t;
        if(Active) {
            if(now-start>=8||t-high>=2||s.Mhz<clock*.9)Cancel(now);
            return;
        }
        if(now<next||s.Load>85){Cancel(now);return;}
        if(double.IsNaN(stableSince)){
            stableSince=now;low=high=t;clock=s.Mhz.Value;
        }
        low=Math.Min(low,t);high=Math.Max(high,t);
        if(high-low>3){Cancel(now);return;}
        samples++;
        // A flat, potentially frozen core reading alone is insufficient.
        if(samples>=30&&now-stableSince>=30&&now-changed<=60&&duty>=.70){
            start=now;initial=duty;Count++;
        }
    }
}
