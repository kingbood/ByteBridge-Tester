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
        int reads=0,polling=0,overlap=0,retries=0,plateauPairs=0;
        bool skew=false,fall=false,paused=false,resumed=false;
        Sample Observe(){
            Volatile.Write(ref polling,1);
            Thread.Sleep(28);
            double elapsed=v.GetValueOrDefault("renderWallSec");
            int temp=55+(reads++%2),load=61,mhz=936;
            if(edge){
                temp=Math.Min(87,55+reads);
                // Simulate gradual clock changes before and during a long
                // thermal ceiling. These are readings, not a GPU benchmark.
                if(elapsed>=6)mhz=900;
                if(elapsed>=8)mhz=888;
                if(elapsed is >=8 and <15)temp=88;
                if(elapsed is >=15 and <16)temp=89;
                if(elapsed is >=20 and <21)temp=90;
                else if(elapsed is >=21 and <29)temp=84;
                if(elapsed<12)load=elapsed is >=7 and <9?95:100;
            }
            int second=temp;
            bool falling=edge&&elapsed>=10&&!fall;
            if(falling){fall=true;second=85;}
            if(edge&&elapsed>=40&&!skew){skew=true;temp=83;second=78;}
            var sample=new Sample(0,"",temp,Mhz:mhz,Load:load){CoreSources=new(temp,second,null)};
            var resolved=channels.Resolve(sample,limits,()=>{
                if(frames.CanSubmitGraphics?.Invoke()==true)
                    throw new Exception("Work allowed during the extra temperature read");
                Thread.Sleep(9);
                retries++;
                if(falling)return sample with{Temp=85,CoreSources=new(85,85,null)};
                if(temp==83&&second==78)return sample with{CoreSources=new(83,83,null)};
                throw new Exception("Unexpected sensor retry");
            });
            Volatile.Write(ref polling,0);
            return resolved;

        }
        RenderTick Tick(double duty,bool parallel,int n,bool drain,bool extra){
            if(!drain&&Volatile.Read(ref polling)!=0)overlap++;
            if(frames.SingleDraw||duty<1&&(extra||parallel))throw new Exception("Invalid queue");
            double sent=frames.Results.GetValueOrDefault("dxPacedDrawsSent");
            var tick=scene.Pump(duty,parallel,n,drain,extra);
            if(!drain&&duty==0){
                paused=true;
                if(sent!=frames.Results.GetValueOrDefault("dxPacedDrawsSent"))
                    throw new Exception("Work during pause");
            }
            if(tick.Verified&&duty==.95)plateauPairs++;
            if(paused&&duty==1&&tick.Verified)resumed=true;
            return tick;
        }
        new Engine(report,_=>{},()=>{},limits).Sustained(frames,Observe,Tick,scene.Warmup);
        report.Finish("diagnostic","Mesa test with simulated telemetry");
        double permits=v["dxUnpacedSec"]+v["dxSafetyLimitedSec"]+v["dxSafetyHeldSec"];
        if(v["dxGovernorVersion"]!=17||permits is <117 or >120.001||v["dx99RequestedSec"]!=v["dxUnpacedSec"])
            throw new Exception($"Invalid grant accounting {permits}");
        if(edge){
            var reviewed=report.Samples.Where(x=>x.CoreSources?.BeforeRetry!=null).ToArray();
            if(retries!=2||v.GetValueOrDefault("dxReviewReadSec")<=0||reviewed.Length!=2||
                reviewed[0] is not {Temp:88,CoreSources:{Lhm:85},Dispatch:{Duty:.95,Overlap:false}}||
                reviewed[1] is not {Temp:83,CoreSources:{Nvml:83}})
                throw new Exception("Extra temperature read or retained peak missing");
            var measurement=report.Samples.Where(x=>x.Phase=="render").ToArray();
            if(plateauPairs<2||!measurement.Any(x=>x is {Temp:89,Dispatch:{Duty:<=.25}})||
               !measurement.Any(x=>x is {Temp:90,Dispatch:{Duty:0}})||
               !measurement.Any(x=>x is {Temp:84,Dispatch:{Duty:1}})||
               !paused||!resumed||v["dxProtectSleepSec"]<=0||v["dxRestEvents"]<1||
               v["dxSafetyLimitedSec"]<6||v["dxSafetyHeldSec"]<.5)
                throw new Exception($"Missing protection, verification or restart. Plateau pairs {plateauPairs}");
            if(v["dx95LongestSec"] is <11 or >13||v["dx99LongestSec"] is <6 or >8||
               v["dx99Sec"]<=v["dx99LongestSec"]||v["dx99Sec"]>=11)
                throw new Exception("Command mistaken for actual load");
            Console.WriteLine($"Checked {plateauPairs} pairs under the ceiling, {v["dxSafetyHeldSec"]} s on hold, {retries} sensor retries");
        }else if(v["dxUnpacedSec"] is <119 or >120||v["dx95Sec"]!=0||v["dx99LongestSec"]!=0||
                 v["dxSafetyHeldSec"]!=0||v["dxSafetyLimitedSec"]!=0||v["dxNoWorkSleepSec"]!=0)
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
