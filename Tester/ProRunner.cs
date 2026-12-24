using System.Diagnostics;
using System.Text.Json;

namespace ByteBridge;

// One gate per repetition. Each engine supplies the preparation time it
// actually uses, including zero for CPU, RAM, VRAM and compute workloads.
internal sealed class ProStart(IEnumerable<string> ids,long epoch) {
    readonly HashSet<string> pending=new(ids);
    readonly TaskCompletionSource<long> release=new(TaskCreationOptions.RunContinuationsAsynchronously);
    double longest;
    public long Epoch=>epoch;
    void ReleaseIfReady(){
        if(pending.Count==0)
            release.TrySetResult(Stopwatch.GetTimestamp()+(long)((longest+.35)*Stopwatch.Frequency));
    }
    public void Withdraw(string id){
        lock(pending)if(pending.Remove(id))ReleaseIfReady();
    }
    public async Task<long> Ready(string id,double warmup,CancellationToken cancel){
        lock(pending){
            cancel.ThrowIfCancellationRequested();
            if(!double.IsFinite(warmup)||warmup<0||warmup>GpuTiming.MaxWarmupSec||!pending.Remove(id))
                throw new Stop("Некорректная подготовка к совместному запуску.");
            longest=Math.Max(longest,warmup);
            ReleaseIfReady();
        }
        var common=await release.Task.WaitAsync(TimeSpan.FromSeconds(45),cancel).ConfigureAwait(false);
        return common-(long)(warmup*Stopwatch.Frequency);
    }
}

internal interface IProRuntime {
    Task<IDisposable> Enter(CancellationToken cancel);
    SystemMemory Memory();
    Task<ProAdapter[]> Inventory(CancellationToken cancel);
    Task<JsonElement> Run(ProTask task,Action<JsonElement> observe,CancellationToken cancel,ProStart? start);
}

internal sealed partial class ProRunner {
    readonly string directory;
    readonly Action<object> notify;
    readonly IProRuntime runtime;
    readonly object gate=new();
    readonly Dictionary<string,CancellationTokenSource> active=[];
    readonly HashSet<string> disabled=[];
    readonly List<ProEntry> entries=[];
    readonly List<object> overlaps=[];
    readonly List<object> budgets=[];
    readonly List<string> limitations=[];
    readonly Stopwatch timer=new();
    readonly string sessionId=Guid.NewGuid().ToString("N");
    readonly ProHistory history;
    readonly SemaphoreSlim saving=new(1,1);
    ProSuite suite=null!;
    DateTimeOffset started;
    CancellationTokenSource session=null!;
    string? interruption;
    bool fault,unconfirmedOverlap;
    long epoch;
    int running;
    double Elapsed=>Math.Round(timer.Elapsed.TotalSeconds,3);

    public ProRunner(string directory,Action<object> send):this(directory,send,new ProProcess()){}
    internal ProRunner(string directory,Action<object> send,IProRuntime runtime){
        this.directory=directory;
        this.runtime=runtime;
        history=new ProHistory(directory,sessionId);
        var ui=SynchronizationContext.Current;
        notify=message=>{
            if(ui==null||SynchronizationContext.Current==ui)send(message);
            else ui.Post(_=>send(message),null);
        };
    }

    public bool Stop(string id){
        CancellationTokenSource? target;
        lock(gate){
            if(!active.TryGetValue(id,out target))return false;
            disabled.Add(id);
        }
        try{target.Cancel();}catch(ObjectDisposedException){}
        return true;
    }
    void Abort(string reason,bool error=false){
        lock(gate){
            interruption??=reason;
            fault|=error;
        }
        session.Cancel();
    }

