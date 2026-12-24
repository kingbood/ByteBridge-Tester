using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using LibreHardwareMonitor.Hardware;
using Microsoft.Win32.SafeHandles;

namespace ByteBridge;

// No paths, executable names, driver commands, writes or block contents on this protocol.
internal sealed class HardwareBridge : IDisposable {
    const string Service="ByteBridgeHardware", Pipe="ByteBridge.Hardware.1";
    [DllImport("advapi32",CharSet=CharSet.Unicode)] static extern nint OpenSCManager(string? machine,string? database,int access);
    [DllImport("advapi32",CharSet=CharSet.Unicode)] static extern nint OpenService(nint manager,string name,int access);
    [DllImport("advapi32")] static extern bool QueryServiceStatusEx(nint service,int level,[Out]int[] data,int length,out int used);
    [DllImport("advapi32")] static extern bool CloseServiceHandle(nint handle);
    [DllImport("kernel32")] static extern bool GetNamedPipeServerProcessId(SafePipeHandle handle,out int pid);
    static int Pid()=>hosting||SensorAccess.Elevated()?0:Running(Service);
    internal static bool Configured=>Running(Service)!=0&&Running("PawnIO")!=0;
    static int Running(string name){
        if(!OperatingSystem.IsWindows())return 0;
        var scm=OpenSCManager(null,null,1);
        if(scm==0)return 0;
        try{
            var service=OpenService(scm,name,4);
            if(service==0)return 0;
            try{
                var info=new int[9];
                if(!QueryServiceStatusEx(service,0,info,36,out _)||info[1]!=4)return 0;
                // Kernel drivers have no process id.
                return name==Service?info[7]:1;
            }finally{CloseServiceHandle(service);}
        }finally{CloseServiceHandle(scm);}
    }
    public static bool Active=>Pid()!=0;
    readonly NamedPipeClientStream client=new(".",Pipe,PipeAccessRights.ReadWrite|PipeAccessRights.Synchronize,PipeOptions.Asynchronous,TokenImpersonationLevel.Identification,HandleInheritability.None);
    public HardwareBridge(){
        try{
            client.Connect(2500);
            if(!GetNamedPipeServerProcessId(client.SafePipeHandle,out int pid)||pid<=0||pid!=Pid())throw new IOException();
        }catch{Dispose();throw Lost();}
    }
    static Stop Lost()=>new("Служба ByteBridge Hardware не отвечает. Проверьте её состояние в Windows.",protection:true);
    public void Dispose()=>client.Dispose();
    bool firstCpu=true;
    public T Ask<T>(byte op,long offset=0,int count=0){
        using var timeout=new CancellationTokenSource(op==1&&!firstCpu?2200:15000);
        try{
            byte[] request=new byte[13];
            request[0]=op;BitConverter.TryWriteBytes(request.AsSpan(1),offset);BitConverter.TryWriteBytes(request.AsSpan(9),count);
            client.WriteAsync(request,timeout.Token).AsTask().GetAwaiter().GetResult();
            client.ReadExactlyAsync(request.AsMemory(0,4),timeout.Token).AsTask().GetAwaiter().GetResult();
            int len=BitConverter.ToInt32(request);
            if(len is 0 or >262144 or < -16384)throw new IOException();
            byte[] data=new byte[Math.Abs(len)];
            client.ReadExactlyAsync(data,timeout.Token).AsTask().GetAwaiter().GetResult();
            if(len<0){
                var err=JsonSerializer.Deserialize<Problem>(data)!;
                throw new Stop(err.Text,err.Fault,err.Protection);
            }
            return JsonSerializer.Deserialize<T>(data)!;
        }catch(Stop){throw;}catch{Dispose();throw Lost();}
    }
    record Problem(string Text,bool Fault,bool Protection);
    internal sealed record Snapshot(Sample Sensor,string? Source,string State,int? Target,double? Margin,ThrottleFlags? Flags,long Stamp,int? Junction=null);
    internal Snapshot Cpu(){
        // Initial JIT and driver discovery can outlive the first sample.
        // Discard it and re-read only before the workload is allowed to start.
        for(int i=0;i<2;i++){
            var s=Ask<Snapshot>(1);
            if(Stopwatch.GetElapsedTime(s.Stamp).TotalSeconds is >=0 and <=1.5){
                firstCpu=false;
                return s;
            }
            if(!firstCpu)break;
        }
        throw Lost();
    }
    internal Sample? Inspect(){
        try{return Cpu().Sensor;}catch{return null;}
    }
    internal sealed record Timing(string Name,double Value);
    internal static BoardReading[] Board(){
        if(Active)try{using var client=new HardwareBridge();return client.Ask<BoardReading[]>(10);}catch{}
        return BoardSensors.Snapshot();
    }
    // A monitor belongs to one worker. Never substitute a different set of
    // CPU channels on a reconnect under load.
    sealed class Sensors:IDisposable {
        readonly Computer pc=new();
        readonly Report report=new(new Plan("cpu",60)){
            Vendor=System.Runtime.Intrinsics.X86.X86Base.CpuId(0,0).Ebx==0x756e6547?"GenuineIntel":"AuthenticAMD"};
        readonly ProcessorMonitor monitor;
        readonly ThermalWatch dimms;
        public Sensors(){
            try{
                pc.Open();pc.IsCpuEnabled=true;
                try{pc.IsMemoryEnabled=true;}catch{}
                Worker.WarmSensors(pc);
                monitor=new(report,pc);dimms=new(report);
            }catch{pc.Close();throw;}
        }
        public Timing[][] Timings()=>pc.Hardware.Where(d=>d.HardwareType==HardwareType.Memory)
            .Select(d=>d.Sensors.Where(s=>s.SensorType==SensorType.Timing&&s.Value is >0&&float.IsFinite(s.Value.Value))
                .Select(s=>new Timing(s.Name.Split(' ')[0],s.Value!.Value)).Take(64).ToArray())
            .Where(s=>s.Length>0).Take(64).ToArray();
        public Snapshot Read(){
            dimms.Begin();
            double? memory=null;
            foreach(var d in pc.Hardware.Where(d=>d.HardwareType==HardwareType.Memory)){
                d.Update();
                foreach(var s in d.Sensors.Where(s=>s.Name.StartsWith("DIMM #")))
                    memory=ThermalWatch.Maximum(memory,dimms.Lhm(s));
            }
            dimms.Complete();
            long stamp=Stopwatch.GetTimestamp();
            var sensor=monitor.Read() with{MemoryC=memory};
            return new(sensor,monitor.Source,monitor.SensorState,monitor.CoolingTarget,monitor.Margin,monitor.Flags,stamp,monitor.Junction);
        }
        public void Dispose(){monitor.Dispose();pc.Close();}
    }

