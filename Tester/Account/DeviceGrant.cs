using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ByteBridge;

// All timestamps are UTC Unix milliseconds. The feature list in this proof,
// rather than the displayed plan, authorizes new local automation.
internal sealed record DeviceProof(string Payload,string Signature);
internal sealed record FounderInfo(int Number,long JoinedAt,int Discount);
internal sealed record AccountDevice(string Id,string Label);
internal sealed record DeviceGrant(
    int V,string Aud,string Actor,string DeviceId,string Tier,string State,
    long? EndsAt,long IssuedAt,long ExpiresAt,long Revision,string[] Features,
    FounderInfo? Founder,bool Beta,bool Activated,string? DisplayName=null,string[]? Experimental=null) {
    internal const long MaxAge=72*60*60*1000L;
    static readonly HashSet<string> Keys=[
        "multiTest","multiGpu","scenario","queue","loops","compare","cloudHistory",
        "remote","pdf","corporate","testerOffers","badges"
    ];
    internal bool ActiveAt(long now)=>now>=IssuedAt-60_000&&now<ExpiresAt&&
        (Tier=="FREE"||EndsAt==null||now<EndsAt);
    internal bool Has(string key,long now)=>ActiveAt(now)&&Keys.Contains(key)&&Features.Contains(key);
    static byte[] Decode(string value,int max){
        if(string.IsNullOrEmpty(value)||value.Length>max||
           !Regex.IsMatch(value,@"\A[A-Za-z0-9_-]+\z",RegexOptions.CultureInvariant))throw new InvalidDataException();
        return Convert.FromBase64String(value.Replace('-','+').Replace('_','/')+new string('=',(4-value.Length%4)%4));
    }
    internal static bool ValidKey(string? publicKey){
        if(string.IsNullOrWhiteSpace(publicKey)||publicKey.Length>256)return false;
        try{using var verifier=Key(publicKey);return true;}catch(Exception){return false;}
    }
    static ECDsa Key(string publicKey){
        var bytes=Convert.FromBase64String(publicKey);
        var key=ECDsa.Create();
        try{
            key.ImportSubjectPublicKeyInfo(bytes,out int read);
            if(read!=bytes.Length||key.ExportParameters(false).Curve.Oid.Value!=ECCurve.NamedCurves.nistP256.Oid.Value)
                throw new InvalidDataException();
            return key;
        }catch{key.Dispose();throw;}
    }
    // Never use unsigned fallback fields (including those outside payload).
    internal static DeviceGrant Verify(DeviceProof proof,string publicKey,string deviceId,long now){
        if(proof==null)throw new InvalidDataException();
        var payload=Decode(proof.Payload,32768);
        var signature=Decode(proof.Signature,86);
        using var verifier=Key(publicKey);
        if(signature.Length!=64||!verifier.VerifyData(payload,signature,HashAlgorithmName.SHA256,
                DSASignatureFormat.IeeeP1363FixedFieldConcatenation))
            throw new InvalidDataException();
        var grant=JsonSerializer.Deserialize<DeviceGrant>(payload,JsonSerializerOptions.Web);
        if(grant==null||grant.V!=1||grant.Aud!="ByteBridge.Tester"||
           grant.DeviceId!=deviceId||!ValidDevice(deviceId)||string.IsNullOrWhiteSpace(grant.Actor)||grant.Actor.Length>256||
           grant.Tier is not ("FREE" or "PRO" or "BUSINESS")||
           grant.State is not ("FREE" or "TRIAL" or "ACTIVE" or "CANCELLED" or "EXPIRED" or "SUSPENDED")||
           grant.Tier!="FREE"&&grant.State is ("FREE" or "SUSPENDED" or "EXPIRED")||
           grant.IssuedAt<=0||grant.IssuedAt>=grant.ExpiresAt||grant.ExpiresAt-grant.IssuedAt>MaxAge||
           grant.Revision<0||grant.Features==null||grant.Features.Length>128||
           grant.Features.Any(k=>string.IsNullOrWhiteSpace(k)||k.Length>100)||
           grant.Founder is {Number:<=0} or {Discount:<0 or >100}||
           !grant.ActiveAt(now))throw new InvalidDataException();
        return grant;
    }
    internal static bool ValidDevice(string? id)=>id!=null&&Regex.IsMatch(id,@"\A[a-f0-9]{32}\z");
}

internal sealed record PairStart(string UserCode,string DeviceCode,long ExpiresAt);
internal sealed record AccountReply(bool Pending=false,string? Token=null,DeviceProof? Proof=null,
    AccountDevice[]? Devices=null,bool Ok=false){
    internal AccountDevice[] DeviceList(){
        if(Devices==null||Devices.Length>512||Devices.Any(d=>d==null||!DeviceGrant.ValidDevice(d.Id)||
                string.IsNullOrWhiteSpace(d.Label)||d.Label.Length>128)||
           Devices.Select(d=>d.Id).Distinct().Count()!=Devices.Length)throw new InvalidDataException();
        return Devices;
    }
}
