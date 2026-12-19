using System.Text.RegularExpressions;

namespace ByteBridge;

public enum GpuPlatform { Unknown, Desktop, Mobile }

// Absolute Celsius only. Driver and OEM limits can tighten our ceilings, never lift them.
// A throttling threshold is not a recommended operating temperature.
public sealed class GpuThermals {
    public GpuPlatform Platform {get;}
    public int Core {get;}
    public int Hotspot {get;}
    public int Memory {get;}
    public string Source {get;}
    public const int Reserve=5;
    public static GpuPlatform Detect(string name,int systemType,IEnumerable<int> chassis,bool battery) {
        var cases=chassis.Select(t=>t&127).ToArray();
        if(battery||systemType is 2 or 8||cases.Any(t=>t is 8 or 9 or 10 or 11 or 14 or 30 or 31 or 32)||
           Regex.IsMatch(name,@"\b(?:laptop|notebook|mobile|max[- ]?q|(?:GTX?|RTX|RX|MX)\s*\d{3,4}(?:M(?:X|S|\s*XT)?|S)|MX\s*\d{3}|A\d{3}M|M\d{3,4}X?)\b",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant))
            return GpuPlatform.Mobile;
        return systemType is 1 or 3 or 4 or 5 or 7 || cases.Any(t=>t is 3 or 4 or 5 or 6 or 7 or 15 or 16 or 17 or 23 or 24)
            ? GpuPlatform.Desktop : GpuPlatform.Unknown;
    }
    // D3DKMT_ADAPTER_PERFDATACAPS reports deci-Celsius. Zero and sentinel values mean unavailable.
    public static int? DeciC(uint raw)=>raw is >=400 and <=1450?(int)(raw/10):null;

    public GpuThermals(Report r,GpuPlatform platform,int? warning=null,int? damage=null,
        uint? nvCore=null,uint? nvMemory=null) {
        Platform=platform;
        bool compact=platform!=GpuPlatform.Desktop, dual=r.Plan.Combined;
        int cap=dual?(compact?70:72):(compact?75:80);
        Hotspot=dual?(compact?82:85):(compact?86:92);
        int memory=dual?(compact?78:80):(compact?82:88);
        var bounds=new List<(int stop,string source)>();
        void Bound(int? value,int desktopGap,int mobileGap,string source) {
            if(value is not (>=40 and <=145))return;
            r.Field(source+", °C",value);
            bounds.Add((value.Value-(compact?mobileGap:desktopGap),source));
        }
        // Never attach a desktop reference to a laptop, even if the driver omits the suffix.
        if(!compact&&r.Vendor=="NVIDIA"&&Specifications.Nvidia(r.Model) is {} spec) {
            r.Field("Память по справочнику NVIDIA (не замер)",spec.Memory);
            Bound(spec.MaxC,10,12,"Предел NVIDIA");
        }
        if(nvCore is >=40 and <=145)Bound((int)nvCore,7,10,"Порог драйвера NVML");
        Bound(warning,7,10,"Начало троттлинга WDDM");
        Bound(damage,12,15,"Предельная температура WDDM");
        if(nvMemory is >=40 and <=145){
            r.Field("Предел VRAM NVML, °C",nvMemory);
            memory=Math.Min(memory,(int)nvMemory-(compact?10:7));
        }
        Memory=memory;
        if(!bounds.Any(x=>x.source!="Предельная температура WDDM"))
            bounds.Add((compact?73:76,"Резервный порог"));
        var lowest=bounds.MinBy(x=>x.stop);
        Core=Math.Min(cap,lowest.stop);
        Source=lowest.stop<=cap?lowest.source:"Ограничение ByteBridge";
        var profile=platform switch {GpuPlatform.Mobile=>"Ноутбук",GpuPlatform.Desktop=>"Стационарный ПК",_=>"Тип ПК неизвестен · щадящие пороги"};
        r.Field("Термозащита GPU",profile+" · "+Source);
        r.Field("Остановка GPU / Hotspot / VRAM, °C",$"{Core} / {Hotspot} / {Memory}");
        r.Results["stopC"]=Core;
        r.Results["hotspotStopC"]=Hotspot;
        r.Results["vramStopC"]=Memory;
    }

    public double Margin(Sample s)=>Math.Min(Core-(s.Temp??double.PositiveInfinity),
        Math.Min(Hotspot-(s.Hotspot??0),Memory-(s.MemoryC??0)));

    public void Check(Sample s,bool idle=false) {
        void Verify(string name,double? value,int limit) {
            if(value>=limit)
                throw new Stop($"Достигнут температурный предел {name} · {value:0.#} °C при пороге {limit} °C.",protection:true);
        }
        Verify("GPU",s.Temp,Core);
        Verify("Hotspot",s.Hotspot,Hotspot);
        Verify("VRAM",s.MemoryC,Memory);
        Guard.Check(s,Core,idle);
        if(idle&&Margin(s)<=8)throw new Stop("Недостаточный запас по температуре до старта. Проверьте охлаждение.",protection:true);
    }

    // Hard stops and preflight margins apply independently. Only a stable
    // renderer can approach these caps; the transient controller cuts sooner.
    public static double DutyCeiling(double margin,bool render=false) {
        if(margin<=Reserve)return .12;
        if(!render||margin<=9)return margin<=12?.12+(margin-Reserve)*.08:1;
        if(margin<=10)return .44+(margin-9)*.24;
        if(margin<=11)return .68+(margin-10)*.17;
        if(margin<=12)return .85+(margin-11)*.10;
        return Math.Min(1,.95+(margin-12)*.05);
    }
    public void CheckRise(Sample before,Sample now) {
        if(Margin(now)<=12&&(now.Temp-before.Temp>=12||now.Hotspot-before.Hotspot>=12||now.MemoryC-before.MemoryC>=12))
            throw new Stop("Быстрый рост температуры у порога остановки.",protection:true);
    }
}
