using ByteBridge;
using System.Security.Cryptography;
using System.Text;
static class TabTests {
    public static async Task Run(){
        string id=Guid.NewGuid().ToString("N"),key=Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        var job=PagesJob.Parse("bytebridge://pages/gpu/"+id+"/"+key)!;
        string hash="#bb-result/"+id+"."+new string('x',60);
        using var lifetime=new CancellationTokenSource(10000);
        var task=TabReturn.SendAsync(job,PagesJob.Site+hash,lifetime.Token);
        using var client=new HttpClient(new HttpClientHandler{UseProxy=false});
        var proof=Convert.ToHexStringLower(HMACSHA256.HashData(Convert.FromHexString(key),Encoding.ASCII.GetBytes("bb-tab-v1/"+id)));
        async Task<string> Request(string method,string origin,string token){
            using var request=new HttpRequestMessage(new HttpMethod(method),"http://127.0.0.1:"+TabReturn.Port(id)+"/bytebridge/result");
            request.Headers.Add("Origin",origin);
            if(method=="GET")request.Headers.Add("X-ByteBridge-Job",token);
            using var response=await client.SendAsync(request,lifetime.Token);
            response.EnsureSuccessStatusCode();
            if(response.Headers.GetValues("Access-Control-Allow-Origin").Single()!=origin)throw new Exception("CORS");
            return await response.Content.ReadAsStringAsync();
        }
        const string site="https://kingbood.github.io";
        foreach(var (origin,token) in new[]{("https://example.invalid",proof),(site,"wrong")}){
            try{await Request("GET",origin,token);throw new Exception("Unexpected access");}
            catch(HttpRequestException){}
        }
        if(await Request("OPTIONS",site,"")!=""||await Request("GET",site,proof)!=hash||!await task)throw new Exception("tab return");
        Console.WriteLine("Original tab handoff, wrong origin, wrong job and preflight passed");
    }
}
