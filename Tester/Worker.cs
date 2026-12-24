using System.Text;
using System.Text.Json;
using System.Runtime.InteropServices;
using System.Diagnostics;
using System.Management;
using System.Globalization;
using LibreHardwareMonitor.Hardware;

namespace ByteBridge;
internal sealed partial class Worker(Report r) {
    static readonly StreamWriter Output=new(Console.OpenStandardOutput(),new UTF8Encoding(false)){AutoFlush=true};
    static readonly StreamReader Input=new(Console.OpenStandardInput(),Encoding.UTF8);
    static void Send(object packet){lock(Output)Output.WriteLine(Wire.Json(packet));}
    static int Pick(string[] names) {
        if(names.Length==0) throw new Stop("Нет совместимых устройств этой категории.");
        if(names.Length==1) return 0;
        Send(new{type="pick",names});
        if(!int.TryParse(Input.ReadLine(),out int i)||i<0||i>=names.Length) throw new Stop("Устройство не выбрано.");
        return i;
    }
    void Identify()=>Send(new{type="identified",r.Model,r.Vendor,r.Facts});
    void Phase(string phase)=>Send(new{type="phase",phase});
    // A one-shot rendezvous before the local engine starts its monotonic clock.
    // The parent and all workers use the same Windows performance counter.
    bool coordinated;
    void Synchronize(double warmup,Action? poll){
        Send(new{type="proReady",warmup});
        var pending=Input.ReadLineAsync();
        while(!pending.Wait(500))poll?.Invoke();
        var reply=pending.GetAwaiter().GetResult()?.Split(' ');
        if(reply is not [var a,var b]||!long.TryParse(a,out var epoch)||!long.TryParse(b,out var start)||
           epoch<=0||start<=epoch||Stopwatch.GetElapsedTime(Stopwatch.GetTimestamp(),start).TotalSeconds>GpuTiming.MaxWarmupSec+2)
            throw new Stop("Не удалось согласовать время старта группы.");
        var lastPoll=Stopwatch.GetTimestamp();
        while(true){
            double ms=Stopwatch.GetElapsedTime(Stopwatch.GetTimestamp(),start).TotalMilliseconds;
            if(ms>200&&poll!=null&&Stopwatch.GetElapsedTime(lastPoll).TotalMilliseconds>=500){
                poll();
                lastPoll=Stopwatch.GetTimestamp();
                continue;
            }
            if(ms<=0)break;
            Thread.Sleep((int)Math.Clamp(ms,1,250));
        }
        var now=Stopwatch.GetTimestamp();
        if(Stopwatch.GetElapsedTime(start,now).TotalSeconds>.5)
            throw new Stop("Процесс не успел к общему старту группы.");
        r.Results["proClockSec"]=Math.Round(Stopwatch.GetElapsedTime(epoch,now).TotalSeconds,6);
        r.Results["proWarmupSec"]=warmup;
    }
    Engine Engine(GpuThermals? gpuLimits=null,Action<Sample>? live=null)=>new(r,live??(s=>Send(new{type="sample",sample=s,counters=r.Results,r.Passes})),()=>{
        Power();
        if(r.Plan.Kind=="gpu") {
            var memory=SystemMemory.Read();
            GpuMemoryBudget.Observe(r,memory.AvailableMiB,memory.CommitMiB,r.Samples.LastOrDefault()?.Phase);
        }
    },gpuLimits,coordinated?Synchronize:null);
    public static void MainLoop() {
        CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
        // A worker won't touch hardware until the parent binds the Windows job and writes the plan.
        var line=Input.ReadLine();
        if(line is null)return;
        if(line=="graphicsInventory"){ListGraphics();return;}
        if(line=="boardProbe"){ProbeBoard();return;}
        if(line=="notebookInventory"){
            try{Send(MainForm.NotebookInventory());}
            catch(Exception){Send(new{type="problem",reason="Нет ответа служб Windows при опросе ноутбука."});}
            return;
        }
        string? groupTicket=null;
        if(line.StartsWith("pro:",StringComparison.Ordinal)){
            var group=line.Split(':',3);
            if(group.Length!=3||group[1].Length>64)return;
            groupTicket=group[1];line=group[2];
        }
        bool coordinated=groupTicket!=null&&line.StartsWith("sync:",StringComparison.Ordinal);
        if(coordinated)line=line[5..];
        BoardPorts? manual=null;
        if(line.StartsWith("ports:",StringComparison.Ordinal)){
            var pair=line.Split(':',3);
            if(pair.Length!=3)return;
            try {manual=BoardPorts.Decode(pair[1]);}
            catch(Stop ex){Send(new{type="problem",reason=ex.Message});return;}
            line=pair[2];
        }
        string? scope=null;
        bool resume=false;
        bool cycle=line.StartsWith("cycle:",StringComparison.Ordinal);
        bool online=line.StartsWith("online:",StringComparison.Ordinal);
        if(cycle||online||line.StartsWith("progress:",StringComparison.Ordinal)){
            var args=line.Split(':',4);
            if(args.Length!=4||args[1].Length!=64)return;
            scope=args[1];resume=args[2]=="yes";line=args[3];
        }
        // Only the parent sends a probe or pin. No probe produces a completed report.
        bool automatic=!cycle&&!resume&&line.StartsWith("automatic:",StringComparison.Ordinal);
        if(automatic)line=line[10..];
        bool paired=line.StartsWith("paired:",StringComparison.Ordinal);
        bool preflight=paired||line.StartsWith("preflight:",StringComparison.Ordinal);
        bool probe=preflight||line.StartsWith("probe:",StringComparison.Ordinal);
        string? pin=null;
        if(probe||line.StartsWith("pinned:",StringComparison.Ordinal)){
            var parts=line.Split(':',3);
            if(parts.Length!=3||(!probe&&parts[1].Length!=64))return;
            pin=parts[1].Length==0?null:parts[1];
            line=parts[2];
        }
        if(JsonSerializer.Deserialize<Plan>(line,Wire.Opt) is not { } plan||!plan.Valid()||((probe||pin!=null)&&plan.Kind is not ("gpu" or "ssd" or "hdd"))) return;
        if(plan.LocalTask!=null&&(automatic||scope!=null||resume||probe||cycle||online||pin!=null||preflight))return;
        if(plan.LocalGpu!=null&&(!automatic||scope!=null||resume||probe||cycle||online))return;
        if(plan.DxOnly)return; // Only the in-process dual runner creates fixed windows.
        if(manual!=null&&(plan.Kind!="mb"||plan.Scenario||plan.LocalTask is not (null or "ports"))||
           plan.LocalTask=="ports"&&manual?.Ports.Count is not >0)return;
        if(plan.Flow99&&(!automatic||scope!=null||online||cycle||resume))return;
        if(automatic&&(probe||pin!=null&&plan.LocalGpu==null||plan.Kind!="gpu"||plan.Scenario||plan.DxProbe||plan.Combined))return;
        if(preflight&&(plan.Kind!="gpu"||(paired||pin!=null)&&pin?.Length!=64||!Laptop.ValidProbe(plan,paired)))return;
        if(groupTicket!=null&&(!plan.Isolated||plan.Kind is not ("cpu" or "ram" or "gpu")||
            plan.Kind=="gpu"&&pin==null||manual!=null))return;
        using Mutex single=new(false,@"Local\ByteBridge.Tester.Stress.v2");
        // An idle window holds this mutex only for one sensor read. Wait
        // for its release without permitting overlapping hardware tests.
        try {
            if(groupTicket!=null){
                if(!ProRunGuard.Join(groupTicket))throw new Stop("Не подтверждён локальный сеанс.");
            }else if(!single.WaitOne(2500))throw new Stop("Другая проверка уже идёт.");
        }
        catch(AbandonedMutexException) { }
        catch(Stop e) {Send(new{type="problem",reason=e.Message});return;}
        bool protection=false;
        var report=new Report(plan);
        try {
            using var awake=plan.Kind=="gpu"&&!probe?new GpuAwake():null;
            awake?.Record(report);
            var w=new Worker(report){coordinated=coordinated,slot=scope,restoring=resume,online=online,pairedProbe=paired};
            if(plan.Kind!="mb") w.Power();
            w.Phase("detect");
            switch(plan.Kind) {
                case "gpu":w.Gpu(probe,pin,preflight,paired,automatic,cycle);if(probe)return;break;
                case "cpu":w.Cpu();break;
                case "ram":w.Ram();break;
                case "ssd":case "hdd":w.Disk(probe,pin);if(probe)return;break;
                case "mb":w.Board(manual);break;
            }
            if(string.IsNullOrWhiteSpace(report.Model))throw new Stop("Не удалось определить модель устройства.");
            SystemIncidents.Review(report);
            if(plan.Kind=="mb"){
                var v=report.Results;
                string reason=v.GetValueOrDefault("mbPortFailed")>0?"Вручную отмечена неисправность разъёма. Подробности в паспорте.":
                    v.GetValueOrDefault("mbPortCount")>0?"Опрос Windows завершён. Ручные отметки о разъёмах приведены отдельно.":
                    "Опрос Windows завершён. Работа физических разъёмов не проверена.";
                report.Finish(plan.Isolated?"diagnostic":"completed",reason);
            }
            else if(plan.LocalTask!=null)report.Finish("diagnostic","Самостоятельная проверка завершена. Результат относится к выбранному тесту.");
            else if(plan.LocalGpu!=null)report.Finish("diagnostic","Самостоятельная проверка завершена. Результат относится к выбранному тесту.");
            else if(plan.DxProbe) report.Finish("diagnostic","Три пары кадров совпали и прошли проверку правил. Длительная нагрузка и проверка видеопамяти не выполнялись. Оценка и паспорт не выдаются.");
            else if(report.Results.GetValueOrDefault("dxFlow99")==1)
                report.Finish("diagnostic","Локальная проверка 3D завершена. Отчёт без оценки и паспорта.");
            else report.Finish("completed","В выполненных тестах ошибок не обнаружено.");
        } catch(MissingCpuTemperature e) when(preflight){
            Send(new{type="cpuUnavailable",reason=e.Message,sensor=e.Sensor,pawn=new Worker(report).PawnStatus(),firmware=BoardSensors.FirmwareTemperatures()});return;
        } catch(Stop e) {protection=e.Protection;report.Finish(e.Fault?"fault":"incomplete",e.Message,e.Protection);}
        catch(DllNotFoundException) {report.Finish("incomplete","Нет необходимой библиотеки драйвера. Для GPU требуется OpenCL.");}
        catch(UnauthorizedAccessException) {report.Finish("incomplete","Windows ограничила доступ. Недоступные проверки пропущены.");}
        catch(Exception e) {report.Finish("incomplete","Проверка прервана · "+e.GetType().Name+" · "+e.HResult.ToString("X8"));}
        if(probe){Send(new{type="problem",reason=report.Reason});return;}
        if(scope!=null&&(!resume||report.Resume!=null)&&((!cycle&&!online&&report.State=="completed")||report.Severity is "critical" or "review"||!TestProgress.Safe(report)))
            ProgressStore.Clear(scope);
        if(groupTicket!=null)Send(new{type="done",report,protection});
        else Send(new{type="done",report});
    }
    static (long,long) Available() {
        var m=SystemMemory.Read();
        return (m.AvailableMiB,m.CommitMiB);
    }
    bool pairedProbe;
    void Power()=>Power(r);
    void Power(Report current) {
        GpuWarnings.ObservePower(current,System.Windows.Forms.SystemInformation.PowerStatus.PowerLineStatus==PowerLineStatus.Online,pairedProbe);
        RevokeFaultyGpuCheckpoint(current);
    }
    const string Cim=@"root\cimv2", Storage=@"root\Microsoft\Windows\Storage";
    internal class Row:Dictionary<string,string> {
        public string Get(string name)=>this.GetValueOrDefault(name,"");
        public long Num(string name)=>long.TryParse(Get(name),out long n)?n:0;
    }
    static List<Row> Rows(string query,string scope=Cim) {
        using var search=new ManagementObjectSearcher(scope,query);
        search.Options.Timeout=TimeSpan.FromSeconds(6);
        using var items=search.Get();
        var result=new List<Row>();
        foreach(ManagementObject obj in items) using(obj) {
            var row=new Row();
            foreach(PropertyData p in obj.Properties) if(p.Value is not null) row[p.Name]=p.Value is ushort[] types&&p.Name=="ChassisTypes"?string.Join(",",types):p.Value.ToString()?.Trim()??"";
            result.Add(row);
        }
        return result;
    }
    static List<Row> Optional(string q,string scope=Cim) {
        try {return Rows(q,scope);} catch {return [];}
    }
    static Row First(string q)=>Rows(q).FirstOrDefault()??throw new Stop("Windows не вернула сведения об устройстве.");
    static double? Peak(IEnumerable<ISensor> items,SensorType type,string name) {
        var set=items.Where(x=>x.SensorType==type&&x.Name.Contains(name,StringComparison.OrdinalIgnoreCase)&&x.Value is float v&&float.IsFinite(v));
        return set.Select(x=>(double?)x.Value).Max();
    }
    internal static void WarmSensors(Computer c) {
        for(int i=0;i<5;i++) {
            foreach(var h in c.Hardware) {
                if(h.HardwareType==HardwareType.Cpu)
                    foreach(var sensor in h.Sensors)
                        if(sensor.SensorType==SensorType.Temperature && sensor.ValuesTimeWindow==TimeSpan.Zero)
                            sensor.ValuesTimeWindow=TimeSpan.FromSeconds(30);
                h.Update();
            }
            Thread.Sleep(120);
        }
    }
    bool? PawnStatus() {
        try {
            var installed=LibreHardwareMonitor.PawnIo.PawnIo.IsInstalled;
            r.Field("PawnIO",installed ? LibreHardwareMonitor.PawnIo.PawnIo.Version.ToString() : "Установка не обнаружена");
            return installed;
        } catch { r.Miss("Версия PawnIO");return null; }
    }
    void Cpu() {
        var rows=Rows("SELECT Name,Manufacturer,NumberOfCores,NumberOfLogicalProcessors,MaxClockSpeed,L2CacheSize,L3CacheSize,SocketDesignation FROM Win32_Processor");
        if(rows.Count!=1) throw new Stop("Для нагрузочного теста требуется один установленный процессор.");
        var cpu=rows.Single();
        r.Model=cpu.Get("Name");r.Vendor=cpu.Get("Manufacturer");
        r.Field("Ядра",cpu.Get("NumberOfCores"));r.Field("Потоки",cpu.Get("NumberOfLogicalProcessors"));
        r.Field("Сокет",cpu.Get("SocketDesignation"));r.Field("Частота WMI, МГц",cpu.Get("MaxClockSpeed"));
        if(cpu.Num("L2CacheSize")>0) r.Field("Кэш L2, КиБ",cpu.Get("L2CacheSize"));
        if(cpu.Num("L3CacheSize")>0) r.Field("Кэш L3, КиБ",cpu.Get("L3CacheSize"));
        r.Miss("Уникальный номер экземпляра CPU");
        bool? pawn=PawnStatus();
        Identify();
        var c=new Computer{IsCpuEnabled=true};
        try {
            c.Open();WarmSensors(c);
            using var processor=new ProcessorMonitor(r,c);
            if(processor.Read().Temp is null){
                var access=SensorAccess.Check(pawn);
                r.Field("Доступ к PawnIO",access);
                string help=processor.SensorState=="legacyAmd"?LegacyAmdReference.Help():access switch{
                    "denied"=>"Windows не разрешила чтение PawnIO. Подключите службу ByteBridge Hardware на вкладке CPU или откройте тестер с правами администратора.",
                    "missing"=>"Установите драйвер PawnIO через проверку датчиков ноутбука.",
                    "inactive"=>"Драйвер PawnIO установлен, но не запущен. Перезагрузите компьютер и проверьте состояние драйвера.",
                    "restricted"=>"Windows ограничила доступ к PawnIO даже с правами администратора. Проверьте драйвер и политику доступа.",
                    "occupied"=>"Датчик занят другой программой мониторинга. Закройте её и повторите проверку.",
                    _=>"Проверьте поддержку датчика процессора и доступность драйвера PawnIO."
                };
                throw new Stop("Не видна температура CPU. Нагрузка заблокирована. "+help+" Не отключайте защиту Windows.");
            }
            bool margin=processor.HasMargin;
            if(!margin)r.Miss("Расстояние до TjMax");
            double cap=processor.StressLimit();
            Attach(Wire.Json(r.Facts));
            Engine().Cpu(processor.Read,cap,Available);
        } finally { c.Close(); }
    }
    void Ram() {
        var rows=Rows("SELECT Manufacturer,Capacity,PartNumber,ConfiguredClockSpeed,Speed,SerialNumber,SMBIOSMemoryType FROM Win32_PhysicalMemory");
        if(rows.Count==0) throw new Stop("В SMBIOS нет описания модулей памяти.");
        string total=(rows.Sum(v=>v.Num("Capacity"))/(double)(1L<<30)).ToString("0.##");
        r.Model=$"ОЗУ · {total} ГиБ";r.Vendor=string.Join(", ",rows.Select(v=>v.Get("Manufacturer")).Distinct());
        r.Field("Модулей",rows.Count);
        if(rows.All(v=>v.Num("Capacity")>0)) r.Field("ОЗУ, МиБ",rows.Sum(x=>x.Num("Capacity"))>>20);
        Phase("driver");
        var serials=rows.Select(x=>Wire.Id(x.Get("SerialNumber"))).ToArray();
        if(serials.All(x=>x!=null)&&serials.Distinct().Count()==rows.Count) r.UnitHash=Wire.Hash(string.Join("|",serials.Order()));
        for(int i=0;i<rows.Count;i++) {
            var v=rows[i];
            string gen=v.Num("SMBIOSMemoryType") switch {24=>"DDR3",26=>"DDR4",34=>"DDR5",_=>"тип не определён"};
            r.Field($"Модуль {i+1}",$"{v.Get("Manufacturer")} {v.Get("PartNumber")} · {gen} · {v.Num("Capacity")>>20} МиБ");
            r.Field($"Настроено {i+1}, MT/s",v.Num("ConfiguredClockSpeed")>0?v.Get("ConfiguredClockSpeed"):null);
            r.Field($"Паспортная скорость {i+1}, MT/s",v.Num("Speed")>0?v.Get("Speed"):null);
        }
        r.Miss("Вся физическая память и отдельная локализация сбоя по планкам");
        r.Miss("Активные тайминги контроллера");
        var arrays=Optional("SELECT Use,MemoryErrorCorrection FROM Win32_PhysicalMemoryArray");
        PawnStatus();
        Identify();
        var c=new Computer{IsCpuEnabled=true,IsMemoryEnabled=true};
        try {
            c.Open(); WarmSensors(c);
            var memory=c.Hardware.Where(h=>h.HardwareType==HardwareType.Memory).ToArray();
            var spd=memory.Where(h=>h.Sensors.Any(s=>s.SensorType==SensorType.Timing)).ToArray();
            using var processor=new ProcessorMonitor(r,c);
            var serviceSpd=processor.Spd();
            if(Math.Max(serviceSpd?.Length??0,spd.Length)!=rows.Count)r.Miss("SPD и тайминги всех модулей");
            if(serviceSpd!=null)for(int i=0;i<serviceSpd.Length;i++)
                foreach(var field in serviceSpd[i])r.Field($"SPD {i+1} · {field.Name}, нс",field.Value);
            for(int i=0;i<spd.Length;i++)
                foreach(var s in spd[i].Sensors.Where(x=>x.SensorType==SensorType.Timing&&x.Value>0))
                    r.Field($"SPD {i+1} · {s.Name.Split(' ')[0]}, нс",s.Value);
            var dimms=new ThermalWatch(r);
            Sample Read() {
                dimms.Begin();
                foreach(var d in memory)d.Update();
                var temperatures=memory.SelectMany(d=>d.Sensors).Where(s=>s.Name.StartsWith("DIMM #"))
                    .Select(s=>dimms.Lhm(s)).OfType<double>().ToArray();
                dimms.Complete();
                double? dimm=temperatures.Length>0?temperatures.Max():null;
                if(dimm.HasValue) {
                    r.Field("Термодатчики DIMM",temperatures.Length);
                    if(temperatures.Length<rows.Count)r.Miss("Термодатчики части модулей DIMM");
                }
                if(dimm>=65)throw new Stop("Температура модуля ОЗУ достигла 65 °C.");
                var sample=processor.Read();
                dimm=ThermalWatch.Maximum(dimm,sample.MemoryC);
                if(dimm>=65)throw new Stop("Температура модуля ОЗУ достигла 65 °C.");
                return sample with {MemoryC=dimm};
            }
            long priorFree=Available().Item1;
            var first=Read();
            if(first.MemoryC==null) r.Miss("Термодатчик DIMM");
            bool gentle=first.Temp==null;
            if(gentle&&r.Plan.Level!=0) throw new Stop("Не видна температура CPU. Нагрузка заблокирована.",protection:true);
            if(gentle) r.Miss("Температура CPU · щадящая выборка");
            Attach(Wire.Json(r.Facts));
            RamEcc.Describe(r,arrays.Select(a=>(a.Num("Use"),a.Num("MemoryErrorCorrection"))));
            // Temp is the CPU package/core channel. A real DIMM reading is
            // independently checked at 65 C, including when delivered by the service.
            double? cpuLimit=gentle?null:processor.StressLimit();
            try { Engine().Ram(Read,Available,gentle,priorFree,cpuLimit); }
            catch(Stop) {
                // Preserve the actual stop reason and any measured mismatch.
                SystemIncidents.Review(r,observeOnly:true);
                throw;
            }
        } finally { c.Close(); }
    }
    void Board(BoardPorts? manual) {
        BoardObservation? observation=null;
        double offset=0;
        var clock=new Stopwatch();
        var lastMessage=Stopwatch.StartNew();
        void Pulse(){
            if(clock.IsRunning&&observation!.Tick(offset+clock.Elapsed.TotalSeconds) is { } sample){
                Send(new{type="sample",sample,counters=r.Results,r.Passes});
                lastMessage.Restart();
            } else if(lastMessage.ElapsedMilliseconds>=900){
                Send(new{type="heartbeat",sec=r.Elapsed});
                lastMessage.Restart();
            }
        }
        // WMI enumeration and event log access can block. Keep the UI and
        // process watchdog informed, without treating progress as a reading.
        T Read<T>(Func<T> query,int timeout=12000){
            var timer=Stopwatch.StartNew();
            var job=Task.Run(query);
            while(!job.IsCompleted){
                Thread.Sleep(100);
                Pulse();
                if(timer.ElapsedMilliseconds>timeout)
                    throw new Stop("Windows не ответила вовремя. Полный опрос устройств не выполнен.");
            }
            return job.GetAwaiter().GetResult();
        }
        var inventory=Read(()=>new{
            board=First("SELECT Manufacturer,Product,Version,SerialNumber FROM Win32_BaseBoard"),
            bios=First("SELECT SMBIOSBIOSVersion FROM Win32_BIOS").Get("SMBIOSBIOSVersion"),
            cpu=First("SELECT Name FROM Win32_Processor").Get("Name"),
            slots=Optional("SELECT MemoryDevices FROM Win32_PhysicalMemoryArray WHERE Use=3").FirstOrDefault()?.Get("MemoryDevices"),
            modules=Rows("SELECT DeviceLocator FROM Win32_PhysicalMemory").Count
        },30000);
        var b=inventory.board;
        r.Model=b.Get("Product");r.Vendor=b.Get("Manufacturer");r.UnitHash=Wire.Id(b.Get("SerialNumber"));
        r.Field("Ревизия",b.Get("Version"));
        r.Field("BIOS",inventory.bios);
        r.Field("Установленный процессор",inventory.cpu);
        r.Field("Слоты RAM по SMBIOS",inventory.slots);
        r.Field("Установлено модулей",inventory.modules);
        if(r.UnitHash!=null)r.Field("Источник отпечатка","Серийный номер платы SMBIOS");
        else r.Miss("Серийный номер платы");
        Read(()=>{InspectBoard(r);return true;},20000);
        Identify();
        if(!r.Facts.ContainsKey("BIOS"))throw new Stop("Не удалось прочитать версию BIOS.");
        if(string.IsNullOrWhiteSpace(r.Model))throw new Stop("Не удалось определить модель платы.");
        Attach(Wire.Json(r.Facts));
        if(r.Plan.LocalTask is null or "ports"&&!r.Plan.Scenario)
            (manual??new BoardPorts(0,new())).Apply(r);
        offset=r.Elapsed;
        observation=r.Plan.Level==0&&r.Plan.LocalTask!="observe"?null:new BoardObservation(r);
        BoardSensorReport.Collect(r,()=>Read(HardwareBridge.Board));
        r.Miss("Матрица поддерживаемых процессоров и версий BIOS");
        r.Miss(r.Results.GetValueOrDefault("mbPortCount")>0?
            "Электрические параметры и работа неотмеченных разъёмов":"Физическая исправность каждого слота, разъёма и порта");
        r.Miss("Исправность блока питания и цепей питания платы");

        static bool Pci(Row row)=>row.Get("DeviceID").StartsWith(@"PCI\",StringComparison.OrdinalIgnoreCase);
        (string Name,Func<Row,bool> Includes)[] groups=[
            ("Устройства PCI / PCIe",Pci),
            ("Контроллеры SATA",x=>x.Get("PNPClass")=="HDC"||x.Get("Name").Contains("SATA",StringComparison.OrdinalIgnoreCase)),
            ("USB",x=>x.Get("PNPClass")=="USB"),
            ("Сеть",x=>x.Get("PNPClass")=="Net"&&Pci(x)),
            ("Аудио",x=>x.Get("PNPClass").Equals("MEDIA",StringComparison.OrdinalIgnoreCase))
        ];
        void Scan(bool initial){
            var rows=Read(()=>Rows("SELECT Name,PNPClass,DeviceID,ConfigManagerErrorCode FROM Win32_PnPEntity WHERE Present=True"));
            if(rows.Count==0||rows.Any(x=>!int.TryParse(x.Get("ConfigManagerErrorCode"),out _)))
                throw new Stop("Сведения о состоянии PnP неполные.");
            if(observation==null)r.Field("Опрошено устройств PnP",rows.Count);
            bool error=false;
            foreach(var group in groups){
                var list=rows.Where(group.Includes).ToArray();
                if(initial||observation?.Ended==true){
                    r.Field(group.Name+" · устройств",list.Length);
                    // Friendly names can contain user/device names. A listing
                    // needs only the public per-group counts.
                    if(r.Plan.LocalSensors||r.Plan.Scenario)
                        r.Field(group.Name,list.Length==0?null:string.Join(" • ",list.Select(x=>Inventory.Clean(x.Get("Name"))).Distinct()));
                }
                int n=list.Count(x=>x.Num("ConfigManagerErrorCode")!=0);
                if(n==0)continue;
                error=true;
                var key=group.Name+" · ошибки PnP";
                r.Results[key]=Math.Max(n,r.Results.GetValueOrDefault(key));
                r.Miss("Проверьте драйверы · "+group.Name);
            }
            var devices=rows.Select(x=>new BoardObservation.Device(x.Get("DeviceID"),
                (int)x.Num("ConfigManagerErrorCode"),groups.Any(g=>g.Includes(x)),x.Get("PNPClass")));
            if(observation!=null)observation.Scan(devices);
            else {
                BoardObservation.Inventory(r,devices);
                r.Results["boardPnpScans"]=1;
                if(r.Results["mbPnpAdvisories"]>0)r.Miss("Отдельной проверки требуют устройства Windows с кодом 24 или 28.");
                if(error||r.Results["mbPnpBlocking"]>0)
                    throw new Stop("У Windows есть замечания к устройствам PnP. Нужна ручная проверка.");
            }
        }
        Scan(true);
        if(observation==null)return;
        var start=r.Resume?.Started??DateTimeOffset.UtcNow;
        var first=observation.Tick(offset)!;
        Send(new{type="sample",sample=first,counters=r.Results,r.Passes});
        lastMessage.Restart();
        clock.Start();
        while(!observation.Ended){
            Thread.Sleep(200);
            Pulse();
            if(observation.Due)Scan(false);
            if(!observation.Due)r.Checkpoint?.Invoke(r.Elapsed,null);
        }
        clock.Stop();
        // Keep only counts. Do not copy event text, hardware IDs or paths.
        (int Whea,int Pnp)? Events(){
            try {
                static string Utc(DateTimeOffset t)=>t.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'",CultureInfo.InvariantCulture);
                var filter=$"*[System[TimeCreated[@SystemTime >= '{Utc(start)}' and @SystemTime <= '{Utc(DateTimeOffset.UtcNow)}'] and "+
                    "(Level=1 or Level=2 or Level=3) and (Provider[@Name='Microsoft-Windows-WHEA-Logger'] or Provider[@Name='Microsoft-Windows-Kernel-PnP'])]]";
                var query=new System.Diagnostics.Eventing.Reader.EventLogQuery("System",System.Diagnostics.Eventing.Reader.PathType.LogName,filter);
                using var reader=new System.Diagnostics.Eventing.Reader.EventLogReader(query);
                int whea=0,pnp=0;
                while(true){
                    using var ev=reader.ReadEvent();
                    if(ev==null)return (whea,pnp);
                    if(ev.ProviderName?.Equals("Microsoft-Windows-WHEA-Logger",StringComparison.OrdinalIgnoreCase)==true)whea++;
                    else if(ev.ProviderName?.Equals("Microsoft-Windows-Kernel-PnP",StringComparison.OrdinalIgnoreCase)==true)pnp++;
                }
            } catch(Exception){return null;}
        }
        observation.Complete(Read(Events,5000));
    }
}
