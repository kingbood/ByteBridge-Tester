using System.Diagnostics;
namespace ByteBridge;

public sealed partial class Engine {
    public void DirectXOnly(Func<Sample> read,Func<double,bool,int,bool,bool,RenderTick> pump,
                            Func<double,bool,bool,bool,bool> warmup) {
        var v=report.Results;
        if(!report.Plan.DxOnly||!report.Plan.Valid()||report.Resume!=null||gpuLimits==null||
            report.Plan.SelectedMode<2||v.GetValueOrDefault("dxFlow99")!=1)
            throw new Stop("Нужна новая локальная проверка DirectX 11.");
        v["dxContinuous"]=1;
        v["dxGovernorVersion"]=3;
        foreach(var key in new[]{"dxNoWorkSleepSec","dxSleepSec","dxFullSleepSec","dxBudgetSleepSec",
                "dxProtectSleepSec","dxVerifierSleepSec","dxQueuedPollSec"})v[key]=0;
        v["dxWarmupSec"]=0;
        bool drained=false,measuring=false;
        string Stage(double t) {
            if(!drained) {
                if(t>=GpuTiming.MaxWarmupSec)throw new Stop("Не удалось завершить прогрев DirectX 11.",protection:true);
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
                GpuLoadEvidence.RecordPair(report,Active-GpuTiming.Warmup(report),600);
            }
            return tick;
        }
        bool draining=false;
        Run(read,gpuLimits.Core,Stage,t=>{
            if(!measuring){
                draining|=t>=58.5||t>=30&&governor!.Ready;
                drained=warmup(renderDuty,draining,canDrawLoad,canOverlap&&gpuLimits.Tracked)&&draining;
                return null;
            }
            Tick(false);
            return v.TryGetValue("sceneFps",out double fps)?fps/2:null;
        },continuous:true);
        // No new draws. Keep the queue bounded while checking the final pairs.
        var timer=Stopwatch.StartNew();
        while(!Tick(true).Empty){
            if(timer.Elapsed.TotalSeconds>=1.5)throw new Stop("Очередь DirectX 11 не завершилась.",protection:true);
        }
        checkPower();
        var last=read();
        gpuLimits.Check(last);
        gpuLimits.CheckRise(report.Samples[^1],last);
        var frames=v.GetValueOrDefault("dxFrames");
        v["renderSec"]=Math.Round(report.Elapsed-GpuTiming.Warmup(report),3);
        if(!measuring||gpuLimits.Resting||!GpuTiming.Complete(report)||frames<60||
           v.GetValueOrDefault("dxErrors",-1)!=0||v.GetValueOrDefault("dxPixels")!=frames*report.Plan.Width*report.Plan.Height)
            throw new Stop("Не удалось подтвердить полный этап и сверку кадров DirectX 11.");
    }
}
