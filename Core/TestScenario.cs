using System.Text.Json;

namespace ByteBridge;

// The desktop host stamps every approved plan. The worker sees only one
// bounded job and cannot extend, repeat or start the next job itself.
public sealed class TestScenario {
    public IReadOnlyList<Plan> Plans {get;}
    public int RestSeconds {get;}
    public int Duration=>Plans.Sum(GpuTiming.Maximum)+(Plans.Count-1)*RestSeconds;
    public static string[] AvailableProfiles()=>new[]{"auto","fpu","sse2","avx","avx2","avx512"}.Where(CpuProfiles.Supported).ToArray();

    TestScenario(Plan[] plans,int rest) {
        Plans=Array.AsReadOnly(plans);
        RestSeconds=rest;
    }
    public static TestScenario? Parse(JsonElement message,bool local) {
        if(!local||message.ValueKind!=JsonValueKind.Object||
            !message.TryGetProperty("consent",out var consent)||consent.ValueKind!=JsonValueKind.True||
            !message.TryGetProperty("share",out var share)||share.ValueKind!=JsonValueKind.False||
            !message.TryGetProperty("restSeconds",out var delay)||delay.ValueKind!=JsonValueKind.Number||
            !delay.TryGetInt32(out int rest)||rest is not (30 or 60 or 120)||
            !message.TryGetProperty("plans",out var raw)||raw.ValueKind!=JsonValueKind.Array||
            raw.GetArrayLength() is <1 or >6)return null;
        var list=new List<Plan>();
        foreach(var item in raw.EnumerateArray()) {
            if(item.ValueKind!=JsonValueKind.Object)return null;
            // Do not ignore typos, duplicate keys, or attempts to supply a
            // temperature override, an upload destination or a repeat count.
            var seen=new HashSet<string>();
            foreach(var field in item.EnumerateObject())
                if(!seen.Add(field.Name)||field.Name is not ("kind" or "seconds" or "cpuProfile" or "cpuThreads" or "renderWidth" or "gpuMode"))return null;
            if(!seen.Contains("seconds"))return null;
            Plan? input;
            try {input=item.Deserialize<Plan>(Wire.Opt);}
            catch(JsonException){return null;}
            if(input==null)return null;
            Plan plan=input with{Scenario=true};
            if(!plan.Valid()||!CpuProfiles.Supported(plan.CpuProfile))return null;
            if(plan.Kind=="gpu"&&(plan.GpuMode==0||!Plan.SelectableRenderWidths.Contains(plan.RenderWidth)))return null;
            list.Add(plan);
        }
        var result=new TestScenario(list.ToArray(),rest);
        return result.Duration<=3600?result:null;
    }

    public static bool Passed(Plan expected,JsonElement result) {
        if(!expected.Scenario||!expected.Valid()||result.ValueKind!=JsonValueKind.Object||
            !result.TryGetProperty("plan",out var plan)||plan.Deserialize<Plan>(Wire.Opt)!=expected||
            !result.TryGetProperty("state",out var state)||state.GetString()!="completed"||
            !result.TryGetProperty("severity",out var severity)||severity.GetString() is not ("ok" or "warning")||
            !result.TryGetProperty("errors",out var errors)||errors.GetInt64()!=0||
            !result.TryGetProperty("results",out var counters)||counters.ValueKind!=JsonValueKind.Object||
            !GpuTiming.Complete(expected,result,counters))return false;
        if(expected.Kind=="gpu"&&TestProgress.GpuFault(counters))return false;
        foreach(var name in new[]{"thermalFlags","sensorLosses","slowdownFlags","wheaEvents","displayResets","diskEvents","pnpGroupErrors"}){
            if(expected.Kind=="gpu"&&name is "thermalFlags" or "slowdownFlags")continue;
            if(counters.TryGetProperty(name,out var value)&&value.GetDouble()!=0)return false;
        }
        return true;
    }

    public async Task<bool> Execute(Func<int,Plan,Task<JsonElement>> run,Func<int,int,CancellationToken,Task> rest,
        CancellationToken token) {
        bool clean=true;
        for(int i=0;i<Plans.Count;i++){
            token.ThrowIfCancellationRequested();
            if(i!=0)await rest(i,RestSeconds,token);
            token.ThrowIfCancellationRequested();
            var report=await run(i,Plans[i]);
            token.ThrowIfCancellationRequested();
            if(!Passed(Plans[i],report)){
                if(!Laptop.FinishedWithFindings(Plans[i],report))return false;
                clean=false;
            }
        }
        return clean;
    }
}
