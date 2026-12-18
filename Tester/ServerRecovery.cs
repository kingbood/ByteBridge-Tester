using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;

namespace ByteBridge;
sealed partial class Bridge {
    internal sealed record Session(string Origin,Assignment Job,byte[] Secret);
    internal sealed record Confirmed(double Seconds);
    internal bool Lost=>binding!=null&&pending is {IsCompletedSuccessfully:true}&&pending.Result=="";
    internal bool Mark(Assignment a,double seconds)=>ProgressStore.Write(Scope(a,Origin)+"/ack",new Confirmed(seconds));
    internal sealed record Chain(string Nonce,int Count,int Seq,double LastSec);
    internal static string RecordKey(Assignment a)=>"seller/online-"+a.Job;
    internal static string Scope(Assignment a,string origin)=>Wire.Hash("pilot/1/"+origin+"/"+a.Job+"/"+a.Challenge);
    string? binding;
    internal bool Started=>seq!=0;
    internal bool Save(Assignment a){
        var secret=key.ExportPkcs8PrivateKey();
        try{return ProgressStore.Write(RecordKey(a),new Session(Origin,a,secret));}
        finally{CryptographicOperations.ZeroMemory(secret);}
    }
    internal void Restore(Session session){
        try{
            if(session.Origin!=Origin)throw new Stop("Сервер изменился. Запросите проверку повторно.");
            key.ImportPkcs8PrivateKey(session.Secret,out _);
        }finally{CryptographicOperations.ZeroMemory(session.Secret);}
    }
    internal async Task Attach(Assignment a,string device,TestProgress? prior){
        binding=device;
        if(prior==null)return;
        if(pending!=null)await pending;
        var bytes=JsonSerializer.SerializeToUtf8Bytes(new{a.Job,a.Challenge,binding,resume=true,
            request=Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32)),offset=prior.Samples.Length,atSec=prior.Seconds},Wire.Opt);
        var signature=key.SignData(bytes,HashAlgorithmName.SHA256,DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        using var resp=await client.PostAsJsonAsync("v1/checkpoint",new {payload=Convert.ToBase64String(bytes),signature=Convert.ToBase64String(signature)});
        if(!resp.IsSuccessStatusCode)throw new Stop("Сервер не подтвердил сохранённый этап. Откройте объявление или заказ и запросите новое задание.");
        var chain=await resp.Content.ReadFromJsonAsync<Chain>();
        if(chain==null||chain.Seq<1||chain.Count<1||chain.Count>prior.Samples.Length||chain.Nonce.Length!=64)
            throw new Stop("Сервер вернул неизвестный профиль.");
        if(!Mark(a,chain.LastSec))throw new Stop("Не удалось сохранить подтверждение сервера.");
        seq=chain.Seq;
        next=chain.LastSec+15;
        pending=Task.FromResult(chain.Nonce);
        batch.Clear();
        foreach(var sample in prior.Samples.Skip(chain.Count))
            batch.Add(JsonSerializer.SerializeToElement(sample,Wire.Opt));
    }
}
