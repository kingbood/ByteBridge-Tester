namespace ByteBridge;

// Bound work between sensor polls. Duty is a scheduler budget, not measured utilization.
public sealed class AdaptiveDuty(bool graphics=false) {
    public double Budget {get;private set;}=.18;
    public bool Cooling {get;private set;}
    double last,previous=double.NaN,holdUntil;
    readonly RenderReserve reserve=new();
    public void Observe(double elapsed,double margin,bool render=false) {
        if(!double.IsFinite(elapsed)||!double.IsFinite(margin)||margin<=0)
            throw new Stop("Нет безопасного запаса по температуре.",protection:true);
        double dt=Math.Clamp(elapsed-last,0,1);
        last=elapsed;
        bool rising=previous-margin>=3;
        previous=margin;
        if(graphics&&render) {
            Cooling=reserve.Hold(elapsed,margin,rising);
        } else {
            if(rising||margin<=12)holdUntil=elapsed+5;
            Cooling=rising||margin<=12||elapsed<holdUntil;
        }
        // A hot reading cuts work immediately. Restoration takes at least
        // a minute from the initial budget, even on a fast polling system.
        double cap=Math.Clamp((margin-3)/15,.02,1);
        if(rising)Budget=Math.Max(.02,Budget*.55);
        // Recover gradually once the reserve is restored. A one-degree
        // oscillation at 12/13 C must not lock a cool GPU at its previous low.
        if(graphics && !Cooling) {
            cap=render?GpuThermals.DutyCeiling(margin,true):Math.Min(1,(margin-3)/12);
            Budget=Math.Min(1,Budget+dt*.013);
        } else if(!Cooling)Budget=Math.Min(1,Budget+dt*.013);
        Budget=Math.Min(Budget,cap);
    }
}
