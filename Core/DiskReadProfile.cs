namespace ByteBridge;

// All offsets are logical addresses of the read-only PhysicalDrive handle. Coverage never
// includes a cacheable file read, and a short/failed block does not advance this cursor.
public sealed class DiskReadProfile {
    public const int BlockBytes=1024*1024;
    public const int SlowMs=250;
    public long Size {get;}
    public bool Extended {get;}
    public long Blocks {get;}
    public long Completed {get;private set;}
    public long Bytes {get;private set;}
    public bool Complete=>Completed==Blocks;
    public double Coverage=>Bytes==Size?100:Math.Min(99.999999,Math.Round(Bytes*100d/Size,6));
    public double? Rate=>ioMs>0?Math.Round(Bytes*1000d/BlockBytes/ioMs,2):null;
    double ioMs,peakMs;
    int slow;
    readonly long sampleSpan;

    public DiskReadProfile(long bytes,int sector,bool ssd,bool extended) {
        if(bytes<16L*BlockBytes||sector is <512 or >4096||(sector&(sector-1))!=0||bytes%sector!=0)
            throw new Stop("Не удалось подтвердить размер диска и выравнивание секторов. Чтение отменено.");
        Size=bytes;
        Extended=extended;
        // Reserve the first/last MiB in the short test. On a small device use fewer unique blocks.
        sampleSpan=Size/BlockBytes-2;
        Blocks=extended?(Size-1)/BlockBytes+1:Math.Min(ssd?128:256,sampleSpan);
    }
    public (long Offset,int Count) Next() {
        if(Complete) throw new InvalidOperationException("Все участки прочитаны.");
        long offset=Extended?Bytes:(1+(sampleSpan-1)*Completed/(Blocks-1))*BlockBytes;
        return (offset,(int)Math.Min(BlockBytes,Size-offset));
    }
    public void Advance(double ms) {
        if(ms<0||!double.IsFinite(ms)) throw new ArgumentOutOfRangeException(nameof(ms));
        Bytes+=Next().Count;
        Completed++;
        ioMs+=ms;
        peakMs=Math.Max(peakMs,ms);
        if(ms>=SlowMs) slow++;
    }
    public void Publish(Dictionary<string,double> results,bool failed=false) {
        if(Extended) results["extendedComplete"]=Complete?1:0;
        results["readCoveragePct"]=Coverage;
        results[Extended?"extendedMiB":"sampleMiB"]=Bytes/(double)BlockBytes;
        if(failed||Completed>0) results["readErrors"]=failed?1:0;
        if(Completed==0) return;
        results["readMaxMs"]=Math.Round(peakMs,2);
        results["slowReads"]=slow;
        if(Rate is double speed) results[Extended?"extendedReadMiBs":"sampleReadMiBs"]=speed;
    }
}

public static class DiskHealth {
    // ATA raw read error rates are vendor specific. They are reported but have no generic
    // threshold. The unsafe shutdown count is history, not evidence of an unreadable block.
    static readonly string[] Warnings=["criticalWarning","mediaErrors","reallocated","pending","uncorrectable"];
    static readonly string[] NvmeRequired=["criticalWarning","percentageUsed","mediaErrors","availableSpare","spareThreshold"];
    public static void Check(IReadOnlyDictionary<string,double> values,bool ssd,bool nvme,bool smartGood,long? windowsHealth) {
        if(windowsHealth is 1 or 2)
            throw new Stop("Windows сообщает о проблеме с накопителем. Сохраните данные до дальнейшей диагностики.");
        if(!smartGood||Warnings.Any(k=>values.GetValueOrDefault(k)>0)||values.GetValueOrDefault("percentageUsed")>=100)
            throw new Stop("Предупреждение SMART или нет подтверждения состояния. Сначала сохраните данные. Нагрузка отключена.");
        if(!ssd&&(!values.ContainsKey("pending")||!values.ContainsKey("reallocated")))
            throw new Stop("Нет ключевых SMART-атрибутов HDD. Чтение поверхности отменено.");
        if(!nvme) return;
        if(NvmeRequired.Any(k=>!values.ContainsKey(k)))
            throw new Stop("Не удалось прочитать обязательные показатели здоровья NVMe. Чтение отменено.");
        double spare=values["availableSpare"], threshold=values["spareThreshold"];
        if(spare is <=0 or >100 || threshold is <0 or >100 || spare<threshold || (spare==threshold&&threshold<100))
            throw new Stop("Резерв блоков NVMe ненадёжен или достиг порога контроллера. Сначала сохраните данные.");
    }
}
