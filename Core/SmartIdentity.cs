using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace ByteBridge;

// Windows device numbers are valid only until a device is removed. Use them
// together with size, bus and (if trustworthy) serial, never as a persistent ID.
public static class SmartIdentity {
    static string? Token(string? serial) {
        if(string.IsNullOrWhiteSpace(serial)||serial.Length>256)return null;
        string token=serial.Trim().ToUpperInvariant();
        if(token.Any(c=>c<' '||c>'~')||Wire.Id(token)==null)return null;
        return token;
    }

    // Some ATA bridges expose word-swapped IDENTIFY serials. Transform only
    // adjacent bytes and the possible right pad, not arbitrary permutations.
    static string Swap(string value) {
        var chars=(value.Length%2==0?value:value+" ").ToCharArray();
        for(int i=0;i<chars.Length;i+=2)(chars[i],chars[i+1])=(chars[i+1],chars[i]);
        return new string(chars).Trim();
    }
    // A few ATA bridges present the entire 20-byte IDENTIFY field as 40
    // ASCII hexadecimal digits. Require exact width and printable bytes.
    static string? AtaText(string token) {
        if(token.Length!=40||!token.All(char.IsAsciiHexDigit))return null;
        var bytes=Convert.FromHexString(token);
        if(bytes.Any(b=>b<32||b>126))return null;
        return Token(Encoding.ASCII.GetString(bytes));
    }
    public static bool? SameSerial(string? a,string? b,bool allowAtaSwap) {
        string? left=Token(a),right=Token(b);
        if(left==null||right==null)return null;
        if(left==right)return true;
        if(!allowAtaSwap)return false;
        left=AtaText(left)??left;
        right=AtaText(right)??right;
        return left==right||Swap(left)==right||left==Swap(right);
    }

    public static bool MatchWindows(int number,string? serial,ulong size,string? windowsId,
                                    string? windowsSerial,string? windowsSize) {
        if(number<0||!int.TryParse(windowsId,NumberStyles.None,CultureInfo.InvariantCulture,out int id)
            ||number!=id||size==0)return false;
        bool? same=SameSerial(serial,windowsSerial,true);
        if(same==false)return false;
        return ulong.TryParse(windowsSize,NumberStyles.None,CultureInfo.InvariantCulture,out ulong bytes)&&bytes>0
            ?bytes==size:same==true;
    }

    public static bool IsPhysicalDrive(ReadOnlySpan<byte> reply,int number) =>
        number>=0&&reply.Length>=12&&BinaryPrimitives.ReadUInt32LittleEndian(reply)==7 // FILE_DEVICE_DISK
        &&BinaryPrimitives.ReadUInt32LittleEndian(reply[4..])==(uint)number
        &&BinaryPrimitives.ReadUInt32LittleEndian(reply[8..]) is 0 or uint.MaxValue;

    // STORAGE_DEVICE_DESCRIPTOR contains offsets in bytes, not inline strings.
    // Keep the readable serial local. Only the match level goes in the report.
    public static (uint Bus, string? Serial) Descriptor(ReadOnlySpan<byte> reply) {
        static Stop Invalid()=>new("Windows вернула неполный дескриптор накопителя. Проверьте драйвер контроллера.");
        if(reply.Length<36)throw Invalid();
        uint version=BinaryPrimitives.ReadUInt32LittleEndian(reply);
        uint size=BinaryPrimitives.ReadUInt32LittleEndian(reply[4..]);
        if(version<36||version>size||size>reply.Length)throw Invalid();
        if(reply[10]!=0)throw new Stop("Открыто съёмное устройство. Привязка SMART отменена.");
        uint bus=BinaryPrimitives.ReadUInt32LittleEndian(reply[28..]);
        uint offset=BinaryPrimitives.ReadUInt32LittleEndian(reply[24..]);
        if(offset is 0 or uint.MaxValue)return (bus,null);
        if(offset<36||offset>=size)throw Invalid();
        var tail=reply[(int)offset..(int)size];
        int end=tail.IndexOf((byte)0);
        if(end<0)throw Invalid();
        if(end>256||tail[..end].IndexOfAnyExceptInRange((byte)32,(byte)126)>=0)return (bus,null);
        return (bus,Token(Encoding.ASCII.GetString(tail[..end])));
    }

    public static bool PredictFailure(ReadOnlySpan<byte> reply) {
        // IOCTL_STORAGE_PREDICT_FAILURE has a 512-byte vendor-specific tail.
        // Never reinterpret that untyped area as an ATA attributes table.
        if(reply.Length!=516)throw new Stop("Windows вернула неполный прогноз отказа накопителя.");
        return BinaryPrimitives.ReadUInt32LittleEndian(reply)!=0;
    }
}
