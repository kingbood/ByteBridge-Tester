using System.Diagnostics;
using System.Net.Http;
using System.Net.Http.Json;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

[assembly:DefaultDllImportSearchPaths(DllImportSearchPath.System32|DllImportSearchPath.AssemblyDirectory)]
namespace ByteBridge;

static class Program {
    // WebView may be unavailable, so startup help must not depend on HTML.
    internal static void StartupHelp(string message,string code,string steps) {
        using var form=new Form { Text="ByteBridge · "+code, StartPosition=FormStartPosition.CenterScreen,
            AutoSize=true, AutoSizeMode=AutoSizeMode.GrowAndShrink, Padding=new Padding(20),
            FormBorderStyle=FormBorderStyle.FixedDialog, MaximizeBox=false, MinimizeBox=false };
        var panel=new FlowLayoutPanel {AutoSize=true,FlowDirection=FlowDirection.TopDown,WrapContents=false};
        panel.Controls.Add(new Label {AutoSize=true,Text=message});
        var link=new LinkLabel {AutoSize=true,Text="Что делать дальше, смотрите в инструкции.",LinkColor=Color.FromArgb(18,99,187)};
        link.LinkArea=new LinkArea(link.Text.IndexOf("инструкции",StringComparison.Ordinal),"инструкции".Length);
        link.LinkClicked+=(_,_)=>MessageBox.Show(form,steps,"ByteBridge · "+code);
        panel.Controls.Add(link);
        var close=new Button {Text="Закрыть",AutoSize=true,DialogResult=DialogResult.Cancel};
        panel.Controls.Add(close);
        form.CancelButton=close;
        form.Controls.Add(panel);
        form.ShowDialog();
    }
    // WebView2 cannot attach a controller to an already open profile
    // with a different process DPI mode (0x8007139F). Activation requires
    // both windows to be alive until the new page acknowledges readiness.
    // Reuse the running tester's mode for this process only. No profile
    // copies, settings reset or change to the signed update handshake.
    [DllImport("user32.dll")]
    static extern nint GetWindowDpiAwarenessContext(nint window);
    [DllImport("user32.dll")]
    static extern bool AreDpiAwarenessContextsEqual(nint first,nint second);
    static bool SharedSystemDpi(){
        if(!OperatingSystem.IsWindowsVersionAtLeast(10,0,14393))return false;
        using var self=Process.GetCurrentProcess();
        Process[] peers;
        try{peers=Process.GetProcessesByName(self.ProcessName);}
        catch(Exception e) when(e is InvalidOperationException or System.ComponentModel.Win32Exception){return false;}
        try{
            foreach(var peer in peers){
                try{
                    if(peer.Id==self.Id || peer.SessionId!=self.SessionId)continue;
                    var host=peer.MainWindowHandle;
                    if(host!=0 && AreDpiAwarenessContextsEqual(GetWindowDpiAwarenessContext(host),-2))
                        return true; // DPI_AWARENESS_CONTEXT_SYSTEM_AWARE
                }catch(Exception e) when(e is InvalidOperationException or System.ComponentModel.Win32Exception){}
            }
            return false;
        }finally{foreach(var peer in peers)peer.Dispose();}
    }
    [STAThread] static void Main(string[] args) {
        Directory.SetCurrentDirectory(AppContext.BaseDirectory);
        if(args is ["--configure-hardware"]&&!Slots.Portable){
            Environment.ExitCode=HardwareProvision.Ensure().GetAwaiter().GetResult();
            return;
        }
        if(args is ["--hardware-service"]){HardwareBridge.Host();return;}
        if(args is ["--inspect"]) {Inspector.Run();return;}
        if(args is ["--worker"]) {Worker.MainLoop();return;}
        Environment.SetEnvironmentVariable(GpuSelection.EnvironmentKey,null);
        if(SharedSystemDpi()){
            Application.SetHighDpiMode(HighDpiMode.SystemAware);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
        }else ApplicationConfiguration.Initialize();
        // This local shortcut opens a tab only. It never accepts a job, starts
        // a test or transfers parameters from a listing to an elevated process.
        if((args is ["--local-storage", "ssd" or "hdd"] or ["--local-ram","ram"] or ["--local-cpu","cpu"])&&SensorAccess.Elevated()){
            Application.Run(new MainForm(new Launch(null,null),args[1]));
            return;
        }
        if(Slots.Portable&&args.Length!=0&&args is not ["--sensor-restart",_])return;
        try {
            if(args is ["--sensor-restart",var key]){MainForm.OpenSensorRestart(key);return;}
            if(Slots.RouteProtocol(args,out bool useInstaller))return;
            var launch=Launch.Parse(args);
            if(Slots.Portable||useInstaller||!Slots.Dispatch())Application.Run(new MainForm(launch));
        }
        catch(ArgumentException) {if(Environment.GetEnvironmentVariable("BB_START_TOKEN")!=null)return;StartupHelp("Ссылка не распознана.", "BB-LINK","1. Откройте исходное объявление или заказ.\n2. Нажмите «Проверить» и разрешите браузеру открыть ByteBridge.\n3. Если ошибка повторяется, обновите тестер с сайта и запросите новое задание. Не пересылайте ссылки на проверку.");}
    }
}
sealed record Assignment(string Job,string Challenge,string Kind,int Seconds,string Listing,bool Live=false,string Purpose="sale",Plan? SellerPlan=null);
sealed partial class Bridge : IDisposable {
    readonly HttpClient client;
    readonly ECDsa key=ECDsa.Create(ECCurve.NamedCurves.nistP256);
    public string Origin=>client.BaseAddress!.GetLeftPart(UriPartial.Authority);
    public Bridge() {
        var value=Assembly.GetExecutingAssembly().GetCustomAttributes<AssemblyMetadataAttribute>().Single(x=>x.Key=="BridgeOrigin").Value!;
        var url=new Uri(value,UriKind.Absolute);
        if((url.Scheme!="https"&&value!="http://127.0.0.1:39141/")||url.UserInfo!=""||url.Query!=""||url.Fragment!=""||!value.EndsWith('/'))
            throw new InvalidOperationException("Неверный адрес службы");
        client=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false}){BaseAddress=url,Timeout=TimeSpan.FromSeconds(15),MaxResponseContentBufferSize=65536};
    }
    public async Task<Assignment> Claim(string ticket) {
        using var resp=await client.PostAsJsonAsync("v1/claim",new{ticket,deviceProof=1,windows=Environment.OSVersion.Version.ToString(),build=Assembly.GetExecutingAssembly().GetName().Version!.ToString(3),publicKey=Convert.ToBase64String(key.ExportSubjectPublicKeyInfo())});
        if(resp.StatusCode!=System.Net.HttpStatusCode.OK) throw new Stop("Билет не принят или истёк. Запросите проверку повторно.");
        var a=await resp.Content.ReadFromJsonAsync<Assignment>();
        if(a==null||a.Kind==null||!Plan.Levels.TryGetValue(a.Kind,out var levels)||
            (!new Plan(a.Kind,a.Seconds).Valid()&&!levels.Contains(a.Seconds))||
            a.SellerPlan!=null&&(!a.SellerPlan.Valid()||a.SellerPlan.Kind!=a.Kind||a.SellerPlan.Scenario||a.SellerPlan.DxProbe||a.SellerPlan.LocalSensors||a.SellerPlan.Extended)||a.Challenge?.Length!=64||a.Job?.Length!=36||string.IsNullOrEmpty(a.Listing)) throw new Stop("Сервер вернул неизвестный профиль.");
        return a;
    }
    internal sealed record Ack(string Nonce);
    Task<string>? pending;
    int seq;
    double next;
    readonly List<JsonElement> batch=[];
    async Task<string> Checkpoint(Assignment a,int index,JsonElement[] samples,Task<string>? previous) {
        try {
            string nonce=previous==null?a.Challenge:await previous;
            if(nonce.Length!=64)return "";
            var bytes=JsonSerializer.SerializeToUtf8Bytes(new{a.Job,seq=index,nonce,samples,binding,unitBinding},Wire.Opt);
            var signature=key.SignData(bytes,HashAlgorithmName.SHA256,DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
            using var response=await client.PostAsJsonAsync("v1/checkpoint",new {payload=Convert.ToBase64String(bytes),signature=Convert.ToBase64String(signature)});
            if(!response.IsSuccessStatusCode)return "";
            var ack=(await response.Content.ReadFromJsonAsync<Ack>())?.Nonce;
            if(ack?.Length!=64)return "";
            if(binding!=null&&!Mark(a,samples[^1].GetProperty("sec").GetDouble()))return "";
            return ack;
        } catch {return "";}
    }
    // Never block the thermal controller on a network round trip.
    public void Observe(Assignment a,JsonElement sample) {
        if(!a.Live)return;
        if(Lost)
            throw new Stop("Пропала связь с сервером. Восстановите интернет и снова откройте тестер.");
        batch.Add(sample.Clone());
        var sec=sample.GetProperty("sec").GetDouble();
        if(sec<next)return;
        next=sec+15;
        pending=Checkpoint(a,seq++,batch.ToArray(),pending);
        batch.Clear();
    }
    public string? Receipt {get;private set;}
    public JsonElement? PassportFace {get;private set;}
    public async Task<JsonElement?> Submit(Assignment a,JsonElement report) {
        var last=pending==null?a.Challenge:await pending;
        if(Lost)throw new Stop("Сервер не подтвердил контрольный замер. Снова откройте тестер для продолжения.");
        // Detailed processor-group identifiers and per-thread measurements
        // stay on this machine. Only aggregate coverage is needed online.
        if(report.TryGetProperty("cpuCores",out _))
            report=JsonSerializer.SerializeToElement(report.EnumerateObject().Where(p=>p.Name!="cpuCores")
                .ToDictionary(p=>p.Name,p=>p.Value),Wire.Opt);
        var data=JsonSerializer.SerializeToUtf8Bytes(new{a.Job,a.Challenge,report,last,seq},Wire.Opt);
        var signature=key.SignData(data,HashAlgorithmName.SHA256,DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        using var resp=await client.PostAsJsonAsync("v1/reports",new{payload=Convert.ToBase64String(data),signature=Convert.ToBase64String(signature)});
        if(resp.StatusCode!=System.Net.HttpStatusCode.Created) throw new Stop("Сервер не подтвердил приём отчёта.");
        var body=await resp.Content.ReadFromJsonAsync<JsonElement>();
        if(a.Purpose=="sale"&&a.Live&&report.GetProperty("state").GetString()=="completed"&&
           body.TryGetProperty("state",out var accepted)&&accepted.GetString()=="completed"&&
           body.TryGetProperty("id",out var receipt)&&Guid.TryParseExact(receipt.GetString(),"D",out var id))
        {
            Receipt=id.ToString("D");
            if(body.TryGetProperty("face",out var face)&&face.ValueKind==JsonValueKind.Object)PassportFace=face;
        }
        if(a.Purpose=="recheck"){
            if(body.TryGetProperty("card",out var card))return card;
        }
        return null;
    }
    public void Dispose(){client.Dispose();key.Dispose();}
}

sealed partial class MainForm : Form {
    const string Home="https://tester.bytebridge.invalid/index.html";
    readonly WebView2 web=new(){Dock=DockStyle.Fill};
    readonly Bridge bridge=new();
    Launch launch;
    Assignment? assignment;
    bool Buyer=>launch.Pages?.Buyer==true||assignment?.Purpose=="recheck";
    Plan? SellerPlan=>Buyer?(launch.Pages?.SellerPlan??assignment?.SellerPlan):null;
    bool MatchesOrder(Plan plan)=>!Buyer || (SellerPlan!=null ? plan==SellerPlan :
        plan.Kind!="gpu"&&plan.Level==0&&plan.Seconds==(assignment?.Seconds??launch.Pages?.Seconds));
    string? returnLink;
    bool resultDelivered,returnInProgress;
    JsonElement? saved;
    string? confirmedReceipt;
    Process? worker;
    bool initialized,busy,waiting,submitted;
    static readonly string Root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ByteBridge","Hardware Tester");
    static readonly string Logs=Path.Combine(Root,"Logs");
    readonly string? StorageTab;
    bool LocalOnly=>launch.Ticket==null&&launch.Local==null&&launch.Pages==null;
    RunJournal? currentLog;
    public MainForm(Launch param,string? storageTab=null) {
        StorageTab=storageTab;
        launch=param;
        Text="ByteBridge Tester 1.0";
        FormBorderStyle=FormBorderStyle.Sizable;
        using var iconData=typeof(MainForm).Assembly.GetManifestResourceStream("ByteBridge.BB.ico")!;
        Icon=new System.Drawing.Icon(iconData);
        StartPosition=FormStartPosition.CenterScreen;
        AutoScaleMode=AutoScaleMode.Dpi;
        ClientSize=new Size(1192,788);
        MinimumSize=new Size(800,610);
        Controls.Add(web);
        string placement=Path.Combine(Root,"window.json");
        Load+=(_,_)=>{
            LimitWindow(Screen.FromControl(this).WorkingArea);
            Bounds=Fit(Screen.FromControl(this).WorkingArea,Bounds);
            LoadPlacement(placement);
        };
        DpiChanged+=(_,e)=>LimitWindow(Screen.FromRectangle(e.SuggestedRectangle).WorkingArea,e.DeviceDpiNew);
        Shown+=Setup;
        FormClosing+=(_,closing)=>{
            if(activating){closing.Cancel=true;return;}
            if(closing.CloseReason==CloseReason.UserClosing&&Visible&&busy&&
               (worker!=null||scenarioCancel!=null||proCancel!=null||inspectorDrain!=null)){
                using var prompt=ExitPrompt();
                if(prompt.ShowDialog(this)!=DialogResult.OK){closing.Cancel=true;return;}
            }
            SavePlacement(placement);
            updateCancel.Cancel();
            scenarioCancel?.Cancel();
            inspectorDrain?.Cancel();
            StopWorker();
            currentLog?.Interrupt("window_closed");
        };
        FormClosed+=(_,_)=>{subscriptionApi?.Dispose();bridge.Dispose();};
    }
    async void Setup(object? sender,EventArgs args) {
        try {

            var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(Root,StorageTab!=null?"WebViewStorageAdmin":restartKey==null?"WebView":"WebViewSensorAdmin"));
            await web.EnsureCoreWebView2Async(env);
            var view=web.CoreWebView2;
            if(SystemMemory.Read() is var mem&&(mem.TotalMiB<=4608||mem.AvailableMiB<1024)){
                try{view.MemoryUsageTargetLevel=CoreWebView2MemoryUsageTargetLevel.Low;}
                catch(Exception e) when(e is NotImplementedException or COMException or InvalidOperationException){}
            }
            view.Settings.AreDevToolsEnabled=false;
            view.Settings.AreDefaultContextMenusEnabled=false;
            view.Settings.AreBrowserAcceleratorKeysEnabled=false;
            view.Settings.AreHostObjectsAllowed=false;
            view.Settings.IsStatusBarEnabled=false;
            view.SetVirtualHostNameToFolderMapping("tester.bytebridge.invalid",Path.Combine(AppContext.BaseDirectory,"ui"),CoreWebView2HostResourceAccessKind.Deny);
            view.NavigationStarting+=(_,e)=>e.Cancel=e.Uri!=Home||initialized;
            view.NewWindowRequested+=(_,e)=>e.Handled=true;
            view.PermissionRequested+=(_,e)=>{
                // Keep all permissions ephemeral and restricted to the bundled page.
                e.SavesInProfile=false;
                bool media=e.PermissionKind is CoreWebView2PermissionKind.Camera or CoreWebView2PermissionKind.Microphone;
                e.State=media&&e.IsUserInitiated&&!busy&&view.Source==Home&&(e.Uri==Home||e.Uri=="https://tester.bytebridge.invalid/")
                    ?CoreWebView2PermissionState.Default:CoreWebView2PermissionState.Deny;
            };
            view.ProcessFailed+=(_,_)=>{StopWorker();currentLog?.Interrupt("webview_failed");if(!IsDisposed && Visible){Hide();Program.StartupHelp("Интерфейс перестал отвечать. Проверка остановлена.","BB-VIEW","1. Проверьте, остался ли отчёт в журнале.\n2. Перезапустите Windows и проверьте обновления WebView2.\n3. При повторном сбое сохраните события приложения из журнала Windows и обратитесь в поддержку.");}Close();};
            view.WebMessageReceived+=Message;
            view.Navigate(Home);
        } catch {Program.StartupHelp("Не удалось открыть интерфейс.","BB-WEBVIEW","1. Закройте тестер.\n2. Проверьте Microsoft Edge WebView2 Runtime в установленных приложениях Windows. Восстановите его или установите с официального сайта Microsoft.\n3. Перезагрузите компьютер. Если окно по-прежнему не открывается, передайте поддержке версию Windows и код BB-WEBVIEW.");Close();}
    }
    bool previewPending;
    void Send(object msg) {
        if(!IsDisposed&&web.CoreWebView2!=null) web.CoreWebView2.PostWebMessageAsJson(Wire.Json(msg));
    }
    async void Message(object? sender,CoreWebView2WebMessageReceivedEventArgs e) {
        if(e.Source!=Home) return;
        try {
            using var doc=JsonDocument.Parse(e.WebMessageAsJson);
            var m=doc.RootElement;
            switch(m.GetProperty("action").GetString()) {
                case "account" when initialized&&AccountMode&&!booting&&!busy&&!checking&&!submitted:
                    if(m.TryGetProperty("command",out var action)&&action.ValueKind==JsonValueKind.String)
                        await AccountCommand(action.GetString()!,m.TryGetProperty("target",out var target)&&
                            target.ValueKind==JsonValueKind.String?target.GetString():null);
                    break;
                case "proStop" when proCancel!=null:
                    if(m.TryGetProperty("id",out var taskId)&&taskId.ValueKind==JsonValueKind.String&&taskId.GetString() is {Length:>0} one)
                        proRunner?.Stop(one);
                    else proCancel.Cancel();
                    break;
                case "proStart" or "proHistory" or "proSave" or "proCompare" or "proImport" or "proExport"
                    when initialized&&AccountMode&&!busy&&!booting&&!checking&&!submitted:
                    await ProfessionalCommand(m);
                    break;
                case "previewRead":previewPending=false;break;
                case "boardProbe" when initialized&&!busy&&!submitted&&!checking&&!booting:
                    if(m.TryGetProperty("request",out var rq)&&rq.TryGetInt32(out int requestId)&&requestId>0)
                        await BoardSnapshot(requestId);
                    break;
                case "graphicsInventory" when initialized&&LocalOnly&&!busy&&!checking&&!booting&&assignment==null:
                    await GraphicsInventory();break;
                case "flowFullscreen":ShowFlow(m.GetProperty("active").GetBoolean());break;
                case "resumeChoice" when resumeChoice!=null:
                    resumeChoice.TrySetResult(m.GetProperty("index").GetInt32());break;
                case "ready" when !initialized:
                    initialized=true;
                    _=MonitorHeader();
                    await Begin();
                    break;
                case "inspect":
                    await Inspect(m.GetProperty("mode").GetString()??"",m.GetProperty("request").GetInt32());
                    break;
                case "closeInspector": inspector?.Cancel();break;
                case "updateChoice" when choice!=null:
                    choice.TrySetResult(m.GetProperty("accept").GetBoolean());break;
                case "updateCheck" when !Slots.Portable&&initialized&&!booting&&!busy&&!checking&&LocalOnly:
                    inspector?.Cancel();
                    Slots.Store(Slots.FileAt("auto"),m.GetProperty("automatic").GetBoolean()?"yes":"no");
                    await CheckUpdates(true);break;
                case "manual" when initialized&&!busy:
                    Process.Start(new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,"Manual.html")){UseShellExecute=true})?.Dispose();
                    break;
                case "logs" when initialized&&!busy:
                    Directory.CreateDirectory(Logs);
                    Process.Start(new ProcessStartInfo(Logs){UseShellExecute=true})?.Dispose();
                    break;
                case "installHardware" when LocalOnly&&launch.Notebook==null&&assignment==null&&initialized&&
                        !booting&&!busy&&!checking&&!submitted&&!SensorAccess.Elevated()&&!HardwareBridge.Configured:
                    busy=true;
                    try{
                        int result=await HardwareProvision.Ensure();
                        Send(new{type="hardwareSetup",ok=result==0,message=HardwareProvision.Notice(result)});
                    }finally{busy=false;}
                    break;
                case "openStorageAdmin" when LocalOnly&&launch.Notebook==null&&assignment==null&&initialized&&
                        !booting&&!busy&&!checking&&!submitted&&!SensorAccess.Elevated():
                    var part=m.GetProperty("kind").GetString();
                    if(part is not ("ssd" or "hdd" or "ram" or "cpu"))break;
                    try{
                        using var elevated=Process.Start(new ProcessStartInfo(Environment.ProcessPath!,part=="cpu"?"--local-cpu cpu":part=="ram"?"--local-ram ram":"--local-storage "+part){
                            UseShellExecute=true,Verb="runas",WorkingDirectory=AppContext.BaseDirectory
                        });
                        Send(new{type="storageAdmin",opened=elevated!=null});
                    }catch(System.ComponentModel.Win32Exception){
                        Send(new{type="storageAdmin",opened=false});
                    }
                    break;
                case "memoryDiagnostic" when initialized&&!busy&&LocalOnly:
                    // Open only the interactive Windows dialog. Never request a reboot.
                    Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"mdsched.exe")){UseShellExecute=true})?.Dispose();
                    break;
                case "restartForSensors": await RestartForSensors(m);break;
                case "installPawn": await InstallPawn();break;
                case "laptopInfo" when notebookDetected&&LocalOnly&&initialized&&!busy&&!checking&&!booting:
                    if(launch.Notebook?.Buyer!=true)await PreviewLaptop();
                    break;
                case "compareNotebook" when notebookDetected&&LocalOnly&&initialized&&!busy&&!submitted&&!checking&&!booting&&launch.Notebook is {Buyer:true} bound:
                    await CompareNotebook(bound);
                    break;
                case "surveyNotebook" when notebookDetected&&launch.Notebook?.Buyer!=true&&LocalOnly&&initialized&&!busy&&!submitted&&!checking&&!booting:
                    await SurveyNotebook(Laptop.ReadChecks(m.GetProperty("manual")),m.TryGetProperty("missing",out var absent)&&absent.ValueKind==JsonValueKind.True,NotebookChecks.Inspection(m));
                    break;
                case "sendBasic" when LocalOnly&&!busy&&!submitted&&!checking&&!booting&&launch.Notebook is {Buyer:false,History:false}:
                    _=SendBasic();
                    break;
                case "saveSurvey" when LocalOnly&&!busy&&surveyText!=null:
                    using(var file=new SaveFileDialog{FileName=$"ByteBridge-Inspection-{DateTime.Now:yyyyMMdd-HHmmss}.txt",Filter="Текст|*.txt",OverwritePrompt=true}){
                        if(file.ShowDialog(this)==DialogResult.OK)await File.WriteAllTextAsync(file.FileName,surveyText,Encoding.UTF8);
                    }
                    break;
                case "quickNotebook" when notebookDetected&&LocalOnly&&launch.Notebook==null&&launch.Pages==null&&assignment==null&&initialized&&!busy&&!submitted&&!checking&&!booting:
                    await QuickNotebook(m);
                    break;
                case "laptop" when notebookDetected&&launch.Notebook?.Buyer!=true&&LocalOnly&&initialized&&!busy&&!submitted&&!checking&&!booting:
                    await StartLaptop(m);
                    break;
                case "scenario" when initialized&&!busy&&!submitted&&!checking&&!booting:
                    await StartScenario(m);
                    break;
                case "scenarioSelect" when LocalOnly&&!busy&&scenarioFile!=null:
                    int reportIndex=m.GetProperty("index").GetInt32();
                    if((uint)reportIndex<scenarioReports.Count)saved=scenarioReports[reportIndex];
                    break;
                case "start" when initialized&&!busy&&!submitted&&!checking&&!booting:
                    inspector?.Cancel();
                    var plan=m.GetProperty("plan").Deserialize<Plan>(Wire.Opt);
                    if(plan?.LocalTask=="file"&&(!m.TryGetProperty("fileConsent",out var fileConsent)||fileConsent.ValueKind!=JsonValueKind.True))
                        throw new Stop("Подтвердите проверку временного файла.");
                    if(plan==null||plan.Scenario||plan.LocalSensors||!MatchesOrder(plan)||!plan.Valid()||!m.GetProperty("consent").GetBoolean()||
                        plan.Flow99||
                        (plan.Isolated&&(!LocalOnly||launch.Notebook!=null||assignment!=null||
                            !m.TryGetProperty("share",out var localShare)||localShare.ValueKind!=JsonValueKind.False||
                            !m.TryGetProperty("localConsent",out var localOk)||localOk.ValueKind!=JsonValueKind.True))||
                        (plan.DxProbe&&(!LocalOnly||!m.TryGetProperty("probeConsent",out var probe)||probe.ValueKind!=JsonValueKind.True))||
                        ((plan.Extended||plan.Level==3&&(plan.Kind is "ssd" or "hdd"))&&((plan.Extended&&!LocalOnly)||!m.TryGetProperty("extendedConsent",out var consent)||consent.ValueKind!=JsonValueKind.True))||
                        (launch.Local!=null&&plan.Kind!=launch.Local)||
                        (launch.Pages!=null&&(plan.Kind!=launch.Pages.Kind||(plan.Level==0&&plan.Kind!="gpu"&&plan.Seconds!=launch.Pages.Seconds)||!m.GetProperty("share").GetBoolean()))||
                        (launch.Ticket!=null&&(assignment==null||plan.Kind!=assignment.Kind||(plan.Level==0&&plan.Kind!="gpu"&&plan.Seconds!=assignment.Seconds)||!m.GetProperty("share").GetBoolean())))
                        throw new Stop("Параметры задания не совпали.");
                    if(plan.LocalGpu==null&&!Buyer&&plan.Kind=="gpu"&&!plan.DxProbe&&!Plan.SelectableRenderWidths.Contains(plan.RenderWidth)&&
                        Pending(plan.Kind)?.Plan!=plan)throw new Stop("Выберите Full HD, 2K или 4K для нового теста.");
                    if(LocalOnly&&plan.Kind=="mb")plan=plan with{LocalSensors=true};
                    BoardPorts? boardReview=m.TryGetProperty("boardReview",out var review)?BoardPorts.Read(review):null;
                    if(boardReview!=null&&(plan.Kind!="mb"||plan.LocalTask is not (null or "ports"))||
                        plan.LocalTask=="ports"&&boardReview?.Ports.Count is not >0)
                        throw new Stop("Укажите хотя бы один разъём или выберите автоматическую проверку платы.");
                    scenarioFile=null;scenarioReports.Clear();
                    var previousHistory=historySend;historySend=null;previousHistory?.Cancel();
                    archiveRequested=LocalOnly&&!plan.Flow99&&!Slots.Portable&&plan.Level>0&&!plan.DxProbe&&
                        m.TryGetProperty("archive",out var archive)&&archive.ValueKind==JsonValueKind.True;
                    busy=true;saved=null;returnLink=null;resultDelivered=false;
                    try {
                        string? key=plan.Kind=="gpu"&&LocalOnly&&launch.Notebook==null&&assignment==null&&
                            m.TryGetProperty("graphicsKey",out var selected)?selected.GetString():null;
                        if(key!=null&&(key.Length!=64||!key.All(Uri.IsHexDigit)))throw new Stop("Выберите видеокарту ещё раз.");
                        if(await DrainInspector())await Run(plan,graphicsKey:key,boardReview:boardReview); else Send(new{type="cancelled"});
                    } finally {busy=false;}
                    break;
                case "choose" when worker!=null&&waiting:
                    waiting=false;
                    worker.StandardInput.WriteLine(m.GetProperty("index").GetInt32());
                    break;
                case "cancel": proCancel?.Cancel();scenarioCancel?.Cancel();inspectorDrain?.Cancel();StopWorker();currentLog?.Interrupt("cancelled"); break;
                case "retryNotebookHistory" when LocalOnly&&!busy&&notebookArchive!=null&&laptopFile.HasValue&&historySend==null:
                    _=SaveToHistory(laptopFile.Value,notebookArchive);
                    break;
                case "retryHistory" when LocalOnly&&!busy&&saved.HasValue&&archiveRequested&&historySend==null:
                    _=SaveToHistory(saved.Value);
                    break;
                case "market" when initialized&&!busy&&!checking&&!booting:
                    OpenMarket(m);break;
                case "importBootRam" when initialized&&LocalOnly&&!busy&&!checking&&!booting&&assignment==null:
                    await ImportBootRam(m.TryGetProperty("scan",out var scanUsb)&&scanUsb.ValueKind==JsonValueKind.True);
                    break;
                case "savePassport" when !busy&&saved.HasValue:
                case "saveNotebookImage" when initialized&&LocalOnly&&!busy&&(laptopFile.HasValue||surveyText!=null):
                case "saveBootPassport" when initialized&&LocalOnly&&!busy&&assignment==null:
                    var png=m.GetProperty("image").GetString();
                    if(png==null||png.Length>4000000)throw new Stop("Изображение паспорта слишком большое.");
                    var bytes=Convert.FromBase64String(png);
                    if(!bytes.AsSpan().StartsWith(new byte[]{137,80,78,71,13,10,26,10}))throw new Stop("Не удалось создать PNG.");
                    using(var imageDialog=new SaveFileDialog{FileName=$"ByteBridge-Passport-{DateTime.Now:yyyyMMdd-HHmmss}.png",Filter="PNG|*.png",OverwritePrompt=true}){
                        if(imageDialog.ShowDialog(this)==DialogResult.OK)await File.WriteAllBytesAsync(imageDialog.FileName,bytes);
                    }
                    break;
                case "openProfile":
                    await OpenProfile(m.TryGetProperty("choose",out var pick)&&pick.ValueKind==JsonValueKind.True);
                    break;
                case "returnToSite" when launch.Pages!=null||assignment!=null:
                    await ReturnToListing();
                    break;
                case "copyReturn" when returnLink!=null:
                    Clipboard.SetText(returnLink);
                    Send(new{type="transfer",state="copied"});break;
                case "send" when saved.HasValue&&(assignment!=null||launch.Pages!=null)&&!busy&&!submitted:
                    busy=true;try{await Upload();}finally{busy=false;} break;
                case "dxEvidence" when saved.HasValue&&!busy:
                    if(saved.Value.TryGetProperty("facts",out var facts)&&facts.TryGetProperty("DX · снимки",out var capture)&&
                       Guid.TryParseExact(capture.GetString(),"N",out var id)){
                        var folder=Path.Combine(DirectXStress.EvidenceRoot,id.ToString("N"));
                        if(Directory.Exists(folder))Process.Start(new ProcessStartInfo(folder){UseShellExecute=true})?.Dispose();
                        else Send(new{type="problem",reason="Папка со снимками недоступна."});
                    }
                    break;
                case "saveBasic" when LocalOnly&&!busy&&basicPacket.HasValue&&basicTarget==launch.Notebook:
                case "saveLaptop" when LocalOnly&&!busy&&laptopFile!=null:
                case "saveScenario" when LocalOnly&&!busy&&scenarioFile!=null:
                case "save" when !busy&&saved.HasValue:
                    var export=m.GetProperty("action").GetString() switch {"saveBasic"=>basicPacket,"saveLaptop"=>laptopFile,"saveScenario"=>scenarioFile,_=>saved};
                    using(var dialog=new SaveFileDialog{FileName=$"ByteBridge-{DateTime.Now:yyyyMMdd-HHmmss}.json",Filter="JSON|*.json",OverwritePrompt=true}) {
                        if(dialog.ShowDialog(this)==DialogResult.OK)
                            try {
                                if(LocalOnly&&m.GetProperty("action").GetString()=="save")
                                    await ComparisonData.ExportLocal(dialog.FileName,export!.Value,Slots.Current);
                                else await File.WriteAllTextAsync(dialog.FileName,JsonSerializer.Serialize(export!.Value,new JsonSerializerOptions{WriteIndented=true}));
                            }
                            catch(Exception error) when (error is IOException or UnauthorizedAccessException) {
                                throw new Stop("Не удалось сохранить файл отчёта. "+error.GetType().Name);
                            }
                    }
                    break;
            }
        } catch(Exception ex) {
            Send(new{type="problem",fatal=launch.Ticket!=null&&assignment==null,reason=ex is Stop?ex.Message:
                "Операция недоступна. Проверьте подключение и доступ к файлам. "+ex.GetType().Name});
        }
    }
    async Task ReturnToListing(){
        if(launch.Pages is { } job){
            // Authenticated delivery consumes the job. A later click must open
            // the listing, never replay the one-time report fragment.
            OpenInBrowser(job.ListingUrl);
            if(!resultDelivered&&!returnInProgress&&returnLink!=null&&saved.HasValue&&!busy)
                await Upload();
        }else if(assignment is { } a&&Guid.TryParseExact(a.Listing,"D",out var id)){
            OpenInBrowser(TesterSite+(Buyer?"#orders/":"#product/")+id.ToString("D"));
        }
    }
    async Task Upload() {
        if(returnInProgress)return;
        returnInProgress=true;
        try{await UploadOnce();}finally{returnInProgress=false;}
    }
    async Task UploadOnce() {
        Send(new{type="transfer",state="sending"});
        try {
            if(launch.Pages!=null){
                returnLink=launch.Pages.ReturnLink(saved!.Value);
                submitted=true;
                Send(new{type="transfer",state="waitingTab"});
                connecting?.Cancel();
                await connection;
                bool large=returnLink.Length>=1900;
                if(restoredDraft&&!Buyer&&!large){
                    OpenInBrowser(returnLink);
                    Send(new{type="transfer",state="reopened"});return;
                }
                bool delivered=false;JsonElement? comparison=null;
                try {
                    var transfer=TabReturn.SendAsync(launch.Pages,returnLink,updateCancel.Token,value=>comparison=value,RememberBrowser);
                    if(large&&restoredDraft&&!Buyer&&!transfer.IsCompleted)
                        OpenInBrowser(launch.Pages.BrowserDestination(returnLink));
                    delivered=await transfer;
                    resultDelivered=delivered;
                }
                catch(Exception e) when(e is OperationCanceledException or System.Net.Sockets.SocketException or IOException) {}
                if(!large&&!delivered&&!IsDisposed&&!updateCancel.IsCancellationRequested&&sourceBrowser!=null)
                    LaunchIn(sourceBrowser,returnLink);
                if(!IsDisposed)Send(new{type="transfer",state=delivered?"browser":"manualTab",comparison});
            } else {
                var card=await bridge.Submit(assignment!,saved!.Value);
                ProgressStore.Clear(Bridge.RecordKey(assignment!));
                ProgressStore.Clear(Scope(assignment!.Kind));
                ProgressStore.Clear(Scope(assignment.Kind)+"/ack");
                confirmedReceipt=bridge.Receipt;
                submitted=true;Send(new{type="transfer",state="sent",receipt=confirmedReceipt,face=bridge.PassportFace,comparison=card});
            }
        }
        catch {
            bool paused=ServerProgress&&bridge.Lost&&assignment!=null&&Pending(assignment.Kind)!=null;
            Send(new{type="transfer",state=paused?"paused":"retry"});
        }
    }
    void StopWorker() {
        var current=worker;worker=null;activeMeterKind=null;meterSampleReady=false;meterReader?.Cancel();
        if(current==null) return;
        try{if(!current.HasExited)current.Kill(true);}catch{}
    }
    async Task Run(Plan plan,bool laptop=false,bool resumeStage=false,string? graphicsKey=null,BoardPorts? boardReview=null) {
        var psi=new ProcessStartInfo(Environment.ProcessPath!,"--worker") {
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,
            StandardInputEncoding=new UTF8Encoding(false),StandardOutputEncoding=Encoding.UTF8
        };
        psi.Environment.Remove(GpuSelection.EnvironmentKey);
        if(plan.Kind=="gpu"&&!laptop&&LocalOnly&&graphicsKey!=null)
            psi.Environment[GpuSelection.EnvironmentKey]=graphicsKey;
        using var p=new Process{StartInfo=psi};
        using var job=new Job();
        previewPending=false;
        using var journal=new RunJournal(Logs,plan);
        currentLog=journal;
        bool loading=false;
        var start=Stopwatch.StartNew();
        try {
            if(!p.Start()) throw new Stop("Не удалось открыть процесс диагностики.");
            worker=p;job.Assign(p);activeMeterKind=plan.Kind;
            string? pin=laptop&&!plan.Isolated?plan.Kind switch{
                "gpu"=>notebookGpuKey,"ssd" or "hdd"=>progressNotebook!.Disks[plan.Kind],_=>null
            }:null;
            if(plan.LocalGpu!=null&&LocalOnly)pin=graphicsKey;
            string command=pin==null?Wire.Json(plan):$"pinned:{pin}:{Wire.Json(plan)}";
            bool automatic=plan.Kind=="gpu"&&!Buyer&&(!laptop||plan.LocalGpu!=null)&&!plan.Scenario&&!plan.DxProbe&&!plan.Combined;
            if(!plan.Isolated&&ServerProgress&&!plan.Write&&!plan.Scenario&&!plan.DxProbe&&plan.Seconds>0){
                string key=Scope(plan.Kind);
                var prior=Pending(plan.Kind);
                bool resume=prior!=null;
                if(prior!=null){
                    if(prior.Plan!=plan&&(!automatic||prior.Plan!=(plan with {GpuMode=prior.Plan.GpuMode})))
                        throw new Stop("Выберите сохранённые настройки. Чтобы начать заново, создайте новое задание на сайте.");
                    command=Wire.Json(prior.Plan);
                }else if(bridge.Started||restoredServer)throw new Stop("Откройте объявление или заказ и запросите новую проверку.");
                else if(automatic)command="automatic:"+command;
                if(!bridge.Save(assignment!))throw new Stop("Не удалось сохранить привязку к серверу. Проверьте свободное место.");
                command=$"online:{key}:{(resume?"yes":"no")}:{command}";
            }else if(OfflineProgress&&laptop&&!plan.Isolated){
                command=$"cycle:{progressNotebook!.StageKey}:{(resumeStage?"yes":"no")}:{command}";
            }else if(!plan.Isolated&&OfflineProgress&&!plan.Flow99&&!plan.Scenario&&!plan.DxProbe&&!plan.Write&&plan.Seconds>0){
                string key=Scope(plan.Kind);
                bool resume=false;
                if(Pending(plan.Kind) is {} prior){
                    bool matches=prior.Plan==plan || (automatic && prior.Plan==(plan with {GpuMode=prior.Plan.GpuMode}));
                    bool oldSize=automatic&&!Plan.SelectableRenderWidths.Contains(plan.RenderWidth);
                    var answer=MessageBox.Show(this,oldSize
                        ? "Продолжить сохранённый тест в прежнем разрешении? Для нового теста выберите Full HD, 2K или 4K."
                        : matches
                        ? $@"Пройдено {TimeSpan.FromSeconds(prior.Seconds):hh\:mm\:ss}. Продолжить с сохранённой точки? Кнопка «Нет» начнёт проверку заново."
                        : "Для этого компонента сохранена проверка с другими настройками. Заменить её новой?",
                        "ByteBridge · Сохранённая проверка",matches&&!oldSize?MessageBoxButtons.YesNoCancel:MessageBoxButtons.YesNo,
                        MessageBoxIcon.Question, matches?MessageBoxDefaultButton.Button1:MessageBoxDefaultButton.Button2);
                    if(answer==DialogResult.Cancel||(!matches||oldSize)&&answer!=DialogResult.Yes){Send(new{type="cancelled"});return;}
                    resume=matches&&answer==DialogResult.Yes;
                }
                if(!resume)ProgressStore.Clear(key);
                if(launch.Pages!=null)RememberDraft();
                if(resume && automatic && Pending(plan.Kind) is {} savedGpu)command=Wire.Json(savedGpu.Plan);
                if(automatic&&!resume)command="automatic:"+command;
                command=$"progress:{key}:{(resume?"yes":"no")}:{command}";
            }
            else if(automatic)command="automatic:"+command;
            flowAvailable=plan.Kind=="gpu"&&!plan.Combined&&!plan.DxProbe;
            if(boardReview!=null&&plan.Kind=="mb")command="ports:"+boardReview.Encode()+":"+command;
            p.StandardInput.WriteLine(command);
            while(true) {
                string? line;
                try {line=await p.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(waiting?180:loading?5:45));}
                catch(TimeoutException) {throw new Stop(waiting?"Время выбора устройства истекло.":"Процесс перестал отвечать. Нагрузка остановлена.");}
                if(worker==null) {if(!laptop&&!plan.Scenario)Send(new{type="cancelled"});return;}
                if(line==null||line.Length>(plan.Kind=="gpu"?32_000_000:8_000_000)) throw new Stop("Диагностика прервалась без отчёта.");
                using var packet=JsonDocument.Parse(line);
                var message=packet.RootElement;
                var type=message.GetProperty("type").GetString();
                if(type=="heartbeat"&&(plan.Kind=="mb"||(plan.Level>0||plan.LocalTask=="surface")&&(plan.Kind is "ssd" or "hdd"))){
                    if(start.Elapsed.TotalSeconds>GpuTiming.Maximum(plan)+300)throw new Stop("Превышено время проверки.");
                    if(message.TryGetProperty("sec",out var elapsedSec)){
                        if(laptop)Send(new{type="laptopTick",sec=elapsedSec});
                        else Send(message);
                    }
                    loading=true;
                    continue;
                }
                if(type=="serverAttach"){
                    if(!ServerProgress||assignment==null||worker!=p)throw new Stop("Параметры задания не совпали.");
                    var prior=Pending(plan.Kind);
                    await bridge.Attach(assignment,message.GetProperty("binding").GetString()!,prior,
                        message.TryGetProperty("deviceStamp",out var stamp)?stamp.GetString():null);
                    if(worker!=p)return;
                    p.StandardInput.WriteLine("ready");
                    continue;
                }
                if(type=="memoryWait"){Send(message);continue;}
                journal.Observe(message);
                if(type=="pick") waiting=true;
                if(type=="sample") {
                    meterSampleReady=true;
                    loading=true;
                    if(plan.Kind=="gpu"&&message.GetProperty("sample").TryGetProperty("temp",out var coreTemp)
                        &&coreTemp.ValueKind==JsonValueKind.Number)
                        GpuThermals.CheckSupervisor(coreTemp.GetDouble(),plan,dualCycle:message.TryGetProperty("counters",out var watch)&&
                            (watch.TryGetProperty("apiDuration",out _)||watch.TryGetProperty("handoff",out _)||
                             watch.TryGetProperty("dualApi",out var dual)&&dual.GetDouble()==1));
                    if(assignment!=null){
                        var point=message.GetProperty("sample");
                        if(message.TryGetProperty("counters",out var stats)){
                            var shift=stats.TryGetProperty("glExtensionSec",out var extension)?extension.GetDouble():0;
                            if(point.GetProperty("phase").GetString()!="gpuRest"&&stats.TryGetProperty("gpuRestSec",out var rest))
                                shift+=rest.GetDouble();
                            if(shift>0){
                                var row=point.Deserialize<Sample>(Wire.Opt)!;
                                point=JsonSerializer.SerializeToElement(row with{Sec=Math.Round(row.Sec+shift,3)},Wire.Opt);
                            }
                        }
                        bridge.Observe(assignment,point);
                    }
                }
                if(start.Elapsed.TotalSeconds>GpuTiming.Maximum(plan)+(plan.Kind=="gpu"?1020:300)) throw new Stop("Превышено время проверки.");
                if(type=="preview"){
                    // Never queue previews behind a slow or suspended WebView.
                    // Keep consuming worker output so checks and safety can run.
                    if(plan.Kind=="gpu"&&!previewPending&&!IsDisposed&&Visible&&WindowState!=FormWindowState.Minimized&&web.CoreWebView2!=null){
                        previewPending=true;
                        web.CoreWebView2.PostWebMessageAsJson(line);
                    }
                    continue;
                }
                if(type=="done") {
                    saved=message.GetProperty("report").Clone();
                    if(!laptop&&!plan.Scenario)Send(message);
                    break;
                }
                if((laptop||plan.Scenario)&&type=="problem")throw new Stop(message.GetProperty("reason").GetString()??"Диагностика прервалась без отчёта.");
                if(laptop){
                    if(type=="saveWarning")Send(message);
                    if(type=="pick")Send(new{type="laptopPick",names=message.GetProperty("names")});
                    if(type=="sample")Send(new{type="laptopSample",sample=message.GetProperty("sample"),
                        sceneFps=message.TryGetProperty("counters",out var counters)&&counters.TryGetProperty("sceneFps",out var fps)?fps:(JsonElement?)null,
                        counters=plan.Kind is "gpu" or "ram"&&counters.ValueKind==JsonValueKind.Object?counters:(JsonElement?)null,
                        dxWarmupSec=counters.ValueKind==JsonValueKind.Object&&counters.TryGetProperty("dxWarmupSec",out var warmup)?warmup:(JsonElement?)null});
                }else Send(message);
                if(type=="problem") return;
            }
        } catch(Exception error) {
            int? code=null;
            try { if(p.HasExited)code=p.ExitCode; }catch(InvalidOperationException){}
            bool interrupted=worker!=null && loading && !IsDisposed && saved==null;
            StopWorker();
            string reason=error is Stop?error.Message:"Сбой процесса диагностики.";
            var partial=interrupted?journal.Recover(reason,code):null;
            journal.Interrupt(reason,code);
            if(partial==null)throw;
            saved=JsonSerializer.SerializeToElement(partial,Wire.Opt);
            if(!laptop&&!plan.Scenario)Send(new{type="done",report=saved});
        } finally {waiting=false; StopWorker();currentLog=null;flowAvailable=false;RestoreWindow();}
        if(laptop||plan.Isolated)return;
        if(ServerProgress&&assignment!=null&&saved is {} report){
            if(report.GetProperty("state").GetString()=="incomplete"&&Pending(plan.Kind)!=null){
                Send(new{type="transfer",state="paused"});return;
            }
            if(report.GetProperty("state").GetString()=="fault"||report.GetProperty("severity").GetString()=="critical")
                ProgressStore.Clear(Scope(plan.Kind));
        }
        if(launch.Pages is {Buyer:false} seller&&saved is {} result&&!plan.Scenario){
            if(result.GetProperty("state").GetString()=="incomplete"&&Pending(plan.Kind)!=null){
                Send(new{type="transfer",state="paused"});return;
            }
            if(result.GetProperty("state").GetString()=="completed")ProgressStore.Clear("seller/"+seller.Id);
        }
        if(!plan.Scenario&&!plan.LocalSensors&&(assignment!=null||launch.Pages!=null)&&saved.HasValue) await Upload();
        else if(!plan.Scenario&&archiveRequested&&saved.HasValue)_=SaveToHistory(saved.Value);
    }
}

// KILL_ON_JOB_CLOSE shuts down the worker even if the desktop process crashes.
sealed class Job : IDisposable {
    [DllImport("kernel32.dll")] static extern nint CreateJobObjectW(nint attrs,nint name);
    [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(nint job,int cls,byte[] buf,int count);
    [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(nint job,nint process);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(nint handle);
    readonly nint handle=CreateJobObjectW(0,0);
    public void Assign(Process p) {
        // JOBOBJECT_EXTENDED_LIMIT_INFORMATION, Win64. LimitFlags in BasicLimitInformation.
        byte[] limits=new byte[144];BitConverter.GetBytes(0x2000u).CopyTo(limits,16);
        if(handle==0||!SetInformationJobObject(handle,9,limits,limits.Length)||!AssignProcessToJobObject(handle,p.Handle))
            throw new Stop("Windows не разрешила установить контроль процесса. Запуск нагрузки отменён.");
    }
    public void Dispose(){if(handle!=0) CloseHandle(handle);}
}
