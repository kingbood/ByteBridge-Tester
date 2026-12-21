using ByteBridge;
using System.Runtime.InteropServices;
using System.Diagnostics;

// Surfaceless Mesa test only. Production is Windows WGL with adapter binding.
unsafe class Program {
    const string Lib="libEGL.so.1";
    [DllImport(Lib)] static extern nint eglGetDisplay(nint d);
    [DllImport(Lib)] static extern int eglInitialize(nint d,int* a,int* b);
    [DllImport(Lib)] static extern int eglBindAPI(int api);
    [DllImport(Lib)] static extern int eglChooseConfig(nint d,int* attributes,nint* cfg,int count,int* found);
    [DllImport(Lib)] static extern nint eglCreateContext(nint d,nint cfg,nint share,int* attrs);
    [DllImport(Lib)] static extern int eglMakeCurrent(nint d,nint w,nint r,nint gl);
    [DllImport(Lib)] static extern nint eglGetProcAddress(string name);
    // Optional real-time integration check. Run explicitly on a Mesa host.
    // 61% is a fake sensor, intentionally below target even at full dispatch.
    static void Session(bool edge,bool delay,int duration,bool handoff=false){
        var plan=new Plan("gpu",duration){FlowTenMinutes=duration==600,RenderWidth=1920,GpuMode=2,Flow99=true,Level=1,SingleApi=handoff?null:"OpenGL"};
        var report=new Report(plan){GraphicsApi="OpenGL"};
        var frames=new Report(plan){GraphicsApi="OpenGL"};
        var v=report.Results;
        v["dxFlow99"]=1;
        var limits=new GpuThermals(report,GpuPlatform.Mobile,localSaturation:true);
        var channels=limits.CoreReadings=new GpuCoreReadings(report);
        var scene=new GlFlight(frames,eglGetProcAddress,_=>{},320);
        int reads=0,polling=0,overlap=0,trip=0,delays=0,holds=0;
        bool resumed=false;
        Sample Observe(){
            Volatile.Write(ref polling,1);
            double elapsed=v.GetValueOrDefault("renderWallSec");
            // First poll crosses the old permit deadline but is fresh on
            // arrival. The second sample is stale even on arrival.
            if(delay&&delays==0&&elapsed>=1.54){delays++;Thread.Sleep(155);}
            else if(delay&&delays==1&&elapsed>=6){delays++;Thread.Sleep(250);}
            else Thread.Sleep(28);
            int temp=55+(reads++%2),load=61,mhz=936;
            // Ordinary power-limit telemetry is informational even during start.
            if(elapsed==0)v["powerFlags"]=v.GetValueOrDefault("powerFlags")+1;
            if(edge&&elapsed>0){
                temp=Math.Min(88,56+(int)(elapsed*3));
                load=elapsed<26?100:61;
                if(elapsed>=25)mhz=888;
                if(elapsed>=31&&trip<4)
                    temp=++trip switch{1=>88,2=>87,3=>75,_=>88};
                if(elapsed is >=40 and <45)temp=89;
            }
            if(handoff)temp=86;
            int second=trip==1?86:temp;
            var sample=new Sample(0,"",temp,Mhz:mhz,Load:load){CoreSources=new(temp,second,null)};
            channels.CheckBeforeTelemetry(limits,temp,null,null);
            var resolved=channels.Resolve(sample,limits,()=>throw new Exception("Unexpected sensor retry"));
            Volatile.Write(ref polling,0);
            return resolved;
        }
        RenderTick Tick(double duty,bool parallel,int n,bool drain,bool extra){
            if(!drain&&Volatile.Read(ref polling)!=0)overlap++;
            if(!drain&&duty==0&&delay){
                if(parallel||extra||frames.CanSubmitGraphics?.Invoke()!=false)throw new Exception("Stale submission");
                holds++;
                return scene.Pump(duty,parallel,n,false,extra);
            }
            if(!drain&&holds>0&&duty==1)resumed=true;
            if(!drain&&(frames.SingleDraw||duty!=1||!parallel||!extra))
                throw new Exception("Paced render in fixed session");
            return scene.Pump(duty,parallel,n,drain,extra);
        }
        if(handoff){
            // Simulated DX session and telemetry. Only the GL work below is rendered.
            var dx=new Report(plan){GraphicsApi="DirectX 11"};
            var old=new GpuThermals(dx,GpuPlatform.Mobile,localSaturation:true);
            old.CoreReadings=new(dx);
            old.BeginFullQueue();
            for(int i=0;i<=6100;i++){
                int t=Math.Min(86,55+i/2);
                var point=new Sample(i/10d,i<100?"gpuWarmup":"render",t,Load:100,Mhz:936){CoreSources=new(t,t,null)};
                old.CoreReadings.Observe(t,t,null);
                old.ObserveRest(point,dx.Samples.LastOrDefault());
                dx.Samples.Add(point);
            }
            dx.Results["dxFlow99"]=1;dx.Results["dxFrames"]=1668;dx.Results["dxPixels"]=1668d*1920*1080;
            dx.Results["dxErrors"]=0;dx.Results["dxWarmupSec"]=10;
            dx.Elapsed=610;
            Engine.ValidateDxWindow(dx,true,old);
            dx.Finish("diagnostic","DX simulation");
            limits.ContinueFrom(old);
            limits.CheckTransition(Observe(),2);
            limits.CheckTransition(Observe(),2);
        }
        int delivered=0;
        using(var feed=new GpuLiveFeed(report,(sample,counters,passes)=>{
            if(handoff&&sample.Phase=="render"&&delivered%800==0)
                Console.WriteLine($"GL {sample.Sec:F2}s, {counters["dxFrames"]} pairs, {counters["dxErrors"]} errors");
            if(sample.Phase=="render"&&delivered++==20)Thread.Sleep(240);
        }))new Engine(report,feed.Publish,()=>{},limits).Sustained(frames,Observe,Tick,scene.Warmup);
        if(delivered!=report.Samples.Count(x=>x.Phase=="render"))throw new Exception("Lost live samples");
        report.Finish("diagnostic","Mesa test with simulated telemetry");
        if(handoff){
            if(v["dxFixedRampSec"]!=0||v["glProbePassed"]!=1||v["glProbePairs"]<1||v["dxWarmupReady"]!=1||
                v["dxWarmupSec"] is <3 or >6||v["handoffWaitSec"]!=0||v["handoffStartC"]!=86||
                report.Samples.Any(x=>x.Phase=="gpuWarmup"&&x.Dispatch?.Duty!=1))
                throw new Exception("Invalid OpenGL continuation");
            Console.WriteLine($"Warm handoff {v["dxWarmupSec"]} s, {v["glProbePairs"]} unscored pairs");
        }else if(v["dxFixedRampSec"]!=3||v["dxWarmupReady"]!=1||v["dxWarmupSec"] is <10 or >15||
           !report.Samples.Any(x=>x.Phase=="gpuWarmup"&&x.Dispatch is {Duty:>0 and <1})||
           report.Samples.Any(x=>x.Phase=="gpuWarmup"&&x.Sec>3.5&&x.Dispatch?.Duty!=1))
            throw new Exception("Fixed start changed with simulated utilization");
        if(v["dxGovernorVersion"]!=20||v["dxFullQueue"]!=1||v["dxUnpacedSec"]<duration-2||v["dxUnpacedSec"]>duration||
           v["dx99RequestedSec"]!=v["dxUnpacedSec"]||v["dxSafetyHeldSec"]!=0||v["dxSafetyLimitedSec"]!=0||
           !delay&&v["dxNoWorkSleepSec"]!=0||v["dxBudgetSleepSec"]!=0||v["dxDutyAvg"]!=1||
           report.Samples.Any(x=>x.Phase=="render"&&x.Dispatch is not {Duty:1,Overlap:true,Reason:"full"}))
            throw new Exception("Unexpected pacing on fixed demand");
        if(edge){
            if(v.GetValueOrDefault("dxConfirmedReturns")!=1||v["dx95LongestSec"] is <25 or >27||
               v["dx99LongestSec"]!=v["dx95LongestSec"]||!report.Samples.Any(x=>x.Temp==89))
                throw new Exception("Unverified rebound or false utilization credit");
        }else if(v["dx95Sec"]!=0||v["dx99LongestSec"]!=0)
            throw new Exception("Demand counted as GPU utilization");
        double observed=v["dxObservedSec"];
        if(delay){
            if(delays!=2||holds==0||!resumed||v["dxSensorWaits"]<2||v["dxSensorWaitSec"]<=0||
               observed>=duration||observed<duration-2||!report.Samples.Any(x=>x.GpuTelemetryGap))
                throw new Exception($"Missing interlock or resume: {delays} delays, {holds} holds, resumed {resumed}, {v["dxSensorWaits"]} waits, {observed} s evidence");
            Console.WriteLine($"Delayed polls {delays}, waits {v["dxSensorWaitSec"]:F3} s, resume confirmed");
        }else if(observed!=duration)throw new Exception($"Invalid load evidence duration {observed}");
        Console.WriteLine($"100% dispatch for all {v["dxDutySamples"]} polls, {v.GetValueOrDefault("dxConfirmedReturns")} confirmed returns");
        if(v["dxErrors"]!=0||v["dxFrames"]<60||v["dxQueueDepth"]>2||
           v["dxPixels"]!=v["dxFrames"]*1920*1080||v["sceneFrames"]!=v["dxFrames"]*2||overlap==0)
            throw new Exception("Sensor, queue or timing evidence mismatch");
        Console.WriteLine($"Mesa {duration} s, {v["dxFrames"]} checked pairs, {v["dxStressDraws"]} other draws, {overlap} concurrent calls, {observed} s evidence, {v["dxNoWorkSleepSec"]} s idle, {v["dx99LongestSec"]} s measured at target");
    }
    static void Main(string[] args){
        nint d=eglGetDisplay(0),cfg=0;int found=0;
        int* attrs=stackalloc int[]{0x3033,1,0x3040,8,0x3038};
        if(eglInitialize(d,null,null)==0||eglBindAPI(0x30a2)==0||
           eglChooseConfig(d,attrs,&cfg,1,&found)==0||found!=1)throw new Exception("No EGL context");
        nint context=eglCreateContext(d,cfg,0,null);
        if(context==0||eglMakeCurrent(d,0,0,context)==0)throw new Exception("No GL context");
        if(args is ["--handoff"]){Session(false,false,600,true);return;}
        if(args is ["--session"] or ["--edge"] or ["--delay"] or ["--ten"]){Session(args[0]=="--edge",args[0]=="--delay",args[0]=="--ten"?600:120);return;}
        var r=new Report(new Plan("gpu",120){RenderWidth=640,GpuMode=2,Flow99=true,Level=1});
        foreach(string key in new[]{"dxNoWorkSleepSec","dxFullSleepSec","dxBudgetSleepSec","dxProtectSleepSec","dxVerifierSleepSec","dxQueuedPollSec"})r.Results[key]=0;
        int previews=0;
        if(args.Length>0&&args[0]=="--ring"){
            int width=args.Length>2?int.Parse(args[2]):640;
            if(width is not (640 or 1920 or 2560 or 3840))throw new ArgumentOutOfRangeException(nameof(width));
            new GlFlight(new Report(r.Plan with{RenderWidth=width}),eglGetProcAddress,_=>{},width==640?320:640)
                .CheckRing(args.ElementAtOrDefault(1));
            return;
        }
        var gl=new GlFlight(r,eglGetProcAddress,buf=>{
            if(buf.Length!=320*320*4||buf[3]!=0||!buf.Any(b=>b!=0))throw new Exception("Preview");
            previews++;
        },320);
        var timer=Stopwatch.StartNew();
        var v=r.Results;
        for(int i=0;i<30;i++)gl.Warmup(.22,false,false,false);
        while(!gl.Warmup(0,true,false,false)){}
        if(previews!=0||v["dxFrames"]!=0)throw new Exception("Verification burst on reduced warm-up grant");
        while(previews<1&&timer.Elapsed.TotalSeconds<10)gl.Warmup(1,false,true,true);
        while(!gl.Warmup(0,true,false,false)){}
        if(v["dxFrames"]!=0||previews==0)throw new Exception("Warmup credited");
        for(int i=0;i<5;i++)if(!gl.Pump(0,false,96,false,false).Empty)throw new Exception("Work at rest");
        double resting=v["dxNoWorkSleepSec"];
        if(resting<=0||resting!=v["dxProtectSleepSec"])throw new Exception("Rest was not accounted");
        int pairs=0;
        while(true){
            if(timer.Elapsed.TotalSeconds>20)throw new Exception("Deadline");
            bool drain=pairs>=6;
            var tick=gl.Pump(1,true,96,drain,true);
            if(tick.Verified)pairs++;
            if(v["dxFrames"]!=pairs||v["sceneFrames"]!=2*pairs||v["dxPixels"]!=pairs*640*360)
                throw new Exception("Unverified frame credited");
            if(!drain&&tick.Empty)throw new Exception("Empty full-duty queue");
            if(drain&&tick.Empty)break;
        }
        if(v["dxFrames"]!=pairs||v["dxPixels"]!=pairs*640*360||v["dxErrors"]!=0||v["dxQueueDepth"]>2||v["dxStressDraws"]<1)
            throw new Exception("Credit mismatch");
        if(v["dxFullSleepSec"]!=0||v["dxNoWorkSleepSec"]!=resting)
            throw new Exception("Full clearance idled without queued work");
        var draws=v["dxStressDraws"];
        for(int i=0;i<5;i++){
            var tick=gl.Pump(0,true,96,false,true);
            if(!tick.Empty||tick.Verified||v["dxStressDraws"]!=draws||v["dxFrames"]!=pairs)
                throw new Exception("Zero duty must override overlap and extra");
        }
        Console.WriteLine($"GL checked {pairs} pairs, {v["dxStressDraws"]} extra draws, {previews} previews");
        new GlFlight(new Report(r.Plan),eglGetProcAddress,_=>{},320).CheckContinuation();
        Console.WriteLine("GL resumed after injected warm-up and measured pixel errors");
    }
}
