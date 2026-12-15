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
        Append([16,0,4,0,0,3,0,0,0,0,0,0,0,3,0]);
        byte[] dimm=new byte[92];
        dimm[0]=17; dimm[4]=4;dimm[12]=0xff;dimm[13]=0x7f;dimm[16]=1;dimm[18]=34;
        dimm[21]=dimm[22]=dimm[32]=dimm[33]=0xff;
        dimm[23]=2;dimm[24]=3;dimm[26]=4;dimm[27]=2;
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
        string slot=facts["ОЗУ · Слот 1"];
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
        Inventory.Topology(topology,facts);
        Check(facts["Процессор · Ядер"]=="2","physical cores");
        Check(facts["Процессор · Кэш L2"]=="2 × 256 КиБ"&&facts["Процессор · Кэш L3"]=="3 МиБ","per-core and shared cache instances");
        Console.WriteLine($"{n} local inventory checks passed");
    }
}
