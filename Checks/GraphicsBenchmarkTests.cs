using ByteBridge;
static class GraphicsBenchmarkTests {
    public static void Run(){
        void Require(bool ok,string field){
            if(!ok)throw new Exception("GPU MVP: "+field);
        }
        var plan=new Plan("gpu",1200){GpuMode=2,RenderWidth=1920};
        Report Cycle(double load=75){
            var r=new Report(plan);
            var m=r.Results;
            m["gpuProof"]=1;m["gpuShared"]=0;m["vramTotalMiB"]=2048;
            m["vramBufferMiB"]=1344;m["vramSegments"]=84;m["vramRounds"]=24;
            m["vramInitialRounds"]=m["vramWarmRounds"]=12;
            m["vramErrors"]=m["computeErrors"]=m["integerErrors"]=m["gpuPreflightErrors"]=m["dxErrors"]=0;
            m["dxFrames"]=600;m["sceneFrames"]=1200;m["dxPixels"]=600d*1920*1080;
            m["integerRuns"]=8;m["checkedGflops"]=50;
            var scene=new GraphicsBenchmark(r);
            for(int i=0;i<601;i++){
                double t=1168+i*.05;
                scene.Step(t,n=>{Require(n==i+1,"scene sequence");return .01;},()=>t+.05);
            }
            Require(m["gfxPairs"]==600&&m["gfxSec"]==30&&m["gfxFps"]==40&&m["dxFrames"]==600,"independent clocks");
            for(int i=0;i<600;i++)r.Samples.Add(new(360+i,"render",62,Load:load,Mhz:800));
            return r;
        }
        var good=Cycle();good.Finish("completed","");
        Require(good.State=="completed"&&good.Results["vramCoveragePct"]==65.62&&
            good.Results["dxProfileSec"]==599&&good.Results["mhzBin0"]%8192==800,"complete standard");
        var low=Cycle(32.61);low.Finish("completed","");
        Require(low.State=="incomplete"&&low.Results["dxProfileSec"]==0,"GT 720M load regression");
        foreach(var (key,value) in new (string,double)[]{("gfxSec",29.9),("gfxPairs",29),("gfxErrors",1),
            ("sensorLosses",1),("thermalFlags",1),("vramErrors",1),("vramTotalMiB",4096),("sceneFrames",1202)}){
            var r=Cycle();r.Results[key]=value;r.Finish("completed","");
            Require(r.State=="incomplete",key);
        }
        var stopped=Cycle();stopped.Finish("incomplete","Температура",true);
        Require(stopped.State=="incomplete"&&stopped.Errors==0,"protection without hardware verdict");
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
