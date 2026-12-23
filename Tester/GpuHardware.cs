using System.Runtime.InteropServices;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.Hardware.Gpu;

namespace ByteBridge;

// All identity observations stay local. The remote passport uses its original
// evidence sources and never receives PnP instance paths, UUIDs or LUIDs.
internal static class GpuHardware {
    internal static GpuBinding[] Discover(){
        Card[] cards=[];
        try{cards=OpenCl.Cards().ToArray();}
        catch(Exception e) when(e is Stop or DllNotFoundException or EntryPointNotFoundException or BadImageFormatException){}
        return GpuSelection.Bind(DirectXStress.PhysicalAdapters(cards),cards);
    }
    internal static string Vendor(uint id)=>id switch{
        0x10de=>"NVIDIA",0x1002=>"AMD",0x8086=>"Intel",_=>$"PCI {id:X4}"
    };

    [DllImport("cfgmgr32.dll",ExactSpelling=true,CharSet=CharSet.Unicode),DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern uint CM_Locate_DevNodeW(out uint node,string name,uint flags);
    [DllImport("cfgmgr32.dll",ExactSpelling=true),DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern uint CM_Get_DevNode_Registry_PropertyW(uint node,uint property,out uint type,out uint data,ref uint size,uint flags);

    // LHM may expose either PCI\... or a display-interface path with '#'.
    // Resolve the *live* device node. Never infer a slot from an enumeration
    // index, the friendly name, or the private suffix of a PnP identifier.
    static (int? Bus,int? Slot,int? Function) Address(string? path){
        if(string.IsNullOrEmpty(path))return default;
        string id=path.Replace('#','\\');
        int first=id.IndexOf(@"PCI\VEN_",StringComparison.OrdinalIgnoreCase);
        if(first<0)return default;
        id=id[first..].Split(@"\{",StringSplitOptions.None)[0];
        if(CM_Locate_DevNodeW(out uint node,id,0)!=0)return default;
        int? Read(uint property){
            uint size=4;
            return CM_Get_DevNode_Registry_PropertyW(node,property,out uint type,out uint word,ref size,0)==0&&
                type==4&&size==4&&word<int.MaxValue?(int)word:null;
        }
        var bus=Read(0x16);
        var address=Read(0x1d);
        return (bus is >=0 and <=255?bus:null,address>>16,address&65535);
    }
    internal static bool Matches(PhysicalGpu a,PhysicalGpu[] physical,string? path,int? bus=null,int? slot=null){
        var found=Address(path);
        if(bus!=null&&found.Bus!=null&&bus!=found.Bus||slot!=null&&found.Slot!=null&&slot!=found.Slot||
           a.Function!=null&&found.Function!=null&&a.Function!=found.Function)return false;
        return GpuSelection.SensorMatch(a,physical,path,bus??found.Bus,slot??found.Slot);
    }
    internal static GenericGpu? Sensor(Computer comp,PhysicalGpu gpu,PhysicalGpu[] all){
        bool Belongs(GenericGpu hw){
            uint vendor=hw.HardwareType switch{
                HardwareType.GpuNvidia=>0x10de,HardwareType.GpuAmd=>0x1002,HardwareType.GpuIntel=>0x8086,_=>0u
            };
            if(gpu.Vendor!=vendor)return false;
            int? Property(string name)=>hw.GetType().GetProperty(name)?.GetValue(hw) switch{
                int n when n>=0=>n,uint n when n<256=>(int)n,_=>null
            };
            if(vendor==0x1002)return Matches(gpu,all,hw.DeviceId,Property("BusNumber"),Property("DeviceNumber"));
            return Matches(gpu,all,hw.DeviceId);
        }
        var found=comp.Hardware.OfType<GenericGpu>().Where(Belongs).ToArray();
        return found.Length==1?found[0]:null;
    }
    internal static void BindNvml(Nvml ml,PhysicalGpu a,PhysicalGpu[] all,GraphicsAddress? address){
        if(a.Vendor!=0x10de)return;
        if(address==null&&a.Bdf!=null&&all.Count(x=>x.Bdf==a.Bdf)==1){
            address=new GraphicsAddress(0,(uint)a.Bus!.Value,(uint)a.Slot!.Value,(uint)a.Function!.Value);
        }
        if(address==null)return;
        ml.Bind((int)address.Value.Bus,address);
        if(ml.Ready&&GraphicsInfo.PciDisagrees(a.Pci,ml.Pci))
            throw new Stop("NVML · датчики другой видеокарты.",protection:true);
    }
}
