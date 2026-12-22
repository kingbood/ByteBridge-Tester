using System.Buffers.Binary;

namespace ByteBridge;

// Windows STORAGE_DEVICE_PROTOCOL_SPECIFIC_PROPERTY, NVMe SMART/Health 02h.
// Layout: learn.microsoft.com/windows/win32/fileio/working-with-nvme-devices
// and learn.microsoft.com/windows/win32/api/nvme/ns-nvme-nvme_health_info_log.
public static class NvmeHealth {
    const int Prefix=8, Protocol=40, Header=Prefix+Protocol, LogSize=512;
    const uint ProtocolNvme=3, LogPage=2, Health=2;
    public const int RequestBytes=Header+LogSize;
    public const ulong ExactIntegerMax=(1UL<<53)-1;

    public static byte[] Query() {
        var query=new byte[RequestBytes];
        void Put(int offset,uint value)=>BinaryPrimitives.WriteUInt32LittleEndian(query.AsSpan(offset),value);
        Put(0,50); // StorageDeviceProtocolSpecificProperty, PropertyStandardQuery
        Put(8,ProtocolNvme);
        Put(12,LogPage);
        Put(16,Health);
        Put(24,Protocol); // relative to STORAGE_PROTOCOL_SPECIFIC_DATA
        Put(28,LogSize);
        return query;
    }

    static uint U32(ReadOnlySpan<byte> data,int offset)=>BinaryPrimitives.ReadUInt32LittleEndian(data[offset..]);
    static int U16(ReadOnlySpan<byte> data,int offset)=>BinaryPrimitives.ReadUInt16LittleEndian(data[offset..]);
    static ulong Count(ReadOnlySpan<byte> log,int offset) {
        // Counters on the wire are 128 bits. The numeric report uses doubles.
        // Never reinterpret an upper word as zero or publish a rounded count.
        UInt128 value=BinaryPrimitives.ReadUInt128LittleEndian(log[offset..]);
        if(value>ExactIntegerMax)throw new Stop("Счётчик NVMe слишком велик для точного отчёта. Значение не подтверждено.");
        return (ulong)value;
    }
    public static double? Celsius(int kelvin)=>kelvin is >=233 and <=473?kelvin-273:null;
    public static double GiB(ulong units)=>Math.Round(units*(512000d/(1UL<<30)),6);

    // Return a complete new sample only after checking protocol, offset and
    // length against the actual Windows byte count, not the allocated buffer.
    public static Dictionary<string,double> Parse(ReadOnlySpan<byte> reply,out double? temperature) {
        if(reply.Length<Header||U32(reply,0)!=Header||U32(reply,4)!=Header||
           U32(reply,8)!=ProtocolNvme||U32(reply,12)!=LogPage||U32(reply,16)!=Health||
           U32(reply,20)!=0||U32(reply,36)!=0)
            throw new Stop("Windows не подтвердила формат журнала SMART NVMe.");
        uint offset=U32(reply,24),bytes=U32(reply,28);
        if(offset<Protocol||bytes<LogSize||(ulong)Prefix+offset+bytes>(ulong)reply.Length)
            throw new Stop("Получена неполная страница SMART NVMe.");
        var log=reply.Slice(Prefix+(int)offset,LogSize);
        if(log[..192].IndexOfAnyExcept((byte)0)<0||log[3]>100||log[4]>100)
            throw new Stop("Данные о резерве или содержимое SMART NVMe недостоверны.");
        temperature=Celsius(U16(log,1));
        var sample=new Dictionary<string,double>(20){
            ["criticalWarning"]=log[0],["availableSpare"]=log[3],
            ["spareThreshold"]=log[4],["percentageUsed"]=log[5],
            ["hostReadsGiB"]=GiB(Count(log,32)),["hostWritesGiB"]=GiB(Count(log,48)),
            ["nvmeHostReadCommands"]=Count(log,64),["nvmeHostWriteCommands"]=Count(log,80),
            ["nvmeBusyMinutes"]=Count(log,96),["powerCycles"]=Count(log,112),
            ["powerOnHours"]=Count(log,128),["unsafeShutdowns"]=Count(log,144),
            ["mediaErrors"]=Count(log,160),["nvmeErrorLogEntries"]=Count(log,176),
            ["nvmeWarningMinutes"]=U32(log,192),["nvmeCriticalMinutes"]=U32(log,196)
        };
        // 0 K means this optional sensor is absent. Its location is vendor
        // specific, and it is not the composite temperature used by Guard.
        for(int i=0;i<8;i++)
            if(Celsius(U16(log,200+i*2)) is double c &&
               (!sample.TryGetValue("nvmeSensorMaxC",out var prior)||c>prior))
                sample["nvmeSensorMaxC"]=c;
        return sample;
    }
}
