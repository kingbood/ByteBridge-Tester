namespace ByteBridge;

// The first two levels stop on time, the third on total logical coverage.
// All three use a single read-only queue. Level 0 keeps the legacy profile.
public static class StorageLevels {
    public static void Progress(Dictionary<string,double> results,DiskReadProfile profile,double seconds) {
        profile.Progress(results);
        results["readUniqueMiB"]=profile.UniqueBytes/(double)DiskReadProfile.BlockBytes;
        results["readSec"]=Math.Round(seconds,3);
        if(seconds>0&&profile.Completed>0)results["readWallMiBs"]=Math.Round(profile.Bytes/(double)DiskReadProfile.BlockBytes/seconds,2);
    }

    public static void RequireFinished(DiskReadProfile profile,double seconds,int budget) {
        if(profile.Extended) {
            if(!profile.Complete||seconds>budget)
                throw new Stop("Лимит полного чтения — 24 часа. Сохранены частичные результаты. Весь диапазон за отведённое время не подтверждён.");
        } else if(!profile.TimedSample||seconds<budget||profile.Completed==0)
            throw new Stop("Выборочное чтение не выполнено в полном объёме.");
    }
}

// Store and notify exactly the same samples. Temperature checks always
// consume the original live reading, never the decimated report series.
public sealed class StorageTrace(int budget,Action<Sample> publish) {
    readonly double interval=Math.Max(1,budget/3600d);
    Sample? peak,latest;
    long window=-1;
    public int Polls {get;private set;}
    public void Add(Sample current,bool boundary) {
        Polls++;
        if(interval<=1||boundary||current.Temp is null) {
            PublishPeak();
            publish(current);
            return;
        }
        long next=(long)(current.Sec/interval);
        if(next!=window) {
            PublishPeak();
            window=next;
        }
        latest=current;
        if(peak==null||current.Temp>=peak.Temp)peak=current;
    }
    void PublishPeak() {
        var pending=peak;
        peak=latest=null;
        if(pending!=null)publish(pending);
    }
    // A protection stop need not coincide with a temperature peak. Preserve
    // the final live observation too, including a bad or missing sensor.
    public void Flush() {
        var tail=latest!=peak?latest:null;
        PublishPeak();
        if(tail!=null)publish(tail);
    }
}
