using System.Diagnostics;
using System.Text;
using System.Text.Json;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.Hardware.Storage;

namespace ByteBridge;

// Local-only, read-only session. No report, fingerprint, transfer or stress plan.
internal static class Inspector {
    public static void Run() {
        using var output=new StreamWriter(Console.OpenStandardOutput(),new UTF8Encoding(false)){AutoFlush=true};
        using var input=new StreamReader(Console.OpenStandardInput(),Encoding.UTF8);
        var mode=input.ReadLine(); // parent assigns the job before sending anything
        if(mode is not ("overview" or "sensors" or "header" or "headerCpu" or "headerGpu" or "headerBoth"))return;
        using var single=new Mutex(false,@"Local\ByteBridge.Tester.Stress.v2");
        bool acquired=false;
        try {
            if(mode.StartsWith("header",StringComparison.Ordinal)){HeaderSensors(input,output,single,mode);return;}
            try {acquired=single.WaitOne(0);}
            catch(AbandonedMutexException){acquired=true;}
            if(!acquired){
                output.WriteLine(Wire.Json(new{error="В другом окне идёт диагностика. Закройте её и повторите."}));
                return;
            }
            if(mode=="overview"){
                output.WriteLine(Wire.Json(new{facts=SystemOverview.Read()}));
                return;
            }
            Observe(input,output);
        } catch(Exception){
            try {output.WriteLine(Wire.Json(new{error="Windows не вернула сведения об оборудовании. Попробуйте ещё раз."}));}
            catch(IOException){}
        } finally {if(acquired)single.ReleaseMutex();}
    }

    sealed record Channel(string Id,string Source,string Label,string Unit,double Value);

    // Keep driver calls in the disposable inspector process. Do not retain
    // the stress mutex between samples or enumerate disks for the header.
    static void HeaderSensors(StreamReader input,StreamWriter output,Mutex single,string mode){
        var access=SensorAccess.Check(null);
        var pc=new Computer();
        bool opened=false;
        var timer=Stopwatch.StartNew();
        try{
            using var bridge=mode!="headerGpu"&&HardwareBridge.Active?new HardwareBridge():null;
            do{
                // During a run the worker owns the stress lock and supplies its own device.
                // The companion reads only the other group, never the active GPU.
                if(mode=="header")try{if(!single.WaitOne(0))return;}catch(AbandonedMutexException){}
                try{
                    if(!opened){
                        pc.Open();opened=true;
                        if(mode!="headerGpu")try{pc.IsCpuEnabled=true;}catch(Exception){}
                        if(mode!="headerCpu")try{pc.IsGpuEnabled=true;}catch(Exception){}
                    }
                    var remote=bridge?.Cpu().Sensor;
                    var devices=new List<object>();
                    foreach(var hw in pc.Hardware){
                        bool cpu=hw.HardwareType==HardwareType.Cpu;
                        if(!cpu&&hw.HardwareType is not (HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel))continue;
                        var rows=new List<Channel>();
                        try{Sample(hw,rows,timer.Elapsed,0);}catch(Exception){continue;}
                        double? Value(string unit,params string[] names){
                            foreach(var name in names){
                                var row=rows.Find(s=>s.Unit==unit&&s.Label==name);
                                if(row!=null)return row.Value;
                            }
                            return null;
                        }
                        double? Peak(string unit)=>rows.Where(x=>x.Unit==unit&&x.Label.StartsWith("CPU Core #"))
                            .Select(x=>(double?)x.Value).Max();
                        devices.Add(new{cpu,name=Inventory.Clean(hw.Name),id=hw.Identifier.ToString(),
                            temp=cpu?remote?.Temp??Value("°C","CPU Package","Core Max","Core (Tctl/Tdie)")??Peak("°C"):Value("°C","GPU Core"),
                            load=cpu?remote?.Load??Value("%","CPU Total"):Value("%","GPU Core","GPU Render/Compute","D3D 3D"),mhz=cpu?remote?.Mhz??Peak("МГц")??Value("МГц","CPU Core"):Value("МГц","GPU Core","GPU Clock"),
                            volts=Value("В",cpu?"CPU Core":"GPU Core",cpu?"Vcore":"GPU Core Voltage"),
                            watts=(cpu?remote?.Watts:null)??Value("Вт",cpu?"CPU Package":"GPU Package","GPU Power"),
                            used=Value("МиБ","GPU Memory Used","D3D Dedicated Memory Used"),
                            total=Value("МиБ","GPU Memory Total","D3D Dedicated Memory Total")});
                    }
                    output.WriteLine(Wire.Json(new{devices,access}));
                }finally{if(mode=="header")single.ReleaseMutex();}
            }while(input.ReadLine()=="next");
        }finally{if(opened)pc.Close();}
    }

