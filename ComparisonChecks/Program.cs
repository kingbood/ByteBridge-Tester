using ByteBridge;
using System.Text.Json;

var path=Directory.CreateTempSubdirectory("bb-local-compare-").FullName;
try{
    var t=DateTimeOffset.UtcNow;
    object Report(string api,int add)=>new{
        plan=new{kind="gpu",seconds=300,localGpu=api,renderWidth=1920},
        started=t.AddDays(add),version="0.8.0",model="GPU <img onerror=alert()>",state="completed",elapsed=300,
        errors=0,results=new{sceneFps=112+add,vramCheckedMiB=7000,vramWrittenMiB=7000,vramComparedMiB=7000,vramBudgetCoveragePct=83.3},facts=new Dictionary<string,string>{{"Версия видеодрайвера Windows","1.2.3.4"}},
        samples=Enumerable.Range(0,2000).Select(i=>new{sec=i/10d,phase="render",rate=56d,temp=(double?)(i==42?88:60)+add,
            rpm=(int?)null,watts=i==0?0:100+i%30,gpuTelemetryGap=i==4})
    };
    string Write(string name,object o){
        string file=Path.Combine(path,name+".json");
        File.WriteAllText(file,JsonSerializer.Serialize(o));return file;
    }
    var a=Write("sample",Report("dx",0));
    var b=Write("pro",new{format="ByteBridge.pro.v1",build="1.6.55",mode="multiGpu",results=new[]{
        new{cycle=1,id="a",activeSeconds=240,report=Report("dx12",1)},
        new{cycle=2,id="a",activeSeconds=239,report=Report("dx12",2)}}});
    var legacy=Write("scenario",new{format="ByteBridge.local-scenario.v1",reports=new[]{Report("gl",3)},build="1.6.54"});
    var mixed=ComparisonData.Read([b,a,legacy]);
    var projected=JsonSerializer.SerializeToElement(mixed);
    void Check(bool ok,string message){if(!ok)throw new Exception(message);}
    Check(projected.GetArrayLength()==4,"session separation");
    Check(projected[0].GetProperty("metrics").GetProperty("elapsed").GetDouble()==240,"actual interval");
    Check(projected[0].GetProperty("metrics").GetProperty("tempMax").GetDouble()==89,"true peak from unsampled rows");
    Check(projected[1].GetProperty("cycle").GetInt32()==2,"cycle");
    Check(projected[2].GetProperty("metrics").GetProperty("rpm").ValueKind==JsonValueKind.Null,"no invented speed");
    Check(projected[2].GetProperty("metrics").GetProperty("fps").GetDouble()==112,"pair rate");
    Check(projected[2].GetProperty("series").GetArrayLength()<=513,"bounded plot");
    Check(projected[3].GetProperty("driver").GetString()=="1.2.3.4","driver");
    Check(projected[3].GetProperty("api").GetString()=="gl","API");
    Check(!projected[0].TryGetProperty("facts",out _),"local projection");
    var mem=projected[0].GetProperty("metrics");
    Check(mem.GetProperty("vramWrittenMiB").GetDouble()==7000&&mem.GetProperty("vramComparedMiB").GetDouble()==7000,"actual transfers");
    Check(mem.GetProperty("vramBudgetCoveragePct").GetDouble()==83.3&&mem.GetProperty("vramCoveragePct").ValueKind==JsonValueKind.Null,"budget is not installed capacity");
    foreach(var args2 in new[]{new[]{a},new[]{Write("unknown",new{token="invalid"}),b},Enumerable.Repeat(a,13).ToArray()}){
        try{ComparisonData.Read(args2);throw new Exception("accepted invalid file");}catch(Stop){}
    }
    using(var original=JsonDocument.Parse(File.ReadAllBytes(a))){
        var copy=Path.Combine(path,"export.json");
        await ComparisonData.ExportLocal(copy,original.RootElement,"1.6.55");
        using var derived=JsonDocument.Parse(File.ReadAllBytes(copy));
        Check(derived.RootElement.GetProperty("build").GetString()=="1.6.55","tester build");
        foreach(var field in original.RootElement.EnumerateObject())
            Check(JsonElement.DeepEquals(field.Value,derived.RootElement.GetProperty(field.Name)),"existing JSON untouched");
    }
    if(args.Length==1)File.WriteAllText(args[0],projected.GetRawText());
    Console.WriteLine("Comparison: 15 checks and additive local export passed (legacy, PRO, single report, telemetry gaps, invalid inputs)");
}finally{Directory.Delete(path,true);}
