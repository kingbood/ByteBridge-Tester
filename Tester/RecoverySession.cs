namespace ByteBridge;

internal sealed partial class Worker {
    string? slot;
    bool restoring,online;
    bool gpuCheckpointRevoked;
    // A user can close a still-running test after an error. Revoke the
    // pre-error save as soon as the monitor sees it, even after LastPoint.
    void RevokeFaultyGpuCheckpoint(Report current){
        if(slot==null||gpuCheckpointRevoked||r.Checkpoint==null||r.Plan.Kind!="gpu"||!TestProgress.GpuFault(current))return;
        gpuCheckpointRevoked=true;
        ProgressStore.Clear(slot);
    }
    void Attach(string identity){
        if(slot==null)return;
        var device=Wire.Hash(Wire.Json(new{r.Model,r.Vendor,r.UnitHash,identity,Environment.MachineName}));
        if(restoring){
            var old=ProgressStore.Read<TestProgress>(slot)??throw new Stop("Параметры задания не совпали. Начните новый тест.");
            old.Apply(r,device,DateTimeOffset.UtcNow);
        }
        if(online){
            // Wait before starting the timer or any workload. Never block a running thermal controller.
            Send(new{type="serverAttach",binding=Wire.Hash(Wire.Json(new{device,r.Plan,slot})),
                deviceStamp=Bridge.DeviceStamp(r)});
            if(Input.ReadLine()!="ready")throw new Stop("Сервер не подтвердил задание.");
        }
        double last=r.Elapsed;
        bool warned=false;
        r.Checkpoint=(seconds,disk)=>{
            RevokeFaultyGpuCheckpoint(r);
            if(gpuCheckpointRevoked)return;
            if(seconds-last<15||seconds>TestProgress.LastPoint(r.Plan,GpuTiming.Warmup(r))||r.Samples.Count==0||!TestProgress.Safe(r))return;
            // Never replace a resumable save with a tail that the server
            // cannot reconcile after a network outage or a process crash.
            if(online){
                var ack=ProgressStore.Read<Bridge.Confirmed>(slot+"/ack");
                if(ack==null||seconds-ack.Seconds>(r.Plan.Kind is "ssd" or "hdd"&&r.Plan.Level==3?60:19.9))return;
            }
            last=seconds;
            var cp=new TestProgress(r.Plan,device,r.Started,DateTimeOffset.UtcNow,seconds,r.Passes,r.Results,r.Samples.ToArray(),disk?.Save());
            if(!ProgressStore.Write(slot,cp)&&!warned){warned=true;Send(new{type="saveWarning"});}
        };
    }
}
sealed partial class MainForm {
    bool restoredServer;
    bool ServerProgress=>assignment?.Live==true&&!Slots.Portable;
    string Scope(string kind)=>ServerProgress?Bridge.Scope(assignment!,bridge.Origin):Wire.Hash(((kind=="laptop"?launch.Notebook:launch.Pages)?.Id??"local")+"/"+kind);
    bool OfflineProgress=>assignment==null&&launch.Ticket==null&&!Slots.Portable;
    TestProgress? Pending(string kind){
        if(!OfflineProgress&&(!ServerProgress||assignment?.Kind!=kind))return null;
        var data=ProgressStore.Read<TestProgress>(Scope(kind));
        return data!=null&&data.WithinWindow()&&data.Plan.Kind==kind&&data.Fresh(DateTimeOffset.UtcNow)?data:null;
    }
    TestProgress? StageCheckpoint(LaptopProgress? cycle){
        if(!OfflineProgress||cycle==null||cycle.Complete)return null;
        var cp=ProgressStore.Read<TestProgress>(cycle.StageKey);
        return cp!=null&&cycle.CanResume(cp,DateTimeOffset.UtcNow)?cp:null;
    }
    object[] AvailableProgress(){
        ProgressStore.Prune();
        return Plan.Options.Keys.Select(Pending).OfType<TestProgress>().Select(p=>(object)new{plan=p.Plan,at=p.Seconds,dxWarmupSec=p.Values.GetValueOrDefault("dxWarmupSec")}).ToArray();
    }
}
