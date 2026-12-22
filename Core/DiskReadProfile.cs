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
    public bool TimedSample {get;}
    public bool Random4K {get;}
    // On Windows a separate 8 ms sleep per 4 KiB read can take an entire
    // scheduler tick. Group the same pause budget for SSDs only. SMART
    // and cancellation checks still occur before each individual read.
    readonly int pauseGroup;
    public int ShortPauseMs {
        get {
            if(Complete||Completed==0||Extended||TimedSample)return 0;
            if(pauseGroup==1)return 8;
            return Completed%pauseGroup==0||Completed==Blocks-1 ? 8*(int)((Completed-1)%pauseGroup+1) : 0;
        }
    }
    public bool Complete=>!TimedSample&&Completed==Blocks;
    public long UniqueBytes=>TimedSample?Math.Min(Bytes,sampleSpan*BlockBytes):Bytes;
    public double Coverage=>UniqueBytes==Size?100:Math.Min(99.999999,Math.Round(UniqueBytes*100d/Size,6));
    public double? Rate=>ioMs>0?Math.Round(Bytes*1000d/BlockBytes/ioMs,2):null;
    double ioMs,peakMs,lastSampleMs;
    long slow,peakOffset,lastSampleBytes;
    // One entry per latency bin, not per block. Even a day-long run uses
    // 224 KiB or less. Buckets are 0.01 ms through 100 ms, 0.1 ms through
    // 1 s, then 1 ms through 10 s. Longer stalls share the maximum.
    readonly long[] latency=new long[28002];
    readonly long sampleSpan;
    readonly int runLength;
    // Each bin covers one sixteenth of the logical address range. Record
    // service times and counts, never sector contents or user data.
    const int Zones=16;
    readonly long[] zoneOps=new long[Zones];
    readonly double[] zonePeak=new double[Zones];
    bool completeMap=true;
    long delayed,verySlow;

    public DiskReadProfile(long bytes,int sector,bool ssd,bool extended,bool timedSample=false,bool random4K=false) {
        if(random4K&&(timedSample||extended))throw new ArgumentException("Для 4 КиБ нужен отдельный режим.");
        Random4K=random4K;
        pauseGroup=random4K&&ssd?8:1;
        if(timedSample&&extended)throw new ArgumentException("Нельзя совмещать выборочное и полное чтение.");
        TimedSample=timedSample;
        if(bytes<16L*BlockBytes||sector is <512 or >4096||(sector&(sector-1))!=0||bytes%sector!=0)
            throw new Stop("Не удалось подтвердить размер диска и выравнивание секторов. Чтение отменено.");
        Size=bytes;
        Extended=extended;
        // Reserve the first/last MiB in the short test. On a small device use fewer unique blocks.
        sampleSpan=Size/BlockBytes-2;
        runLength=ssd?8:32;
        Blocks=random4K?Math.Min(ssd?4096:1024,sampleSpan):extended?(Size-1)/BlockBytes+1:timedSample?sampleSpan:Math.Min(ssd?128:256,sampleSpan);
    }
    // Visit one short run in each zone, then the next run of each zone.
    // HDD runs are longer to limit seeks. One sweep is an exact permutation
    // of the interior MiB blocks, so repeated reads need no bitmap.
    long TimedBlock() {
        long block=Completed%sampleSpan;
        long runs=sampleSpan/runLength,run=block/runLength;
        if(run>=runs)return block;
        long zones=Math.Min(128,runs);
        long zone=run%zones,row=run/zones;
        long index=zone*(runs/zones)+Math.Min(zone,runs%zones)+row;
        return index*runLength+block%runLength;
    }
    public (long Offset,int Count) Next() {
        if(Complete) throw new InvalidOperationException("Все участки прочитаны.");
        if(Random4K){
            // Permute the strata without replacement. Pick one aligned 4 KiB
            // block per stratum, outside the reserved first and last MiB.
            long bin=Completed*104729%Blocks;
            long from=bin*sampleSpan/Blocks,until=(bin+1)*sampleSpan/Blocks;
            uint key=Patterns.Mix((uint)bin+1);
            long block=1+from+key%(until-from);
            return (block*BlockBytes+(Patterns.Mix(key)&255)*4096L,4096);
        }
        long offset=Extended?Bytes:
            (1+(TimedSample?TimedBlock():(sampleSpan-1)*Completed/(Blocks-1)))*BlockBytes;
        return (offset,(int)Math.Min(BlockBytes,Size-offset));
    }
    // Sample only at a telemetry tick. A cumulative average masks late
    // slowdowns on a long read. The final throughput still uses all bytes.
    public double? TakeIntervalRate() {
        double activeMs=ioMs-lastSampleMs;
        long bytes=Bytes-lastSampleBytes;
        lastSampleMs=ioMs;
        lastSampleBytes=Bytes;
        return activeMs>0&&bytes>0?Math.Round(bytes*1000d/BlockBytes/activeMs,2):null;
    }
    public record Cursor(long Size,long Completed,long Bytes,double Io,double Peak,long Slow,long PeakOffset,long[] Latency){
        public long[]? ZoneOps {get;init;}
        public double[]? ZonePeak {get;init;}
        public long Delayed {get;init;}
        public long VerySlow {get;init;}
    }
    public Cursor Save()=>new(Size,Completed,Bytes,ioMs,peakMs,slow,peakOffset,(long[])latency.Clone()){
        ZoneOps=completeMap?(long[])zoneOps.Clone():null,ZonePeak=completeMap?(double[])zonePeak.Clone():null,Delayed=delayed,VerySlow=verySlow
    };
    public void Restore(Cursor c){
        if(Random4K||c.Size!=Size||c.Completed<1||c.Latency.Length!=latency.Length||c.Latency.Sum()!=c.Completed||
           c.Bytes!=checked(c.Completed*BlockBytes)||!TimedSample&&c.Completed>=Blocks||c.Io<=0)
            throw new Stop("Размер открытого физического диска не подтверждён. Чтение отменено.");
        completeMap=c.ZoneOps!=null||c.ZonePeak!=null;
        if(completeMap){
            if(c.ZoneOps is not {Length:Zones}||c.ZonePeak is not {Length:Zones}||
                c.ZoneOps.Any(n=>n<0||n>c.Completed)||c.ZoneOps.Sum()!=c.Completed||
                c.ZonePeak.Any(n=>!double.IsFinite(n)||n<0||n>c.Peak)||c.ZonePeak.Max()!=c.Peak||
                c.Delayed<c.Slow||c.Delayed>c.Completed||c.VerySlow<0||c.VerySlow>c.Slow)
                throw new Stop("Карта чтения не соответствует сохранённой проверке.");
            c.ZoneOps.CopyTo(zoneOps,0);c.ZonePeak.CopyTo(zonePeak,0);
            delayed=c.Delayed;verySlow=c.VerySlow;
        }
        Completed=c.Completed;Bytes=lastSampleBytes=c.Bytes;ioMs=lastSampleMs=c.Io;
        slow=c.Slow;peakOffset=c.PeakOffset;peakMs=c.Peak;c.Latency.CopyTo(latency,0);
    }
    public void Advance(double ms) {
        if(ms<0||!double.IsFinite(ms)) throw new ArgumentOutOfRangeException(nameof(ms));
        var (offset,count)=Next();
        int zone=(int)((UInt128)(ulong)offset*Zones/(ulong)Size);
        zoneOps[zone]++;
        zonePeak[zone]=Math.Max(zonePeak[zone],ms);
        if(ms>=50)delayed++;
        if(ms>=1000)verySlow++;
        if(Completed==0||ms>peakMs) {peakMs=ms;peakOffset=offset;}
        int bin=ms switch {
            <=100 => (int)Math.Round(ms*100),
            <=1000 => 10000+(int)Math.Round((ms-100)*10),
            <=10000 => 19000+(int)Math.Round(ms-1000),
            _ => latency.Length-1
        };
        latency[bin]++;
        Bytes+=count;
        Completed++;
        ioMs+=ms;
        if(ms>=SlowMs) slow++;
    }
    double Percentile(int pct,int denominator=100) {
        long remaining=(Completed*pct+denominator-1)/denominator; // nearest rank, no interpolation
        for(int i=0;i<latency.Length;i++){
            remaining-=latency[i];
            if(remaining>0)continue;
            double ms=i switch {
                <=10000 => i/100d,
                <=19000 => 100+(i-10000)/10d,
                <=28000 => 1000+(i-19000),
                _ => peakMs
            };
            return Math.Min(ms,Math.Round(peakMs,2));
        }
        throw new InvalidOperationException("Пустая гистограмма чтения.");
    }
    public void Progress(Dictionary<string,double> results) {
        results["readCoveragePct"]=Coverage;
        results["readUniqueMiB"]=UniqueBytes/(double)BlockBytes;
        if(Completed>0)results["readOps"]=Completed;
        if(completeMap){
            results["readAreas"]=zoneOps.Count(n=>n>0);
            results["readOver50Ms"]=delayed;
            results["readOver1000Ms"]=verySlow;
            for(int z=0;z<Zones;z++){
                if(zoneOps[z]==0)continue;
                results["area"+z+"Ops"]=zoneOps[z];
                results["area"+z+"MaxMs"]=Math.Round(zonePeak[z],2);
            }
        }
        results[Extended?"extendedMiB":"sampleMiB"]=Bytes/(double)BlockBytes;
    }
    public void Publish(Dictionary<string,double> results,bool failed=false) {
        Progress(results);
        if(Random4K)results["readBlockKiB"]=4;
        if(Extended) results["extendedComplete"]=Complete?1:0;
        if(failed||Completed>0) results["readErrors"]=failed?1:0;
        if(Completed==0) return;
        results["readOps"]=Completed;
        results["readMeanMs"]=Math.Round(Math.Min(peakMs,ioMs/Completed),2);
        results["readWorstOffset"]=peakOffset;
        // Per-operation service rate at QD=1. Excludes deliberate idle time
        // and SMART polling. This is not the random 4 KiB IOPS of a vendor test.
        if(ioMs>0){
            results["readIOPS"]=Math.Round(Completed*1000d/ioMs,2);
            results["readIoSec"]=Math.Round(ioMs/1000,6);
        }
        if(Completed>=1000)results["readP999Ms"]=Percentile(999,1000);
        if(Completed>=100) {
            results["readP50Ms"]=Percentile(50);
            results["readP95Ms"]=Percentile(95);
            results["readP99Ms"]=Percentile(99);
        }
        results["readMaxMs"]=Math.Round(peakMs,2);
        results["slowReads"]=slow;
        if(Rate is double speed) results[Extended?"extendedReadMiBs":"sampleReadMiBs"]=speed;
    }
    // Separate QD1 workload. It earns neither MiB coverage nor primary passes.
    public void Publish4K(Dictionary<string,double> result,double seconds,bool failed){
        if(!Random4K)throw new InvalidOperationException();
        result["disk4kOps"]=Completed;
        result["disk4kErrors"]=failed?1:0;
        result["disk4kSec"]=Math.Round(seconds,6);
        if(Completed<1||ioMs<=0)return;
        result["disk4kIOPS"]=Math.Round(Completed*1000d/ioMs,2);
        result["disk4kMiBs"]=Math.Round(Completed*1000d/ioMs/256,2);
        result["disk4kMaxMs"]=Math.Round(peakMs,2);
        if(Completed<100)return;
        result["disk4kP50Ms"]=Percentile(50);result["disk4kP95Ms"]=Percentile(95);
        result["disk4kP99Ms"]=Percentile(99);
    }
}