    JsonElement Snapshot(string state,string reason,bool final=false){
        object[] results,windows,resources;
        string[] warnings;
        lock(gate){
            results=entries.Select(e=>e.Freeze()).ToArray();
            windows=overlaps.ToArray();
            resources=budgets.ToArray();
            warnings=limitations.ToArray();
        }
        return JsonSerializer.SerializeToElement(new{
            format="ByteBridge.pro.v1",build=Slots.Current,sessionId,suite.Mode,suite.Name,state,reason,started,
            finished=final?DateTimeOffset.UtcNow:(DateTimeOffset?)null,updated=DateTimeOffset.UtcNow,
            plannedSeconds=suite.Duration,elapsedSeconds=Elapsed,suite,limitations=warnings,
            results,overlaps=windows,budgets=resources
        },Wire.Opt);
    }
    async Task Flush(){
        await saving.WaitAsync().ConfigureAwait(false);
        try{
            history.Save(Snapshot("incomplete","Сохранена незавершённая сессия. Автоматический перезапуск отключён."),false);
        }finally{saving.Release();}
    }
    async Task Checkpoint(CancellationToken token){
        using var schedule=new PeriodicTimer(TimeSpan.FromSeconds(5));
        try{while(await schedule.WaitForNextTickAsync(token).ConfigureAwait(false))await Flush().ConfigureAwait(false);}
        catch(OperationCanceledException) when(token.IsCancellationRequested){}
        catch(Exception){Abort("Ошибка записи промежуточного отчёта. Проверьте свободное место.");}
    }
    static bool Positive(JsonElement obj,string key)=>obj.TryGetProperty(key,out var v)&&v.TryGetDouble(out double n)&&n>0;
    static readonly string[] Deviations=["localErrors","ramErrors","cpuErrors","vramErrors","computeErrors",
        "integerErrors","gpuPreflightErrors","dxErrors","glErrors","gfxErrors"];
    void Observe(ProEntry entry,RunJournal log,JsonElement msg){
        if(msg.GetProperty("type").GetString()=="proReady"){
            notify(new{type="proWaiting",entry.Task.Id,elapsedSeconds=Elapsed});
            return;
        }
        log.Observe(msg);
        var type=msg.GetProperty("type").GetString();
        if(type=="identified"){
            notify(new{type="proIdentified",entry.Task.Id,model=msg.GetProperty("model").GetString(),facts=msg.GetProperty("facts").Clone()});
            return;
        }
        if(type!="sample")return;
        var sample=msg.GetProperty("sample").Clone();
        var point=sample.Deserialize<Sample>(Wire.Opt)??throw new Stop("Некорректный замер.");
        var counters=msg.GetProperty("counters").Clone();
        double elapsedSeconds=Elapsed;
        lock(gate){
            entry.LastSample=sample;entry.Counters=counters;
            if(counters.TryGetProperty("proClockSec",out var clock)&&counters.TryGetProperty("proWarmupSec",out var warm))
                entry.Activity.Anchor(clock.GetDouble(),warm.GetDouble(),entry.Task.Plan.Seconds);
            entry.Activity.Observe(point,elapsedSeconds);
        }
        notify(new{type="proSample",entry.Task.Id,sample,counters,elapsedSeconds,activeSeconds=entry.Activity.Total});
        if(suite.StopOnError&&Deviations.Any(k=>Positive(counters,k)))
            Abort("Зафиксирована ошибка. Сработала остановка при ошибке.",true);
    }
    async Task RunOne(ProEntry entry,CancellationTokenSource cancel,ProStart? start){
        var task=entry.Task;
        using var log=new RunJournal(directory,task.Plan);
        string state="incomplete",reason="Нет полного отчёта процесса.";
        JsonElement? report=null;
        try{
            notify(entry.Event(Elapsed));
            var msg=await runtime.Run(task,m=>Observe(entry,log,m),cancel.Token,start).ConfigureAwait(false);
            var result=msg.GetProperty("report");
            report=result;
            reason=result.GetProperty("reason").GetString()??reason;
            var raw=result.GetProperty("state").GetString();
            var counters=result.GetProperty("results");
            bool error=raw=="fault"||Positive(result,"errors")||Deviations.Any(k=>Positive(counters,k));
            state=error?"fault":raw is "diagnostic" or "completed"?"completed":"incomplete";
            // A protection stop, a failed process or a device loss must not
            // turn into an automatic retry, regardless of StopOnError.
            if(raw=="incomplete"||msg.TryGetProperty("protection",out var p)&&p.ValueKind==JsonValueKind.True||
                Positive(counters,"displayResets")||Positive(counters,"wheaEvents")||counters.TryGetProperty("dxHresult",out _))
                Abort(reason,error);
            else if(error&&suite.StopOnError)Abort(reason,true);
        }catch(Exception e){
            if(cancel.IsCancellationRequested){
                state="cancelled";
                lock(gate)reason=disabled.Contains(task.Id)?"Проверка остановлена отдельно.":interruption??"Сессия остановлена.";
            }else{
                reason=e is Stop?e.Message:"Процесс проверки прерван. "+e.GetType().Name;
                Abort(reason);
            }
            if(log.Recover(reason,null) is Report partial)report=JsonSerializer.SerializeToElement(partial,Wire.Opt);
            log.Interrupt(reason);
        }finally{
            start?.Withdraw(task.Id);
            lock(gate)active.Remove(task.Id);
            cancel.Dispose();
        }
        var end=DateTimeOffset.UtcNow;
        (JsonElement Summary,string Trace)? saved=null;
        if(report is JsonElement packet){
            try{saved=history.SaveReport(entry.Index,packet);}
            catch(Exception){state="incomplete";reason="Не удалось сохранить отчёт задачи.";Abort(reason);}
        }
        lock(gate){
            entry.State=state;entry.Reason=reason;entry.Finished=end;
            entry.Report=saved?.Summary;entry.Trace=saved?.Trace;
            fault|=state=="fault";
        }
        notify(entry.Event(Elapsed));
    }
    async Task Group(ProGroup group,int number,int cycle,int repeat,ProAdapter[] devices){
        List<(ProEntry Entry,CancellationTokenSource Cancel)> jobs=[];
        lock(gate){
            var approved=group.Tasks.Where(t=>!disabled.Contains(t.Id)).ToArray();
            if(approved.Length==0)return;
            var budget=Budget(group with{Tasks=approved},devices,runtime.Memory());
            budgets.Add(new{group=number,cycle,repeat,budget});
            foreach(var task in approved){
                var cancel=CancellationTokenSource.CreateLinkedTokenSource(session.Token);
                active.Add(task.Id,cancel);
                var entry=new ProEntry(task,number,cycle,repeat,entries.Count);
                entries.Add(entry);
                jobs.Add((entry,cancel));
            }
        }
        // Each task creates a separate process and kill-on-close Windows job.
        // Do not block a UI thread on Start(), I/O, report serialization or exit.
        var start=jobs.Count>1?new ProStart(jobs.Select(j=>j.Entry.Task.Id),epoch):null;
        await Task.WhenAll(jobs.Select(j=>Task.Run(()=>RunOne(j.Entry,j.Cancel,start)))).ConfigureAwait(false);
        lock(gate){
            if(group.Tasks.Length>1){
                double seconds=jobs.Count==group.Tasks.Length?ProActivity.Common(jobs.Select(j=>j.Entry.Activity.Intervals)):0;
                double? windowSeconds=jobs.Count==group.Tasks.Length&&jobs.All(j=>j.Entry.Activity.Windows.Length>0)
                    ?ProActivity.Common(jobs.Select(j=>j.Entry.Activity.Windows)):null;
                overlaps.Add(new{group=number,cycle,repeat,seconds,windowSeconds});
                if(seconds<=0&&!unconfirmedOverlap){
                    unconfirmedOverlap=true;
                    limitations.Add("В одной или нескольких группах не подтверждено пересечение активных интервалов всех задач. Нулевое пересечение не подтверждает совместную нагрузку.");
                }
            }
        }
        await Flush().ConfigureAwait(false);
    }

