using System.Diagnostics;
namespace ByteBridge;

public sealed partial class Engine {
    public void DirectXOnly(Func<Sample> read,Func<double,bool,int,bool,bool,RenderTick> pump,
                            Func<double,bool,bool,bool,bool> warmup,Action<double>? rechecking=null) {
        var v=report.Results;
        if(!report.Plan.DxOnly||!report.Plan.Valid()||report.Resume!=null||gpuLimits==null||
            report.Plan.SelectedMode<2||v.GetValueOrDefault("dxFlow99")!=1)
            throw new Stop("Нужна новая локальная проверка DirectX 11.");
        v["dxContinuous"]=1;
        v["dxGovernorVersion"]=report.Plan.Seconds==120?6:4;
        foreach(var key in new[]{"dxNoWorkSleepSec","dxSleepSec","dxFullSleepSec","dxBudgetSleepSec",
                "dxProtectSleepSec","dxVerifierSleepSec","dxQueuedPollSec"})v[key]=0;
        v["dxWarmupSec"]=0;
        bool drained=false,measuring=false;
        string Stage(double t) {
            if(!drained) {
                if(t>=GpuTiming.MaxWarmupSec)throw new Stop("Не удалось завершить прогрев GPU.",protection:true);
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
        RenderTick Tick(bool drain) {
            double before=v.GetValueOrDefault("dxFrames");
            var tick=pump(drain?0:renderDuty,!drain&&canOverlap,control!.Iterations,drain,!drain&&canDrawLoad);
            if(v.GetValueOrDefault("dxFrames")!=before+(tick.Verified?1:0))
                throw new Stop("Счётчик сверенных кадров не совпал.");
            if(tick.Verified){
                control.PairCompleted(tick.PairSeconds);
                GpuLoadEvidence.RecordPair(report,Active-GpuTiming.Warmup(report),report.Plan.Seconds);
            }
            return tick;
        }
        bool draining=false;
        Run(read,gpuLimits.Core,Stage,t=>{
            if(!measuring){
                draining|=report.Plan.Seconds==120 ? t>=15||t>=10&&governor!.Ready : t>=58.5||t>=30&&governor!.Ready;
                drained=warmup(renderDuty,draining,canDrawLoad,canOverlap&&gpuLimits.Tracked)&&draining;
                return null;
            }
            Tick(false);
            return v.TryGetValue("sceneFps",out double fps)?fps/2:null;
        },continuous:true);
        // No new draws. Keep the queue bounded while checking the final pairs.
        var timer=Stopwatch.StartNew();
        while(!Tick(true).Empty){
            if(timer.Elapsed.TotalSeconds>=1.5)throw new Stop("Очередь GPU не завершилась.",protection:true);
        }
        FinishWindow(read,measuring,rechecking);
    }
    void FinishWindow(Func<Sample> read,bool measuring,Action<double>? rechecking){
        if(gpuLimits==null)throw new InvalidOperationException();
        var v=report.Results;
        checkPower();
        var last=read();
        if(gpuLimits.FullQueueActive)gpuLimits.CheckFullQueue(last);
        else gpuLimits.Check(last);
        gpuLimits.CheckRise(report.Samples[^1],last);
        try{ValidateDxWindow(report,measuring,gpuLimits);}
        catch(Stop e) when(!e.Protection&&!e.Fault&&rechecking!=null&&CanRecheck(report,gpuLimits)){
            // Queue already drained. No draws, no extra samples or load credit.
            var prior=report.Samples[^1];
            var timerStart=Active;
            while(gpuLimits.Resting){
                Thread.Sleep(150);
                checkPower();
                double now=Active;
                var current=read() with{Sec=now,Phase="render",GpuCooling=true};
                if(Active-timerStart>=15||Active-prior.Sec>1.5||current.Temp==null||
                    current.Mhz is not (>0 and <=30000)||current.Load is not (>=0 and <=100)||
                    v.GetValueOrDefault("thermalFlags")>0||v.GetValueOrDefault("slowdownFlags")>0)
                    throw new Stop("После замера не удалось подтвердить безопасное состояние GPU.",protection:true);
                gpuLimits.Check(current);
                gpuLimits.ObserveRest(current,prior);
                gpuLimits.CheckRise(prior,current);
                rechecking(current.Temp.Value);
                prior=current;
            }
            v["dxPostCheckSec"]=Math.Round(Active-timerStart,3);
            v["dxHoldCleared"]=1;
        }
    }
    public static bool CanRecheck(Report r,GpuThermals guard)=>
        r.Plan.FixedFlow&&r.GraphicsApi=="DirectX 11"&&(guard.Reconciling||guard.VerifyingRise)&&guard.Resting&&
        r.Results.GetValueOrDefault("dxFinishedOnHold")==1&&r.Results.GetValueOrDefault("dxPairsVerified")==1&&
        r.Results.GetValueOrDefault("dxErrors",-1)==0&&r.Errors==0&&GpuTiming.Complete(r);
    public static bool AllowOpenGl(Report r){
        if(!r.Plan.FixedFlow||r.Plan.SingleApi!=null||r.GraphicsApi!="DirectX 11"||
           r.Results.GetValueOrDefault("gpuProtectionStop")!=0||r.Results.ContainsKey("dxHresult")||
           !GpuTiming.Complete(r))return false;
        // A completed queue with discrepancies is still usable for the
        // handoff. This marker is never a certificate of a clean pass.
        if(r.DiagnosticCompleted&&r.Results.GetValueOrDefault("dxQueueFinished")==1&&
           r.Results.GetValueOrDefault("dxFinishedOnHold")==0&&
           (r.Errors>0&&(r.State=="fault"||r.Severity=="review")||
            r.Results.GetValueOrDefault("gpuIncompleteStages")==1&&r.State=="diagnostic"))return true;
        if(r.Errors!=0||r.Results.GetValueOrDefault("dxPairsVerified")!=1||
           r.Results.GetValueOrDefault("dxErrors",-1)!=0)return false;
        return r.Results.GetValueOrDefault("dxFinishedOnHold")==1
            ? r.Results.GetValueOrDefault("dxHoldCleared")==1&&r.State=="incomplete"&&r.Severity=="incomplete"
            : r.State=="diagnostic"&&r.Severity=="ok";
    }
    public static void ValidateDxWindow(Report report,bool measuring,GpuThermals gpuLimits){
        var v=report.Results;
        var frames=v.GetValueOrDefault("dxFrames");
        v["renderSec"]=Math.Round(report.Elapsed-GpuTiming.Warmup(report),3);
        if(!measuring||!GpuTiming.Complete(report))
            throw new Stop($"Не удалось завершить замер {report.GraphicsApi??"DirectX 11"} за {report.Plan.Seconds} с.");
        if(frames<1||v.GetValueOrDefault("dxErrors",-1)<0||
           v.GetValueOrDefault("dxPixels")!=frames*report.Plan.Width*report.Plan.Height)
            throw new Stop("Недостаточно данных для подтверждения сверки кадров.");
        if(frames<60)v["gpuIncompleteStages"]=1;
        v["dxPairsVerified"]=frames>=60&&v["dxErrors"]==0&&report.Errors==0?1:0;
        if(gpuLimits.Resting){
            v["dxFinishedOnHold"]=1;
            var cause=gpuLimits.Reconciling?"сверки датчиков":gpuLimits.VerifyingRise?"перепроверки скачка температуры":"охлаждения";
            throw new Stop($"{report.Plan.Seconds} с истекли во время {cause}. Сверено пар кадров без ошибок — {frames:0}. Непрерывная нагрузка {GpuLoadEvidence.SaturationTarget(report.Plan)}–100% не подтверждена.");
        }
        v["dxQueueFinished"]=1;
    }
}
