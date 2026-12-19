using ByteBridge;
static class DxOnlyTests {
    public static void Run(){
        var plan=new Plan("gpu",600){Flow99=true,Level=1,GpuMode=2,RenderWidth=1920};
        if(!plan.Valid()||!plan.DxOnly||(plan with{Flow99=false}).Valid()||
           (plan with{Write=true}).Valid()||(plan with{RenderWidth=640}).Valid())
            throw new Exception("Invalid DX11 scope");
        var r=new Report(plan);
        r.Results["dxFlow99"]=1;
        r.Results["dxWarmupSec"]=45;
        for(int i=0;i<=645;i++)r.Samples.Add(new(i,i<45?"gpuWarmup":"render",64,Load:99,Mhz:738));
        r.Elapsed=645;
        if(!GpuTiming.Complete(r)||!GpuLoadEvidence.ProfileReached(r)||r.Results["dx99LongestSec"]!=600)
            throw new Exception("Full DX11 window");
        r.Samples[345]=r.Samples[345] with{GpuCooling=true};
        if(GpuLoadEvidence.ProfileReached(r)||r.Results["dx99LongestSec"]!=299)throw new Exception("Cooling gap");
        r.Finish("diagnostic","DX11");
        if(r.Results["dx99Sec"]!=598||r.Results.ContainsKey("vramSec"))throw new Exception("DX11 measurements");
        var start=new Report(plan);
        start.Results["dxFlow99"]=1;
        var guard=new GpuThermals(start,GpuPlatform.Mobile,localSaturation:true);
        int warm=0;
        var engine=new Engine(start,_=>{},()=>{},guard);
        try{
            engine.DirectXOnly(()=>new(0,"",55,Mhz:738,Load:95),(_,_,_,_,_)=>throw new Exception("early render"),
                (_,_,_,_)=>{warm++;throw new OperationCanceledException();});
            throw new Exception("did not stop");
        }catch(OperationCanceledException){}
        if(warm!=1||start.Samples[^1].Phase!="gpuWarmup")throw new Exception("warmup first");
        Console.WriteLine("DX11-only start, cancel, measured 600 seconds and cooling gap passed");
    }
}
