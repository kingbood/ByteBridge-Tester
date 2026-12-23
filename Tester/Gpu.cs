using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.Hardware.Gpu;

namespace ByteBridge;
internal sealed partial class Worker {
    void Gpu(bool probe,string? pin,bool preflight,bool paired,bool automatic,bool cycle) {
        if(!r.Plan.DxProbe)r.Results["dxMode"]=r.Plan.SelectedMode;
        var choices=GpuHardware.Discover();
        if(choices.Length==0)throw new Stop("Windows не обнаружила физический GPU. Проверьте драйвер производителя.");
        var targetKey=GpuSelection.Requested(pin,Environment.GetEnvironmentVariable(GpuSelection.EnvironmentKey));
        var binding=targetKey!=null?GpuSelection.Select(choices,targetKey):choices.Length==1?choices[0]:
            choices[Pick(choices.Select(x=>$"{x.Adapter.Name} · {(x.Integrated?"встроенная графика":"GPU")} · "+
                (x.Adapter.Bdf!=null?$"PCI {x.Adapter.Bdf}":$"LUID {x.Adapter.Luid:X16}")).ToArray())];
        var card=binding.Resolve(r.Plan.LocalGpu,r.Plan.DxProbe);
        var physical=choices.Select(x=>x.Adapter).ToArray();
        var selected=binding.Adapter;
        bool nv=card.Vendor==0x10de;
        bool amd=card.Vendor==0x1002;
        r.Vendor=nv?"NVIDIA":amd?"AMD":"Intel"; r.Model=card.Name;
        r.Field("Источник модели",card.Id!=0?"OpenCL":"Windows DXGI");
        if(card.Id!=0)r.Field("OpenCL · драйвер",card.Driver);
        r.Field("PCI Vendor",card.Vendor.ToString("X4"));
        if(card.Id!=0)r.Field("Глобальная память OpenCL, МиБ",card.Bytes>>20);
        var address=card.Id!=0?OpenCl.Describe(card,r):null;
        if(card.Address!=null&&address!=card.Address)
            throw new Stop("Изменился адрес PCI выбранного устройства OpenCL.",protection:true);
        var win=Optional("SELECT Name,PNPDeviceID,VideoMemoryType,DriverVersion,DriverDate FROM Win32_VideoController")
            .Where(x=>GpuHardware.Matches(selected,physical,x.Get("PNPDeviceID"))).ToArray();
        bool single=win.Length==1;
        // LHM constructs its Intel GPU sensor group only with CPU discovery
        // enabled. This does not start a CPU workload.
        var comp=new Computer{IsGpuEnabled=true,IsCpuEnabled=preflight||card.Vendor==0x8086};
        using var ml=new Nvml(r);
        try {
            comp.Open();
            GenericGpu? gpu=GpuHardware.Sensor(comp,selected,physical);
            GpuHardware.BindNvml(ml,selected,physical,address);
            WarmSensors(comp);
            // Display-only CPU readings run in the companion, never on a thermal polling thread.
            using var self=r.Plan.LocalGpu!=null?System.Diagnostics.Process.GetCurrentProcess():null;
            long nextHeader=0;
            long cpuStart=0,timedStart=0;
            double timedCpu=0;
            double cpuSeconds=0;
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
            // Wait only before the run. Never extend a measured phase or skip the
            // live RAM/commit and GPU page checks after creating the device.
            long renderMiB=r.Plan.Width>640?((long)r.Plan.Width*r.Plan.Height*32+1048575)/1048576:0;
            bool measured=!probe&&!r.Plan.Combined&&!r.Plan.Scenario&&!r.Plan.DxProbe&&!r.Plan.Flow99&&
                (r.Plan.LocalGpu is null or "vram" or "dx" or "gl" or "dx12" or "auto")&&!GpuSelection.Integrated(card)&&mib>0;
            var need=GpuMemoryBudget.StartRequirements(renderMiB,measured);
            var initial=SystemMemory.Read();
            if(initial.AvailableMiB>0&&initial.CommitMiB>0&&
               (initial.AvailableMiB<need.Ram||initial.CommitMiB<need.Commit)){
                GC.Collect(GC.MaxGeneration,GCCollectionMode.Forced,true,true);
                for(int attempt=0;attempt<12;attempt++){
                    Power();
                    Send(new{type="memoryWait",ram=initial.AvailableMiB,commit=initial.CommitMiB,
                        ramNeeded=need.Ram,commitNeeded=need.Commit,seconds=12-attempt});
                    Thread.Sleep(1000);
                    initial=SystemMemory.Read();
                    if(initial.AvailableMiB>=need.Ram&&initial.CommitMiB>=need.Commit)break;
                }
                Send(new{type="memoryWait",seconds=0});
            }
            r.Results["availableRamMiB"]=initial.AvailableMiB;
            r.Results["availableCommitMiB"]=initial.CommitMiB;
            GpuMemoryBudget.CheckStart(initial.AvailableMiB,initial.CommitMiB,renderMiB,measured);
            if(r.Plan.Width>640){
                if(ml.Free is long room && room<renderMiB+128)
                    throw new Stop(r.Plan.Width>Plan.DefaultRenderWidth?
                        "Недостаточно свободной видеопамяти. Уменьшите разрешение DirectX.":
                        "Недостаточно свободной видеопамяти. Закройте другие программы, использующие GPU.");
            }
            // Create the graphics context first, without drawing. Its LUID
            // also identifies the adapter for Windows temperature readings.
            using var dx=new DirectXStress(r,card.Vendor,selected.Bus,selected.Pci,card.Luid,
                telemetryOnly:r.Plan.LocalGpu is "vram" or "compute" or "gl" or "dx12" or "rt" or "vulkan"){Present=Preview,
                PreviewSize=initial.TotalMiB>4608&&initial.AvailableMiB>1536&&r.Plan.Width>640?640:320};
            GpuSelection.Confirm(selected.Luid,dx.Luid,"DXGI");
            if(r.Plan.LocalGpu!=null||r.Plan.Scenario){
                r.Field("GPU · LUID DXGI",dx.Luid?.ToString("X16"));
                r.Field("GPU · адрес PCI",address?.ToString()??selected.Bdf);
                r.Results["gpuDedicatedMiB"]=selected.DedicatedMiB;
                r.Results["gpuSharedSystemMiB"]=selected.SharedMiB;
                if(dx.FreeMiB is double roomMiB)r.Results["gpuProcessBudgetFreeMiB"]=roomMiB;
            }
            if(!pci.Success){
                r.Field("PCI ID",dx.PciId);
                if(dx.PciId!=null)r.Field("Источник PCI ID","Windows DXGI");
            }
            bool shared=GpuSelection.Integrated(card)||(dx.DedicatedMiB==0&&ml.Memory is not >0);
            if(shared&&measured)GpuMemoryBudget.CheckStart(initial.AvailableMiB,initial.CommitMiB,renderMiB,false);
            r.Results["gpuShared"]=shared?1:0;
            if(r.Plan.LocalGpu!=null||r.Plan.Scenario)r.Field("GPU · тип памяти",shared?"Общая с ОЗУ":"Выделенная");
            if(shared){
                r.Field("Источник объёма видеопамяти",card.Shared?"OpenCL · общая память":
                    card.WindowsIntegrated?"Windows WDDM":dx.DedicatedMiB==0?"Windows DXGI":"По модели OpenCL · предположительно");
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
                r.Plan is {Level:1,Seconds:1200,Scenario:false,Combined:false,DxProbe:false};
            var caps=DirectXStress.WindowsLimits(dx.Luid??card.Luid);
            var limits=new GpuThermals(r,platform,caps.Warning,caps.Maximum,ml.MaxC,ml.MemoryMaxC,localSaturation:false,direct:!probe&&!r.Plan.DxProbe&&r.Plan.LocalGpu==null);
            if(saturation)limits.CoreReadings=new GpuCoreReadings(r);
            Identify();
            using var monitor=new GpuMonitor(r,gpu,ml,dx.Luid??card.Luid){
                CrossCheck=limits.CoreReadings,Limits=limits,
                Dedicated=!shared,Link=new GpuLink(r,ml,single?win[0].Get("PNPDeviceID"):null)
            };
            double? Free(double? current=null) {
                if(shared) return null;
                // DXGI reports the remaining process budget, not physical free
                // VRAM. Use the tighter limit from the available sources.
                double? driver=current??ml.Free??Peak(gpu?.Sensors??[],SensorType.SmallData,"GPU Memory Free");
                double? budget=dx.FreeMiB;
                return driver is double value&&budget is double room?Math.Min(value,room):driver??budget;
            }
            void CheckSpace(double? current) {
                if(Free(current) is <32) throw new Stop("Осталось мало доступной видеопамяти. Закройте графические приложения.");
            }
            Sample Read() {
                // Catch device loss during OpenCL and VRAM phases as well.
                dx.CheckDevice();
                if(self!=null&&Environment.TickCount64>=nextHeader){
                    nextHeader=Environment.TickCount64+750;
                    long now=System.Diagnostics.Stopwatch.GetTimestamp();
                    double elapsed=System.Diagnostics.Stopwatch.GetElapsedTime(cpuStart,now).TotalSeconds;
                    if(cpuStart==0||elapsed>=.5){
                        double used=self.TotalProcessorTime.TotalSeconds;
                        if(r.Samples.Count>0){
                            if(timedStart==0){
                                timedStart=now;timedCpu=used;
                            }else{
                                double duration=System.Diagnostics.Stopwatch.GetElapsedTime(timedStart,now).TotalSeconds;
                                r.Results["workerCpuMeanPct"]=Math.Round(Math.Clamp(100*(used-timedCpu)/duration/Environment.ProcessorCount,0,100),1);
                            }
                        }
                        if(cpuStart!=0){
                            double load=Math.Clamp(100*(used-cpuSeconds)/elapsed/Environment.ProcessorCount,0,100);
                            r.Results["workerCpuPct"]=Math.Round(load,1);
                            r.Results["workerCpuPeakPct"]=Math.Max(r.Results.GetValueOrDefault("workerCpuPeakPct"),Math.Round(load,1));
                        }
                        cpuStart=now;cpuSeconds=used;
                    }
                }
                var sample=monitor.Read();
                CheckSpace(monitor.FreeMiB);
                return limits.MonitoredCycle?sample with{CoreSources=null}:sample;
            }
            void DuringAllocation() {
                Power();
                var memory=SystemMemory.Read();
                GpuMemoryBudget.Observe(r,memory.AvailableMiB,memory.CommitMiB);
                CheckSpace(monitor.FreeMiB);
            }
            bool fullCycle=r.Plan.LocalGpu==null&&!r.Plan.Combined&&!r.Plan.Scenario&&!r.Plan.DxProbe&&!saturation;
            var adapter=dx.Luid??card.Luid;
            string? local=r.Plan.LocalGpu;
            string[] checks=[];
            if(!probe&&!r.Plan.DxProbe){
                GpuFirmware.Inspect(r,single?win[0].Get("PNPDeviceID"):gpu?.DeviceId,dx.PciId,bios);
                bool extra=fullCycle&&!restoring;
                bool testDx=extra||local is "auto" or "dx12" or "rt";
                bool testVk=extra||local=="vulkan";
                if(testDx||testVk){
                    var support=GraphicsSupport.Detect(card.Vendor,adapter,testDx,testVk);
                    support.Record(r,testDx,testVk);
                    if(extra)checks=support.ExtraTests();
                    else if(local!=null){
                        local=support.Resolve(local);
                        if(r.Plan.LocalGpu=="auto")r.Field("Автовыбор DirectX",local=="dx12"?"DirectX 12":"DirectX 11");
                    }
                }
                Identify();
            }
            GpuMemoryBudget.Allocation Estimate(SystemMemory now,double? room) =>
                GpuMemoryBudget.PlanAllocation(now.AvailableMiB,now.CommitMiB,room,
                    shared,mib,card.Bytes,r.Plan.LocalGpu=="vram",fullCycle);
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
            var idle=Read();
            limits.Check(idle,true);
            r.ObserveGpuSignals(idle);
            if(automatic&&!limits.Standalone){
                var samples=new List<Sample>{idle};
                for(int i=0;i<2;i++){
                    Thread.Sleep(500);
                    Power();
                    var sample=Read();
                    limits.Check(sample,true);
                    r.ObserveGpuSignals(sample,samples[^1]);
                    samples.Add(sample);
                }
                int mode=RenderControl.Automatic(samples,limits);
                r.SelectGpuLoad(mode);
                r.Field("Автоматическая нагрузка","Полная подача команд. Доступные датчики определяют состав отчёта.");
                if(saturation){
                    if(shared||mode<2)
                        throw new Stop("Для проверки 99–100% нужна выделенная видеокарта с контролем температуры.",protection:true);
                    r.Results["dxFlow99"]=1;
                    r.Results["gpuEmergencyC"]=GpuThermals.EmergencyC;
                    r.Field("Автоматическая нагрузка","Локальная диагностика · цель 99–100% на 600 с. Полная подача команд при свежих показаниях температуры.");
                    r.Field("Термозащита GPU",$"{r.Facts["Термозащита GPU"]} · остановка при {limits.Core} °C, аварийная отсечка {GpuThermals.EmergencyC} °C");
                }
                Send(new{type="gpuSelected",mode,flow99=saturation});
            }
            if(!limits.Standalone&&!r.Plan.DxProbe)RenderControl.CheckStart(r.Plan.SelectedMode,idle,limits.Core,limits);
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
            void RunRing(Report frames,Func<double,bool,int,bool,bool,RenderTick> pump){
                using var live=new GpuLiveFeed(r,(sample,counters,passes)=>Send(new{type="sample",sample,counters,passes}));
                // DX11 owns its timer. GL and DX12 need the same precision
                // for polling pending work on Windows as the sale runner.
                bool fine=local!="dx"&&DirectXStress.timeBeginPeriod(1)==0;
                try{Engine(limits,live.Publish).LocalGraphics(frames,Read,pump);}
                finally{if(fine)DirectXStress.timeEndPeriod(1);}
            }
            if(local=="dx12"){
                DuringAllocation();
                r.GraphicsApi="DirectX 12";
                using var native=new Dx12Diagnostic(adapter!.Value,false);
                var frames=new Report(r.Plan){GraphicsApi=r.GraphicsApi};
                var flight=new Dx12Flight(frames,native,Preview,dx.PreviewSize);
                DuringAllocation();
                monitor.BeginWindow();
                try{RunRing(frames,flight.Pump);}
                finally{FinishPreview();}
                if(r.Results.GetValueOrDefault("dx12Checks")==0)throw new Stop("Нет контрольных кадров DirectX 12.");
                return;
            }
            if(local is "rt" or "vulkan"){
                DuringAllocation();
                using var gfx=new GraphicsChecks(r,card.Vendor,adapter!.Value,[local]);
                monitor.BeginWindow();
                Engine(limits).LocalAdvanced(Read,gfx);
                return;
            }
            if(local is "dx" or "gl"){
                DuringAllocation();
                bool gl=r.Plan.LocalGpu=="gl";
                r.GraphicsApi=gl?"OpenGL":"DirectX 11";
                var frames=new Report(r.Plan){GraphicsApi=r.GraphicsApi};
                r.Results["dxWidth"]=r.Plan.Width;r.Results["dxHeight"]=r.Plan.Height;
                monitor.BeginWindow();
                try{
                    if(gl){
                        using var context=new GlContext(card,r);
                        var renderer=new GlFlight(frames,context.Get,Preview,dx.PreviewSize);
                        DuringAllocation();
                        monitor.BeginWindow();
                        RunRing(frames,renderer.Pump);
                    }else{
                        dx.UseRenderReport(frames);
                        RunRing(frames,dx.Pump);
                    }
                }finally{FinishPreview();}
                return;
            }
            if(r.Plan.LocalGpu=="compute"){
                DuringAllocation();
                var room=SystemMemory.Read();
                GpuMemoryBudget.AfterDeviceMiB(room.AvailableMiB,room.CommitMiB,Free(),shared);
                using var compute=new OpenCl(card with {Shared=shared},GpuMemoryBudget.MinMiB,DuringAllocation);
                monitor.BeginWindow();
                Engine(limits).LocalCompute(compute,Read);
                return;
            }
            if(r.Plan.LocalGpu==null)Attach(Wire.Json(new{card.Name,card.Vendor,card.Driver,card.Bus,card.Bytes,pnp,
                pci=dx.PciId,bios=r.Facts.GetValueOrDefault("VBIOS"),rom=r.Facts.GetValueOrDefault("VBIOS · SHA-256")}));
            bool dual=r.Plan.LocalGpu==null&&!saturation&&DualEvidence.Eligible(r);
            if(dual){
                limits=new GpuThermals(r,platform,caps.Warning,caps.Maximum,ml.MaxC,ml.MemoryMaxC,dualCycle:true);
                monitor.CrossCheck=limits.CoreReadings;
                monitor.Limits=limits;
                r.Field("Автоматическая нагрузка","DirectX 11 → OpenGL · непрерывная подача кадров. Фактическая загрузка измеряется отдельно.");
                r.Results["dualApi"]=1;
                r.Results["gpuRestPlanSec"]=GpuRest.Seconds;
            }
            // Server attachment can wait on a network round trip. Always take
            // the allocation snapshot afterwards. Release temporary inventory
            // data before retrying a tight estimate, not during the timed run.
            monitor.BeginWindow();
            var current=SystemMemory.Read();
            var free=Free();
            var budget=Estimate(current,free);
            if(budget.Size<budget.Required||budget.Probe){
                GC.Collect(GC.MaxGeneration,GCCollectionMode.Forced,true,true);
                Power();
                limits.Check(Read(),!dual);
                current=SystemMemory.Read();
                free=Free();
                budget=Estimate(current,free);
            }
            if(budget.Required>0)r.Results["vramRequiredMiB"]=budget.Required;
            if(budget.Required>(budget.Exact?GpuMemoryBudget.LocalMaxMiB:GpuMemoryBudget.MaxMiB))
                r.Miss("Для оценки нужен буфер больше доступного предела. Доступна частичная проверка.");
            else if(!shared&&budget.Required==0)
                r.Miss("Доля проверенной видеопамяти неизвестна. Доступна частичная проверка.");
            r.Results["ramAfterDxMiB"]=current.AvailableMiB;
            r.Results["commitAfterDxMiB"]=current.CommitMiB;
            if(free.HasValue)r.Results["videoBudgetMiB"]=Math.Round(free.Value,1);
            bool exact=budget.Exact;
            if(exact)r.Results["vramStepMiB"]=1;
            else r.Results.Remove("vramStepMiB");
            if(r.Resume!=null&&(
               r.Resume.Values.TryGetValue("gpuShared",out double wasShared)&&wasShared!=(shared?1:0)||
               r.Resume.Values.TryGetValue("vramTotalMiB",out double before)&&before!=mib))
                throw new Stop("Параметры задания не совпали. Изменились сведения о памяти GPU. Начните новый тест.");
            int? prior=r.Resume==null?null:checked((int)r.Resume.Values["vramBufferMiB"]);
            int requested=prior??budget.Size;
            bool custom=r.Plan.LocalGpu=="vram"&&(r.Plan.VramMiB>0||r.Plan.VramPercent>0);
            // The target and its denominator describe the original run.
            // CheckFit and the allocation probe still apply today's limits.
            if(fullCycle&&exact&&r.Resume!=null&&r.Resume.Values.GetValueOrDefault("vramStepMiB")==1){
                foreach(string key in new[]{"videoBudgetMiB","vramRequestedMiB","vramRequestedPercent"})
                    if(r.Resume.Values.TryGetValue(key,out double original))r.Results[key]=original;
            }
            if(fullCycle&&exact&&prior==null){
                r.Results["vramRequestedPercent"]=80;
                r.Results["vramRequestedMiB"]=Math.Ceiling(free!.Value*.8);
            }
            if(custom){
                int wanted=GpuMemoryBudget.LocalRequest(r.Plan,free,budget.Size,shared);
                r.Results["vramRequestedMiB"]=wanted;
                r.Results["vramRequestedPercent"]=r.Plan.VramPercent;
                requested=GpuMemoryBudget.LocalSize(wanted,budget.Size,exact);
                r.Results.Remove("vramRequiredMiB");
            }else if(prior!=null||!r.Plan.Combined&&!r.Plan.Scenario)budget.CheckFit(prior);
            r.Results["vramPlannedMiB"]=requested;
            // A restored buffer keeps its size and still must fit safely today.
            int growthLimit=0,tail=0;
            bool measure=exact||budget.Probe&&requested>GpuMemoryBudget.StressBudget(
                current.AvailableMiB,current.CommitMiB,free,shared).Size;
            var poll=System.Diagnostics.Stopwatch.StartNew();
            Sample? previous=null;
            var pageWatch=new GpuSensorWindow();
            void ObservePage(int touched) {
                r.Results["vramProbeMiB"]=touched;
                Power();
                // Zero is called once, after kernel compilation and before
                // the first allocation probe write. No command is pending.
                if(touched==0)monitor.BeginWindow();
                if(touched==requested||tail>0||poll.Elapsed.TotalSeconds>=pageWatch.SubmitUntil){
                    do{
                        double at=poll.Elapsed.TotalSeconds;
                        var reading=Read();
                        limits.Check(reading,!dual&&!limits.Standalone);
                        if(!dual&&previous!=null)limits.CheckRise(previous,reading);
                        pageWatch.Validate(at+reading.GpuRetryOffset,poll.Elapsed.TotalSeconds,double.MaxValue);
                        previous=reading;
                    }while(pageWatch.Stale);
                }
                var space=SystemMemory.Read();
                GpuMemoryBudget.Observe(r,space.AvailableMiB,space.CommitMiB);
                var remaining=Free();
                if(tail>0){
                    GpuMemoryBudget.CheckProbe(touched,touched,space.AvailableMiB,space.CommitMiB,remaining);
                    r.Results["vramLastPageMiB"]=tail;
                    return;
                }
                if(exact&&prior==null&&(custom||fullCycle&&touched>=budget.Required)&&touched>=GpuMemoryBudget.MinMiB){
                    growthLimit=GpuMemoryBudget.GrowthLimit(touched,requested,space.AvailableMiB,space.CommitMiB,remaining);
                    if(growthLimit!=0){
                        tail=GpuMemoryBudget.FinalPageMiB(touched,requested,space.AvailableMiB,space.CommitMiB,remaining);
                        if(tail>0)GpuMemoryBudget.CheckProbe(touched,touched+tail,space.AvailableMiB,space.CommitMiB,remaining);
                        return;
                    }
                }
                GpuMemoryBudget.CheckProbe(touched,requested,space.AvailableMiB,space.CommitMiB,remaining);
            }
            using var workload=new OpenCl(card with {Shared=shared},requested,DuringAllocation,measure?ObservePage:null,exact||r.Plan.LocalGpu=="vram",exact?()=>growthLimit!=0&&tail==0:null,()=>tail);
            if(fullCycle&&exact&&workload.MiB<budget.Required&&budget.Required<=GpuMemoryBudget.LocalMaxMiB)
                throw new Stop("Проверка VRAM не покрывает обязательный минимум для продажи.");
            if(!measure)monitor.BeginWindow();
            var allocated=SystemMemory.Read();
            r.Results["ramAfterClMiB"]=allocated.AvailableMiB;
            r.Results["commitAfterClMiB"]=allocated.CommitMiB;
            GpuMemoryBudget.Observe(r,allocated.AvailableMiB,allocated.CommitMiB);
            r.Results["vramLimit"]=growthLimit!=0?growthLimit:workload.MiB<requested?6:
                custom&&r.Results["vramRequestedMiB"]<budget.Size+(exact?1:GpuMemoryBudget.SegmentMiB)?7:budget.Reason;
            WarmSensors(comp);
            if(r.Plan.LocalGpu=="vram"){
                Engine(limits).Gpu(workload,Read,limits.Core,_=>throw new Stop("Рендеринг в режиме VRAM запрещён."));
                return;
            }
            using var additions=checks.Length==0?null:new GraphicsChecks(r,card.Vendor,adapter!.Value,checks);
            Engine(limits).Gpu(workload,Read,limits.Core,dx.Step,n=>dx.ExtraDraws=n,
                enabled=>dx.Pipeline=enabled,dx.Drain,dx.Benchmark,dx.Pump,dx.Warmup,
                dual?start=>{
                    GpuRest.Run(r,start,limits,Read,Power,
                        s=>Send(new{type="sample",sample=s,counters=r.Results,r.Passes}));
                    DualGraphics(start,card,dx,limits,gpu,ml,shared,CheckSpace,
                    pass=>new GpuThermals(pass,platform,caps.Warning,caps.Maximum,ml.MaxC,ml.MemoryMaxC,true));
                    monitor.BeginWindow();
                }:null,additions);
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
