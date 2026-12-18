using System.Management;
using System.Text.Json;
namespace ByteBridge;
sealed partial class MainForm {
    JsonElement? laptopFile;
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
        return Laptop.IsNotebook(type,chassis,charge!=BatteryChargeStatus.Unknown&&!charge.HasFlag(BatteryChargeStatus.NoSystemBattery));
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
        // Never divide capacities from two different batteries.
        var batteries=new List<object>();
        try{
            static Dictionary<string,long> Capacities(string table,string field){
                using var q=new ManagementObjectSearcher(@"root\wmi","SELECT InstanceName,"+field+" FROM "+table);
                q.Options.Timeout=TimeSpan.FromSeconds(4);
                using var rows=q.Get();
                var result=new Dictionary<string,long>();
                foreach(ManagementObject row in rows)using(row){
                    string? key=row["InstanceName"]?.ToString();
                    long n=Convert.ToInt64(row[field]);
                    if(key!=null&&n is >0 and <1000000)result[key]=n;
                }
                return result;
            }
            var design=Capacities("BatteryStaticData","DesignedCapacity");
            var full=Capacities("BatteryFullChargedCapacity","FullChargedCapacity");
            foreach(var pair in design)if(full.TryGetValue(pair.Key,out var last)&&last<=pair.Value*1.25)
                batteries.Add(new{design=pair.Value,full=last});
        }catch{}
        string disk="ssd";
        try{
            using var q=new ManagementObjectSearcher(@"root\Microsoft\Windows\Storage","SELECT MediaType FROM MSFT_PhysicalDisk WHERE BusType <> 7");
            q.Options.Timeout=TimeSpan.FromSeconds(4);
            using var rows=q.Get();
            var types=new HashSet<string>();
            foreach(ManagementObject row in rows)using(row)types.Add(row["MediaType"]?.ToString()??"");
            if(types.Contains("3"))disk=types.Contains("4")?"both":"hdd";
        }catch{}
        if(preview)return new{maker,model,family,batteries,online=OnAC(),disk,display=InternalDisplay(),
            gpu=Field(cim,"Win32_VideoController","Name")};
        return new{maker,model,family,batteries,online=OnAC(),disk,fingerprint};
    }
    async Task ReturnLaptop(PagesJob job,JsonElement result){
        bool delivered=false;
        try{delivered=await TabReturn.SendAsync(job,job.LaptopLink(result),updateCancel.Token);}catch{}
        if(!IsDisposed&&!updateCancel.IsCancellationRequested)Send(new{type="laptopReturn",delivered});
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
    async Task StartLaptop(JsonElement request){
        if(request.GetProperty("consent").ValueKind!=JsonValueKind.True||!OnAC())throw new Stop("Подключите зарядное устройство и подтвердите условия.");
        var plans=Laptop.Plans(request.GetProperty("level").GetInt32(),request.GetProperty("disk").GetString()??"",
            request.TryGetProperty("gpuMode",out var mode)?mode.GetInt32():1);
        var manual=Laptop.ReadChecks(request.GetProperty("manual"));
        if(manual["charger"]!="ok")throw new Stop("Сначала проверьте зарядное устройство в сервисе.");
        using var cancel=CancellationTokenSource.CreateLinkedTokenSource(updateCancel.Token);
        bool unplugged=false;
        using var watchdog=new System.Windows.Forms.Timer{Interval=1000};
        watchdog.Tick+=(_,_)=>{if(!OnAC()){unplugged=true;cancel.Cancel();StopWorker();}};
        busy=true;scenarioCancel=cancel;laptopFile=null;saved=null;archiveRequested=false;
        notebookArchive=null;
        var archive=launch.Notebook==null&&!Slots.Portable&&request.TryGetProperty("archive",out var opt)&&opt.ValueKind==JsonValueKind.True;
        var target=launch.Notebook??(archive?PagesJob.ForNotebookHistory():null);
        var stages=new List<object>();
        var started=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        string reason="";
        try{
            watchdog.Start();
            if(!await DrainInspector())throw new Stop("Закройте мониторинг и повторите запуск.");
            var info=await Task.Run(()=>ReadLaptop(ticket:target?.Id));
            for(int i=0;i<plans.Length;i++){
                cancel.Token.ThrowIfCancellationRequested();
                if(!OnAC())throw new Stop("Питание от сети недоступно.");
                if(!OnAC())throw new Stop("Отключено питание от сети.");
                var plan=plans[i];
                if(!plan.Valid())throw new Stop("Неизвестный профиль.");
                saved=null;
                Send(new{type="laptopStep",index=i,plan});
                await Run(plan,true);
                cancel.Token.ThrowIfCancellationRequested();
                if(saved is not JsonElement report)throw new Stop("Нет отчёта этапа.");
                var stage=PagesJob.LaptopStage(report);
                stages.Add(stage);
                Send(new{type="laptopStage",stage});
                if(!Laptop.Passed(plan,report)){
                    reason=report.GetProperty("reason").GetString()??"";
                    if(string.IsNullOrWhiteSpace(reason))reason="Проверку остановило предупреждение оборудования.";
                    break;
                }
                if(i+1<plans.Length){
                    Send(new{type="laptopPause",seconds=120});
                    await Task.Delay(TimeSpan.FromSeconds(120),cancel.Token);
                }
            }
            cancel.Token.ThrowIfCancellationRequested();
            if(target is {} bound&&reason==""){
                var after=await Task.Run(()=>ReadLaptop(ticket:bound.Id));
                var before=JsonSerializer.SerializeToElement(info,Wire.Opt);
                var latest=JsonSerializer.SerializeToElement(after,Wire.Opt);
                foreach(var field in new[]{"maker","model","family","fingerprint"})
                    if(before.GetProperty(field).GetString()!=latest.GetProperty(field).GetString())
                        throw new Stop("Изменились данные ноутбука. Отчёт не привязан.");
            }
            laptopFile=JsonSerializer.SerializeToElement(new{schema="bb-laptop-1",ticket=target?.Id,started,finished=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                info,manual,stages,complete=reason==""&&stages.Count==plans.Length},Wire.Opt);
            if(target is {} job && reason==""){
                laptopFile=job.NotebookPacket(laptopFile.Value);
                if(archive)notebookArchive=job;
                else _ = ReturnLaptop(job,laptopFile.Value);
            }
        }catch(Exception e){
            reason=unplugged?"Отключено питание от сети.":cancel.IsCancellationRequested?"Проверка отменена.":e is Stop?e.Message:"Проверка прервана. "+e.GetType().Name;
        }finally{
            watchdog.Stop();StopWorker();saved=null;scenarioCancel=null;busy=false;
            if(!IsDisposed&&!updateCancel.IsCancellationRequested)Send(new{type="laptopEnd",reason,canSave=laptopFile.HasValue});
            if(notebookArchive!=null&&laptopFile.HasValue)_=SaveToHistory(laptopFile.Value,notebookArchive);
        }
    }
}
