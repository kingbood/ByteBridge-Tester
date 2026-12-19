using System.Runtime.InteropServices;

namespace ByteBridge;

// Windows SDK pciprop.h, DEVPKEY_PciDevice_*. Resolve only the precise
// Win32_VideoController instance. Device instance paths stay in memory.
internal sealed class GpuLink(Report report,Nvml nvml,string? instance) {
    [StructLayout(LayoutKind.Sequential)]
    struct Key { public Guid Category; public uint Id; }
    static readonly Guid Pci=new("3ab22e31-8264-4b4e-9af5-a8d2d8e33e62");
    [DllImport("cfgmgr32.dll",CharSet=CharSet.Unicode,ExactSpelling=true),DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern uint CM_Locate_DevNodeW(out uint node,string id,uint flags);
    [DllImport("cfgmgr32.dll",ExactSpelling=true),DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern uint CM_Get_DevNode_PropertyW(uint node,ref Key key,out uint type,out uint value,ref uint bytes,uint flags);
    static uint? Property(uint node,uint id) {
        var key=new Key{Category=Pci,Id=id};
        uint bytes=4;
        if(CM_Get_DevNode_PropertyW(node,ref key,out uint type,out uint value,ref bytes,0)!=0)return null;
        return (type,bytes) switch { (7,4)=>value, (5,2)=>(ushort)value, (3,1)=>(byte)value, _=>null };
    }

    long next;
    bool fromNvml,fromWindows;
    public void Observe() {
        long now=Environment.TickCount64;
        if(now<next)return;
        next=now+3000;
        var (generation,width)=nvml.Link();
        bool needGen=!report.Results.ContainsKey("gpuPcieMaxGen");
        bool needWidth=!report.Results.ContainsKey("gpuPcieMaxWidth");
        if(generation!=null||width!=null||(!fromWindows&&(!needGen||!needWidth)))fromNvml=true;
        if((generation==null||width==null||needGen||needWidth)&&
           instance?.StartsWith(@"PCI\",StringComparison.OrdinalIgnoreCase)==true){
            try {
                if(CM_Locate_DevNodeW(out uint node,instance,0)==0) {
                    if(needGen||needWidth){
                        GraphicsInfo.PcieLimits(report,needGen?Property(node,11):null,needWidth?Property(node,12):null);
                        if((needGen&&report.Results.ContainsKey("gpuPcieMaxGen"))||
                           (needWidth&&report.Results.ContainsKey("gpuPcieMaxWidth")))fromWindows=true;
                    }
                    if(generation==null&&Property(node,9) is uint gen){generation=gen;fromWindows=true;}
                    if(width==null&&Property(node,10) is uint lanes){width=lanes;fromWindows=true;}
                }
            } catch(EntryPointNotFoundException){} catch(DllNotFoundException){}
        }
        // The current sample is added after Read() returns. Require an
        // earlier render sample as well, so boundary readings stay unlabelled.
        string? phase=report.Samples.Count==0?"idle":
            report.Samples[^1].Phase=="render"&&report.Results.GetValueOrDefault("renderWallSec")<report.Plan.Seconds/2d?"render":null;
        GraphicsInfo.ObserveLink(report,generation,width,phase);
        if(fromNvml||fromWindows)report.Field("Источник PCIe",
            fromNvml?(fromWindows?"NVML + Windows PnP":"NVML"):"Windows PnP");
    }
}
