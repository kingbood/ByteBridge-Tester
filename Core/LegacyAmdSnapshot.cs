using System.Buffers.Binary;
using System.Text;
namespace ByteBridge;

// External readings are untrusted. They are never a Sample or evidence for a grade.
public static class LegacyAmdSnapshot {
    static int Number(ReadOnlySpan<byte> data,int offset)=>BinaryPrimitives.ReadInt32LittleEndian(data[offset..]);
    static string Label(ReadOnlySpan<byte> field) {
        int end=field.IndexOf((byte)0);
        return end>0?Encoding.ASCII.GetString(field[..end]).Trim():"";
    }
    public static double? Parse(ReadOnlySpan<byte> data,long now) {
        if(data.Length<44 || Number(data,0) is not (0x53695748 or 0x48576953) || Number(data,4) is not (1 or 2))return null;
        long poll=BinaryPrimitives.ReadInt64LittleEndian(data[12..]);
        if(poll<now-5 || poll>now+1)return null;
        int sensors=Number(data,20),stride=Number(data,24),count=Number(data,28);
        int readings=Number(data,32),size=Number(data,36),total=Number(data,40);
        if(sensors<44 || stride is <264 or >4096 || count is <1 or >512 ||
           readings<(long)sensors+stride*count || size is <316 or >4096 ||
           total is <1 or >8192 || (long)readings+size*total>data.Length)return null;
        double? peak=null;
        for(int i=0;i<total;i++) {
            var entry=data.Slice(readings+i*size,size);
            if(Number(entry,0)!=1)continue;
            int owner=Number(entry,4);
            if(owner<0||owner>=count)continue;
            var cpu=Label(data.Slice(sensors+owner*stride+8,128));
            if(!cpu.StartsWith("CPU [#0]: AMD",StringComparison.OrdinalIgnoreCase))continue;
            var name=Label(entry.Slice(12,128));
            if(name is not ("CPU (Tctl)" or "CPU (Tdie)" or "CPU (Tctl/Tdie)" or "CPU Package" or "CPU Core" or "Core Temperatures" or "CPU (Core)"))continue;
            var unit=entry.Slice(268,16);
            if(!unit.StartsWith("°C\0"u8)&&!unit.StartsWith("C\0"u8)&&!unit.StartsWith("degC\0"u8)&&
               !(unit[0]==0xb0&&unit[1]=='C'&&unit[2]==0))continue;
            double temp=BinaryPrimitives.ReadDoubleLittleEndian(entry[284..]);
            if(temp is >=5 and <=125)peak=Math.Max(peak??temp,temp);
        }
        return peak;
    }
}
