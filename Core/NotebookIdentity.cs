using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ByteBridge;
public static class NotebookIdentity {
    public static string Fingerprint(string ticket,string uuid,string bios,string board) {
        static string Serial(string raw) {
            var s=string.Concat(raw.ToUpperInvariant().Where(char.IsAsciiLetterOrDigit));
            if(s.Length<5||s.Distinct().Count()<3||s.Contains("OEM")||s.Contains("SERIALNUMBER")||
               s.StartsWith("DEFAULT")||s is "NOTSPECIFIED" or "UNKNOWN" or "INVALID" or "NONE" or "NOTAPPLICABLE" or "123456789" or "0123456789")return "";
            return s;
        }
        var id=Guid.TryParse(uuid,out var g)?g.ToString("N"):"";
        if(id.Distinct().Count()<3||id.StartsWith("0300020004000500")||id.StartsWith("0002000300040005"))id="";
        var system=Serial(bios);
        var mainboard=Serial(board);
        if(id.Length==0&&(system==""||mainboard==""||system==mainboard))
            throw new Stop("Нет надёжных идентификаторов ноутбука. Сверка экземпляра недоступна.");
        var data=Encoding.UTF8.GetBytes($"bb-nb-v1/{ticket}/{id}/{system}/{mainboard}");
        return Convert.ToHexStringLower(SHA256.HashData(data));
    }
}
