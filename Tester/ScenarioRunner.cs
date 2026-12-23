using System.Text.Json;
namespace ByteBridge;

sealed partial class MainForm {
    CancellationTokenSource? scenarioCancel;
    JsonElement? scenarioFile;
    readonly List<JsonElement> scenarioReports=[];
    async Task StartScenario(JsonElement request) {
        if(!CanUseScenario()){
            AccountChanged();
            Send(new{type="scenarioDenied"});
            return;
        }
        var scenario=TestScenario.Parse(request,LocalOnly&&assignment==null);
        if(scenario==null){
            Send(new{type="problem",reason="Проверьте этапы сценария, доступные инструкции CPU и длительность до 60 минут."});
            return;
        }
        using var cancel=CancellationTokenSource.CreateLinkedTokenSource(updateCancel.Token);
        busy=true;scenarioCancel=cancel;
        scenarioReports.Clear();scenarioFile=null;saved=null;returnLink=null;
        var started=DateTimeOffset.UtcNow;
        string state="incomplete";
        string reason="Сценарий прерван. Остальные этапы не запускались.";
        try {
            if(!await DrainInspector())throw new OperationCanceledException();
            bool done=await scenario.Execute(async (index,plan)=>{
                saved=null;
                Send(new{type="scenarioStep",index,plan});
                await Run(plan);
                cancel.Token.ThrowIfCancellationRequested();
                if(saved is not JsonElement report)throw new Stop("Диагностика прервалась без отчёта.");
                scenarioReports.Add(report);
                Send(new{type="scenarioResult",index,report,passed=TestScenario.Passed(plan,report)});
                return report;
            },async (index,seconds,token)=>{
                Send(new{type="scenarioRest",index,seconds});
                await Task.Delay(TimeSpan.FromSeconds(seconds),token);
            },cancel.Token);
            if(done) {state="completed";reason="Все этапы завершены. Подробности и ограничения указаны в отчётах.";}
            else if(scenarioReports.Count==scenario.Plans.Count&&scenarioReports.Select((s,i)=>
                TestScenario.Passed(scenario.Plans[i],s)||Laptop.FinishedWithFindings(scenario.Plans[i],s)).All(x=>x)){
                state="fault";reason="Все этапы выполнены. Есть ошибки или предупреждения. Сохраните JSON с результатами.";
            }
            else if(saved is JsonElement last) {
                if(last.GetProperty("state").GetString() is "completed" or "diagnostic")
                    reason="Обнаружено предупреждение оборудования. Следующие этапы заблокированы.";
                else reason=last.GetProperty("reason").GetString()??reason;
            }
        } catch(Exception) when(cancel.IsCancellationRequested||IsDisposed) {
            state="cancelled";reason="Проверка остановлена вручную. Сохранены результаты законченных этапов.";
        } catch(Exception e) {
            reason=e is Stop?e.Message:"Проверка прервана. "+e.GetType().Name;
        } finally {
            StopWorker();scenarioCancel=null;busy=false;
        }
        if(IsDisposed||updateCancel.IsCancellationRequested)return;
        var finished=DateTimeOffset.UtcNow;
        scenarioFile=JsonSerializer.SerializeToElement(new{
            format="ByteBridge.local-scenario.v1",build=Slots.Current,started,finished,state,reason,
            scenario.Plans,scenario.RestSeconds,reports=scenarioReports
        },Wire.Opt);
        Send(new{type="scenarioDone",state,reason});
    }
}
