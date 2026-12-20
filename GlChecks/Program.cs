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
    static void Session(bool edge){
        var plan=new Plan("gpu",120){RenderWidth=1920,GpuMode=2,Flow99=true,Level=1,SingleApi="OpenGL"};
        var report=new Report(plan){GraphicsApi="OpenGL"};
        var frames=new Report(plan){GraphicsApi="OpenGL"};
        var v=report.Results;
        v["dxFlow99"]=1;
        var limits=new GpuThermals(report,GpuPlatform.Mobile,localSaturation:true);
        var channels=limits.CoreReadings=new GpuCoreReadings(report);
        var scene=new GlFlight(frames,eglGetProcAddress,_=>{},320);
        int reads=0,polling=0,overlap=0,edgeReads=0,reviewReads=0,retries=0,bandReads=0;
        double? beforeRestart=null;
        bool dip=false;
        // Only the optional edge run simulates a short high-load plateau.
        // Observe runs on the sensor thread and uses actual render time.
        Sample Observe(){
            Volatile.Write(ref polling,1);
            Thread.Sleep(28);
            double elapsed=v.GetValueOrDefault("renderWallSec");
            int temp=55+(reads++%2);
            if(edge){
                temp=Math.Min(87,55+reads);
                if(elapsed>=5&&!dip){temp=83;dip=true;}
                // First descent, slight cooling and a return while the
                // load meter is still reporting 95%. Keep both dips in
                // the recorded evidence and revalidate the temperature.
                if(elapsed>=8)temp=++edgeReads switch{
                    1=>88,2=>87,3=>86,4 or 5=>87,<=10=>88,_=>86
                };
                // Exercise a mandatory pause then a long guarded return
                // with real GPU fences and a synthetic sensor trace.
                if(elapsed is >=20 and <21)temp=90;
                else if(elapsed is >=21 and <29)temp=84;
            }
            int load=edge&&elapsed<12?(edgeReads is 5 or 6?95:100):61;
            int second=temp;
            // After recovery, reproduce an older skew followed by four
            // clean readings and a one-degree high on both paths.
            if(edge&&elapsed>=40&&reviewReads<9){
                temp=++reviewReads switch {2=>85,5=>86,7=>88,9=>86,_=>87};
                second=reviewReads==2?82:temp;
                load=reviewReads==1?98:100;
            }
            // Same two channel sequences as the field report, with
            // synthetic fresh reads on the monitor thread.
            if(edge&&elapsed>=60&&bandReads<25){
                temp=++bandReads switch {17 or 21 or 22=>88,19 or 23=>86,24=>85,_=>87};
                second=bandReads switch {21=>85,24=>79,_=>temp};
                load=bandReads>=21?95:100;
            }
            var sample=new Sample(0,"",temp,Mhz:936,Load:load){CoreSources=new(temp,second,null)};
            var resolved=channels.Resolve(sample,limits,()=>{
                if(frames.CanSubmitGraphics?.Invoke()==true)
                    throw new Exception("Work allowed during the extra temperature read");
                Thread.Sleep(9);
                return (++retries,reviewReads,bandReads) switch{
                    (1,7,0)=>sample with{Temp=87,CoreSources=new(87,87,null)},
                    (2,9,21)=>sample with{Temp=88,CoreSources=new(88,87,null)},
                    (3,9,24)=>sample with{Temp=79,CoreSources=new(79,79,null)},
                    _=>throw new Exception("Unexpected sensor retry")
                };
            });
            Volatile.Write(ref polling,0);
            return resolved;

        }
        RenderTick Tick(double duty,bool parallel,int n,bool drain,bool extra){
            if(!drain&&Volatile.Read(ref polling)!=0)overlap++;
            if(frames.SingleDraw&&(extra||parallel||duty>=1))throw new Exception("Unbounded batch");
            // The render thread owns the counters. A thermal pause must
            // never enqueue more draws, even if a comparison completes.
            if(!drain&&duty==0){
                double sent=frames.Results.GetValueOrDefault("dxPacedDrawsSent");
                beforeRestart??=sent;
                if(beforeRestart!=sent)throw new Exception("Work during pause");
            }
            return scene.Pump(duty,parallel,n,drain,extra);
        }
        new Engine(report,_=>{},()=>{},limits).Sustained(frames,Observe,Tick,scene.Warmup);
        report.Finish("diagnostic","Mesa test with simulated telemetry");
        if(edge){
            var review=report.Samples.Single(x=>x.Dispatch?.Reason=="continuous");
            if(v.GetValueOrDefault("dxContinuousReviews")!=1||
                review.Dispatch is not {Duty:1,Overlap:true}||review.GpuCooling)
                throw new Exception("Unnecessary break during stable temperature review");
            var steps=report.Samples.Where(x=>x.Dispatch?.Reason is "taper" or "balance").Select(x=>x.Dispatch!.Duty);
            var reviewed=report.Samples.Where(x=>x.CoreSources?.BeforeRetry!=null).ToArray();
            if(retries!=3||v.GetValueOrDefault("dxReviewedSteps")!=2||
                v.GetValueOrDefault("dxFastReturns")<1||v.GetValueOrDefault("dxConfirmedCooling")!=1||
                v.GetValueOrDefault("dxReviewReadSec")<=0||reviewed.Length!=3||
                reviewed[0] is not {Temp:88,CoreSources:{Lhm:87},Dispatch:{Duty:.95,Overlap:false}}||
                reviewed[1] is not {Temp:88,CoreSources:{Lhm:88},Dispatch:{Duty:.95,Overlap:false}}||
                reviewed[2] is not {Temp:85,CoreSources:{Lhm:79},Dispatch:{Duty:<=.95,Overlap:false}})
                throw new Exception("Extra temperature read or retained peak missing");
            if(v.GetValueOrDefault("dxThermalReturns")!=2||
                !steps.SequenceEqual(new[]{.95,.95,.90,.85,.85,.85,.95,.95,.95,.90})||v.GetValueOrDefault("dxBalanceSamples")!=2)
                throw new Exception("Incorrect ramp "+string.Join(",",steps));
            if(v.GetValueOrDefault("dxTaperSamples")!=8||v["dxTaperSec"] is <=0 or >1.32||
               v["dx99LongestSec"] is <8 or >9.5||v["dx99Sec"]<=v["dx99LongestSec"]||
               v["dx99Sec"]>=19||v["dxFullSleepSec"]!=0)
                throw new Exception("Taper was not isolated from load evidence");
            if(beforeRestart==null||v.GetValueOrDefault("dxPacedDrawsSent")<=beforeRestart||v["dxProtectSleepSec"]<=0||
               v["dxStressDraws"]<v["dxPacedDrawsSent"]||v["dxRestEvents"]<1)
                throw new Exception("Missing thermal stop or paced draws");
            Console.WriteLine($"Paced draws sent {v["dxPacedDrawsSent"]}, protected wait {v["dxProtectSleepSec"]} s");
            Console.WriteLine($"Taper samples {v["dxTaperSamples"]}, seconds {v["dxTaperSec"]}");
        }else if(v["dx99RequestedSec"] is <119 or >120||v["dx99LongestSec"]!=0||v["dxNoWorkSleepSec"]!=0)
            throw new Exception("Unexpected pacing on steady readings");
        // The simulated 90 °C hold must break the continuous evidence
        // window. Neither the pause nor its boundary intervals earn time.
        double observed=v["dxObservedSec"];
        if(edge ? observed is <117 or >=119.5 : observed!=120)
            throw new Exception($"Invalid load evidence duration {observed}");
        if(v["dxErrors"]!=0||v["dxFrames"]<60||v["dxQueueDepth"]>2||
           v["dxPixels"]!=v["dxFrames"]*1920*1080||v["sceneFrames"]!=v["dxFrames"]*2||overlap==0)
            throw new Exception("Sensor, queue or timing evidence mismatch");
        Console.WriteLine($"Mesa 120 s, {v["dxFrames"]} checked pairs, {v["dxStressDraws"]} other draws, {overlap} concurrent calls, {observed} s evidence, {v["dxNoWorkSleepSec"]} s idle, {v["dx99LongestSec"]} s measured at target");
    }
    static void Main(string[] args){
        nint d=eglGetDisplay(0),cfg=0;int found=0;
        int* attrs=stackalloc int[]{0x3033,1,0x3040,8,0x3038};
        if(eglInitialize(d,null,null)==0||eglBindAPI(0x30a2)==0||
           eglChooseConfig(d,attrs,&cfg,1,&found)==0||found!=1)throw new Exception("No EGL context");
        nint context=eglCreateContext(d,cfg,0,null);
        if(context==0||eglMakeCurrent(d,0,0,context)==0)throw new Exception("No GL context");
        if(args is ["--session"] or ["--edge"]){Session(args[0]=="--edge");return;}
        var r=new Report(new Plan("gpu",120){RenderWidth=640,GpuMode=2,Flow99=true,Level=1});
        foreach(string key in new[]{"dxNoWorkSleepSec","dxFullSleepSec","dxBudgetSleepSec","dxProtectSleepSec","dxVerifierSleepSec","dxQueuedPollSec"})r.Results[key]=0;
        int previews=0;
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
    }
}
