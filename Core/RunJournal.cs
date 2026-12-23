using System.Text;
using System.Text.Json;
using System.Text.Encodings.Web;

namespace ByteBridge;

// Owned by the desktop process: a worker crash still leaves a trace. No launch
// arguments, browser keys, serial numbers, raw system events or report objects.
public sealed class RunJournal : IDisposable {
    static readonly JsonSerializerOptions Opt=new(JsonSerializerDefaults.Web){Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping};
    readonly Report recovery;
    StreamWriter? writer;
    string phase="start";
    Sample? last;
    double next;
    bool closed;
    public RunJournal(string folder,Plan plan) {
        recovery=new Report(plan);
        try {
            Directory.CreateDirectory(folder);
            var file=Path.Combine(folder,$"run-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.jsonl");
            writer=new StreamWriter(new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.Read),new UTF8Encoding(false)){AutoFlush=true};
            Write("start",new {plan,version=Report.CurrentVersion});
            foreach(var old in Directory.EnumerateFiles(folder,"run-????????-??????-????????????????????????????????.jsonl")
                .Where(x=>x!=file).OrderByDescending(x=>x,StringComparer.Ordinal).Skip(19)) {
                try { File.Delete(old); } catch(IOException) { }
            }
        } catch(Exception e) when (e is UnauthorizedAccessException or IOException) {}
    }
    void Write(string kind,object details) {
        if(closed||writer is null)return;
        try { writer.WriteLine(JsonSerializer.Serialize(new{utc=DateTimeOffset.UtcNow,kind,phase,details},Opt)); }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException) {}
    }
    public void Observe(JsonElement packet) {
        switch(packet.GetProperty("type").GetString()) {
            case "gpuSelected" when recovery.Plan.Kind=="gpu"&&recovery.Samples.Count==0:
                if(packet.TryGetProperty("mode",out var selected)&&selected.TryGetInt32(out int mode)&&mode is >=1 and <=3)
                    recovery.SelectGpuLoad(mode);
                break;
            case "identified":
                recovery.Model=packet.GetProperty("model").GetString()??"";
                recovery.Vendor=packet.GetProperty("vendor").GetString()??"";
                foreach(var field in packet.GetProperty("facts").EnumerateObject())recovery.Field(field.Name,field.Value.GetString());
                break;
            case "sample":
                last=packet.GetProperty("sample").Deserialize<Sample>(Wire.Opt)!;
                if(last.Phase=="gpuRest")(recovery.GpuRestSamples??=[]).Add(last);
                else{recovery.Samples.Add(last);recovery.Elapsed=last.Sec;}
                if(packet.TryGetProperty("counters",out var counters)){
                    foreach(var field in counters.EnumerateObject())recovery.Results[field.Name]=field.Value.GetDouble();
                    recovery.Passes=packet.GetProperty("passes").GetInt64();
                    if(recovery.Results.TryGetValue("localErrors",out var total))
                        recovery.Errors=Math.Max(recovery.Errors,(long)total);
                    if(recovery.Plan.Kind=="gpu"){
                        // Initial/warm VRAM subtotals are already in vramErrors.
                        long mismatches=0;
                        foreach(var key in new[]{"gpuPreflightErrors","vramErrors","computeErrors","integerErrors","dxErrors","glErrors","gfxErrors"})
                            mismatches+=(long)recovery.Results.GetValueOrDefault(key);
                        recovery.Errors=Math.Max(recovery.Errors,mismatches);
                    }
                }
                if(last.Phase!=phase||last.Sec>=next) {
                    phase=last.Phase;
                    Write("sample",last);
                    if(recovery.Plan.Kind is "ssd" or "hdd"){
                        Write("readProgress",new{sec=last.Sec,passes=recovery.Passes,counters=recovery.Results});
                        next=last.Sec+5;
                    }else{
                        Write("progress",new{sec=last.Sec,passes=recovery.Passes,errors=recovery.Errors,counters=recovery.Results});
                        next=last.Sec+5;
                    }
                }
                break;
            case "phase":
                phase=packet.GetProperty("phase").GetString()??"";
                Write("phase",new{});
                break;
            case "done":
                var r=packet.GetProperty("report");
                Write("end",new{state=r.GetProperty("state"),reason=r.GetProperty("reason"),errors=r.GetProperty("errors"),
                    elapsed=r.GetProperty("elapsed"),results=r.GetProperty("results"),last});
                closed=true;
                break;
            case "problem": Interrupt(packet.GetProperty("reason").GetString()??"worker");break;
        }
    }
    // Use only telemetry already received by the parent. Never infer that a stage
    // finished from its scheduled duration or issue a grade on a recovered run.
    public Report? Recover(string reason,int? exitCode) {
        if(last is null||closed||recovery.Model=="")return null;
        recovery.Miss("Итоговые счётчики после последней записи");
        string code=exitCode.HasValue?$" Код Windows 0x{exitCode.Value:X8}.":"";
        recovery.Finish("incomplete",reason+code+" Сохранены последние замеры. Проверьте журнал.");
        return recovery;
    }
    public void Interrupt(string reason,int? exitCode=null) {
        Write("interrupted",new{reason,exitCode,last,counters=recovery.Results});
        closed=true;
    }
    public void Dispose() {
        if(!closed)Interrupt("interrupted");
        try {writer?.Dispose();} catch(IOException) {}
    }
}
