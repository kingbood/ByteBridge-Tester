namespace ByteBridge;

// Bound work between sensor polls. Duty is a scheduler budget, not measured utilization.
public sealed class AdaptiveDuty(bool graphics=false) {
    double budget=.18;
    public double Budget {get;private set;}=.18;
    public bool Watching {get;private set;}
    public bool Cooling {get;private set;}
    double last,previous=double.NaN,holdUntil;
    readonly RenderReserve reserve=new();
    public void Observe(double elapsed,double margin,bool render=false) {
        if(!double.IsFinite(elapsed)||!double.IsFinite(margin)||margin<=0)
            throw new Stop("Нет безопасного запаса по температуре.",protection:true);
        double dt=Math.Clamp(elapsed-last,0,1);
        last=elapsed;
        double rise=previous-margin;
        bool rising=rise>=3;
        bool pending=Watching;
        Watching=false;
        previous=margin;
        if(graphics&&render) {
            var action=reserve.Observe(elapsed,margin,rise);
            Watching=action==ThermalResponse.Watch;
            Cooling=action!=ThermalResponse.Stable;
            rising=action==ThermalResponse.Cut;
        } else {
            if(rising||margin<=12)holdUntil=elapsed+5;
            Cooling=rising||margin<=12||elapsed<holdUntil;
        }
        // A hot reading cuts work immediately. Restoration takes at least
        // a minute from the initial budget, even on a fast polling system.
        double cap=Math.Clamp((margin-3)/15,.02,1);
        if(Watching){
            // Preserve the immediate safety cut without permanently ratcheting
            // down after a single isolated rise. No extra work while watching.
            Budget=Math.Min(cap,Math.Max(.02,budget*.55));
            return;
        }
        if(rising) {
            // A second jump compounds the initial cut. A sustained elevated
            // reading keeps it, and does not restore the pre-jump budget.
            if(pending&&rise>=3)budget=Budget;
            budget=Math.Max(.02,budget*.55);
        }
        // Recover gradually once the reserve is restored. A one-degree
        // oscillation at 12/13 C must not lock a cool GPU at its previous low.
        if(graphics && !Cooling) {
            cap=render?GpuThermals.DutyCeiling(margin,true):Math.Min(1,(margin-3)/12);
            budget=Math.Min(1,budget+dt*.013);
        } else if(!Cooling)budget=Math.Min(1,budget+dt*.013);
        Budget=budget=Math.Min(budget,cap);
    }
}
