using System.Management;
using System.Text.Json;
namespace ByteBridge;
sealed partial class MainForm {
    JsonElement? laptopFile;
    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    static extern uint SetThreadExecutionState(uint flags);
    static bool OnAC()=>SystemInformation.PowerStatus.PowerLineStatus==PowerLineStatus.Online;
    static bool DetectNotebook(){
        int type=0;
        var chassis=new List<int>();
        try{
            using var q=new ManagementObjectSearcher("SELECT ChassisTypes FROM Win32_SystemEnclosure");
            q.Options.Timeout=TimeSpan.FromSeconds(1);
            using var rows=q.Get();
            foreach(ManagementObject row in rows)using(row)
                if(row["ChassisTypes"] is ushort[] types)chassis.AddRange(types.Select(n=>(int)n));
        }catch(ManagementException){}catch(UnauthorizedAccessException){}
        try{
            using var q=new ManagementObjectSearcher("SELECT PCSystemType FROM Win32_ComputerSystem");
            q.Options.Timeout=TimeSpan.FromSeconds(1);
            using var rows=q.Get();
            foreach(ManagementObject row in rows)using(row)type=Convert.ToInt32(row["PCSystemType"]);
        }catch(ManagementException){}catch(UnauthorizedAccessException){}
        var charge=SystemInformation.PowerStatus.BatteryChargeStatus;
        bool battery=charge!=BatteryChargeStatus.Unknown&&!charge.HasFlag(BatteryChargeStatus.NoSystemBattery);
        if(Laptop.IsNotebook(type,chassis,battery))return true;
        return battery&&type is 0 or 8&&Laptop.IsNotebook(type,chassis,battery,InternalDisplay()!=null);
    }
    // Match EDID to an internal panel, never to an external monitor on the desk.
    static object? InternalDisplay(){
        try{
            using var connections=new ManagementObjectSearcher(@"root\wmi","SELECT InstanceName,VideoOutputTechnology FROM WmiMonitorConnectionParams WHERE Active=TRUE");
            connections.Options.Timeout=TimeSpan.FromSeconds(2);
            using var rows=connections.Get();
            var internalIds=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(ManagementObject row in rows)using(row){
                if(Convert.ToInt64(row["VideoOutputTechnology"]) is 6 or 11 or 13 or 2147483648L or -2147483648L
                    && row["InstanceName"] is string key)internalIds.Add(key);
            }
            if(internalIds.Count==0)return null;
            using var sizes=new ManagementObjectSearcher(@"root\wmi","SELECT InstanceName,MaxHorizontalImageSize,MaxVerticalImageSize FROM WmiMonitorBasicDisplayParams WHERE Active=TRUE");
            sizes.Options.Timeout=TimeSpan.FromSeconds(2);
            using var panels=sizes.Get();
            foreach(ManagementObject row in panels)using(row){
                if(row["InstanceName"] is not string key||!internalIds.Contains(key))continue;
                double w=Convert.ToDouble(row["MaxHorizontalImageSize"]),h=Convert.ToDouble(row["MaxVerticalImageSize"]);
                double diagonal=Math.Sqrt(w*w+h*h)/2.54;
                if(diagonal is >=9 and <=21 && w/h is >=1.2 and <=2.2)return new{diagonal,ratio=w/h};
            }
        }catch{/* Optional metadata for preview only. */}
        return null;
    }
    static object ReadLaptop(bool preview=false,string? ticket=null,bool identityOnly=false){
        string Field(string scope,string table,string key){
            try{
                using var query=new ManagementObjectSearcher(scope,"SELECT "+key+" FROM "+table);
                query.Options.Timeout=TimeSpan.FromSeconds(4);
                using var rows=query.Get();
                foreach(ManagementObject row in rows)using(row){
                    var text=row[key]?.ToString()?.Trim()??"";
                    if(text.Length is >0 and <=96)return text;
                }
            }catch{}
            return "";
        }
        const string cim=@"root\cimv2";
        string maker=Field(cim,"Win32_ComputerSystem","Manufacturer"),model=Field(cim,"Win32_ComputerSystem","Model");
        string family=maker.Contains("Lenovo",StringComparison.OrdinalIgnoreCase)?Field(cim,"Win32_ComputerSystemProduct","Version"):"";
        var fingerprint="";
        if(ticket!=null){
            if(!DetectNotebook())throw new Stop("Windows не подтвердила, что это ноутбук. Привязка недоступна.");
            fingerprint=NotebookIdentity.Fingerprint(ticket,Field(cim,"Win32_ComputerSystemProduct","UUID"),
                Field(cim,"Win32_BIOS","SerialNumber"),Field(cim,"Win32_BaseBoard","SerialNumber"));
            if(maker==""||(model==""&&family==""))throw new Stop("Не удалось определить производителя или модель.");
        }
        if(identityOnly)return new{maker,model,family,fingerprint};
        var snapshot=NotebookProbe.Capture();
        var batteries=snapshot.batteries;
        var devices=snapshot.devices;
        string disk=devices.GetValueOrDefault("hdd")>0?(devices.GetValueOrDefault("ssd")>0?"both":"hdd"):"ssd";
        if(preview)return new{cpu=Field(cim,"Win32_Processor","Name"),cpuProfile=CpuThermometry.Detect().Profile,maker,model,family,batteries,devices,systemCharge=NotebookProbe.WindowsCharge(),online=OnAC(),disk,display=InternalDisplay(),
            gpu=Field(cim,"Win32_VideoController","Name")};
        return new{maker,model,family,batteries,devices,online=OnAC(),disk,fingerprint};
    }
    async Task ReturnLaptop(PagesJob job,JsonElement result,bool basic=false){
        // A quick inspection can finish before the first authenticated browser poll.
        if(basic&&sourceBrowser==null&&!connection.IsCompleted)
            await Task.WhenAny(connection,Task.Delay(6000,updateCancel.Token));
        connecting?.Cancel();await connection;
        if(IsDisposed||updateCancel.IsCancellationRequested)return;
        bool delivered=false;
        try{
            if((basic||restoredDraft)&&!job.Buyer&&!job.History){
                var transport=job.NotebookRecovery();
                var sending=TabReturn.SendAsync(transport,transport.LaptopLink(result),updateCancel.Token,notebookSite:NotebookSite(job));
                if(!sending.IsCompleted)
                    OpenInBrowser((NotebookSite(job)?.AbsoluteUri??PagesJob.Site)+"?bbResume=1#product/"+Guid.ParseExact(job.Id,"N"),choose:basic&&sourceBrowser==null);
                delivered=await sending;
            }else delivered=await TabReturn.SendAsync(job,job.LaptopLink(result),updateCancel.Token,onBrowser:RememberBrowser,notebookSite:NotebookSite(job));
        }catch{}
        if(!IsDisposed&&!updateCancel.IsCancellationRequested)Send(new{type=basic?"basicReturn":"laptopReturn",delivered});
    }
    async Task CompareNotebook(PagesJob job){
        busy=true;
        try{
            var info=await Task.Run(()=>ReadLaptop(ticket:job.Id,identityOnly:true));
            var proof=JsonSerializer.SerializeToElement(new{schema="bb-nb-match-1",ticket=job.Id,info,finished=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()},Wire.Opt);
            await ReturnLaptop(job,job.NotebookPacket(proof));
        }catch(Exception e){
            Send(new{type="laptopEnd",reason=e is Stop?e.Message:"Не удалось сверить ноутбук.",canSave=false});
        }finally{busy=false;}
    }
    string? notebookGpuKey;
    LaptopProgress? progressNotebook;
    object? RestoreCycle(){
        if(!OfflineProgress||launch.Notebook?.Buyer==true||progressNotebook!=null)return null;
        try{
            var b=ProgressStore.Read<BookPoint>(Scope("laptop"));
            if(b==null)return null;
            progressNotebook=LaptopProgress.Open(b,launch.Notebook,DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            if(progressNotebook==null)return null;
            var checkpoint=StageCheckpoint(progressNotebook);
            var at=checkpoint?.Seconds??0;
            if(progressNotebook.Next==0&&at==0){progressNotebook=null;return null;}
            return new{at,dxWarmupSec=checkpoint?.Values.GetValueOrDefault("dxWarmupSec")??0,index=progressNotebook.Next,level=b.Plans[0].Level,mode=b.Plans[^1].GpuMode,renderWidth=b.Plans[^1].RenderWidth,
                disk=b.Plans.Length==6?"both":b.Plans[1].Kind,manual=b.Manual,archive=b.History,inspectionTests=progressNotebook.InspectionTests,boardReview=progressNotebook.Ports};
        }catch{return null;}
    }
    async Task<string> ProbeNotebookDevice(string? pin,CancellationToken cancel,int selected=0,Plan? disk=null,bool paired=false,int width=640,int? bufferMiB=null){
        using var p=new System.Diagnostics.Process{StartInfo=new(Environment.ProcessPath!,"--worker"){
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,
            StandardInputEncoding=new System.Text.UTF8Encoding(false),StandardOutputEncoding=System.Text.Encoding.UTF8
        }};
        using var job=new Job();
        cancel.ThrowIfCancellationRequested();
        if(!p.Start())throw new Stop("Не удалось открыть процесс диагностики.");
        worker=p;
        try{
            job.Assign(p);
            var plan=disk??(Laptop.ProbePlan with{RenderWidth=paired?640:width});
            var command=disk!=null?"probe":paired?"paired":"preflight";
            p.StandardInput.WriteLine($"{command}:{pin}:{Wire.Json(plan)}");
            while(true){
                var line=await p.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(waiting?180:45),cancel);
                if(line==null)throw new Stop("Процесс перестал отвечать. Нагрузка остановлена.");
                using var doc=JsonDocument.Parse(line);
                var m=doc.RootElement;
                switch(m.GetProperty("type").GetString()){
                    case "pick":
                        waiting=true;
                        Send(new{type="gpuPick",kind=plan.Kind,names=m.GetProperty("names")});
                        break;
                    case "cpuUnavailable" when disk==null:throw new MissingCpuTemperature(m.TryGetProperty("pawn",out var driver)&&driver.ValueKind is JsonValueKind.True or JsonValueKind.False?driver.GetBoolean():null,m.TryGetProperty("sensor",out var channel)?channel.GetString():null,m.TryGetProperty("firmware",out var zones)?zones.Clone():null);
                    case "problem":throw new Stop(m.GetProperty("reason").GetString()??"Нет показаний GPU.");
                    case "diskReady" when disk!=null:
                        string? drive=m.GetProperty("key").GetString();
                        if(drive?.Length!=64||pin!=null&&pin!=drive)throw new InvalidDataException();
                        await p.WaitForExitAsync(cancel).WaitAsync(TimeSpan.FromSeconds(8),cancel);
                        if(p.ExitCode!=0)throw new InvalidDataException();
                        return drive;
                    case "gpuModes" when disk==null:
                        var key=m.GetProperty("key").GetString();
                        var blocks=m.GetProperty("blocks").Deserialize<string?[]>();
                        if(key?.Length!=64||blocks?.Length!=3||pin!=null&&pin!=key)throw new InvalidDataException();
                        await p.WaitForExitAsync(cancel).WaitAsync(TimeSpan.FromSeconds(8),cancel);
                        if(p.ExitCode!=0)throw new InvalidDataException();
                        if(!paired&&width>640)
                            m.GetProperty("memoryPlan").Deserialize<GpuMemoryBudget.Allocation>(Wire.Opt).CheckFit(bufferMiB);
                        notebookGpuKey=key;
                        int cpuStop=m.GetProperty("cpuStop").GetInt32(),gpuStop=m.GetProperty("gpuStop").GetInt32();
                        Send(new{type="gpuModes",cpuStop,gpuStop,peakGpu=m.GetProperty("peakGpu").GetDouble(),pairIssue=m.TryGetProperty("pairIssue",out var issue)?issue.GetString():null,cpuSource=m.GetProperty("cpuSource").GetString(),peakCpu=m.GetProperty("peakCpu").GetDouble(),name=m.GetProperty("name").GetString(),blocks});
                        if(selected>0&&blocks[selected-1] is string reason)throw new Stop(reason);
                        if(paired){
                            var peakCpu=m.GetProperty("peakCpu").GetDouble();
                            var peakGpu=m.GetProperty("peakGpu").GetDouble();
                            progressNotebook!.Cooling=new CoolingSample(peakCpu,peakGpu,cpuStop,gpuStop);
                            Send(new{type="coolingDone",peakCpu,peakGpu});
                        }
                        return key;
                }
            }
        }finally{waiting=false;StopWorker();}
    }
    async Task PreviewLaptop(){
        busy=true;
        adminOffered=pawnOffered=false;
        notebookGpuKey=null;
        using var previewCancel=CancellationTokenSource.CreateLinkedTokenSource(updateCancel.Token);
        scenarioCancel=previewCancel;
        try{
            if(!await DrainInspector())throw new Stop("Закройте мониторинг и повторите запуск.");
            Send(new{type="laptopInfo",info=await Task.Run(()=>ReadLaptop(true)),cycle=RestoreCycle()});
            await ProbeNotebookDevice(null,previewCancel.Token);
        }catch(MissingCpuTemperature e) when(!previewCancel.IsCancellationRequested){
            SensorHelp(e.Pawn,e.Sensor,e.Firmware);
        }catch(Exception e){
            if(!IsDisposed)Send(new{type="gpuModes",reason=previewCancel.IsCancellationRequested?"Проверка датчиков отменена.":e is Stop?e.Message:"Не удалось прочитать датчики GPU. Повторите проверку."});
        }finally{scenarioCancel=null;busy=false;}
    }
    async Task StartLaptop(JsonElement request){
        if(request.GetProperty("consent").ValueKind!=JsonValueKind.True||!OnAC())throw new Stop("Подключите зарядное устройство и подтвердите условия.");
        var width=request.TryGetProperty("renderWidth",out var size)?size.GetInt32():Plan.DefaultRenderWidth;
        var plans=Laptop.Plans(request.GetProperty("level").GetInt32(),request.GetProperty("disk").GetString()??"",
            request.TryGetProperty("gpuMode",out var mode)?mode.GetInt32():1,width);
        var manual=Laptop.ReadChecks(request.GetProperty("manual"));
        var boardReview=request.TryGetProperty("boardReview",out var review)?BoardPorts.Read(review):null;
        var inspectionTests=NotebookChecks.Inspection(request);
        if(boardReview?.Ports.Values.Contains(5)==true)manual["ports"]="issue";
        if(manual["charger"]!="ok")throw new Stop("Сначала проверьте зарядное устройство в сервисе.");
        bool resume=request.TryGetProperty("resume",out var flag)&&flag.ValueKind==JsonValueKind.True;
        var prior=resume?progressNotebook:null;
        if(!resume&&!Plan.SelectableRenderWidths.Contains(width))throw new Stop("Выберите Full HD, 2K или 4K для нового теста.");
        if(resume&&prior==null)throw new Stop("Проверьте уровень и тип диска.");
        using var cancel=CancellationTokenSource.CreateLinkedTokenSource(updateCancel.Token);
        bool unplugged=false,gpuStage=false;
        bool gpuReport=false,gpuFinishedWithErrors=false,gpuProtectionStop=false,cycleFindings=false;
        var diagnosticStages=new List<JsonElement>();
        var findings=new List<string>();
        using var watchdog=new System.Windows.Forms.Timer{Interval=1000};
        watchdog.Tick+=(_,_)=>{
            // GPU is the last stage. Its own worker logs the power change
            // in the report. Don't kill it or discard the final report here.
            if(!gpuStage&&!OnAC()){unplugged=true;cancel.Cancel();StopWorker();}
            // Reset the idle sleep timer during the cycle only. Screen timeout and explicit sleep still work.
            else if(!cancel.IsCancellationRequested)SetThreadExecutionState(1);
        };
        busy=true;scenarioCancel=cancel;laptopFile=null;saved=null;archiveRequested=false;
        notebookArchive=null;
        var archive=launch.Notebook==null&&!Slots.Portable&&request.TryGetProperty("archive",out var opt)&&opt.ValueKind==JsonValueKind.True;
        var target=prior!=null?prior.Target:launch.Notebook??(archive?PagesJob.ForNotebookHistory():null);
        archive=target?.History==true;
        long started=prior?.Started??DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        string phase="Датчики CPU и GPU";
        bool prompted=false;
        JsonElement? summary=null;
        string reason="";
        try{
            watchdog.Start();
            if(!await DrainInspector())throw new Stop("Закройте мониторинг и повторите запуск.");
            if(notebookGpuKey==null)throw new Stop("Проверьте режим нагрузки GPU.");
            bool paired=!resume&&request.TryGetProperty("paired",out var pairFlag)&&pairFlag.ValueKind==JsonValueKind.True;
            Send(new{type="cpuProbe"});
            bool restartStage=request.TryGetProperty("restartStage",out var reset)&&reset.ValueKind==JsonValueKind.True;
            var savedGpu=!restartStage&&prior?.Current==plans[^1]?StageCheckpoint(prior):null;
            int? buffer=savedGpu!=null&&savedGpu.Values.TryGetValue("vramBufferMiB",out var sizeMiB)?checked((int)sizeMiB):null;
            try{await ProbeNotebookDevice(notebookGpuKey,cancel.Token,plans[^1].GpuMode,width:plans[^1].RenderWidth,bufferMiB:buffer);}
            catch(MissingCpuTemperature e) when(!cancel.IsCancellationRequested){
                prompted=true;SensorHelp(e.Pawn,e.Sensor,e.Firmware);
                return;
            }
            catch(Exception e){
                if(!cancel.IsCancellationRequested)
                    Send(new{type="gpuModes",reason=e is Stop?e.Message:"Повторите проверку датчиков GPU."});
                throw;
            }
            cancel.Token.ThrowIfCancellationRequested();
            var info=await Task.Run(()=>ReadLaptop(ticket:target?.Id));
            var data=JsonSerializer.SerializeToElement(info,Wire.Opt);
            var identity=Wire.Hash(Wire.Json(new[]{"maker","model","family","fingerprint"}.Select(k=>data.GetProperty(k).GetString())));
            if(prior!=null&&DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()-started>=86400000){
                progressNotebook=null;
                throw new Stop("Истекли сутки с начала теста. Начните новый цикл.");
            }
            if(prior!=null&&!prior.Matches(plans,notebookGpuKey,identity,DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()))
                throw new Stop("Изменились данные ноутбука. Отчёт не привязан.");
            if(!resume){
                if(progressNotebook!=null)ProgressStore.Clear(progressNotebook.StageKey);
                progressNotebook=null;ProgressStore.Clear(Scope("laptop"));}
            var cycle=progressNotebook=prior??new LaptopProgress(plans,notebookGpuKey, target,identity,started);
            if(!resume){cycle.InspectionTests=inspectionTests;cycle.Ports=boardReview;}
            inspectionTests=cycle.InspectionTests;
            boardReview=cycle.Ports;
            if(boardReview?.Ports.Values.Contains(5)==true)manual["ports"]="issue";
            string oldKey=cycle.StageKey;
            cycle.SelectMode(plans[^1].GpuMode);
            if(oldKey!=cycle.StageKey)ProgressStore.Clear(oldKey);
            foreach(var disk in plans.Where(p=>p.Kind is "ssd" or "hdd")){
                phase=disk.Kind.ToUpperInvariant();
                Send(new{type="diskProbe",kind=disk.Kind});
                cycle.Disks[disk.Kind]=await ProbeNotebookDevice(cycle.Disks.GetValueOrDefault(disk.Kind),cancel.Token,disk:disk);
            }
            if(paired){
                phase="Проба охлаждения";
                Send(new{type="coolingStart"});
                await ProbeNotebookDevice(notebookGpuKey,cancel.Token,plans[^1].GpuMode,paired:true);
                await Task.Delay(30000,cancel.Token);
            }
            RememberDraft();
            // Commit the envelope before starting even the first (board) worker.
            if(OfflineProgress&&!ProgressStore.Write(Scope("laptop"),cycle.Capture(manual)))
                Send(new{type="saveWarning"});
            while(!cycle.Complete){
                int i=cycle.Next;
                var plan=plans[i];
                gpuStage=plan.Kind=="gpu";
                phase=plan.Kind switch{"mb"=>"Материнская плата","ram"=>"ОЗУ",_=>plan.Kind.ToUpperInvariant()};
                int delay=cycle.CoolingMs;
                if(delay>0){
                    Send(new{type="laptopPause",index=i-1,seconds=(delay+999)/1000});
                    await Task.Delay(delay,cancel.Token);
                }
                cancel.Token.ThrowIfCancellationRequested();
                if(!gpuStage&&!OnAC())throw new Stop("Отключено питание от сети.");
                if(!plan.Valid())throw new Stop("Неизвестный профиль.");
                saved=null;
                var key=cycle.StageKey;
                if(restartStage){ProgressStore.Clear(key);restartStage=false;}
                var checkpoint=StageCheckpoint(cycle);
                double at=checkpoint?.Seconds??0;
                Send(new{type="laptopStep",index=i,plan,at,dxWarmupSec=checkpoint?.Values.GetValueOrDefault("dxWarmupSec")??0});
                await Run(plan,true,at>0,boardReview:plan.Kind=="mb"?boardReview:null);
                cancel.Token.ThrowIfCancellationRequested();
                if(saved is not JsonElement report)throw new Stop("Нет отчёта этапа.");
                diagnosticStages.Add(report.Clone());
                bool accepted=cycle.Accept(plan,report);
                if(!accepted&&cycle.KeepFindings(plan,report)){
                    findings.Add(phase);
                }else if(!accepted){
                    var why=report.GetProperty("reason").GetString();
                    if(gpuStage&&report.GetProperty("plan").Deserialize<Plan>(Wire.Opt)==plan&&
                       report.GetProperty("state").GetString() is "fault" or "incomplete"){
                        var counters=report.GetProperty("results");
                        gpuProtectionStop=counters.TryGetProperty("gpuProtectionStop",out var trip)&&trip.GetDouble()>0;
                        gpuFinishedWithErrors=!gpuProtectionStop&&report.GetProperty("errors").GetInt64()>0&&
                            report.GetProperty("elapsed").GetDouble()>=plan.Seconds&&GpuTiming.Complete(plan,report,counters)&&
                            counters.TryGetProperty("benchSec",out var bench)&&bench.GetDouble()>0;
                        // Preserve the actual failed GPU report only for manual local export.
                        // It is not a notebook passport, signed packet or automatic history entry.
                        if(LocalOnly&&launch.Notebook==null&&(target==null||target.History)){
                            gpuReport=true;
                            laptopFile=report;
                            why=(string.IsNullOrWhiteSpace(why)?"Проверка GPU не пройдена.":why)+" Можно сохранить JSON этапа GPU.";
                        }
                    }
                    throw new Stop(report.GetProperty("state").GetString()=="completed"||string.IsNullOrWhiteSpace(why)
                        ?"Проверку остановило предупреждение оборудования. Проверьте журнал диагностики.":why);
                }
                if(OfflineProgress&&!cycle.DiagnosticOnly){
                    if(ProgressStore.Write(Scope("laptop"),cycle.Capture(manual)))ProgressStore.Clear(key);
                    else Send(new{type="saveWarning"});
                }
                Send(new{type="laptopStage",stage=cycle.Stages[i],accepted});
            }
            var stages=cycle.Stages;
            if(cycle.DiagnosticOnly){
                cycleFindings=true;
                reason="Все этапы выполнены. Ошибки или предупреждения на этапах "+string.Join(", ",findings)+". Сохраните JSON. Паспорт не выдан.";
                // Diagnostic output has no ticket, issuer, signature or upload path.
                laptopFile=JsonSerializer.SerializeToElement(new{schema="ByteBridge.local-findings.v1",started,stages,reports=diagnosticStages,reason},Wire.Opt);
                progressNotebook=null;
                ProgressStore.Clear(Scope("laptop"));
                return;
            }
            phase="Паспорт";
            cancel.Token.ThrowIfCancellationRequested();
            if(target is {} bound&&reason==""){
                var after=await Task.Run(()=>ReadLaptop(ticket:bound.Id));
                var before=JsonSerializer.SerializeToElement(info,Wire.Opt);
                var latest=JsonSerializer.SerializeToElement(after,Wire.Opt);
                foreach(var field in new[]{"maker","model","family","fingerprint"})
                    if(before.GetProperty(field).GetString()!=latest.GetProperty(field).GetString())
                        throw new Stop("Изменились данные ноутбука. Отчёт не привязан.");
            }
            cancel.Token.ThrowIfCancellationRequested();
            var completed=JsonSerializer.SerializeToElement(new{schema="bb-laptop-1",ticket=target?.Id,started,finished=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                info,manual,inspectionTests,stages,cooling=cycle.Cooling,complete=cycle.Complete},Wire.Opt);
            summary=NotebookCard(info,manual,inspectionTests,stages,started,"full",target!=null&&!archive,cycle.Cooling);
            laptopFile=target?.NotebookPacket(completed)??completed;
            progressNotebook=null;ProgressStore.Clear(Scope("laptop"));
            if(target is {} job){
                if(archive)notebookArchive=job;
                else {ProgressStore.Clear("seller/"+job.Id);_ = ReturnLaptop(job,laptopFile.Value);}
            }
        }catch(Exception e){
            reason=phase+" · "+(unplugged?"Отключено питание от сети.":cancel.IsCancellationRequested?"Проверка отменена.":e is Stop?e.Message:"Проверка прервана. "+e.GetType().Name);
        }finally{
            if(!string.IsNullOrEmpty(reason)&&!cycleFindings&&diagnosticStages.Count>0){
                laptopFile=JsonSerializer.SerializeToElement(new{schema="ByteBridge.local-interrupted.v1",started,
                    stages=progressNotebook?.Stages,reports=diagnosticStages,reason},Wire.Opt);
                gpuReport=false;
                if(progressNotebook?.DiagnosticOnly==true)progressNotebook=null;
            }
            watchdog.Stop();StopWorker();saved=null;scenarioCancel=null;busy=false;
            if(!prompted&&!IsDisposed&&!updateCancel.IsCancellationRequested){
                var checkpoint=StageCheckpoint(progressNotebook);
                Send(new{type="laptopEnd",reason,summary,cycleFindings,canSave=laptopFile.HasValue,gpuReport,gpuFinishedWithErrors,gpuProtectionStop,
                    resumeIndex=progressNotebook?.Next,at=checkpoint?.Seconds??0,
                    dxWarmupSec=checkpoint?.Values.GetValueOrDefault("dxWarmupSec")??0,mode=progressNotebook?.Current?.GpuMode});
            }
            if(notebookArchive!=null&&laptopFile.HasValue)_=SaveToHistory(laptopFile.Value,notebookArchive);
        }
    }
}
