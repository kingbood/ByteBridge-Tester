using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace ByteBridge;
internal sealed partial class Worker {
    static void ListGraphics(){
        var devices=new List<object>();
        try{
            var cards=OpenCl.Cards().Where(v=>v.Vendor is 0x10de or 0x1002 or 0x8086).ToArray();
            foreach(var c in cards.OrderBy(GpuSelection.Integrated)){
                try{
                    string key=GpuSelection.Key(c);
                    GpuSelection.Pinned(cards,key);
                    var info=new Report(new Plan("gpu",60){GpuMode=1,LocalGpu="vram"});
                    using var dx=new DirectXStress(info,c.Vendor,c.Bus,null,c.Luid,telemetryOnly:true);
                    var caps=GraphicsSupport.Detect(c.Vendor,dx.Luid??c.Luid);
                    devices.Add(new{key,name=c.Name,mb=c.Bytes>>20,caps.Dx12,caps.Ray,caps.Vulkan,caps.DxReason,caps.VkReason});
                }catch(Exception ex) when(ex is Stop or DllNotFoundException or EntryPointNotFoundException or InvalidOperationException){}
            }
        }catch(Exception){devices.Clear();}
        Send(new{type="graphicsInventory",devices});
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
        using var time=new CancellationTokenSource(TimeSpan.FromSeconds(18));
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
