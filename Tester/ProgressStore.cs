using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ByteBridge;

// Per-Windows-user local recovery, never a source of signed/online test evidence.
internal static class ProgressStore {
    static readonly string Folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ByteBridge","Hardware Tester","Progress");
    static string FileAt(string scope)=>Path.Combine(Folder,Wire.Hash("v1/"+scope)+".bbp");
    static byte[] Salt(string scope)=>Encoding.UTF8.GetBytes("ByteBridge progress 1/"+scope);
    public static void Clear(string scope){
        try{File.Delete(FileAt(scope));}catch{}
    }
    public static T? Read<T>(string scope) where T:class {
        try{
            var path=FileAt(scope);
            if(!File.Exists(path)||new FileInfo(path).Length>16000000)return null;
            return JsonSerializer.Deserialize<T>(ProtectedData.Unprotect(File.ReadAllBytes(path),Salt(scope),DataProtectionScope.CurrentUser),Wire.Opt);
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
