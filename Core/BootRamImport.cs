using System.Text.Json;
using System.Text.RegularExpressions;

namespace ByteBridge;

// Removable media is untrusted. Never turn its contents into an online job,
// authenticated device ID, time of measurement or proof of this computer.
public sealed record BootRamImport(string Id,string State,long AvailablePages,long TargetPages,long AllocatedPages,
    long VerifiedPages,long FullPages,int PatternsCompleted,int Errors,string? FaultAddress) {
    public static BootRamImport Read(byte[] data){
        static Stop Invalid()=>new("Не удалось проверить формат отчёта ByteBridge Memory Test.");
        if(data.Length is 0 or >=512||data.Any(b=>b>=128))throw Invalid();
        using var doc=JsonDocument.Parse(data,new JsonDocumentOptions{MaxDepth=2});
        var obj=doc.RootElement;
        if(obj.ValueKind!=JsonValueKind.Object)throw Invalid();
        var props=obj.EnumerateObject().ToArray();
        if(props.Select(p=>p.Name).Distinct(StringComparer.Ordinal).Count()!=props.Length)throw Invalid();
        string Text(string key)=>obj.TryGetProperty(key,out var el)&&el.ValueKind==JsonValueKind.String?el.GetString()!:throw Invalid();
        long Number(string key)=>obj.TryGetProperty(key,out var el)&&el.ValueKind==JsonValueKind.Number&&el.TryGetInt64(out long n)&&n>=0?n:throw Invalid();
        var state=Text("state");
        if(Text("schema")!="bytebridge.bootram.v1"||Number("pageBytes")!=4096||Number("patternsTotal")!=12||
            state is not ("completed" or "mismatch" or "cancelled")||props.Length!=(state=="mismatch"?14:11))throw Invalid();
        long available=Number("availablePages"),target=Number("targetPages"),allocated=Number("allocatedPages"),
             verified=Number("verifiedPages"),full=Number("fullPages"),patterns=Number("patternsCompleted"),errors=Number("errors");
        if(available is 0 or >34359738368||target!=Math.Min(available-Math.Max((available+9)/10,32768),268435456)/256*256||
            allocated<4096||allocated>target||verified>allocated||patterns>12||patterns%2!=0||patterns>0&&verified!=allocated||
            (state=="completed")!=(patterns==12)||full!=(state=="completed"?allocated:0)||errors!=(state=="mismatch"?1:0))throw Invalid();
        string? address=null;
        if(errors!=0){
            string Hex(string key){
                var value=Text(key);
                if(!Regex.IsMatch(value,@"\A0x[0-9A-F]{16}\z",RegexOptions.CultureInvariant))throw Invalid();
                return value;
            }
            address=Hex("faultAddress");
            ulong a=Convert.ToUInt64(address[2..],16);
            if(a<1048576||a>=(1UL<<47)||a%8!=0||Hex("expected")==Hex("actual"))throw Invalid();
        }
        return new(Wire.Hash(System.Text.Encoding.ASCII.GetString(data))[..16],state,available,target,allocated,verified,full,(int)patterns,(int)errors,address);
    }
}
