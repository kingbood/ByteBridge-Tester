using ByteBridge;

static class Beta116EvidenceTests {
    public static void Run(){
        static void Check(bool ok,string label){
            if(!ok)throw new Exception("Beta 1.0.16 GPU load evidence: "+label);
        }
        var plan=new Plan("gpu",120){Flow99=true,Level=1,GpuMode=2,RenderWidth=1920};
        foreach(var api in new[]{"DirectX 11","OpenGL"}){
            var r=new Report(plan with{SingleApi=api}){GraphicsApi=api};
            var v=r.Results;
            v["dxFlow99"]=1;
            v["dxWarmupSec"]=10;
            v["dx99RequestedSec"]=120;
            r.Samples.Add(new(9,"gpuWarmup",61,Load:100));
            for(int i=0;i<=120;i++)r.Samples.Add(new(10+i,"render",61,Load:i<60?100:95));
            Check(GpuLoadEvidence.ProfileReached(r)&&v["dxTargetMin"]==95&&v["dx95Sec"]==120&&
                v["dx95LongestSec"]==120&&v["dxProfileSec"]==120&&v["dxTargetSec"]==120&&
                v["dx99Sec"]==59&&v["dx99LongestSec"]==59,api+" separate thresholds");
            var middle=r.Samples[61];
            foreach(var bad in new[]{middle with{Load=94.99},middle with{Load=null},
                middle with{Load=101},middle with{GpuCooling=true},middle with{Phase="idle"}}){
                r.Samples[61]=bad;
                Check(!GpuLoadEvidence.ProfileReached(r)&&v["dx95Sec"]==118&&v["dx95LongestSec"]==59,
                    api+" no credit across dips, gaps or cooling");
            }
            r.Samples[61]=middle;
            r.Samples[1]=r.Samples[1] with{Sec=GpuTiming.RenderStamp(r,10.0002)};
            Check(!GpuLoadEvidence.ProfileReached(r)&&v["dx95LongestSec"]==119.99,api+" late start");
            r.Samples[1]=r.Samples[1] with{Sec=9.998};
            r.Samples[^1]=r.Samples[^1] with{Sec=GpuTiming.RenderStamp(r,129.9998)};
            Check(!GpuLoadEvidence.ProfileReached(r)&&v["dx95LongestSec"]==119.99,api+" early finish");
            r.Samples[^1]=r.Samples[^1] with{Sec=130.02};
            Check(GpuLoadEvidence.ProfileReached(r)&&v["dx95Sec"]==120,api+" clip both boundaries");
            v.Remove("dxFlow99");
            Check(!GpuLoadEvidence.ProfileReached(r)&&!v.ContainsKey("dx95Sec"),api+" missing preflight");
            v["dxFlow99"]=1;
            r.Samples.RemoveRange(61,2);
            Check(!GpuLoadEvidence.ProfileReached(r)&&v["dx95Sec"]==117&&v["dx95LongestSec"]==59,
                api+" no bridge across three seconds");
            r.Samples.Clear();
            Check(!GpuLoadEvidence.ProfileReached(r)&&!v.ContainsKey("dx95Sec")&&
                !v.ContainsKey("dx95LongestSec")&&v["dxTargetMin"]==95,api+" no stale evidence");
        }
        var legacy=new Report(plan with{Seconds=600});
        legacy.Results["dxFlow99"]=1;
        legacy.Results["dxWarmupSec"]=10;
        for(int i=0;i<=600;i++)legacy.Samples.Add(new(10+i,"render",61,Load:98));
        Check(!GpuLoadEvidence.ProfileReached(legacy)&&legacy.Results["dxTargetSec"]==0&&
            !legacy.Results.ContainsKey("dx95Sec"),"ten-minute profile still requires 99%");
        Console.WriteLine("Beta 1.0.16 independent 95% and 99% measured time and continuity passed");
    }
}
