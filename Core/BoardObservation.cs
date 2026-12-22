namespace ByteBridge;

// The observation clock and PnP inventory are independent: a UI heartbeat
// is not evidence that Windows returned a fresh list of devices.
public sealed class BoardObservation {
    public readonly record struct Device(string Instance,int? Code,bool Monitored);
    readonly Report report;
    readonly int duration,interval;
    HashSet<string>? previous;
    int scans;
    double nextSample,lastTick;

    public BoardObservation(Report report) {
        this.report=report;
        if(report.Plan.Kind!="mb"||!report.Plan.Valid()||report.Plan.Level==0&&report.Plan.LocalTask!="observe")
            throw new Stop("Неверная длительность наблюдения за устройствами.");
        interval=report.Plan.Level switch {1=>60,2=>45,_=>30};
        duration=report.Plan.Seconds;
        if(report.Resume!=null){
            lastTick=report.Elapsed;
            scans=(int)(lastTick/interval);
            nextSample=lastTick;
        }
    }
    public bool Due=>scans*interval<=report.Elapsed;
    public bool Ended=>report.Elapsed>=duration;

    // Device instance paths are used only for in-process set comparison.
    // Group overlap (e.g. a PCI network card) does not double-count errors.
    public void Scan(IEnumerable<Device> devices) {
        if(!Due||report.Elapsed-scans*interval>=interval)
            throw new Stop("Нарушен интервал наблюдения за устройствами.");
        var ids=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int errors=0,groupErrors=0;
        foreach(var device in devices){
            if(device.Code is null or <0||string.IsNullOrWhiteSpace(device.Instance)||!ids.Add(device.Instance))
                throw new Stop("Windows вернула неполные или противоречивые сведения PnP.");
            if(device.Code!=0){
                errors++;
                if(device.Monitored)groupErrors++;
            }
        }
        if(ids.Count==0)throw new Stop("Нет данных об устройствах PnP.");
        var results=report.Results;
        results["boardPnpScans"]=++scans;
        results["boardPnpDevices"]=ids.Count;
        // The passport validates this count against the most recent poll.
        // Keep the add/remove counters and peak error history across scans.
        report.Field("Опрошено устройств PnP",ids.Count);
        results["boardPnpAdded"]=results.GetValueOrDefault("boardPnpAdded")+
            (previous==null?0:ids.Count(id=>!previous.Contains(id)));
        results["boardPnpRemoved"]=results.GetValueOrDefault("boardPnpRemoved")+
            (previous==null?0:previous.Count(id=>!ids.Contains(id)));
        results["boardPnpErrors"]=Math.Max(errors,results.GetValueOrDefault("boardPnpErrors"));
        results["pnpGroupErrors"]=Math.Max(groupErrors,results.GetValueOrDefault("pnpGroupErrors"));
        previous=ids;
    }

    // Only the sparse timestamps are persisted and sent to the checkpoint
    // service. The worker sends lightweight progress between these samples.
    public Sample? Tick(double seconds) {
        if(Ended)return null;
        if(scans==0||!double.IsFinite(seconds)||seconds<lastTick||seconds-lastTick>3||
           (report.Samples.Count==0&&seconds!=0))
            throw new Stop("Наблюдение прерывалось. Проверьте параметры перехода в спящий режим.");
        lastTick=seconds;
        double sec=Math.Min(duration,Math.Floor(seconds*1000)/1000);
        report.Elapsed=sec;
        report.Results["boardObservationSec"]=sec;
        if(!Ended&&(sec<nextSample||duration-sec<1.5))return null;
        var sample=new Sample(sec,"pnp");
        report.Samples.Add(sample);
        nextSample=sec+15;
        return sample;
    }

    public void Complete((int Whea,int Pnp)? events) {
        if(!Ended||Due||scans!=duration/interval+1||report.Samples.LastOrDefault()?.Sec!=duration)
            throw new Stop("Наблюдение за устройствами завершилось не полностью.");
        if(events is { } counts){
            report.Results["wheaEvents"]=counts.Whea;
            report.Results["boardPnpEvents"]=counts.Pnp;
            if(counts.Whea>0||counts.Pnp>0)
                throw new Stop("Во время наблюдения Windows зарегистрировала события WHEA или Kernel-PnP. Проверьте системный журнал. Причина может быть в другом устройстве или драйвере.");
        } else report.Miss("События WHEA и Kernel-PnP за время наблюдения");
        if(report.Results["boardPnpErrors"]>0)
            throw new Stop("Windows сообщила о проблеме с устройством PnP. Проверьте диспетчер устройств и драйверы. Неисправность платы не установлена.");
    }
}
