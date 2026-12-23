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
    // Transport labels and dynamic sensor availability are not GPU identity.
    // Optional API availability and readback status belong to a run, not the
    // stable hardware identity. Keep the actual PCI ID and VBIOS version.
    public static bool IsSource(string name)=>name.StartsWith("VBIOS · ",StringComparison.Ordinal)||
        name is "DirectX 12" or "Vulkan" or "Трассировка лучей" or "Автовыбор DirectX" or
        "DirectX 12 · проверка" or "Vulkan · проверка" or "DXR 1.1 · проверка" or
        "Источник модели" or "Источник PCI ID" or
        "Источник VBIOS" or "Источник объёма видеопамяти" or "Источник типа памяти" or
        "Источник PCIe" or "Источник загрузки GPU";

    // A round increments only after every word in all 16 MiB buffers was
    // written and verified, including any shorter final segment. More rounds never increase distinct buffer size.
    public static void MemoryCoverage(Report report) {
        var m=report.Results;
        if(!m.ContainsKey("gpuShared"))return;
        double allocated=m.GetValueOrDefault("vramBufferMiB");
        bool exact=m["gpuShared"]==0&&m.GetValueOrDefault("vramStepMiB")==1&&
            (report.Plan.LocalGpu=="vram"||report.Plan.LocalGpu==null&&m.GetValueOrDefault("vramProbeMiB")==allocated);
        int step=exact?1:GpuMemoryBudget.SegmentMiB;
        double verified=m.GetValueOrDefault("vramRounds")>=1&&
            allocated>=GpuMemoryBudget.MinMiB&&allocated<=(exact||report.Plan.LocalGpu=="vram"?GpuMemoryBudget.LocalMaxMiB:GpuMemoryBudget.MaxMiB)&&
            allocated%step==0&&
            m.GetValueOrDefault("vramSegments")==Math.Ceiling(allocated/GpuMemoryBudget.SegmentMiB)?allocated:0;
        m["vramCheckedMiB"]=verified;
        // Use the same allocation for both stages. A partial set of patterns
        // does not qualify as a complete cold or hot check.
        m["vramInitialCheckedMiB"]=m.GetValueOrDefault("vramInitialRounds")>=OpenCl.MemoryPatterns?verified:0;
        if(report.Plan.LocalGpu==null)
            m["vramWarmCheckedMiB"]=m.GetValueOrDefault("vramWarmRounds")>=OpenCl.MemoryPatterns?verified:0;

        if(report.Plan.LocalGpu=="vram"||exact){
            if(m["gpuShared"]==0&&m.TryGetValue("videoBudgetMiB",out var budget)&&budget>0)
                m["vramBudgetCoveragePct"]=Math.Floor(verified*10000/budget)/100;
            if(m.TryGetValue("vramRequestedMiB",out var wanted)){
                var aligned=Math.Floor(wanted/step)*step;
                m["vramAlignedRequestMiB"]=aligned;
                m["vramTargetReached"]=verified>=aligned&&aligned>=GpuMemoryBudget.MinMiB?1:0;
            }
        }
        m.Remove("vramCoveragePct");
        if(m["gpuShared"]==0&&m.TryGetValue("vramTotalMiB",out double total)&&
            total is >0 and <=1048576 && verified<=total)
            m["vramCoveragePct"]=Math.Floor(verified*10000/total)/100;
    }

    public static bool MemorySufficient(Report report) {
        var m=report.Results;
        if(!m.TryGetValue("vramCheckedMiB",out double verified)||verified<=0||
            verified!=m.GetValueOrDefault("vramBufferMiB")||
            !m.TryGetValue("vramErrors",out double errors)||errors!=0||
            m.GetValueOrDefault("vramInitialRounds")<OpenCl.MemoryPatterns||
            m.GetValueOrDefault("vramWarmRounds")<OpenCl.MemoryPatterns||
            m.GetValueOrDefault("vramRounds")<m["vramInitialRounds"]+m["vramWarmRounds"]||
            !m.TryGetValue("gpuShared",out double shared))return false;
        // A shared GPU has no independent physical VRAM denominator.
        if(shared==1)return verified is >=128 and <=256&&!m.ContainsKey("vramTotalMiB");
        return shared==0&&m.TryGetValue("vramTotalMiB",out double total)&&
            verified<=total&&verified*2>=total;
    }

    // Win32_VideoController.VideoMemoryType is a legacy category. It
    // does not identify a modern GDDR standard or a particular memory chip.
    public static string? MemoryClass(long type)=>type switch {
        3=>"VRAM (WMI)",4=>"DRAM (WMI)",5=>"SRAM (WMI)",6=>"WRAM (WMI)",
        7=>"EDO RAM (WMI)",8=>"Burst Synchronous DRAM (WMI)",9=>"Pipelined Burst SRAM (WMI)",
        10=>"CDRAM (WMI)",11=>"3DRAM (WMI)",12=>"SDRAM (WMI)",13=>"SGRAM (WMI)",_=>null
    };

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

    static bool ValidWidth(uint? value)=>value is 1 or 2 or 4 or 8 or 12 or 16 or 32;
    public static void PcieLimits(Report report,uint? generation,uint? width) {
        if(generation is >=1 and <=8)report.Results["gpuPcieMaxGen"]=generation.Value;
        if(ValidWidth(width))report.Results["gpuPcieMaxWidth"]=width!.Value;
    }

    // Link generation and lane count are independent peaks. Neither is the
    // width of the GPU's memory bus. A low idle reading is normal.
    public static void ObserveLink(Report report,uint? generation,uint? width,string? phase=null) {
        var m=report.Results;
        void Record(string key,string cap,uint n) {
            if(m.TryGetValue(cap,out double limit)&&n>limit)return;
            if(n>m.GetValueOrDefault(key))m[key]=n;
            if(phase=="idle")m.TryAdd(key.Replace("Peak","Idle"),n);
            if(phase=="render"){
                string render=key.Replace("Peak","Render");
                if(n>m.GetValueOrDefault(render))m[render]=n;
            }
        }
        if(generation is >=1 and <=8)Record("gpuPciePeakGen","gpuPcieMaxGen",generation.Value);
        if(ValidWidth(width))Record("gpuPciePeakWidth","gpuPcieMaxWidth",width!.Value);
    }

    // NVAPI can truncate used and free to whole MiB separately (e.g.
    // 57 + 1990 on a 2048 MiB board). Never round available memory up.
    public static double? PhysicalFreeMiB(long? expected,double? total,double? used,double? free){
        if(expected is not >0||total!=expected||used is not >=0||free is not >=0||
            used>total||free>total||Math.Abs(total.Value-used.Value-free.Value)>1)return null;
        return Math.Floor(Math.Min(free.Value,total.Value-used.Value));
    }

    public static void ObserveMemory(Report report,bool dedicated,double? total,double? used) {
        if(!dedicated||total is not (>0 and <=1048576)||used is not >=0||used>total)return;
        var m=report.Results;
        m["gpuVramPeakUsedMiB"]=Math.Max(m.GetValueOrDefault("gpuVramPeakUsedMiB"),Math.Round(used.Value,2));
    }

    public static void BusWidth(Report report,uint bits) {
        if(bits is 0 or >16384||bits%8!=0)return;
        report.Results["gpuMemoryBusBits"]=bits;
        report.Field("Шина памяти, бит",bits);
    }

    public static void Driver(Report report,string deviceId,string date,string version) {
        // Never expose the device-instance suffix or a user-specific driver path.
        var rev=Regex.Match(deviceId,@"&REV_([0-9A-F]{2})(?:\\|$)",RegexOptions.IgnoreCase);
        if(rev.Success)report.Field("Ревизия PCI",rev.Groups[1].Value.ToUpperInvariant());
        if(date.Length>=8&&DateTime.TryParseExact(date[..8],"yyyyMMdd",System.Globalization.CultureInfo.InvariantCulture,
             System.Globalization.DateTimeStyles.None,out var day))
            report.Field("Дата видеодрайвера Windows",day.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture));
        if(Version.TryParse(version,out var v))report.Field("Версия видеодрайвера Windows",v);
    }

    public static void AmdMemory(Report report,ReadOnlySpan<byte> info) {
        // ADLMemoryInfo consists of int64, char[ADL_MAX_PATH], int64 in MB/s.
        if(info.Length<272)return;
        long bytes=BitConverter.ToInt64(info),mbs=BitConverter.ToInt64(info[264..]);
        if(bytes is >=1048576 and <=1099511627776)report.Field("Объём памяти по AMD ADL, МиБ",bytes>>20);
        if(mbs is >0 and <=50000000)report.Field("Пропускная способность памяти по AMD ADL, МБ/с",mbs);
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
        if(Size(0x1004) is ulong group and >0 and <=65536)report.Field("Максимум элементов в группе OpenCL",group);
        if(Size(0x101e) is ulong cache and >=1024 and <=1073741824 && UInt(0x101c) is 1 or 2) {
            report.Field("Кэш глобальной памяти OpenCL, КиБ",cache>>10);
            if(UInt(0x101d) is uint line and >0 and <=4096)report.Field("Строка кэша OpenCL, байт",line);
        }
        if(UInt(0x1024) is uint ecc and <=1)report.Field("Защита памяти от ошибок по OpenCL",ecc==1?"Есть":"Не заявлена");
        // Only use vendor-specific keys when the selected device advertises
        // the corresponding extension. Do not extrapolate physical core counts.
        var extensions=Encoding.ASCII.GetString(read(0x1030)).TrimEnd('\0').Split(' ',StringSplitOptions.RemoveEmptyEntries);
        void Quantity(uint key,string label,uint cap) {
            if(UInt(key) is uint value&&value>0&&value<=cap)report.Field(label,value);
        }
        void Revision(uint major,uint minor,string label) {
            if(UInt(major) is uint a and >0 and <=99 && UInt(minor) is uint b and <=99)report.Field(label,$"{a}.{b}");
        }
        if(card.Vendor==0x10de&&extensions.Contains("cl_nv_device_attribute_query")){
            Revision(0x4000,0x4001,"NVIDIA Compute Capability");
            Quantity(0x4003,"Потоков в группе Warp NVIDIA",128);
        }
        if(card.Vendor==0x1002&&extensions.Contains("cl_amd_device_attribute_query")){
            Revision(0x404a,0x404b,"Версия AMD GFX IP");
            Quantity(0x4043,"Ширина Wavefront AMD",256);
            Quantity(0x4044,"Каналов глобальной памяти AMD",1024);
        }
        if(card.Vendor==0x8086&&extensions.Contains("cl_intel_device_attribute_query")){
            Quantity(0x4252,"Секций GPU Intel",1024);
            Quantity(0x4253,"Подсекций в секции Intel",1024);
            Quantity(0x4254,"Блоков EU в подсекции Intel",1024);
            Quantity(0x4255,"Потоков на блок EU Intel",1024);
        }
        var pci=GraphicsAddress.FromOpenCl(read(0x410f),null);
        if(pci.HasValue&&card.Bus.HasValue&&pci.Value.Bus!=card.Bus.Value)
            throw new Stop("Данные PCI видеокарты изменились после выбора. Нагрузка запрещена.",protection:true);
        if(pci.HasValue)report.Field("Адрес PCI по OpenCL",pci.Value);
        else if(card.Bus is >=0 and <=255)report.Field("Шина PCI по OpenCL",card.Bus);
        return pci;
    }
}
