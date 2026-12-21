using ByteBridge;
using System.Text.Json;

static class ScenarioTests {
    public static async Task Run(){
        int checks=0;
        void Require(bool good) {
            if(!good)throw new Exception("Scenario guard #"+checks);
            checks++;
        }
        var cpu=new {kind="cpu",seconds=120,cpuProfile="auto",cpuThreads=0};
        var gpu=new {kind="gpu",seconds=1800,gpuMode=2,renderWidth=1920};
        var both=new {kind="gpu",seconds=60,combined=true};
        var ram=new {kind="ram",seconds=300};
        TestScenario? Parse(object?[] plans,int restSeconds=60,bool local=true,bool consent=true,bool share=false,bool combinedConsent=false)=>
            TestScenario.Parse(JsonSerializer.SerializeToElement(new{plans,restSeconds,consent,share,combinedConsent}),local);
        Require(Parse([cpu,ram,gpu])?.Duration==2400);
        // 3540 s on paper would exceed the 1 h limit with two warm-ups.
        var shorter=gpu with{seconds=1200};
        Require(Parse([cpu with{seconds=900},shorter,shorter],120)==null);
        Require(Parse([both],combinedConsent:true)==null);
        Require(Parse([both])==null&&Parse([both,both],combinedConsent:true)==null);
        Require(Parse([cpu],local:false)==null&&Parse([cpu],share:true)==null&&Parse([cpu],consent:false)==null);
        Require(Parse([])==null&&Parse([null])==null&&Parse([cpu],0)==null&&Parse([cpu],31)==null);
        Require(Parse([gpu,gpu])==null&&Parse([cpu,cpu,cpu,cpu,cpu,cpu,cpu])==null);
        Require(Parse([new{kind="ssd",seconds=60,write=true}])==null);
        Require(Parse([new{kind="hdd",seconds=3600,extended=true}])==null);
        Require(Parse([new{kind="gpu",seconds=0,dxProbe=true}])==null);
        Require(Parse([new{kind="mb",seconds=0,stopC=120}])==null);
        Require(Parse([cpu with {cpuThreads=CpuProfiles.MaxThreads+1}])==null&&Parse([cpu with {cpuProfile="overclock"}])==null);
        foreach(int width in Plan.RenderWidths)
            Require((Parse([gpu with{renderWidth=width}])!=null)==Plan.SelectableRenderWidths.Contains(width));
        Require(Parse([gpu with{renderWidth=4096}])==null&&Parse([gpu with{gpuMode=4}])==null);
        Require(!new Plan("cpu",120){CpuProfile="fpu"}.Valid()&&!new Plan("gpu",1200){LocalSensors=true}.Valid());
        Require(!Wire.Json(new Plan("cpu",120)).Contains("cpuProfile")&&!Wire.Json(new Plan("gpu",1200)).Contains("scenario"));
        var sequence=Parse([cpu,ram,gpu],30)!;
        var gpuPlan=sequence.Plans[^1];
        var noted=new Report(gpuPlan){Elapsed=gpuPlan.Seconds};
        for(int t=540;t<1440;t++)noted.Samples.Add(new Sample(t,"render",55,Load:75));
        noted.Results["thermalFlags"]=1;
        noted.Results["slowdownFlags"]=1;
        GpuWarnings.ObservePower(noted,false);
        noted.Finish("completed","fixture");
        Require(noted.Severity=="warning"&&TestScenario.Passed(gpuPlan,JsonSerializer.SerializeToElement(noted,Wire.Opt)));
        noted.Results["computeErrors"]=1;
        Require(!TestScenario.Passed(gpuPlan,JsonSerializer.SerializeToElement(noted,Wire.Opt)));
        foreach(var mode in new[]{"complete","critical","fault","incomplete","cancel","cooldown","power","sensor","wrong","timeout"}){
            var calls=new List<string>();
            using var cancel=new CancellationTokenSource();
            try {
                bool passed=await sequence.Execute((i,p)=>{
                    calls.Add(p.Kind);
                    if(mode=="timeout")throw new TimeoutException();
                    if(mode=="cancel")cancel.Cancel();
                    var r=new Report(mode=="wrong"?new Plan("mb",0):p);
                    if(mode=="sensor")r.Results["sensorLosses"]=1;
                    if(p.Kind=="gpu" && mode=="complete")
                        for(int t=540;t<1440;t++)r.Samples.Add(new Sample(t,"render",55,Load:75));
                    r.Finish(mode switch {"fault"=>"fault","power" or "incomplete"=>"incomplete",_=>"completed"},"fixture",mode=="critical");
                    return Task.FromResult(JsonSerializer.SerializeToElement(r,Wire.Opt));
                },(index,seconds,token)=>{
                    Require(seconds==30&&token==cancel.Token);
                    calls.Add("rest");
                    if(mode=="cooldown")cancel.Cancel();
                    return Task.CompletedTask;
                },cancel.Token);
                Require(passed==(mode=="complete"));
            } catch(OperationCanceledException) when(mode is "cancel" or "cooldown") {}
            catch(TimeoutException) when(mode=="timeout") {}
            Require(string.Join(',',calls)==(mode=="complete"?"cpu,rest,ram,rest,gpu":mode=="cooldown"?"cpu,rest":"cpu"));
        }
        Console.WriteLine($"{checks} scenario checks passed, including fail-stop, cancellation and rest");
    }
}
