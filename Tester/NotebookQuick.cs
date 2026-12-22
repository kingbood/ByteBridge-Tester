using System.Text.Json;

namespace ByteBridge;
sealed partial class MainForm {
    // Limit the WebView projection to public hardware data. No job ID, binding
    // fingerprint, device key, event text or raw device paths are needed here.
    static JsonElement NotebookCard(object info,Dictionary<string,string> manual,Dictionary<string,int>? inspectionTests,
        IReadOnlyList<object> stages,long started,string mode,bool fromListing,CoolingSample? cooling=null,string? id=null) {
        var fields=JsonSerializer.SerializeToElement(info,Wire.Opt).EnumerateObject()
            .Where(p=>p.Name is "maker" or "model" or "family" or "online" or "batteries" or "devices" or "display")
            .ToDictionary(p=>p.Name,p=>p.Value);
        return JsonSerializer.SerializeToElement(new{info=fields,manual,inspectionTests,stages,started,mode,fromListing,cooling,
            finished=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),localPassportId=id??Guid.NewGuid().ToString("N")},Wire.Opt);
    }
    // Read-only inventory for diagnostics. Never takes a command from a file,
    // makes a manual declaration or starts a workload.
    internal static object NotebookInventory(){
        var info=ReadLaptop(true);
        var data=JsonSerializer.SerializeToElement(info,Wire.Opt);
        var disk=data.GetProperty("disk").GetString()!;
        return new{type="notebookInventory",notebookDetected=DetectNotebook(),info,survey=SurveyWindows(info),
            quick=NotebookChecks.Quick(disk,1),basic=Laptop.Plans(1,disk),standard=Laptop.Plans(2,disk)};
    }
    async Task QuickNotebook(JsonElement request){
        if(!OnAC()||request.GetProperty("consent").ValueKind!=JsonValueKind.True)
            throw new Stop("Проверьте питание и подтвердите условия.");
        var manual=Laptop.ReadChecks(request.GetProperty("manual"));
        var inspectionTests=NotebookChecks.Inspection(request);
        var ports=request.TryGetProperty("boardReview",out var b)?BoardPorts.Read(b):null;
        if(ports?.Ports.Values.Contains(5)==true)manual["ports"]="issue";
        if(manual["charger"]!="ok")throw new Stop("Сначала убедитесь в исправности зарядки.");
        var plans=NotebookChecks.Quick(request.GetProperty("disk").GetString()??"",request.GetProperty("gpuMode").GetInt32(),ports?.Ports.Count>0);
        using var cancel=CancellationTokenSource.CreateLinkedTokenSource(updateCancel.Token);
        bool unplugged=false;
        using var watchdog=new System.Windows.Forms.Timer{Interval=1000};
        watchdog.Tick+=(_,_)=>{
            if(!OnAC()){unplugged=true;cancel.Cancel();StopWorker();}
            else if(!cancel.IsCancellationRequested)SetThreadExecutionState(1);
        };
        var stages=new List<object>();
        var started=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        string reason="",phase="Подготовка";
        object? info=null;
        JsonElement? summary=null;
        busy=true;scenarioCancel=cancel;laptopFile=null;saved=null;notebookArchive=null;archiveRequested=false;
        try {
            watchdog.Start();
            if(!await DrainInspector())throw new Stop("Закройте мониторинг и повторите запуск.");
            if(notebookGpuKey==null)throw new Stop("Сначала проверьте датчики CPU и GPU.");
            await ProbeNotebookDevice(notebookGpuKey,cancel.Token,plans[^1].GpuMode);
            info=await Task.Run(()=>ReadLaptop()).WaitAsync(TimeSpan.FromSeconds(35),cancel.Token);
            for(int i=0;i<plans.Length;i++){
                var plan=plans[i];
                cancel.Token.ThrowIfCancellationRequested();
                phase=plan.Kind.ToUpperInvariant();
                saved=null;
                Send(new{type="laptopStep",index=i,plan,at=0});
                await Run(plan,true,graphicsKey:plan.Kind=="gpu"?notebookGpuKey:null,boardReview:plan.LocalTask=="ports"?ports:null);
                cancel.Token.ThrowIfCancellationRequested();
                if(saved is not JsonElement report)throw new Stop("Нет отчёта этапа.");
                var stage=PagesJob.LaptopStage(report);
                stages.Add(stage);
                Send(new{type="laptopStage",stage});
                if(!NotebookChecks.Finished(plan,report)){
                    var why=report.GetProperty("reason").GetString();
                    throw new Stop(report.GetProperty("errors").GetInt64()>0?"Обнаружены ошибки проверки.":why??"Этап не завершён.");
                }
            }
        } catch(Exception e){
            reason=phase+" · "+(unplugged?"Отключено питание от сети.":cancel.IsCancellationRequested?"Проверка отменена.":e is Stop?e.Message:"Проверка прервана.");
        } finally {
            watchdog.Stop();StopWorker();saved=null;scenarioCancel=null;busy=false;
            if(info!=null&&stages.Count>0){
                summary=NotebookCard(info,manual,inspectionTests,stages,started,reason==""?"quick":"partial",false);
                laptopFile=JsonSerializer.SerializeToElement(new{schema="bb-laptop-local-1",summary,reason,complete=false},Wire.Opt);
            }
            if(!IsDisposed&&!updateCancel.IsCancellationRequested)
                Send(new{type="laptopEnd",quick=true,summary,reason,canSave=laptopFile.HasValue});
        }
    }
}
