using ByteBridge;
using System.Security.Cryptography;

static class UpdateTests {
    public static async Task Run(string directory,string installed){
        const string origin="http://127.0.0.1:39141/";
        var first=File.ReadAllBytes(Path.Combine(directory,"stable.json"));
        var second=File.ReadAllBytes(Path.Combine(directory,"dev.json"));
        var stable=Updates.Verify(first,origin,"stable");
        var dev=Updates.Verify(second,origin,"dev");
        void Reject(Action action){
            try{action();}catch(Exception e)when(e is InvalidDataException or CryptographicException or FormatException){return;}
            throw new Exception("Invalid release accepted");
        }
        Reject(()=>Updates.Verify(second,origin,"stable"));
        Reject(()=>Updates.Verify(first,"https://other.invalid/","stable"));
        var bad=first.ToArray();
        bad[70]=bad[70]==65?(byte)66:(byte)65;
        Reject(()=>Updates.Verify(bad,origin));
        var root=Directory.CreateTempSubdirectory();
        try{
            int count=0;
            Task<Stream> Get(string hash,CancellationToken ct){
                count++;
                return Task.FromResult<Stream>(File.OpenRead(Path.Combine(directory,"objects",hash+".bin")));
            }
            string PathAt(string name)=>Path.Combine(root.FullName,name);
            var target=PathAt("next");
            await Updates.Stage(dev,installed,target,Get,_=>{},default);
            if(!Updates.Complete(dev,target)||count!=dev.Files.Count(f=>!Updates.Matches(Path.Combine(installed,f.Path),f)))throw new Exception("delta");
            Console.WriteLine($"Stable to dev, {count} downloads of {dev.Files.Length}");
            File.WriteAllText(Path.Combine(target,"other.dll"),"stale");
            if(Updates.Complete(dev,target))throw new Exception("unexpected file");
            File.Delete(Path.Combine(target,"other.dll"));
            File.WriteAllText(Path.Combine(target,"ui","index.html"),"bad");
            if(Updates.Complete(dev,target))throw new Exception("tamper");
            await Updates.Stage(stable,target,PathAt("back"),Get,_=>{},default);
            if(!Updates.Complete(stable,PathAt("back")))throw new Exception("return");
            try{
                await Updates.Stage(dev,installed,PathAt("fail"),(_,_)=>Task.FromResult<Stream>(new MemoryStream([1,2,3])),_=>{},default);
                throw new Exception("corrupted file accepted");
            }catch(InvalidDataException){}
            await Updates.Stage(stable,PathAt("empty"),PathAt("full"),Get,_=>{},default);
            if(!Updates.Complete(stable,PathAt("full")))throw new Exception("full download");
            Console.WriteLine("Signed feeds, origin, tamper, interrupted download, all objects and return to stable passed");
        }finally{root.Delete(true);}
    }
}
