using System.Runtime.InteropServices;
using System.Text;

namespace ByteBridge;

// All exports are optional: old GeForce drivers may only have the legacy names.
// Never pick an adapter by its enumeration index. Do not search the current directory.
internal sealed class Nvml(Report report) : IDisposable {
    nint library,gpu;
    bool started;
    public bool Ready=>gpu!=0;
    public long? Memory,Free;
    public uint? MaxC,MemoryMaxC;
    public string? Pci,Bios,Uuid,SerialHash;
    public uint BusWidth;
    [StructLayout(LayoutKind.Sequential)] struct Mem { public ulong total,free,used; }
    [StructLayout(LayoutKind.Sequential)] struct Use { public uint gpu,mem; }
    [StructLayout(LayoutKind.Sequential)] struct Field {
        public uint id,scope;
        public long timestamp,latency;
        public int type,status;
        public ulong data;
    }
    delegate int InitOrShutdown();
    delegate int GetDevice(string bus,out nint dev);
    delegate int GetUInt(nint dev,out uint value);
    delegate int GetIndexedUInt(nint dev,uint index,out uint value);
    delegate int GetText(nint dev,StringBuilder buf,uint len);
    delegate int GetPci(nint dev,[Out] byte[] buf);
    delegate int GetMem(nint dev,out Mem mem);
    delegate int GetUse(nint dev,out Use use);
    delegate int GetFlags(nint dev,out ulong flags);
    delegate int GetFields(nint dev,int count,ref Field field);
    readonly Dictionary<string,Delegate?> exports=new();
    T? Api<T>(string name) where T:Delegate {
        if(library==0)return null;
        if(!exports.TryGetValue(name,out var entry)) {
            if(NativeLibrary.TryGetExport(library,name,out var addr))
                entry=Marshal.GetDelegateForFunctionPointer<T>(addr);
            exports[name]=entry;
        }
        return (T?)entry;
    }
    public void Bind(int? bus,GraphicsAddress? address) {
        if(!bus.HasValue||bus<0||bus>255)return;
        foreach(string directory in new[] {
            Environment.SystemDirectory,
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"NVIDIA Corporation","NVSMI")
        }) {
            if(Path.IsPathFullyQualified(directory)&&NativeLibrary.TryLoad(Path.Combine(directory,"nvml.dll"),out library))break;
        }
        var init=Api<InitOrShutdown>("nvmlInit_v2")??Api<InitOrShutdown>("nvmlInit");
        var bind=Api<GetDevice>("nvmlDeviceGetHandleByPciBusId_v2")??Api<GetDevice>("nvmlDeviceGetHandleByPciBusId");
        if(bind==null||init==null||init()!=0)return;
        started=true;
        // Only fall back to the legacy address on drivers without the KHR tuple.
        var target=address??new GraphicsAddress(0,(uint)bus.Value,0,0);
        if(bind(target.ToString(),out var dev)!=0||dev==0)return;
        var pci=Api<GetPci>("nvmlDeviceGetPciInfo_v3")??Api<GetPci>("nvmlDeviceGetPciInfo_v2");
        byte[] data=new byte[128];
        if(pci!=null&&pci(dev,data)==0) {
            uint id=BitConverter.ToUInt32(data,28),sub=BitConverter.ToUInt32(data,32);
            if(!target.MatchesNvidiaPci(data))
                throw new Stop("NVML вернул данные другого адаптера PCI. Нагрузка запрещена.",protection:true);
            Pci=$"VEN_10DE&DEV_{id>>16:X4}&SUBSYS_{sub:X8}";
        }
        // A successful handle lookup alone does not establish PCI identity.
        // Leave this optional source unavailable when the driver cannot prove it.
        if(Pci==null)return;
        gpu=dev;
        string? ReadText(string name) {
            var text=new StringBuilder(128);
            return Api<GetText>(name)?.Invoke(dev,text,128)==0 ? text.ToString() : null;
        }
        if(Api<GetUInt>("nvmlDeviceGetMemoryBusWidth") is {} widthApi&&widthApi(dev,out uint width)==0&&width is >0 and <=16384)
            BusWidth=width;
        uint? ReadLimit(string name)=>Api<GetUInt>(name) is {} get&&get(dev,out var value)==0?value:null;
        GraphicsInfo.PcieLimits(report,ReadLimit("nvmlDeviceGetMaxPcieLinkGeneration"),ReadLimit("nvmlDeviceGetMaxPcieLinkWidth"));
        string? arch=ReadLimit("nvmlDeviceGetArchitecture") switch {
            2=>"Kepler",3=>"Maxwell",4=>"Pascal",5=>"Volta",6=>"Turing",7=>"Ampere",
            8=>"Ada Lovelace",9=>"Hopper",10=>"Blackwell",13=>"Rubin",_=>null
        };
        if(arch!=null)report.Field("Архитектура NVIDIA по NVML",arch);
        if(ReadLimit("nvmlDeviceGetNumGpuCores") is uint cores and >0 and <=1048576)
            report.Field("Ядра GPU по NVML",cores);
        if(Api<GetIndexedUInt>("nvmlDeviceGetMaxClockInfo") is {} clocks) {
            if(clocks(dev,0,out uint coreMax)==0&&coreMax is >0 and <=30000)
                report.Field("Максимальная частота графики по NVML, МГц",coreMax);
            if(clocks(dev,2,out uint memMax)==0&&memMax is >0 and <=100000)
                report.Field("Максимальная частота памяти по NVML, МГц",memMax);
        }
        if(ReadLimit("nvmlDeviceGetPowerManagementDefaultLimit") is uint watts and >0 and <=3000000)
            report.Field("Штатный лимит мощности по NVML, Вт",watts/1000d);
        SerialHash=Wire.Id(ReadText("nvmlDeviceGetSerial"));
        Uuid=ReadText("nvmlDeviceGetUUID");
        Bios=ReadText("nvmlDeviceGetVbiosVersion");
        UpdateMemory();
        if(Api<GetIndexedUInt>("nvmlDeviceGetTemperatureThreshold") is {} threshold) {
            foreach(uint k in new uint[]{1,3})
                if(threshold(dev,k,out uint temp)==0 && temp is >=40 and <=145)
                    MaxC=Math.Min(MaxC??temp,temp);
            if(threshold(dev,2,out uint mem)==0 && mem is >=40 and <=145) {
                MemoryMaxC=mem;
            }
        }
    }
    internal void UpdateMemory() {
        if(!Ready)return;
        if(Api<GetMem>("nvmlDeviceGetMemoryInfo") is {} memory && memory(gpu,out var m)==0 &&
           m.total>0 && m.free<=m.total && m.used<=m.total) {
            Memory=(long)(m.total>>20); Free=(long)(m.free>>20);
        } else if(Free.HasValue) throw ThrottleMonitor.Lost(report,"свободная VRAM NVML");
    }

    // Field 82 is VRAM temperature. 308 is the direct GPU temperature on recent NVML.
    // T.Limit fields express headroom and must never be treated as absolute temperatures.
    double? FieldTemperature(uint id) {
        var entry=new Field{id=id};
        if(Api<GetFields>("nvmlDeviceGetFieldValues")?.Invoke(gpu,1,ref entry)!=0||entry.status!=0||entry.id!=id)return null;
        long age=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()-entry.timestamp/1000;
        if(age is < -1000 or > 5000)return null;
        double value=entry.type switch {
            0=>BitConverter.UInt64BitsToDouble(entry.data),
            1 or 2=>(uint)entry.data,
            3=>entry.data,
            4=>(long)entry.data,
            5=>(int)entry.data,
            6=>(ushort)entry.data,
            _=>double.NaN
        };
        return value is >=5 and <=145 ? value : null;
    }
    public double? Temperature() {
        if(!Ready)return null;
        if(Api<GetIndexedUInt>("nvmlDeviceGetTemperature") is {} api && api(gpu,0,out uint t)==0 && t is >=5 and <=145)return t;
        return FieldTemperature(308);
    }
    public double? MemoryTemperature()=>Ready?FieldTemperature(82):null;
    public ThrottleFlags? Reasons() {
        if(!Ready)return null;
        var current=Api<GetFlags>("nvmlDeviceGetCurrentClocksEventReasons");
        if(current!=null&&current(gpu,out var value)==0)return ThrottleFlags.Nvidia(value);
        var legacy=Api<GetFlags>("nvmlDeviceGetCurrentClocksThrottleReasons");
        return legacy!=null&&legacy(gpu,out var old)==0?ThrottleFlags.Nvidia(old):null;
    }
    // NVML_ERROR_NOT_SUPPORTED is specific to this bound adapter.
    // Cache only explicit capability failures for optional metrics. Never
    // reuse readings, suppress a retry on transient errors, or cache alarms.
    const int NotSupported=3;
    bool noUsage,noWatts;
    readonly HashSet<uint> unsupportedClocks=[];
    public double? Clock(uint index){
        if(!Ready||unsupportedClocks.Contains(index)||Api<GetIndexedUInt>("nvmlDeviceGetClockInfo") is not {} get)return null;
        int code=get(gpu,index,out var v);
        if(code==NotSupported)unsupportedClocks.Add(index);
        return code==0&&v is >0 and <100000?v:null;
    }
    public (uint? Generation,uint? Width) Link(){
        uint? Current(string key)=>Ready&&Api<GetUInt>(key) is {} api&&api(gpu,out uint n)==0?n:null;
        return (Current("nvmlDeviceGetCurrPcieLinkGeneration"),Current("nvmlDeviceGetCurrPcieLinkWidth"));
    }
    public double? FanPct(uint index) {
        if(!Ready)return null;
        if(Api<GetIndexedUInt>("nvmlDeviceGetFanSpeed_v2") is {} fan&&fan(gpu,index,out uint pct)==0&&pct<=150)return pct;
        return index==0&&Api<GetUInt>("nvmlDeviceGetFanSpeed") is {} single&&single(gpu,out uint speed)==0&&speed<=150?speed:null;
    }
    public double? LimitWatts()=>Ready&&Api<GetUInt>("nvmlDeviceGetEnforcedPowerLimit") is {} cap&&cap(gpu,out uint mw)==0&&mw>0?mw/1000d:null;
    public double? Watts(){
        if(!Ready||noWatts||Api<GetUInt>("nvmlDeviceGetPowerUsage") is not {} get)return null;
        int code=get(gpu,out var mw);
        if(code==NotSupported)noWatts=true;
        return code==0&&mw is >0 and <3000000?Math.Round(mw/1000d,1):null;
    }
    public (double? Core,double? Memory) Utilization() {
        if(!Ready||noUsage||Api<GetUse>("nvmlDeviceGetUtilizationRates") is not {} get)return default;
        int code=get(gpu,out Use v);
        if(code==NotSupported)noUsage=true;
        if(code!=0)return default;
        return (v.gpu<=100?v.gpu:null,v.mem<=100?v.mem:null);
    }
    public void Dispose() {
        if(started)Api<InitOrShutdown>("nvmlShutdown")?.Invoke();
        if(library!=0)NativeLibrary.Free(library);
        started=false; library=gpu=0;
    }
}
