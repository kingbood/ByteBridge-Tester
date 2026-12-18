using ByteBridge;
using System.Buffers.Binary;
using System.Text;
static class InventoryTests {
    public static void Run() {
        int n=0;
        void Check(bool test,string name){if(!test)throw new Exception("Inventory: "+name);n++;}
        Check(Inventory.Signature(0x306a9)==(6,58,9),"Ivy Bridge");
        Check(Inventory.Signature(0xa20f12)==(25,33,2),"AMD extended family");
        Check(Inventory.Signature(0x17a3)==(7,10,3),"legacy stepping");
        var ivy=CpuThermometry.Select("GenuineIntel",0x306a9,0,32,65);
        Check(ivy.Profile=="Intel Ivy Bridge"&&ivy.Decode(105u<<16,0x803c0000,null)==45,"i3-3217U package DTS");
        Check(ivy.Decode(105u<<16,0x003c0000,null)==null&&ivy.Decode(0,0x803c0000,null)==null,"invalid package or unknown target");
        Check(ivy.Decode(105u<<16,0x807f0000,null)==null&&ivy.Decode(105u<<16,0x803c0000,100)==null,"range and target drift");
        Check(ivy.Decode(105u<<16,0x80070000,105)==98,"keep hot reading");
        Check(!CpuThermometry.Select("AuthenticAMD",0x306a9,0,32,65).DirectPackage &&
            !CpuThermometry.Select("GenuineIntel",0x306a9,int.MinValue,32,65).DirectPackage &&
            !CpuThermometry.Select("GenuineIntel",0x306a9,0,32,1).DirectPackage &&
            !CpuThermometry.Select("GenuineIntel",0x306a9,0,0,65).DirectPackage &&
            !CpuThermometry.Select("GenuineIntel",0xf06fa,0,32,65).DirectPackage,"unsupported package access");
        foreach(int model in new[]{0x2a,0x3a,0x3c,0x47,0x5e,0x9e,0xa5,0xa7,0x97,0xba,0xaa,0xbd,0xc6,0x8f}){
            int signature=0x600|((model&15)<<4)|((model&240)<<12);
            var intel=CpuThermometry.Select("GenuineIntel",signature,0,32,65);
            Check(intel.DirectPackage&&intel.Channel("CPU Package")==CpuChannel.Package&&
                intel.Channel("E-Core #2")==CpuChannel.Core&&intel.Channel("Core Max")==CpuChannel.Ignore,"Intel "+model);
        }
        foreach(int family in new[]{0x17,0x19,0x1a}){
            int signature=((family-15)<<20)|0xf00;
            var zen=CpuThermometry.Select("AuthenticAMD",signature,0,0,0);
            Check(zen.DecodeZen(400u<<21)==50 && zen.DecodeZen((792u<<21)|0x80000)==50 &&
                zen.DecodeZen(0)==null&&zen.DecodeZen(uint.MaxValue)==null,"AMD control temperature");
            Check(zen.Channel("Core (Tctl/Tdie)")==CpuChannel.Combined&&zen.Channel("CCD11 (Tdie)")==CpuChannel.Chiplet&&
                zen.Channel("CCDs Max (Tdie)")==CpuChannel.Ignore&&zen.Channel("Core (Tdie)")==CpuChannel.Die&&
                zen.Channel("Core (Tctl)")==CpuChannel.Control,"AMD sensor roles");
            Check(!CpuThermometry.Select("AuthenticAMD",signature,int.MinValue,0,0).DirectZen,"virtual AMD");
        }
        Check(CpuThermometry.Select("AuthenticAMD",0x600f00,0,0,0).UnsupportedAmd,"FX unsupported");
        Check(CpuThermometry.Select("AuthenticAMD",0xf00,0,0,0).Channel("Core #1")==CpuChannel.Core,"K8");
        var shm=new byte[624];
        void Put(int pos,int val)=>BinaryPrimitives.WriteInt32LittleEndian(shm.AsSpan(pos),val);
        Put(0,0x53695748);Put(4,2);Put(12,100);Put(20,44);Put(24,264);Put(28,1);
        Put(32,308);Put(36,316);Put(40,1);Put(308,1);
        "CPU [#0]: AMD FX-8350"u8.CopyTo(shm.AsSpan(52));
        "CPU (Tctl)"u8.CopyTo(shm.AsSpan(320));
        "°C"u8.CopyTo(shm.AsSpan(576));
        BinaryPrimitives.WriteDoubleLittleEndian(shm.AsSpan(592),44.5);
        Check(LegacyAmdSnapshot.Parse(shm,103)==44.5,"FX published CPU only");
        Check(LegacyAmdSnapshot.Parse(shm,106)==null&&LegacyAmdSnapshot.Parse(shm,90)==null,"expired or future");
        for(int len=0;len<shm.Length;len++)Check(LegacyAmdSnapshot.Parse(shm.AsSpan(0,len),100)==null,"truncated");
        foreach(int pos in new[]{0,4,20,24,28,32,36,40,52,308,312,320,576}) {
            int before=BitConverter.ToInt32(shm,pos);
            Put(pos,int.MaxValue);Check(LegacyAmdSnapshot.Parse(shm,100)==null,"invalid field "+pos);Put(pos,before);
        }
        BinaryPrimitives.WriteDoubleLittleEndian(shm.AsSpan(592),double.NaN);
        Check(LegacyAmdSnapshot.Parse(shm,100)==null,"invalid FX temperature");
        var facts=new Dictionary<string,string>();
        Inventory.Processor(facts);
        Check(facts.Keys.All(k=>k.StartsWith("Процессор · ")),"CPU scope");
        Check(Inventory.Clean("To be filled by O.E.M.")=="","placeholder");
        Check(Inventory.Clean(" ASUS\r\n P5 ")=="ASUS P5","spacing");
        Check(Inventory.Clean("BAD\0DATA")=="","control characters");

        var table=new List<byte>{0,3,6,0,0,0,0,0};
        void Append(byte[] r,params string[] fields){
            r[1]=(byte)r.Length;
            table.AddRange(r);
            table.AddRange(Encoding.UTF8.GetBytes(string.Join("\0",fields)));
            table.AddRange([0,0]);
        }
        Append([0,0,0,0,1,2,0,0,3],"Vendor","5.34","08/10/2024");
        Append([1,0,1,0,1,2,3,4],"Brand","Notebook","version","private-ID");
        Append([2,0,2,0,1,2,3,4],"ASUS","X550CC","1.0","private-board-serial");
        Append([3,0,3,0,0,10]);
        Append([9,0,8,0,1,0,13,4,0],"PCIe 1");
        Append([27,0,9,0,0,0,3,0,0,0,0,0,0xb8,0x0b,1],"CPU Fan");
        byte[] probe=new byte[22];probe[0]=26;probe[4]=1;
        BinaryPrimitives.WriteUInt16LittleEndian(probe.AsSpan(20),12000);
        Append(probe,"Rail");
        probe[0]=28;probe[21]=128;probe[20]=0;
        Append(probe,"private-unknown");
        Append([16,0,4,0,0,3,5,0,0,0,0,0,0,3,0]);
        byte[] dimm=new byte[92];
        dimm[0]=17; dimm[4]=4;dimm[12]=0xff;dimm[13]=0x7f;dimm[16]=1;dimm[18]=34;
        dimm[21]=dimm[22]=dimm[32]=dimm[33]=0xff;
        dimm[23]=2;dimm[24]=3;dimm[26]=4;dimm[27]=2;
        dimm[14]=13;dimm[10]=64;
        BinaryPrimitives.WriteUInt16LittleEndian(dimm.AsSpan(38),1100);
        BinaryPrimitives.WriteUInt32LittleEndian(dimm.AsSpan(28),65536);
        BinaryPrimitives.WriteUInt32LittleEndian(dimm.AsSpan(84),6400);
        BinaryPrimitives.WriteUInt32LittleEndian(dimm.AsSpan(88),5200);
        Append(dimm,"A1","Micron","private-DIMM-serial","Example");
        Append([17,0,5,0,4,0,0,0,0,0,0,0,0,0,0,0,1,0,0],"A2");
        Append([17,0,6,0,4,0,0,0,0,0,0,0,255,255,0,0,1,0,24],"B1");
        Append([17,0,7,0,9,0,0,0,0,0,0,0,0,0,0,0,1,0,0],"VRAM");
        Append([127,0,0,0]);
        var buf=table.ToArray();
        BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(4),buf.Length-8);
        Check(Inventory.Firmware(buf,facts),"SMBIOS 3.6");
        Check(facts["BIOS · Версия"]=="5.34"&&facts["Плата · Модель"]=="ASUS · X550CC","BIOS and board");
        Check(facts["ОЗУ · Слотов по SMBIOS"]=="3","array slot count");
        Check(facts["Система · Корпус по SMBIOS"]=="Ноутбук","case");
        Check(facts["Плата · Разъём 1 по SMBIOS"]=="PCIe 1 · ×16 · занят","PCIe lanes");
        Check(facts["Плата · Вентилятор 1 по SMBIOS"]=="CPU Fan · номинал 3000 об/мин","fan spec only");
        Check(facts["Плата · Номинал датчика 1 по SMBIOS"]=="Rail · 12000 мВ","voltage specification");
        Check(facts["ОЗУ · Коррекция массива 1 по SMBIOS"]=="ECC","array ECC");
        string slot=facts["ОЗУ · Слот 1"];
        Check(slot.Contains("SO-DIMM")&&slot.Contains("1100 мВ")&&slot.Contains("64 бит"),"module layout");
        Check(slot.Contains("DDR5")&&slot.Contains("64 ГиБ")&&slot.Contains("5200 МТ/с")&&slot.Contains("6400 МТ/с"),"extended DIMM");
        Check(facts["ОЗУ · Слот 2"].Contains("пусто")&&facts["ОЗУ · Слот 3"].Contains("неизвестен"),"empty vs unknown");
        Check(!facts.Values.Any(v=>v.Contains("private-")||v.Contains("VRAM")),"identifier and non-system exclusion");
        Check(!Inventory.Firmware(buf.AsSpan(0,buf.Length-1),new()),"bad table size");
        Check(!Inventory.Firmware([0,3,0,0,4,0,0,0,0,0,0,0],new()),"nonprogressing record");
        Check(!Inventory.Firmware([0,3,0,0,4,0,0,0,0,4,0,0],new()),"missing terminator");

