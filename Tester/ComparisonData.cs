using System.Text.Json;

namespace ByteBridge;

// Import only the measurements needed for comparison, never deserialize an
// executable Plan or send full files, assignment IDs or local paths to the UI.
internal static class ComparisonData {
    static JsonElement Get(JsonElement e,string key)=>e.ValueKind==JsonValueKind.Object&&e.TryGetProperty(key,out var v)?v:default;
    static string? Text(JsonElement e,string key)=>Get(e,key) is {ValueKind:JsonValueKind.String} s&&s.GetString() is {Length:>0 and <=512} value?value:null;
    static double? Number(JsonElement e,string key)=>Get(e,key) is {ValueKind:JsonValueKind.Number} v&&
        v.TryGetDouble(out var n)&&double.IsFinite(n)&&Math.Abs(n)<1e18?n:null;
    static readonly string[] Channels=["temp","hotspot","memoryC","mhz","memoryMhz","watts","rpm","load","fps"];
    static readonly string[] Totals=["vramBufferMiB","vramWrittenMiB","vramComparedMiB","vramCheckedMiB",
        "vramCoveragePct","vramBudgetCoveragePct","ramCheckedMiB","ramCoveragePct",
        "sceneFps","checkedGflops","sha256MiBs","sampleReadMiBs","extendedReadMiBs","writeMiBs","fileReadMiBs"];
    const int MaxReports=512;
    // Extra build field for local JSON only. The original signed/marketplace
    // body, grades, version and offline hand-off remain unchanged.
    internal static async Task ExportLocal(string filename,JsonElement report,string build){
        await using var output=File.Create(filename);
        await using var writer=new Utf8JsonWriter(output,new JsonWriterOptions{Indented=true});
        writer.WriteStartObject();
        writer.WriteString("build",build);
        foreach(var field in report.EnumerateObject())if(field.Name!="build")field.WriteTo(writer);
        writer.WriteEndObject();
        await writer.FlushAsync();
    }
    public static List<object> Read(string[] paths){
        if(paths.Length is <1 or >12)throw new Stop("Выберите до 12 файлов JSON за один раз.");
        var list=new List<object>();
        foreach(string path in paths){
            using var source=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
            if(source.Length>128L*1024*1024)throw new Stop("Файл больше 128 МиБ. Выберите отдельные отчёты.");
            using var doc=JsonDocument.Parse(source,new JsonDocumentOptions{MaxDepth=48});
            var root=doc.RootElement;
            int first=list.Count;
            string? build=Text(root,"build");
            void Take(JsonElement r,JsonElement step=default){
                if(list.Count>=MaxReports)throw new Stop("Выберите не более 512 отдельных проверок.");
                var p=Get(r,"plan");
                if(Text(p,"kind") is not string kind||Text(r,"model") is not string model)return;
                var facts=Get(r,"facts");
                var counters=Get(r,"results");
                var samples=Get(r,"samples");
                var metrics=Totals.ToDictionary(k=>k,k=>Number(counters,k));
                metrics["errors"]=Number(r,"errors");
                metrics["elapsed"]=Number(step,"activeSeconds")??Number(r,"elapsed");
                int length=samples.ValueKind==JsonValueKind.Array?samples.GetArrayLength():0;
                // Statistics always use the full series. Only the drawn polyline
                // is reduced, keeping gaps and original elapsed seconds.
                int stride=Math.Max(1,(length+511)/512);
                var series=new List<double?[]>();
                var sum=new double[Channels.Length];var count=new int[Channels.Length];var max=new double?[Channels.Length];
                var values=new double?[Channels.Length+1];
                int seen=0;
                double last=-1;
                if(length>0)foreach(var row in samples.EnumerateArray()){
                    if(Number(row,"sec") is not double sec||sec<last||sec<0||sec>7*86400)continue;
                    last=sec;values[0]=sec;
                    bool gap=Get(row,"gpuTelemetryGap").ValueKind==JsonValueKind.True;
                    for(int i=0;i<Channels.Length;i++){
                        string key=Channels[i];
                        // Only the render stage uses verified pairs per second.
                        var v=gap?null:key=="fps"?(kind=="gpu"&&Text(row,"phase")=="render"?Number(row,"rate")*2:null):
                            Number(row,key)??(key=="rpm"?Number(Get(row,"fans"),"rpm0"):null);
                        values[i+1]=v;
                        if(!v.HasValue)continue;
                        sum[i]+=v.Value;count[i]++;
                        if(!max[i].HasValue||v>max[i])max[i]=v;
                    }
                    if(seen++%stride==0)series.Add((double?[])values.Clone());
                    else for(int i=1;i<values.Length;i++)if(values[i]==null)series[^1][i]=null;
                }
                if(seen>0&&series[^1][0]!=last)series.Add((double?[])values.Clone());
                for(int i=0;i<Channels.Length;i++){
                    metrics[Channels[i]]=count[i]==0?null:sum[i]/count[i];
                    metrics[Channels[i]+"Max"]=max[i];
                }
                string? api=Text(r,"graphicsApi")??Text(Get(r,"gpuTelemetry"),"api")??Text(p,"localGpu");
                string? driver=Text(facts,"Версия видеодрайвера Windows")??Text(facts,"OpenCL · драйвер");
                var level=Number(p,"level");
                var profile=string.Join(" · ",new string?[]{
                    level is 1?"Basic":level is 2?"Standard":level is 3?"Pro":null,
                    Text(p,"localTask"),Text(p,"cpuProfile"),
                    Number(p,"renderWidth") is double w?w+" px":null,
                    Number(p,"gpuMode") is double g?"GPU "+g:null,
                    Number(p,"cpuThreads") is double t?t+" потоков":null,
                    Number(p,"ramMiB") is double m?m+" МиБ":null,
                    Number(p,"vramMiB") is double vram?vram+" МиБ VRAM":null,
                    Number(p,"vramPercent") is double pct?pct+"% VRAM":null,
                    Get(p,"combined").ValueKind==JsonValueKind.True?"Комбинированный":null,
                    Get(p,"extended").ValueKind==JsonValueKind.True?"Расширенный":null
                }.Where(x=>x!=null));
                list.Add(new{kind,model,api,driver,profile,build=build??Text(r,"build"),version=Text(r,"version"),
                    device=Text(step,"graphicsKey")??Text(r,"deviceId"),planned=Number(p,"seconds"),state=Text(r,"state"),
                    started=Text(r,"started")??Text(step,"started"),cycle=Number(step,"cycle"),step=Text(step,"id"),
                    mode=Text(root,"mode"),threads=Number(p,"cpuThreads"),metrics,channels=Channels,series});
            }
            if(Text(root,"format")=="ByteBridge.pro.v1"&&Get(root,"results") is {ValueKind:JsonValueKind.Array} results){
                foreach(var task in results.EnumerateArray())Take(Get(task,"report"),task);
            }else if(Get(root,"reports") is {ValueKind:JsonValueKind.Array} reports){
                foreach(var report in reports.EnumerateArray())Take(report);
            }else Take(root);
            if(list.Count==first)throw new Stop("Файл не содержит поддерживаемых отчётов с данными оборудования.");
        }
        if(list.Count<2)throw new Stop("Нужно хотя бы две проверки. Выберите несколько JSON или сессию с несколькими результатами.");
        return list;
    }
}