    public async Task<JsonElement> Run(ProSuite input,CancellationToken cancel){
        Check(Interlocked.Exchange(ref running,1)==0,"Сеанс уже использован.");
        using var guard=await runtime.Enter(cancel).ConfigureAwait(false);
        var devices=input.Groups.Any(g=>g.Tasks.Any(t=>t.Plan.Kind=="gpu"))?
            await runtime.Inventory(cancel).ConfigureAwait(false):[];
        suite=Bind(input,devices);
        var memory=runtime.Memory();
        foreach(var group in suite.Groups)Budget(group,devices,memory);
        if(suite.Groups.Any(g=>g.Tasks.Length>1)){
            limitations.Add("Задачи делят память, вычислительные ресурсы и пропускную способность. Полная загрузка каждого компонента не гарантируется.");
            limitations.Add("Ошибка при совместной нагрузке не указывает однозначно на виновный компонент.");
        }
        if(devices.Any(d=>d.Integrated&&suite.Groups.Any(g=>g.Tasks.Any(t=>t.GraphicsKey==d.Key))))
            limitations.Add("Встроенная графика использует общую ОЗУ и тепловой пакет процессора.");
        limitations.Add("Подтверждённое время считается между соседними замерами нагрузки. Прогрев GPU, паузы, разрывы телеметрии и интервалы дольше трёх секунд исключены.");
        limitations.Add("Локальная диагностика. Паспорт маркетплейса не создаётся.");
        using var deadline=new CancellationTokenSource(TimeSpan.FromHours(24));
        using var lifetime=CancellationTokenSource.CreateLinkedTokenSource(cancel,deadline.Token);
        session=lifetime;
        using var writes=new CancellationTokenSource();
        started=DateTimeOffset.UtcNow;
        epoch=Stopwatch.GetTimestamp();
        timer.Start();
        await Flush().ConfigureAwait(false);
        notify(new{type="proStarted",sessionId,suite.Mode,suite.Name,started,plannedSeconds=suite.Duration,duration=suite.Duration});
        var checkpoints=Checkpoint(writes.Token);
        try{
            for(int cycle=1;cycle<=suite.Cycles;cycle++){
                for(int i=0;i<suite.Groups.Length;i++){
                    var group=suite.Groups[i];
                    for(int repeat=1;repeat<=group.Repeat;repeat++){
                        session.Token.ThrowIfCancellationRequested();
                        await Group(group,i+1,cycle,repeat,devices).ConfigureAwait(false);
                        lock(gate){
                            if(disabled.Count>0&&suite.Groups.All(g=>g.Tasks.All(t=>disabled.Contains(t.Id))))session.Cancel();
                        }
                        session.Token.ThrowIfCancellationRequested();
                        if(group.PauseSeconds>0&&(group.Cooldown||cycle<suite.Cycles||i+1<suite.Groups.Length||repeat<group.Repeat)){
                            notify(new{type="proRest",seconds=group.PauseSeconds,group.Cooldown,elapsedSeconds=Elapsed});
                            await Task.Delay(TimeSpan.FromSeconds(group.PauseSeconds),session.Token).ConfigureAwait(false);
                        }
                    }
                }
            }
        }catch(OperationCanceledException) when(session.IsCancellationRequested){}
        catch(Exception e){Abort(e is Stop?e.Message:"Сбой координатора. "+e.GetType().Name);}
        finally{
            writes.Cancel();
            await checkpoints.ConfigureAwait(false);
            timer.Stop();
        }
        bool manual=cancel.IsCancellationRequested||disabled.Count>0;
        var state=deadline.IsCancellationRequested?"incomplete":fault?"fault":interruption!=null?"incomplete":
            manual?"cancelled":entries.All(e=>e.State=="completed")?"completed":"incomplete";
        var reason=interruption??(deadline.IsCancellationRequested?"Достигнут предел 24 часа.":
            manual?"Остановлено пользователем. Сохранены доступные результаты.":fault?"Есть ошибки в отдельных задачах.":
            state=="completed"&&unconfirmedOverlap?"Отдельные проверки завершены. Совместная нагрузка подтверждена не во всех группах.":
            state=="completed"?"Проверки завершены.":"Проверки выполнены не полностью.");
        var final=Snapshot(state,reason,true);
        history.Save(final,true);
        return final;
    }
}
