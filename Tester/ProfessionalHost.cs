using System.Text.Json;

namespace ByteBridge;

// Local-only, separate from saved/returnLink, assignments and marketplace uploads.
sealed partial class MainForm {
    CancellationTokenSource? proCancel;
    ProRunner? proRunner;
    string? proLast;
    static string ProDirectory=>Path.Combine(Root,"Sessions");
    const int TemplateBytes=512*1024;
    void PostProfessional(object message){
        if(IsDisposed||updateCancel.IsCancellationRequested)return;
        if(!InvokeRequired){Send(message);return;}
        try{BeginInvoke((Action)(()=>{if(!IsDisposed&&!updateCancel.IsCancellationRequested)Send(message);}));}
        catch(InvalidOperationException) when(IsDisposed||Disposing||updateCancel.IsCancellationRequested){}
    }
    void RequireRights(IEnumerable<string> keys){
        var grant=account?.Current();
        long now=NowMs();
        if(grant==null||!AccountMode||keys.Any(k=>!grant.Has(k,now))){
            AccountChanged();
            throw new Stop("Нет подтверждённого доступа к выбранным функциям. Проверьте подключение аккаунта и активацию компьютера.");
        }
    }
    static string SessionFile(string? id){
        if(!Guid.TryParseExact(id,"N",out var guid))throw new Stop("Сессия не найдена.");
        string file=Path.Combine(ProDirectory,"pro-"+guid.ToString("N")+".json");
        if(!File.Exists(file)||(File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0)
            throw new Stop("Файл сессии недоступен.");
        return file;
    }
    static List<object> ProfessionalHistory(){
        var list=new List<object>();
        if(!Directory.Exists(ProDirectory))return list;
        foreach(var f in new DirectoryInfo(ProDirectory).EnumerateFiles("pro-*.json")
                .Where(f=>f.Name.Length==41).OrderByDescending(f=>f.LastWriteTimeUtc).Take(200)){
            string id=f.Name[4..^5];
            try{
                using var input=File.OpenRead(SessionFile(id));
                // Only read the metadata. Never load an entire 24-hour session to show the history.
                var buf=new byte[Math.Min(input.Length,32768)];
                int n=input.ReadAtLeast(buf,buf.Length,throwOnEndOfStream:false);
                var reader=new Utf8JsonReader(buf.AsSpan(0,n),false,default);
                var fields=new Dictionary<string,string?>();
                while(reader.Read()){
                    if(reader.TokenType!=JsonTokenType.PropertyName||reader.CurrentDepth!=1)continue;
                    var key=reader.GetString();
                    if(key is "results" or "suite")break;
                    if(key is "name" or "state" or "reason" or "started" or "format" or "sessionId"){
                        if(reader.Read()&&reader.TokenType==JsonTokenType.String)fields[key]=reader.GetString();
                    }
                }
                if(fields.GetValueOrDefault("format")!="ByteBridge.pro.v1"||fields.GetValueOrDefault("sessionId")!=id)continue;
                list.Add(new{id,name=fields.GetValueOrDefault("name")??"Проверка",started=fields.GetValueOrDefault("started")??f.LastWriteTimeUtc.ToString("O"),
                    state=fields.GetValueOrDefault("state")??"incomplete",reason=fields.GetValueOrDefault("reason")});
            }catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException or Stop){}
        }
        return list;
    }
    async Task RunProfessional(JsonElement request){
        ProSuite suite=ProRunner.Parse(request);
        var required=ProRunner.RequiredFeatures(suite).Distinct().ToArray();
        if(required.Length==0)throw new Stop("Неизвестный режим проверки.");
        RequireRights(required);
        using var lifetime=CancellationTokenSource.CreateLinkedTokenSource(updateCancel.Token);
        proCancel=lifetime;
        proLast=null;
        try{
            if(!await DrainInspector())throw new OperationCanceledException();
            lifetime.Token.ThrowIfCancellationRequested();
            RequireRights(required);
            var runner=new ProRunner(ProDirectory,PostProfessional);
            proRunner=runner;
            // Do not re-evaluate time-limited account rights between steps of an accepted run.
            var result=await Task.Run(()=>runner.Run(suite,lifetime.Token));
            proLast=result.GetProperty("sessionId").GetString();
            PostProfessional(new{type="proDone",state=result.GetProperty("state"),reason=result.GetProperty("reason"),report=result});
        }catch(OperationCanceledException){
            PostProfessional(new{type="proDone",state="cancelled",reason="Сессия остановлена. Доступны промежуточные данные."});
        }finally{proRunner=null;proCancel=null;}
    }
    async Task ProfessionalCommand(JsonElement m){
        string? action=m.GetProperty("action").GetString();
        busy=true;
        try{
            switch(action){
                case "proStart":await RunProfessional(m);break;
                case "proHistory":
                    PostProfessional(new{type="proHistory",reports=await Task.Run(ProfessionalHistory)});
                    break;
                case "proSave":{
                    string path=SessionFile(m.TryGetProperty("id",out var id)?id.GetString():proLast);
                    using var file=new SaveFileDialog {FileName="ByteBridge-"+Path.GetFileName(path),Filter="JSON|*.json",OverwritePrompt=true};
                    if(file.ShowDialog(this)!=DialogResult.OK)break;
                    await Task.Run(()=>ProHistory.Export(path,file.FileName));
                    PostProfessional(new{type="proSaved"});
                    break;
                }
                case "proCompare":{
                    RequireRights(["compare"]);
                    using var file=new OpenFileDialog {Filter="Отчёты ByteBridge|*.json",Multiselect=true,CheckFileExists=true};
                    if(file.ShowDialog(this)!=DialogResult.OK){PostProfessional(new{type="proCompare",cancelled=true});break;}
                    string[] paths=file.FileNames;
                    var reports=await Task.Run(()=>ComparisonData.Read(paths));
                    PostProfessional(new{type="proCompare",reports});
                    break;
                }
                case "proImport":
                case "proExport":{
                    bool import=action=="proImport";
                    using FileDialog file=import?new OpenFileDialog{CheckFileExists=true}:new SaveFileDialog{FileName="ByteBridge-scenario.json",OverwritePrompt=true};
                    file.Filter="JSON|*.json";
                    if(file.ShowDialog(this)!=DialogResult.OK)break;
                    JsonElement value;
                    if(import){
                        using var stream=File.OpenRead(file.FileName);
                        if(stream.Length>TemplateBytes)throw new Stop("Допустимый размер шаблона — до 512 КиБ.");
                        using var input=await JsonDocument.ParseAsync(stream,new JsonDocumentOptions{MaxDepth=16});
                        value=input.RootElement.Clone();
                    }else value=m.GetProperty("template");
                    var json=JsonSerializer.SerializeToUtf8Bytes(value);
                    if(json.Length>TemplateBytes)throw new Stop("Слишком большой шаблон.");
                    ProRunner.Parse(value,template:true);
                    if(import)PostProfessional(new{type="proImported",template=value});
                    else{
                        await File.WriteAllBytesAsync(file.FileName,json);
                        PostProfessional(new{type="proSaved"});
                    }
                    break;
                }
            }
        }catch(Exception ex) when(ex is not OutOfMemoryException){
            string reason=ex is Stop?ex.Message:ex is JsonException or InvalidDataException or FormatException or KeyNotFoundException?
                "Проверьте формат и параметры JSON.":ex is IOException or UnauthorizedAccessException?
                "Не удалось открыть или сохранить файл. Проверьте доступ и свободное место.":"Операция недоступна. "+ex.GetType().Name;
            PostProfessional(new{type=action=="proCompare"?"proCompare":"proDenied",reason});
        }finally{busy=false;}
    }
}
