using System.Diagnostics;

namespace ByteBridge;

// Standalone diagnostics use the device limits without certification.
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
        double nextPoll=0,nextGraph=0,work=0;
        double? rate=null;
        Sample? previous=null;
        synchronize?.Invoke(0,null);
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
                if(sample.Temp is double temp)values["gpuPeakC"]=Math.Max(temp,values.GetValueOrDefault("gpuPeakC"));
                report.Elapsed=Math.Round(now,3);
                try{gpuLimits.Check(sample);}
                catch(Stop){report.Samples.Add(sample);notify(sample);throw;}
                report.ObserveGpuSignals(sample,previous);
                previous=sample;
                if(now>=nextGraph||now>=Deadline){
                    report.Samples.Add(sample);notify(sample);nextGraph=now+.75;
                }
                if(now>=Deadline)break;
                continue;
            }
            double begin=Active;
            if(begin>=localSubmitUntil||begin>=Deadline)continue;
            rate=step(begin);
            double cost=Active-begin;
            work+=cost;
            report.Elapsed=Math.Round(Active,3);
            values["activeSec"]=Math.Round(work,3);
            if(memory)values["vramSec"]=Math.Round(work,3);
        }
    }
    public void LocalCompute(OpenCl gpu,Func<Sample> read) {
        if(report.Plan.LocalGpu!="compute"||gpuLimits==null)throw new Stop("Неверный профиль OpenCL.");
        uint run=0,lastInteger=uint.MaxValue;
        var v=report.Results;
        Run(read,gpuLimits.Core,_=>"stress",_=>{
            if(run%64==0&&lastInteger!=run){
                lastInteger=run;
                uint diff=gpu.IntegerStep(run);
                v["integerErrors"]=v.GetValueOrDefault("integerErrors")+diff;
                v["integerRuns"]=v.GetValueOrDefault("integerRuns")+1;
                report.AssertCorrect(diff,"OpenCL · целые числа");
            }
            // Amortize the blocking upload and error readback. The kernel
            // checks every lane of every dispatch against the CPU reference.
            const int batch=32;
            if(Active>=localSubmitUntil||Active>=Deadline)return null;
            uint errors=gpu.ComputeStep(run++,batch);
            v["computeDispatches"]=(double)run*batch;
            v["computeErrors"]=v.GetValueOrDefault("computeErrors")+errors;
            report.Passes=run;
            report.AssertCorrect(errors,"OpenCL · FP32");
            return null;
        });
        if(run==0||!v.ContainsKey("integerRuns"))throw new Stop("Нет завершённых сверок OpenCL.");
    }

    sealed record LocalWindow(double SubmitUntil,double StopAt);

    // The WGL/D3D context stays on the creating thread. As in Sustained(),
    // sensor I/O runs independently, with a revocable 200 ms submission grant.
    public void LocalGraphics(Report graphics,Func<Sample> read,Func<double,bool,int,bool,bool,RenderTick> pump) {
        if(report.Plan.LocalGpu is not ("dx" or "gl" or "auto" or "dx12")||gpuLimits?.Standalone!=true||
            graphics.Plan!=report.Plan||ReferenceEquals(report,graphics)||report.Resume!=null)
            throw new Stop("Неверный профиль графики.");
        var v=graphics.Results;
        foreach(var key in new[]{"dxNoWorkSleepSec","dxSleepSec","dxFullSleepSec","dxBudgetSleepSec",
                "dxProtectSleepSec","dxVerifierSleepSec","dxQueuedPollSec"})v[key]=0;
        var values=report.Results;
        values["dxIndependentMonitor"]=1;
        Dictionary<string,double> copy=new(v);
        void Merge(Dictionary<string,double> snapshot){
            foreach(var (key,value) in snapshot)values[key]=value;
            if(values.GetValueOrDefault("localErrors")>0)values.TryAdd("firstErrorSec",Math.Round(Active,3));
        }
        // Match the sale run: fill the queue before the timed window, keep
        // measuring through every poll and publish a separate UI snapshot.
        const double warmup=FixedQueueDispatch.MinWarmup;
        values["dxWarmupSec"]=warmup;
        values["dxContinuous"]=values["dxFullQueue"]=1;
        var measured=new List<Sample>();
        graphics.SingleDraw=false;
        double end=warmup+report.Plan.Seconds;
        LocalWindow? grant=null;
        void Revoke()=>Interlocked.Exchange(ref grant,null);
        if(gpuLimits.CoreReadings is {} channels)channels.SuspendSubmissions=Revoke;
        graphics.CanSubmitGraphics=()=>Volatile.Read(ref grant) is {} p&&Active<p.SubmitUntil;
        using var cancel=new CancellationTokenSource();
        long alive=Stopwatch.GetTimestamp();
        void MonitorLoop(){
            var window=new GpuSensorWindow();
            Sample? previous=null;
            double graph=0;
            try{
                do{
                    if(Stopwatch.GetElapsedTime(Volatile.Read(ref alive)).TotalSeconds>1.5)
                        throw new Stop("Графический драйвер не отвечает.",protection:true);
                    checkPower();
                    double start=Active;
                    var sample=read();
                    double at=start+sample.GpuRetryOffset,now=Active;
                    window.Validate(at,now,end);
                    Merge(Volatile.Read(ref copy));
                    bool warm=at<warmup;
                    sample=sample with{Sec=Math.Round(at,3),Phase=warm?"gpuWarmup":"render",
                        GpuTelemetryGap=sample.GpuTelemetryGap||window.WaitSeconds>0,
                        Rate=values.TryGetValue("sceneFps",out double fps)?fps/2:null};
                    report.Elapsed=Math.Round(now,3);
                    if(sample.Temp is double t)values["gpuPeakC"]=Math.Max(t,values.GetValueOrDefault("gpuPeakC"));
                    if(!warm)measured.Add(sample);
                    try{gpuLimits.Check(sample);}
                    catch(Stop){Revoke();report.Samples.Add(sample);notify(sample);throw;}
                    report.ObserveGpuSignals(sample,previous);
                    bool changed=previous?.Phase!=sample.Phase;
                    previous=sample;
                    if(window.WaitSeconds>0)values["dxSensorWaits"]=values.GetValueOrDefault("dxSensorWaits")+1;
                    values["dxSensorWaitSec"]=values.GetValueOrDefault("dxSensorWaitSec")+window.WaitSeconds;
                    if(now<end&&!window.Stale){
                        Volatile.Write(ref grant,new LocalWindow(window.SubmitUntil,window.StopAt));
                    }
                    if(changed||now>=graph||now>=end){
                        report.Samples.Add(sample);notify(sample);graph=now+.75;
                    }
                    if(now>=end)break;
                    double delay=Math.Min(warm?warmup:end,start+GpuSensorWindow.PollPeriod)-Active;
                    if(delay>0)cancel.Token.WaitHandle.WaitOne((int)Math.Ceiling(delay*1000));
                }while(!cancel.IsCancellationRequested);
            }finally{Revoke();}
        }
        // Fixed shader work per pixel for the whole run. Smaller frames
        // need more ALU work to cover command submission and pair readback.
        int iterations=report.Plan.Width<=1920?192:96;
        bool Tick(bool drain){
            double before=v.GetValueOrDefault("dxFrames");
            bool submit=!drain&&graphics.CanSubmitGraphics();
            var tick=pump(submit?1:0,submit,iterations,drain,submit);
            if(v.GetValueOrDefault("dxFrames")!=before+(tick.Verified?1:0))
                throw new Stop("Счётчик сверки кадров не совпал.");
            if(tick.Verified){
                double elapsed=Active-warmup;
                if(elapsed>=0)GpuLoadEvidence.RecordPair(graphics,elapsed,report.Plan.Seconds);
                else v["dxWarmupPairs"]=v.GetValueOrDefault("dxWarmupPairs")+1;
            }
            return tick.Empty;
        }
        synchronize?.Invoke(warmup,null);
        Volatile.Write(ref alive,Stopwatch.GetTimestamp());
        clock.Restart();
        var monitor=Task.Factory.StartNew(MonitorLoop,CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default);
        try{
            double nextCopy=0;
            try{
                while(!monitor.IsCompleted){
                    Volatile.Write(ref alive,Stopwatch.GetTimestamp());
                    var p=Volatile.Read(ref grant);
                    double now=Active;
                    if(p==null){Thread.Sleep(1);continue;}
                    if(now>=p.StopAt&&now<end&&ReferenceEquals(Volatile.Read(ref grant),p))
                        throw new Stop(GpuSensorWindow.TimeoutMessage,protection:true);
                    Tick(false);
                    if(now>=nextCopy){
                        Volatile.Write(ref copy,new Dictionary<string,double>(v));
                        nextCopy=now+.08;
                    }
                }
            }finally{
                Revoke();
                cancel.Cancel();
                monitor.GetAwaiter().GetResult();
            }
            var timer=Stopwatch.StartNew();
            while(!Tick(true)){
                if(timer.Elapsed.TotalSeconds>=1.5)throw new Stop("Не удалось завершить очередь GPU.",protection:true);
            }
            checkPower();
            gpuLimits.Check(read());
        }finally{
            graphics.CanSubmitGraphics=null;
            if(gpuLimits.CoreReadings is {} readings)readings.SuspendSubmissions=null;
            Merge(v);
            values["dxTimedPairs"]=v.GetValueOrDefault("dxFrames")-v.GetValueOrDefault("dxWarmupPairs");
            if(measured.Count>0){
                var trace=GpuTrace.Build(report,measured);
                report.CaptureDirectX(trace with{LoadPoints=measured.Select(GpuTrace.LoadPoint.From).ToArray()});
                if(trace.Summary.LoadPct.Max is double peak)values["dxLoadPeak"]=peak;
                values["dxLoadSamples"]=trace.Summary.LoadPct.Count;
                values["dxLoadFullSamples"]=measured.Count(s=>s.Load==100);
            }
            report.Errors+=graphics.Errors;
            report.Passes=graphics.Passes;
            foreach(var (name,value) in graphics.Facts)report.Field(name,value);
            foreach(var name in graphics.Missing)report.Miss(name);
        }
        var frames=v.GetValueOrDefault("dxFrames");
        if(values["dxTimedPairs"] is >0 and <60)values["gpuIncompleteStages"]=1;
        if(values["dxTimedPairs"]<=0||!v.ContainsKey("dxErrors")||
           v.GetValueOrDefault("dxPixels")!=frames*report.Plan.Width*report.Plan.Height)
            throw new Stop("Недостаточно данных для подтверждения сверки кадров.");
    }
}
