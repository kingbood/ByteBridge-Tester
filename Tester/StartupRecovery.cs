namespace ByteBridge;

sealed partial class MainForm {
    TaskCompletionSource<int>? resumeChoice;
    string? resumeKind;
    bool restoredDraft;
    void RememberDraft(){
        if(OfflineProgress&&(launch.Pages??launch.Notebook) is {Buyer:false,History:false} job&&
            !ProgressStore.Remember(job,sourceBrowser))Send(new{type="saveWarning"});
    }
    sealed record Offer(Launch Start,string? Browser,string Kind,long Saved,object Card);
    List<Offer> Discover(){
        ProgressStore.Prune();
        var offers=new List<Offer>();
        void Add(Launch start,string? browser,string kind){
            var job=start.Pages??start.Notebook;
            var draft=job?.Id[..8];
            string scope=Wire.Hash((job?.Id??"local")+"/"+kind);
            if(kind=="laptop"){
                var book=ProgressStore.Read<BookPoint>(scope);
                if(book==null)return;
                var cycle=LaptopProgress.Open(book,start.Notebook,DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                if(cycle==null)return;
                double at=StageSeconds(cycle);
                if(cycle.Next==0&&at==0)return;
                offers.Add(new(start,browser,kind,cycle.Started,new{kind,draft,at,level=book.Plans[0].Level,
                    index=cycle.Next,total=book.Plans.Length,stage=cycle.Current?.Kind,seconds=cycle.Current?.Seconds}));
            }else{
                var cp=ProgressStore.Read<TestProgress>(scope);
                if(cp==null||cp.Plan.Kind!=kind||!cp.Plan.Valid()||!cp.Fresh(DateTimeOffset.UtcNow)||
                    cp.Seconds<=0||cp.Seconds>TestProgress.LastPoint(cp.Plan))return;
                offers.Add(new(start,browser,kind,cp.Written.ToUnixTimeMilliseconds(),new{kind,draft,at=cp.Seconds,cp.Plan.Seconds,cp.Plan.Level}));
            }
        }
        foreach(var kind in Plan.Options.Keys.Append("laptop"))
            try{Add(new Launch(null,null),null,kind);}catch{/* Ignore unusable checkpoints. */}
        foreach(var (start,data) in ProgressStore.Sellers())
            try{Add(start,data.Browser,(start.Pages??start.Notebook)!.Kind);}catch{/* One bad entry must not block startup. */}
        return offers.OrderByDescending(x=>x.Saved).ToList();
    }
    async Task OfferRecovery(){
        var offers=await Task.Run(Discover);
        if(offers.Count==0||IsDisposed)return;
        resumeChoice=new(TaskCreationOptions.RunContinuationsAsynchronously);
        using var onClose=updateCancel.Token.Register(()=>resumeChoice?.TrySetResult(-1));
        Send(new{type="resumeOffers",items=offers.Select(x=>x.Card)});
        int index=await resumeChoice.Task;
        resumeChoice=null;
        if(index<0||index>=offers.Count)return;
        var item=offers[index];
        launch=item.Start;
        resumeKind=item.Kind;
        restoredDraft=launch.Pages!=null||launch.Notebook!=null;
        sourceBrowser=item.Browser;
    }
}
