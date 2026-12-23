using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace ByteBridge;
internal sealed record GraphicsDeviceInfo(string? Key,string Name,long Mb,bool Dx12,bool Ray,bool Vulkan,
    string? DxReason,string? VkReason,string Vendor,string? Pci,int? Bus,string? Luid,bool Integrated,
    long? SharedMiB,long? DedicatedMiB,bool OpenCl,bool Dx11,bool OpenGl,string? SensorSource,double? Temperature,
    bool Selectable,string? Reason,string? Driver){
    public string? PciAddress {get;init;}
    public bool? Detachable {get;init;}
    public string? MemoryType {get;init;}
    public string? GlReason {get;init;}
    public string? ClReason {get;init;}
    public string? MemoryKind {get;init;}
    public double? BudgetMiB {get;init;}
    public double? FreeMiB {get;init;}
    public Sample? Sensors {get;init;}
}
internal sealed partial class Worker {
    static void ListGraphics(){
        try{Send(new{type="graphicsInventory",devices=GraphicsDevices()});}
        catch(Exception){Send(new{type="graphicsInventory",devices=Array.Empty<object>(),error="Windows не подтвердила список физических GPU."});}
    }
    internal static GraphicsDeviceInfo[] GraphicsDevices(){
        var choices=GpuHardware.Discover();
        var all=choices.Select(x=>x.Adapter).ToArray();
        var controllers=Optional("SELECT PNPDeviceID,DriverVersion,VideoMemoryType FROM Win32_VideoController");
        var comp=new LibreHardwareMonitor.Hardware.Computer{
            IsGpuEnabled=true,IsCpuEnabled=all.Any(x=>x.Vendor==0x8086)
        };
        bool ready=false;
        try{
            try{comp.Open();ready=true;}catch(Exception){}
            return choices.Select(Describe).ToArray();
        }finally{try{comp.Close();}catch(Exception){}}
        GraphicsDeviceInfo Describe(GpuBinding binding){
            var a=binding.Adapter;
            var cl=binding.Compute;
            bool dx11=false,gl=false,shared=binding.Integrated;
            string? source=null,driver=cl?.Driver,glReason=binding.Reason,issue=binding.Reason,memoryType=null;
            double? budget=null,free=null;
            Sample? sample=null;
            var caps=new GraphicsSupport(false,false,false,"Нет устройства DirectX 11","Нет устройства DirectX 11");
            var info=new Report(new Plan("gpu",60){GpuMode=1,LocalGpu="vram"});
            try{
                var win=controllers.Where(x=>GpuHardware.Matches(a,all,x.Get("PNPDeviceID"))).ToArray();
                if(win.Length==1&&!string.IsNullOrWhiteSpace(win[0].Get("DriverVersion")))driver=win[0].Get("DriverVersion");
                if(win.Length==1)memoryType=GraphicsInfo.MemoryClass(win[0].Num("VideoMemoryType"));
                var card=binding.Resolve("dx");
                using var dx=new DirectXStress(info,a.Vendor,a.Bus,a.Pci,a.Luid,telemetryOnly:true);
                dx11=true;
                budget=dx.FreeMiB;
                caps=GraphicsSupport.Detect(a.Vendor,a.Luid);
                using var ml=new Nvml(info);
                GpuHardware.BindNvml(ml,a,all,cl?.Address);
                shared=shared||a.DedicatedMiB==0&&ml.Memory is not >0;
                var hw=ready?GpuHardware.Sensor(comp,a,all):null;
                // Driver enumeration on another adapter can take several
                // seconds. Refresh only this device immediately before reading
                // the LHM channels (history timestamps are issued every 4 reads).
                if(hw!=null){
                    foreach(var sensor in hw.Sensors)
                        if(sensor.ValuesTimeWindow==TimeSpan.Zero)sensor.ValuesTimeWindow=TimeSpan.FromSeconds(30);
                    for(int i=0;i<4;i++){hw.Update();Thread.Sleep(60);}
                }
                using var monitor=new GpuMonitor(info,hw,ml,a.Luid){Dedicated=!shared};
                sample=monitor.Read();
                source=info.Facts.GetValueOrDefault("Датчик температуры");
                free=shared?null:monitor.FreeMiB;
                issue=sample.Temp==null?"Нет подтверждённых данных о температуре этой видеокарты.":null;
                if(cl!=null){
                    try{using var context=new GlContext(card,info);gl=true;}
                    catch(Stop ex){glReason=ex.Message;}
                    catch(Exception){glReason="Не удалось проверить привязку OpenGL.";}
                }
            }catch(Stop ex){issue=ex.Message;}
            catch(Exception){issue="Не удалось проверить устройство или его датчики.";}
            bool selectable=dx11&&issue==null&&binding.Key!=null&&sample?.Temp!=null;
            return new GraphicsDeviceInfo(binding.Key,a.Name,shared?0:a.DedicatedMiB,caps.Dx12,caps.Ray,caps.Vulkan,
                caps.DxReason,caps.VkReason,GpuHardware.Vendor(a.Vendor),a.Pci,a.Bus,a.Luid.ToString("X16"),shared,
                a.SharedMiB,a.DedicatedMiB,cl!=null,dx11,gl,source,sample?.Temp,selectable,issue,driver){
                    PciAddress=cl?.Address?.ToString()??a.Bdf,GlReason=glReason,ClReason=binding.Reason,
                    Detachable=a.AdapterType==null?null:a.Detachable,MemoryType=shared?null:memoryType,
                    MemoryKind=shared?"Общая с ОЗУ":"Выделенная",BudgetMiB=budget,FreeMiB=free,Sensors=sample
                };
        }
    }
}
sealed partial class MainForm {
    bool inventoryPending;
    async Task GraphicsInventory(){
        if(inventoryPending)return;
        inventoryPending=true;
        using var p=new Process{StartInfo=new ProcessStartInfo(Environment.ProcessPath!,"--worker"){
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,
            StandardInputEncoding=new UTF8Encoding(false),StandardOutputEncoding=Encoding.UTF8
        }};
        using var job=new Job();
        using var time=new CancellationTokenSource(TimeSpan.FromSeconds(60));
        try{
            if(!p.Start())throw new InvalidOperationException();
            job.Assign(p);
            p.StandardInput.WriteLine("graphicsInventory");
            p.StandardInput.Close();
            var line=await p.StandardOutput.ReadLineAsync(time.Token);
            if(line==null)throw new InvalidOperationException();
            var result=JsonSerializer.Deserialize<JsonElement>(line);
            if(result.GetProperty("type").GetString()!="graphicsInventory")throw new InvalidDataException();
            if(!IsDisposed)Send(result);
        }catch(Exception){
            if(!IsDisposed)Send(new{type="graphicsInventory",devices=Array.Empty<object>()});
        }finally{inventoryPending=false;}
    }
}
