using System.Buffers.Binary;
using System.Runtime.Intrinsics.X86;
using System.Text;
namespace ByteBridge;

// Local overview only. Never feed OS details, firmware tables or CPUID into
// a signed device identity. All output fields are explicitly selected.
public static class Inventory {
    static ushort U16(ReadOnlySpan<byte> b,int offset)=>BinaryPrimitives.ReadUInt16LittleEndian(b[offset..]);
    static uint U32(ReadOnlySpan<byte> b,int offset)=>BinaryPrimitives.ReadUInt32LittleEndian(b[offset..]);
    static string Join(params string[] values)=>string.Join(" · ",values.Where(s=>s.Length>0));
    public static string Clean(string? value) {
        if(string.IsNullOrWhiteSpace(value))return "";
        var text=string.Join(' ',value.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries));
        if(text.Length>128||text.Any(char.IsControl))return "";
        return text.ToUpperInvariant().TrimEnd('.') switch {
            "DEFAULT STRING" or "TO BE FILLED BY O.E.M" or "SYSTEM PRODUCT NAME" or "SYSTEM MANUFACTURER" or
            "NOT SPECIFIED" or "BASE BOARD PRODUCT NAME" or "INVALID" or "UNKNOWN" or "NONE" or "N/A" => "",
            _=>text
        };
    }

    // Intel SDM / AMD APM, CPUID 01H:EAX. Read on the current logical
    // processor. No serial leaf and no model-name lookup.
    public static (int Family,int Model,int Stepping) Signature(int eax) {
        int f=(eax>>8)&15, m=(eax>>4)&15;
        if(f is 6 or 15)m|=(eax>>12)&0xf0;
        if(f==15)f+=(eax>>20)&255;
        return (f,m,eax&15);
    }
    public static void Processor(Dictionary<string,string> info) {
        if(!X86Base.IsSupported){info["Процессор · CPUID"]="Недоступен";return;}
        var zero=X86Base.CpuId(0,0);
        static void Set(Span<byte> b,int n)=>BinaryPrimitives.WriteInt32LittleEndian(b,n);
        Span<byte> data=stackalloc byte[48];
        Set(data,zero.Ebx); Set(data[4..],zero.Edx); Set(data[8..],zero.Ecx);
        info["Процессор · Производитель"]=Clean(Encoding.ASCII.GetString(data[..12]).TrimEnd('\0'));
        if((uint)X86Base.CpuId(unchecked((int)0x80000000),0).Eax>=0x80000004u){
            for(int i=0;i<3;i++){
                var leaf=X86Base.CpuId(unchecked((int)0x80000002)+i,0);
                var dest=data[(i*16)..];
                Set(dest,leaf.Eax);Set(dest[4..],leaf.Ebx);Set(dest[8..],leaf.Ecx);Set(dest[12..],leaf.Edx);
            }
            string brand=Clean(Encoding.ASCII.GetString(data).TrimEnd('\0'));
            if(brand!="")info["Процессор · Модель"]=brand;
        }
        if(zero.Eax>=1){
            var s=Signature(X86Base.CpuId(1,0).Eax);
            info["Процессор · Семейство / модель / степпинг"]=$"{s.Family} / {s.Model} / {s.Stepping}";
        }
        if(zero.Eax>=0x16&&info["Процессор · Производитель"]=="GenuineIntel"){
            var nominal=X86Base.CpuId(0x16,0);
            if(nominal.Eax is >0 and <20000)info["Процессор · Базовая частота CPUID"]=$"{nominal.Eax} МГц";
            if(nominal.Ebx>=nominal.Eax&&nominal.Ebx is >0 and <20000)
                info["Процессор · Максимальная частота CPUID"]=$"{nominal.Ebx} МГц";
        }
        // Advertise only instructions the current process may actually use.
        var isa=new List<string>();
        void Add(string name,bool available){if(available)isa.Add(name);}
        Add("SSE",Sse.IsSupported);Add("SSE2",Sse2.IsSupported);Add("SSE3",Sse3.IsSupported);
        Add("SSSE3",Ssse3.IsSupported);Add("SSE4.1",Sse41.IsSupported);Add("SSE4.2",Sse42.IsSupported);
        Add("AES",Aes.IsSupported);Add("AVX",Avx.IsSupported);Add("AVX2",Avx2.IsSupported);
        Add("FMA",Fma.IsSupported);Add("AVX-512F",Avx512F.IsSupported);
        Add("BMI1",Bmi1.IsSupported);Add("BMI2",Bmi2.IsSupported);
        if(isa.Count>0)info["Процессор · Инструкции, доступные приложению"]=string.Join(", ",isa);
    }

    // Windows SYSTEM_LOGICAL_PROCESSOR_INFORMATION_EX, RelationAll. Count
    // cache instances rather than multiplying shared caches per thread.
    public static void Topology(ReadOnlySpan<byte> bytes,Dictionary<string,string> info) {
        int cores=0,packages=0;
        var classes=new SortedDictionary<byte,int>();
        var caches=new Dictionary<string,List<uint>>();
        while(bytes.Length>=8){
            uint size=U32(bytes,4);
            if(size<8||size>bytes.Length)return;
            var record=bytes[..(int)size];
            uint relation=U32(record,0);
            if(relation==0){
                cores++;
                if(size>=10)classes[record[9]]=classes.GetValueOrDefault(record[9])+1;
            }
            if(relation==3)packages++;
            if(relation==2&&size>=20&&record[8] is >=1 and <=4&&U32(record,12)>0){
                string type=U32(record,16) switch {1=>" инструкций",2=>" данных",_=>""};
                string key=$"Кэш L{record[8]}{type}";
                if(!caches.TryGetValue(key,out var sizes))caches[key]=sizes=[];
                sizes.Add(U32(record,12));
            }
            bytes=bytes[(int)size..];
        }
        if(cores>0)info["Процессор · Ядер"]=cores.ToString();
        if(packages>0)info["Процессор · Физических процессоров"]=packages.ToString();
        if(classes.Count>1)info["Процессор · Классы ядер Windows"]=string.Join(" · ",classes.Select(c=>$"класс {c.Key} × {c.Value}"));
        foreach(var (key,sizes) in caches.OrderBy(pair=>pair.Key)){
            info["Процессор · "+key]=string.Join(" + ",sizes.GroupBy(n=>n).Select(g=>{
                string amount=g.Key%1048576==0?$"{g.Key/1048576} МиБ":$"{g.Key/1024} КиБ";
                return g.Count()==1?amount:$"{g.Count()} × {amount}";
            }));
        }
    }

    // DMTF DSP0134, memory device (type 17), including the extended size
    // and transfer rates. Unknown capacity is distinct from an empty slot.
    static string Module(ReadOnlySpan<byte> r,Func<int,string> field) {
        int encoded=U16(r,12);
        if(encoded==0)return Join(field(16),"пусто по данным SMBIOS");
        uint mib=encoded switch {
            0xffff=>0,0x7fff=>r.Length>=32?U32(r,28)&0x7fffffff:0,
            >=0x8000=>0,_=>(uint)encoded
        };
        string capacity=encoded is >0x8000 and <0xffff?$"{encoded&0x7fff} КиБ":
            mib==0?"объём неизвестен":mib%1024==0?$"{mib/1024} ГиБ":$"{mib} МиБ";
        string type=r[18] switch {18=>"DDR",19=>"DDR2",24=>"DDR3",26=>"DDR4",27=>"LPDDR",
            28=>"LPDDR2",29=>"LPDDR3",30=>"LPDDR4",34=>"DDR5",35=>"LPDDR5",_=>""};
        static uint Speed(ReadOnlySpan<byte> b,int basic,int extra) {
            if(b.Length<basic+2)return 0;
            uint n=U16(b,basic);
            return n!=65535?n:b.Length>=extra+4?U32(b,extra)&0x7fffffff:0;
        }
        uint configured=Speed(r,32,88),rated=Speed(r,21,84);
        int ranks=r.Length>27?r[27]&15:0;
        string form=r[14] switch {9=>"DIMM",13=>"SO-DIMM",16=>"распаяна",_=>""};
        int width=U16(r,10),voltage=r.Length>=40?U16(r,38):0;
        return Join(field(16),capacity,type,form,field(23),field(26),
            width is >0 and <=512?$"данные {width} бит":"",
            voltage is >=500 and <=5000?$"настроено {voltage} мВ":"",
            configured>0?$"настроено {configured} МТ/с":"",
            rated>0?$"паспорт {rated} МТ/с":"",ranks>0?$"рангов {ranks}":"");
    }

    // RawSMBIOSData header, then SMBIOS structures followed by a double
    // NUL. Validate all boundaries even on firmware supplied by a VM.
    public static bool Firmware(ReadOnlySpan<byte> raw,Dictionary<string,string> info) {
        if(raw.Length<8||U32(raw,4)>raw.Length-8)return false;
        int slots=0,expansion=0,cooling=0,probes=0;
        var arrays=new HashSet<int>();
        var memory=new List<(int Array,string Entry)>();
        ReadOnlySpan<byte> bytes=raw.Slice(8,(int)U32(raw,4));
        while(bytes.Length>=4){
            int length=bytes[1];
            if(length<4||length>bytes.Length)return false;
            if(bytes[0]==127)break;
            int end=bytes[length..].IndexOf("\0\0"u8);
            if(end<0)return false;
            if(bytes[0] is 0 or 1 or 2 or 3 or 4 or 9 or 16 or 17 or 26 or 27 or 28 or 29){
                byte[] r=bytes[..length].ToArray();
                var strings=bytes.Slice(length,end);
                if(strings.Length>65536)return false;
                string[] fields=Encoding.UTF8.GetString(strings).Split('\0',256);
                string Field(int at){
                    if(at>=r.Length||r[at]==0||r[at]>fields.Length)return "";
                    return Clean(fields[r[at]-1]);
                }
                void Set(string key,string value){if(value!="")info.TryAdd(key,value);}
                switch(r[0]){
                    case 0:
                        Set("BIOS · Производитель",Field(4));
                        Set("BIOS · Версия",Field(5));
                        Set("BIOS · Дата",Field(8));break;
                    case 1:Set("Система · Устройство",Join(Field(4),Field(5)));break;
                    case 2:
                        Set("Плата · Модель",Join(Field(4),Field(5)));
                        Set("Плата · Ревизия",Field(6));break;
                    case 3 when length>=6:
                        Set("Система · Корпус по SMBIOS",(r[5]&127) switch {
                            3 or 4 or 6 or 7=>"Настольный",8 or 9 or 10 or 14=>"Ноутбук",13=>"Моноблок",
                            17 or 23=>"Сервер",30=>"Планшет",31 or 32=>"Трансформер",35=>"Мини-ПК",_=>""});
                        break;
                    case 4 when length>=25&&(r[24]&64)!=0:
                        Set("Процессор · Разъём по SMBIOS",Field(4));
                        if(U16(r,18) is >0 and <5000)Set("Процессор · Внешняя частота SMBIOS",$"{U16(r,18)} МГц");
                        break;
                    case 9 when length>=9&&expansion<24:
                        string state=r[7] switch {3=>"свободен",4=>"занят",5=>"недоступен",_=>""};
                        int lanes=r[6] switch {8=>1,9=>2,10=>4,11=>8,12=>12,13=>16,14=>32,_=>0};
                        Set($"Плата · Разъём {++expansion} по SMBIOS",Join(Field(4),lanes>0?$"×{lanes}":"",state));
                        break;
                    case 16 when length>=15&&r[5]==3:
                        if(arrays.Add(U16(r,2))&&U16(r,13)<65535)slots+=U16(r,13);
                        string ecc=r[6] switch {3=>"нет",4=>"контроль чётности",5=>"ECC",6=>"многобитная ECC",7=>"CRC",_=>""};
                        if(ecc!="")Set($"ОЗУ · Коррекция массива {arrays.Count} по SMBIOS",ecc);
                        break;
                    // Nominal values are specifications, never live telemetry.
                    case 27 when length>=14&&cooling<12:
                        var speed=U16(r,12);
                        string fan=(r[6]&31) switch {3 or 4 or 5 or 6=>"Вентилятор",7=>"Тепловая трубка",_=>"Охлаждение"};
                        Set($"Плата · {fan} {++cooling} по SMBIOS",Join(Field(14),
                            speed is >0 and <32768?$"номинал {speed} об/мин":"номинал не указан"));
                        break;
                    case 26 or 28 or 29 when length>=22&&probes<16:
                        var nominal=U16(r,20);
                        if(nominal==0x8000)break;
                        string value=r[0] switch{26=>$"{nominal} мВ",28=>$"{(short)nominal/10d:0.#} °C",_=>$"{nominal} мА"};
                        Set($"Плата · Номинал датчика {++probes} по SMBIOS",Join(Field(4),value));
                        break;
                    case 17 when length>=19:
                        if(memory.Count>=1024)return false;
                        memory.Add((U16(r,4),Module(r,Field)));break;
                }
            }
            bytes=bytes[(length+end+2)..];
        }
        info["BIOS · SMBIOS"]=$"{raw[1]}.{raw[2]}";
        if(slots>0)info["ОЗУ · Слотов по SMBIOS"]=slots.ToString();
        int slot=0;
        foreach(var item in memory.Where(m=>arrays.Contains(m.Array)).Take(32))
            info[$"ОЗУ · Слот {++slot}"]=item.Entry;
        if(slots>32)info["ОЗУ · Отображение"]="До 32 записей SMBIOS";
        return true;
    }

    // Windows Thermal Zone Information reports kelvins and, if available,
    // tenths of a kelvin. Its system timestamp is a UTC FILETIME.
    // Firmware names are not evidence of die temperature. Never expose raw instance IDs.
    public static bool ProcessorZoneLabel(string name)=>
        System.Text.RegularExpressions.Regex.IsMatch(name,@"(?:^|[\\./])(?:CPU|PROCESSOR)[0-9]{0,2}(?:_[0-9]+)?\z",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase|System.Text.RegularExpressions.RegexOptions.CultureInvariant);
    public static bool ZoneTimestampValid(long timestamp,long now)=>
        timestamp>0&&now>0&&timestamp-now<=TimeSpan.TicksPerSecond&&now-timestamp<=8*TimeSpan.TicksPerSecond;
    public static double? ZoneTemperature(ulong kelvin,ulong tenths,long timestamp,long now){
        if(!ZoneTimestampValid(timestamp,now))return null;
        if(kelvin!=0&&tenths!=0&&Math.Abs(kelvin-tenths/10d)>1)return null;
        double c=(tenths!=0?tenths/10d:kelvin)-273.15;
        return c is >0 and <150?Math.Round(c,2):null;
    }

    public static bool SensorFresh(TimeSpan age,bool disk)=>
        age.TotalSeconds>=-1&&age.TotalSeconds<=(disk?30:10);

    // Display filters only. Some WMI publishers encode an unavailable
    // reading as zero, including fans; never infer a stopped fan from this.
    public static bool BoardValueValid(string unit,double value)=>unit switch {
        "°C"=>value is >0 and <150,
        "В"=>value is >=0.01 and <=60,
        "об/мин"=>value is >0 and <=40000,
        _=>false
    };

    // DMTF CIM_NumericSensor stores CurrentReading in BaseUnits × 10^UnitModifier.
    // Require compatible sensor type AND unit. A duty cycle or requested fan
    // speed must never be shown as the tachometer's measured RPM.
    public static (string Unit,double Value)? CimSensor(int type,int units,int modifier,int rate,double raw){
        if(rate!=0||modifier is < -12 or >12||!double.IsFinite(raw)||
            raw is <=0 or >=int.MaxValue or 65535)return null;
        double v=raw*Math.Pow(10,modifier);
        (string unit,double number)=(type,units) switch {
            (2,2)=>("°C",v), (2,3)=>("°C",(v-32)*5/9), (2,4)=>("°C",v-273.15),
            (3,5)=>("В",v), (5,19)=>("об/мин",v),
            _=>("",0d)
        };
        return BoardValueValid(unit,number)?(unit,number):null;
    }

    public static string? PublishedBoardUnit(string parent,string type,double value){
        if(!parent.StartsWith("/lpc/",StringComparison.OrdinalIgnoreCase)&&
           !parent.StartsWith("/motherboard/",StringComparison.OrdinalIgnoreCase)&&
           !parent.StartsWith("/ec/",StringComparison.OrdinalIgnoreCase)&&
           !parent.Equals("/motherboard",StringComparison.OrdinalIgnoreCase))return null;
        string unit=type switch {"Fan"=>"об/мин","Temperature"=>"°C","Voltage"=>"В",_=>""};
        return BoardValueValid(unit,value)?unit:null;
    }
}
