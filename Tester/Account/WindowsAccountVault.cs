using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ByteBridge;

// Dedicated account scope; do not use ProgressStore (two-day retention).
internal sealed class WindowsAccountVault : IAccountVault {
    readonly string file;
    readonly byte[] entropy;
    readonly string mutex;
    internal string DeviceId {get;}
    internal WindowsAccountVault(string root,string origin,string key){
        Directory.CreateDirectory(root);
        entropy=SHA256.HashData(Encoding.UTF8.GetBytes("ByteBridge account v1\n"+origin+"\n"+key));
        file=Path.Combine(root,"Account-"+Convert.ToHexString(entropy)[..24]+".dat");
        mutex=@"Local\ByteBridge.Account."+Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(root)))[..24];
        DeviceId=Guarded(()=>InstallationId(root));
    }
    internal static string InstallationId(string root){
        string path=Path.Combine(root,"installation-id.txt");
        if(!File.Exists(path)){
            try{
                using var handle=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
                handle.Write(Encoding.ASCII.GetBytes(Guid.NewGuid().ToString("N")));
            }catch(IOException) when(File.Exists(path)){}
        }
        if(new FileInfo(path).Length>128||!Guid.TryParseExact(File.ReadAllText(path),"N",out var id))
            throw new InvalidDataException("Не распознан номер установки.");
        return id.ToString("N");
    }
    T Guarded<T>(Func<T> action){
        using var gate=new Mutex(false,mutex);
        try{if(!gate.WaitOne(500))throw new IOException();}
        catch(AbandonedMutexException){}
        try{return action();}finally{gate.ReleaseMutex();}
    }
    SavedAccount? Load(){
        if(!File.Exists(file))return null;
        if(new FileInfo(file).Length>512*1024)return null;
        try{
            var json=ProtectedData.Unprotect(File.ReadAllBytes(file),entropy,DataProtectionScope.CurrentUser);
            return JsonSerializer.Deserialize<SavedAccount>(json,JsonSerializerOptions.Web);
        }catch(Exception e) when(e is CryptographicException or JsonException){return null;}
    }
    public SavedAccount? Read()=>Guarded(Load);
    public bool Replace(SavedAccount? expected,SavedAccount? value)=>Guarded(()=>{
        var old=Load();
        if(old?.Token!=expected?.Token||old?.Proof!=expected?.Proof)return false;
        if(value==null){File.Delete(file);return true;}
        if(old!=null&&value.LastSeen<old.LastSeen)value=value with {LastSeen=old.LastSeen};
        string tmp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            var json=JsonSerializer.SerializeToUtf8Bytes(value,JsonSerializerOptions.Web);
            File.WriteAllBytes(tmp,ProtectedData.Protect(json,entropy,DataProtectionScope.CurrentUser));
            File.Move(tmp,file,true);return true;
        }finally{if(File.Exists(tmp))File.Delete(tmp);}
    });
}
