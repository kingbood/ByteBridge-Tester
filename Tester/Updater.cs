using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

namespace ByteBridge;

// The installer remains the rescue copy. A signed slot becomes active only
// after its WebView reports ready, before the one-shot ticket is consumed.
internal static partial class Slots {
    public static readonly bool Portable=typeof(Slots).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Any(x=>x.Key=="PortableDiagnostics"&&x.Value=="true");
    public static readonly bool Flow99=Portable&&typeof(Slots).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Any(x=>x.Key=="Flow99Diagnostics"&&x.Value=="true");
    public static readonly string Origin=typeof(Slots).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(x=>x.Key=="BridgeOrigin").Value!;
    public static readonly string Current=typeof(Slots).Assembly.GetName().Version!.ToString(3);
    static readonly DirectoryInfo Here=new(AppContext.BaseDirectory);
    static bool InSlot=>Here.Parent?.Name=="bb-versions";
    public static readonly string BaseDir=InSlot?Here.Parent!.Parent!.FullName:Here.FullName;
    public static readonly string Root=Path.Combine(BaseDir,"bb-versions");
    public static readonly string Active=Path.Combine(Root,"active");
    static readonly string Previous=Path.Combine(Root,"previous");
    public static string FileAt(string name)=>Path.Combine(Root,name);
    public static string Read(string path){
        try{return File.ReadAllText(path).Trim();}catch{return "";}
    }
    public static void Store(string path,string value){
        Directory.CreateDirectory(Root);
        var temp=path+"."+Guid.NewGuid().ToString("N");
        File.WriteAllText(temp,value);
        File.Move(temp,path,true);
    }
    public static bool Auto=>Read(FileAt("auto"))!="no";
    static string? Token=>Environment.GetEnvironmentVariable("BB_START_TOKEN");
    public static bool Candidate=>Environment.GetEnvironmentVariable("BB_CANDIDATE")=="1";
    public static bool Acknowledge(){
        if(Token is not string token)return true;
        Environment.SetEnvironmentVariable("BB_START_TOKEN",null);
        Environment.SetEnvironmentVariable("BB_CANDIDATE",null);
        try {
            using var ready=EventWaitHandle.OpenExisting(token+"Ready");
            using var go=EventWaitHandle.OpenExisting(token+"Go");
            ready.Set();
            return go.WaitOne(12000);
        } catch {return false;}
    }
    public static bool LaunchSlot(string slot,bool install){
        if(!Guid.TryParseExact(slot,"N",out _))return false;
        string folder=FileAt(slot);
        var envelope=File.ReadAllBytes(Path.Combine(folder,"release.json"));
        var m=Updates.Verify(envelope,Origin);
        string exe=Path.Combine(folder,"ByteBridge.exe");
        var min=FileVersionInfo.GetVersionInfo(Path.Combine(BaseDir,"ByteBridge.exe"));
        if(Version.Parse(m.Version)<new Version(min.FileMajorPart,min.FileMinorPart,min.FileBuildPart))return false;
        if(!Updates.Complete(m,folder))return false;
        var vi=FileVersionInfo.GetVersionInfo(exe);
        if(new Version(vi.FileMajorPart,vi.FileMinorPart,vi.FileBuildPart).ToString()!=m.Version)return false;
        var start=new ProcessStartInfo(exe){UseShellExecute=false,WorkingDirectory=folder};
        foreach(var arg in Environment.GetCommandLineArgs().Skip(1))start.ArgumentList.Add(arg);
        var token=@"Local\ByteBridge.Start."+Guid.NewGuid().ToString("N");
        using var ready=new EventWaitHandle(false,EventResetMode.ManualReset,token+"Ready");
        using var go=new EventWaitHandle(false,EventResetMode.ManualReset,token+"Go");
        start.Environment["BB_START_TOKEN"]=token;
        start.Environment["BB_CANDIDATE"]=install?"1":"0";
        using var child=Process.Start(start)!;
        for(int i=0;i<180;i++){
            if(child.HasExited)return false;
            if(!ready.WaitOne(250))continue;
            if(install){
                Store(Previous,Read(Active));
                Store(Active,slot);
            }
            go.Set();
            return true;
        }
        // A late child cannot proceed without Go, including after parent exit.
        return false;
    }
    public static bool Dispatch(){
        if(InSlot||!Directory.Exists(Root))return false;
        var active=Read(Active);
        if(active=="")return false;
        try{if(LaunchSlot(active,false))return true;}catch{}
        try{
            var old=Read(Previous);
            if(old!=active&&LaunchSlot(old,false)){
                Store(Active,old);return true;
            }
        }catch{}
        return false;
    }
    public static void Prune(){
        var handler=RegisteredCommand();
        if(handler==null)return;
        foreach(string path in Directory.GetDirectories(Root)){
            var id=Path.GetFileName(path);
            if(handler.Contains(path+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))continue;
            if(!Guid.TryParseExact(id,"N",out _)||id==Read(Active)||id==Read(Previous)||id==Here.Name)continue;
            try{
                if(new DirectoryInfo(path).LinkTarget==null)Directory.Delete(path,true);
            }catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }
}

sealed partial class MainForm {
    readonly CancellationTokenSource updateCancel=new();
    static readonly HttpClient feed=new(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false}){
        BaseAddress=Slots.Origin=="http://127.0.0.1:39141/"
            ? new Uri("https://raw.githubusercontent.com/kingbood/ByteBridge-Tester/updates/")
            : new Uri(new Uri(Slots.Origin),"updates/"),
        MaxResponseContentBufferSize=512*1024,Timeout=TimeSpan.FromSeconds(90)
    };
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool FlashWindow(IntPtr window,bool invert);
    bool booting=true,checking,activating;
    TaskCompletionSource<bool>? choice;
    string? updateStatus;
    bool notebookDetected;
    void ShowJob(){
        if(launch.Pages==null&&launch.Notebook==null&&launch.Ticket==null)return;
        if(WindowState==FormWindowState.Minimized)WindowState=FormWindowState.Normal;
        Activate();
        if(!ContainsFocus)FlashWindow(Handle,true);
    }
    async Task Begin(){
        bool candidate=Slots.Candidate&&Environment.GetEnvironmentVariable("BB_START_TOKEN")!=null;
        if(!Slots.Portable&&!Slots.Acknowledge()){Close();return;}
        if(candidate&&!Slots.Portable){
            updateStatus=HardwareProvision.Notice(await HardwareProvision.Ensure());
            if(IsDisposed)return;
        }
        ShowJob();
        bool protocolReady=restartKey!=null||Slots.RepairProtocol();
        if(restartKey==null&&!Slots.Portable&&!candidate&&await CheckUpdates(false))return;
        if(IsDisposed)return;
        if(!protocolReady)updateStatus="Не удалось обновить обработчик ссылок ByteBridge. Проверьте приложение по умолчанию для bytebridge.";
        if(restartKey==null&&LocalOnly&&launch.Notebook==null&&!Slots.Portable)await OfferRecovery();
        if(IsDisposed)return;
        if(launch.Ticket!=null&&assignment==null)assignment=await bridge.Claim(launch.Ticket);
        var formFactor=LocalOnly?Task.Run(DetectNotebook):Task.FromResult(false);
        notebookDetected=false;
        try{notebookDetected=await formFactor.WaitAsync(TimeSpan.FromSeconds(launch.Notebook==null&&resumeKind!="laptop"?2:9));}
        catch(Exception){/* Optional identification must not block startup. */}
        if(IsDisposed)return;
        if(!SignalRestart()){Close();return;}
        booting=false;
        if(restoredDraft||assignment!=null)ShowJob();
        if(!restoredDraft&&(launch.Pages??(notebookDetected?launch.Notebook:null)) is {Buyer:false} draft)connection=ConnectTab(draft);
        else if(launch.Pages is {Buyer:true} order)connection=ConnectTab(order);
        InitAccount();
        Send(new{type="init",account=AccountView(),elevated=SensorAccess.Elevated(),hardwareService=HardwareBridge.Active,hardwareSetup=File.Exists(Path.Combine(AppContext.BaseDirectory,"ByteBridgeHardwareSetup.exe")),cpuAccess=SensorAccess.Check(HasPawn()),storageTab=StorageTab,resumeKind,restartManual,progress=AvailableProgress(),notebookDetected,laptopId=launch.Notebook?.Id,laptopCheck=launch.Notebook?.Buyer==true,history=LocalOnly&&!Slots.Portable,sellerPlan=SellerPlan,portable=Slots.Portable,flow99=Slots.Flow99,updateStatus,build=Slots.Current,automatic=Slots.Auto,
            kind=assignment?.Kind??launch.Local,seconds=assignment?.Seconds??launch.Pages?.Seconds,
            buyer=launch.Pages?.Buyer==true||assignment?.Purpose=="recheck",live=assignment?.Live==true,pages=launch.Pages!=null,online=assignment!=null||launch.Pages!=null,
            origin=launch.Pages!=null?PagesJob.Site:assignment!=null?bridge.Origin:null,
            listing=launch.Pages?.Id[..8]??assignment?.Listing,options=Plan.Options,levels=Plan.Levels,renderWidths=Plan.SelectableRenderWidths,
            maxCpuThreads=CpuProfiles.MaxThreads,cpuProfiles=TestScenario.AvailableProfiles(),
            lowMemory=SystemMemory.Read() is var memory&&(memory.TotalMiB<=4608||memory.AvailableMiB<1536)});
        _=MonitorAccount();
        // A slow WMI service should not permanently hide the notebook tab.
        if(!notebookDetected&&LocalOnly&&launch.Notebook==null&&resumeKind!="laptop"){
            try{
                if(await formFactor.WaitAsync(TimeSpan.FromSeconds(12))&&!IsDisposed&&!updateCancel.IsCancellationRequested){
                    notebookDetected=true;
                    Send(new{type="notebookDetected"});
                }
            }catch(Exception){/* Remain in the general component view. */}
        }
    }
    // Only the original tab can read this temporary status. Release its port
    // before starting the updated process, which will confirm the actual job.
    async Task NotifyUpdating(CancellationToken token){
        if(launch.Pages is not {} job)return;
        try{
            await TabReturn.SendAsync(job,PagesJob.Site+"#bb-updating",token);
        }catch(Exception e) when(e is IOException or OperationCanceledException or System.Net.Sockets.SocketException){}
    }
    async Task<bool> CheckUpdates(bool manual){
        checking=true;
        bool leaving=false;
        var ct=updateCancel.Token;
        try{
            if(manual&&!await DrainInspector())return false;
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            using var request=new HttpRequestMessage(HttpMethod.Get,"stable.json");
            request.Headers.CacheControl=new(){NoCache=true};
            using var response=await feed.SendAsync(request,timeout.Token);
            response.EnsureSuccessStatusCode();
            var raw=await response.Content.ReadAsByteArrayAsync(timeout.Token);
            var manifest=await Task.Run(()=>Updates.Verify(raw,Slots.Origin),ct);
            var target=Version.Parse(manifest.Version);
            var installed=FileVersionInfo.GetVersionInfo(Path.Combine(Slots.BaseDir,"ByteBridge.exe"));
            if(target<new Version(installed.FileMajorPart,installed.FileMinorPart,installed.FileBuildPart)){
                updateStatus="Доступна более ранняя версия. Сохранена версия "+Slots.Current+".";
                return false;
            }
            if(target<=Version.Parse(Slots.Current)){
                updateStatus="Установлена актуальная версия "+Slots.Current+".";return false;
            }
            var high=Slots.FileAt("stable.version");
            if(Version.TryParse(Slots.Read(high),out var seen)&&target<seen)throw new InvalidDataException();
            if(!Slots.Auto||manual){
                choice=new(TaskCreationOptions.RunContinuationsAsynchronously);
                Send(new{type="offer",current=Slots.Current,version=manifest.Version,notes=manifest.Notes});
                if(!await choice.Task.WaitAsync(ct)){
                    updateStatus="Обновление отложено.";return false;
                }
            }
            // Acquired and released on the WinForms thread across awaits.
            using var gate=new Mutex(false,@"Local\ByteBridge.Tester.Stress.v2");
            try{if(!gate.WaitOne(0)){updateStatus="Дождитесь окончания другой проверки и повторите обновление.";return false;}}
            catch(AbandonedMutexException){}
            try{
                var id=Guid.NewGuid().ToString("N");
                var folder=Slots.FileAt(id);
                using var limit=CancellationTokenSource.CreateLinkedTokenSource(ct);
                limit.CancelAfter(TimeSpan.FromMinutes(8));
                int last=-1;
                void Progress(int percent){
                    if(!checking||last==percent||IsDisposed)return;
                    last=percent;Send(new{type="updating",percent});
                }
                using var notice=CancellationTokenSource.CreateLinkedTokenSource(limit.Token);
                var notifying=NotifyUpdating(notice.Token);
                try{
                    Progress(0);
                    var progress=new Progress<int>(Progress);
                    await Task.Run(async ()=>{
                        Directory.CreateDirectory(Slots.Root);
                        Slots.Prune();
                        await Updates.Stage(manifest,AppContext.BaseDirectory,folder,
                            (hash,token)=>feed.GetStreamAsync("objects/"+hash+".bin",token),
                            value=>((IProgress<int>)progress).Report(value),limit.Token);
                        File.WriteAllBytes(Path.Combine(folder,"release.json"),raw);
                    },limit.Token);
                }finally{
                    notice.Cancel();
                    await notifying;
                }
                ct.ThrowIfCancellationRequested();
                Slots.Store(high,manifest.Version);
                // Pump WebView messages while the new process starts.
                activating=true;
                try{
                    if(!await Task.Run(()=>Slots.LaunchSlot(id,true)))throw new InvalidDataException();
                }finally{activating=false;}
                leaving=true;
                Close();
                return true;
            }finally{gate.ReleaseMutex();}
        }catch(Exception ex){
            updateStatus=ex switch{
                CryptographicException or InvalidDataException or JsonException or FormatException=>"Обновление отклонено. Не подтверждена подпись, целостность или запуск новой версии. Сохранена текущая версия.",
                HttpRequestException or OperationCanceledException=>"Проверить обновления не удалось. Проверьте подключение. Текущая версия доступна.",
                _=>"Обновление не установлено. Проверьте свободное место и права записи. Сохранена текущая версия."
            };
            return false;
        }finally{
            checking=false;choice=null;
            if(!leaving&&!IsDisposed)Send(new{type="updateEnd",manual,automatic=Slots.Auto,status=updateStatus});
        }
    }
}
