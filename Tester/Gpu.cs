using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.Hardware.Gpu;

namespace ByteBridge;
internal sealed partial class Worker {
    string? adapterKey;
    void Gpu(bool probe,string? pin,bool preflight,bool paired,bool automatic,bool cycle,Sample? priorPass=null,long switchAt=0) {
        if(r.GraphicsApi=="OpenGL"){
            // DXGI is used for adapter binding and telemetry only in this pass.
            r.Field("Версия тестера",typeof(Worker).Assembly.GetName().Version?.ToString(3));
            r.Results["dxWidth"]=r.Plan.Width;
            r.Results["dxHeight"]=r.Plan.Height;
        }
        if(!r.Plan.DxProbe)r.Results["dxMode"]=r.Plan.SelectedMode;
        var cards=OpenCl.Cards().Where(v=>v.Vendor is 0x10de or 0x1002 or 0x8086).ToArray();
        if(cards.Length==0) throw new Stop("Не найден GPU NVIDIA, AMD или Intel с OpenCL. Проверьте драйвер производителя.");
        var card=pin!=null?GpuSelection.Pinned(cards,pin):GpuSelection.Preferred(cards) ?? cards[Pick(cards.Select(v=>
            $"{v.Name} · {(GpuSelection.Integrated(v)?"встроенная графика":"GPU")} · {v.Bytes>>20} МиБ"+
            (v.Bus.HasValue?$" · PCI {v.Bus}":"")).ToArray())];
        adapterKey=GpuSelection.Key(card);
        if(probe)GpuSelection.Pinned(cards,GpuSelection.Key(card));
        bool nv=card.Vendor==0x10de;
        bool amd=card.Vendor==0x1002;
        r.Vendor=nv?"NVIDIA":amd?"AMD":"Intel"; r.Model=card.Name;
        r.Field("Источник модели","OpenCL");
        r.Field("OpenCL · драйвер",card.Driver);
        r.Field("PCI Vendor",card.Vendor.ToString("X4"));
        r.Field("Глобальная память OpenCL, МиБ",card.Bytes>>20);
        var address=OpenCl.Describe(card,r);
        var win=Optional("SELECT Name,PNPDeviceID,VideoMemoryType,DriverVersion,DriverDate FROM Win32_VideoController")
            .Where(x=>x.Get("PNPDeviceID").Contains($"VEN_{card.Vendor:X4}",StringComparison.OrdinalIgnoreCase)).ToArray();
        bool single=cards.Count(x=>x.Vendor==card.Vendor)==1 && win.Length==1;
        // LHM constructs its Intel GPU sensor group only with CPU discovery
        // enabled. This does not start a CPU workload.
        var comp=new Computer{IsGpuEnabled=true,IsCpuEnabled=preflight||card.Vendor==0x8086};
        using var ml=new Nvml(r);
        try {
            comp.Open();
            var sensors=comp.Hardware.OfType<GenericGpu>().Where(h=>h.HardwareType==(nv?HardwareType.GpuNvidia:amd?HardwareType.GpuAmd:HardwareType.GpuIntel)).ToArray();
            GenericGpu? gpu=single&&sensors.Length==1?sensors[0]:null;
            if(amd && card.Bus.HasValue) {
                var bound=sensors.Where(h=>h.GetType().GetProperty("BusNumber")?.GetValue(h) is int bus&&bus==card.Bus).ToArray();
                gpu=bound.Length==1?bound[0]:null;
            }
            if(nv) ml.Bind(card.Bus,address);
            WarmSensors(comp);
            string? pnp=single?win[0].Get("PNPDeviceID"):gpu?.DeviceId;
            if(single) {
                if(GraphicsInfo.PciDisagrees(pnp,ml.Pci)||GraphicsInfo.PciDisagrees(pnp,gpu?.DeviceId))
                    throw new Stop("Данные PCI видеокарты и датчиков не совпадают. Нагрузка запрещена.",protection:true);
                GraphicsInfo.Driver(r,win[0].Get("PNPDeviceID"),win[0].Get("DriverDate"),win[0].Get("DriverVersion"));
            }
            string? bios=null, memoryType=null;
            long? mib=(long?)Peak(gpu?.Sensors??[],SensorType.SmallData,"GPU Memory Total");
            if(ml.Ready) {
                pnp=ml.Pci??pnp;
                bios=ml.Bios;r.UnitHash=Wire.Id(ml.Uuid);
                if(r.UnitHash!=null) r.Field("Источник отпечатка","UUID GPU");
                if(ml.SerialHash!=null) {
                    r.Field("Серийный номер платы","Прочитан и скрыт");
                    if(r.UnitHash==null){r.UnitHash=ml.SerialHash;r.Field("Источник отпечатка","Номер платы");}
                }
                GraphicsInfo.BusWidth(r,ml.BusWidth);
                if(ml.MaxC.HasValue)r.Field("Порог драйвера NVML, °C",ml.MaxC);
                mib=ml.Memory??mib;
            }
            if(amd && gpu!=null && int.TryParse(gpu.Identifier.ToString().Split('/').Last(),out int idx)) {
                (memoryType,bios)=AmdInfo.Read(idx,card.Shared?null:r);
            }
            if(memoryType==null&&single) {
                memoryType=GraphicsInfo.MemoryClass(win[0].Num("VideoMemoryType"));
            }
            var pci=Regex.Match(pnp??"","VEN_[0-9A-F]{4}&DEV_[0-9A-F]{4}(&SUBSYS_[0-9A-F]{8})?",RegexOptions.IgnoreCase);
            if(pci.Success){
                r.Field("PCI ID",pci.Value);
                r.Field("Источник PCI ID",ml.Pci!=null?"NVML":single?"Windows WMI":"LibreHardwareMonitor");
            }
            if(!string.IsNullOrWhiteSpace(bios))r.Field("Источник VBIOS",nv?"NVML":"AMD ADL");
            if(!string.IsNullOrWhiteSpace(memoryType))r.Field("Источник типа памяти",memoryType.Contains("WMI")?"Windows WMI":"AMD ADL");
            r.Miss("Подлинность и история изменений VBIOS");
            r.Field("VBIOS",bios);
            r.Field("Тип видеопамяти",memoryType);
            if(string.IsNullOrEmpty(memoryType)||memoryType.Contains("WMI")) r.Miss("Точный стандарт GDDR / HBM");
            r.Miss("Вся физическая VRAM, включая память, занятую Windows");
            if(r.UnitHash==null) r.Miss("Уникальный идентификатор экземпляра");
            var system=Optional("SELECT PCSystemType FROM Win32_ComputerSystem");
            var chassis=Optional("SELECT ChassisTypes FROM Win32_SystemEnclosure")
                .SelectMany(row=>row.Get("ChassisTypes").Split(',')).Select(t=>int.TryParse(t,out int n)?n:0);
            var battery=System.Windows.Forms.SystemInformation.PowerStatus.BatteryChargeStatus;
            bool hasBattery=battery!=BatteryChargeStatus.Unknown&&!battery.HasFlag(BatteryChargeStatus.NoSystemBattery);
            var platform=GpuThermals.Detect(card.Name,system.Count==1?(int)system[0].Num("PCSystemType"):0,chassis,hasBattery);
            Identify();Phase("driver");
            Power();
            if(!card.Luid.HasValue && !card.Bus.HasValue &&
                (cards.Count(x=>x.Vendor==card.Vendor)>1||win.Length>1))
                throw new Stop("Нельзя однозначно связать выбранный GPU с Direct3D и датчиками. Нагрузка запрещена.");
            SystemMemory initial=default;
            // Color, depth, two staging pairs and two CPU evidence copies.
            long renderMiB=GpuStartMemory.RenderMiB(r.Plan.Width,r.Plan.Height);
            GpuStartMemory.Check(r,renderMiB,()=>{
                initial=SystemMemory.Read();
                return (initial.AvailableMiB,initial.CommitMiB);
            },(sec,ram,commit,required)=>Send(new{type="memoryWait",sec,ram,commit,required,
                limit=GpuStartMemory.WaitSeconds}),()=>Thread.Sleep(500),Power);
            if(r.Plan.Width>640){
                ml.UpdateMemory();
                if(ml.Free is long room && room<renderMiB+128)
                    throw new Stop(r.Plan.Width>Plan.DefaultRenderWidth?
                        "Недостаточно свободной видеопамяти. Уменьшите разрешение теста.":
                        "Недостаточно свободной видеопамяти. Закройте другие программы, использующие GPU.");
            }
            // Create the graphics context first, without drawing. Its LUID
            // also identifies the adapter for Windows temperature readings.
            using var dx=new DirectXStress(r,card.Vendor,card.Bus,pci.Success?pci.Value:null,card.Luid,telemetryOnly:r.GraphicsApi=="OpenGL"){Present=Preview,
                PreviewSize=initial.TotalMiB>4608&&initial.AvailableMiB>1536&&r.Plan.Width>640?640:320};
            if(!pci.Success){
                r.Field("PCI ID",dx.PciId);
                if(dx.PciId!=null)r.Field("Источник PCI ID","Windows DXGI");
            }
            bool shared=GpuSelection.Integrated(card)||(dx.DedicatedMiB==0&&ml.Memory is not >0);
            r.Results["gpuShared"]=shared?1:0;
            if(shared){
                r.Field("Источник объёма видеопамяти",card.Shared?"OpenCL · общая память":
                    dx.DedicatedMiB==0?"Windows DXGI":"По модели OpenCL · предположительно");
                r.Field("Память GPU",card.Shared?"Общая с ОЗУ по данным OpenCL":
                    dx.DedicatedMiB==0?"Нет выделенной видеопамяти по DXGI":"Встроенный GPU · проверка в общей памяти");
            } else {
                string source=ml.Memory>0?"NVML":"LibreHardwareMonitor";
                if(mib is null or <=0){
                    mib=dx.DedicatedMiB;
                    source="Windows DXGI";
                }
                if(mib is >0 and <=1048576){
                    r.Field("VRAM, МиБ",mib.Value);
                    r.Field("Источник объёма видеопамяти",source);
                    r.Results["vramTotalMiB"]=mib.Value;
                } else r.Miss("VRAM, МиБ");
            }
            bool saturation=(Slots.Flow99||r.Plan.Flow99)&&automatic&&!restoring&&!online&&!cycle&&
                r.Plan is {Level:1,Seconds:120 or 600,Scenario:false,Combined:false,DxProbe:false};
            var caps=DirectXStress.WindowsLimits(dx.Luid??card.Luid);
            var limits=new GpuThermals(r,platform,caps.Warning,caps.Maximum,ml.MaxC,ml.MemoryMaxC,localSaturation:saturation);
            if(saturation)limits.CoreReadings=new GpuCoreReadings(r);
            Identify();
            using var monitor=new GpuMonitor(r,gpu,ml,dx.Luid??card.Luid){
                CrossCheck=limits.CoreReadings,Limits=limits,
                Dedicated=!shared,Link=new GpuLink(r,ml,single?win[0].Get("PNPDeviceID"):null)
            };
            double? Free() {
                if(shared) return null;
                // DXGI reports the remaining process budget, not physical free
                // VRAM. Use the tighter limit from the available sources.
                double? driver=ml.Free??Peak(gpu?.Sensors??[],SensorType.SmallData,"GPU Memory Free");
                double? budget=dx.FreeMiB;
                return driver is double value&&budget is double room?Math.Min(value,room):driver??budget;
            }
            void CheckSpace() {
                if(Free() is <32) throw new Stop("Осталось мало доступной видеопамяти. Закройте графические приложения.");
            }
            Sample Read() {
                // Catch device loss during OpenCL and VRAM phases as well.
                dx.CheckDevice();
                return ReadSensors();
            }
            Sample ReadSensors(){
                var sample=monitor.Read();
                CheckSpace();
                return sample;
            }
            void DuringAllocation() {
                Power();
                var memory=SystemMemory.Read();
                GpuMemoryBudget.Observe(r,memory.AvailableMiB,memory.CommitMiB);
                CheckSpace();
            }
            GpuMemoryBudget.Allocation Estimate(SystemMemory now,double? room) =>
                GpuMemoryBudget.PlanAllocation(now.AvailableMiB,now.CommitMiB,room,
                    shared,mib,card.Bytes);
            if(probe){
                // Preview never draws. Only the explicit paired request can run the short probe.
                var cpuReport=new Report(Laptop.Plans(1,"ssd")[^3]);
                if(preflight){
                    var cpus=Rows("SELECT Manufacturer FROM Win32_Processor");
                    if(cpus.Count!=1)throw new Stop("Не удалось однозначно определить процессор.");
                    cpuReport.Vendor=cpus.Single().Get("Manufacturer");
                }
                using var processor=preflight?new ProcessorMonitor(cpuReport,comp):null;
                Sample? previousCpu=null,previousGpu=null;
                double peakCpu=0,peakGpu=0;
                string? pairIssue=null;
                void Observe(Sample sample,bool start){
                    if(processor==null)return;
                    var cpu=processor.Read();
                    if(cpu.Temp==null)throw new MissingCpuTemperature(sensor:processor.SensorState);
                    NotebookGuard.Check(cpu,sample,limits,paired,start,previousCpu,previousGpu,processor.HasMargin,processor.CoolingTarget);
                    if(!paired && start)pairIssue??=NotebookGuard.StartIssue(cpu,sample,limits,true,processor.HasMargin,processor.CoolingTarget);
                    peakCpu=Math.Max(peakCpu,cpu.Temp.Value);
                    peakGpu=Math.Max(peakGpu,sample.Temp!.Value);
                    previousCpu=cpu;previousGpu=sample;
                }
                var readings=new List<Sample>();
                for(int i=0;i<3;i++){
                    if(i>0)Thread.Sleep(500);
                    Power();
                    readings.Add(Read());
                    Observe(readings[^1],true);
                }
                // No GPU workloads during inventory. Check the chosen resolution
                // before a laptop spends hours testing the earlier components.
                // Re-evaluate the live budget on actual GPU start.
                GpuMemoryBudget.Allocation? memoryPlan=preflight&&!paired&&r.Plan.Width>640?
                    Estimate(SystemMemory.Read(),Free()):null;
                if(paired){
                    RenderControl.CheckStart(1,readings[^1],limits.Core,limits);
                    // At most 40 frame pairs, one CPU thread for <= 20 ms per 250 ms.
                    var time=System.Diagnostics.Stopwatch.StartNew();
                    int pulses=0;
                    for(uint scene=1;scene<=40&&time.ElapsedMilliseconds<10000;scene++){
                        long begin=time.ElapsedMilliseconds;
                        Power();DuringAllocation();Observe(Read(),false);
                        if(time.ElapsedMilliseconds-begin>500)throw new Stop("Задержка датчиков. Проба остановлена.");
                        if(time.ElapsedMilliseconds>=10000)break;
                        using var stop=new CancellationTokenSource();
                        using var active=new ManualResetEventSlim();
                        var pulse=Task.Run(()=>{
                            long cpuStart=time.ElapsedMilliseconds;
                            active.Set();
                            while(!stop.IsCancellationRequested&&time.ElapsedMilliseconds-cpuStart<20)
                                Thread.SpinWait(256);
                        });
                        try{
                            if(!active.Wait(100)||time.ElapsedMilliseconds>=10000)
                                throw new Stop("Совместная проба прервана по времени.");
                            dx.StepScene(scene);
                        }
                        finally{stop.Cancel();pulse.GetAwaiter().GetResult();}
                        Power();Observe(Read(),false);
                        if(time.ElapsedMilliseconds-begin>1000)throw new Stop("Слишком медленный отклик при совместной пробе.");
                        pulses++;
                        Thread.Sleep((int)Math.Max(0,250-(time.ElapsedMilliseconds-begin)));
                    }
                    if(pulses<10)throw new Stop("Недостаточно кадров для совместной пробы.");
                }
                Send(new{type="gpuModes",memoryPlan,cpuSource=processor?.Source,pairIssue,
                    cpuStop=NotebookGuard.PairCpu(processor?.CoolingTarget,processor?.HasMargin==true),
                    gpuStop=NotebookGuard.PairGpu(limits),peakCpu,peakGpu,key=GpuSelection.Key(card),name=card.Name,
                    blocks=RenderControl.ModeBlocks(readings,limits.Core,limits)});
                return;
            }
            // The release worker passes a prior reading only for the same
            // pinned adapter and a verified, finished DX11 session.
            var handoff=priorPass!=null&&pin!=null&&r.GraphicsApi=="OpenGL"&&r.Plan.FlowTenMinutes&&r.Plan.SingleApi==null
                ?new GpuHandoff(limits,priorPass):null;
            if(r.GraphicsApi=="OpenGL"&&r.Plan.SingleApi==null&&handoff==null)
                throw new Stop("Не удалось подтвердить переход с DirectX 11.",protection:true);
            var samples=new List<Sample>();
            if(handoff!=null){
                var clock=System.Diagnostics.Stopwatch.StartNew();
                double? waitStart=null;
                r.Results["handoffWaitSec"]=0;
                while(samples.Count<3){
                    DuringAllocation();
                    var s=Read();
                    bool ready=handoff.Ready(s);
                    double elapsed=clock.Elapsed.TotalSeconds;
                    r.Results["handoffLastC"]=s.Temp!.Value;
                    if(!ready){
                        samples.Clear();
                        waitStart??=elapsed;
                        Send(new{type="handoffWait",s.Temp,s.Load,sec=elapsed,reason=handoff.WaitingFor});
                    }else samples.Add(s);
                    if(waitStart!=null)r.Results["handoffWaitSec"]=Math.Round(elapsed-waitStart.Value,3);
                    if(elapsed>=GpuHandoff.Timeout)
                        throw new Stop("Нет безопасных условий для перехода к OpenGL. Проверьте охлаждение и закройте другие нагрузки.",protection:true);
                    if(samples.Count<3)Thread.Sleep(ready?100:250);
                }
            }else{
                var first=Read();
                limits.Check(first,true);
                samples.Add(first);
                if(automatic)for(int i=0;i<2;i++){
                    Thread.Sleep(500);
                    Power();
                    samples.Add(Read());
                }
            }
            var idle=samples[0];
            if(automatic){
                int mode=RenderControl.Automatic(samples,limits);
                r.SelectGpuLoad(mode);
                if(mode<3)r.Field("Автоматическая нагрузка",mode==1?
                    "Загрузка GPU доступна не на всех замерах. Ограничиваем нагрузку.":
                    "Для полной нагрузки недостаточно данных о нагреве или температурного запаса.");
                if(saturation){
                    int target=GpuLoadEvidence.SaturationTarget(r.Plan);
                    if(shared||mode<2||samples.Any(s=>s.Mhz is not (>0 and <=30000)))
                        throw new Stop($"Для проверки {target}–100% нужны выделенная видеокарта, частота, температура и загрузка GPU.",protection:true);
                    r.Results["dxFlow99"]=1;
                    if(target==95)r.Results["dxTargetMin"]=target;
                    r.Results["gpuEmergencyC"]=GpuThermals.EmergencyC;
                    if(r.Plan.FixedFlow){
                        r.Results["dxFullQueue"]=1;
                        r.Field("Автоматическая нагрузка", $"Плавный старт за 3 с · после прогрева {r.Plan.Seconds} с полной подачи. Загрузка измеряется датчиком.");
                        r.Field("Пауза охлаждения GPU","На этапе измерения достижение границы охлаждения завершает эксперимент. Порог указан в dxRestC.");
                    }else r.Field("Автоматическая нагрузка", $"Локальная диагностика · цель {target}–100% на {r.Plan.Seconds} с. При нагреве или ограничениях драйвера нагрузка снижается.");
                    r.Field("Термозащита GPU",r.Plan.FixedFlow?
                        $"Остановка на границе охлаждения до 90 °C с учётом датчиков и ограничений устройства. Аварийный предел ядра {limits.Core} °C.":
                        $"{r.Facts["Термозащита GPU"]} · остановка при {limits.Core} °C, аварийная отсечка {GpuThermals.EmergencyC} °C");
                }
                Send(new{type="gpuSelected",mode,flow99=saturation});
            }
            if(!r.Plan.DxProbe)RenderControl.CheckStart(r.Plan.SelectedMode,idle,limits.Core,limits);
            if(r.Plan.DxOnly&&saturation){
                r.Field("Режим",$"ByteBridge Tester Beta · {r.GraphicsApi} · {r.Plan.Seconds} с · без проверки VRAM и вычислений");
                r.Results["dxOnly"]=1;
                var frames=new Report(r.Plan){GraphicsApi=r.GraphicsApi};
                using var live=r.Plan.FixedFlow?new GpuLiveFeed(r,(sample,counters,passes)=>
                    Send(new{type="sample",sample,counters,passes})):null;
                if(r.GraphicsApi=="OpenGL"){
                    using var gl=new GlContext(card,r);
                    var engine=new GlFlight(frames,gl.Get,Preview,dx.PreviewSize);
                    var glSample=Read();
                    RenderControl.CheckStart(r.Plan.SelectedMode,glSample,limits.Core,limits);
                    if(handoff!=null){
                        if(!handoff.Ready(glSample))
                            throw new Stop("Небезопасный переход к OpenGL. Нагрузка снята.",protection:true);
                        r.Results["handoffSec"]=Math.Round(System.Diagnostics.Stopwatch.GetElapsedTime(switchAt).TotalSeconds,3);
                        r.Results["handoffStartC"]=glSample.Temp!.Value;
                    }
                    // This pass never opens the DirectX stream. Request the
                    // same timer precision for short waits, even in GL-only runs.
                    bool fineTimer=OperatingSystem.IsWindows()&&DirectXStress.timeBeginPeriod(1)==0;
                    try{
                        r.Results["glOneMsTimer"]=fineTimer?1:0;
                        Engine(limits,live).Sustained(frames,Read,engine.Pump,engine.Warmup);
                    }finally{
                        if(fineTimer)DirectXStress.timeEndPeriod(1);
                    }
                }else if(r.Plan.FixedFlow){
                    dx.UseRenderReport(frames);
                    Engine(limits,live).Sustained(frames,ReadSensors,dx.Pump,dx.Warmup,
                        temp=>Send(new{type="postCheck",temp}));
                }else Engine(limits).DirectXOnly(Read,dx.Pump,dx.Warmup);
                // No late DX preview may cross nextApi. The parent still
                // supervises the pipe while the final encoder finishes.
                if(r.Plan.FixedFlow)FinishPreview();
                else encoding?.Wait(500);
                return;
            }
            if(r.Plan.DxProbe){
                r.Field("Direct3D · совместимость","Три пары кадров без длительного теста. Сцены 1, 997, 1991.");
                var clock=System.Diagnostics.Stopwatch.StartNew();
                try{
                    foreach(uint scene in new uint[]{1,997,1991}){
                        DuringAllocation();
                        limits.Check(Read(),true);
                        dx.StepScene(scene);
                        Power();
                        var sample=Read() with{Sec=clock.Elapsed.TotalSeconds,Phase="render"};
                        r.Samples.Add(sample);
                        limits.Check(sample);
                    }
                }finally{r.Elapsed=clock.Elapsed.TotalSeconds;}
                return;
            }
            Attach(Wire.Json(new{card.Name,card.Vendor,card.Driver,card.Bus,card.Bytes,pnp,bios}));
            // Server attachment can wait on a network round trip. Always take
            // the allocation snapshot afterwards. Release temporary inventory
            // data before retrying a tight estimate, not during the timed run.
            var current=SystemMemory.Read();
            var free=Free();
            var budget=Estimate(current,free);
            if(budget.Size<budget.Required||budget.Probe){
                GC.Collect(GC.MaxGeneration,GCCollectionMode.Forced,true,true);
                Power();
                limits.Check(Read(),true);
                current=SystemMemory.Read();
                free=Free();
                budget=Estimate(current,free);
            }
            if(budget.Required>0)r.Results["vramRequiredMiB"]=budget.Required;
            if(budget.Required>GpuMemoryBudget.MaxMiB)
                r.Miss("Для оценки нужно больше 16 ГиБ тестового буфера. Доступна частичная проверка.");
            else if(!shared&&budget.Required==0)
                r.Miss("Доля проверенной видеопамяти неизвестна. Доступна частичная проверка.");
            r.Results["ramAfterDxMiB"]=current.AvailableMiB;
            r.Results["commitAfterDxMiB"]=current.CommitMiB;
            if(free.HasValue)r.Results["videoBudgetMiB"]=Math.Round(free.Value,1);
            if(r.Resume!=null&&(
               r.Resume.Values.TryGetValue("gpuShared",out double wasShared)&&wasShared!=(shared?1:0)||
               r.Resume.Values.TryGetValue("vramTotalMiB",out double before)&&before!=mib))
                throw new Stop("Параметры задания не совпали. Изменились сведения о памяти GPU. Начните новый тест.");
            int? prior=r.Resume==null?null:checked((int)r.Resume.Values["vramBufferMiB"]);
            if(prior!=null||!r.Plan.Combined&&!r.Plan.Scenario)budget.CheckFit(prior);
            int requested=prior??budget.Size;
            r.Results["vramPlannedMiB"]=requested;
            // A restored buffer keeps its size and still must fit safely today.
            bool measure=budget.Probe&&requested>GpuMemoryBudget.StressBudget(
                current.AvailableMiB,current.CommitMiB,free,shared).Size;
            var poll=System.Diagnostics.Stopwatch.StartNew();
            Sample? previous=null;
            void ObservePage(int touched) {
                r.Results["vramProbeMiB"]=touched;
                Power();
                if(previous!=null&&poll.ElapsedMilliseconds>=1500)
                    throw new Stop("Нет свежей температуры при выделении видеопамяти.",protection:true);
                if(previous==null||poll.ElapsedMilliseconds>=250||touched==requested){
                    var reading=Read();
                    limits.Check(reading,true);
                    if(previous!=null)limits.CheckRise(previous,reading);
                    if(poll.ElapsedMilliseconds>=1500&&previous!=null)
                        throw new Stop("Нет свежей температуры при выделении видеопамяти.",protection:true);
                    previous=reading;
                    poll.Restart();
                }
                var space=SystemMemory.Read();
                GpuMemoryBudget.Observe(r,space.AvailableMiB,space.CommitMiB);
                GpuMemoryBudget.CheckProbe(touched,requested,space.AvailableMiB,space.CommitMiB,Free());
            }
            using var workload=new OpenCl(card with {Shared=shared},requested,DuringAllocation,measure?ObservePage:null);
            var allocated=SystemMemory.Read();
            r.Results["ramAfterClMiB"]=allocated.AvailableMiB;
            r.Results["commitAfterClMiB"]=allocated.CommitMiB;
            GpuMemoryBudget.Observe(r,allocated.AvailableMiB,allocated.CommitMiB);
            r.Results["vramLimit"]=workload.MiB<budget.Size?6:budget.Reason;
            WarmSensors(comp);
            bool allowPulses=(automatic||cycle&&!restoring||restoring&&r.Results.ContainsKey("dxPulseCount")) &&
                !shared && r.Plan.SelectedMode==2 && (idle.Hotspot==null||idle.MemoryC==null);
            if(allowPulses&&!saturation){
                r.Results.TryAdd("dxPulseCount",0);
                r.Field("Автоматическая нагрузка","Нет части термодатчиков. При стабильном нагреве возможны короткие пробы до 100%. Фактическая загрузка указана отдельно.");
            }
            Engine(limits).Gpu(workload,Read,limits.Core,dx.Step,n=>dx.ExtraDraws=n,
                enabled=>dx.Pipeline=enabled,dx.Drain,dx.Benchmark,dx.Pump,dx.Warmup);
        } finally {comp.Close();}
    }
}
internal static class AmdInfo {
    [DllImport("atiadlxx.dll"),DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern int ADL_Adapter_MemoryInfo_Get(int index,[Out] byte[] data);
    [DllImport("atiadlxx.dll"),DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern int ADL_Adapter_VideoBiosInfo_Get(int index,[Out] byte[] data);
    public static (string?,string?) Read(int idx,Report? report=null) {
        byte[] buffer=new byte[1024];
        string? ram=null,bios=null;
        string ReadText(int offset)=>Encoding.ASCII.GetString(buffer,offset,256).Split('\0')[0].Trim();
        try {
            if(ADL_Adapter_MemoryInfo_Get(idx,buffer)==0) {
                ram=ReadText(8);
                if(report!=null)GraphicsInfo.AmdMemory(report,buffer);
                Array.Clear(buffer);
            }
            if(ADL_Adapter_VideoBiosInfo_Get(idx,buffer)==0) bios=ReadText(256);
        } catch(Exception e) when(e is DllNotFoundException or EntryPointNotFoundException) {}
        return (ram,bios);
    }
}
