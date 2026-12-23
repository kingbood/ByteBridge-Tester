using ByteBridge;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

try{
long now=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
if(args is ["--verify",string keyPath,string replyPath,string installation]){
    var envelope=JsonSerializer.Deserialize<AccountReply>(File.ReadAllBytes(replyPath),JsonSerializerOptions.Web)!;
    var claims=DeviceGrant.Verify(envelope.Proof!,File.ReadAllText(keyPath).Trim(),installation,now);
    Console.WriteLine($"Verified server reply for {claims.Tier} ({claims.State}). Features {string.Join(", ",claims.Features)}.");
    return;
}
if(args.Length!=0)throw new ArgumentException("Expected --verify <SPKI file> <response file> <installation>");
using var privateKey=ECDsa.Create(ECCurve.NamedCurves.nistP256);
string key=Convert.ToBase64String(privateKey.ExportSubjectPublicKeyInfo());
string id=Guid.NewGuid().ToString("N"),another=Guid.NewGuid().ToString("N");
var pro=new DeviceGrant(1,"ByteBridge.Tester","user",id,"PRO","TRIAL",now+86400000,now,now+3600000,1,
    ["scenario","queue"],new FounderInfo(37,now,30),true,true);
int count=0;
void Check(bool ok,string field){
    if(!ok)throw new InvalidOperationException(field);
    count++;
}
string Url(byte[] data)=>Convert.ToBase64String(data).TrimEnd('=').Replace('+','-').Replace('/','_');
DeviceProof Sign(DeviceGrant grant){
    var bytes=JsonSerializer.SerializeToUtf8Bytes(grant,JsonSerializerOptions.Web);
    return new(Url(bytes),Url(privateKey.SignData(bytes,HashAlgorithmName.SHA256,DSASignatureFormat.IeeeP1363FixedFieldConcatenation)));
}
void Reject(DeviceProof proof,string? alternateKey=null){
    try{DeviceGrant.Verify(proof,alternateKey??key,id,now);}
    catch(InvalidDataException){count++;return;}
    throw new Exception("Invalid proof accepted");
}
using(var foreign=ECDsa.Create(ECCurve.NamedCurves.nistP256))Reject(Sign(pro),Convert.ToBase64String(foreign.ExportSubjectPublicKeyInfo()));
Check(!DeviceGrant.ValidKey("bad")&&DeviceGrant.ValidKey(key),"key format");
Reject(Sign(pro with{DeviceId=another}));
Reject(Sign(pro with{V=2}));
Reject(Sign(pro with{Aud="other"}));
Reject(Sign(pro with{State="SUSPENDED"}));
Reject(Sign(pro with{State="EXPIRED"}));
Reject(Sign(pro with{EndsAt=now}));
Reject(Sign(pro with{ExpiresAt=now}));
Reject(Sign(pro with{ExpiresAt=now+DeviceGrant.MaxAge+1}));
Reject(Sign(pro with{IssuedAt=now+60001}));
Reject(Sign(pro) with{Payload=Sign(pro with{Tier="BUSINESS"}).Payload});
Check(DeviceGrant.Verify(Sign(pro with{State="CANCELLED"}),key,id,now).Has("scenario",now),"cancelled through end");
Check(!pro.Has("invalid",now)&&!pro.Has("scenario",pro.EndsAt!.Value),"unknown and expired feature");
Check(!DeviceGrant.ValidDevice("../../path"),"device id");
var handler=new Fake();
using var api=new SubscriptionApi(new Uri("http://127.0.0.1:39141/"),handler);
var store=new Store();
var session=new AccountSession(api,store,id,key,()=>now);
var token=Guid.NewGuid().ToString("N");
var deviceCode=Guid.NewGuid().ToString("N");
AccountDevice[] devices=[new(id,SubscriptionApi.Label(id)),new(another,"Second")];
AccountReply Reply(DeviceGrant grant)=>new(false,null,Sign(grant),devices);
handler.Handler=(operation,body,bearer)=>{
    Check(body.GetProperty("deviceId").GetString()==id&&bearer==null,"pair device, no session");
    if(operation=="pair")return Fake.Json(new PairStart("ABCD1234",deviceCode,now+300000));
    Check(operation=="poll"&&body.GetProperty("deviceCode").GetString()==deviceCode,"poll");
    return Fake.Json(Reply(pro) with{Token=token});
};
var start=await api.Pair(id,default);
Check(api.Confirmation(start.UserCode)=="http://127.0.0.1:39141/#bb-device/ABCD1234","trusted code URI");
var initial=await api.Poll(id,deviceCode,default);
session.AcceptPair(initial);
Check(session.Allows("scenario")&&!session.Allows("remote"),"entitlements");
handler.Handler=(operation,body,bearer)=>{
    Check(operation=="sync"&&bearer==token&&!body.TryGetProperty("activate",out _),"sync does not reactivate");
    return new(HttpStatusCode.ServiceUnavailable);
};
try{await session.Sync(false,default);}catch(AccountRejected error) when(error.Temporary){}
Check(session.Allows("scenario"),"network outage inside grace");
now+=3600001;
Check(!session.Allows("scenario")&&session.Saved!=null,"grace ends without losing account");
var renewed=pro with{IssuedAt=now,ExpiresAt=now+3600000,Revision=2,Tier="BUSINESS",State="ACTIVE"};
handler.Handler=(_,_,_)=>Fake.Json(Reply(renewed with{Actor="other"}));
try{await session.Sync(false,default);}catch(InvalidDataException){}
Check(!session.Allows("scenario"),"actor stays bound after offline expiry");
handler.Handler=(_,_,_)=>Fake.Json(Reply(renewed));
await session.Sync(false,default);
Check(session.Current()?.Tier=="BUSINESS","renewal");
handler.Handler=(operation,body,bearer)=>{
    Check(bearer==token,"token after remote device removal");
    if(operation=="deactivate"){
        Check(body.GetProperty("targetId").GetString()==another,"remote target");
        return Fake.Json(new AccountReply(Devices:[devices[0]]));
    }
    return Fake.Json(Reply(renewed) with{Devices=[devices[0]]});
};
await session.Deactivate(another,default);
Check(session.Allows("scenario")&&session.Saved!.Devices.Length==1,"remote removal preserves this device");
handler.Handler=(operation,body,bearer)=>{
    Check(operation=="deactivate"&&bearer==token,"deactivation token");
    Check(body.GetProperty("targetId").GetString()==id,"deactivate target");
    return Fake.Json(new AccountReply(Devices:[]));
};
await session.Deactivate(id,default);
Check(!session.Allows("scenario")&&session.Saved==null,"self deactivation revoked session");
session.AcceptPair(Reply(renewed with{Features=[],Activated=false}) with{Token=token,Devices=[]});
Check(!session.Allows("scenario"),"no entitlements while device quota exhausted");
handler.Handler=(operation,body,bearer)=>{
    Check(body.GetProperty("activate").GetBoolean()&&body.TryGetProperty("label",out _),"explicit activation");
    return Fake.Json(Reply(renewed));
};
await session.Sync(true,default);
Check(session.Allows("scenario"),"reactivation");
now-=120000;
Check(!session.Allows("scenario"),"clock rollback");
now+=120000;
handler.Handler=(_,_,_)=>Fake.Json(Reply(renewed with{Tier="FREE",State="EXPIRED",Features=[],Activated=false}));
await session.Sync(false,default);
Check(!session.Allows("scenario")&&session.Current()!.Founder?.Discount==30,"expiry preserves founder");
handler.Handler=(_,_,_)=>new(HttpStatusCode.Forbidden);
try{await session.Sync(false,default);}catch(AccountRejected error) when(error.InvalidSession){}
Check(session.Saved==null,"revoked");
session.AcceptPair(Reply(renewed) with{Token=token});
handler.Handler=(_,_,_)=>throw new HttpRequestException();
try{await session.Logout(default);}catch(HttpRequestException){}
Check(session.Saved==null,"offline logout");
#if WINDOWS
var folder=Directory.CreateTempSubdirectory("bb-subscription-test-");
try{
    const string site="https://beta.example.org/";
    var vault=new WindowsAccountVault(folder.FullName,site,key);
    var other=new WindowsAccountVault(folder.FullName,site,key);
    Check(vault.DeviceId==other.DeviceId&&DeviceGrant.ValidDevice(vault.DeviceId),"stable installation");
    var login=new SavedAccount(token,renewed.Actor,Sign(renewed with{DeviceId=vault.DeviceId}),devices,now);
    Check(vault.Replace(null,login),"DPAPI saved");
    var file=folder.GetFiles("Account-*.dat").Single();
    Check(!Encoding.UTF8.GetString(File.ReadAllBytes(file.FullName)).Contains(token),"token absent from plaintext");
    Check(other.Read()?.Token==token&&other.Read()?.Proof==login.Proof,"DPAPI recovered");
    Check(new WindowsAccountVault(folder.FullName,"https://other.example.org/",key).Read()==null,"origin isolation");
    Check(vault.Replace(login,null)&&!other.Replace(login,login),"concurrent logout wins");
    Check(!File.Exists(file.FullName),"local credentials removed");
}finally{
    foreach(var item in folder.EnumerateFiles())item.Delete();
    folder.Delete();
}
#endif
Console.WriteLine($"{count} subscription checks passed");
}catch(Exception error){
    Console.Error.WriteLine(error);
    Environment.ExitCode=1;
}

sealed class Store:IAccountVault {
    SavedAccount? current;
    public SavedAccount? Read()=>current;
    public bool Replace(SavedAccount? expected,SavedAccount? value){
        if(current!=expected)return false;
        current=value;return true;
    }
}
sealed class Fake:HttpMessageHandler {
    public Func<string,JsonElement,string?,HttpResponseMessage> Handler=null!;
    public static HttpResponseMessage Json(object value)=>new(HttpStatusCode.OK){
        Content=new StringContent(JsonSerializer.Serialize(value,JsonSerializerOptions.Web),Encoding.UTF8,"application/json")
    };
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken cancel){
        if(req.Method!=HttpMethod.Post||!req.RequestUri!.AbsolutePath.StartsWith("/v1/subscriptions/"))throw new InvalidDataException();
        using var doc=JsonDocument.Parse(await req.Content!.ReadAsStringAsync(cancel));
        return Handler(req.RequestUri.Segments.Last(),doc.RootElement,req.Headers.Authorization?.Parameter);
    }
}