public static class DiskHealth {
    // ATA raw read error rates are vendor specific. They are reported but have no generic
    // threshold. The unsafe shutdown count is history, not evidence of an unreadable block.
    static readonly string[] Warnings=["criticalWarning","mediaErrors","reallocated","pending","uncorrectable"];
    static readonly string[] NvmeRequired=["criticalWarning","percentageUsed","mediaErrors","availableSpare","spareThreshold"];
    static readonly string[] NvmeFlags=[
        "мало резервных блоков", "температура вне нормы", "снижена надёжность",
        "носитель только для чтения", "сбой резервирования кэша", "сбой области постоянной памяти"
    ];
    static string WarningText(double raw) {
        if(!double.IsInteger(raw)||raw is <1 or >255) return "некорректное значение";
        int flags=(int)raw;
        var reasons=NvmeFlags.Where((_,i)=>(flags&(1<<i))!=0).ToList();
        if((flags&0xc0)!=0) reasons.Add($"неизвестные флаги 0x{flags&0xc0:X2}");
        return string.Join(", ",reasons);
    }
    public static void Check(IReadOnlyDictionary<string,double> values,bool ssd,bool nvme,bool smartGood,long? windowsHealth) {
        if(nvme&&values.TryGetValue("criticalWarning",out double warning)&&warning!=0)
            throw new Stop($"SMART NVMe · {WarningText(warning)}. Нагрузка отключена. Сначала сохраните данные.");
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

// These are lifetime counters. An old cable incident or hot period alone
// does not prove a fault. A new incident while testing needs investigation.
public static class SmartHistory {
    public static void Observe(Dictionary<string,double> values,ulong? crc,ulong? warmMinutes,ulong? criticalMinutes) {
        var sample=new Dictionary<string,double>();
        if(crc.HasValue)sample["sataCrcRaw"]=crc.Value;
        if(criticalMinutes.HasValue)sample["nvmeCriticalMinutes"]=criticalMinutes.Value;
        if(warmMinutes.HasValue)sample["nvmeWarningMinutes"]=warmMinutes.Value;
        var issue=SmartTrend.Compare(values,sample,["sataCrcRaw","nvmeCriticalMinutes","nvmeWarningMinutes"]);
        if(issue!=null)throw issue;
    }
}
