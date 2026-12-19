using ByteBridge;
using System.Security.Cryptography;
using System.Text.Json.Nodes;

static class UpdateTests {
    public static async Task Run(string directory,string installed){
        var origin=Environment.GetEnvironmentVariable("BB_VERIFY_ORIGIN")??"http://127.0.0.1:39141/";
        var raw=File.ReadAllBytes(Path.Combine(directory,"beta.json"));
        var release=Updates.Verify(raw,origin);
        void Reject(Action action){
            try{action();}catch(Exception e)when(e is InvalidDataException or CryptographicException or FormatException){return;}
            throw new Exception("Invalid release accepted");
        }
        Reject(()=>Updates.Verify(raw,origin,"dev"));
        Reject(()=>Updates.Verify(raw,origin,"stable"));
        Reject(()=>Updates.Verify(raw,origin=="https://other.invalid/"?"https://another.invalid/":"https://other.invalid/"));
        var envelope=JsonNode.Parse(raw)!;
        var payload=Convert.FromBase64String(envelope["payload"]!.GetValue<string>());
        payload[60]^=1;
        envelope["payload"]=Convert.ToBase64String(payload);
        Reject(()=>Updates.Verify(System.Text.Encoding.UTF8.GetBytes(envelope.ToJsonString()),origin));
        var root=Directory.CreateTempSubdirectory();
        try{
            int count=0;
            Task<Stream> Get(string hash,CancellationToken ct){
                count++;
                return Task.FromResult<Stream>(File.OpenRead(Path.Combine(directory,"objects",hash+".bin")));
            }
            string PathAt(string name)=>Path.Combine(root.FullName,name);
            var target=PathAt("next");
            await Updates.Stage(release,installed,target,Get,_=>{},default);
            if(!Updates.Complete(release,target)||count!=release.Files.Count(f=>!Updates.Matches(Path.Combine(installed,f.Path),f)))throw new Exception("delta");
            Console.WriteLine($"Version {release.Version}, {count} downloads of {release.Files.Length}");
            File.WriteAllText(Path.Combine(target,"other.dll"),"stale");
            if(Updates.Complete(release,target))throw new Exception("unexpected file");
            File.Delete(Path.Combine(target,"other.dll"));
            File.WriteAllText(Path.Combine(target,"ui","index.html"),"bad");
            if(Updates.Complete(release,target))throw new Exception("tamper");
            count=0;
            await Updates.Stage(release,target,PathAt("fixed"),Get,_=>{},default);
            if(count!=1||!Updates.Complete(release,PathAt("fixed")))throw new Exception("repair");
            try{
                await Updates.Stage(release,target,PathAt("fail"),(_,_)=>Task.FromResult<Stream>(new MemoryStream([1,2,3])),_=>{},default);
                throw new Exception("corrupted file accepted");
            }catch(InvalidDataException){}
            await Updates.Stage(release,PathAt("empty"),PathAt("full"),Get,_=>{},default);
            if(!Updates.Complete(release,PathAt("full")))throw new Exception("full download");
            Console.WriteLine("Signed GitHub feed, origin, tamper, interrupted download, all objects and repair passed");
        }finally{root.Delete(true);}
    }
}
