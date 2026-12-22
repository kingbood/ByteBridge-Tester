using System.Text.Json;

namespace ByteBridge;

// A local set of existing diagnostics. It has no level, sale ticket, recovery
// slot or public score. There is intentionally no arbitrary plan in the input.
public static class NotebookChecks {
    public static Plan[] Quick(string disk,int mode,bool ports=false) {
        if(disk is not ("ssd" or "hdd" or "both")||mode is <1 or >3)throw new Stop("Проверьте выбор диска и режим GPU.");
        var checks=new List<Plan>{new("mb",0){LocalTask=ports?"ports":"board",LocalSensors=true}};
        if(disk!="hdd")checks.Add(new("ssd",60){LocalTask="sample"});
        if(disk!="ssd")checks.Add(new("hdd",120){LocalTask="sample"});
        checks.Add(new("cpu",60){LocalTask="cpu",CpuProfile="auto"});
        checks.Add(new("ram",60){LocalTask="ram",RamPercent=80});
        checks.Add(new("gpu",60){LocalGpu="vram",VramPercent=80,GpuMode=mode});
        if(checks.Any(p=>!p.Isolated||!p.Valid()||p.Level!=0||p.Write))throw new Stop("Набор проверок недоступен.");
        return checks.ToArray();
    }
    public static Dictionary<string,int>? Inspection(JsonElement request) {
        if(!request.TryGetProperty("inspectionTests",out var data)||data.ValueKind==JsonValueKind.Null)return null;
        static Stop Invalid()=>new("Повторите интерактивный осмотр ноутбука.");
        if(data.ValueKind!=JsonValueKind.Object)throw Invalid();
        var result=new Dictionary<string,int>(StringComparer.Ordinal);
        foreach(var p in data.EnumerateObject()){
            int max=p.Name switch {"colors"=>5,"keys"=>160,"clicks" or "audio"=>2,"movement"=>1,_=>-1};
            if(p.Value.ValueKind!=JsonValueKind.Number||!p.Value.TryGetInt32(out int n)||n<0||n>max||!result.TryAdd(p.Name,n))
                throw Invalid();
        }
        return result.Count==0?null:result;
    }
    public static bool Finished(Plan expected,JsonElement report) =>
        expected.Isolated&&expected.Valid()&&report.GetProperty("plan").Deserialize<Plan>(Wire.Opt)==expected&&
        report.GetProperty("state").GetString()=="diagnostic"&&report.GetProperty("errors").GetInt64()==0&&
        report.GetProperty("severity").GetString() is "ok" or "warning"&&
        (!report.GetProperty("results").TryGetProperty("gpuProtectionStop",out var n)||n.GetDouble()==0);
}
