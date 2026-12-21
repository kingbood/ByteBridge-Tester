using System.Reflection;
using System.Runtime.InteropServices;
using LibreHardwareMonitor.Hardware.Gpu;

namespace ByteBridge;

// Windows SDK d3dkmthk.h. WDDM reports GPU temperature in tenths of a degree,
// memory frequency in Hz, and power as a relative percentage (never used as watts).
internal sealed unsafe partial class DirectXStress {
    [StructLayout(LayoutKind.Sequential)] struct AdapterPerf {
        public uint PhysicalAdapterIndex;
        public ulong MemoryFrequency,MaxFrequency,MaxFrequencyOC,MemoryBandwidth,PcieBandwidth;
        public uint FanRPM,Power,Temperature;
        public byte PowerStateOverride;
    }
    [StructLayout(LayoutKind.Sequential)] struct AdapterCaps {
        public uint PhysicalAdapterIndex;
        public ulong MaxMemoryBandwidth,MaxPcieBandwidth;
        public uint MaxFanRpm,TemperatureMax,TemperatureWarning;
    }
    internal static (int? Warning,int? Maximum) WindowsLimits(long? luid) {
        if(luid is null or 0||sizeof(AdapterCaps)!=40)return default;
        try {
            OpenAdapter adapter=new(){Low=(uint)luid.Value,High=(int)(luid.Value>>32)};
            if(D3DKMTOpenAdapterFromLuid(&adapter)!=0)return default;
            try {
                uint count=0;
                QueryInfo query=new(){Handle=adapter.Handle,Type=30,Data=&count,Size=sizeof(uint)};
                if(D3DKMTQueryAdapterInfo(&query)!=0||count!=1)return default;
                AdapterCaps caps=default;
                query=new(){Handle=adapter.Handle,Type=63,Data=&caps,Size=(uint)sizeof(AdapterCaps)};
                if(D3DKMTQueryAdapterInfo(&query)!=0)return default;
                return (GpuThermals.DeciC(caps.TemperatureWarning),GpuThermals.DeciC(caps.TemperatureMax));
            } finally { D3DKMTCloseAdapter(&adapter.Handle); }
        } catch(EntryPointNotFoundException) { return default; }
    }

    // Keep only the handle for the identified LUID, never a temperature.
    // Re-check the physical adapter count and get fresh data on every read.
    internal sealed class WindowsSensorSession(long? luid) : IDisposable {
        uint handle;
        public (double? Temp,double? Rpm,double? MemoryMhz) Read(){
            if(luid is null or 0)return default;
            try{
                if(handle==0){
                    OpenAdapter adapter=new(){Low=(uint)luid.Value,High=(int)(luid.Value>>32)};
                    if(D3DKMTOpenAdapterFromLuid(&adapter)!=0)return default;
                    handle=adapter.Handle;
                }
                uint count=0;
                QueryInfo query=new(){Handle=handle,Type=30,Data=&count,Size=sizeof(uint)};
                if(D3DKMTQueryAdapterInfo(&query)!=0||count!=1){Dispose();return default;}
                AdapterPerf perf=default;
                query=new(){Handle=handle,Type=62,Data=&perf,Size=(uint)sizeof(AdapterPerf)};
                if(D3DKMTQueryAdapterInfo(&query)!=0)return default;
                return (perf.Temperature is >=50 and <=1450 ? perf.Temperature/10d:null,
                        perf.FanRPM is >0 and <30000 ? perf.FanRPM:null,
                        perf.MemoryFrequency is >0 and <100000000000 ? perf.MemoryFrequency/1e6:null);
            }catch(EntryPointNotFoundException){return default;}
        }
        public void Dispose(){
            uint closing=handle;handle=0;
            if(closing!=0)D3DKMTCloseAdapter(&closing);
        }
    }
}

