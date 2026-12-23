using System.Net.Http;

namespace ByteBridge;

// Not webview state. This record never crosses the native boundary.
internal sealed record SavedAccount(string Token,string Actor,DeviceProof? Proof,AccountDevice[] Devices,long LastSeen);
internal interface IAccountVault {
    SavedAccount? Read();
    bool Replace(SavedAccount? expected,SavedAccount? value);
}
internal sealed class AccountSession(SubscriptionApi api,IAccountVault vault,string deviceId,string publicKey,Func<long> clock) {
    // Limit stale rights after clock rollback. Network failure never replaces a
    // valid proof; malformed signed data or explicit denial invalidates it.
    internal SavedAccount? Saved=>vault.Read();
    internal DeviceGrant? Current(){
        var saved=Saved;
        if(saved?.Proof==null)return null;
        long now=clock();
        try{
            if(now<saved.LastSeen-60_000)throw new InvalidDataException();
            var grant=DeviceGrant.Verify(saved.Proof,publicKey,deviceId,now);
            if(grant.Actor!=saved.Actor)throw new InvalidDataException();
            if(now-saved.LastSeen>=60_000&&!vault.Replace(saved,saved with{LastSeen=now}))return null;
            return grant;
        }catch(Exception){
            vault.Replace(saved,saved with{Proof=null,Devices=[]});
            return null;
        }
    }
    internal bool Allows(string key)=>Current()?.Has(key,clock())==true;

    internal void AcceptPair(AccountReply reply){
        if(reply.Pending||string.IsNullOrEmpty(reply.Token))throw new InvalidDataException();
        Accept(null,reply.Token,reply);
    }
    void Accept(SavedAccount? old,string token,AccountReply reply){
        long now=clock();
        var grant=DeviceGrant.Verify(reply.Proof??throw new InvalidDataException(),publicKey,deviceId,now);
        if(old!=null&&old.Actor!=grant.Actor)throw new InvalidDataException();
        if(old?.Proof!=null){
            DeviceGrant? previous=null;
            try{previous=DeviceGrant.Verify(old.Proof,publicKey,deviceId,now);}catch(InvalidDataException){}
            if(previous!=null&&(previous.IssuedAt>grant.IssuedAt||previous.Revision>grant.Revision))
                throw new InvalidDataException();
        }
        if(!vault.Replace(old,new SavedAccount(token,grant.Actor,reply.Proof,reply.DeviceList(),now)))
            throw new IOException("Сессия изменена в другом окне или недоступна запись.");
    }
    internal async Task Sync(bool activate,CancellationToken cancel){
        var old=Saved??throw new InvalidOperationException();
        try{
            var reply=await api.Sync(deviceId,old.Token,activate,cancel);
            Accept(old,old.Token,reply);
        }catch(AccountRejected error) when(error.InvalidSession){
            vault.Replace(old,null);throw;
        }catch(Exception e) when(e is not HttpRequestException and not OperationCanceledException &&
                                 e is not AccountRejected {Temporary:true}){
            vault.Replace(old,old with{Proof=null,Devices=[]});throw;
        }
    }
    internal async Task Deactivate(string targetId,CancellationToken cancel){
        var old=Saved??throw new InvalidOperationException();
        if(!DeviceGrant.ValidDevice(targetId)||!old.Devices.Any(d=>d.Id==targetId))
            throw new InvalidOperationException();
        try{
            var reply=await api.Deactivate(deviceId,old.Token,targetId,cancel);
            // Deactivating this installation revokes its bearer session too.
            if(targetId==deviceId){
                if(!vault.Replace(old,null))throw new IOException();
                return;
            }
            if(!vault.Replace(old,old with{Devices=reply.DeviceList()}))
                throw new IOException();
        }catch(AccountRejected e) when(e.InvalidSession){
            vault.Replace(old,null);throw;
        }
        await Sync(false,cancel);
    }
    internal async Task Logout(CancellationToken cancel){
        var old=Saved;
        if(old==null)return;
        // The local session is removed even if the server is unavailable.
        if(!vault.Replace(old,null))throw new IOException();
        try{await api.Logout(deviceId,old.Token,cancel);}
        catch(AccountRejected e) when(e.InvalidSession){}
    }
}
