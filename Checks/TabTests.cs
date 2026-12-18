using ByteBridge;
using System.Security.Cryptography;
using System.Text;
static class TabTests {
    public static async Task Run(){
        string id=Guid.NewGuid().ToString("N"),key=Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        var job=PagesJob.Parse("bytebridge://pages/gpu/"+id+"/"+key)!;
        string hash="#bb-result/"+id+"."+new string('x',60);
        using var lifetime=new CancellationTokenSource(10000);
        string? browser=null;
        var task=TabReturn.SendAsync(job,PagesJob.Site+hash,lifetime.Token,onBrowser:name=>browser=name);
        using var client=new HttpClient(new HttpClientHandler{UseProxy=false});
        var proof=Convert.ToHexStringLower(HMACSHA256.HashData(Convert.FromHexString(key),Encoding.ASCII.GetBytes("bb-tab-v1/"+id)));
        async Task<string> Request(string method,string origin,string token){
            using var request=new HttpRequestMessage(new HttpMethod(method),"http://127.0.0.1:"+TabReturn.Port(id)+"/bytebridge/result");
            request.Headers.Add("Origin",origin);
            request.Headers.TryAddWithoutValidation("User-Agent","Chrome/116 YaBrowser/24");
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
        if(browser!="Яндекс"||job.ProfileFragment.Contains(proof))throw new Exception("Browser handoff failed");
        var buyer=PagesJob.Parse("bytebridge://order/gpu/"+id+"/"+key+"/1200/2/640")!;
        var data=Encoding.UTF8.GetBytes("""{"rows":[["GPU","64","+3","67"]]}""");
        byte[] nonce=RandomNumberGenerator.GetBytes(12),cipher=new byte[data.Length],tag=new byte[16];
        using var aes=new AesGcm(Convert.FromHexString(key),16);
        aes.Encrypt(nonce,data,cipher,tag,Encoding.UTF8.GetBytes("bb-compare-v1/"+hash));
        string sealedCard=Convert.ToBase64String([..nonce,..cipher,..tag]);
        if(buyer.Comparison(sealedCard,hash)==null||buyer.Comparison(sealedCard,hash+"X")!=null||
            buyer.Comparison("not-base64",hash)!=null)throw new Exception("Card binding failed");
        tag[0]^=1;
        if(buyer.Comparison(Convert.ToBase64String([..nonce,..cipher,..tag]),hash)!=null)throw new Exception("Card authentication failed");
        var notebook=PagesJob.LaptopJob(id,key);
        const string pilot="https://beta.example.invalid";
        var pilotTask=TabReturn.SendAsync(notebook,PagesJob.Site+"#laptop/fixture",lifetime.Token,notebookSite:new Uri(pilot));
        try{await Request("GET",site,proof);throw new Exception("Pilot report reached Pages");}
        catch(HttpRequestException){}
        if(await Request("GET",pilot,proof)!="#laptop/fixture"||!await pilotTask)throw new Exception("Pilot notebook return");
        Console.WriteLine("Pilot notebook handoff restricted to configured origin passed");
        Console.WriteLine("Comparison authentication and report binding passed");
        Console.WriteLine("Original tab handoff, wrong origin, wrong job and preflight passed");
    }
}
