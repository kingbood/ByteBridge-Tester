using System.Text;
using System.Text.RegularExpressions;

namespace ByteBridge;

// cl_khr_pci_bus_info supplies all four fields. The legacy NVIDIA extension
// only guarantees a bus number, so never print a fabricated full address.
public readonly record struct GraphicsAddress(uint Domain,uint Bus,uint Device,uint Function) {
    public override string ToString()=>$"{Domain:X4}:{Bus:X2}:{Device:X2}.{Function:X}";
    internal static GraphicsAddress? FromOpenCl(byte[] bytes,int? bus) {
        if(bytes.Length!=16)return null;
        var address=new GraphicsAddress(BitConverter.ToUInt32(bytes),BitConverter.ToUInt32(bytes,4),
            BitConverter.ToUInt32(bytes,8),BitConverter.ToUInt32(bytes,12));
        if(address.Bus>255||address.Device>31||address.Function>7||bus.HasValue&&bus!=address.Bus)return null;
        return address;
    }
    public bool MatchesNvidiaPci(byte[] data) =>
        data.Length>=36&&BitConverter.ToUInt32(data,16)==Domain&&BitConverter.ToUInt32(data,20)==Bus&&
        BitConverter.ToUInt32(data,24)==Device&&BitConverter.ToUInt16(data,28)==0x10de;
}

public static class GraphicsInfo {
    // Limit comparisons to IDs. WMI also returns a private device-instance suffix.
    public static bool PciDisagrees(string? left,string? right) {
        const string pattern=@"VEN_([0-9A-F]{4})&DEV_([0-9A-F]{4})(?:&SUBSYS_([0-9A-F]{8}))?";
        var a=Regex.Match(left??"",pattern,RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        var b=Regex.Match(right??"",pattern,RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        if(!a.Success||!b.Success)return false;
        string X(Match m,int index)=>m.Groups[index].Value.ToUpperInvariant();
        return X(a,1)!=X(b,1)||X(a,2)!=X(b,2)||
            (X(a,3) is not ("" or "00000000")&&X(b,3) is not ("" or "00000000")&&X(a,3)!=X(b,3));
    }

    public static void PcieLimits(Report report,uint? generation,uint? width) {
        if(generation is >=1 and <=8)report.Results["gpuPcieMaxGen"]=generation.Value;
        if(width is 1 or 2 or 4 or 8 or 12 or 16 or 32)report.Results["gpuPcieMaxWidth"]=width.Value;
    }

    public static void RecordPeaks(Report report,double? memoryActivity,double? coreVolts) {
        void Peak(string name,double value)=>report.Results[name]=Math.Max(report.Results.GetValueOrDefault(name),value);
        // Memory-controller activity is not a percentage of allocated VRAM.
        if(memoryActivity is >=0 and <=100)Peak("gpuMemoryBusyPeakPct",Math.Round(memoryActivity.Value,2));
        if(coreVolts is >=.001 and <=2.5)Peak("gpuCorePeakMv",Math.Round(coreVolts.Value*1000));
    }
}

public unsafe sealed partial class OpenCl {
    // Read optional inventory from exactly the selected cl_device_id. Do not
    // require extensions, create another context, or infer physical core counts.
    public static GraphicsAddress? Describe(Card card,Report report) {
        byte[] Read(uint key) {
            try {return Info(card.Id,key);}
            catch(Stop){return [];} // An optional property changed between the two driver calls.
        }
        return Describe(card,report,Read);
    }

    internal static GraphicsAddress? Describe(Card card,Report report,Func<uint,byte[]> read) {
        uint? UInt(uint key)=>read(key) is {Length:4} u?BitConverter.ToUInt32(u):null;
        ulong? Size(uint key)=>read(key) is {Length:8} n?BitConverter.ToUInt64(n):null;
        void Version(uint key,string label,string prefix) {
            string text=Encoding.UTF8.GetString(read(key)).Split('\0')[0].Trim();
            if(text.StartsWith(prefix,StringComparison.Ordinal)&&text.Length<=128&&!text.Any(char.IsControl))
                report.Field(label,text);
        }
        Version(0x102f,"Версия OpenCL","OpenCL ");
        Version(0x103d,"Версия OpenCL C","OpenCL C ");
        if(UInt(0x1002) is uint cu and >0 and <=65536)report.Results["gpuComputeUnits"]=cu;
        if(UInt(0x100c) is uint max and >0 and <=30000)report.Field("Максимальная частота по OpenCL, МГц",max);
        if(UInt(0x100d) is uint bits and (32 or 64))report.Field("Разрядность адреса OpenCL, бит",bits);
        if(Size(0x1010) is ulong buf and >=1048576 && card.Bytes>0 && buf<=(ulong)card.Bytes)
            report.Field("Предел одного буфера OpenCL, МиБ",buf>>20);
        if(Size(0x1023) is ulong local and >0 and <=1073741824 && UInt(0x1022) is uint type and (1 or 2))
            report.Field("Локальная память группы OpenCL, байт",local+(type==2?" (в глобальной памяти)":""));
        var pci=GraphicsAddress.FromOpenCl(read(0x410f),null);
        if(pci.HasValue&&card.Bus.HasValue&&pci.Value.Bus!=card.Bus.Value)
            throw new Stop("Данные PCI видеокарты изменились после выбора. Нагрузка запрещена.",protection:true);
        if(pci.HasValue)report.Field("Адрес PCI по OpenCL",pci.Value);
        else if(card.Bus is >=0 and <=255)report.Field("Шина PCI по OpenCL",card.Bus);
        return pci;
    }
}
