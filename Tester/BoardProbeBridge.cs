using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ByteBridge;

sealed partial class MainForm {
    // The WebView only needs equality between two snapshots in this process.
    // Avoid reusable device IDs, descriptors, display names or network addresses.
    readonly string boardSession=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    bool boardScanning;
    async Task BoardSnapshot(int request) {
        if(boardScanning){Send(new{type="boardProbe",request,format=0,channels=new{}});return;}
        boardScanning=true;
        var channels=new Dictionary<string,string[]>();
        int format=0;
        try {
            using var p=new Process {StartInfo=new ProcessStartInfo(Environment.ProcessPath!,"--worker"){
                CreateNoWindow=true,UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,
                StandardInputEncoding=new UTF8Encoding(false),StandardOutputEncoding=Encoding.UTF8
            }};
            using var guard=new Job();
            if(!p.Start())return;
            try {
                guard.Assign(p);
                p.StandardInput.WriteLine("boardProbe");
                p.StandardInput.Close();
                var line=await p.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10));
                if(line==null||line.Length>128000)return;
                using var result=JsonDocument.Parse(line);
                var m=result.RootElement;
                if(m.GetProperty("type").GetString()!="boardProbe")return;
                if(m.TryGetProperty("format",out var f)&&f.TryGetInt32(out int fmt)&&fmt is 1 or 2)format=fmt;
                var all=m.GetProperty("channels");
                foreach(var key in new[]{"usb","display","lan","audio","card"}){
                    if(!all.TryGetProperty(key,out var rows)||rows.ValueKind!=JsonValueKind.Array||rows.GetArrayLength()>256)continue;
                    var ids=new HashSet<string>();
                    foreach(var item in rows.EnumerateArray()){
                        if(item.ValueKind==JsonValueKind.String&&item.GetString() is {Length:64} id&&id.All(Uri.IsHexDigit))
                            ids.Add(Wire.Hash(boardSession+":"+key+":"+id));
                    }
                    if(ids.Count==rows.GetArrayLength())channels[key]=ids.ToArray();
                }
            } finally {try {if(!p.HasExited)p.Kill(true);}catch{}}
        } catch(Exception) {
            // Unavailable channels require manual review and never imply a port failure.
            channels.Clear();
        } finally {
            boardScanning=false;
            Send(new{type="boardProbe",request,format,channels});
        }
    }
}