    // In LHM 0.9.6 Open marks the computer open only after all initial groups
    // succeed. Open without groups so one unavailable provider cannot prevent
    // the others from working or prevent Close from releasing their resources.
    static bool OpenSensors(Computer pc) {
        try {pc.Open();} catch(Exception){return false;}
        bool complete=true;
        try {pc.IsCpuEnabled=true;} catch(Exception){complete=false;}
        try {pc.IsGpuEnabled=true;} catch(Exception){complete=false;}
        try {pc.IsBatteryEnabled=true;} catch(Exception){complete=false;}
        try {
            // Applies only inside this separate monitoring process.
            StorageDevice.ThrottleInterval=TimeSpan.FromSeconds(5);
            pc.IsStorageEnabled=true;
        } catch(Exception){complete=false;}
        return complete;
    }

    static bool Sample(IHardware hw,List<Channel> rows,TimeSpan uptime,int battery) {
        hw.Update();
        bool isBattery=hw.HardwareType==HardwareType.Battery;
        var source=isBattery?$"Батарея {battery}":Inventory.Clean(hw.Name);
        if(source.Length==0)source=hw.HardwareType.ToString();
        bool temperature=false,stale=false;
        int before=rows.Count;
        foreach(var s in hw.Sensors){
            // LHM 0.9.6 timestamps every fourth value. Keep a short history
            // for changing readings only. Capacity labels can be static.
            bool dynamic=s.SensorType is SensorType.Temperature or SensorType.Voltage or SensorType.Current
                or SensorType.Fan or SensorType.Power or SensorType.Clock or SensorType.Load or SensorType.Throughput
                ||s.SensorType==SensorType.Level&&s.Name=="Charge Level";
            var history=dynamic?TimeSpan.FromSeconds(30):TimeSpan.Zero;
            if(s.ValuesTimeWindow!=history)s.ValuesTimeWindow=history;
            if(s.Value is not float v || !float.IsFinite(v))continue;
            if(s.SensorType==SensorType.Temperature){
                // NVMe limits and Intel thermal headroom are not temperatures.
                if(s.Name is "Warning Temperature" or "Critical Temperature" ||
                   s.Name.EndsWith("Distance to TjMax",StringComparison.OrdinalIgnoreCase))continue;
            }
            if(dynamic){
                var latest=s.Values.LastOrDefault().Time;
                var age=latest==default?uptime:DateTime.UtcNow-latest;
                if(!Inventory.SensorFresh(age,hw is StorageDevice)){stale=true;continue;}
            }
            double value=v;
            string? unit=s.SensorType switch{
                SensorType.Temperature when v is >0 and <150=>"°C",
                SensorType.Load when v is >=0 and <=100=>"%",
                SensorType.Level when isBattery&&s.Name=="Charge Level"&&v is >=0 and <=100=>"%",
                SensorType.Power when !isBattery&&v is >=0 and <=5000=>"Вт",
                SensorType.Clock when v is >0 and <=50000=>"МГц",
                SensorType.Voltage when v is >0 and <=100=>"В",
                SensorType.Current when !isBattery&&v is >=0 and <=1000=>"А",
                SensorType.Fan when v is >=0 and <=40000=>"об/мин",
                SensorType.Throughput when v is >=0 and <1e14f=>"МиБ/с",
                SensorType.SmallData when v>=0=>"МиБ",
                SensorType.Data when v>=0=>"ГиБ",
                _=>null
            };
            if(unit==null)continue;
            if(s.SensorType==SensorType.Throughput)value/=1048576d;
            if(rows.Count>=256)return false;
            string label=Inventory.Clean(s.Name);
            if(label.Length==0)continue;
            if(isBattery)label=label switch {
                "Charge Level"=>"Заряд","Voltage"=>"Напряжение","Battery Temperature"=>"Температура",_=>label};
            // LHM's battery identifier contains a device name and hardware tag.
            string id=isBattery?$"battery-{battery}-{s.SensorType}-{s.Index}":s.Identifier.ToString();
            rows.Add(new(id,source,label,unit,value));
            if(s.SensorType==SensorType.Temperature)temperature=true;
        }
        return !stale&&rows.Count>before && (temperature||isBattery||hw.HardwareType==HardwareType.Storage);
    }