// LHM 0.9.6 owns the selected ADL and IGCL contexts. Only borrow handles during
// the worker run. If the binding changes, omit the optional flag source instead
// of opening a second context or selecting another card by index.
internal sealed unsafe class DriverReasons {
    readonly nint amdContext,intelDevice;
    readonly int amdIndex;
    nint frequency;
    bool initialized;
    uint amdMask;
    public string Source=>amdContext!=0?"AMD ADL · PMLog":intelDevice!=0?"Intel IGCL · GPU":"Драйвер GPU";
    public DriverReasons(GenericGpu? gpu) {
        if(gpu==null)return;
        static object? Member(object? o,string name)=>o?.GetType().GetField(name,BindingFlags.NonPublic|BindingFlags.Instance)?.GetValue(o);
        if(gpu.GetType().Name=="AmdGpu" && Member(gpu,"_context") is nint context &&
           int.TryParse(gpu.Identifier.ToString().Split('/').Last(),out int index) && index>=0) {
            amdContext=context; amdIndex=index;
        }
        var adapter=gpu.GetType().Name switch {
            "IntelDiscreteGpu"=>Member(gpu,"_handle"),
            "IntelIntegratedGpu"=>Member(gpu,"_igclHandle"),
            _=>null
        };
        if(adapter?.GetType().Name=="ctl_device_adapter_handle_t" && Member(adapter,"pNext") is nint device)intelDevice=device;
    }
    public ThrottleFlags? Read() {
        try {
            if(amdContext!=0)return ReadAmd();
            if(intelDevice!=0)return ReadIntel();
        } catch(Exception e) when(e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException) { }
        return null;
    }

    [StructLayout(LayoutKind.Sequential)] struct PmLog {
        public int size;
        public fixed int pairs[256*2]; // ADLSingleSensorData { int supported, value; }
    }
    [DllImport("atiadlxx.dll",CallingConvention=CallingConvention.Cdecl,ExactSpelling=true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern int ADL2_New_QueryPMLogData_Get(nint context,int index,PmLog* data);
    ThrottleFlags? ReadAmd() {
        var log=new PmLog{size=sizeof(PmLog)};
        if(ADL2_New_QueryPMLogData_Get(amdContext,amdIndex,&log)!=0)return null;
        // Only use explicit percentage channels. The meaning of the older aggregate
        // ADL_PMLOG_THROTTLER_STATUS bitset varies between chip families.
        uint supported=0;
        bool thermal=false,power=false,hasTemp=false,hasPower=false;
        for(int i=52;i<=70;i++) {
            if(log.pairs[i*2]!=1)continue;
            int value=log.pairs[i*2+1];
            if(value is <0 or >100)continue;
            if(i<=63) {hasTemp=true;thermal|=value!=0;}       // TEMP_EDGE through TEMP_PLX
            else if(i>=67) {hasPower=true;power|=value!=0;}   // PPT0 through PPT3
            else continue;
            supported|=1u<<(i-52);
        }
        if(!hasTemp || (amdMask&supported)!=amdMask)return null;
        amdMask=supported;
        return new ThrottleFlags(thermal,hasPower?power:null,null);
    }

    [StructLayout(LayoutKind.Sequential)] struct FreqProps {
        public uint size;
        public byte version;
        public int type;
        public byte canControl;
        public double min,max;
    }
    [StructLayout(LayoutKind.Sequential)] struct FreqState {
        public uint size;
        public byte version;
        public double voltage,request,tdp,efficient,actual;
        public uint reasons;
    }
    [DllImport("ControlLib.dll",CallingConvention=CallingConvention.Cdecl,ExactSpelling=true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern int ctlEnumFrequencyDomains(nint device,uint* count,nint* domains);
    [DllImport("ControlLib.dll",CallingConvention=CallingConvention.Cdecl,ExactSpelling=true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern int ctlFrequencyGetProperties(nint domain,FreqProps* props);
    [DllImport("ControlLib.dll",CallingConvention=CallingConvention.Cdecl,ExactSpelling=true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern int ctlFrequencyGetState(nint domain,FreqState* state);
    nint FindGpuDomain() {
        uint count=0;
        if(ctlEnumFrequencyDomains(intelDevice,&count,null)!=0||count is 0 or >64)return 0;
        nint* handles=stackalloc nint[64];
        if(ctlEnumFrequencyDomains(intelDevice,&count,handles)!=0||count>64)return 0;
        nint result=0;
        for(int i=0;i<count;i++) {
            var props=new FreqProps{size=(uint)sizeof(FreqProps)};
            if(handles[i]==0||ctlFrequencyGetProperties(handles[i],&props)!=0||props.type!=0)continue;
            if(result!=0)return 0;
            result=handles[i];
        }
        return result;
    }
    ThrottleFlags? ReadIntel() {
        if(!initialized) { initialized=true;frequency=FindGpuDomain(); }
        var state=new FreqState{size=(uint)sizeof(FreqState)};
        return frequency!=0 && ctlFrequencyGetState(frequency,&state)==0 ? ThrottleFlags.IntelGpu(state.reasons) : null;
    }
}
