using System.Diagnostics;

namespace ByteBridge;

// All workloads return to the thermal controller after one bounded unit of work.
public sealed partial class Engine(Report report, Action<Sample> notify, Action checkPower,GpuThermals? gpuLimits=null) {
    readonly Stopwatch clock = new();
    readonly double offset=report.Resume?.Seconds??0;
    // Only DX occupies the original signed render window. GL owns a separate
    // monotonic clock and cannot earn DX, VRAM or benchmark time.
    double graphicsSeconds;
    double Active=>offset+clock.Elapsed.TotalSeconds+graphicsSeconds;
    Action<double>? dualPass;
    readonly RenderControl? control=report.Plan.Kind=="gpu"&&!report.Plan.DxProbe?new(report.Plan.SelectedMode):null;
    bool canOverlap, powerLimited, canDrawLoad;
    double renderDuty;
    RamRun? ramSession;
    Func<(long physical,long commit)>? ramAvailability;
    double Deadline=>report.Plan.Seconds+GpuTiming.Warmup(report);
    IRenderGovernor? governor;
    // Installed only while the short beta session has an independent pump.
    Action<Sample,double>? publishGrant;
    static bool Graphics(string phase)=>phase is "render" or "gpuWarmup";
    public void Run(Func<Sample> read, double limit, Func<double,string> stage, Func<double,double?> step, bool gentle=false,bool continuous=false) {
        if(report.Plan.LocalGpu!=null){RunLocal(read,stage,step);return;}
        bool saturation=continuous&&report.Results.GetValueOrDefault("dxFlow99")==1;
        if(gpuLimits?.RestC!=null&&!saturation)throw new Stop("Неподходящий режим диагностики GPU.",protection:true);
        if(continuous)governor=publishGrant!=null?new FixedQueueDispatch(report.Plan.SelectedMode):saturation&&report.Plan.DxOnly?new FlightGovernor(report.Plan.SelectedMode):new ContinuousGovernor(report.Plan.SelectedMode,saturation);
        void CheckDimm(Sample value) {
            if(report.Plan.Kind=="ram"&&value.MemoryC is double dimm) {
                if(!double.IsFinite(dimm)||dimm<5) throw new Stop("Нет достоверной температуры модуля ОЗУ.",protection:true);
                if(dimm>=65) throw new Stop("Температура модуля ОЗУ достигла 65 °C.",protection:true);
            }
        }
        if(gpuLimits!=null)limit=Math.Min(gpuLimits.Core,limit);
        report.Results["stopC"]=limit;
        var last=read() with {Phase="idle",Sec=offset};
        var pulse=control!=null && gpuLimits!=null && report.Plan.SelectedMode==2 &&
            report.Results.ContainsKey("dxPulseCount") ? new GpuPulse(last.Temp):null;
        double previousPulses=report.Results.GetValueOrDefault("dxPulseCount");
        var pacing=new RenderPacing();
        double paceSeconds=report.Results.GetValueOrDefault("dxPacingSec");
        // Dual GPU jobs return to the watchdog after each bounded work unit.
        // They do not accumulate a duty timer in any OpenCL phase.
        bool cycle=gpuLimits?.MonitoredCycle==true&&!gentle&&!continuous;
        var computeWatch=cycle?new GpuSensorWindow():null;
        double nextWatch=0;
        bool DirectDispatch(string phase)=>report.Plan.Kind=="gpu" && !gentle &&
            !report.Plan.Combined && !report.Plan.DxProbe &&
            (phase is "vram" or "warmVram" || cycle&&phase is "stress" or "bench");
        bool pacedCpu=report.Plan.Kind=="cpu"&&!report.Plan.Combined&&!report.Plan.Scenario;
        var adaptive=report.Plan.Kind=="cpu" || control!=null&&!cycle ? new AdaptiveDuty(control!=null,pacedCpu):null;
        if(control!=null && report.Plan.SelectedMode==3)report.Results["dxAdaptive"]=1;
        report.ObserveGpuSignals(last);
        report.Samples.Add(last); notify(last); checkPower();
        CheckDimm(last);
        if(saturation&&publishGrant!=null&&gpuLimits is {Continuing:true}){
            Guard.Check(last,limit);
            gpuLimits.CheckMonitorStart(last,report.Plan.SelectedMode);
        }else if(saturation&&publishGrant!=null&&gpuLimits is {FromCompute:true}){
            gpuLimits.CheckDirectXStart(last);
        }else if(cycle){
            // Cold preflight preceded the GPU allocation probe.
            gpuLimits!.Check(last);
            RenderControl.CheckSensors(report.Plan.SelectedMode,last);
        }else{
            if(!gentle || last.Temp.HasValue) Guard.Check(last,limit,true);
            if(control!=null)RenderControl.CheckStart(report.Plan.SelectedMode,last,limit,gpuLimits);
        }
        bool hasCore=last.Temp.HasValue, hasHot=last.Hotspot.HasValue, hasMem=last.MemoryC.HasValue;
        // The signed report and website expect the original sample cadence.
        // Interleave safety reads during bounded OpenCL work, without
        // counting them again as ordinary graph samples or extending a phase.
        void CheckCompute(Sample s,double at){
            gpuLimits!.Check(s);
            if((hasHot&&s.Hotspot==null)||(hasMem&&s.MemoryC==null))
                throw new Stop("Потерян дополнительный термодатчик.",protection:true);
            hasHot|=s.Hotspot.HasValue;
            hasMem|=s.MemoryC.HasValue;
            computeWatch!.Validate(at,Active,Deadline);
            nextWatch=at+GpuSensorWindow.MaxAge*.75;
            if(s.Temp is double peak)
                report.Results["computePeakC"]=Math.Max(report.Results.GetValueOrDefault("computePeakC"),peak);
        }
        double next=offset, activity=report.Results.GetValueOrDefault("activeSec"), tm=offset, sampleAt=offset, waitCredit=0;
        double? rate=null;
        string? measuredPhase=null;
        var durations=new Dictionary<string,double>();
        double requestedSeconds=0;
        double coolingSeconds=report.Results.GetValueOrDefault("dxCoolingSec");
        double dutySamples=report.Results.GetValueOrDefault("dxDutySamples");
        double dutySum=dutySamples*report.Results.GetValueOrDefault("dxDutyAvg");
        void Count(string key,bool observed){
            if(observed)report.Results[key]=report.Results.GetValueOrDefault(key)+1;
        }
        foreach(var phase in new[]{"vram","stress","render","warmVram","bench","ramp","fill","verify"})
            durations[phase]=report.Results.GetValueOrDefault(phase+"Sec");
        string? durationKey=null,lastPhase=null;
        void Account(string phase,double begin) {
            // Include cooling pauses in each phase but exclude sensor reads.
            if(phase!=lastPhase) { lastPhase=phase;durationKey=phase+"Sec"; }
            var end=Active;
            durations[phase]=durations.GetValueOrDefault(phase)+(end-begin);
            // Time the governor state that applied during this work/sleep
            // slice. Sensor polling and other phases are outside the timer.
            if(phase=="render"&&control!=null&&publishGrant==null) {
                if(governor?.Cooling??(control.Cooling||adaptive?.Cooling==true))coolingSeconds+=end-begin;
                report.Results["dxCoolingSec"]=Math.Floor(coolingSeconds*100)/100;
                if(report.Plan.DxOnly&&last.GpuCooling&&last.Dispatch is {} dispatch){
                    var key=dispatch.Reason switch{"channels"=>"dxChannelHoldSec","spike"=>"dxSpikeHoldSec",_=>"dxOtherHoldSec"};
                    report.Results[key]=report.Results.GetValueOrDefault(key)+end-begin;
                }
                if(saturation&&renderDuty>=1){
                    double first=(report.Plan.DxOnly?0:report.Plan.Seconds*.3)+GpuTiming.Warmup(report);
                    requestedSeconds+=Math.Max(0,Math.Min(end,first+report.Plan.Seconds*(report.Plan.DxOnly?1:.5))-Math.Max(first,begin));
                    report.Results["dx99RequestedSec"]=Math.Floor(requestedSeconds*100)/100;
                }
            }
            report.Elapsed=Math.Round(end,3);
            if(phase!="gpuWarmup")report.Results[durationKey!]=Math.Round(durations[phase],6);
        }
        bool renderClosed=false;
        bool NeedsFinalRead(string? phase)=>!renderClosed&&phase=="warmVram"&&
            last.Phase=="render"&&report.Results.ContainsKey("dxWarmupSec");
        clock.Restart();
        while(true) {
            double sec=Active;
            if(dualPass!=null&&sec>=report.Plan.Seconds*.3){
                clock.Stop();
                var start=Math.Round(Active,3);
                dualPass(start);
                dualPass=null;
                graphicsSeconds=report.Results["renderSec"]+GpuTiming.Warmup(report);
                activity+=report.Results["dxActiveSec"];
                last=report.GlSamples?.LastOrDefault()??report.Samples[^1];
                if(cycle)computeWatch=new GpuSensorWindow();
                report.Elapsed=tm=sampleAt=Active;
                next=waitCredit=0;
                rate=null;
                measuredPhase=null;
                renderClosed=true;
                clock.Start();
                continue;
            }
            string? graphicsPhase=continuous?stage(sec):null;
            if(cycle&&sec<next&&sec<Deadline&&sec>=nextWatch){
                checkPower();
                double at=Active;
                var observation=read();
                at+=observation.GpuRetryOffset;
                observation=observation with{Sec=Math.Round(at,3),Phase=stage(sec)};
                report.ObserveGpuSignals(observation);
                try{CheckCompute(observation,at);}
                catch(Stop){
                    report.Elapsed=Math.Round(Active,3);
                    report.Samples.Add(observation);
                    notify(observation);
                    throw;
                }
                continue;
            }
            // Capture a real final reading when crossing the precise
            // render deadline. Evidence clips this interval at the edge.
            bool finalRender=NeedsFinalRead(graphicsPhase);
            if(sec>=next || sec>=Deadline || ramSession?.AutoDone==true || finalRender ||
                (graphicsPhase!=null && (Graphics(graphicsPhase)||saturation&&Graphics(last.Phase)) && last.Phase!=graphicsPhase)) {
                checkPower();
                var phase=finalRender?"render":graphicsPhase??stage(sec);
                sampleAt=cycle||continuous&&Graphics(phase)?Active:sec;
                double previousPower=report.Results.GetValueOrDefault("powerFlags");
                var reading=read();
                sampleAt+=reading.GpuRetryOffset;
                bool timedRender=continuous&&phase=="render"&&report.Results.ContainsKey("dxWarmupSec");
                // Anchor the timed window to the first real sensor poll,
                // after power checks. Never move it for a resumed render.
                if(timedRender&&last.Phase=="gpuWarmup")
                    report.Results["dxWarmupSec"]=GpuTiming.MeasurementOffset(sampleAt-(report.Plan.DxOnly?0:report.Plan.Seconds*.3));
                double readingTime=timedRender?GpuTiming.RenderStamp(report,sampleAt):Math.Round(sampleAt,3);
                var current=reading with {Sec=readingTime, Phase=phase, Rate=phase==measuredPhase?rate:null};
                report.ObserveGpuSignals(current,last);
                if(saturation){
                    bool resting=gpuLimits!.Resting;
                    try{
                        gpuLimits.Check(current);
                        bool checking=gpuLimits.VerifyingRise,disputed=gpuLimits.Reconciling;
                        if(report.Plan.DxOnly&&current.Temp is double coreNow&&last.Temp is double coreBefore&&coreNow-coreBefore>=12){
                            var metrics=report.Results;
                            metrics["dxJumpMaxC"]=Math.Max(metrics.GetValueOrDefault("dxJumpMaxC"),coreNow-coreBefore);
                            metrics["dxJumpLastIntervalSec"]=current.Sec-last.Sec;
                            metrics["dxJumpPriorDuty"]=last.Dispatch?.Duty??0;
                            if(gpuLimits.CoreReadings is {Channels:>=2,Spread:<=1})Count("dxJumpAgree",true);
                        }
                        gpuLimits.ObserveRest(current,last);
                        if(publishGrant!=null)gpuLimits.CheckRise(last,current);
                        Count("dxChannelChecks",gpuLimits.Reconciling&&!disputed);
                        Count("dxChannelRecoveries",!gpuLimits.Reconciling&&disputed);
                        Count("dxFastRecoveries",gpuLimits.ChannelRecovered);
                        Count("dxFastChecks",gpuLimits.FastCheck&&!disputed);
                        if(publishGrant!=null){
                            Count("dxRestartChecks",gpuLimits.VerifyingRestart&&!checking);
                            report.Results["dxCheckingRestart"]=gpuLimits.VerifyingRestart?1:0;
                        }
                        if(report.Plan.DxOnly)report.Results["dxValidating"]=gpuLimits.FastCheck?1:0;
                        report.Results["gpuReconciling"]=gpuLimits.Reconciling?1:0;
                        if(gpuLimits.VerifyingRise&&!checking)Count("dxSpikeChecks",true);
                        if(!gpuLimits.VerifyingRise&&checking)Count("dxSpikeRecoveries",true);
                        report.Results["gpuVerifyingRise"]=gpuLimits.VerifyingRise?1:0;
                    }catch(Stop){
                        // Preserve the actual trip reading, never count it as work.
                        current=current with{GpuCooling=true};
                        report.Samples.Add(current);
                        notify(current);
                        throw;
                    }
                    if(gpuLimits.Resting){
                        current=current with{GpuCooling=true};
                        Count("dxRestEvents",!resting);
                    }
                    report.Results["gpuResting"]=gpuLimits.Resting?1:0;
                    if(gpuLimits.RestC is int restAt){
                        report.Results["gpuRestC"]=restAt;
                        if(Graphics(phase)){
                            report.Results["dxRestC"]=restAt;
                            report.Results["dxTrackedCore"]=gpuLimits.Tracked?1:0;
                        }
                    }
                }
                if(finalRender)renderClosed=true;
                var stamp=Active;
                powerLimited=report.Results.GetValueOrDefault("powerFlags")>previousPower;
                if(stamp-tm>3) throw new Stop("Измерение заняло слишком много времени. Проверка прервана.",protection:true);
                tm=stamp; report.Elapsed=Math.Round(stamp,3);
                report.Samples.Add(current);if(publishGrant==null)notify(current);
                CheckDimm(current);
                if(cycle)CheckCompute(current,sampleAt);
                else if(gpuLimits!=null) {
                    gpuLimits.Check(current);
                    if(publishGrant==null)gpuLimits.CheckRise(last,current);
                }
                if(!gentle || hasCore || current.Temp.HasValue) Guard.Check(current,limit);
                if((hasHot&&current.Hotspot==null)||(hasMem&&current.MemoryC==null)) throw new Stop("Потерян дополнительный термодатчик.",protection:true);
                if(control==null&&current.Temp.HasValue && last.Temp.HasValue && current.Temp-last.Temp>15 && current.Temp>limit-10)
                    throw new Stop("Быстрый рост температуры у порога остановки.",protection:true);
                if(adaptive!=null && !(continuous&&Graphics(phase))) {
                    var margin=gpuLimits?.Margin(current)??Math.Min(limit-current.Temp!.Value,
                        Math.Min(92-(current.Hotspot??0),88-(current.MemoryC??0)));
                    adaptive.Observe(sec-offset,margin,phase=="render",warmMemory:phase=="warmVram");
                    // Keep the temperature history for subsequent compute and
                    // benchmark work. It does not gate memory dispatch.
                    report.Results["thermalBackoff"]=adaptive.Cooling?1:0;
                }
                if(DirectDispatch(phase)){
                    waitCredit=0;
                    report.Results["thermalBackoff"]=0;
                    if(phase=="warmVram")report.Results.TryAdd("warmVramWaitSec",0);
                }
                if(continuous&&Graphics(phase)){
                    // GPU driver flags are historical observations, never a
                    // latched command to reduce output after a single event.
                    bool limited=current.GpuCooling;
                    governor!.Observe(current,gpuLimits!,limited);
                    if(saturation){
                        string reason=gpuLimits!.Reconciling?"channels":gpuLimits.VerifyingRise?"spike":
                            current.GpuCooling?"cooldown":governor.Gap?"gap":governor.ClockDrop?"clock":
                            governor is FixedQueueDispatch stream?stream.Reason:
                            governor.PredictedHeat?"forecast":governor.RiseCut?"rise":
                            governor.Watching?"watch":governor.Ripple?"ripple":governor.Holding?"hold":governor.Recovering?"recovery":
                            gpuLimits.Margin(current)<=12?"reserve":governor.Duty>=1?"full":"ramp";
                        current=current with{Dispatch=new(current.GpuCooling?0:Math.Round(governor.Duty,4),
                            !current.GpuCooling&&governor.Overlap,reason)};
                        report.Samples[^1]=current;
                        report.Results["dxRecovering"]=governor.Recovering?1:0;
                        report.Results["dxDutyNow"]=current.GpuCooling?0:governor.Duty;
                        report.Results["dxOverlapNow"]=!current.GpuCooling&&governor.Overlap?1:0;
                    }
                    report.Results["thermalBackoff"]=governor.Cooling?1:0;
                    if(phase=="render"){
                        // Diagnostic only. Neither queue occupancy nor the
                        // requested budget may satisfy GpuLoadEvidence.
                        if(saturation){
                            Count("dxRisingSamples",governor.PredictedHeat);
                            Count("dxTrackedSamples",gpuLimits!.Tracked);
                        }
                        Count("dxWatchSamples",governor.Watching);
                        Count("dxCoolingSamples",governor.Cooling);
                        Count("dxRiseCuts",governor.RiseCut);
                        Count("dxHeatHolds",governor.Holding);
                        Count("dxReserveSamples",gpuLimits!.Margin(current)<=10);
                        Count("dxLimitedSamples",limited);
                        if(saturation)Count("dxClockDropSamples",governor.ClockDrop);
                        Count("dxSensorGapSamples",governor.Gap&&last.Phase=="render");
                        if(current.Load is >=0 and <=100)
                            report.Results["dxLoadPeak"]=Math.Max(current.Load.Value,report.Results.GetValueOrDefault("dxLoadPeak"));
                        dutySum+=current.GpuCooling?0:governor.Duty;
                        report.Results["dxDutySamples"]=++dutySamples;
                        report.Results["dxDutyAvg"]=Math.Round(dutySum/dutySamples,6);
                        report.Results["dxCooling"]=governor.Cooling?1:0;
                        if(pulse!=null){
                            pulse.Observe(current,gpuLimits!,governor.Duty,governor.Cooling||governor.Ripple||limited);
                            report.Results["dxPulseCount"]=previousPulses+pulse.Count;
                        }
                    }
                }else if(control!=null && phase=="render"){
                    control.Observe(current,limit,gpuLimits);
                    pacing.Observe(control.CanCreditSleep && !adaptive!.Cooling && !powerLimited &&
                        report.Results.GetValueOrDefault("thermalFlags")==0 &&
                        report.Results.GetValueOrDefault("slowdownFlags")==0);
                    if(adaptive!.Watching)
                        report.Results["dxWatchSamples"]=report.Results.GetValueOrDefault("dxWatchSamples")+1;
                    if(pulse!=null){
                        pulse.Observe(current,gpuLimits!,control.Duty,control.PulseBlocked(sec)||
                            adaptive!.Cooling||powerLimited);
                        report.Results["dxPulseCount"]=previousPulses+pulse.Count;
                    }
                    report.Results["dxCooling"]=control.Cooling||adaptive?.Cooling==true?1:0;
                    if(control.Cooling||adaptive?.Cooling==true)report.Results["dxCoolingSamples"]=report.Results.GetValueOrDefault("dxCoolingSamples")+1;
                }
                hasCore|=current.Temp.HasValue;hasHot|=current.Hotspot.HasValue;hasMem|=current.MemoryC.HasValue;
                if(publishGrant==null)report.Results["activeSec"]=Math.Round(activity,3);
                if(publishGrant!=null){
                    publishGrant(current,sampleAt);
                    // The permit check may have marked this poll as a telemetry gap.
                    notify(report.Samples[^1]);
                }
                if(report.Plan.Kind!="ram")report.Checkpoint?.Invoke(stamp,null);
                bool quickPoll=saturation&&Graphics(phase)&&(gpuLimits!.FastCheck||gpuLimits.QuickRiseCheck);
                bool earlyPoll=saturation&&Graphics(phase)&&(governor!.Recheck||gpuLimits!.VerifyingRise||gpuLimits.Reconciling);
                // Do not triple the sampling interval at the very moment
                // the scheduler first grants full dispatch.
                bool rapid=saturation&&gpuLimits!.ShortFlight&&Graphics(phase)&&!governor!.Ready;
                next=publishGrant!=null ? sampleAt+GpuSensorWindow.PollPeriod
                     : stamp+(quickPoll ? .09 : rapid ? .18 : earlyPoll ? .25 : .75);
                last=current;
                if(stamp>=Deadline||ramSession?.AutoDone==true){
                    if(publishGrant!=null&&sampleAt<Deadline)continue;
                    break;
                }
            }
            // The independent pump owns all work for the two-minute
            // diagnostic. No adaptive duty, pacing or sleep budget here.
            if(publishGrant!=null){
                var beginPoll=Active;
                measuredPhase=stage(beginPoll);
                if(last.Phase!=measuredPhase)continue;
                if(measuredPhase=="render")report.Results["dxMaxDuty"]=1;
                try{rate=step(beginPoll);}
                finally{Account(measuredPhase,beginPoll);}
                continue;
            }
            // Retention must not touch the buffer or earn work credit. Keep
            // sampling and respect the original monotonic deadline throughout.
            if(ramSession?.Holding==true){
                waitCredit=0;
                rate=null;
                var free=ramAvailability!();
                if(ramSession.PollHold(Active,free.physical,free.commit)){
                    Thread.Sleep(40);
                    continue;
                }
            }
            // Slow batches can require several seconds of cooling. Wait in
            // short slices so temperature, power and memory are still polled.
            // Amortise OS scheduler ticks across small verified CPU batches.
            // Never borrow idle time across a hot sample or phase change.
            bool pacedRam=report.Plan.Kind=="ram"&&!gentle;
            bool stableCpu=(pacedCpu&&adaptive?.Cooling==false ||
                pacedRam&&(last.MemoryC is null or <=50)&&report.Results.GetValueOrDefault("thermalFlags")==0) &&
                last.Temp is double cpuC&&limit-cpuC>=18&&!powerLimited&&sec-sampleAt<1.5;
            if((pacedCpu||pacedRam)&&!stableCpu)waitCredit=Math.Max(0,waitCredit);
            if(waitCredit>=(stableCpu?.010:.001) || (gentle&&waitCredit>0)) {
                double start=Active;
                var span=Math.Min(waitCredit,Math.Min(.2,Math.Min(next,Deadline)-start));
                if(span>0) Thread.Sleep(Math.Max(1,(int)(span*1000)));
                // Windows may round a short sleep up by one timer tick.
                // Count this idle time once, never bank long scheduler stalls.
                bool credit=stableCpu||measuredPhase=="render"&&control?.CanCreditSleep==true;
                // Carry timer overshoot across short OpenCL dispatches too.
                if(control!=null && measuredPhase is ("vram" or "warmVram" or "stress" or "bench")
                    && adaptive?.Cooling==false && gpuLimits?.Margin(last)>12)credit=true;
                waitCredit=Math.Max(credit?-.016:0,waitCredit-(Active-start));
                if(span>0 && measuredPhase=="warmVram")
                    report.Results["warmVramWaitSec"]=report.Results.GetValueOrDefault("warmVramWaitSec")+Active-start;
                if(measuredPhase=="render")report.Results["dxSleepSec"]=Math.Round(
                    report.Results.GetValueOrDefault("dxSleepSec")+Active-start,3);
                Account(report.Plan.Kind=="ram"?measuredPhase!:stage(start),start);
                continue;
            }
            double duty=cycle?1:gentle?.06:Guard.Duty(sec-offset,last.Temp!.Value,limit);
            if(!cycle&&!gentle && report.Plan.Kind=="gpu") {
                if(last.Hotspot is double hot) duty=Math.Min(duty,Guard.Duty(sec-offset,hot,gpuLimits?.Hotspot??92));
                if(last.MemoryC is double memory) duty=Math.Min(duty,Guard.Duty(sec-offset,memory,gpuLimits?.Memory??88));
            }
            if(report.Plan.Kind=="ram"&&last.MemoryC is double dimm)
                duty=Math.Min(duty,Guard.Duty(sec-offset,dimm,65));
            var begin=Active;
            if(computeWatch!=null&&begin>=computeWatch.SubmitUntil)continue;
            graphicsSubmitUntil=computeWatch?.SubmitUntil??sampleAt+GpuSensorWindow.MaxAge;
            if(begin-sampleAt>2.5) throw new Stop("Нет свежей температуры.",protection:true);
            var upcoming=stage(begin);
            // A sensor read or checkpoint can itself cross the right
            // edge. Sample before draining or dispatching hot VRAM work.
            if(dualPass!=null&&begin>=report.Plan.Seconds*.3)continue;
            if(continuous&&(NeedsFinalRead(upcoming)||(Graphics(upcoming)||saturation&&Graphics(last.Phase))&&last.Phase!=upcoming))continue;
            if(upcoming!=measuredPhase && waitCredit<0)waitCredit=0;
            measuredPhase=upcoming;
            if(measuredPhase=="render"&&control!=null) duty=duty<.78?Math.Min(duty,control.Duty):control.Duty;
            if(pulse!=null && measuredPhase=="render" && !control!.PulseBlocked(begin) && begin-sampleAt<1.5)
                duty=Math.Max(duty,pulse.Budget(begin));
            if(!cycle&&gpuLimits!=null) {
                double margin=gpuLimits.Margin(last);
                duty=Math.Min(duty,GpuThermals.DutyCeiling(margin,measuredPhase=="render"));
                if(margin<=12 && (measuredPhase!="render"||control?.CanCreditSleep!=true))waitCredit=Math.Max(0,waitCredit);
            }
            if(adaptive!=null) {
                if(report.Plan.Kind=="cpu")duty=adaptive.Budget;
                else duty=Math.Min(duty,adaptive.Budget);
            }
            if((report.Plan.CpuWork=="variable"&&CpuLoad.Low(begin))||
               (report.Results.ContainsKey("cpuEngine")&&CpuSupplement.Low(begin,report.Plan.Seconds))){
                duty=Math.Min(duty,.24);
                waitCredit=Math.Max(0,waitCredit);
            }
            if(!stableCpu && waitCredit<0 && (measuredPhase=="render"
                ? control?.CanCreditSleep!=true || duty<control.Duty
                : control==null || adaptive?.Cooling!=false || !(gpuLimits?.Margin(last)>12)))waitCredit=0;
            try {
                // At most one extra pair, and only on a fresh, stable reading.
                canOverlap=measuredPhase=="render" && control!=null && gpuLimits!=null
                    && control.CanOverlap(begin,duty,gpuLimits.Margin(last))
                    && adaptive?.Cooling==false && begin-sampleAt<1.5
                    && report.Results.GetValueOrDefault("thermalFlags")==0
                    && last.Load is >=0 and <=100 && !powerLimited
                    && report.Results.GetValueOrDefault("slowdownFlags")==0;
                bool streaming=continuous&&Graphics(measuredPhase);
                if(!streaming&&measuredPhase=="render"&&report.Plan.LocalGpu is "dx" or "gl"){
                    renderDuty=last.GpuCooling?0:duty;
                    canDrawLoad=false;
                }
                if(streaming){
                    // Charge the actual in-flight interval inside the pump,
                    // never a single tiny poll as if it were the whole job.
                    if(begin-sampleAt>=GpuSensorWindow.Timeout)throw new Stop(GpuSensorWindow.TimeoutMessage,protection:true);
                    duty=governor!.Duty;
                    if(measuredPhase=="render"&&pulse!=null&&!governor.Cooling&&!governor.Ripple)
                        duty=Math.Max(duty,pulse.Budget(begin));
                    renderDuty=last.GpuCooling?0:gpuLimits!.FullQueueActive?duty:Math.Min(duty,GpuThermals.DutyCeiling(gpuLimits.Margin(last),true));
                    canOverlap=renderDuty>0&&governor.Overlap;
                    canDrawLoad=renderDuty>0&&governor.Extra;
                }
                if(measuredPhase=="render" && control!=null)
                    report.Results["dxMaxDuty"]=Math.Max(report.Results.GetValueOrDefault("dxMaxDuty"),Math.Round(duty,4));
                double beforeSleep=streaming?report.Results.GetValueOrDefault("dxSleepSec"):0;
                rate=step(begin);
                double cost=Active-begin;
                if(streaming){
                    if(publishGrant==null)activity+=Math.Max(0,cost-(report.Results.GetValueOrDefault("dxSleepSec")-beforeSleep));
                    continue;
                }
                activity+=cost;
                if(DirectDispatch(measuredPhase)){waitCredit=0;continue;}
                // CPU verification may overlap GPU work; never subtract it from the duty budget.
                waitCredit+=Math.Max(gentle?.020:0,(stableCpu?cost:Math.Max(cost,.0001))*(1/duty-1));
                if(measuredPhase=="render" && control!=null) {
                    if(canOverlap&&!pacing.Queued) {
                        report.Results.TryAdd("dxFirstOverlapSec",Math.Round(begin,3));
                        report.Results["dxQueueStarts"]=report.Results.GetValueOrDefault("dxQueueStarts")+1;
                    }
                    double extra=pacing.ExtraDelay(cost,duty,canOverlap);
                    waitCredit+=extra;
                    paceSeconds+=extra;
                    report.Results["dxPacingSec"]=Math.Round(paceSeconds,3);
                }
            } finally {
                Account(measuredPhase,begin);
            }
        }
        if(publishGrant==null)report.Results["activeSec"]=Math.Round(activity,3);
    }
    public void Gpu(OpenCl gpu,Func<Sample> read,double limit,Func<int,double> render,Action<int>? setDraws=null,
            Action<bool>? pipeline=null,Func<bool>? drain=null,Func<uint,double>? benchmark=null,
            Func<double,bool,int,bool,bool,RenderTick>? pump=null,Func<double,bool,bool,bool,bool>? warmup=null,Action<double>? dual=null,
            GraphicsChecks? extra=null) {
        // Preserve the methodology of a pre-upgrade checkpoint that already
        // has verified frames. Probes and paired cooling checks never use this path.
        bool continuous=dual==null&&pump!=null && gpuLimits!=null && report.Plan.SelectedMode>1 &&
            !report.Plan.Combined&&!report.Plan.DxProbe &&
            (report.Results.GetValueOrDefault("dxFrames")==0||report.Results.GetValueOrDefault("dxContinuous")==1);
        if(continuous)report.Results["dxContinuous"]=1;
        if(benchmark!=null)report.Results["gpuProof"]=1;
        bool memoryOnly=report.Plan.LocalGpu=="vram";
        var scene=new GraphicsBenchmark(report);
        report.Results["vramBufferMiB"]=gpu.MiB;
        report.Results["vramPatterns"]=OpenCl.MemoryPatterns;
        report.Results["vramSegments"]=gpu.Segments;
        var schedule=memoryOnly?(Vram:report.Plan.Seconds,Compute:0,Render:0,Warm:0,Bench:0)
            :RenderControl.Schedule(report.Plan.Seconds);
        double baseStart=schedule.Vram+schedule.Compute;
        bool timed=continuous && warmup!=null && (offset<baseStart||report.Results.ContainsKey("dxWarmupSec"));
        bool warming=timed && !report.Results.ContainsKey("dxWarmupReady");
        if(timed)report.Results.TryAdd("dxWarmupSec",0);
        bool drained=!warming,drainingWarmup=false;
        double? renderStart=offset>=baseStart&&!warming?
            (timed?baseStart+GpuTiming.Warmup(report):offset-report.Results.GetValueOrDefault("renderWallSec")):null,renderEnd=null;
        double time=0,renderTime=report.Results.GetValueOrDefault("dxActiveSec");
        if(dual!=null)dualPass=start=>{
            dual(start);
            renderStart=start+GpuTiming.Warmup(report);
            renderTime=report.Results["dxActiveSec"];
            renderEnd=renderStart+report.Results["renderSec"];
        };
        if(report.Resume!=null&&report.Resume.Values.GetValueOrDefault("vramBufferMiB")!=gpu.MiB)
            throw new Stop("Параметры задания не совпали. Изменился объём буфера VRAM.");
        string Phase(double t) {
            if(memoryOnly)return "vram";
            scene.Observe(t);
            if(t<schedule.Vram)return "vram";
            if(t<baseStart||dualPass!=null)return "stress";
            if(dual!=null)return t<Deadline-schedule.Bench?"warmVram":"bench";
            if(warming){
                double elapsed=t-baseStart;
                report.Results["dxWarmupSec"]=Math.Min(GpuTiming.MaxWarmupSec,Math.Round(elapsed,2));
                // A late calibration draw must never become measured
                // work. The 60 s extension stays capped even in this case.
                if(!drained)return "gpuWarmup";
                warming=false;
                report.Results["dxWarmupSec"]=GpuTiming.MeasurementOffset(elapsed);
                report.Results["dxWarmupReady"]=governor!.Ready?1:0;
                // Include previous warm-up observations after a restart. No
                // warm-up utilization or frames contribute to stress evidence.
                var readings=report.Samples.Where(s=>s.Phase=="gpuWarmup"&&s.Load is >=0 and <=100).ToArray();
                if(readings.Length>0){
                    report.Results["dxCalLoad"]=Math.Round(readings.Average(s=>s.Load!.Value),2);
                    report.Results["dxCalReady"]=governor.Ready?1:0;
                }
            }
            if(timed)renderStart=baseStart+GpuTiming.Warmup(report);
            else renderStart??=t;
            if(renderEnd==null)report.Results["renderWallSec"]=Math.Max(0,t-renderStart.Value);
            if(t-renderStart.Value<schedule.Render)return "render";
            // Include sensor polling and cooling in elapsed stage time.
            // dxActiveSec separately records render and comparison work.
            if(renderEnd==null){
                renderEnd=t;
                report.Results["renderSec"]=Math.Round(t-renderStart.Value,6);
                report.Results["dxCooling"]=0;
            }
            return t<Deadline-schedule.Bench?"warmVram":"bench";
        }
        int batches=1; bool preflight=true;
        long runs=report.Passes, dispatches=0, integers=(long)report.Results.GetValueOrDefault("integerRuns");
        if(report.Resume!=null)gpu.ResumeRounds(report.Resume.Values);
        uint? warmStart=null;
        void Verify(string field,uint errors,string label) {
            report.Results[field]=report.Results.GetValueOrDefault(field)+errors;
            report.AssertCorrect(errors,label+" · ");
        }
        void Memory(string? phase) {
            bool checking=gpu.Verifying;
            uint errors=gpu.MemoryStep();
            report.Results["vramAddressRounds"]=gpu.AddressRounds;
            report.Results["vramWalkingRounds"]=gpu.WalkingRounds;
            if(checking||errors!=0) {
                report.Results["vramHostWords"]=gpu.HostWords;
                report.Results["vramHostCoverageKiB"]=gpu.HostCoverageKiB;
                report.Results["vramRetentionRounds"]=gpu.RetentionRounds;
                if(errors!=0) report.Field("VRAM · место расхождения",gpu.MemoryFailure);
                string split=phase=="warmVram"?"vramWarmErrors":"vramInitialErrors";
                report.Results[split]=report.Results.GetValueOrDefault(split)+errors;
                Verify("vramErrors",errors,"VRAM");
            }
            report.Results["vramRounds"]=gpu.Rounds;
            if(phase=="vram")report.Results["vramInitialRounds"]=gpu.Rounds;
            if(phase=="warmVram")report.Results["vramWarmRounds"]=gpu.Rounds-warmStart!.Value;
        }
        void Sweep(string phase) {
            long start=Stopwatch.GetTimestamp();
            for(int i=0;i<16;i++) {
                Memory(phase);
                if(Stopwatch.GetElapsedTime(start).TotalMilliseconds>=12 ||
                    gpuLimits==null || (!memoryOnly&&gpuLimits.Margin(report.Samples[^1])<=12) ||
                    (memoryOnly&&Active>=localSubmitUntil) ||
                    (memoryOnly?Active>=Deadline:phase=="vram"?Active>=schedule.Vram:Active>=Deadline-schedule.Bench))break;
            }
        }
        void CheckRender() {
            // Count only frames for which both renders were read and compared.
            double frames=report.Results.GetValueOrDefault("dxFrames");
            if(renderEnd==null || renderTime<=0 || frames<=0 ||
               !report.Results.ContainsKey("dxErrors") ||
               report.Results.GetValueOrDefault("dxPixels")!=frames*report.Plan.Width*report.Plan.Height)
                throw new Stop("Не удалось проверить достаточно пар кадров Direct3D 11.");
            if(frames<Math.Ceiling(Math.Min(60,report.Plan.Seconds/8d)))report.Results["gpuIncompleteStages"]=1;
        }
        RenderTick Poll(bool draining){
            double before=report.Results.GetValueOrDefault("dxFrames");
            var tick=pump!(draining?0:renderDuty,!draining&&canOverlap,control!.Iterations,draining,!draining&&canDrawLoad);
            var v=report.Results;
            if(v.GetValueOrDefault("dxFrames")!=before+(tick.Verified?1:0))
                throw new Stop("Не удалось проверить достаточно пар кадров Direct3D 11.");
            if(tick.Verified){
                control.PairCompleted(tick.PairSeconds);
                GpuLoadEvidence.RecordPair(report,Active-renderStart!.Value,schedule.Render);
                renderTime=v["dxActiveSec"];
                if(draining&&renderTime>v["renderSec"]){
                    // Final comparison can finish just outside the load window.
                    renderTime=v["renderSec"];
                    v["dxActiveSec"]=renderTime;
                    v["dxFps"]=Math.Round(v["dxFrames"]/renderTime,2);
                }
            }
            return tick;
        }
        Run(read,limit,Phase,t=>{
            string phase=Phase(t);
            if(gpuLimits?.Resting==true&&!Graphics(phase)){
                if(phase=="warmVram"&&warmStart==null)Poll(true);
                Thread.Sleep(10);
                return null;
            }
            if(memoryOnly){Sweep("vram");return null;}
            if(preflight) {
                var diff=gpu.ComputeStep(0,1);
                Verify("gpuPreflightErrors",diff,"Пробная сверка OpenCL");
                preflight=false;
                return null;
            }
            if(phase=="vram"){ Sweep(phase);return null; }
            if(report.Results.GetValueOrDefault("vramInitialRounds")<OpenCl.MemoryPatterns)
                report.Results["gpuIncompleteStages"]=1;
            if(phase=="gpuWarmup"){
                // Stop issuing before the cap so all warm-up events can
                // retire without a blocking read or any FPS/load credit.
                double elapsed=t-baseStart;
                int minimum=report.Results.GetValueOrDefault("dxFlow99")==1?30:12;
                drainingWarmup|=elapsed>=GpuTiming.MaxWarmupSec-1.5 || elapsed>=minimum&&governor!.Ready;
                drained=warmup!(renderDuty,drainingWarmup,canDrawLoad,canOverlap&&gpuLimits?.Tracked==true)&&drainingWarmup;
                return null;
            }
            if(phase=="render") {
                if(integers==0||runs==0) report.Results["gpuIncompleteStages"]=1;
                if(continuous){
                    Poll(false);
                    return report.Results.TryGetValue("sceneFps",out double fps)?fps/2:null;
                }
                var start=Stopwatch.GetTimestamp();
                int iterations=control!.Iterations;
                setDraws?.Invoke(control.DrawBudget(report.Results.GetValueOrDefault("thermalBackoff")==0 &&
                    !powerLimited && !control.PulseBlocked(t)));
                pipeline?.Invoke(canOverlap);
                double pairsPerSecond=render(iterations);
                double pairSeconds=Stopwatch.GetElapsedTime(start).TotalSeconds;
                // In steady overlap, latency spans work for two pairs. Never
                // hide a single slow submission or blocking read from the governor.
                double latency=report.Results.GetValueOrDefault("dxPairLatencySec",pairSeconds);
                control.PairCompleted(Math.Max(pairSeconds,canOverlap?latency/2:latency));
                GpuLoadEvidence.RecordPair(report,t-renderStart!.Value+pairSeconds,schedule.Render);
                report.Results["dxMaxIterations"]=Math.Max(iterations,report.Results.GetValueOrDefault("dxMaxIterations"));
                renderTime+=Stopwatch.GetElapsedTime(start).TotalSeconds;
                report.Results["dxActiveSec"]=Math.Round(renderTime,6);
                return pairsPerSecond;
            }
            if(phase=="warmVram") {
                if(warmStart==null) {
                    var drainAt=Stopwatch.GetTimestamp();
                    if(continuous){
                        if(!Poll(true).Empty)return null;
                    }else if(dual==null&&drain?.Invoke()==true) {
                        GpuLoadEvidence.RecordPair(report,schedule.Render,schedule.Render);
                        renderTime+=Stopwatch.GetElapsedTime(drainAt).TotalSeconds;
                        report.Results["dxActiveSec"]=Math.Round(renderTime,6);
                    }
                    CheckRender();
                    gpu.BeginMemoryCycle();warmStart=gpu.Rounds;
                    return null; // back to the watchdog before any OpenCL work
                }
                // Exclude the renderer drain, sensor holds and OpenCL setup.
                // This is elapsed host time inside completed batches, not GPU busy time.
                long sweepAt=Stopwatch.GetTimestamp();
                Sweep(phase);
                report.Results["warmVramWorkSec"]=report.Results.GetValueOrDefault("warmVramWorkSec")
                    +Stopwatch.GetElapsedTime(sweepAt).TotalSeconds;
                return null;
            }
            if(phase=="bench"&&report.Results.GetValueOrDefault("vramWarmRounds")<OpenCl.MemoryPatterns)
                report.Results["gpuIncompleteStages"]=1;
            // The final window has 15 s of scheduling slack. Keep polling sensors
            // and power on the normal engine clock. Never mix FPS with OpenCL rates.
            if(benchmark!=null && phase=="bench" && t>=Deadline-45) {
                if(scene.Finished)Thread.Sleep(5);
                else scene.Step(t,benchmark,()=>Active);
                return null;
            }
            // These bounded checks share the compute window. No extra time,
            // benchmark credit, OpenCL passes or VRAM coverage for their work.
            if(phase=="stress"&&runs>0&&extra?.Pending==true&&t<baseStart-1&&t<graphicsSubmitUntil){
                extra.Tick(t,()=>Active<graphicsSubmitUntil&&Active<baseStart,false);
                return null;
            }
            // VRAM sweeps run only in their scheduled windows.
            if(runs%64==0){
                Verify("integerErrors",gpu.IntegerStep((uint)runs),"Целочисленная сверка GPU с CPU");
                report.Results["integerRuns"]=++integers;
            }
            if(gpuLimits!=null&&gpuLimits.Margin(report.Samples[^1])<=12)batches=1;
            var st=Stopwatch.GetTimestamp();
            Verify("computeErrors",gpu.ComputeStep((uint)runs++,batches),"Вычисления OpenCL");
            var seconds=Stopwatch.GetElapsedTime(st).TotalSeconds;
            var speed=Math.Round(batches*OpenCl.OpsPerDispatch/Math.Max(.000001,seconds)/1e9,2);
            if(phase=="bench") {time+=seconds; dispatches+=batches;}
            batches=seconds<.002?Math.Min(batches*2,32):seconds>.015?Math.Max(1,batches/2):batches;
            report.Passes=runs;
            return speed;
        },continuous:continuous);
        if(memoryOnly){
            if(gpu.Rounds<OpenCl.MemoryPatterns||!report.Results.ContainsKey("vramErrors"))
                throw new Stop("Не все 12 шаблонов VRAM проверены за выбранное время.");
            return;
        }
        extra?.Finish();
        CheckRender();
        if(report.Results.GetValueOrDefault("vramWarmRounds")<OpenCl.MemoryPatterns||integers==0||dispatches==0||time<=0)
            report.Results["gpuIncompleteStages"]=1;
        if(time<=0)return;
        report.Results["clBenchActiveSec"]=Math.Round(time,6);
        report.Results["checkedGflops"]=Math.Round(dispatches*OpenCl.OpsPerDispatch/time/1e9,2);
    }
    public void Cpu(Func<Sample> read, double limit,Func<(long physical,long commit)>? available=null) {
        if(report.Plan.CpuWork=="cores"){
            if(!report.Plan.Valid())throw new Stop("Проверьте параметры проверки по ядрам.");
            using var cores=new CpuTopology(report);
            if(!cores.Available)cores.Finish(true);
            report.Results["workers"]=1;
            Run(read,limit,t=>t<30?"ramp":"stress",t=>{
                CpuLoad.Margin(report,t);
                if(cores.Step()){
                    report.Results["cpuPeakWorkers"]=1;
                    report.Passes++;
                }else if(!cores.Available)cores.Finish(true);
                return null;
            });
            cores.Finish(true);
            return;
        }
        if(report.Plan.CpuWork is "variable" or "maximum" or "benchmark"){
            var load=new CpuLoad(report);
            Run(read,limit,t=>report.Plan.CpuWork=="benchmark"?"bench":t<30?"ramp":"stress",load.Step);
            load.Finish();
            return;
        }
        if(report.Plan.CpuWork!=null){
            var focused=new FocusedCpu(report,available??throw new Stop("Не видны ресурсы Windows."));
            Run(read,limit,t=>t<30?"ramp":"stress",focused.Step);
            focused.Finish();
            return;
        }
        var cycle=new CpuCycle(report);
        using var extra=CpuSupplement.Enabled(report.Plan)&&available!=null&&
            (report.Resume==null||report.Results.GetValueOrDefault("cpuEngine")==2)?new CpuSupplement(report,available):null;
        Run(read,limit,cycle.Phase,t=>{
            if(extra?.TryStep(t)==true)return null;
            var rate=cycle.Step(t);
            extra?.Record(t);
            return rate;
        });
        cycle.Finish();
        extra?.Finish();
    }
    // Keep the CPU + RAM mixed workload at its original per-thread budget.
    internal static int MixedCpuBuffer(long physical,long commit) {
        GpuMemoryBudget.Check(physical,commit,true);
        long headroom=Math.Min(physical,commit)-GpuMemoryBudget.ReserveMiB;
        // The separate RAM diagnostic has its own measured allocation policy.
        return (int)Math.Clamp(headroom/4/16*16,64,4096);
    }
    public void Ram(Func<Sample> read,Func<(long physical,long commit)> available,bool gentle,long? priorFree=null) {
        using var reserve=new RamReserve();
        if(priorFree is >0)reserve.Sample(priorFree.Value);
        var before=available();
        ramAvailability=available;
        var session=ramSession=new RamRun(report,before.physical,before.commit,gentle,reserve:reserve);
        Run(read,Math.Min(70,Guard.Limit("ram")),_=>session.Phase,t=>{
            var now=available();
            var stamp=Stopwatch.GetTimestamp();
            session.Step(now.physical,now.commit,t);
            return Math.Round(1/Math.Max(.000001,Stopwatch.GetElapsedTime(stamp).TotalSeconds),2);
        },gentle);
        session.Finish();
    }
}
