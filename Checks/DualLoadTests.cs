using ByteBridge;
using System.Text.Json;

static class DualLoadTests {
    static void Check(bool ok,string cause){
        if(!ok)throw new Exception("Dual load · "+cause);
    }

    // The exported dashboard accumulates a gap for the whole UI interval.
    // The measurement clock must lose only the intervals around the lost poll.
    static Report Cycle(int duration,int level,int mode,Func<int,double?> load,bool gaps){
        var parent=new Report(new Plan("gpu",duration){Level=level,GpuMode=mode,RenderWidth=1920}){
            Elapsed=duration+10,GlSamples=[]
        };
        var v=parent.Results;
        v["dualApi"]=1;v["stopC"]=v["gpuTrackedStopC"]=100;
        v["gpuEmergencyC"]=105;v["glExtensionSec"]=610;
        parent.Samples.Add(new(0,"idle",50,Load:0));
        parent.Samples.Add(new(1,"vram",66,Load:80));
        foreach(bool gl in new[]{false,true}){
            int seconds=gl?600:duration/2;
            var api=new Report(DualEvidence.Window(parent.Plan,seconds)){
                GraphicsApi=gl?"OpenGL":"DirectX 11",Elapsed=seconds+10
            };
            var a=api.Results;
            a["dxWarmupSec"]=10;a["dxFlow99"]=1;a["stopC"]=100;
            a["renderSec"]=seconds;a["dxErrors"]=0;a["dxFrames"]=600;
            a["dxPixels"]=600d*1920*1080;a["dxPairsVerified"]=a["glProbePassed"]=1;
            var rows=gl?parent.GlSamples!:parent.Samples;
            double offset=gl?duration*.8+10:duration*.3;
            if(gl)rows.Add(new(offset,"handoff",70,Load:0));
            api.Samples.Add(new(0,"gpuWarmup",61,Load:20));
            bool pending=false;
            for(int i=0;i<=seconds*10;i++){
                var point=new Sample(10+i*.1,"render",82,Load:gl?100:load(i)){
                    GpuTelemetryGap=gaps&&i%1500<300&&i%10==1
                };
                api.Samples.Add(point);
                pending|=point.GpuTelemetryGap;
                if(i%10==0){
                    rows.Add(point with{Sec=offset+point.Sec,GpuTelemetryGap=pending});
                    pending=false;
                }
            }
            api.Finish("diagnostic","test");
            DualEvidence.Merge(parent,api,offset);
        }
        parent.Finish("completed","test");
        return parent;
    }
    public static void Run(){
        foreach(var (duration,level) in new[]{(1200,1),(1800,0),(2700,2),(5400,3)})
        foreach(int mode in new[]{2,3}){
            var r=Cycle(duration,level,mode,i=>i==3?80:100,true);
            var v=r.Results;
            Check(r.State=="completed",r.Reason);
            Check(GpuLoadEvidence.ProfileReached(r)&&GpuLoadEvidence.Sustained(r),"repeat grading");
            Check(v["dxObservedSec"]==duration/2*.96&&v["dxObservedSec"]==r.GpuTelemetry!.ObservedSec,"coverage");
            Check(v["dxProfileSec"]==(mode==2?v["dxObservedSec"]:v["dxHighSec"]),"outer profile");
            Check(v["dxHighSec"]==Math.Round(v["dxObservedSec"]-.2,2)&&v["dx99Sec"]==v["dxHighSec"],"brief real drop");
            Check(v["glObservedSec"]==576&&v["glHighSec"]==576&&v["gl99Sec"]==576,"GL full stream");
            Check(r.GlTelemetry!.LoadPoints!.Length==6001&&r.GpuTelemetry!.LoadPoints!.Length==duration*5+1,"full trace");
            Check(r.Samples.Count==duration/2+3,"unchanged chart");
        }
        var weak=Cycle(1200,1,2,i=>i<2000?75:100,false);
        Check(weak.State=="incomplete"&&weak.Reason.Contains("DirectX 11")&&weak.Reason.Contains("400 с")&&
            weak.Reason.Contains("480 с")&&!weak.Reason.Contains("OpenGL"),"low high-load duration");
        var missing=Cycle(1200,1,2,i=>i<1000?null:100,false);
        Check(missing.State=="incomplete"&&missing.Reason.Contains("500 с")&&missing.Reason.Contains("539"),"lost sensor "+missing.Reason);
        var never=Cycle(1200,1,2,_=>null,false);
        Check(never.State=="incomplete"&&!never.Results.ContainsKey("dxObservedSec"),"no invented evidence");
        var broken=Cycle(1200,1,2,i=>i%500==0?0:100,false);
        Check(broken.State=="incomplete"&&broken.Reason.Contains("подряд")&&broken.Results["dxLongestHighSec"]==49.8,"zero breaks streak");
        var ok=Cycle(1200,1,2,_=>100,true);
        var bad=new Dictionary<string,double>(ok.Results){["glObservedSec"]=510,["glHighSec"]=420,["glLongestHighSec"]=47};
        var reason=DualEvidence.Missing(bad)!;
        Check(reason.Contains("OpenGL")&&reason.Contains("510")&&reason.Contains("420")&&reason.Contains("47"),"multiple GL reasons");
        Console.WriteLine("Full-stream DX and GL, 4 durations, 2 profiles, real dips, gaps and reasons passed");
    }
    public static void Replay(string path){
        using var doc=JsonDocument.Parse(File.ReadAllBytes(path));
        var json=doc.RootElement;
        var report=new Report(json.GetProperty("plan").Deserialize<Plan>(Wire.Opt)!);
        foreach(var pair in json.GetProperty("results").EnumerateObject())report.Results[pair.Name]=pair.Value.GetDouble();
        report.Samples.AddRange(json.GetProperty("samples").Deserialize<Sample[]>(Wire.Opt)!);
        GpuLoadEvidence.Summarize(report);
        Console.WriteLine(DualEvidence.Missing(report.Results));
        Console.WriteLine("Original DX observed: "+json.GetProperty("gpuTelemetry").GetProperty("observedSec"));
        Console.WriteLine("Old JSON lacks exact high-load intervals. No regrading.");
    }
}
