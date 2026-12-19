using ByteBridge;
using System.Text.Json;

static class GpuTimingTests {
    public static void Run(){
        void Require(bool ok,string message){
            if(!ok)throw new Exception("GPU timing: "+message);
        }
        var plan=Laptop.Plans(1,"ssd",2)[^1];
        var now=DateTimeOffset.UtcNow;
        var point=new TestProgress(plan,"GPU",now.AddHours(-1),now,929.38,30,new(){["dxWarmupSec"]=59.38},
            [new(370,"gpuWarmup",58,Load:40),new(929,"render",61,Load:77)],null);
        var resumed=new Report(plan);
        point.Apply(resumed,"GPU",now);
        Require(resumed.Elapsed==929.38&&GpuTiming.Warmup(resumed)==59.38,"checkpoint offset");
        Require(!(point with{Seconds=929.39}).WithinWindow(),"mandatory replay of last 90 seconds");
        Require(!(point with{Seconds=370}).WithinWindow(),"warm-up cannot exceed active time");
        Require((point with{Seconds=370,Values=new(){["dxWarmupSec"]=10}}).WithinWindow(),"checkpoint mid warm-up");
        Require((point with{Seconds=419.371}).WithinWindow()&&!(point with{Seconds=419.369}).WithinWindow(),"ceil-to-centisecond transition only");
        Require(!(point with{Values=new(){["dxWarmupSec"]=60.01}}).WithinWindow(),"max extension");
        Require(!(point with{Values=new()}).WithinWindow(),"no extension for legacy runs");
        Require(GpuTiming.Maximum(plan)==1260&&GpuTiming.Maximum(new("cpu",900))==900,"watchdog cap");
        Require(GpuTiming.Maximum(new("gpu",0){DxProbe=true})==0,"diagnostic timeout unchanged");

        Report Cycle(double elapsed){
            var r=new Report(plan){Elapsed=elapsed};
            r.Results["dxWarmupSec"]=12.34;
            r.Samples.Add(new(365,"gpuWarmup",61,Load:22,Rate:1000));
            for(int i=0;i<600;i++)r.Samples.Add(new(372.34+i,"render",62,Load:80));
            r.Samples.Add(new(1209,"bench",62,Rate:19));
            r.Finish("completed","");
            return r;
        }
        var full=Cycle(1212.34);
        Require(full.State=="completed"&&full.Results["dxLoad"]==80&&full.Results["minute21"]==62,"clock and extra temperature bin");
        Require(Cycle(1212.339).State=="incomplete"&&Cycle(1215.35).State=="incomplete","truncated and overlong cycles");
        var missing=Cycle(1212.34);
        missing.Results.Remove("dxWarmupSec");
        Require(!GpuTiming.Complete(missing),"unmarked warm-up");
        var raw=JsonSerializer.SerializeToElement(full,Wire.Opt);
        Require(Laptop.Passed(plan,raw),"notebook accepts measured duration");
        var stage=JsonSerializer.SerializeToElement(PagesJob.LaptopStage(raw),Wire.Opt);
        Require(stage.GetProperty("seconds").GetInt32()==1200&&stage.GetProperty("elapsed").GetDouble()==1212.34&&
            stage.GetProperty("values").GetProperty("dxWarmupSec").GetDouble()==12.34&&
            stage.GetProperty("peaks").GetProperty("rate").GetInt32()==19,"laptop handoff excludes warm-up rate");
        full.Elapsed=1200;
        Require(!Laptop.Passed(plan,JsonSerializer.SerializeToElement(full,Wire.Opt)),"truncated notebook stage");
        var scenario=plan with{Scenario=true,Level=0};
        JsonElement Done(double elapsed,double dxWarmupSec)=>JsonSerializer.SerializeToElement(new{
            plan=scenario,state="completed",severity="ok",errors=0,elapsed,results=new{dxWarmupSec}},Wire.Opt);
        Require(TestScenario.Passed(scenario,Done(1260,60))&&!TestScenario.Passed(scenario,Done(1200,60))&&
            !TestScenario.Passed(scenario,Done(1261,61)),"scenario duration guard");
        var legacy=new Report(new Plan("gpu",1800)){Elapsed=1800};
        legacy.Samples.Add(new(1800,"bench",59));
        Diagnostics.Summarize(legacy);
        Require(legacy.Results["minute30"]==59&&!legacy.Results.ContainsKey("minute31"),"legacy final minute");
        legacy.Results["dxWarmupSec"]=60;
        legacy.Samples.Add(new(1860,"bench",65));
        Diagnostics.Summarize(legacy);
        Require(legacy.Results["minute31"]==65,"chronological minute 31");
        Console.WriteLine("GPU warm-up, recovery, timeout and passport duration checks passed");
    }
}
