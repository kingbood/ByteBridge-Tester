using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ByteBridge;

// Manual observations never become automatic health measurements. The worker
// receives only bounded positions and states, never Windows instance IDs.
public sealed record BoardPorts(int Format,Dictionary<string,int> Ports) {
    public const int Limit=64;
    static readonly Regex Position=new(@"\A(?:UsbA|UsbC|Hdmi|Dp|Vga|Dvi|Lan|Audio|Mic|Card|Ps2|Wifi|Bt|Sata|M2|Pcie|Dimm|Fan|Front|Power)(?:[1-9]|[12][0-9]|3[0-2])\z",RegexOptions.CultureInvariant);
    static readonly string[] Counts=["Absent","Unavailable","Detected","Passed","Failed","Uncertain"];
    static Stop Invalid()=>new("Список разъёмов изменился. Откройте проверку разъёмов заново.");
    public static BoardPorts Read(JsonElement data){
        if(data.ValueKind!=JsonValueKind.Object||data.EnumerateObject().Count()!=2||
           !data.TryGetProperty("format",out var f)||f.ValueKind!=JsonValueKind.Number||!f.TryGetInt32(out int format)||format is <0 or >2||
           !data.TryGetProperty("ports",out var ports)||ports.ValueKind!=JsonValueKind.Object)throw Invalid();
        var result=new Dictionary<string,int>(StringComparer.Ordinal);
        foreach(var p in ports.EnumerateObject()){
            if(result.Count>=Limit||p.Name.Length>10||!Position.IsMatch(p.Name)||
               p.Value.ValueKind!=JsonValueKind.Number||!p.Value.TryGetInt32(out int status)||status is <1 or >6||
               !result.TryAdd(p.Name,status))throw Invalid();
        }
        return new(format,result);
    }
    public string Encode()=>Convert.ToBase64String(Encoding.UTF8.GetBytes(Wire.Json(this)));
    public static BoardPorts Decode(string text){
        if(text.Length is <1 or >2400)throw Invalid();
        try {using var doc=JsonDocument.Parse(Convert.FromBase64String(text));return Read(doc.RootElement);}
        catch(Exception ex) when(ex is FormatException or JsonException){throw Invalid();}
    }
    public void Apply(Report r) {
        if(r.Plan.Kind!="mb"||r.Plan.Scenario||r.Plan.LocalTask is not (null or "ports"))throw Invalid();
        if(r.Resume!=null)return; // The checkpoint already contains the original review.
        var validated=Read(JsonSerializer.SerializeToElement(this,Wire.Opt));
        var v=r.Results;
        if(!v.ContainsKey("mbFormat")||v["mbFormat"]==0)v["mbFormat"]=validated.Format;
        if(validated.Format!=0&&validated.Format!=v["mbFormat"]) {
            v["mbDetectedFormat"]=v["mbFormat"];
            v["mbFormat"]=validated.Format;
        }
        v["mbPortVersion"]=1;v["mbPortCount"]=validated.Ports.Count;
        for(int i=0;i<Counts.Length;i++)v["mbPort"+Counts[i]]=validated.Ports.Values.Count(n=>n==i+1);
        foreach(var pair in validated.Ports)v["mbPort"+pair.Key]=pair.Value;
    }
}
