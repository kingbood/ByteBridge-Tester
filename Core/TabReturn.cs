using System.Net;
using System.Net.Sockets;
using System.Text;

namespace ByteBridge;

// Single-use handoff. No filesystem, command or plaintext report access.
// Only the original job holder can request and decrypt the result.
public static class TabReturn {
    public static int Port(string id)=>40000+Convert.ToInt32(id[..4],16)%8000;
    public static async Task<bool> SendAsync(PagesJob job,string link,CancellationToken cancel){
        using var lifetime=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        lifetime.CancelAfter(TimeSpan.FromMinutes(3));
        var port=Port(job.Id);
        using var listener=new TcpListener(IPAddress.Loopback,port);
        listener.ExclusiveAddressUse=true;
        listener.Start(4);
        while(!lifetime.IsCancellationRequested){
            using var client=await listener.AcceptTcpClientAsync(lifetime.Token);
            using var request=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            request.CancelAfter(TimeSpan.FromSeconds(2));
            try{
                var stream=client.GetStream();
                var bytes=new byte[8192];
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
                const string origin="https://kingbood.github.io";
                async Task Deny()=>await stream.WriteAsync("HTTP/1.1 403 Forbidden\r\nConnection: close\r\nContent-Length: 0\r\n\r\n"u8.ToArray(),request.Token);
                if(!Exact("Host","127.0.0.1:"+port)||!Exact("Origin",origin)){await Deny();continue;}
                bool preflight=lines[0]=="OPTIONS /bytebridge/result HTTP/1.1";
                if(!preflight&&(lines[0]!="GET /bytebridge/result HTTP/1.1"||!Exact("X-ByteBridge-Job",job.ReturnProof))){await Deny();continue;}
                string body=preflight?"":new Uri(link).Fragment;
                var response="HTTP/1.1 "+(preflight?"204 No Content":"200 OK")+"\r\n"+
                    "Access-Control-Allow-Origin: "+origin+"\r\nAccess-Control-Allow-Methods: GET\r\n"+
                    "Access-Control-Allow-Headers: X-ByteBridge-Job\r\nAccess-Control-Allow-Private-Network: true\r\n"+
                    "Cache-Control: no-store\r\nConnection: close\r\nContent-Type: text/plain\r\nContent-Length: "+body.Length+"\r\n\r\n"+body;
                await stream.WriteAsync(Encoding.ASCII.GetBytes(response),request.Token);
                if(!preflight)return true;
            }catch(Exception e)when(e is IOException or OperationCanceledException or SocketException){}
        }
        return false;
    }
}