        var topology=new byte[20*5];
        for(int i=0;i<5;i++){
            int pos=i*20; topology[pos+4]=20;
            if(i<2)continue;
            topology[pos]=2;topology[pos+8]=(byte)(i==4?3:2);
            BinaryPrimitives.WriteInt32LittleEndian(topology.AsSpan(pos+12),i==4?3145728:262144);
        }
        topology[29]=1;
        Inventory.Topology(topology,facts);
        Check(facts["Процессор · Классы ядер Windows"]=="класс 0 × 1 · класс 1 × 1","hybrid cores");
        long now=DateTime.UtcNow.ToFileTimeUtc();
        Check(Inventory.ProcessorZoneLabel(@"ACPI\ThermalZone\CPUZ_0")==false,"opaque zone");
        Check(Inventory.ProcessorZoneLabel(@"ACPI\ThermalZone\CPU0_0"),"CPU-labelled firmware zone");
        Check(!Inventory.ProcessorZoneLabel("GPU0")&&!Inventory.ProcessorZoneLabel("CPU_FAN"),"unrelated zones");
        Check(Inventory.ZoneTemperature(315,3152,now,now)==42.05,"ACPI tenths kelvin");
        Check(Inventory.ZoneTemperature(315,0,now,now)==41.85,"ACPI whole kelvin");
        Check(Inventory.ZoneTemperature(315,3900,now,now)==null,"conflicting zones");
        Check(Inventory.ZoneTemperature(0,0,now,now)==null,"missing zone");
        Check(Inventory.ZoneTemperature(315,0,now-90000000,now)==null&&Inventory.ZoneTemperature(315,0,now+20000000,now)==null,"stale or future zone");
        Check(Inventory.SensorFresh(TimeSpan.FromSeconds(24),true)&&!Inventory.SensorFresh(TimeSpan.FromSeconds(24),false),"slow SMART cadence");
        Check(!Inventory.SensorFresh(TimeSpan.FromSeconds(-3),true),"future sensor");
        Check(Inventory.ZoneTimestampValid(now-80000000,now)&&!Inventory.ZoneTimestampValid(0,now),"ACPI expiry boundary");
        Check(Inventory.CimSensor(2,2,-1,0,415)==("°C",41.5),"CIM Celsius tenths");
        Check(Inventory.CimSensor(2,3,0,0,104)==("°C",40d),"CIM Fahrenheit");
        Check(Inventory.CimSensor(2,4,-2,0,31515) is ("°C",var c)&&Math.Abs(c-42)<1e-6,"CIM Kelvin");
        Check(Inventory.CimSensor(3,5,-3,0,12000)==("В",12d),"CIM mV");
        Check(Inventory.CimSensor(5,19,0,0,1870)==("об/мин",1870d),"CIM RPM");
        Check(Inventory.CimSensor(5,19,0,3,250)==null,"not RPM per second");
        Check(Inventory.CimSensor(5,65,0,0,85)==null,"reject duty cycle");
        Check(Inventory.CimSensor(2,5,0,0,12)==null,"conflicting voltage and temperature");
        Check(Inventory.CimSensor(3,5,-6,0,65535)==null&&Inventory.CimSensor(5,19,0,0,0)==null,"sentinel values");
        Check(Inventory.CimSensor(3,5,-99,0,1e10)==null&&Inventory.CimSensor(3,5,0,0,double.NaN)==null,"bad scales");
        Check(Inventory.PublishedBoardUnit("/lpc/chip/0","Fan",1900)=="об/мин","published tachometer");
        Check(Inventory.PublishedBoardUnit("/motherboard","Temperature",91)=="°C","published board temperature");
        Check(Inventory.PublishedBoardUnit("/ec/0","Voltage",1.24)=="В","published EC rail");
        Check(Inventory.PublishedBoardUnit("/gpu-nvidia/0","Fan",1720)==null&&
              Inventory.PublishedBoardUnit("/lpc/chip","Control",60)==null,"no GPU duplicates or fan controls");
        Check(!Inventory.BoardValueValid("об/мин",0)&&!Inventory.BoardValueValid("об/мин",65535)&&
              !Inventory.BoardValueValid("В",double.PositiveInfinity)&&!Inventory.BoardValueValid("°C",-273.15),"unavailable channels");
        Check(facts["Процессор · Ядер"]=="2","physical cores");
        Check(facts["Процессор · Кэш L2"]=="2 × 256 КиБ"&&facts["Процессор · Кэш L3"]=="3 МиБ","per-core and shared cache instances");
        Console.WriteLine($"{n} local inventory checks passed");
    }
}
