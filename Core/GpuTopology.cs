namespace ByteBridge;

// One entry per hardware LUID. The identifier of an OpenCL device is meaningful
// only inside this process. Do not persist it or any hardware UUID in reports.
public sealed record PhysicalGpu(long Luid,string Name,uint Vendor,uint Device,uint Subsystem,
    long DedicatedMiB,long SharedMiB,int? Bus,int? Slot,int? Function,uint Flags=0,int? PhysicalCount=null){
    public nint[] Interop {get;init;}=[];
    public int X {get;init;}
    public int Y {get;init;}
    public uint? AdapterType {get;init;}
    public bool Hardware=>(Flags&3)==0&&((AdapterType??0)&0xc4)==0;
    public bool Detachable=>((AdapterType??0)&0x400)!=0;
    public bool HybridIntegrated=>((AdapterType??0)&0x30)==0x20;
    public string Pci=>$"VEN_{Vendor:X4}&DEV_{Device:X4}&SUBSYS_{Subsystem:X8}";
    public string? Bdf=>Bus!=null&&Slot!=null&&Function!=null?$"{Bus:X2}:{Slot:X2}.{Function:X}":null;
}
public sealed record GpuBinding(PhysicalGpu Adapter,Card? Compute,string? Key,string? Reason){
    public bool Integrated=>Adapter.HybridIntegrated||Adapter.DedicatedMiB==0||Compute!=null&&GpuSelection.Integrated(Compute);
    public Card Resolve(string? engine,bool dxProbe=false){
        if(Key==null)throw new Stop(Reason??"Не подтверждён физический адаптер GPU.");
        if(Compute is null&&!dxProbe&&engine is not ("dx" or "dx12" or "rt" or "vulkan" or "auto"))
            throw new Stop(Reason??"Для этой проверки не удалось подтвердить устройство OpenCL.");
        var a=Adapter;
        return (Compute??new Card(0,a.Name,a.Vendor,a.DedicatedMiB<<20,a.Bus,"",a.Luid)) with{
            PhysicalKey=Key,Luid=a.Luid,DisplayX=a.X,DisplayY=a.Y,WindowsIntegrated=a.HybridIntegrated
        };
    }
}

public static partial class GpuSelection {
    public const string EnvironmentKey="BB_SELECTED_GPU";
    public static string? Requested(string? pin,string? target){
        if(target==null)return pin;
        if(target.Length!=64||!target.All(char.IsAsciiHexDigit)||pin!=null&&pin!=target)
            throw new Stop("Выбор видеокарты изменился. Укажите GPU повторно.");
        return target;
    }
    static bool Match(PhysicalGpu adapter,Card c){
        if(adapter.Vendor!=c.Vendor||c.Id==0)return false;
        if(c.Luid is long luid&&(luid==0||luid!=adapter.Luid))return false;
        if(c.Bus is int bus&&(bus is <0 or >255||adapter.Bus!=null&&bus!=adapter.Bus))return false;
        if(c.Address is GraphicsAddress pci&&(
            adapter.Bus!=null&&pci.Bus!=adapter.Bus||adapter.Slot!=null&&pci.Device!=adapter.Slot||
            adapter.Function!=null&&pci.Function!=adapter.Function))return false;
        return c.Luid!=null||adapter.Interop.Contains(c.Id)||adapter.Bus!=null&&adapter.Bus==c.Bus;
    }
    public static GpuBinding[] Bind(IEnumerable<PhysicalGpu> physical,IEnumerable<Card> devices){
        var adapters=physical.Where(a=>a.Hardware&&a.Luid!=0).GroupBy(a=>a.Luid).ToArray();
        var cards=devices.Where(c=>c.Id!=0).DistinctBy(c=>c.Id).ToArray();
        var views=adapters.Select(group=>group.First()).ToArray();
        var output=new List<GpuBinding>();
        foreach(var group in adapters){
            var a=group.First();
            if(group.Any(x=>x.Pci!=a.Pci||x.Bdf!=a.Bdf)||a.PhysicalCount is not (null or 1)||
               a.Vendor is not (0x10de or 0x1002 or 0x8086)){
                output.Add(new(a,null,null,"Не поддерживается этот производитель или связанная группа GPU."));
                continue;
            }
            // Require a bijection. A bus number is insufficient if more than
            // one board can match. A PCI conflict never yields to a name.
            var matches=cards.Where(c=>Match(a,c)).ToArray();
            var card=matches.Length==1&&views.Count(x=>Match(x,matches[0]))==1?matches[0]:null;
            bool sharedSlot=a.Bdf!=null&&views.Count(x=>x.Bdf==a.Bdf)>1;
            var uuid=card?.Uuid;
            bool repeated=uuid!=null&&cards.Count(x=>x.Uuid==uuid)>1;
            string identity=!repeated&&uuid!=null?"uuid:"+uuid:
                !sharedSlot&&a.Bdf!=null?"pci:"+(card?.Address?.ToString()??a.Bdf):"session:"+a.Luid.ToString("X16");
            string key=Wire.Hash("ByteBridge GPU v2|"+a.Pci+"|"+identity);
            output.Add(new(a,card,key,card==null?"Устройство OpenCL не подтверждено для этого адаптера.":null));
        }
        return output.ToArray();
    }
    public static GpuBinding Select(GpuBinding[] choices,string key){
        var found=choices.Where(x=>x.Key!=null&&x.Key==key).ToArray();
        if(found.Length!=1)throw new Stop("Выбранная видеокарта отключена или изменилась. Выберите GPU повторно.");
        return found[0];
    }
    public static void Confirm(long? expected,long? actual,string api){
        if(expected is null or 0||actual!=expected)
            throw new Stop(api+" · не подтверждён выбранный физический адаптер.",protection:true);
    }
    public static void ConfirmQueue(nint expected,nint actual){
        if(expected==0||actual!=expected)throw new Stop("OpenCL · очередь создана для другого устройства.",protection:true);
    }
    public static bool SensorMatch(PhysicalGpu gpu,IEnumerable<PhysicalGpu> adapters,string? deviceId,int? bus=null,int? slot=null){
        if(bus!=null&&gpu.Bus!=null&&gpu.Bus!=bus||slot!=null&&gpu.Slot!=null&&gpu.Slot!=slot)return false;
        if(GraphicsInfo.PciDisagrees(gpu.Pci,deviceId))return false;
        var candidates=adapters.Where(x=>x.Vendor==gpu.Vendor).ToArray();
        if(bus!=null&&gpu.Bus==bus&&(slot==null||gpu.Slot==slot)&&
           candidates.Count(x=>x.Bus==bus&&(slot==null||x.Slot==slot))==1)return true;
        if(string.IsNullOrEmpty(deviceId)||!deviceId.Contains($"VEN_{gpu.Vendor:X4}&DEV_{gpu.Device:X4}",StringComparison.OrdinalIgnoreCase))return false;
        return candidates.Count(a=>!GraphicsInfo.PciDisagrees(a.Pci,deviceId))==1;
    }
}
