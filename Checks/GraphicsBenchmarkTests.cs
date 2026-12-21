using ByteBridge;
static class GraphicsBenchmarkTests {
    public static void Run(){
        void Require(bool ok,string field){
            if(!ok)throw new Exception("GPU MVP: "+field);
        }
        var plan=new Plan("gpu",1200){GpuMode=2,RenderWidth=1920};
        Report BeforeBenchmark(double load=75){
            var r=new Report(plan);
            var m=r.Results;
            m["gpuProof"]=1;m["gpuShared"]=0;m["vramTotalMiB"]=2048;
            m["vramBufferMiB"]=1344;m["vramSegments"]=84;m["vramRounds"]=24;
            m["vramInitialRounds"]=m["vramWarmRounds"]=12;
            m["vramErrors"]=m["computeErrors"]=m["integerErrors"]=m["gpuPreflightErrors"]=m["dxErrors"]=0;
            m["dxFrames"]=600;m["sceneFrames"]=1200;m["dxPixels"]=600d*1920*1080;
            m["integerRuns"]=8;m["checkedGflops"]=50;
            for(int i=0;i<600;i++)r.Samples.Add(new(360+i,"render",62,Load:load,Mhz:800));
            return r;
        }
        Report Cycle(double load=75){
            var r=BeforeBenchmark(load);
            var m=r.Results;
            var scene=new GraphicsBenchmark(r);
            for(int i=0;i<601;i++){
                double t=1168+i*.05;
                scene.Step(t,n=>{Require(n==i+1,"scene sequence");return .01;},()=>t+.05);
            }
            Require(m["gfxPairs"]==600&&m["gfxSec"]==30&&m["gfxFps"]==40&&m["dxFrames"]==600,"independent clocks");
            return r;
        }
        var good=Cycle();good.Finish("completed","");
        Require(good.State=="completed"&&good.Results["vramCoveragePct"]==65.62&&
            good.Results["dxProfileSec"]==599&&good.Results["mhzBin0"]%8192==800,"complete standard");
        var low=Cycle(32.61);low.Finish("completed","");
        Require(low.State=="incomplete"&&low.Results["dxProfileSec"]==0,"GT 720M load regression");
        foreach(var (key,value) in new (string,double)[]{("gfxSec",29.9),("gfxSec",33.01),("gfxPairs",29),("gfxErrors",1),
            ("sensorLosses",1),("vramErrors",1),("vramTotalMiB",4096),("sceneFrames",1202)}){
            var r=Cycle();r.Results[key]=value;r.Finish("completed","");
            Require(r.State=="incomplete",key);
        }
        foreach(var key in new[]{"thermalFlags","slowdownFlags","gpuPerformanceDrops","gpuLoadMissing","gpuClockMissing","gpuSensorDisagreement"}){
            var warned=Cycle();warned.Results[key]=1;warned.Finish("completed","ok");
            Require(warned.State=="completed"&&warned.Severity=="warning"&&warned.Reason.Contains("предупреждениями"),key);
        }
        var stopped=Cycle();stopped.Finish("incomplete","Температура",true);
        Require(stopped.State=="incomplete"&&stopped.Errors==0,"protection without hardware verdict");
        Report Paced(int count,double last,double observed) {
            var r=BeforeBenchmark();
            var scene=new GraphicsBenchmark(r);
            scene.Observe(1154);
            for(int i=0;i<count;i++){
                double t=1155+i*(last-.1)/(count-1);
                scene.Step(t,n=>{Require(n==i+1,"paced sequence");return .1;},()=>t+.1);
            }
            Require(!scene.Finished&&r.Results["gfxSec"]<30,"no time before actual observation");
            scene.Observe(1155+observed);
            Require(scene.Finished,"deadline observed during cooling");
            scene.Step(1199,_=>throw new Exception("extra pair after deadline"),()=>1200);
            r.Finish("completed","");
            return r;
        }
        var paced=Paced(34,29.49,30.125);
        Require(paced.State=="completed"&&paced.Results["gfxPairs"]==34&&paced.Results["gfxSec"]==30.125&&
            paced.Results["gfxFps"]==Math.Round(68/30.125,2),"GT 720M paced finish with measured clock");
        Require(Paced(29,29.49,30.125).State=="incomplete","too few pairs before deadline");
        Require(Paced(34,26.9,30.125).State=="incomplete","stale pair after long pause");
        var crossing=BeforeBenchmark();
        var window=new GraphicsBenchmark(crossing);
        for(int i=0;i<30;i++)window.Step(i,_=>.5,()=>i==29?30.25:i+.5);
        Require(window.Finished&&crossing.Results["gfxPairs"]==30&&crossing.Results["gfxSec"]==30.25,
            "last comparison crossing deadline counted at completion");
        crossing.Finish("completed","");
        Require(crossing.State=="completed","valid completed pair across deadline");
        var fail=new Report(plan);
        try{new GraphicsBenchmark(fail).Step(0,_=>throw new Stop("cancelled"),()=>1);}
        catch(Stop){}
        Require(!fail.Results.ContainsKey("gfxPairs"),"cancel before verification");
        var t0=DateTimeOffset.UtcNow;
        var checkpoint=new TestProgress(plan,"card",t0,t0,420,1,new(){["fpsBin0"]=12,["dxFrames"]=12},
            [new(419,"render",50,Load:83)],null);
        var resumed=new Report(plan);
        checkpoint.Apply(resumed,"card",t0.AddMinutes(2));
        GpuLoadEvidence.RecordPair(resumed,60.5,600);
        resumed.Samples.Add(new(420,"idle",50));
        resumed.Samples.Add(new(420.5,"render",51,Load:77));
        resumed.Samples.Add(new(421.5,"render",51,Load:77));
        GpuLoadEvidence.Summarize(resumed);
        Require(resumed.Results["fpsBin0"]==12+(1<<17)&&resumed.Results["dxProfileSec"]==1,"pause and resume");
        Console.WriteLine("GPU MVP completion, weak load, protection, VRAM, fixed benchmark, stop and resume passed");
    }
}