    static void Observe(StreamReader input,StreamWriter output) {
        var pc=new Computer();
        try {
            var complete=OpenSensors(pc);
            var timer=Stopwatch.StartNew();
            var failedDisks=new Dictionary<IHardware,TimeSpan>();
            var board=new BoardSensors();
            using var bridge=HardwareBridge.Active?new HardwareBridge():null;
            bool legacy=CpuThermometry.Detect().UnsupportedAmd;
            var identities=new Dictionary<string,(string Source,string Label,string Unit)>();
            var batteries=new Dictionary<IHardware,int>();
            do {
                bool partial=!complete;
                var rows=new List<Channel>();
                if(bridge?.Inspect() is {} snapshot){
                    if(snapshot.Temp is double t)rows.Add(new("service-cpu","ByteBridge Hardware","CPU · максимум","°C",t));
                    if(snapshot.MemoryC is double m)rows.Add(new("service-dimm","ByteBridge Hardware","DIMM · максимум","°C",m));
                }
                if(legacy && LegacyAmdReference.Read() is double reference)
                    rows.Add(new("amd-reference","HWiNFO · справочно","CPU · датчик AMD","°C",reference));
                var ram=SystemMemory.Read();
                if(ram.TotalMiB>0&&ram.AvailableMiB<=ram.TotalMiB){
                    rows.Add(new("ram-used","Оперативная память","Занято","%",100d*(ram.TotalMiB-ram.AvailableMiB)/ram.TotalMiB));
                    rows.Add(new("ram-free","Оперативная память","Доступно","МиБ",ram.AvailableMiB));
                } else partial=true;
                foreach(var sensor in board.Poll())
                    rows.Add(new(sensor.Id,sensor.Source,sensor.Label,sensor.Unit,sensor.Value));

                IList<IHardware> devices;
                try {devices=pc.Hardware;} catch(Exception){devices=[];}
                if(devices.Count==0)partial=true;
                foreach(var old in failedDisks.Keys.Where(d=>!devices.Contains(d)).ToArray())failedDisks.Remove(old);
                foreach(var hw in devices){
                    int start=rows.Count;
                    try {
                        // A throttled Update after an exception could still expose
                        // the previous disk reading. Wait for a real retry.
                        if(failedDisks.TryGetValue(hw,out var retry)&&timer.Elapsed<retry){partial=true;continue;}
                        if(hw.HardwareType==HardwareType.Battery)batteries.TryAdd(hw,batteries.Count+1);
                        if(!Sample(hw,rows,timer.Elapsed,batteries.GetValueOrDefault(hw)))partial=true;
                        failedDisks.Remove(hw);
                    } catch(Exception){
                        partial=true;
                        rows.RemoveRange(start,rows.Count-start);
                        if(hw is StorageDevice)failedDisks[hw]=timer.Elapsed+StorageDevice.ThrottleInterval;
                    }
                }
                // Never splice two sensors into one graph. If an identifier
                // collides, omit both readings instead of taking the last one.
                var duplicates=rows.GroupBy(r=>r.Id).Where(g=>g.Count()>1).Select(g=>g.Key).ToHashSet();
                if(rows.RemoveAll(row=>{
                    if(duplicates.Contains(row.Id))return true;
                    var identity=(row.Source,row.Label,row.Unit);
                    if(identities.TryGetValue(row.Id,out var prior))return prior!=identity;
                    if(identities.Count>=256)return true;
                    identities.Add(row.Id,identity);return false;
                })>0)partial=true;
                output.WriteLine(Wire.Json(new{sec=timer.Elapsed.TotalSeconds,rows,partial}));
            } while(input.ReadLine()=="next");
        } finally {pc.Close();}
    }
}

