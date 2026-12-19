using ByteBridge;

static class VramCapacityTests {
    public static void Run() {
        int count=0;
        void Require(bool pass,string label) {
            if(!pass)throw new InvalidOperationException("VRAM capacity: "+label);
            count++;
        }
        void Reject(Action action) {
            try {action();}
            catch(Stop issue) when(!issue.Fault){count++;return;}
            throw new InvalidOperationException("VRAM capacity: expected a safe interruption");
        }
        const long GiB=1024L*1024*1024;
        var legacy=GpuMemoryBudget.StressBudget(656,5828,1691.4,false);
        var laptop=GpuMemoryBudget.PlanAllocation(656,5828,1691.4,false,2048,2*GiB);
        Require(legacy.Size==816&&laptop.Probe&&laptop.Required==1024&&laptop.Size==1024,
            "limited RAM, probe minimum qualifying buffer without promising coverage");
        for(int touched=0;touched<=1024;touched+=16) {
            GpuMemoryBudget.CheckProbe(touched,1024,633,5775-touched,1691.4-touched);
            Reject(()=>GpuMemoryBudget.CheckProbe(touched,1024,383,5775,1691.4));
            Reject(()=>GpuMemoryBudget.CheckProbe(touched,1024,633,383+1024-touched,1691.4));
            Reject(()=>GpuMemoryBudget.CheckProbe(touched,1024,633,5775,255));
        }
        Reject(()=>GpuMemoryBudget.CheckProbe(512,1024,399,5775,1691));
        Reject(()=>GpuMemoryBudget.CheckProbe(512,1024,633,5775,271));
        Reject(()=>GpuMemoryBudget.CheckProbe(512,1024,633,5775,null));
        Reject(()=>GpuMemoryBudget.CheckProbe(512,1024,633,5775,double.NaN));
        GpuMemoryBudget.CheckProbe(1024,1024,384,384,256);
        var tight=GpuMemoryBudget.PlanAllocation(656,5828,900,false,2048,2*GiB);
        Require(tight.Size==640&&tight.Reason==3&&!tight.Probe,"VRAM reserve");
        Reject(()=>tight.CheckFit());
        tight.CheckFit(640);
        Reject(()=>tight.CheckFit(656));
        Reject(()=>tight.CheckFit(638));
        var restored=System.Text.Json.JsonSerializer.Deserialize<GpuMemoryBudget.Allocation>(Wire.Json(laptop),Wire.Opt);
        Require(restored==laptop,"notebook preflight wire");
        restored.CheckFit(816);
        Reject(()=>restored.CheckFit(1344));
        var driver=GpuMemoryBudget.PlanAllocation(656,5828,1691,false,2048,GiB);
        Require(driver.Size==816&&driver.Reason==6,"driver global allocation limit");
        Reject(()=>driver.CheckFit());
        var unknown=GpuMemoryBudget.PlanAllocation(656,5828,null,false,null,2*GiB);
        Require(unknown.Required==0&&!unknown.Probe&&unknown.Size<=256,"unknown memory");
        var shared=GpuMemoryBudget.PlanAllocation(2048,8192,1691,true,2048,2*GiB);
        Require(shared.Size==256&&!shared.Probe&&shared.Required==128,"UMA profile");
        Reject(()=>GpuMemoryBudget.PlanAllocation(656,5828,1691,true,2048,2*GiB).CheckFit());
        var card=GpuMemoryBudget.PlanAllocation(8192,32768,31000,false,32768,32*GiB);
        Require(card.Size==16384&&card.Required==16384&&card.Probe,"32 GiB checked page range");
        var last=checked((uint)1023*VramEvidence.Words);
        Require(last+checked((uint)VramEvidence.Words-1)==uint.MaxValue,"last word without overflow");
        var range=new Report(new Plan("gpu",1200));
        foreach(int size in new[]{12288,16384}) {
            var results=range.Results;
            results["gpuShared"]=0;results["vramTotalMiB"]=size*2;results["vramBufferMiB"]=size;
            results["vramSegments"]=size/16;results["vramRounds"]=0;
            GraphicsInfo.MemoryCoverage(range);
            Require(results["vramCheckedMiB"]==0,"allocation cannot earn credit");
            results["vramRounds"]=24;results["vramInitialRounds"]=12;
            results["vramWarmRounds"]=12;results["vramErrors"]=0;
            GraphicsInfo.MemoryCoverage(range);
            Require(results["vramCoveragePct"]==50&&GraphicsInfo.MemorySufficient(range),"50 percent retained");
            results["vramErrors"]=1;
            Require(!GraphicsInfo.MemorySufficient(range),"error overrides coverage");
        }
        var over=GpuMemoryBudget.PlanAllocation(65536,65536,40000,false,49152,48*GiB);
        Require(over.Required>GpuMemoryBudget.MaxMiB&&over.Size<=GpuMemoryBudget.MaxMiB,"never wrap address space");
        if(Environment.GetCommandLineArgs().Contains("--opencl")){
            var cpu=OpenCl.Devices(2).First();
            var ticks=new List<int>();
            using(var gpu=new OpenCl(cpu,32,probe:ticks.Add)){
                Require(ticks.SequenceEqual(new[]{0,16,32})&&gpu.Rounds==0&&gpu.HostWords==0,
                    "write probe touches all pages and never counts a round");
                for(int i=0;i<4;i++)Require(gpu.MemoryStep()==0,"clean cycle after probe");
                Require(gpu.Rounds==1,"first actual checked sweep");
            }
            Reject(()=>{using var interrupted=new OpenCl(cpu,32,probe:at=>{
                if(at==16)throw new Stop("Pressure during probe");
            });});
        }
        Console.WriteLine($"{count} VRAM allocation, low-memory, UMA and 32 GiB range checks passed");
    }
}
