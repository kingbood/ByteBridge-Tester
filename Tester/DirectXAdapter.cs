using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace ByteBridge;

// The selected OpenCL device and D3D11 renderer must be the same GPU. No default
// display adapter, WARP or reference fallback, even on switchable-graphics laptops.
internal sealed unsafe partial class DirectXStress {
    public long? Luid { get; private set; }
    public long DedicatedMiB {get; private set;}
    public string? PciId {get; private set;}
    nint adapter3;

    // WDDM's current LOCAL budget for this process, not measured free physical VRAM.
    public double? FreeMiB {
        get {
            if(adapter3==0) return null;
            VideoMemoryInfo info=default;
            var query=(delegate* unmanaged[Stdcall]<nint,uint,uint,VideoMemoryInfo*,int>)Slot(adapter3,14);
            if(query(adapter3,0,0,&info)<0) return null;
            return info.CurrentUsage>=info.Budget ? 0 : (info.Budget-info.CurrentUsage)/1048576d;
        }
    }

    nint SelectAdapter(uint vendor,int? bus,string? pci,long? luid) {
        Guid iid=new("770aae78-f26f-4dba-a829-253c83d1b387"); // IDXGIFactory1
        nint factory=0;
        Check(CreateDXGIFactory1(&iid,&factory),"DXGI");
        nint selected=0;
        try {
            var enumerate=(delegate* unmanaged[Stdcall]<nint,uint,nint*,int>)Slot(factory,12);
            for(uint i=0;;i++) {
                nint current=0;
                int hr=enumerate(factory,i,&current);
                if((uint)hr==0x887A0002) break; // DXGI_ERROR_NOT_FOUND
                Check(hr,"EnumAdapters1");
                try {
                    AdapterDesc desc=default;
                    Check(((delegate* unmanaged[Stdcall]<nint,AdapterDesc*,int>)Slot(current,10))(current,&desc),"GetDesc1");
                    if((desc.Flags&3)!=0 || desc.Vendor!=vendor) continue;
                    long id=((long)desc.High<<32)|desc.Low;
                    if(luid.HasValue && id!=luid.Value) continue;
                    if(!MatchesPci(pci,desc.Vendor,desc.Device,desc.Subsystem)) continue;
                    if(bus is int expected && ReadBus(desc.Low,desc.High) is int actual && expected!=actual) continue;
                    // If the bus cannot be read, keep the candidate in the set so
                    // that another otherwise identical board causes a safe refusal.
                    if(selected!=0) throw new Stop("Direct3D 11 · Найдено несколько подходящих видеоадаптеров. Нагрузка запрещена.");
                    selected=current;
                    current=0;
                    Luid=id;
                    DedicatedMiB=(long)(desc.DedicatedVideo>>20);
                    PciId=$"VEN_{desc.Vendor:X4}&DEV_{desc.Device:X4}&SUBSYS_{desc.Subsystem:X8}";
                } finally { Release(current); }
            }
            if(selected==0) throw new Stop("Direct3D 11 · Не удалось связать аппаратный адаптер с выбранной видеокартой.");
            Guid iid3=new("645967a4-1392-4310-a798-8053ce3e93fd"); // IDXGIAdapter3, optional
            nint budget=0;
            if(((delegate* unmanaged[Stdcall]<nint,Guid*,nint*,int>)Slot(selected,0))(selected,&iid3,&budget)>=0)
                adapter3=budget;
            return selected;
        } catch { Release(selected); throw; }
        finally { Release(factory); }
    }

    internal static bool MatchesPci(string? pci,uint vendor,uint device,uint subsystem) {
        if(string.IsNullOrEmpty(pci)) return true;
        var match=Regex.Match(pci,@"VEN_([0-9A-F]{4})&DEV_([0-9A-F]{4})(?:&SUBSYS_([0-9A-F]{8}))?",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        return match.Success && Convert.ToUInt32(match.Groups[1].Value,16)==vendor
            && Convert.ToUInt32(match.Groups[2].Value,16)==device
            && (!match.Groups[3].Success || Convert.ToUInt32(match.Groups[3].Value,16)==subsystem);
    }

    static int? ReadBus(uint low,int high) {
        try {
            OpenAdapter adapter=new(){Low=low,High=high};
            if(D3DKMTOpenAdapterFromLuid(&adapter)!=0) return null;
            try {
                AdapterAddress address=default;
                QueryInfo query=new(){Handle=adapter.Handle,Type=6,Data=&address,Size=(uint)sizeof(AdapterAddress)};
                return D3DKMTQueryAdapterInfo(&query)==0 && address.Bus<=255 ? (int)address.Bus : null;
            } finally { D3DKMTCloseAdapter(&adapter.Handle); }
        } catch(EntryPointNotFoundException) { return null; }
    }

    [StructLayout(LayoutKind.Sequential)] struct AdapterDesc {
        public fixed char Description[128];
        public uint Vendor,Device,Subsystem,Revision;
        public nuint DedicatedVideo,DedicatedSystem,Shared;
        public uint Low;
        public int High;
        public uint Flags;
    }
    [StructLayout(LayoutKind.Sequential)] struct OpenAdapter { public uint Low; public int High; public uint Handle; }
    [StructLayout(LayoutKind.Sequential)] struct AdapterAddress { public uint Bus,Device,Function; }
    [StructLayout(LayoutKind.Sequential)] struct QueryInfo { public uint Handle,Type; public void* Data; public uint Size; }
    [StructLayout(LayoutKind.Sequential)] struct VideoMemoryInfo { public ulong Budget,CurrentUsage,Available,Reserved; }

    [DllImport("dxgi.dll",ExactSpelling=true),DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern int CreateDXGIFactory1(Guid* iid,nint* factory);
    [DllImport("gdi32.dll",ExactSpelling=true),DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern int D3DKMTOpenAdapterFromLuid(OpenAdapter* adapter);
    [DllImport("gdi32.dll",ExactSpelling=true),DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern int D3DKMTQueryAdapterInfo(QueryInfo* query);
    [DllImport("gdi32.dll",ExactSpelling=true),DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern int D3DKMTCloseAdapter(uint* handle);
}
