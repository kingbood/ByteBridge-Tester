namespace ByteBridge;

// All modes refer to the rate at which work is submitted. Utilization
// and verified frame counts are produced independently by the monitor.
internal enum DemandMode { Stopped, Limited, Trim, Balance, Confirm, Recover, Continuous }
internal readonly record struct RenderFeedback(
    bool Off,bool Veto,bool EmergencyTrend,bool Watch,bool Mild,
    bool Trim,bool Balance,bool Confirm,bool Release,bool Clear,bool Heating,
    double Margin,double ToRest,double Rise,double Interval);

internal sealed class RenderDemand {
    public double Duty {get;private set;}
    public DemandMode Mode {get;private set;}
    public bool Cooling=>Mode is not (DemandMode.Recover or DemandMode.Continuous);
    public bool FastReturn {get;private set;}
    public bool Damped {get;private set;}
    double settling;
    double stableSeconds;

    // Control the supply, not the utilization sensor. A low utilization
    // reading must never drive an integrator into a thermal interlock.
    // The highest-priority constraint is applied in the very same poll.
    public void Advance(RenderFeedback input){
        FastReturn=Damped=false;
        if(input.Off){
            Duty=stableSeconds=0;
            settling=0;
            Mode=DemandMode.Stopped;
            return;
        }
        double previous=Duty;
        double cap=GpuThermals.DutyCeiling(input.Margin,true);
        bool restrict=input.Veto||input.EmergencyTrend||input.Watch;
        if(input.Veto)cap=Math.Min(cap,.25);
        if(input.EmergencyTrend)cap=Math.Min(cap,.40);
        if(input.Watch)cap=Math.Min(cap,input.Mild?.92:.65);
        double request=previous==0?.22:previous;
        if(restrict){
            Mode=DemandMode.Limited;
            if(previous>=.85&&cap<.85)settling=1;
            stableSeconds=0;
        }else if(input.Balance||input.Trim||input.Confirm){
            Mode=input.Balance?DemandMode.Balance:input.Trim?DemandMode.Trim:DemandMode.Confirm;
            // Do not turn a drop in measured load into another step down
            // while validating an already falling temperature.
            double paced=input.Confirm?Math.Min(.95,previous):Math.Max(.85,Math.Round(previous-.05,6));
            cap=Math.Min(cap,paced);
            stableSeconds=0;
        }else if(cap==1&&(previous==1||input.Clear&&previous>=.90&&settling==0)){
            // Continuous mode never accumulates a time budget. Preserve
            // the start/restart ramp and the deep-cut interlock. A change
            // to any thermal ceiling takes effect on the very next poll.
            FastReturn=previous<1;
            settling=stableSeconds=0;
            Mode=DemandMode.Continuous;
            request=1;
        }else{
            // After a deep cut, the board may still be heating as utilization
            // catches up. Wait for a level/falling reading in the warm band.
            // No debt or time credit is transferred across a stop.
            if(input.Rise>0||input.Interval>.35)stableSeconds=0;
            else stableSeconds+=input.Interval;
            settling=Math.Max(0,settling-input.Interval);
            Damped=settling>0&&(input.Heating||input.Rise>0)&&input.ToRest<=5&&stableSeconds<.15;
            if(previous>0&&!Damped&&input.Rise<8){
                double step=Math.Min(.10,input.Interval*.45);
                if(previous>=.85){
                    FastReturn=input.Release&&previous==.95&&step<.05;
                    step=FastReturn||step>=.05?.05:0;
                }
                request=Math.Min(1,Math.Round(previous+step,6));
            }
            Mode=request>=1&&cap>=1?DemandMode.Continuous:DemandMode.Recover;
            if(Mode==DemandMode.Continuous)settling=0;
        }
        Duty=Math.Min(request,cap);
    }
}
