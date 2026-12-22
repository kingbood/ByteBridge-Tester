using System.Diagnostics;
using System.Net.Sockets;

namespace ByteBridge;

sealed partial class MainForm {
    // Persist only a known browser family. No profile directories, cookies or URLs.
    static readonly Dictionary<string,string> BrowserPaths=new(){
        ["Chrome"]=@"Google\Chrome\Application\chrome.exe",
        ["Edge"]=@"Microsoft\Edge\Application\msedge.exe",
        ["Яндекс"]=@"Yandex\YandexBrowser\Application\browser.exe",
        ["Firefox"]=@"Mozilla Firefox\firefox.exe",
        ["Opera"]=@"Programs\Opera\opera.exe",
        ["Brave"]=@"BraveSoftware\Brave-Browser\Application\brave.exe",
        ["Vivaldi"]=@"Vivaldi\Application\vivaldi.exe"
    };
    static string? BrowserPath(string family){
        if(!BrowserPaths.TryGetValue(family,out var relative))return null;
        foreach(var folder in new[]{Environment.SpecialFolder.ProgramFiles,Environment.SpecialFolder.ProgramFilesX86,Environment.SpecialFolder.LocalApplicationData}){
            var root=Environment.GetFolderPath(folder);
            if(!Path.IsPathFullyQualified(root))continue;
            var path=Path.Combine(root,relative);
            if(File.Exists(path))return path;
        }
        return null;
    }
    static string Preference=>Path.Combine(Root,"profile-browser.txt");
    string? sourceBrowser;
    void RememberBrowser(string family){
        sourceBrowser=family;
        if(busy&&!submitted)RememberDraft();
        try{Directory.CreateDirectory(Root);File.WriteAllText(Preference,family);}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){}
    }
    void OpenInBrowser(string url,bool choose=false){
        string? family=sourceBrowser;
        if(family==null&&launch.Pages==null){
            try{family=File.ReadAllText(Preference);}catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){}
        }
        if(!choose&&family!=null&&LaunchIn(family,url))return;
        var menu=new ContextMenuStrip();
        menu.Items.Add("Где открыт ваш профиль ByteBridge?").Enabled=false;
        foreach(var name in BrowserPaths.Keys.Where(name=>BrowserPath(name)!=null).Append("По умолчанию")){
            menu.Items.Add(name,null,(_,_)=>{
                if(LaunchIn(name,url))RememberBrowser(name);
                else MessageBox.Show(this,"Браузер недоступен. Выберите другой браузер.");
            });
        }
        menu.Closed+=(_,_)=>BeginInvoke(new Action(menu.Dispose));
        menu.Show(this,new Point(Math.Max(0,ClientSize.Width-menu.PreferredSize.Width-24),48));
    }
    static Uri? NotebookSite(PagesJob? job)=>job is {Kind:"laptop",History:false}&&
        Uri.TryCreate(Slots.Origin,UriKind.Absolute,out var site)&&site.Scheme==Uri.UriSchemeHttps?site:null;
    static bool LaunchIn(string family,string url){
        if(!url.StartsWith(PagesJob.Site,StringComparison.Ordinal)&&
            !(Slots.Origin.StartsWith("https://",StringComparison.Ordinal)&&Slots.Origin.EndsWith('/')&&url.StartsWith(Slots.Origin,StringComparison.Ordinal)))return false;
        ProcessStartInfo info;
        if(family=="По умолчанию")info=new(url){UseShellExecute=true};
        else {
            var path=BrowserPath(family);
            if(path==null)return false;
            info=new(path){UseShellExecute=false};
            info.ArgumentList.Add(url);
        }
        try{Process.Start(info)?.Dispose();return true;}
        catch(Exception ex) when(ex is System.ComponentModel.Win32Exception or InvalidOperationException){return false;}
    }
    CancellationTokenSource? connecting;
    Task connection=Task.CompletedTask;
    bool openingProfile;
    // The per-installation label never grants access. Browser authentication
    // and an explicit confirmation are required to associate it with an account.
    static string TesterSite=>Slots.Origin.StartsWith("https://",StringComparison.Ordinal)&&Slots.Origin.EndsWith('/')?Slots.Origin:PagesJob.Site;
    static string PairingPage(){
        if(TesterSite==PagesJob.Site)return PagesJob.Site+"#profile";
        Directory.CreateDirectory(Root);
        var file=Path.Combine(Root,"installation-id.txt");
        if(!File.Exists(file))File.WriteAllText(file,Guid.NewGuid().ToString("N"));
        if(!Guid.TryParseExact(File.ReadAllText(file),"N",out var id))return TesterSite+"#profile";
        return TesterSite+"#tester-profile/"+id.ToString("N");
    }
    void OpenMarket(System.Text.Json.JsonElement m){
        string? route=m.GetProperty("route").GetString();
        if(route=="draft"&&submitted&&confirmedReceipt!=null&&assignment?.Purpose=="sale"&&
            Guid.TryParseExact(assignment.Listing,"D",out var lot)){
            OpenInBrowser(TesterSite+"#tester-draft/"+lot.ToString("D"));
            return;
        }
        if(!LocalOnly||launch.Notebook!=null)return;
        if(route=="buy")OpenInBrowser(TesterSite+"#tester-buy");
        if(route=="guide"){
            var path=Path.Combine(AppContext.BaseDirectory,"ByteBridge-Journal.html");
            if(Slots.Portable&&File.Exists(path)){
                try{Process.Start(new ProcessStartInfo(path){UseShellExecute=true})?.Dispose();return;}
                catch(Exception ex) when(ex is System.ComponentModel.Win32Exception or InvalidOperationException){}
            }
            OpenInBrowser(TesterSite+"#tester-guide");
        }
        if(route=="sell"&&m.TryGetProperty("kind",out var field)&&field.GetString() is string k&&Plan.Options.ContainsKey(k))
            OpenInBrowser(TesterSite+"#tester-sale/"+k);
    }
    async Task OpenProfile(bool choose){
        if(openingProfile)return;
        if(!choose&&launch.Pages is { } job&&!submitted){
            openingProfile=true;
            try{
                connecting?.Cancel();
                await connection;
                if(submitted||IsDisposed)return;
                connection=ConnectTab(job,true);
                await connection;
                if(tabOpened||submitted||IsDisposed)return;
            }finally{openingProfile=false;}
        }
        OpenInBrowser(LocalOnly&&launch.Notebook==null?PairingPage():(NotebookSite(launch.Notebook)?.AbsoluteUri??(launch.Pages!=null?PagesJob.Site:TesterSite))+"#profile",choose);
    }
    bool tabOpened;
    async Task ConnectTab(PagesJob job,bool profile=false){
        using var lifetime=CancellationTokenSource.CreateLinkedTokenSource(updateCancel.Token);
        connecting=lifetime;
        lifetime.CancelAfter(TimeSpan.FromSeconds(profile?12:90));
        tabOpened=false;
        try{
            tabOpened=await TabReturn.SendAsync(job,PagesJob.Site+(profile?job.ProfileFragment:"#bb-connect"),lifetime.Token,onBrowser:RememberBrowser,notebookSite:NotebookSite(job));
        }catch(Exception ex) when(ex is OperationCanceledException or SocketException or IOException){}
        finally{connecting=null;}
    }
}
