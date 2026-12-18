using System.Text.Json;

namespace ByteBridge;

// Local-only. Never accept arbitrary stages, limits or a callback from a file.
public static class Laptop {
    public static Plan[] Plans(int level,string disk) {
        if(level is not (1 or 2)||disk is not ("ssd" or "hdd" or "both"))throw new Stop("Проверьте уровень и тип диска.");
        var kinds=new List<string>{"mb"};
        if(disk!="hdd")kinds.Add("ssd");
        if(disk!="ssd")kinds.Add("hdd");
        kinds.AddRange(["cpu","ram","gpu"]);
        return kinds.Select(k=>new Plan(k,Plan.Levels[k][level-1]){
            Level=level,GpuMode=k=="gpu"?1:0,RenderWidth=k=="gpu"?640:0
        }).ToArray();
    }
    public static readonly string[] Manual=["screen","keyboard","touchpad","camera","mic","speakers","ports","wifi","bluetooth","hinges","charger"];
    public static Dictionary<string,string> ReadChecks(JsonElement source) {
        var result=new Dictionary<string,string>();
        foreach(var name in Manual){
            string? answer=source.TryGetProperty(name,out var item)?item.GetString():null;
            if(answer is not ("ok" or "issue" or "unknown"))throw new Stop("Проверьте ответы осмотра.");
            result.Add(name,answer);
        }
        return result;
    }
    public static bool Passed(Plan expected,JsonElement report){
        if(!expected.Valid()||report.GetProperty("plan").Deserialize<Plan>(Wire.Opt)!=expected||
           report.GetProperty("state").GetString()!="completed"||
           report.GetProperty("severity").GetString() is not ("ok" or "warning")||
           report.GetProperty("errors").GetInt64()!=0)return false;
        var values=report.GetProperty("results");
        foreach(var k in new[]{"thermalFlags","sensorLosses","slowdownFlags","wheaEvents","displayResets","diskEvents","pnpGroupErrors","boardPnpErrors","boardPnpEvents","readErrors","pending","uncorrectable","reallocated","mediaErrors","criticalWarning"})
            if(values.TryGetProperty(k,out var n)&&n.GetDouble()!=0)return false;
        return true;
    }
}
