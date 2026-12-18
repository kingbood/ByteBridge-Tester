namespace ByteBridge;

internal sealed partial class Worker {
    string? slot;
    bool restoring;
    void Attach(string identity){
        if(slot==null)return;
        var device=Wire.Hash(Wire.Json(new{r.Model,r.Vendor,r.UnitHash,identity,Environment.MachineName}));
        if(restoring){
            var old=ProgressStore.Read<TestProgress>(slot)??throw new Stop("Параметры задания не совпали. Начните новый тест.");
            old.Apply(r,device,DateTimeOffset.UtcNow);
        }
        double last=r.Elapsed;
        bool warned=false;
        r.Checkpoint=(seconds,disk)=>{
            if(seconds-last<15||seconds>TestProgress.LastPoint(r.Plan)||r.Samples.Count==0||!TestProgress.Safe(r))return;
            last=seconds;
            var cp=new TestProgress(r.Plan,device,r.Started,DateTimeOffset.UtcNow,seconds,r.Passes,r.Results,r.Samples.ToArray(),disk?.Save());
            if(!ProgressStore.Write(slot,cp)&&!warned){warned=true;Send(new{type="saveWarning"});}
        };
    }
}
sealed partial class MainForm {
    string Scope(string kind)=>Wire.Hash(((kind=="laptop"?launch.Notebook:launch.Pages)?.Id??"local")+"/"+kind);
    bool OfflineProgress=>assignment==null&&launch.Ticket==null&&!Slots.Portable;
    TestProgress? Pending(string kind){
        if(!OfflineProgress)return null;
        var data=ProgressStore.Read<TestProgress>(Scope(kind));
        return data!=null&&data.Plan.Valid()&&data.Plan.Kind==kind&&data.Fresh(DateTimeOffset.UtcNow)?data:null;
    }
    double StageSeconds(LaptopProgress? cycle){
        if(!OfflineProgress||cycle==null||cycle.Complete)return 0;
        var cp=ProgressStore.Read<TestProgress>(cycle.StageKey);
        return cp!=null&&cycle.CanResume(cp,DateTimeOffset.UtcNow)?cp.Seconds:0;
    }
    object[] AvailableProgress(){
        ProgressStore.Prune();
        return Plan.Options.Keys.Select(Pending).OfType<TestProgress>().Select(p=>(object)new{plan=p.Plan,at=p.Seconds}).ToArray();
    }
}
