using System.Runtime.InteropServices;

namespace ByteBridge;

// Display-only sampler. No hardware probe, WMI or extra OpenCL context.
sealed class HeaderMonitor : IDisposable {
    [DllImport("powrprof.dll")]
    static extern uint CallNtPowerInformation(int level,nint input,uint size,[Out] uint[] output,uint bytes);
    // PROCESSOR_POWER_INFORMATION has six ULONGs per logical processor.
    // Use the OS-reported current clock only if the hardware reading is absent.
    static double? Clock(){
        var buffer=new uint[6*Environment.ProcessorCount];
        if(CallNtPowerInformation(11,0,0,buffer,(uint)buffer.Length*4)!=0)return null;
        uint mhz=0;
        for(int i=2;i<buffer.Length;i+=6)mhz=Math.Max(mhz,buffer[i]);
        return mhz is >0 and <50000?mhz:null;
    }
    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out ulong idle,out ulong kernel,out ulong user);
    [DllImport("pdh.dll")] static extern uint PdhOpenQueryW(nint source,nint data,out nint query);
    [DllImport("pdh.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern uint PdhAddEnglishCounterW(nint query,string path,nint data,out nint counter);
    [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(nint query);
    [DllImport("pdh.dll")] static extern uint PdhGetFormattedCounterArrayW(nint counter,uint format,ref uint bytes,out uint count,nint data);
    [DllImport("pdh.dll")] static extern uint PdhCloseQuery(nint query);
    // PDH_FMT_COUNTERVALUE_ITEM_W for the win-x64 target.
    [StructLayout(LayoutKind.Sequential)] struct Entry {public nint Name; public uint Status; public double Value;}
    ulong idle,total;
    nint query,counter;
    bool attempted;
    double? Cpu(){
        if(!GetSystemTimes(out var i,out var k,out var u))return null;
        ulong now=k+u;
        double? load=total>0&&now>total&&i>=idle?Math.Clamp(100d*(1-(double)(i-idle)/(now-total)),0,100):null;
        total=now;idle=i;
        return load;
    }
    double? Gpu(){
        if(!attempted){
            attempted=true;
            if(PdhOpenQueryW(0,0,out query)!=0)return null;
            if(PdhAddEnglishCounterW(query,@"\GPU Engine(*)\Utilization Percentage",0,out counter)!=0)return null;
        }
        if(counter==0||PdhCollectQueryData(query)!=0)return null;
        uint bytes=0;
        const uint format=0x200;
        if(PdhGetFormattedCounterArrayW(counter,format,ref bytes,out _,0)!=0x800007d2||bytes==0||bytes>4194304)return null;
        int stride=Marshal.SizeOf<Entry>();
        nint buffer=Marshal.AllocHGlobal((int)bytes);
        try{
            if(PdhGetFormattedCounterArrayW(counter,format,ref bytes,out var count,buffer)!=0||count>bytes/stride)return null;
            // Windows provides per-process counters. Group by adapter and
            // engine, then show the busiest engine rather than adding engines.
            Dictionary<string,double> loads=new();
            for(int j=0;j<count;j++){
                var item=Marshal.PtrToStructure<Entry>(buffer+j*stride);
                if(item.Status>1||!double.IsFinite(item.Value)||item.Value<0)continue;
                var name=Marshal.PtrToStringUni(item.Name)??"";
                int pos=name.IndexOf("luid_",StringComparison.OrdinalIgnoreCase);
                if(pos<0)continue;
                string engine=name[pos..];
                loads[engine]=loads.GetValueOrDefault(engine)+item.Value;
            }
            return loads.Count==0?null:Math.Min(100,loads.Values.Max());
        }finally{Marshal.FreeHGlobal(buffer);}
    }
    public object Read(){
        var m=SystemMemory.Read();
        double? ram=m.TotalMiB>0?100d*(m.TotalMiB-m.AvailableMiB)/m.TotalMiB:null;
        double? gpu=null;
        try{gpu=Gpu();}catch(ExternalException){}
        return new{type="headerStats",cpu=Cpu(),cpuMhz=Clock(),ram,gpu,used=m.TotalMiB>0?(long?)(m.TotalMiB-m.AvailableMiB):null,total=m.TotalMiB,commit=m.CommitMiB};
    }
    public void Dispose(){if(query!=0)PdhCloseQuery(query);}
}

sealed partial class MainForm {
    string? activeMeterKind;
    bool meterSampleReady;
    string? MeterMode(){
        if(booting||checking||inspectorDrain!=null||updateCancel.IsCancellationRequested)return null;
        if(!busy)return "header";
        if(!meterSampleReady||worker==null)return null;
        return activeMeterKind switch {
            "gpu"=>SensorAccess.Check(null)=="open"?"headerCpu":null,
            "cpu" or "ram"=>"headerGpu",
            "ssd" or "hdd"=>"headerBoth",
            _=>null
        };
    }
    CancellationTokenSource? meterReader;
    async Task HeaderSensors(string mode){

        using var cancel=CancellationTokenSource.CreateLinkedTokenSource(updateCancel.Token);
        inspector=cancel;meterReader=cancel;
        try{
            await inspectionGate.WaitAsync(cancel.Token);
            try{
                Task Deliver(System.Text.Json.JsonElement data)=>InvokeAsync(()=>{
                    if(!IsDisposed&&inspector==cancel&&!cancel.IsCancellationRequested)
                        Send(new{type="headerDevices",data,mode});
                },cancel.Token);
                await Task.Run(()=>PumpInspector(mode,Deliver,cancel.Token),cancel.Token);
            }finally{inspectionGate.Release();}
        }catch(Exception){ /* Optional sensors may be unavailable. */ }
        finally{if(inspector==cancel)inspector=null;if(meterReader==cancel)meterReader=null;}
    }
    async Task MonitorHeader(){
        using var sampler=new HeaderMonitor();
        long retry=0;
        string? lastMode=null;
        while(!IsDisposed&&!Disposing){
            try{
                var mode=MeterMode();
                if(mode!=lastMode){
                    meterReader?.Cancel();
                    lastMode=mode;retry=0;
                }
                if(mode!=null&&inspector==null&&Environment.TickCount64>=retry){
                    retry=Environment.TickCount64+4000;
                    _=HeaderSensors(mode);
                }
                var data=await Task.Run(sampler.Read);
                if(!IsDisposed&&!Disposing)Send(data);
            }catch(Exception){if(IsDisposed||Disposing)return;}
            await Task.Delay(1500);
        }
    }
}
