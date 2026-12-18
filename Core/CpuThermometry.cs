using System.Runtime.Intrinsics.X86;

namespace ByteBridge;

public readonly record struct CpuThermometry(string Profile,bool DirectPackage) {
    public static CpuThermometry Detect() {
        if(!X86Base.IsSupported)return new("Датчики процессора",false);
        var facts=new Dictionary<string,string>();
        Inventory.Processor(facts);
        int max=X86Base.CpuId(0,0).Eax;
        var cpu=max>=1?X86Base.CpuId(1,0):default;
        return Select(facts.GetValueOrDefault("Процессор · Производитель",""),cpu.Eax,cpu.Ecx,cpu.Edx,
            max>=6?X86Base.CpuId(6,0).Eax:0);
    }

    public static CpuThermometry Select(string vendor,int signature,int featuresC,int featuresD,int thermal) {
        if(vendor=="AuthenticAMD")return new("AMD · датчики процессора",false);
        if(vendor!="GenuineIntel")return new("Датчики процессора",false);
        var id=Inventory.Signature(signature);
        string? family=id.Family==6?id.Model switch {0x3a=>"Ivy Bridge",0x2a=>"Sandy Bridge",_=>null}:null;
        // CPUID.01H: no hypervisor, MSR. CPUID.06H: DTS and package thermal management.
        bool direct=family!=null && featuresC>=0 && (featuresD&32)!=0 && (thermal&0x41)==0x41;
        return new(family==null?"Intel · датчики процессора":"Intel "+family,direct);
    }

    public int? Decode(uint target,uint status,int? previousTarget) {
        if(!DirectPackage || (status&0x80000000)==0)return null;
        int limit=(int)(target>>16)&255;
        if(limit is <80 or >110 || previousTarget.HasValue && previousTarget!=limit)return null;
        int value=limit-((int)(status>>16)&127);
        return value>=5?value:null;
    }
}
