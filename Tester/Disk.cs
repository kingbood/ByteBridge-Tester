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
        bool fileOnly=r.Plan.LocalTask=="file";
        using var health=new DriveAccess(ssd);
        var list=health.Cards;
        if(list.Length==0) {
        var physical=Optional("SELECT DeviceId,MediaType,SerialNumber,FriendlyName,Size,HealthStatus FROM MSFT_PhysicalDisk",Storage);
            var candidates=physical.Where(x=>x.Num("MediaType")==(ssd?4:3)).ToArray();
            if(candidates.Length>0) {
                var item=candidates[Pick(candidates.Select(x=>x.Get("FriendlyName")+" · "+x.Get("DeviceId")).ToArray())];
                r.Model=item.Get("FriendlyName");r.Field("Ёмкость, байт",item.Get("Size"));r.UnitHash=Wire.Id(item.Get("SerialNumber"));
                r.Field("HealthStatus Windows",item.Get("HealthStatus"));Identify();
            }
            if(candidates.Length>0&&!SensorAccess.Elevated()&&!HardwareBridge.Active){
                r.Results["storageElevationNeeded"]=1;
                throw new Stop("Windows видит накопитель, но SMART недоступен без повышения прав. Подключите службу ByteBridge Hardware и повторите опрос SMART.");
            }
            throw new Stop(candidates.Length>0
                ?"Windows видит накопитель, но контроллер не предоставил SMART. Проверьте драйвер контроллера и подключение."
                :"Не удалось подтвердить тип накопителя. Проверьте выбор SSD или HDD и драйвер контроллера.");
        }
        // A per-session device key stays in the parent and worker, never in the UI.
        var keys=list.Select(d=>d.Key).ToArray();
        int picked=pin==null?Pick(list.Select(d=>$"Диск {d.DriveNumber} · {d.Model} · {d.TotalSize>>30} ГиБ").ToArray()):Array.IndexOf(keys,pin);
        if(picked<0)throw new Stop("Накопитель отключён.");
        var disk=list[picked];
        r.Model=disk.Model??"";r.Vendor=disk.Vendor??"";
        r.Field("Ёмкость, байт",disk.TotalSize);r.Field("Интерфейс",disk.BusType);
        r.UnitHash=disk.UnitHash;r.Field("Прошивка",disk.Firmware);
        if(r.UnitHash==null) r.Miss("Серийный номер накопителя");
        if(r.UnitHash!=null)r.Field("Источник отпечатка","Серийный номер накопителя");
        if(!disk.Matched)r.Miss("Привязка сведений Windows к накопителю");
        long? winHealth=disk.Health;
        if(winHealth!=null) r.Field("HealthStatus Windows",winHealth);
        else r.Miss("HealthStatus Windows");
        Identify();Phase("smart");
        // Keep the SMART session tied to the same storage object and raw device.
        double limit=disk.Limit;
        r.Results["stopC"]=limit;
        if(!probe)Attach(keys[picked]);
        health.Select(picked);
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
            if(r.Plan.LocalTask is "smart" or "sequential" or "surface" or "mixed"||leveled||timer.Elapsed.TotalSeconds<r.Plan.Seconds) return;
            r.Elapsed=Math.Round(offset+timer.Elapsed.TotalSeconds,3);
            throw new Stop(r.Plan.Extended
                ?$"Лимит {r.Plan.Seconds/60} мин. Сохранены результаты прочитанных участков. Полный цикл не подтверждён."
                :"Достигнут лимит времени проверки накопителя.");
        }
        Sample Monitor(string phase,bool force=false,DiskReadProfile? reading=null) {
            Deadline();
            if(!force&&timer.Elapsed.TotalSeconds-last<1) return latest!;
            Power();
            if(r.Plan.Level==3||r.Plan.LocalTask=="surface") Send(new{type="heartbeat",sec=Math.Round(offset+timer.Elapsed.TotalSeconds,3)});
            double started=timer.Elapsed.TotalSeconds;
            if(last>=0&&started-last>3)
                throw new Stop("Нет свежих показаний SMART. Чтение остановлено.",protection:true);
            var poll=health.Poll();
            foreach(var pair in poll.Counters)r.Results[pair.Key]=pair.Value;
            foreach(var key in poll.Missing)r.Miss(key);
            var temperature=poll.Temperature;
            r.Elapsed=Math.Round(offset+timer.Elapsed.TotalSeconds,3);
            r.Field("SMART",poll.Status);
            if(timer.Elapsed.TotalSeconds-started>3)
                throw new Stop("Нет свежих показаний SMART. Нагрузка остановлена.",protection:true);
            var s=new Sample(r.Elapsed,phase,temperature,Rate:reading?.TakeIntervalRate());
            if(temperature is double temp){
                r.Results.TryAdd("diskStartC",temp);
                r.Results["diskEndC"]=temp;
                r.Results["diskPeakC"]=Math.Max(temp,r.Results.GetValueOrDefault("diskPeakC"));
            }
            if(s.Temp==null) r.Miss("Температура накопителя");
            if(reading!=null)StorageLevels.Progress(r.Results,reading,(r.Resume?.Values.GetValueOrDefault("readSec")??0)+readClock.Elapsed.TotalSeconds);
            r.Results["smartSamples"]=(r.Resume?.Values.GetValueOrDefault("smartSamples")??0)+trace.Polls+1;
            trace.Add(s,force);
            if(poll.Reason!=null)throw new Stop(poll.Reason,poll.Fault,poll.Protection);
            Guard.Check(s,limit,last<0);
            Power();
            Deadline();
            if(reading is {Completed:>0,Complete:false})r.Checkpoint?.Invoke(r.Elapsed,reading);
            latest=s;
            last=timer.Elapsed.TotalSeconds;
            return s;
        }
        Monitor("smart",true);
        if(ssd&&!r.Results.ContainsKey("percentageUsed")&&!r.Results.ContainsKey("ataLifeRemainingPct"))
            r.Miss("Расчётный ресурс SSD по данным производителя");
        if(!ssd&&!r.Results.ContainsKey("uncorrectable"))r.Miss("Неисправимые ошибки чтения HDD");
        if(r.Results.GetValueOrDefault("smartBinding")!=2)r.Miss("Сверка серийного номера с дескриптором Windows");
        if(r.Plan.LocalTask=="smart"){
            Thread.Sleep(1000);
            Monitor("smart",true);
            r.Miss("Чтение и запись данных на накопителе");
            trace.Flush();return;
        }
        if(probe){
            Send(new{type="diskReady",key=keys[picked]});
            return;
        }
        if(!leveled&&!full&&disk.TotalSize<(ssd?130UL:258UL)*MiB)
            throw new Stop("Объём накопителя недостаточен для проверки всех участков стандартного профиля.");
        if(!leveled&&r.Plan.Write&&(ssd||fileOnly)) {
            Phase("write");
            if(disk.IsDynamicDisk) throw new Stop("Пробная запись на динамическом томе отключена.");
            string? folder=new[]{Path.GetTempPath(),Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)}
                .Concat(disk.Roots)
                .FirstOrDefault(path=>OnDisk(path,disk.DriveNumber));
            if(folder==null) throw new Stop("На выбранном диске не найден подходящий том с запасом 2 ГиБ.");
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
                bool valid=SHA256.HashData(buf).AsSpan().SequenceEqual(hashes[i]);
                r.Results["fileErrors"]=r.Results.GetValueOrDefault("fileErrors")+(valid?0:1);
                r.AssertCorrect(valid?0:1,"Сверка временного файла. ");
                r.Results["fileCheckedMiB"]=i+1;
                r.Passes++;
            }
            r.Results["fileReadMiBs"]=Math.Round(64/sw.Elapsed.TotalSeconds,2);
            r.Miss("Чтение файла может включать кэш Windows");
            if(fileOnly){
                Monitor("write",true);
                trace.Flush();r.Miss("Чтение всей поверхности диска");return;
            }
        } else if(!ssd)r.Miss("Запись на накопитель");
        else r.Miss(leveled?"Проверка записи SSD не входит в этот уровень":
            full?"Расширенный режим только для чтения":"Запись SSD отключена пользователем");
        string phase=full?"extended":"read";
        Phase(phase);
        try {
            ReadDisk(disk,limit,readClock,(force,reading)=>Monitor(phase,force,reading),health);
        } finally {trace.Flush();}
    }

    void ReadDisk(DriveCard disk,double limit,Stopwatch readClock,Func<bool,DiskReadProfile?,Sample> monitor,DriveAccess health) {
        bool extended=r.Plan.Extended||r.Plan.Level==3,leveled=r.Plan.Level!=0;
        if(!extended) r.Miss("Проверка всей поверхности и всех повреждённых секторов");
        else r.Miss("Скрытые и резервные блоки накопителя, сверка содержимого с эталоном");
        int sector=health.Open();
        if(sector==0) {
            r.Miss(extended?"Последовательное чтение накопителя":"Выборочное чтение физического диска");
            if(!extended&&r.Results.ContainsKey("fileReadMiBs")) {
                monitor(true,null);
                return;
            }
            throw new Stop("Windows запретила прямое чтение. В отчёте сохранены доступные данные SMART.");
        }
        bool mixed=r.Plan.LocalTask=="mixed",surface=r.Plan.LocalTask=="surface";
        bool timed=leveled||mixed||surface||r.Plan.LocalTask=="sequential";
        r.Results["diskSectorBytes"]=sector;
        var profile=new DiskReadProfile((long)disk.TotalSize,sector,r.Plan.Kind=="ssd",extended,(leveled||mixed)&&!extended,r.Plan.LocalTask=="random");
        if(r.Resume?.Disk is {} cursor)profile.Restore(cursor);
        double prior=r.Resume?.Values.GetValueOrDefault("readSec")??0;
        double Seconds()=>prior+readClock.Elapsed.TotalSeconds;
        r.Results["diskQueueDepth"]=1;
        if((leveled||mixed)&&r.Resume==null)r.Results["diskReadVersion"]=2;
        bool failed=false;
        void ReadOne(DiskReadProfile selected){
            var (offset,count)=selected.Next();
            try{selected.Advance(health.Block(offset,count));}
            catch(Stop ex)when(!ex.Protection){failed=true;r.Results["readFailureOffset"]=offset;throw;}
        }
        try {
            monitor(true,profile);
            readClock.Start();
            // Random QD1 probe shares the original deadline. A saved cursor is
            // only emitted during primary reads, after this probe is closed.
            if((leveled||mixed)&&r.Resume==null){
                var random=new DiskReadProfile((long)disk.TotalSize,sector,r.Plan.Kind=="ssd",false,false,true);
                double cap=Math.Min(30,r.Plan.Seconds*.1);
                r.Results["disk4kActive"]=1;
                try {
                    while(!random.Complete&&Seconds()<cap){
                        monitor(false,null);
                        if(Seconds()>=cap)break;
                        ReadOne(random);
                        if(random.Completed%64==0)r.Results["disk4kOps"]=random.Completed;
                    }
                }finally{
                    r.Results.Remove("disk4kActive");
                    random.Publish4K(r.Results,Seconds(),failed);
                }
                if(random.Completed==0)throw new Stop("Измерения 4 КиБ не получены. Проверка не завершена.");
                monitor(true,profile);
            }
            while(!profile.Complete) {
                // Always control the next I/O using live SMART, even when
                // the report keeps only a temperature peak every 24 s.
                monitor(false,profile);
                if(timed&&Seconds()>=r.Plan.Seconds)break;
                ReadOne(profile);
                r.Passes++;
                if(profile.Complete||timed&&Seconds()>=r.Plan.Seconds)break;
            }
            readClock.Stop();
            health.Verify();
            monitor(true,profile);
            if(profile.Completed==0)throw new Stop("Нет данных чтения диска.");
            if(leveled||mixed||surface)StorageLevels.RequireFinished(profile,Seconds(),r.Plan.Seconds);
        } finally {
            readClock.Stop();
            profile.Publish(r.Results,failed);
            StorageLevels.Progress(r.Results,profile,Seconds());
            if((leveled||surface)&&extended&&Seconds()>r.Plan.Seconds)r.Results["extendedComplete"]=0;
            if(extended&&r.Results["extendedComplete"]==0) r.Miss("Полный диапазон логических адресов накопителя");
        }
    }
}
