using System.Text.Json;

namespace ByteBridge;

sealed partial class MainForm {
    CancellationTokenSource? historySend;
    bool archiveRequested;
    async Task SaveToHistory(JsonElement report){
        if(!LocalOnly||IsDisposed||updateCancel.IsCancellationRequested)return;
        historySend?.Cancel();
        using var lifetime=CancellationTokenSource.CreateLinkedTokenSource(updateCancel.Token);
        historySend=lifetime;
        bool stored=false;
        try{
            var plan=report.GetProperty("plan").Deserialize<Plan>(Wire.Opt);
            if(plan==null||plan.Level==0||plan.Scenario||plan.DxProbe||!plan.Valid())return;
            var job=PagesJob.ForHistory(plan.Kind);
            var link=job.ReturnLink(report);
            Send(new{type="transfer",state="archiving"});
            // The browser receives a short-lived capability. Only the local listener serves the encrypted summary.
            var transfer=TabReturn.SendAsync(job,link,lifetime.Token,card=>{
                stored=card.TryGetProperty("stored",out var ok)&&ok.ValueKind==JsonValueKind.True;
            },RememberBrowser);
            string? family=sourceBrowser;
            if(family==null){
                try{family=File.ReadAllText(Preference);}catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){}
            }
            if(!transfer.IsCompleted&&!LaunchIn(family??"По умолчанию",job.HistoryUrl))lifetime.Cancel();
            await transfer;
        }catch(Exception ex) when(ex is not OutOfMemoryException){
            // Preserve the completed result and the JSON export if the browser is unavailable.
        }finally{
            if(historySend==lifetime){
                historySend=null;
                if(!IsDisposed&&!updateCancel.IsCancellationRequested)
                    Send(new{type="transfer",state=stored?"archived":"archiveRetry"});
            }
        }
    }
}
