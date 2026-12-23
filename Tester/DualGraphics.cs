using LibreHardwareMonitor.Hardware.Gpu;
using System.Diagnostics;
namespace ByteBridge;

internal sealed partial class Worker {
    void DualGraphics(double start,Card card,DirectXStress dx,GpuThermals outer,GenericGpu? gpu,Nvml ml,bool shared,
                      Action<double?> space,Func<Report,GpuThermals> createGuard){
        var timer=Stopwatch.StartNew();
        r.GlSamples=[];
        r.Results["glExtensionSec"]=0;
        var seconds=RenderControl.Schedule(r.Plan.Seconds).Render;
        var prior=RunApi(false,null);
        dx.ResumeBenchmark(r);
        RunApi(true,prior);
        r.Results["graphicsWallSec"]=Math.Round(timer.Elapsed.TotalSeconds,3);
        r.Results["glExtensionSec"]=Math.Round(timer.Elapsed.TotalSeconds-r.Results["renderSec"]-GpuTiming.Warmup(r),3);

        GpuThermals RunApi(bool gl,GpuThermals? previous){
            var plan=DualEvidence.Window(r.Plan,gl?600:seconds);
            var api=gl?"OpenGL":"DirectX 11";
            var pass=new Report(plan){GraphicsApi=api,Vendor=r.Vendor,Model=r.Model,UnitHash=r.UnitHash};
            var frames=new Report(plan){GraphicsApi=api};
            var guard=createGuard(pass);
            guard.CoreReadings=new GpuCoreReadings(pass);
            var v=pass.Results;
            v["dxFullQueue"]=v["dxFlow99"]=v["dxOnly"]=1;
            v["dxMode"]=plan.SelectedMode;
            using var monitor=new GpuMonitor(pass,gpu,ml,dx.Luid??card.Luid){
                CrossCheck=guard.CoreReadings,Limits=guard,Dedicated=!shared};
            Sample Read(){
                var value=monitor.Read();
                space(monitor.FreeMiB);
                return value;
            }
            double lastSent=-1,glOrigin=0;
            bool gap=false;
            string lastPhase="";
            void Trace(Sample sample,Dictionary<string,double> counters){
                if(gl)r.GlSamples!.Add(sample);
                else r.Samples.Add(sample);
                GpuWarnings.CopyPrevious(r,counters,gl);
                counters["gpuRestSec"]=GpuRest.Seconds;
                counters["gpuRestPlanSec"]=GpuRest.Seconds;
                Send(new{type="sample",sample,counters,r.Passes});
            }
            void Publish(Sample s,Dictionary<string,double> counters,long _){
                // Immediate supervisor messages for every thermal trip. Reduce
                // routine UI and checkpoint traffic, never the sensor poll rate.
                if(s.Phase=="idle")return;
                gap|=s.GpuTelemetryGap||s.GpuCooling;
                if(lastPhase==s.Phase&&s.Sec-lastSent<.75&&s.Temp<guard.Core&&
                    !(s.Hotspot>=guard.Hotspot)&&!(s.MemoryC>=guard.Memory)&&
                    s.Sec<plan.Seconds+counters.GetValueOrDefault("dxWarmupSec"))return;
                lastPhase=s.Phase;
                lastSent=s.Sec;
                counters["dualApi"]=1;
                counters["glRunning"]=gl?1:0;
                counters["apiSec"]=s.Sec;
                counters["apiDuration"]=plan.Seconds;
                double stamp=(gl?glOrigin:start)+s.Sec;
                counters["profileWarmup"]=gl?GpuTiming.Warmup(r):counters.GetValueOrDefault("dxWarmupSec");
                var sample=s with{Sec=Math.Round(stamp,3),CoreSources=null,Dispatch=null,Fans=null,Flags=null,GpuTelemetryGap=gap};
                gap=false;
                Trace(sample,counters);
            }
            try{
                using var live=new GpuLiveFeed(pass,Publish);
                var session=new Engine(pass,live.Publish,()=>{
                    Power(pass);
                    var m=SystemMemory.Read();
                    GpuMemoryBudget.Observe(pass,m.AvailableMiB,m.CommitMiB,pass.Samples.LastOrDefault()?.Phase);
                },guard);
                Power(pass);
                if(!gl){
                    guard.ContinueCompute(outer,r);
                    var transition=new GpuSensorWindow();
                    for(int i=0;i<3;i++){
                        if(i>0)Thread.Sleep(100);
                        double at=timer.Elapsed.TotalSeconds;
                        var point=Read();
                        at+=point.GpuRetryOffset;
                        guard.CheckDirectXStart(point);
                        transition.Validate(at,timer.Elapsed.TotalSeconds,double.MaxValue);
                    }
                    dx.UseRenderReport(frames);
                    session.Sustained(frames,Read,dx.Pump,dx.Warmup);
                }else{
                    guard.ContinueFrom(previous!);
                    // Keep one sensor reader alive while WGL creates its context and
                    // compiles the shaders. It owns pass; the graphics thread only
                    // touches frames. No draw permits exist during this interval.
                    using var stop=new CancellationTokenSource();
                    void PollTransition(){
                        Power(pass);
                        double at=start+timer.Elapsed.TotalSeconds;
                        var point=monitor.Read();
                        at+=point.GpuRetryOffset;
                        var s=point with{Sec=Math.Round(at,3),Phase="handoff"};
                        if(start+timer.Elapsed.TotalSeconds-at>=GpuSensorWindow.Timeout)
                            throw new Stop("Нет свежей температуры при смене движка.",protection:true);
                        Trace(s with{CoreSources=null},new(){{"dualApi",1},{"glRunning",1},{"handoff",1},
                            {"profileWarmup",GpuTiming.Warmup(r)},{"stopC",guard.Core}});
                        guard.CheckTransition(s,plan.SelectedMode);
                    }
                    PollTransition();
                    var sampler=Task.Factory.StartNew(()=>{
                        while(!stop.Token.WaitHandle.WaitOne(250))PollTransition();
                    },CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default);
                    GlContext? context=null;
                    try{
                        GlFlight renderer;
                        try{
                            context=new GlContext(card,frames);
                            renderer=new GlFlight(frames,context.Get,Preview,dx.PreviewSize);
                        }finally{
                            stop.Cancel();
                            sampler.GetAwaiter().GetResult();
                        }
                        PollTransition();
                        space(monitor.FreeMiB);
                        bool fine=DirectXStress.timeBeginPeriod(1)==0;
                        glOrigin=start+timer.Elapsed.TotalSeconds;
                        try{session.Sustained(frames,Read,renderer.Pump,renderer.Warmup);}
                        finally{if(fine)DirectXStress.timeEndPeriod(1);}
                    }finally{context?.Dispose();}
                }
                FinishPreview();
                pass.Finish("diagnostic",api+" · замер завершён");
                if(!gl&&!ByteBridge.Engine.AllowOpenGl(pass))throw new Stop("Не подтверждён переход к OpenGL.");
                if(gl){
                    // The following OpenCL phase has its own, often lower,
                    // temperature limit. Never resume VRAM over that limit.
                    var cool=Stopwatch.StartNew();
                    double next=0;
                    while(true){
                        Power(pass);
                        var reading=Read();
                        guard.CheckFullQueue(reading);
                        if(outer.Margin(reading)>3)break;
                        if(cool.Elapsed.TotalSeconds>60)throw new Stop("GPU не остыл для повторной проверки памяти.",protection:true);
                        if(cool.Elapsed.TotalSeconds>=next){
                            next=cool.Elapsed.TotalSeconds+.75;
                            Trace(reading with{Sec=Math.Round(start+timer.Elapsed.TotalSeconds,3),Phase="afterGl",CoreSources=null},
                                new(){{"dualApi",1},{"glRunning",1},{"profileWarmup",GpuTiming.Warmup(r)}});
                        }
                        Thread.Sleep(150);
                    }
                }
                return guard;
            }catch(Exception e){
                pass.Finish("incomplete",e.Message,e is Stop {Protection:true});
                throw;
            }finally{
                DualEvidence.Merge(r,pass,start);
                if(!gl&&pass.Results.TryGetValue("renderSec",out var elapsed))
                    r.Elapsed=start+elapsed+GpuTiming.Warmup(r);
            }
        }
    }
}
