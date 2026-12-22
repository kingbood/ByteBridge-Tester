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

        foreach(var part in new[]{
            new Plan("cpu",60){LocalTask="cpu",CpuProfile="auto",CpuThreads=1},
            new Plan("ram",600){LocalTask="ram",RamMiB=512},
            new Plan("ssd",0){LocalTask="smart"},new Plan("hdd",0){LocalTask="smart"},
            new Plan("ssd",60){LocalTask="sample"},new Plan("hdd",120){LocalTask="sample"},
            new Plan("hdd",600,Extended:true){LocalTask="sequential"},
            new Plan("mb",0){LocalTask="board",LocalSensors=true}
        }){
            Require(part.Valid()&&!(part with{Level=1}).Valid()&&!(part with{Scenario=true}).Valid()&&
              !(part with{VramPercent=80}).Valid()&&!(part with{Write=true}).Valid()&&
              !(part with{LocalGpu="gl"}).Valid()&&!(part with{RamMiB=65}).Valid(),"isolated "+part.LocalTask);
            var outcome=new Report(part);outcome.Finish("completed","local");
            Require(outcome.State=="diagnostic","local result "+part.Kind);
        }
        Require(!new Plan("cpu",120){LocalTask="cpu",CpuThreads=99,CpuProfile="auto"}.Valid()&&
          new Plan("ram",120){LocalTask="ram",RamMiB=4112}.Valid()&&
          !new Plan("ram",120){LocalTask="ram",RamMiB=131088}.Valid()&&
          !new Plan("cpu",120){RamMiB=64}.Valid()&&!new Plan("mb",0){LocalTask="smart"}.Valid(),"local constraints");

        var observed=new Report(new Plan("mb",60){LocalTask="observe",LocalSensors=true});
        var observation=new BoardObservation(observed);
        for(int tick=0;tick<=60;tick++){
            if(tick>0)observation.Tick(tick);
            if(observation.Due)observation.Scan([new BoardObservation.Device("pci",0,true)]);
            if(tick==0)observation.Tick(0);
        }
        observation.Complete((0,0));
        Require(observed.Results["boardPnpScans"]==3,"local observation");
        var eighty=new Plan("gpu",60){LocalGpu="vram",GpuMode=1,VramPercent=80};
        foreach(var (g,expected) in new[]{(1,768),(2,1639),(4,3277),(8,6554),(12,9831),(16,13108),(24,19661)}){
            int available=g*1024;
            int request=GpuMemoryBudget.LocalRequest(eighty,available,0,false);
            var alloc=GpuMemoryBudget.PlanAllocation(32768,32768,available,false,available,g*GiB,true);
            int actual=GpuMemoryBudget.LocalSize(request,alloc.Size,true);
            Require(actual==expected&&GpuMemoryBudget.LocalGoal(available)==expected,"free GiB "+g);
            Console.WriteLine($"VRAM {g} GiB: requested {request}, planned {actual} MiB");
        }
        var actualReport=new Report(eighty);
        var data=actualReport.Results;
        data["gpuShared"]=0;data["videoBudgetMiB"]=1691.4;data["vramTotalMiB"]=2048;
        data["vramBufferMiB"]=1024;data["vramSegments"]=64;data["vramRequestedMiB"]=1353;
        foreach(var n in new[]{0,1,73}){
            data["vramRounds"]=n;GraphicsInfo.MemoryCoverage(actualReport);
            Require(data["vramTargetReached"]==0&&data["vramAlignedRequestMiB"]==1344&&
                data["vramCoveragePct"]==(n>0?50:0)&&data["vramBudgetCoveragePct"]==(n>0?60.54:0),"720M report "+n);
        }
        data["vramBufferMiB"]=1344;data["vramSegments"]=84;GraphicsInfo.MemoryCoverage(actualReport);
        Require(data["vramTargetReached"]==1,"rounded target");
        int goal=GpuMemoryBudget.LocalGoal(1691.4);
        Require(goal==1354,"720M target");
        foreach(int ram in new[]{514,1103,1104}){
            var allocation=GpuMemoryBudget.PlanAllocation(ram,5263,1691.4,false,2048,2*GiB,true);
            Require(allocation.Size==1354&&allocation.Probe,"720M RAM gate");
        }
        // Forty independent resource-model cases, no actual allocation here.
        foreach(int g in new[]{2,4,6,8,10,12,16,20,24,32})
        foreach(int used in new[]{10,20,30,50}){
            int total=g*1024;
            double room=total*(100-used)/100d;
            var local=GpuMemoryBudget.PlanAllocation(32768,32768,room,false,total,g*GiB,true);
            int expected=Math.Min((int)Math.Ceiling(room*.8),(int)room-256);
            Require(local.Size==expected&&local.Required==total/2,"local target "+g+"/"+used);
            if(used==50)Reject(()=>local.CheckFit());else local.CheckFit();
            if(expected>8192)Require(local.Probe,"large buffers require measured allocation");
        }
        Require(GpuMemoryBudget.PlanAllocation(995,5809,1691.4,false,2048,2*GiB,true).Size==1354,"GT 720M measured growth");
        Require(GpuMemoryBudget.PlanAllocation(4096,5809,1691.4,false,2048,2*GiB,true).Size==1354,"GT 720M video reserve");
        Require(GpuMemoryBudget.PlanAllocation(32768,32768,24576,false,32768,32*GiB,true).Size==19661,"24 GiB budget");
        Require(GpuMemoryBudget.PlanAllocation(32768,32768,24576,false,24576,24*GiB).Size==12288,"marketplace baseline");
        Require(GpuMemoryBudget.PlanAllocation(32768,32768,24576,true,32768,32*GiB,true).Size==256,"local UMA");
        Require(GpuMemoryBudget.GrowthLimit(1344,1354,394,394,266)==0,"tail reserve");
        Require(GpuMemoryBudget.GrowthLimit(1344,1354,393,394,266)==1,"stop on physical");
        Require(GpuMemoryBudget.GrowthLimit(1344,1354,394,393,266)==2,"stop on commit");
        Require(GpuMemoryBudget.GrowthLimit(1344,1354,394,394,265)==3,"stop on video");
        Reject(()=>GpuMemoryBudget.GrowthLimit(1344,1354,383,394,266));
        data["vramStepMiB"]=1;data["vramRequestedMiB"]=1354;
        GraphicsInfo.MemoryCoverage(actualReport);
        Require(data["vramTargetReached"]==0,"old rounded size is not 80%");
        data["vramBufferMiB"]=1354;data["vramSegments"]=85;GraphicsInfo.MemoryCoverage(actualReport);
        Require(data["vramCheckedMiB"]==1354&&data["vramBudgetCoveragePct"]>=80&&data["vramTargetReached"]==1,"verified tail");
        for(int mb=1;mb<=16;mb++){
            int blocks=mb*1024;
            var samples=new HashSet<uint>();
            for(uint i=0;i<blocks;i++){
                uint index=VramEvidence.SampleWord(1UL<<32,i,blocks);
                if(index+256>mb*262144||!samples.Add(index)) throw new Exception("tail sample");
            }
            for(uint keep=0;keep<20;keep++){
                uint end=keep+20*VramEvidence.ProtectedCount(keep,(uint)mb*262144);
                Require(end>=mb*262144&&end-20<mb*262144,"last protected word");
            }
        }
        var desktopDuty=new AdaptiveDuty(false,true);
        for(int i=0;i<=6;i++)desktopDuty.Observe(i,24);
        Require(desktopDuty.Budget==1,"local CPU ramp");
        desktopDuty.Observe(7,10);
        Require(desktopDuty.Cooling&&desktopDuty.Budget<.5,"local CPU cooling");
        // Full seller/buyer cycle. The job still requires the same verified
        // minimum and a resumed run may never shrink or round its old buffer.
        foreach(int g in new[]{2,4,6,8,10,12,16,20,24,32})
        foreach(int used in new[]{10,20,30,50}){
            double room=g*1024*(100-used)/100d;
            var sale=GpuMemoryBudget.PlanAllocation(672,32768,room,false,g*1024,g*GiB,fullCycle:true);
            Require(sale.Exact&&sale.Probe&&sale.Size==GpuMemoryBudget.LocalGoal(room),"full measured target");
            if(used==50)Reject(()=>sale.CheckFit());else sale.CheckFit();
        }
        var resume=GpuMemoryBudget.PlanAllocation(672,4282,1691.4,false,2048,2*GiB,fullCycle:true);
        Require(resume.Size==1354&&resume.Required==1024,"720M sale");
        resume.CheckFit(1354);resume.CheckFit(1024);
        Reject(()=>resume.CheckFit(1355));
        var hot=new Report(new Plan("gpu",1200));
        foreach(var (key,val) in data)hot.Results[key]=val;
        hot.Results["vramProbeMiB"]=1354;hot.Results["vramInitialRounds"]=12;
        hot.Results["vramWarmRounds"]=12;hot.Results["vramErrors"]=0;
        GraphicsInfo.MemoryCoverage(hot);
        Require(GraphicsInfo.MemorySufficient(hot),"full 1354");
        hot.Results["vramWarmRounds"]=11;
        Require(!GraphicsInfo.MemorySufficient(hot),"incomplete warm");
        hot.Results["vramSegments"]=84;GraphicsInfo.MemoryCoverage(hot);
        Require(hot.Results["vramCheckedMiB"]==0,"missing tail");
        const ulong bank=1UL<<32;
        Require(VramEvidence.ExtraWord(0,1)!=VramEvidence.ExtraWord(bank,1),"upper bank address tag");
        Require(VramEvidence.ProtectedStart(bank,0)==4,"global retention offset");
        uint tag=VramEvidence.ExtraWord(bank,3);
        Require(VramEvidence.VerifyHost(new uint[]{tag},bank,3,out _,true)==0,"host upper bank");
        Require(VramEvidence.VerifyHost(new uint[]{tag^1},bank,3,out var mismatch,true)==1&&
            mismatch?.ByteOffset==17179869184UL,"upper fault offset");
        foreach(string name in new[]{"vram","compute","dx","gl"}){
            var local=new Plan("gpu",60){LocalGpu=name,GpuMode=1,RenderWidth=name is "dx" or "gl"?1920:0};
            Require(local.Valid()&&!(local with{Scenario=true}).Valid()&&!(local with{Level=1}).Valid()&&
                !(local with{Kind="cpu"}).Valid()&&!(local with{Seconds=3660}).Valid(),"isolated "+name);
            Require((local with{Seconds=1200}).Valid()&&!(local with{Seconds=61}).Valid(),"whole minutes");
            Require((local with{VramPercent=50}).Valid()==(name=="vram"),"memory only");
            var result=new Report(local);
            result.Finish("completed","local");
            Require(result.State=="diagnostic","never issue full completion");
        }
        var custom=new Plan("gpu",120){LocalGpu="vram",GpuMode=1,VramPercent=80};
        Require(GpuMemoryBudget.LocalRequest(custom,1691.4,1024,false)==1354&&
            GpuMemoryBudget.LocalSize(1353,1024)==1024&&GpuMemoryBudget.LocalSize(1353,1344)==1344,"local cap");
        Require(GpuMemoryBudget.LocalSize(513,1024)==512&&GpuMemoryBudget.LocalRequest(custom,null,256,true)==204,"explicit and shared");
        Require(!(custom with{VramPercent=101}).Valid()&&!(custom with{VramMiB=512}).Valid()&&
            !(custom with{LocalGpu=null}).Valid(),"invalid plans");
        Reject(()=>GpuMemoryBudget.LocalSize(31,512));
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
        GpuMemoryBudget.CheckStart(464,576,64,true);
        Reject(()=>GpuMemoryBudget.CheckStart(463,576,64,true));
        Reject(()=>GpuMemoryBudget.CheckStart(464,575,64,true));
        Reject(()=>GpuMemoryBudget.CheckStart(575,576,64,false));
        Reject(()=>GpuMemoryBudget.CheckStart(281,2546,64,true));
        Require(GpuMemoryBudget.PlanAllocation(416,2546,1691.4,false,2048,2*GiB,fullCycle:true).Size==1354,"measured low RAM");
        Reject(()=>GpuMemoryBudget.PlanAllocation(400,2546,1691.4,false,2048,2*GiB,fullCycle:true));
        Reject(()=>GpuMemoryBudget.PlanAllocation(415,2546,1691.4,false,2048,2*GiB,fullCycle:true));
        Require(!GpuMemoryBudget.PlanAllocation(440,2546,1691.4,true,2048,2*GiB,fullCycle:true).Exact,"shared RAM");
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
