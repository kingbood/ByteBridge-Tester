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
        if(mode is not ("overview" or "sensors"))return;
        using var single=new Mutex(false,@"Local\ByteBridge.Tester.Stress.v2");
        bool acquired=false;
        try {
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

    // In LHM 0.9.6 Open marks the computer open only after all initial groups
    // succeed. Open without groups so one unavailable provider cannot prevent
    // the others from working or prevent Close from releasing their resources.
    static bool OpenSensors(Computer pc) {
        try {pc.Open();} catch(Exception){return false;}
        bool complete=true;
        try {pc.IsCpuEnabled=true;} catch(Exception){complete=false;}
        try {pc.IsGpuEnabled=true;} catch(Exception){complete=false;}
        try {
            // Applies only inside this separate monitoring process.
            StorageDevice.ThrottleInterval=TimeSpan.FromSeconds(5);
            pc.IsStorageEnabled=true;
        } catch(Exception){complete=false;}
        return complete;
    }

    static bool Sample(IHardware hw,List<Channel> rows,TimeSpan uptime) {
        hw.Update();
        var source=Inventory.Clean(hw.Name);
        if(source.Length==0)source=hw.HardwareType.ToString();
        bool temperature=false,stale=false;
        int before=rows.Count;
        foreach(var s in hw.Sensors){
            // LHM 0.9.6 timestamps every fourth value. Keep only a short
            // temperature history to detect a provider silently going stale.
            var history=s.SensorType==SensorType.Temperature?TimeSpan.FromSeconds(30):TimeSpan.Zero;
            if(s.ValuesTimeWindow!=history)s.ValuesTimeWindow=history;
            if(s.Value is not float v || !float.IsFinite(v))continue;
            if(s.SensorType==SensorType.Temperature){
                // NVMe limits and Intel thermal headroom are not temperatures.
                if(s.Name is "Warning Temperature" or "Critical Temperature" ||
                   s.Name.EndsWith("Distance to TjMax",StringComparison.OrdinalIgnoreCase))continue;
                var ageLimit=TimeSpan.FromSeconds(hw is StorageDevice?30:10);
                var latest=s.Values.LastOrDefault().Time;
                var age=latest==default?uptime:DateTime.UtcNow-latest;
                if(age>ageLimit||age.TotalSeconds < -1){stale=true;continue;}
            }
            string? unit=s.SensorType switch{
                SensorType.Temperature when v is >0 and <150=>"°C",
                SensorType.Load when v is >=0 and <=100=>"%",
                SensorType.Power when v>=0=>"Вт",
                SensorType.Clock when v>0=>"МГц",
                SensorType.Voltage when v>0=>"В",
                SensorType.Fan when v>=0=>"об/мин",
                SensorType.SmallData when v>=0=>"МиБ",
                SensorType.Data when v>=0=>"ГиБ",
                _=>null
            };
            if(unit==null)continue;
            if(rows.Count>=256)return false;
            string label=Inventory.Clean(s.Name);
            if(label.Length==0)continue;
            rows.Add(new(s.Identifier.ToString(),source,label,unit,v));
            if(s.SensorType==SensorType.Temperature)temperature=true;
        }
        return !stale&&rows.Count>before && (temperature||hw.HardwareType==HardwareType.Storage);
    }

    static void Observe(StreamReader input,StreamWriter output) {
        var pc=new Computer();
        try {
            var complete=OpenSensors(pc);
            var timer=Stopwatch.StartNew();
            var failedDisks=new Dictionary<IHardware,TimeSpan>();
            do {
                bool partial=!complete;
                var rows=new List<Channel>();
                var ram=SystemMemory.Read();
                if(ram.TotalMiB>0&&ram.AvailableMiB<=ram.TotalMiB){
                    rows.Add(new("ram-used","Оперативная память","Занято","%",100d*(ram.TotalMiB-ram.AvailableMiB)/ram.TotalMiB));
                    rows.Add(new("ram-free","Оперативная память","Доступно","МиБ",ram.AvailableMiB));
                } else partial=true;

                IList<IHardware> devices;
                try {devices=pc.Hardware;} catch(Exception){devices=[];}
                if(devices.Count==0)partial=true;
                foreach(var old in failedDisks.Keys.Where(d=>!devices.Contains(d)).ToArray())failedDisks.Remove(old);
                foreach(var hw in devices){
                    try {
                        // A throttled Update after an exception could still expose
                        // the previous disk reading. Wait for a real retry.
                        if(failedDisks.TryGetValue(hw,out var retry)&&timer.Elapsed<retry){partial=true;continue;}
                        if(!Sample(hw,rows,timer.Elapsed))partial=true;
                        failedDisks.Remove(hw);
                    } catch(Exception){
                        partial=true;
                        if(hw is StorageDevice)failedDisks[hw]=timer.Elapsed+StorageDevice.ThrottleInterval;
                    }
                }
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
                if(mode!="sensors"||data.TryGetProperty("error",out _))break;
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
