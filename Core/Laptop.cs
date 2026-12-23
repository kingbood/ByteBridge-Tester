using System.Text.Json;

namespace ByteBridge;

// Local-only. Never accept arbitrary stages, limits or a callback from a file.
public static class Laptop {
    // Avoid mistaking a desktop UPS or a mobile GPU on a desktop for a laptop.
    public static bool IsNotebook(int type,IEnumerable<int> chassis,bool battery,bool internalDisplay=false){
        var ids=chassis.Select(t=>t&127).ToArray();
        if(ids.Any(n=>n is 8 or 9 or 10 or 14 or 31 or 32))return true;
        if(ids.Any(n=>n is 3 or 4 or 5 or 6 or 7 or 13 or 15 or 16 or 17 or 23 or 24 or 30))return false;
        // A UPS exposes a battery on desktop PCs as well. If the enclosure and
        // system class are unavailable, also require a built-in notebook panel.
        return type==2 || battery && internalDisplay && type is 0 or 8;
    }
    public static readonly Plan ProbePlan=new("gpu",Plan.Levels["gpu"][0]){Level=1,GpuMode=1,RenderWidth=640};
    // Allocate the actual graphics buffers before committing to the
    // preceding laptop stages. The paired *load* probe stays at 640.
    public static bool ValidProbe(Plan plan,bool paired)=>plan==ProbePlan||
        !paired&&Plan.SelectableRenderWidths.Contains(plan.RenderWidth)&&
        plan==(ProbePlan with{RenderWidth=plan.RenderWidth});
    public static Plan[] Plans(int level,string disk,int gpuMode=1,int renderWidth=Plan.DefaultRenderWidth) {
        if(!Plan.SelectableRenderWidths.Contains(renderWidth)&&renderWidth!=640)
            throw new Stop("Проверьте разрешение 3D-теста.");
        if(gpuMode is <1 or >3)throw new Stop("Проверьте режим нагрузки GPU.");
        if(level is not (1 or 2)||disk is not ("ssd" or "hdd" or "both"))throw new Stop("Проверьте уровень и тип диска.");
        var kinds=new List<string>{"mb"};
        if(disk!="hdd")kinds.Add("ssd");
        if(disk!="ssd")kinds.Add("hdd");
        kinds.AddRange(["cpu","ram","gpu"]);
        return kinds.Select(k=>new Plan(k,Plan.Levels[k][level-1]){
            Level=level,GpuMode=k=="gpu"?gpuMode:0,RenderWidth=k=="gpu"?renderWidth:0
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
    // Continuing a diagnostic and accepting a sale certificate are separate decisions.
    public static bool FinishedWithFindings(Plan plan,JsonElement report){
        if(!plan.Valid()||report.ValueKind!=JsonValueKind.Object||
            !report.TryGetProperty("plan",out var raw)||raw.Deserialize<Plan>(Wire.Opt)!=plan||
            !report.TryGetProperty("results",out var v)||v.ValueKind!=JsonValueKind.Object||
            !report.TryGetProperty("elapsed",out var time)||time.GetDouble()<plan.Seconds||
            !report.TryGetProperty("state",out var state)||state.GetString() is not ("fault" or "completed")||
            !report.TryGetProperty("errors",out var errors)||!GpuTiming.Complete(plan,report,v))return false;
        double Value(string k)=>v.TryGetProperty(k,out var n)?n.GetDouble():0;
        if(Value("workloadComplete")!=1||Value("gpuProtectionStop")!=0||Value("sensorLosses")!=0||
           Value("wheaEvents")!=0||Value("displayResets")!=0||Value("diskEvents")!=0)return false;
        return errors.GetInt64()>0||Value("thermalFlags")>0||Value("slowdownFlags")>0;
    }
    public static bool Passed(Plan expected,JsonElement report){
        if(!expected.Valid()||report.GetProperty("plan").Deserialize<Plan>(Wire.Opt)!=expected||
           report.GetProperty("state").GetString()!="completed"||
           report.GetProperty("severity").GetString() is not ("ok" or "warning")||
           report.GetProperty("errors").GetInt64()!=0)return false;
        var values=report.GetProperty("results");
        if(!GpuTiming.Complete(expected,report,values))return false;
        if(expected.Kind=="gpu"&&TestProgress.GpuFault(values))return false;
        if(values.TryGetProperty("mbPnpBlocking",out var blocked)&&blocked.GetDouble()!=0)return false;
        foreach(var k in new[]{"thermalFlags","sensorLosses","slowdownFlags","wheaEvents","displayResets","diskEvents","pnpGroupErrors","boardPnpErrors","boardPnpEvents","readErrors","pending","uncorrectable","reallocated","mediaErrors","criticalWarning"}){
            if(expected.Kind=="gpu"&&k is "thermalFlags" or "slowdownFlags")continue;
            if(k=="boardPnpErrors"&&expected.Kind=="mb"&&BoardObservation.OnlyAdvisories(key=>values.TryGetProperty(key,out var v)?v.GetDouble():-1))continue;
            if(values.TryGetProperty(k,out var n)&&n.GetDouble()!=0)return false;
        }
        return true;
    }
}
