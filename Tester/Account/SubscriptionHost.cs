using System.Diagnostics;
using System.Reflection;

namespace ByteBridge;

sealed partial class MainForm {
    SubscriptionApi? subscriptionApi;
    AccountSession? account;
    string installationId="";
    bool accountBusy,accountOffline;
    string? accountNotice;
    PairStart? pairing;
    CancellationTokenSource? linkCancel;
    static long NowMs()=>DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    static string? SubscriptionKey(){
        string? key=typeof(Slots).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a=>a.Key=="SubscriptionPublicKey")?.Value?.Trim();
#if DEBUG
        if(Slots.Origin=="http://127.0.0.1:39141/"&&string.IsNullOrEmpty(key))
            key=Environment.GetEnvironmentVariable("BB_SUBSCRIPTION_PUBLIC_KEY")?.Trim();
#endif
        return DeviceGrant.ValidKey(key)?key:null;
    }

    bool AccountMode=>LocalOnly&&launch.Notebook==null&&assignment==null;
    void InitAccount(){
        if(!AccountMode||subscriptionApi!=null)return;
        try{
            var key=SubscriptionKey();
            if(key==null)return;
            var vault=new WindowsAccountVault(Root,Slots.Origin,key);
            subscriptionApi=new SubscriptionApi(new Uri(Slots.Origin));
            installationId=vault.DeviceId;
            account=new AccountSession(subscriptionApi,vault,installationId,key,NowMs);
            accountOffline=account.Saved!=null;
        }catch(Exception){
            accountNotice="Не удалось прочитать данные входа для этой учётной записи Windows.";
        }
    }

    // Only selected, non-secret fields are sent to the bundled page. Never
    // include the bearer token, device code, proof or raw HTTP error.
    object? AccountView(){
        if(!AccountMode)return null;
        try{
            var grant=account?.Current();
            var saved=account?.Saved;
            return new{
                available=account!=null, busy=accountBusy, offline=accountOffline,
                legacyScenario=SubscriptionKey()==null,
                signedIn=saved!=null, notice=accountNotice,
                pairing=pairing==null?null:new{code=pairing.UserCode,expiresAt=pairing.ExpiresAt},
                tier=grant?.Tier??"FREE",state=grant?.State??"FREE",endsAt=grant?.EndsAt,
                confirmedUntil=grant?.ExpiresAt,issuedAt=grant?.IssuedAt,
                displayName=grant?.DisplayName,
                features=grant?.Features??[],experimental=grant?.Experimental??[],
                activated=grant?.Activated==true,founder=grant?.Founder,beta=grant?.Beta==true,
                label=account!=null?SubscriptionApi.Label(installationId):null,
                devices=saved?.Devices.Select(d=>new{id=d.Id,label=d.Label,current=d.Id==installationId})
            };
        }catch(Exception){return new{available=false,notice="Данные входа временно недоступны."};}
    }
    void AccountChanged(){
        if(!IsDisposed&&!updateCancel.IsCancellationRequested)
            Send(new{type="accountState",account=AccountView()});
    }
    bool CanUseScenario(){
        // The public distribution has no pilot key. Keep the 1.6.54 sequential
        // runner available there. ProfessionalHost still requires signed rights.
        try{return AccountMode&&(SubscriptionKey()==null||account?.Allows("scenario")==true);}
        catch(Exception){return false;}
    }
    async Task MonitorAccount(){
        var ct=updateCancel.Token;
        if(account==null)return;
        try{
            while(!ct.IsCancellationRequested){
                if(!accountBusy&&account.Saved!=null)await AccountCommand("sync");
                await Task.Delay(TimeSpan.FromMinutes(10),ct);
            }
        }catch(OperationCanceledException){}
        catch(Exception){/* Account state must never close or cancel a diagnostic worker. */}
    }
    async Task PairAccount(CancellationToken cancel){
        if(account==null||subscriptionApi==null||account.Saved!=null)return;
        using var lifetime=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        linkCancel=lifetime;
        var challenge=await subscriptionApi.Pair(installationId,lifetime.Token);
        lifetime.Token.ThrowIfCancellationRequested();
        lifetime.CancelAfter(TimeSpan.FromMilliseconds(Math.Max(1,challenge.ExpiresAt-NowMs())));
        pairing=challenge;
        AccountChanged();
        OpenConfirmation();
        while(NowMs()<challenge.ExpiresAt){
            await Task.Delay(TimeSpan.FromSeconds(3),lifetime.Token);
            var reply=await subscriptionApi.Poll(installationId,challenge.DeviceCode,lifetime.Token);
            lifetime.Token.ThrowIfCancellationRequested();
            if(reply.Pending)continue;
            account.AcceptPair(reply);
            accountNotice="Вход подтверждён.";
            return;
        }
        accountNotice="Время подтверждения истекло. Запросите новый код.";
    }
    void OpenConfirmation(){
        if(pairing==null||subscriptionApi==null||NowMs()>=pairing.ExpiresAt)return;
        var url=subscriptionApi.Confirmation(pairing.UserCode);
        // Only a fixed origin plus an eight-character public user code. No
        // arbitrary browser URLs or command line switches from WebView.
        try{
            if(Slots.Origin=="http://127.0.0.1:39141/")
                Process.Start(new ProcessStartInfo(url){UseShellExecute=true})?.Dispose();
            else OpenInBrowser(url);
        }catch(Exception){accountNotice="Повторите открытие страницы подтверждения.";AccountChanged();}
    }
    async Task AccountCommand(string command,string? target=null){
        if(account==null||!AccountMode)return;
        if(command=="cancel"){linkCancel?.Cancel();return;}
        if(command=="open"){OpenConfirmation();return;}
        if(accountBusy)return;
        var ct=updateCancel.Token;
        accountBusy=true;
        accountNotice=null;
        try{
            AccountChanged();
            switch(command){
                case "pair":await PairAccount(ct);break;
                case "activate":
                    await account.Sync(true,ct);
                    accountNotice=account.Current()?.Activated==true?"Компьютер активирован.":
                        "Активация недоступна. Проверьте лимит устройств в профиле или отключите другой компьютер.";
                    break;
                case "deactivate" when target!=null:
                    await account.Deactivate(target,ct);
                    if(target==installationId)accountNotice="Компьютер отключён. Для повторной активации войдите снова.";
                    break;
                case "sync":await account.Sync(false,ct);break;
                case "logout":await account.Logout(ct);accountNotice="Вы вышли из аккаунта на этом компьютере.";break;
                default:return;
            }
            accountOffline=false;
        }catch(OperationCanceledException) when(linkCancel?.IsCancellationRequested==true){
            accountNotice=pairing!=null&&NowMs()>=pairing.ExpiresAt?"Код истёк. Запросите новый.":"Вход отменён.";
        }catch(AccountRejected error) when(error.InvalidSession){
            accountOffline=false;
            accountNotice=command=="pair"?"Вход не подтверждён. Получите новый код.":"Сеанс больше не действует. Войдите повторно.";
        }catch(Exception error) when(error is System.Net.Http.HttpRequestException or OperationCanceledException or AccountRejected {Temporary:true}){
            accountOffline=true;
            accountNotice=command=="logout"?"Вы вышли локально. Сеанс на сервере не закрыт. Управляйте устройствами на сайте.":
                "Сервер временно недоступен. Локальная диагностика работает.";
        }catch(Exception){
            accountNotice="Не удалось подтвердить права. Проверьте подключение и время компьютера.";
        }finally{
            accountBusy=false;
            pairing=null;
            linkCancel=null;
            AccountChanged();
        }
    }
}
