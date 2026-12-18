using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ByteBridge;

// Per-Windows-user recovery. Server evidence is checked separately against signed checkpoints.
internal static class ProgressStore {
    static readonly string Folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ByteBridge","Hardware Tester","Progress");
    static string FileAt(string scope)=>Path.Combine(Folder,scope.StartsWith("seller/")?
        "seller-"+Wire.Hash(scope)+".bbp":Wire.Hash("v1/"+scope)+".bbp");
    static byte[] Salt(string scope)=>Encoding.UTF8.GetBytes("ByteBridge progress 1/"+(scope.StartsWith("seller/")?Path.GetFileName(FileAt(scope)):scope));
    internal sealed record Binding(string Uri,string? Browser,long Saved);
    public static bool Remember(PagesJob job,string? browser)=>!job.Buyer&&!job.History&&
        Write("seller/"+job.Id,new Binding(job.SellerLaunch(),browser,DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
    public static IEnumerable<(Launch Start,Binding Data)> Sellers(){
        string[] paths;
        try{paths=Directory.GetFiles(Folder,"seller-*.bbp");}catch{yield break;}
        foreach(var path in paths){
            Launch start;Binding data;
            try{
                if(new FileInfo(path).Length>4096)continue;
                data=ReadAt<Binding>(path,Encoding.UTF8.GetBytes("ByteBridge progress 1/"+Path.GetFileName(path)))!;
                start=Launch.Parse([data.Uri]);
                var job=start.Pages??start.Notebook;
                if(job==null||job.Buyer||job.History||FileAt("seller/"+job.Id)!=path)continue;
                if(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()-data.Saved is <0 or >=172800000)continue;
            }catch{continue;}
            yield return (start,data);
        }
    }
    internal static IEnumerable<T> ServerRecords<T>(Func<T,string> scope) where T:class {
        string[] paths;
        try{paths=Directory.GetFiles(Folder,"seller-*.bbp");}catch{yield break;}
        foreach(var path in paths){
            T? data;
            try{
                if(new FileInfo(path).Length>8192)continue;
                data=ReadAt<T>(path,Encoding.UTF8.GetBytes("ByteBridge progress 1/"+Path.GetFileName(path)));
                if(data==null||FileAt(scope(data))!=path)continue;
            }catch{continue;}
            yield return data;
        }
    }
    public static void Clear(string scope){
        try{File.Delete(FileAt(scope));}catch{}
    }
    public static T? Read<T>(string scope) where T:class {
        return ReadAt<T>(FileAt(scope),Salt(scope));
    }
    static T? ReadAt<T>(string path,byte[] salt) where T:class {
        try{
            if(!File.Exists(path)||new FileInfo(path).Length>16000000)return null;
            return JsonSerializer.Deserialize<T>(ProtectedData.Unprotect(File.ReadAllBytes(path),salt,DataProtectionScope.CurrentUser),Wire.Opt);
        }catch{return null;}
    }
    public static bool Write<T>(string scope,T value){
        string path=FileAt(scope),temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            Directory.CreateDirectory(Folder);
            var bytes=ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(value,Wire.Opt),Salt(scope),DataProtectionScope.CurrentUser);
            using(var f=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){f.Write(bytes);f.Flush(true);}
            File.Move(temp,path,true);return true;
        }catch{return false;}
        finally{try{File.Delete(temp);}catch{}}
    }
    public static void Prune(){
        try{
            if(!Directory.Exists(Folder))return;
            foreach(var file in new DirectoryInfo(Folder).EnumerateFiles())
                if((file.Extension==".bbp"||file.Extension==".tmp")&&file.LastWriteTimeUtc<DateTime.UtcNow.AddDays(-2))file.Delete();
        }catch{}
    }
}
