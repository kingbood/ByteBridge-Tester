using ByteBridge;
using System.Runtime.InteropServices;
using static ByteBridge.VulkanNative;

static class VulkanTests {
    static void Check(bool ok,string what){
        if(!ok)throw new Exception("Vulkan · "+what);
    }
    static void Reject(Action action){
        try{action();}catch(Stop){return;}
        throw new Exception("Vulkan · expected rejection");
    }
    public static void Run(){
        // This suite makes no native calls, installs no drivers and submits
        // no hardware work. A missing LUID must fail before loading a DLL.
        Check(!VulkanStress.Probe(0x10de,null,out var reason)&&reason.Length>0,"missing LUID");
        var report=new Report(new Plan("gpu",1200));
        using(var absent=new VulkanStress(report,0x10de,0)){
            Check(!absent.Available&&!report.Results.ContainsKey("vkChecks"),"no invented evidence");
            Reject(()=>absent.Step());
            Reject(absent.Finish);
        }
        var card=new VulkanStress.Adapter(1,0x10de,2,VulkanStress.Api11,-127,true);
        var other=card with {Handle=2,Luid=42};
        Check(VulkanStress.Match([other,card],card.Vendor,-127)==card,"identity");
        foreach(var bad in new[]{other,card with {Valid=false},card with {Api=1<<22},
            card with {Kind=4},card with {Vendor=0x8086},card with {Handle=0}})
            Reject(()=>VulkanStress.Match([bad],card.Vendor,-127));
        Reject(()=>VulkanStress.Match([card,card with {Handle=2}],card.Vendor,-127));
        Check(VulkanStress.MemoryIndex([6,14,2],7)==1,"prefer cached");
        Check(VulkanStress.MemoryIndex([6,14,2],5)==0,"memory type bits");
        Reject(()=>VulkanStress.MemoryIndex([1,2,4,0x26],15));
        if(Environment.Is64BitProcess){
            Check(Marshal.SizeOf<Identity>()==64&&Marshal.OffsetOf<Identity>("Luid")==48,"LUID layout");
            Check(Marshal.OffsetOf<Properties>("Vendor")==24&&Marshal.SizeOf<QueueFamily>()==24,"adapter layout");
            Check(Marshal.SizeOf<MemoryProperties>()==520&&Marshal.SizeOf<BufferInfo>()==56,"memory ABI");
            Check(Marshal.SizeOf<WriteInfo>()==64&&Marshal.SizeOf<PipelineInfo>()==96&&
                Marshal.SizeOf<SubmitInfo>()==72,"pipeline ABI");
        }
        uint[] words=VulkanKernel.Module();
        Check(words[0]==0x07230203&&words[1]==0x00010300&&words[3]<4096,"SPIR-V header");
        var reference=VulkanKernel.Reference();
        var data=new uint[VulkanKernel.Checks+1];
        foreach(long batch in new long[]{0,1,1000000}){
            uint seed=VulkanKernel.Seed(batch);
            data[0]=seed;
            for(int lane=0;lane<VulkanKernel.Lanes;lane++){
                int index=(int)(((uint)lane+seed)%VulkanKernel.Lanes);
                data[1+lane]=reference[index]^seed;
                data[1+VulkanKernel.Lanes+lane]=reference[VulkanKernel.Lanes+index]^seed;
            }
            Check(VulkanKernel.Verify(data,reference,seed)==0,"complete readback");
            Check(VulkanKernel.Verify(data,reference,VulkanKernel.Seed(batch+1))>0,"stale readback");
            foreach(uint lane in new uint[]{0,1,63,64,255,65535})CheckInvocation(words,lane,data);
            data[1]^=1;data[^1]^=2;
            Check(VulkanKernel.Verify(data,reference,seed)==2,"integer and FP32 corruption");
        }
    }

    // Interpret the scalar arithmetic of a handful of invocations from the
    // generated words. The real Vulkan driver is still needed for device tests.
    static void CheckInvocation(uint[] program,uint lane,uint[] expected){
        var r=new uint[program[3]];
        int stores=0;
        for(int p=5;p<program.Length;){
            int length=(int)(program[p]>>16);
            Check(length>0&&p+length<=program.Length,"instruction size");
            var a=program.AsSpan(p+1,length-1);
            uint op=program[p]&65535;
            switch(op){
                case 43:r[a[1]]=a[2];break;
                case 61:r[a[1]]=a[0]==5?lane:expected[r[a[2]]];break;
                case 81:case 124:r[a[1]]=r[a[2]];break;
                case 65:r[a[1]]=r[a[4]];break;
                case 62:
                    uint offset=r[a[0]];
                    Check(offset==lane+1+stores*VulkanKernel.Lanes&&expected[offset]==r[a[1]],"shader result");
                    stores++;
                    break;
                case 128:case 129:case 132:case 133:case 194:case 196:case 197:case 198:case 199:
                    uint x=r[a[2]],y=r[a[3]];
                    float u=BitConverter.UInt32BitsToSingle(x),v=BitConverter.UInt32BitsToSingle(y);
                    r[a[1]]=op switch{
                        128=>unchecked(x+y),129=>BitConverter.SingleToUInt32Bits(u+v),
                        132=>unchecked(x*y),133=>BitConverter.SingleToUInt32Bits(u*v),
                        194=>x>>(int)y,196=>x<<(int)y,197=>x|y,198=>x^y,_=>x&y
                    };
                    break;
            }
            p+=length;
        }
        Check(stores==2,"two results per invocation");
    }
}