    static readonly SemaphoreSlim diskSlot=new(1,1);
    static readonly object boardLock=new();
    static long lastBoard;
    static BoardReading[] cachedBoard=[];
    static BoardReading[] ReadBoard(){
        lock(boardLock){
            if(lastBoard==0||Stopwatch.GetElapsedTime(lastBoard).TotalSeconds>4){
                cachedBoard=BoardSensors.Snapshot();
                lastBoard=Stopwatch.GetTimestamp();
            }
            return cachedBoard;
        }
    }
    static readonly object sensorLock=new();
    static async Task Serve(NamedPipeServerStream pipe,CancellationToken shutdown){
        using var connection=pipe;
        using var lease=CancellationTokenSource.CreateLinkedTokenSource(shutdown);
        var token=lease.Token;
        byte[] frame=new byte[13];
        Sensors? sensors=null;
        Worker.DriveAccess? disk=null;
        bool locked=false;
        try{
            while(true){
                lease.CancelAfter(30000);
                await pipe.ReadExactlyAsync(frame,token);
                byte op=frame[0];
                long offset=BitConverter.ToInt64(frame,1);
                int count=BitConverter.ToInt32(frame,9);
                bool error=false;
                byte[] data;
                try{
                    object response;
                    if(op==10&&disk==null&&sensors==null)response=ReadBoard();
                    else if(op is 1 or 9&&disk==null){
                        lock(sensorLock){sensors??=new();response=op==1?sensors.Read():sensors.Timings();}
                    }else if(op is 2 or 3&&disk==null&&sensors==null){
                        if(!diskSlot.Wait(0))throw new Stop("Идёт проверка другого накопителя.");
                        locked=true;
                        disk=new Worker.DriveAccess(op==2);response=disk.Cards;
                    }else if(disk!=null){
                        response=op switch{
                            4=>disk.Select(count),
                            5=>disk.Poll(),
                            6=>disk.Open(),
                            7=>disk.Block(offset,count),
                            8=>disk.Verify(),
                            _=>throw new IOException()
                        };
                    }else return;
                    data=JsonSerializer.SerializeToUtf8Bytes(response);
                }catch(Exception e){
                    error=true;
                    data=JsonSerializer.SerializeToUtf8Bytes(e is Stop st?new Problem(st.Message,st.Fault,st.Protection):
                        new Problem("Служба не получила данные устройства.",false,true));
                }
                await pipe.WriteAsync(BitConverter.GetBytes(error?-data.Length:data.Length),token);
                await pipe.WriteAsync(data,token);
                if(error)return;
            }
        }catch(Exception){}finally{
            lock(sensorLock)sensors?.Dispose();
            try{disk?.Dispose();}finally{if(locked)diskSlot.Release();}
        }
    }
    static async Task Listen(CancellationToken token){
        var acl=new PipeSecurity();
        acl.SetAccessRuleProtection(true,false);
        void Rule(WellKnownSidType sid,PipeAccessRights rights,AccessControlType type)=>
            acl.AddAccessRule(new(new SecurityIdentifier(sid,null),rights,type));
        Rule(WellKnownSidType.NetworkSid,PipeAccessRights.FullControl,AccessControlType.Deny);
        Rule(WellKnownSidType.LocalSystemSid,PipeAccessRights.FullControl,AccessControlType.Allow);
        Rule(WellKnownSidType.InteractiveSid,PipeAccessRights.ReadWrite|PipeAccessRights.Synchronize,AccessControlType.Allow);
        using var slots=new SemaphoreSlim(6,6);
        while(true){
            await slots.WaitAsync(token);
            var p=NamedPipeServerStreamAcl.Create(Pipe,PipeDirection.InOut,8,PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous,8192,8192,acl);
            try{await p.WaitForConnectionAsync(token);}catch{p.Dispose();throw;}
            _=Task.Run(async ()=>{try{await Serve(p,token);}finally{if(!token.IsCancellationRequested)slots.Release();}});
        }
    }
    delegate void Entry(int argc,nint argv);
    delegate int Handler(int control,int type,nint data,nint context);
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct Table { public string Name;public Entry Main; }
    [DllImport("advapi32",CharSet=CharSet.Unicode)] static extern bool StartServiceCtrlDispatcher([In]Table[] entries);
    [DllImport("advapi32",CharSet=CharSet.Unicode)] static extern nint RegisterServiceCtrlHandlerEx(string name,Handler handler,nint context);
    [DllImport("advapi32")] static extern bool SetServiceStatus(nint service,int[] status);
    static readonly CancellationTokenSource exit=new();
    static nint status;
    static bool hosting;
    static void Status(int state,int code=0)=>SetServiceStatus(status,[16,state,state==4?5:0,code,0,0,state==3?5000:0]);
    static readonly Handler handler=(c,_,_,_)=>{if(c is 1 or 5){Status(3);exit.Cancel();}return 0;};
    static readonly Entry entry=(_,_)=>{
        status=RegisterServiceCtrlHandlerEx(Service,handler,0);
        if(status==0)return;
        try{
            var listener=Listen(exit.Token);
            if(!listener.IsCompleted)Status(4);
            listener.GetAwaiter().GetResult();
        }catch(OperationCanceledException){}catch{Status(1,1064);return;}
        Status(1);
    };
    public static void Host(){
        hosting=true;
        StartServiceCtrlDispatcher([new Table{Name=Service,Main=entry},default]);
    }
}
