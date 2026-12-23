using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ByteBridge;

internal sealed class AccountRejected(HttpStatusCode status):Exception {
    internal bool InvalidSession=>status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.Conflict;
    internal bool Temporary=>(int)status>=500||status is HttpStatusCode.TooManyRequests or HttpStatusCode.RequestTimeout;
}

// Only known operations can be invoked. Neither the origin nor a redirect
// target comes from a page, a report, the user code or the pairing response.
internal sealed class SubscriptionApi : IDisposable {
    readonly HttpClient client;
    readonly Uri site;
    internal SubscriptionApi(Uri origin,HttpMessageHandler? handler=null){
        if(!origin.IsAbsoluteUri||origin.UserInfo!=""||origin.Query!=""||origin.Fragment!=""||
           !origin.AbsoluteUri.EndsWith('/')||
           origin.Scheme!="https"&&origin.AbsoluteUri!="http://127.0.0.1:39141/")
            throw new ArgumentException("Неверный адрес службы аккаунтов");
        site=origin;
        client=new HttpClient(handler??new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false}){
            BaseAddress=new Uri(origin,"v1/subscriptions/"),Timeout=TimeSpan.FromSeconds(10),MaxResponseContentBufferSize=131072
        };
    }
    static bool Secret(string? value)=>value is {Length:>=24 and <=4096}&&
        Regex.IsMatch(value,@"\A[a-zA-Z0-9._~-]+\z");
    async Task<T> Post<T>(string command,object fields,string? bearer,CancellationToken cancel) where T:class {
        using var request=new HttpRequestMessage(HttpMethod.Post,command){Content=JsonContent.Create(fields)};
        if(bearer!=null){
            if(!Secret(bearer))throw new InvalidDataException();
            request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",bearer);
        }
        using var response=await client.SendAsync(request,cancel).ConfigureAwait(false);
        if(!response.IsSuccessStatusCode)throw new AccountRejected(response.StatusCode);
        return await response.Content.ReadFromJsonAsync<T>(cancel).ConfigureAwait(false)??throw new InvalidDataException();
    }
    internal static string Label(string deviceId)=>"ByteBridge Tester · "+deviceId[..6].ToUpperInvariant();
    internal async Task<PairStart> Pair(string deviceId,CancellationToken cancel){
        var response=await Post<PairStart>("pair",new {deviceId,label=Label(deviceId)},null,cancel);
        long now=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if(!ValidCode(response.UserCode)||!Secret(response.DeviceCode)||
           response.ExpiresAt<=now||response.ExpiresAt>now+20*60_000)throw new InvalidDataException();
        return response;
    }
    static bool ValidCode(string? code)=>code!=null&&Regex.IsMatch(code,@"\A[A-Z0-9]{8}\z");
    internal string Confirmation(string userCode)=>ValidCode(userCode)?new Uri(site,"#bb-device/"+userCode).AbsoluteUri:
        throw new InvalidDataException();
    internal async Task<AccountReply> Poll(string deviceId,string deviceCode,CancellationToken cancel){
        var reply=await Post<AccountReply>("poll",new {deviceId,deviceCode},null,cancel);
        if(!reply.Pending&&!Secret(reply.Token))throw new InvalidDataException();
        return reply;
    }
    internal Task<AccountReply> Sync(string deviceId,string token,bool activate,CancellationToken cancel)=>
        Post<AccountReply>("sync",activate?new {deviceId,activate=true,label=Label(deviceId)}:(object)new {deviceId},token,cancel);
    internal Task<AccountReply> Deactivate(string deviceId,string token,string targetId,CancellationToken cancel)=>
        Post<AccountReply>("deactivate",new {deviceId,targetId},token,cancel);
    internal async Task Logout(string deviceId,string token,CancellationToken cancel){
        if(!(await Post<AccountReply>("logout",new {deviceId},token,cancel)).Ok)throw new InvalidDataException();
    }
    public void Dispose()=>client.Dispose();
}
