using ByteBridge;
static class DualTests {
    public static void Run(){
        GpuRestTests.Run();
        GpuAgreementTests.Run();
        void Require(bool ok){if(!ok)throw new Exception("Dual graphics evidence");}
        foreach(int duration in new[]{1200,1800,2700,5400})
        foreach(int width in Plan.SelectableRenderWidths){
            var p=new Plan("gpu",duration){GpuMode=2,RenderWidth=width,Level=duration switch{1200=>1,2700=>2,5400=>3,_=>0}};
            Require(p.Valid()&&DualEvidence.Eligible(new(p)));
            foreach(int seconds in new[]{duration/2,600}){
                var plan=DualEvidence.Window(p,seconds);
                Require(plan.Valid()&&plan.FixedFlow&&plan.Width==width);
                foreach(var platform in new[]{GpuPlatform.Mobile,GpuPlatform.Desktop,GpuPlatform.Unknown}){
                    var limits=new GpuThermals(new(plan),platform,warning:89,localSaturation:true);
                    Require(limits.Core<89&&limits.TrackedStopC<=limits.Core);
                }
            }
        }
        var values=new Dictionary<string,double>{{"dualApi",1},{"glVerified",1},{"glFrames",946},{"glLoad",99.99},
            {"glObservedSec",599.77},{"glHighSec",599.77},{"glLongestHighSec",501},{"glSec",600},{"glErrors",0},
            {"glPeakC",88},{"glStopC",100},{"renderSec",600},{"dxObservedSec",599},{"dxHighSec",599},{"dxLongestHighSec",372},{"glExtensionSec",609}};
        Require(DualEvidence.Complete(values));
        var hot=new Dictionary<string,double>(values){{"gpuEmergencyC",105},{"gpuTrackedStopC",100},
            {"computeStopC",100},{"computePeakC",88},{"dxStopC",100}};
        Require(DualEvidence.Complete(hot));
        Require(DualEvidence.Complete(new(hot){{"gpuRestPlanSec",60},{"gpuRestSec",60}}));
        Require(!DualEvidence.Complete(new(hot){{"gpuRestPlanSec",60},{"gpuRestSec",59}}));
        foreach(var (key,value) in new Dictionary<string,double>{{"computePeakC",100},{"computeStopC",101},{"gpuEmergencyC",100},{"dxStopC",90}})
            Require(!DualEvidence.Complete(new(hot){[key]=value}));
        foreach(var k in values.Keys)Require(!DualEvidence.Complete(values.Where(x=>x.Key!=k).ToDictionary()));
        foreach(var (k,n) in new Dictionary<string,double>{{"glErrors",1},{"glPeakC",100},{"glHighSec",479},{"glLongestHighSec",59},{"dxHighSec",5},{"glSec",599}})
            Require(!DualEvidence.Complete(new(values){[k]=n}));
        Console.WriteLine("Dual evidence, resolution, device limits and incomplete runs passed");
    }
}
