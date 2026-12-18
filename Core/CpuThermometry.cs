using System.Runtime.Intrinsics.X86;

namespace ByteBridge;

public enum CpuChannel { Ignore, Core, Package, Die, Control, Combined, Chiplet }
public readonly record struct CpuThermometry(string Profile,bool DirectPackage,bool Zen=false,bool DirectZen=false,bool UnsupportedAmd=false) {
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
        var id=Inventory.Signature(signature);
        bool native=featuresC>=0;
        if(vendor=="AuthenticAMD") {
            // Mirror the CPU groups actually implemented by LHM 0.9.6.
            bool zen=id.Family is 0x17 or 0x19 or 0x1a;
            bool unsupported=id.Family is 0x10 or 0x11 or 0x12 or 0x14 or 0x15 or 0x16;
            return new(zen?$"AMD Zen · {id.Family:X}h":$"AMD · {id.Family:X}h",false,zen,zen&&native,unsupported);
        }
        if(vendor!="GenuineIntel")return new("Датчики процессора",false);
        string? family=id.Family==6?id.Model switch {
            0x2a or 0x2d=>"Sandy Bridge",0x3a or 0x3e=>"Ivy Bridge",
            0x3c or 0x3f or 0x45 or 0x46=>"Haswell",0x3d or 0x47 or 0x4f or 0x56=>"Broadwell",
            0x4e or 0x5e or 0x55=>"Skylake",0x8e or 0x9e=>"Kaby / Coffee Lake",
            0x66=>"Cannon Lake",0x7d or 0x7e or 0x6a or 0x6c=>"Ice Lake",
            0xa5 or 0xa6=>"Comet Lake",0x8c or 0x8d=>"Tiger Lake",0xa7=>"Rocket Lake",
            0x97 or 0x9a or 0xbe=>"Alder Lake",0xb7 or 0xba or 0xbf=>"Raptor Lake",
            0xac or 0xaa=>"Meteor Lake",0xc5 or 0xc6=>"Arrow Lake",0xbd=>"Lunar Lake",
            0x8f=>"Sapphire Rapids",0x9c=>"Jasper Lake",0x96=>"Elkhart Lake",_=>null}:null;
        // Only use the known package layout with MSR, DTS and package support.
        bool direct=family!=null && native && (featuresD&32)!=0 && (thermal&0x41)==0x41;
        return new(family==null?$"Intel · {id.Family:X}h / {id.Model:X}h":"Intel "+family,direct);
    }

    public CpuChannel Channel(string name) {
        if(Zen) return name switch {
            "Core (Tctl/Tdie)"=>CpuChannel.Combined,"Core (Tdie)"=>CpuChannel.Die,
            "Core (Tctl)"=>CpuChannel.Control,
            _ when name.StartsWith("CCD") && name.EndsWith(" (Tdie)") &&
                int.TryParse(name.AsSpan(3,name.Length-10),out int n)&&n>0=>CpuChannel.Chiplet,
            _=>CpuChannel.Ignore
        };
        if(name=="CPU Package")return CpuChannel.Package;
        if(name is "CPU Cores" or "CPU Core" or "Core" || name.StartsWith("CPU Core #") ||
            name.StartsWith("Core #") || name.StartsWith("P-Core #") || name.StartsWith("E-Core #"))return CpuChannel.Core;
        return CpuChannel.Ignore;
    }

    // Same control temperature and range flag as LHM Amd17Cpu. No model-specific
    // offset subtraction: Tctl may be hotter than Tdie and remains a safety bound.
    public double? DecodeZen(uint raw) {
        double control=(raw>>21)*0.125-((raw&0x80000)!=0?49:0);
        return DirectZen && control is >=5 and <=145?control:null;
    }

    // Check the digital package value against the independent LHM poll.
    // Use the effective target after any configured activation offset.
    public int? CoolingTarget(uint target,uint status,double? package,bool startup=true) {
        if(Decode(target,status,null) is not int direct || package is not double observed ||
            !double.IsFinite(observed) || (startup && Math.Abs(direct-observed)>5))return null;
        int effective=(int)((target>>16)&255)-(int)((target>>24)&63);
        return effective is >=80 and <=110?effective:null;
    }

    public int? Decode(uint target,uint status,int? previousTarget) {
        if(!DirectPackage || (status&0x80000000)==0)return null;
        int limit=(int)(target>>16)&255;
        if(limit is <80 or >110 || previousTarget.HasValue && previousTarget!=limit)return null;
        int value=limit-((int)(status>>16)&127);
        return value>=5?value:null;
    }
}
