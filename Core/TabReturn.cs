using System.Net;
using System.Net.Sockets;
using System.Text;

namespace ByteBridge;

// Single-use handoff. No filesystem, command or plaintext report access.
// Only the original job holder can request and decrypt the result.
public static class TabReturn {
    public static int Port(string id)=>40000+Convert.ToInt32(id[..4],16)%8000;
    public static async Task<bool> SendAsync(PagesJob job,string link,CancellationToken cancel,Action<System.Text.Json.JsonElement>? onCard=null,Action<string>? onBrowser=null,Uri? notebookSite=null){
        // Only the installed tester configuration can supply a pilot origin.
        // Never derive an allowed origin from request headers, command line or report data.
        if(notebookSite!=null&&(job.Kind!="laptop"||job.History||notebookSite.Scheme!=Uri.UriSchemeHttps||
            notebookSite.UserInfo!=""||notebookSite.PathAndQuery!="/"||notebookSite.Fragment!=""))
            throw new ArgumentException("Недопустимый адрес сайта.");
        var origin=notebookSite?.GetLeftPart(UriPartial.Authority)??"https://kingbood.github.io";
        using var lifetime=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        lifetime.CancelAfter(TimeSpan.FromMinutes(3));
        var port=Port(job.Id);
        using var listener=new TcpListener(IPAddress.Loopback,port);
        listener.ExclusiveAddressUse=true;
        listener.Start(4);
        bool delivered=false;
        try{
        while(!lifetime.IsCancellationRequested){
            using var client=await listener.AcceptTcpClientAsync(lifetime.Token);
            using var request=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            request.CancelAfter(TimeSpan.FromSeconds(2));
            try{
                var stream=client.GetStream();
                var bytes=new byte[delivered?65536:8192];
                int n=0;
                while(n<bytes.Length){
                    int len=await stream.ReadAsync(bytes.AsMemory(n),request.Token);
                    if(len==0)break;
                    n+=len;
                    if(bytes.AsSpan(0,n).IndexOf("\r\n\r\n"u8)>=0)break;
                }
                var header=Encoding.ASCII.GetString(bytes,0,n);
                if(!header.EndsWith("\r\n\r\n",StringComparison.Ordinal))continue;
                var lines=header.Split("\r\n");
                bool Exact(string key,string expected){
                    var values=lines.Skip(1).Where(l=>l.StartsWith(key+":",StringComparison.OrdinalIgnoreCase)).ToArray();
                    return values.Length==1&&values[0][(key.Length+1)..].Trim()==expected;
                }
                async Task Deny()=>await stream.WriteAsync("HTTP/1.1 403 Forbidden\r\nConnection: close\r\nContent-Length: 0\r\n\r\n"u8.ToArray(),request.Token);
                if(!Exact("Host","127.0.0.1:"+port)||!Exact("Origin",origin)){await Deny();continue;}
                string path=delivered?"/bytebridge/comparison":"/bytebridge/result";
                bool preflight=lines[0]=="OPTIONS "+path+" HTTP/1.1";
                string fragment=new Uri(link).Fragment;
                System.Text.Json.JsonElement? card=null;
                if(!preflight){
                    if(lines[0]!="GET "+path+" HTTP/1.1"){await Deny();continue;}
                    if(delivered){
                        const string prefix="X-ByteBridge-Job:";
                        var token=lines.FirstOrDefault(l=>l.StartsWith(prefix,StringComparison.OrdinalIgnoreCase));
                        if(token==null||(card=job.Comparison(token[prefix.Length..].Trim(),fragment))==null){await Deny();continue;}
                    }else if(!Exact("X-ByteBridge-Job",job.ReturnProof)){await Deny();continue;}
                }
                string body=preflight||delivered?"":fragment;
                var response="HTTP/1.1 "+(preflight?"204 No Content":"200 OK")+"\r\n"+
                    "Access-Control-Allow-Origin: "+origin+"\r\nAccess-Control-Allow-Methods: GET\r\n"+
                    "Access-Control-Expose-Headers: X-ByteBridge-Card\r\nX-ByteBridge-Card: 2\r\n"+
                    "Access-Control-Allow-Headers: X-ByteBridge-Job\r\nAccess-Control-Allow-Private-Network: true\r\n"+
                    "Cache-Control: no-store\r\nConnection: close\r\nContent-Type: text/plain\r\nContent-Length: "+body.Length+"\r\n\r\n"+body;
                await stream.WriteAsync(Encoding.ASCII.GetBytes(response),request.Token);
                if(!preflight){
                    if(card.HasValue){onCard?.Invoke(card.Value);return true;}
                    // Only a request authenticated by the original job may set the browser.
                    var agent=lines.FirstOrDefault(l=>l.StartsWith("User-Agent:",StringComparison.OrdinalIgnoreCase))??"";
                    var browser=agent.Contains("YaBrowser/")?"Яндекс":agent.Contains("Edg/")?"Edge":
                        agent.Contains("Firefox/")?"Firefox":agent.Contains("OPR/")?"Opera":
                        agent.Contains("Vivaldi/")?"Vivaldi":agent.Contains("Chrome/")?"Chrome":null;
                    if(browser!=null)onBrowser?.Invoke(browser);
                    delivered=true;
                    if((!job.Buyer&&!job.History)||onCard==null)return true;
                    lifetime.CancelAfter(TimeSpan.FromSeconds(job.History?45:15));
                }
            }catch(Exception e)when(e is IOException or OperationCanceledException or SocketException){}
        }
        }catch(OperationCanceledException)when(delivered){}
        return delivered;
    }
}
