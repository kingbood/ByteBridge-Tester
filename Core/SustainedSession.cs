using System.Diagnostics;
namespace ByteBridge;

public sealed partial class Engine {
    // One writer per report. Only immutable permits and copies of render
    // counters cross the thread boundary. No graphics context changes owner.
    sealed record Permit(bool Warm,double Duty,bool Overlap,bool Extra,double Expires,double Origin,double? FastUntil);
    public void Sustained(Report frames,Func<Sample> read,
        Func<double,bool,int,bool,bool,RenderTick> pump,
        Func<double,bool,bool,bool,bool> warmup,Action<double>? rechecking=null) {
        if(!report.Plan.FixedFlow||!report.Plan.Valid()||
           report.Resume!=null||gpuLimits is not {ShortFlight:true}||report.Plan.SelectedMode<2||
           report.Results.GetValueOrDefault("dxFlow99")!=1||frames.Plan!=report.Plan||
           ReferenceEquals(report,frames)||frames.Errors!=0||frames.Results.GetValueOrDefault("dxFrames")!=0)
            throw new Stop("Нужен новый замер GPU.");
        gpuLimits.BeginFullQueue();
        var v=report.Results;
        var render=frames.Results;
        v["dxContinuous"]=v["dxIndependentMonitor"]=1;
        v["dxGovernorVersion"]=20;
        bool probe=gpuLimits.Continuing;
        v["dxFixedRampSec"]=probe?0:FixedQueueDispatch.RampSeconds;
        if(probe){
            v["glProbeSec"]=FixedQueueDispatch.ProbeSeconds;
            v["glProbePassed"]=0;
            render["glProbePairs"]=0;
        }
        double? freshSince=null;
        var freshness=new GpuSensorWindow();
        v["dxSensorWaitSec"]=v["dxSensorWaits"]=0;
        v["dxFullQueue"]=1;
        v["dxHotspotGuardC"]=gpuLimits.Hotspot-GpuThermals.Reserve;
        v["dxMemoryGuardC"]=gpuLimits.Memory-GpuThermals.Reserve;
        v["dxUnpacedSec"]=v["dxSafetyLimitedSec"]=v["dxSafetyHeldSec"]=0;
        foreach(var key in new[]{"dxNoWorkSleepSec","dxSleepSec","dxFullSleepSec","dxBudgetSleepSec","dxBudgetOvershootSec",
                "dxProtectSleepSec","dxVerifierSleepSec","dxQueuedPollSec"})render[key]=0;
        v["dxWarmupSec"]=0;
        using var cancel=new CancellationTokenSource();
        Permit? grant=null;
        Dictionary<string,double> copy=new(render);
        int draining=0,drained=0;
        long rendererAlive=Stopwatch.GetTimestamp();
        bool measuring=false;
        double lastSnapshot=-1;
        void Merge(Dictionary<string,double> source){
            foreach(var (key,value) in source)v[key]=value;
        }
        void CheckPump(){
            cancel.Token.ThrowIfCancellationRequested();
            if(Stopwatch.GetElapsedTime(Volatile.Read(ref rendererAlive)).TotalSeconds>1.5)
                throw new Stop("Графический драйвер не отвечает. Нагрузка снята.",protection:true);
        }
        // The monitor is the sole writer. Include polling intervals while the
        // previous permit is actually live, exclude warm-up and expired time.
        double grantedAt=0,previousAt=-1;
        string? holdKey=null;
        bool cooling=false;
        void Revoke(){
            var previous=Interlocked.Exchange(ref grant,null);
            if(previous==null)return;
            double begin=previous.Warm?grantedAt:Math.Max(grantedAt,previous.Origin);
            double seconds=Math.Max(0,Math.Min(Active,previous.FastUntil??previous.Expires)-begin);
            void Count(string key)=>v[key]=v.GetValueOrDefault(key)+seconds;
            if(previous.Warm){
                if(previous.Duty==0)Count("dxWarmupHoldSec");
                else if(previous.Duty==1)Count("dxWarmupFullSec");
                else Count("dxWarmupRampSec");
                return;
            }
            Count(previous.Duty==1?"dxUnpacedSec":previous.Duty==0?"dxSafetyHeldSec":"dxSafetyLimitedSec");
            if(previous.Duty==1)Count("dx99RequestedSec");
            if(cooling)Count("dxCoolingSec");
            if(holdKey!=null)Count(holdKey);
        }
        if(gpuLimits.CoreReadings is {} channels)channels.SuspendSubmissions=Revoke;
        Sample Observe(){
            CheckPump();
            Merge(Volatile.Read(ref copy));
            // Keep the queue fed while a healthy poll is pending. On return
            // revoke the old permission before assessing any new reading.
            var start=Stopwatch.GetTimestamp();
            Sample sample;
            try{sample=read();}
            finally{Revoke();}
            var seconds=Stopwatch.GetElapsedTime(start).TotalSeconds;
            v["dxMonitorMaxMs"]=Math.Max(v.GetValueOrDefault("dxMonitorMaxMs"),seconds*1000);
            if(seconds>=GpuSensorWindow.Timeout)throw new Stop("Слишком долгий опрос датчиков GPU.",protection:true);
            return sample;
        }
        string Stage(double t){
            if(Volatile.Read(ref drained)==0){
                if(probe&&t>=FixedQueueDispatch.ProbeTimeout){
                    if(v.GetValueOrDefault("glProbePairs")<1)
                        throw new Stop("Проверка стабильности OpenGL · за 6 с не удалось сверить первую пару кадров.",protection:true);
                    if(Volatile.Read(ref draining)!=0)
                        throw new Stop("Проверка стабильности OpenGL · очередь сверки не завершилась за 6 с.",protection:true);
                    throw new Stop("Проверка стабильности OpenGL · не получены 3 с непрерывных свежих показаний за 6 с.",protection:true);
                }
                if(t>=GpuTiming.MaxWarmupSec)throw new Stop("Очередь прогрева GPU не завершилась.",protection:true);
                v["dxWarmupSec"]=Math.Round(t,2);
                return "gpuWarmup";
            }
            if(!measuring){
                measuring=true;
                v["dxWarmupSec"]=GpuTiming.MeasurementOffset(t);
                v["dxCalReady"]=v["dxWarmupReady"]=governor!.Ready?1:0;
            }
            v["renderWallSec"]=Math.Max(0,t-GpuTiming.Warmup(report));
            return "render";
        }
        publishGrant=(s,at)=>{
            CheckPump();
            bool warm=s.Phase=="gpuWarmup";
            grantedAt=Active;
            // Keep the 650 ms watchdog running across the API's phase
            // boundary. A change of phase cannot renew a stale permit.
            freshness.Validate(at,grantedAt,warm?GpuTiming.MaxWarmupSec:Deadline);
            if(probe&&warm){
                if(freshness.Stale||freshness.WaitSeconds>0){
                    freshSince=null;
                    v["glProbeGaps"]=v.GetValueOrDefault("glProbeGaps")+1;
                    if(Volatile.Read(ref draining)!=0)
                        throw new Stop("Проверка стабильности OpenGL · потеряны свежие показания перед замером.",protection:true);
                }
                if(!freshness.Stale)freshSince??=at;
            }
            if(!warm&&previousAt>=0){
                v["dxMaxPollIntervalMs"]=Math.Max(v.GetValueOrDefault("dxMaxPollIntervalMs"),(at-previousAt)*1000);
                if(freshness.WaitSeconds>0){
                    v["dxLastGapIntervalMs"]=(at-previousAt)*1000;
                    v["dxLastGapReadMs"]=(grantedAt-at)*1000;
                }
            }
            previousAt=at;
            if(!warm){
                if(!gpuLimits.FullQueueActive||s.GpuCooling||governor is not {Duty:1,Overlap:true})
                    throw new Stop("Не удалось подтвердить безопасное состояние GPU при полной подаче.",protection:true);
                v["dxMaxRefreshMs"]=Math.Max(v.GetValueOrDefault("dxMaxRefreshMs"),freshness.RefreshAge*1000);
                if(freshness.WaitSeconds>0){
                    if(probe&&v["glProbePassed"]==0)
                        throw new Stop("Проверка стабильности OpenGL · потеряны свежие показания перед замером.",protection:true);
                    v["dxSensorWaits"]++;
                    v["dxSensorWaitSec"]+=freshness.WaitSeconds;
                    // The poll timestamp precedes its completion. Do not
                    // credit either interval adjacent to a delayed poll.
                    report.Samples[^1]=s with{GpuTelemetryGap=true};
                }
            }
            if(probe&&!warm&&v["glProbePassed"]==0){
                if(freshness.Stale||v.GetValueOrDefault("glProbePairs")<1||!governor!.Ready)
                    throw new Stop("Проверка стабильности OpenGL · не подтверждён переход к замеру.",protection:true);
                v["glProbePassed"]=1;
            }
            var duty=s.GpuCooling?0:governor!.Duty;
            cooling=governor!.Cooling;
            holdKey=!s.GpuCooling?null:s.Dispatch?.Reason switch{
                "channels"=>"dxChannelHoldSec","spike"=>"dxSpikeHoldSec",_=>"dxOtherHoldSec"};
            Volatile.Write(ref grant,new Permit(warm,duty,duty==1&&governor!.Overlap,
                duty==1&&governor!.Extra,freshness.StopAt,GpuTiming.Warmup(report),freshness.SubmitUntil));
        };
        double? WaitForPoll(double t){
            CheckPump();
            if(probe&&!measuring){
                if(governor!.Ready&&t<freshness.SubmitUntil&&freshSince is double first&&
                   previousAt-first>=FixedQueueDispatch.ProbeSeconds&&v.GetValueOrDefault("glProbePairs")>=1)
                    Volatile.Write(ref draining,1);
            }else if(!measuring&&t>=FixedQueueDispatch.MinWarmup){
                if(governor!.Ready&&t<freshness.SubmitUntil)Volatile.Write(ref draining,1);
                else if(t>=FixedQueueDispatch.MaxWarmup)
                    throw new Stop("Прогрев GPU не завершён за 15 с. Проверьте охлаждение и показания датчиков.",protection:true);
            }
            // Wait only on the monitoring thread, never the submission loop.
            cancel.Token.WaitHandle.WaitOne(5);
            return measuring&&v.TryGetValue("sceneFps",out var fps)?fps/2:null;
        }
        void MonitorLoop(){
            try{Run(Observe,gpuLimits.Core,Stage,WaitForPoll,continuous:true);}
            finally{Revoke();}
        }
        Permit? usingPermit=null;
        frames.CanSubmitGraphics=()=>usingPermit is {Duty:>0} p&&
            ReferenceEquals(Volatile.Read(ref grant),p)&&Active<(p.FastUntil??p.Expires);
        var monitor=Task.Factory.StartNew(MonitorLoop,CancellationToken.None,
            TaskCreationOptions.LongRunning,TaskScheduler.Default);
        frames.SingleDraw=false;
        var calibration=new RenderControl(report.Plan.SelectedMode);
        double origin=0;
        bool empty=false;
        void Tick(Permit? p){
            bool drain=p==null;
            double before=render.GetValueOrDefault("dxFrames");
            var tick=pump(p?.Duty??0,p?.Overlap??false,calibration.Iterations,drain,p?.Extra??false);
            if(render.GetValueOrDefault("dxFrames")!=before+(tick.Verified?1:0))
                throw new Stop("Счётчик сверенных кадров не совпал.");
            if(tick.Verified){
                calibration.PairCompleted(tick.PairSeconds);
                GpuLoadEvidence.RecordPair(frames,Active-origin,report.Plan.Seconds);
            }
            empty=tick.Empty;
        }
        try{
            try{
                while(!monitor.IsCompleted){
                    Volatile.Write(ref rendererAlive,Stopwatch.GetTimestamp());
                    var p=Volatile.Read(ref grant);
                    if(p==null){Thread.Yield();continue;}
                    var now=Active;
                    if(now>=p.Expires){
                        if(!p.Warm&&now>=p.Origin+report.Plan.Seconds){Thread.Yield();continue;}
                        // A monitor refresh can replace a permit between
                        // reading the reference and sampling the clock.
                        if(!ReferenceEquals(Volatile.Read(ref grant),p))continue;
                        throw new Stop("Нет свежей температуры GPU за 650 мс. Нагрузка снята.",protection:true);
                    }
                    // Retire pending comparisons even if the brief grant expired.
                    // Poll the empty queue as a protective wait, not full duty.
                    if(now>=p.FastUntil)p=p with{Duty=0,Overlap=false,Extra=false,FastUntil=null};
                    usingPermit=p;
                    if(p.Warm){
                        bool drain=Volatile.Read(ref draining)!=0;
                        // End verification of warm-up pairs first. When safe,
                        // leave up to two unscored draws in flight through
                        // the first sensor read of the measured pass.
                        bool carry=drain&&p.Overlap&&p.Duty==1;
                        if(!carry&&Volatile.Read(ref drained)!=0){Thread.Yield();continue;}
                        if(warmup(drain&&!carry?0:p.Duty,drain,p.Extra,p.Overlap&&p.Duty==1)&&drain)
                            Volatile.Write(ref drained,1);
                    }else{
                        origin=p.Origin;
                        Tick(p);
                    }
                    if(now-lastSnapshot>=.08){
                        Volatile.Write(ref copy,new Dictionary<string,double>(render));
                        lastSnapshot=now;
                    }
                }
            }finally{
                usingPermit=null;
                cancel.Cancel();
                try{monitor.GetAwaiter().GetResult();}
                catch(OperationCanceledException e)when(e.CancellationToken==cancel.Token){}
            }
            var timer=Stopwatch.StartNew();
            do{
                Tick(null);
                if(timer.Elapsed.TotalSeconds>=1.5)throw new Stop("Очередь GPU не завершилась.",protection:true);
            }while(!empty);
        }finally{
            frames.CanSubmitGraphics=null;
            publishGrant=null;
            if(gpuLimits.CoreReadings is {} readings)readings.SuspendSubmissions=null;
            Merge(render);
            report.Errors+=frames.Errors;
            foreach(var (name,value) in frames.Facts)report.Field(name,value);
            foreach(var name in frames.Missing)report.Miss(name);
        }
        FinishWindow(read,measuring,rechecking);
    }
}
