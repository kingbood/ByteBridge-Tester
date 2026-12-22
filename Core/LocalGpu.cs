using System.Diagnostics;

namespace ByteBridge;

// The standalone path has no temperature governor or certification.
// A stale sensor never authorizes new work. The native worker retains its
// job, power observations, device checks and the physical/commit reserve.
public sealed partial class Engine {
    double localSubmitUntil;
    void RunLocal(Func<Sample> read,Func<double,string> stage,Func<double,double?> step){
        if(gpuLimits?.Standalone!=true||report.Resume!=null||!report.Plan.Valid())
            throw new Stop("Неверные параметры локальной проверки.");
        var window=new GpuSensorWindow();
        bool memory=report.Plan.LocalGpu=="vram";
        var values=report.Results;
        double nextPoll=0,nextGraph=0,work=0,wait=0,credit=0;
        double? rate=null;
        Sample? previous=null;
        clock.Restart();
        while(true){
            double now=Active;
            if(now>=nextPoll||now>=localSubmitUntil||now>=Deadline){
                checkPower();
                double start=Active;
                var sample=read();
                double at=start+sample.GpuRetryOffset;
                now=Active;
                window.Validate(at,now,Deadline);
                localSubmitUntil=window.SubmitUntil;
                nextPoll=at+GpuSensorWindow.MaxAge*.75;
                sample=sample with{Sec=Math.Round(at,3),Phase=stage(at),Rate=rate};
                gpuLimits.Check(sample);
                report.ObserveGpuSignals(sample,previous);
                if(sample.Temp-previous?.Temp>=12)
                    values["gpuTemperatureRise"]=values.GetValueOrDefault("gpuTemperatureRise")+1;
                previous=sample;
                if(sample.Temp is double temp)values["gpuPeakC"]=Math.Max(temp,values.GetValueOrDefault("gpuPeakC"));
                report.Elapsed=Math.Round(now,3);
                if(now>=nextGraph||now>=Deadline){
                    report.Samples.Add(sample);notify(sample);nextGraph=now+.75;
                }
                if(now>=Deadline)break;
                continue;
            }
            if(memory&&credit>=.012){
                double slice=Math.Min(credit,Math.Min(nextPoll,Deadline)-now);
                if(slice>0)Thread.Sleep(Math.Max(1,(int)(slice*1000)));
                double slept=Active-now;
                wait+=slept;credit=Math.Max(0,credit-slept);
                values["vramWaitSec"]=Math.Round(wait,3);
                continue;
            }
            // One bounded graphics pump per tick. No temperature-dependent
            // changes to dispatch size, fan control or clock settings.
            renderDuty=1;canOverlap=false;canDrawLoad=false;
            double begin=Active;
            if(begin>=localSubmitUntil||begin>=Deadline)continue;
            rate=step(begin);
            double cost=Active-begin;
            work+=cost;
            report.Elapsed=Math.Round(Active,3);
            values["activeSec"]=Math.Round(work,3);
            if(memory){
                // Fixed host pacing amortises short OpenCL waits on older
                // drivers. This ratio is not a GPU utilization measurement.
                credit+=cost*(1/.72-1);
                values["vramSec"]=Math.Round(work+wait,3);
            }
        }
    }
    public void LocalCompute(OpenCl gpu,Func<Sample> read) {
        if(report.Plan.LocalGpu!="compute"||gpuLimits==null)throw new Stop("Неверный профиль OpenCL.");
        uint run=0;
        var v=report.Results;
        Run(read,gpuLimits.Core,_=>"stress",_=>{
            if(gpuLimits.Resting){Thread.Sleep(10);return null;}
            if(run%64==0){
                uint diff=gpu.IntegerStep(run);
                v["integerErrors"]=v.GetValueOrDefault("integerErrors")+diff;
                v["integerRuns"]=v.GetValueOrDefault("integerRuns")+1;
                report.AssertCorrect(diff,"OpenCL · целые числа");
            }
            uint errors=gpu.ComputeStep(run++,1);
            v["computeErrors"]=v.GetValueOrDefault("computeErrors")+errors;
            report.Passes=run;
            report.AssertCorrect(errors,"OpenCL · FP32");
            return null;
        });
        if(run==0||!v.ContainsKey("integerRuns"))throw new Stop("Нет завершённых сверок OpenCL.");
    }

    public void LocalGraphics(Func<Sample> read,Func<double,bool,int,bool,bool,RenderTick> pump) {
        if(report.Plan.LocalGpu is not ("dx" or "gl")||gpuLimits==null||control==null)
            throw new Stop("Неверный профиль графики.");
        var v=report.Results;
        foreach(var key in new[]{"dxNoWorkSleepSec","dxSleepSec","dxFullSleepSec","dxBudgetSleepSec",
                "dxProtectSleepSec","dxVerifierSleepSec","dxQueuedPollSec"})v[key]=0;
        RenderTick Tick(bool drain){
            double before=v.GetValueOrDefault("dxFrames");
            var tick=pump(drain?0:renderDuty,!drain&&canOverlap,control.Iterations,drain,!drain&&canDrawLoad);
            if(v.GetValueOrDefault("dxFrames")!=before+(tick.Verified?1:0))
                throw new Stop("Счётчик сверки кадров не совпал.");
            if(tick.Verified){
                control.PairCompleted(tick.PairSeconds);
                GpuLoadEvidence.RecordPair(report,Active,report.Plan.Seconds);
            }
            return tick;
        }
        Run(read,gpuLimits.Core,_=>"render",_=>{
            Tick(false);
            return v.TryGetValue("sceneFps",out double fps)?fps/2:null;
        },continuous:report.Plan.SelectedMode>1);
        var timer=Stopwatch.StartNew();
        while(!Tick(true).Empty){
            if(timer.Elapsed.TotalSeconds>=1.5)throw new Stop("Не удалось завершить очередь GPU.",protection:true);
        }
        var frames=v.GetValueOrDefault("dxFrames");
        if(gpuLimits.Resting||frames<60||!v.ContainsKey("dxErrors")||
           v.GetValueOrDefault("dxPixels")!=frames*report.Plan.Width*report.Plan.Height)
            throw new Stop("Недостаточно данных для подтверждения сверки кадров.");
    }
}
