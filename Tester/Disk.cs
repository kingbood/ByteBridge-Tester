using DiskInfoToolkit;
using DiskInfoToolkit.Enums.Interop;
using DiskInfoToolkit.Interop.Enums;
using Microsoft.Win32.SafeHandles;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace ByteBridge;
internal sealed partial class Worker {
    const int MiB=DiskReadProfile.BlockBytes;
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern SafeFileHandle CreateFileW(string path,uint access,uint share,nint sa,uint disp,uint flags,nint template);
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool SetFilePointerEx(SafeFileHandle h,long off,out long current,uint mode);
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool ReadFile(SafeFileHandle h,nint data,int bytes,out int read,nint overlap);
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool DeviceIoControl(SafeFileHandle h,uint control,nint inp,int inputSize,[Out] byte[] data,int size,out int returned,nint async);
    static bool OnDisk(string folder,int number) {
        if(folder.Length<3||!char.IsAsciiLetter(folder[0])||folder[1]!=':'||folder[2]!='\\') return false;
        var drive=new DriveInfo(folder[..3]);
        if(!drive.IsReady||drive.DriveType!=DriveType.Fixed||drive.AvailableFreeSpace<2L*1024*MiB) return false;
        for(var dir=new DirectoryInfo(folder);dir!=null;dir=dir.Parent)
            if(!dir.Exists||dir.Attributes.HasFlag(FileAttributes.ReparsePoint)) return false;
        using var h=CreateFileW(@"\\.\"+folder[..2],0,3,0,3,0,0);
        byte[] info=new byte[128];
        return !h.IsInvalid&&DeviceIoControl(h,0x00560000,0,0,info,128,out int n,0)&&n>=32&&
            BitConverter.ToInt32(info)==1&&BitConverter.ToInt32(info,8)==number;
    }
    void Disk(bool probe,string? pin) {
        bool ssd=r.Plan.Kind=="ssd";
        if(!r.Plan.Valid()||(!ssd&&r.Plan.Kind!="hdd")) throw new Stop("Неверный профиль накопителя.");
        bool leveled=r.Plan.Level!=0,full=r.Plan.Extended||r.Plan.Level==3;
        var physical=Optional("SELECT DeviceId,MediaType,SerialNumber,FriendlyName,Size,HealthStatus FROM MSFT_PhysicalDisk",Storage);
        StorageManager.ReloadStorages();
        var list=StorageManager.Storages.Where(d=>!d.IsRemoveableMedia&&d.DriveNumber>=0&&d.TotalSize>=16*MiB).Where(d=>{
            var meta=physical.FirstOrDefault(x=>x.Get("DeviceId")==d.DriveNumber.ToString());
            long type=meta?.Num("MediaType")??0;
            if(type==4||type==3) return (type==4)==ssd && (ssd||!(d.IsSSD||d.IsNVMe));
            return ssd && (d.IsNVMe||d.IsSSD);
        }).ToArray();
        if(list.Length==0) {
            var candidates=physical.Where(x=>x.Num("MediaType")==(ssd?4:3)).ToArray();
            if(candidates.Length>0) {
                var item=candidates[Pick(candidates.Select(x=>x.Get("FriendlyName")+" · "+x.Get("DeviceId")).ToArray())];
                r.Model=item.Get("FriendlyName");r.Field("Ёмкость, байт",item.Get("Size"));r.UnitHash=Wire.Id(item.Get("SerialNumber"));
                r.Field("HealthStatus Windows",item.Get("HealthStatus"));Identify();
            }
            if(candidates.Length>0&&!SensorAccess.Elevated()){
                r.Results["storageElevationNeeded"]=1;
                throw new Stop("Windows видит накопитель, но SMART недоступен без повышения прав. Запустите ByteBridge Tester от имени администратора и повторите опрос SMART.");
            }
            throw new Stop(candidates.Length>0
                ?"Windows видит накопитель, но контроллер не предоставил SMART. Проверьте драйвер контроллера и подключение."
                :"Не удалось подтвердить тип накопителя. Проверьте выбор SSD или HDD и драйвер контроллера.");
        }
        // A per-session device key stays in the parent and worker, never in the UI.
        var keys=list.Select(d=>Wire.Hash(Wire.Json(new{d.DriveNumber,d.Model,d.TotalSize,d.SerialNumber,d.Firmware}))).ToArray();
        int picked=pin==null?Pick(list.Select(d=>$"Диск {d.DriveNumber} · {d.Model} · {d.TotalSize>>30} ГиБ").ToArray()):Array.IndexOf(keys,pin);
        if(picked<0)throw new Stop("Накопитель отключён.");
        var disk=list[picked];
        r.Model=disk.Model??"";r.Vendor=disk.Vendor??"";
        r.Field("Ёмкость, байт",disk.TotalSize);r.Field("Интерфейс",disk.BusType);
        r.UnitHash=Wire.Id(disk.SerialNumber);r.Field("Прошивка",disk.Firmware);
        if(r.UnitHash==null) r.Miss("Серийный номер накопителя");
        var meta=physical.FirstOrDefault(x=>x.Get("DeviceId")==disk.DriveNumber.ToString());
        long? winHealth=long.TryParse(meta?.Get("HealthStatus"),out var status)?status:null;
        if(winHealth!=null) r.Field("HealthStatus Windows",winHealth);
        else r.Miss("HealthStatus Windows");
        Identify();Phase("smart");
        var smart=disk.Smart;
        // DiskInfoToolkit 1.1.2 reads ATA thresholds on discovery. Subsequent
        // Update calls replace the attribute objects with the values page only.
        // Match by attribute ID on this same device before the next status poll.
        var thresholds=ssd&&!disk.IsNVMe&&disk.BusType is StorageBusType.BusTypeSata or StorageBusType.BusTypeAta
            ?new AtaThresholds(smart.SmartAttributes.Where(a=>a!=null).Select(a=>(a.Attribute.ID,a.Attribute.Threshold)))
            :null;
        if(thresholds is {Count:>0})r.Results["ataThresholdCount"]=thresholds.Count;
        ulong? Attr(SmartAttributeType type)=>smart.SmartAttributes.FirstOrDefault(a=>a?.Info?.Type==type)?.Attribute.RawValueULong;
        void Record(string key,ulong? value) {
            if(value.HasValue) r.Results[key]=value.Value;
            else {
                // A missing value must never reuse a good value from a previous poll.
                bool lost=r.Results.Remove(key);
                r.Miss(key);
                if(lost) throw new Stop("Изменился набор показателей SMART. Чтение накопителя остановлено.");
            }
        }
        double limit=Guard.Limit(r.Plan.Kind,smart.TemperatureWarning);
        r.Results["stopC"]=limit;
        if(!probe)Attach(keys[picked]);
        r.Results["stopC"]=limit;
        double offset=r.Elapsed;
        var timer=Stopwatch.StartNew();
        var readClock=new Stopwatch();
        var trace=new StorageTrace(r.Plan.Seconds,s=>{
            r.Samples.Add(s);
            Send(new{type="sample",sample=s,counters=r.Results,r.Passes});
        });
        double last=-2;
        Sample? latest=null;
        void Deadline() {
            // Leveled budgets apply to the reading phase. Always allow the
            // closing SMART and power checks, even on a timed-out full scan.
            if(r.Plan.LocalTask is "smart" or "sequential"||leveled||timer.Elapsed.TotalSeconds<r.Plan.Seconds) return;
            r.Elapsed=Math.Round(offset+timer.Elapsed.TotalSeconds,3);
            throw new Stop(r.Plan.Extended
                ?$"Лимит {r.Plan.Seconds/60} мин. Сохранены результаты прочитанных участков. Полный цикл не подтверждён."
                :"Достигнут лимит времени проверки накопителя.");
        }
        Sample Monitor(string phase,bool force=false,DiskReadProfile? reading=null) {
            Deadline();
            if(!force&&timer.Elapsed.TotalSeconds-last<1) return latest!;
            Power();
            if(r.Plan.Level==3) Send(new{type="heartbeat",sec=Math.Round(offset+timer.Elapsed.TotalSeconds,3)});
            if(!StorageManager.Storages.Contains(disk)) throw new Stop("Накопитель отключён.");
            var before=smart.SmartAttributes.FirstOrDefault();
            double started=timer.Elapsed.TotalSeconds;
            if(leveled&&last>=0&&started-last>3)
                throw new Stop("Нет свежих показаний SMART. Чтение остановлено.",protection:true);
            disk.Update();
            r.Elapsed=Math.Round(offset+timer.Elapsed.TotalSeconds,3);
            r.Field("SMART",smart.DiskStatus);
            if(smart.SmartAttributes.Count==0) throw new Stop("SMART не прочитан.");
            // DiskInfoToolkit 1.1.2 replaces attribute objects on a successful refresh.
            // Failed reads can leave the old list intact, even on the first update.
            if(timer.Elapsed.TotalSeconds-started>3 || (before!=null&&ReferenceEquals(before,smart.SmartAttributes.FirstOrDefault())))
                throw new Stop("Не подтверждено обновление данных SMART. Нагрузка остановлена.");
            if(thresholds is {Count:>0}){
                var missing=thresholds.Missing(smart.SmartAttributes.Where(a=>a!=null)
                    .Select(a=>(a.Attribute.ID,a.Attribute.Threshold,a.Attribute.CurrentValue)));
                foreach(var attribute in smart.SmartAttributes){
                    if(attribute==null||!missing.TryGetValue(attribute.Attribute.ID,out var limitValue))continue;
                    var value=attribute.Attribute;
                    value.Threshold=limitValue;
                    attribute.Attribute=value;
                }
                if(missing.Count>0)r.Results["ataThresholdRestores"]=r.Results.GetValueOrDefault("ataThresholdRestores")+1;
            }
            Record("powerOnHours",Math.Max(smart.DetectedPowerOnHours,smart.MeasuredPowerOnHours) is >0 and var hours?hours:Attr(SmartAttributeType.PowerOnHours));
            Record("powerCycles",smart.PowerOnCount>0?smart.PowerOnCount:Attr(SmartAttributeType.PowerCycleCount));
            if(ssd) {
                Record("hostWritesGiB",disk.IsNVMe||smart.HostWrites>0||Attr(SmartAttributeType.HostDataWritten).HasValue
                    ?smart.HostWrites:null);
                Record("percentageUsed",Attr(SmartAttributeType.PercentageUsed));
                Record("mediaErrors",Attr(disk.IsNVMe?SmartAttributeType.MediaAndDataIntegrityErrors:SmartAttributeType.UncorrectableErrors)
                    ??Attr(SmartAttributeType.UncorrectableSectorCount));
                if(disk.IsNVMe) {
                    Record("criticalWarning",Attr(SmartAttributeType.CriticalWarning));
                    Record("availableSpare",Attr(SmartAttributeType.AvailableSpare));
                    Record("spareThreshold",Attr(SmartAttributeType.AvailableSpareThreshold));
                    Record("unsafeShutdowns",Attr(SmartAttributeType.UnsafeShutdownCount));
                }
            } else {
                Record("reallocated",Attr(SmartAttributeType.ReallocatedSectorsCount));
                Record("pending",Attr(SmartAttributeType.PendingSectorCount));
                Record("uncorrectable",Attr(SmartAttributeType.UncorrectableSectorCount));
                Record("readErrorRateRaw",Attr(SmartAttributeType.ReadErrorRate));
            }
            // Only interpret C7 when the toolkit recognises its meaning for
            // this model, and the OS confirms an ATA or SATA connection.
            ulong? crc=null;
            if(!disk.IsNVMe&&disk.BusType is StorageBusType.BusTypeSata or StorageBusType.BusTypeAta)
                crc=smart.SmartAttributes.FirstOrDefault(a=>a?.Info?.Type==SmartAttributeType.CRCErrorCount
                    &&a.Attribute.ID==0xC7)?.Attribute.RawValueULong;
            SmartHistory.Observe(r.Results,crc,
                disk.IsNVMe?Attr(SmartAttributeType.WarningCompositeTemperatureTime):null,
                disk.IsNVMe?Attr(SmartAttributeType.CriticalCompositeTemperatureTime):null);
            // Some ATA devices report 0 on loss of the sensor while the toolkit retains
            // the last converted reading. Require a temperature in the fresh payload too.
            bool hasTemp=disk.IsNVMe?Attr(SmartAttributeType.CompositeTemperature)>0:
                smart.SmartAttributes.Any(a=>a?.Info?.Type is SmartAttributeType.Temperature or SmartAttributeType.AirflowTemperature
                    &&a.Attribute.ID is 0xC2 or 0xBE or 0xF3&&a.Attribute.RawValue[0]>0);
            var s=new Sample(r.Elapsed,phase,hasTemp?smart.Temperature:null,Rate:reading?.TakeIntervalRate());
            if(s.Temp==null) r.Miss("Температура накопителя");
            if(leveled&&reading!=null)StorageLevels.Progress(r.Results,reading,((r.Resume?.Values.GetValueOrDefault("readSec")??0)+readClock.Elapsed.TotalSeconds));
            r.Results["smartSamples"]=(r.Resume?.Values.GetValueOrDefault("smartSamples")??0)+trace.Polls+1;
            trace.Add(s,force);
            if(smart.DiskStatus==DiskStatus.Unknown)
                throw new Stop("Состояние SMART не подтверждено повторным опросом. Чтение остановлено. Сохраните отчёт для анализа.");
            DiskHealth.Check(r.Results,ssd,disk.IsNVMe,smart.DiskStatus==DiskStatus.Good,winHealth);
            Guard.Check(s,limit,last<0);
            Power();
            Deadline();
            if(reading is {Completed:>0,Complete:false})r.Checkpoint?.Invoke(r.Elapsed,reading);
            latest=s;
            last=timer.Elapsed.TotalSeconds;
            return s;
        }
        Monitor("smart",true);
        if(r.Plan.LocalTask=="smart"){trace.Flush();return;}
        if(probe){
            Send(new{type="diskReady",key=keys[picked]});
            return;
        }
        if(!leveled&&!full&&disk.TotalSize<(ssd?130UL:258UL)*MiB)
            throw new Stop("Объём накопителя недостаточен для проверки всех участков стандартного профиля.");
        if(!leveled&&ssd&&r.Plan.Write) {
            Phase("write");
            if(disk.IsDynamicDisk) throw new Stop("Пробная запись на динамическом томе отключена.");
            string? folder=new[]{Path.GetTempPath(),Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)}
                .Concat(disk.Partitions.Where(p=>p.DriveLetter.HasValue).Select(p=>p.DriveLetter+@":\"))
                .FirstOrDefault(path=>OnDisk(path,disk.DriveNumber));
            if(folder==null) throw new Stop("Нет подходящего тома на этом SSD с запасом 2 ГиБ.");
            string path=Path.Combine(folder,"ByteBridge-"+Guid.NewGuid().ToString("N")+".tmp");
            Monitor("write",true);
            using var file=new FileStream(path,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,MiB,FileOptions.WriteThrough|FileOptions.DeleteOnClose);
            byte[] buf=new byte[MiB];
            byte[][] hashes=new byte[64][];
            var sw=new Stopwatch();
            for(int i=0;i<64;i++) {
                Monitor("write"); RandomNumberGenerator.Fill(buf);hashes[i]=SHA256.HashData(buf);
                sw.Start();file.Write(buf);sw.Stop();r.Results["writtenMiB"]=i+1;
            }
            Monitor("write");sw.Start();file.Flush(true);sw.Stop();
            r.Results["writeMiBs"]=Math.Round(64/sw.Elapsed.TotalSeconds,2);
            file.Position=0;sw.Reset();
            for(int i=0;i<64;i++) {
                Monitor("write");sw.Start();file.ReadExactly(buf);sw.Stop();
                r.AssertCorrect(SHA256.HashData(buf).AsSpan().SequenceEqual(hashes[i])?0:1,"Сверка временного файла SSD. ");
                r.Passes++;
            }
            r.Results["fileReadMiBs"]=Math.Round(64/sw.Elapsed.TotalSeconds,2);
            r.Miss("Чтение файла может включать кэш Windows");
        } else if(ssd) r.Miss(leveled?"Проверка записи SSD не входит в этот уровень":
            full?"Расширенный режим только для чтения":"Запись SSD отключена пользователем");
        string phase=full?"extended":"read";
        Phase(phase);
        try {
            ReadDisk(disk,limit,readClock,(force,reading)=>Monitor(phase,force,reading));
        } finally {trace.Flush();}
    }

    unsafe void ReadDisk(DiskInfoToolkit.Storage disk,double limit,Stopwatch readClock,Func<bool,DiskReadProfile?,Sample> monitor) {
        bool extended=r.Plan.Extended||r.Plan.Level==3,leveled=r.Plan.Level!=0;
        if(!extended) r.Miss("Проверка всей поверхности и всех повреждённых секторов");
        else r.Miss("Скрытые и резервные блоки накопителя, сверка содержимого с эталоном");
        const uint GenericRead=0x80000000,NoBuffering=0x20000000,GeometryEx=0x000700A0;
        // Never request write access, lock a volume or inspect the contents of blocks.
        using var h=CreateFileW(@"\\.\PhysicalDrive"+disk.DriveNumber,GenericRead,3,0,3,NoBuffering,0);
        if(h.IsInvalid) {
            r.Miss(extended?"Последовательное чтение накопителя":"Выборочное чтение физического диска");
            if(!extended&&r.Results.ContainsKey("fileReadMiBs")) {
                monitor(true,null);
                return;
            }
            throw new Stop("Windows запретила прямое чтение. В отчёте сохранены доступные данные SMART.");
        }
        byte[] geometry=new byte[256];
        // DISK_GEOMETRY_EX places BytesPerSector at byte 20 and DiskSize at byte 24.
        if(!DeviceIoControl(h,GeometryEx,0,0,geometry,geometry.Length,out int received,0)||received<32||
           BitConverter.ToUInt64(geometry,24)!=disk.TotalSize||disk.TotalSize>long.MaxValue)
            throw new Stop("Размер открытого физического диска не подтверждён. Чтение отменено.");
        var profile=new DiskReadProfile((long)disk.TotalSize,BitConverter.ToInt32(geometry,20),r.Plan.Kind=="ssd",extended,leveled&&!extended,r.Plan.LocalTask=="random");
        if(r.Resume?.Disk is {} cursor)profile.Restore(cursor);
        var ptr=NativeMemory.AlignedAlloc(MiB,4096);
        if(ptr==null) throw new OutOfMemoryException();
        bool failed=false;
        try {
            monitor(true,profile);
            readClock.Start();
            double debtMs=0;
            while(!profile.Complete) {
                // Always control the next I/O using live SMART, even when
                // the report keeps only a temperature peak every 24 s.
                var sample=monitor(false,profile);
                if((leveled||r.Plan.LocalTask=="sequential")&&((r.Resume?.Values.GetValueOrDefault("readSec")??0)+readClock.Elapsed.TotalSeconds)>=r.Plan.Seconds)break;
                var (offset,count)=profile.Next();
                long start=Stopwatch.GetTimestamp();
                bool ok=SetFilePointerEx(h,offset,out long pos,0);
                int n=0;
                if(ok&&pos==offset) ok=ReadFile(h,(nint)ptr,count,out n,0);
                if(!ok||pos!=offset||n!=count) {
                    string code=!ok?$"Windows · {Marshal.GetLastPInvokeError()}":"Неполный блок";
                    failed=true;
                    r.Results["readFailureOffset"]=offset;
                    throw new Stop($"Ошибка чтения с позиции {offset} байт. {code}. Проверьте копию данных и подключение.");
                }
                double ms=Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                profile.Advance(ms);
                r.Passes++;
                if(profile.Complete||(leveled||r.Plan.LocalTask=="sequential")&&((r.Resume?.Values.GetValueOrDefault("readSec")??0)+readClock.Elapsed.TotalSeconds)>=r.Plan.Seconds)break;
                if(!extended&&!leveled) {
                    int gap=profile.ShortPauseMs;
                    if(gap>0)Thread.Sleep(gap);
                    continue;
                }
                // QD=1. Pace using active IO time and temperature margin, outside the rate
                // measurement. Batch tiny waits for high-speed SSDs. No request retries.
                double duty=Guard.Duty(sample.Sec-(r.Resume?.Seconds??0),sample.Temp!.Value,limit);
                debtMs+=ms*(1/duty-1);
                if(debtMs>=10) {
                    long pause=Stopwatch.GetTimestamp();
                    Thread.Sleep((int)Math.Min(150,debtMs));
                    debtMs=Math.Max(0,debtMs-Stopwatch.GetElapsedTime(pause).TotalMilliseconds);
                }
            }
            readClock.Stop();
            monitor(true,profile);
            if(r.Plan.LocalTask=="sequential"&&profile.Completed==0)throw new Stop("Нет данных чтения диска.");
            if(leveled)StorageLevels.RequireFinished(profile,((r.Resume?.Values.GetValueOrDefault("readSec")??0)+readClock.Elapsed.TotalSeconds),r.Plan.Seconds);
        } finally {
            readClock.Stop();
            CryptographicOperations.ZeroMemory(new Span<byte>(ptr,MiB));
            NativeMemory.AlignedFree(ptr);
            profile.Publish(r.Results,failed);
            if(leveled||r.Plan.LocalTask=="sequential") {
                StorageLevels.Progress(r.Results,profile,((r.Resume?.Values.GetValueOrDefault("readSec")??0)+readClock.Elapsed.TotalSeconds));
                if(leveled&&extended&&((r.Resume?.Values.GetValueOrDefault("readSec")??0)+readClock.Elapsed.TotalSeconds)>r.Plan.Seconds)r.Results["extendedComplete"]=0;
            }
            if(extended&&r.Results["extendedComplete"]==0) r.Miss("Полный диапазон логических адресов накопителя");
        }
    }
}
