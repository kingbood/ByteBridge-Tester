using System.Diagnostics.Eventing.Reader;
using System.Globalization;

namespace ByteBridge;

// Query the system log only after the load ends. Never export event text, device
// paths or identity data. This time correlation cannot attribute a fault.
internal static class SystemIncidents {
    internal static void Review(Report r,bool observeOnly=false) {
        if(r.Plan.Kind=="mb"||r.Elapsed<=0)return;
        var end=DateTimeOffset.UtcNow;
        var start=r.Resume!=null?r.Started:r.Samples.Count>0?end.AddSeconds(-r.Elapsed):r.Started;
        var query=Task.Run(()=>Read(start,end,r.Plan.Kind));
        Dictionary<string,int>? results;
        try {results=query.WaitAsync(TimeSpan.FromMilliseconds(900)).GetAwaiter().GetResult();}
        catch(TimeoutException) {results=null;}
        if(results==null) {
            r.Miss("События Windows за время проверки");
            return;
        }
        foreach(var (key,count) in results)r.Results[key]=count;
        if(r.Plan.Kind=="ram"&&!results.ContainsKey(RamEcc.Corrected))
            r.Miss("События WHEA для памяти");
        if(observeOnly)return;
        if(results.GetValueOrDefault(RamEcc.Uncorrected)>0||results.GetValueOrDefault(RamEcc.Corrected)>0)
            throw new Stop("Windows зарегистрировала события подсистемы памяти. С исправлением — "+
                results[RamEcc.Corrected]+", без исправления — "+results[RamEcc.Uncorrected]+
                ". По этим событиям нельзя определить неисправную планку.");
        if(results.Values.Any(n=>n>0))
            throw new Stop("За время проверки Windows зарегистрировала аппаратное событие. Связь с выбранной деталью не установлена. Проверьте системный журнал до повторного запуска.");
    }
    static Dictionary<string,int>? Read(DateTimeOffset start, DateTimeOffset end,string kind) {
        try {
            var counts=new Dictionary<string,int>{{"wheaEvents",0}};
            if(kind=="ram"&&MemoryLogAvailable()){
                counts[RamEcc.Corrected]=0;
                counts[RamEcc.Uncorrected]=0;
            }
            if(kind=="gpu")counts["displayResets"]=0;
            if(kind is "ssd" or "hdd")counts["diskEvents"]=0;
            string Utc(DateTimeOffset x)=>x.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'",CultureInfo.InvariantCulture);
            string filter=$"*[System[TimeCreated[@SystemTime >= '{Utc(start)}' and @SystemTime <= '{Utc(end)}'] and (Level=1 or Level=2 or Level=3)]]";
            using var reader=new EventLogReader(new EventLogQuery("System",PathType.LogName,filter){ReverseDirection=true});
            while(true) {
                using var record=reader.ReadEvent();
                if(record==null)break;
                var source=record.ProviderName?.ToUpperInvariant();
                if(source=="MICROSOFT-WINDOWS-WHEA-LOGGER"){
                    counts["wheaEvents"]++;
                    if(kind=="ram"&&RamEcc.EventMetric(record.ProviderId,record.Id,record.Level) is string key){
                        counts.TryAdd(RamEcc.Corrected,0);
                        counts.TryAdd(RamEcc.Uncorrected,0);
                        counts[key]++;
                    }
                }
                else if(kind=="gpu"&&source=="DISPLAY"&&record.Id==4101)counts["displayResets"]++;
                else if(kind is "ssd" or "hdd"&&source=="DISK"&&record.Id is 7 or 11 or 51 or 153)counts["diskEvents"]++;
            }
            return counts;
        } catch(Exception e) when(e is EventLogException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException or IOException) {return null;}
    }
    static bool MemoryLogAvailable(){
        try {
            using var log=new EventLogConfiguration("System");
            using var provider=new ProviderMetadata("Microsoft-Windows-WHEA-Logger");
            return log.IsEnabled&&provider.Id==RamEcc.Logger;
        }catch(Exception e) when(e is EventLogException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException or IOException){
            return false;
        }
    }
}
