using System.Text.Json;

namespace ByteBridge;

sealed partial class MainForm {
    CancellationTokenSource? historySend;
    bool archiveRequested;
    PagesJob? notebookArchive;
    async Task SaveToHistory(JsonElement report,PagesJob? notebook=null){
        if(!LocalOnly||IsDisposed||updateCancel.IsCancellationRequested)return;
        historySend?.Cancel();
        using var lifetime=CancellationTokenSource.CreateLinkedTokenSource(updateCancel.Token);
        historySend=lifetime;
        bool stored=false;
        try{
            PagesJob job;
            string link;
            if(notebook!=null){
                job=notebook;
                link=job.LaptopLink(report);
            }else{
                var plan=report.GetProperty("plan").Deserialize<Plan>(Wire.Opt);
                if(plan==null||plan.Level==0||plan.Scenario||plan.DxProbe||!plan.Valid())return;
                job=PagesJob.ForHistory(plan.Kind);
                link=job.ReturnLink(report);
            }
            string message=notebook==null?"transfer":"laptopHistory";
            Send(new{type=message,state="archiving"});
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
                    Send(new{type=notebook==null?"transfer":"laptopHistory",state=stored?"archived":"archiveRetry"});
            }
        }
    }
}
