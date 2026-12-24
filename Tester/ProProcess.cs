using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace ByteBridge;

internal sealed class ProProcess : IProRuntime {
    public async Task<IDisposable> Enter(CancellationToken cancel)=>await ProRunGuard.Enter(cancel).ConfigureAwait(false);
    public SystemMemory Memory()=>SystemMemory.Read();

    static Process Child(string? graphicsKey){
        var psi=new ProcessStartInfo(Environment.ProcessPath!,"--worker"){
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,
            StandardInputEncoding=new UTF8Encoding(false),StandardOutputEncoding=Encoding.UTF8
        };
        psi.Environment.Remove(GpuSelection.EnvironmentKey);
        if(graphicsKey!=null)psi.Environment[GpuSelection.EnvironmentKey]=graphicsKey;
        return new Process{StartInfo=psi};
    }
    static void Kill(Process child){
        try{if(!child.HasExited)child.Kill(true);}catch(Exception){}
    }
    public async Task<ProAdapter[]> Inventory(CancellationToken cancel){
        using var child=Child(null);
        using var job=new Job();
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        deadline.CancelAfter(TimeSpan.FromSeconds(60));
        try{
            if(!child.Start())throw new Stop("Не удалось запустить опрос видеокарт.");
            job.Assign(child);
            using var stop=deadline.Token.Register(()=>Kill(child));
            child.StandardInput.WriteLine("graphicsInventory");
            child.StandardInput.Close();
            var line=await child.StandardOutput.ReadLineAsync(deadline.Token).ConfigureAwait(false);
            if(line==null||line.Length>1_000_000)throw new Stop("Не удалось подтвердить список видеокарт.");
            using var reply=JsonDocument.Parse(line);
            if(reply.RootElement.GetProperty("type").GetString()!="graphicsInventory")throw new Stop("Ошибка опроса видеокарт.");
            return reply.RootElement.GetProperty("devices").Deserialize<ProAdapter[]>(Wire.Opt)??[];
        }catch(OperationCanceledException) when(!cancel.IsCancellationRequested){throw new Stop("Истекло время опроса видеокарт.");}
        finally{Kill(child);}
    }
    public async Task<JsonElement> Run(ProTask task,Action<JsonElement> observe,CancellationToken cancel,ProStart? start){
        var plan=task.Plan;
        var ticket=ProRunGuard.Ticket();
        using var pipe=ProRunGuard.Channel(ticket);
        using var child=Child(task.GraphicsKey);
        using var job=new Job();
        var timer=Stopwatch.StartNew();
        bool loading=false;
        try{
            cancel.ThrowIfCancellationRequested();
            if(!child.Start())throw new Stop("Не удалось запустить процесс проверки.");
            job.Assign(child);
            using var stop=cancel.Register(()=>Kill(child));
            string command=Wire.Json(plan);
            if(plan.Kind=="gpu")command="automatic:pinned:"+task.GraphicsKey+":"+command;
            child.StandardInput.WriteLine("pro:"+ticket+":"+(start==null?"":"sync:")+command);
            if(start==null)child.StandardInput.Close();
            await ProRunGuard.Admit(pipe,child,cancel).ConfigureAwait(false);
            while(true){
                var line=await child.StandardOutput.ReadLineAsync(cancel).AsTask()
                    .WaitAsync(TimeSpan.FromSeconds(loading?5:45),cancel).ConfigureAwait(false);
                cancel.ThrowIfCancellationRequested();
                if(line==null||line.Length>(plan.Kind=="gpu"?32_000_000:8_000_000))
                    throw new Stop("Процесс диагностики завершился без полного отчёта.");
                if(timer.Elapsed.TotalSeconds>GpuTiming.Maximum(plan)+(plan.Kind=="gpu"?1020:300))
                    throw new Stop("Превышено время проверки.");
                using var packet=JsonDocument.Parse(line);
                var msg=packet.RootElement;
                var type=msg.GetProperty("type").GetString();
                if(type=="proReady"&&start!=null){
                    observe(msg);
                    var when=await start.Ready(task.Id,msg.GetProperty("warmup").GetDouble(),cancel).ConfigureAwait(false);
                    child.StandardInput.WriteLine(FormattableString.Invariant($"{start.Epoch} {when}"));
                    child.StandardInput.Close();
                    // Idle CPU packets may precede the GPU warm-up. The normal
                    // five-second watchdog resumes with the first timed sample.
                    loading=false;
                    continue;
                }
                if(type=="preview")continue;
                if(type=="problem")throw new Stop(msg.GetProperty("reason").GetString()??"Сбой процесса проверки.");
                if(type is "pick" or "serverAttach")throw new Stop("Не удалось однозначно выбрать локальное устройство.");
                if(type=="sample"){
                    loading=true;
                    if(plan.Kind=="gpu"&&msg.GetProperty("sample").TryGetProperty("temp",out var temp)&&temp.ValueKind==JsonValueKind.Number)
                        GpuThermals.CheckSupervisor(temp.GetDouble(),plan,dualCycle:msg.TryGetProperty("counters",out var c)&&
                            (c.TryGetProperty("apiDuration",out _)||c.TryGetProperty("handoff",out _)||
                            c.TryGetProperty("dualApi",out var dual)&&dual.GetDouble()==1));
                }
                observe(msg);
                if(type=="done")return msg.Clone();
            }
        }catch(TimeoutException){throw new Stop("Процесс перестал отвечать. Нагрузка остановлена.");}
        finally{
            Kill(child);
            try{await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);}
            catch(Exception){}
        }
    }
}