sealed partial class MainForm {
    readonly SemaphoreSlim inspectionGate=new(1,1);
    CancellationTokenSource? inspector,inspectorDrain;

    // Called after busy=true, which excludes new Inspect calls. A cancelled
    // request might still be closing its process even if the dialog has gone.
    async Task<bool> DrainInspector(){
        inspector?.Cancel();
        using var drain=CancellationTokenSource.CreateLinkedTokenSource(updateCancel.Token);
        inspectorDrain=drain;
        try {
            await inspectionGate.WaitAsync(drain.Token);
            inspectionGate.Release();
            return !drain.IsCancellationRequested&&!IsDisposed;
        } catch(OperationCanceledException){return false;}
        finally {inspectorDrain=null;}
    }

    async Task Inspect(string mode,int request) {
        if(busy||checking||booting||!initialized||!LocalOnly||updateCancel.IsCancellationRequested||mode is not ("overview" or "sensors")){
            Send(new{type="inspection",request,error="Дождитесь окончания проверки или обновления."});
            return;
        }
        using var cancel=CancellationTokenSource.CreateLinkedTokenSource(updateCancel.Token);
        inspector?.Cancel();
        inspector=cancel;
        try {
            await inspectionGate.WaitAsync(cancel.Token);
            try {
                // All process I/O, including startup, shutdown and job handles,
                // stays off the UI thread. Only the current request can deliver.
                Task Deliver(JsonElement data)=>InvokeAsync(()=>{
                    if(!IsDisposed&&inspector==cancel&&!cancel.IsCancellationRequested)
                        Send(new{type="inspection",request,data});
                },cancel.Token);
                await Task.Run(()=>PumpInspector(mode,Deliver,cancel.Token),cancel.Token);
            } finally {inspectionGate.Release();}
        } catch(Exception) when(cancel.IsCancellationRequested){}
        catch(Exception){
            Send(new{type="inspection",request,error="Опрос оборудования прерван. Закройте другие программы мониторинга и повторите."});
        } finally {
            if(inspector==cancel)inspector=null;
        }
    }

    static async Task PumpInspector(string mode,Func<JsonElement,Task> deliver,CancellationToken cancel) {
        using var child=new Process{StartInfo=new ProcessStartInfo(Environment.ProcessPath!,"--inspect"){
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,
            StandardInputEncoding=new UTF8Encoding(false),StandardOutputEncoding=Encoding.UTF8}};
        using var job=new Job();
        cancel.ThrowIfCancellationRequested();
        if(!child.Start())throw new IOException();
        try {
            job.Assign(child);
            cancel.ThrowIfCancellationRequested();
            child.StandardInput.WriteLine(mode);
            var first=true;
            while(true){
                var line=await child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(first?25:10),cancel);
                cancel.ThrowIfCancellationRequested();
                if(line==null||line.Length>512000)throw new IOException();
                using var packet=JsonDocument.Parse(line);
                var data=packet.RootElement;
                if(data.ValueKind!=JsonValueKind.Object)throw new IOException();
                await deliver(data.Clone());
                if(mode is not ("sensors" or "header" or "headerCpu" or "headerGpu" or "headerBoth")||data.TryGetProperty("error",out _))break;
                first=false;
                await Task.Delay(1000,cancel);
                cancel.ThrowIfCancellationRequested();
                child.StandardInput.WriteLine("next");
            }
        } finally {
            // EOF lets the child's synchronous loop unwind LHM and its mutex.
            // A hung native provider must not indefinitely block a new test.
            try {child.StandardInput.Close();} catch(IOException){}
            var exited=child.WaitForExitAsync();
            try {await exited.WaitAsync(TimeSpan.FromMilliseconds(1500));}
            catch(TimeoutException){
                if(!child.HasExited)child.Kill();
                await exited.WaitAsync(TimeSpan.FromSeconds(1));
            }
            // Job disposal also terminates an unresponsive child on errors.
        }
    }
}
