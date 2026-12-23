using ByteBridge;
static class AdvancedGpuTests {
    public static void Run(){
        void Require(bool ok,string name){if(!ok)throw new Exception("GPU · "+name);}
        foreach(bool dx in new[]{true,false})
        foreach(bool rt in new[]{true,false})
        foreach(bool vk in new[]{true,false}){
            var caps=new GraphicsSupport(dx,rt,vk,"","");
            Require(caps.Resolve("auto")== (dx?"dx12":"dx"),"Automatic DirectX");
            foreach(string k in new[]{"dx12","rt","vulkan"}){
                bool expected=k=="dx12"?dx:k=="rt"?dx&&rt:vk;
                Require(caps.ExtraTests().Contains(k)==expected,"sale "+k);
                try{caps.Resolve(k);Require(expected,"explicit "+k);}
                catch(Stop){Require(!expected,"supported mode blocked");}
            }
        }
        foreach(string test in new[]{"auto","dx12","vulkan","rt"}){
            var p=new Plan("gpu",60){GpuMode=1,RenderWidth=test=="auto"?1920:0,LocalGpu=test};
            Require(p.Valid()&&p.Isolated,"standalone request");
            Require(!(p with{Level=1}).Valid()&&!(p with{VramPercent=80}).Valid()&&!(p with{Seconds=59}).Valid(),"invalid request");
        }
        foreach(string test in new[]{"dx","dx12","gl","auto"}){
            var local=new Plan("gpu",60){GpuMode=3,RenderWidth=1920,LocalGpu=test};
            foreach(int width in Plan.SelectableRenderWidths)
                Require((local with{RenderWidth=width}).Valid(),"Flow resolution "+test);
            Require(!(local with{RenderWidth=1919}).Valid(),"reject invalid size");
            var safety=new GpuThermals(new Report(local),GpuPlatform.Mobile,warning:94);
            Require(safety.Core<=78,"keep driver margin "+test);
        }
        var report=new Report(new Plan("gpu",1200){Level=1,RenderWidth=1920,GpuMode=2});
        var r=report.Results;
        r["vramTotalMiB"]=2048;r["videoBudgetMiB"]=1691.4;r["gpuShared"]=0;r["vramStepMiB"]=1;
        r["vramBufferMiB"]=r["vramProbeMiB"]=1354;r["vramSegments"]=85;r["vramRequestedMiB"]=1354;
        foreach(int warm in new[]{0,11,12,100}){
            r["vramInitialRounds"]=12;r["vramWarmRounds"]=warm;r["vramRounds"]=12+warm;
            GraphicsInfo.MemoryCoverage(report);
            Require(r["vramInitialCheckedMiB"]==1354&&r["vramWarmCheckedMiB"]==(warm>=12?1354:0),"stage boundaries");
            Require(r["vramCheckedMiB"]==1354&&r["vramCoveragePct"]==66.11&&r["vramBudgetCoveragePct"]==80.05,"no double counting");
        }
        for(int i=0;i<16;i++){
            int Tail(long ram,long commit,double video)=>GpuMemoryBudget.FinalPageMiB(1024,1354,ram,commit,video);
            Require(Tail(384+i,4096,1024)==i&&Tail(4096,384+i,1024)==i&&Tail(4096,4096,256+i+.5)==i,"reserve");
        }
        Require(GpuMemoryBudget.FinalPageMiB(1344,1354,1024,1024,512)==10,"requested remainder");
        Console.WriteLine("GPU capability selection, split VRAM evidence and final pages passed");
    }
}
