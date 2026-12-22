using ByteBridge;
using System.Buffers.Binary;

// Synthetic fixtures only. No WMI queries, USB requests or registry access.
public static class BoardProbeTests {
    public static void Run() {
        int count=0;
        void Require(bool ok,string detail) {
            if(!ok)throw new Exception("Board inventory · "+detail);
            count++;
        }
        Require(BoardInventory.Format([3,5])==1&&BoardInventory.Format([13])==1,"desktop chassis");
        Require(BoardInventory.Format([9,12])==2&&BoardInventory.Format([31])==2,"portable and dock");
        Require(BoardInventory.Format([0x89])==2&&BoardInventory.Format([0x109])==0,"chassis lock bit");
        Require(BoardInventory.Format([])==0&&BoardInventory.Format([1,2,12])==0,"unknown");
        Require(BoardInventory.Format([3,9])==0,"conflicting chassis");
        const string usb=@"USB\VID_046D&PID_C534\6&24B28E5&0&4";
        Require(BoardInventory.UsbDevice(usb)&&BoardInventory.UsbDevice(usb.ToLowerInvariant()),"USB VID PID");
        Require(!BoardInventory.UsbDevice(@"USB\VID_046D&PID_C534&MI_00\1"),"composite child");
        Require(!BoardInventory.UsbDevice(@"USB\ROOT_HUB30\4&12345"),"root hub");
        Require(!BoardInventory.UsbDevice(@"USB\VID_G46D&PID_C534\4"),"malformed ID");
        var first=BoardInventory.LocalHashes("usb",[usb,usb.ToLowerInvariant(),"other"]);
        var second=BoardInventory.LocalHashes("usb",["OTHER",usb]);
        Require(first.Length==2&&first.SequenceEqual(second),"stable deduplicated IDs");
        Require(first.All(s=>s.Length==64&&s.All(char.IsAsciiHexDigit)),"only hashes");
        Require(!first.Contains(BoardInventory.LocalHashes("audio",[usb])[0]),"separate channel domains");
        Require(BoardInventory.LocalHashes("lan",[]).Length==0,"empty channel");
        Require(BoardInventory.EthernetLink(6,true,false,1,1),"physical wired link up");
        Require(!BoardInventory.EthernetLink(6,true,false,2,1),"no cable");
        Require(!BoardInventory.EthernetLink(6,true,false,1,2),"interface down");
        Require(!BoardInventory.EthernetLink(71,true,false,1,1),"wireless");
        Require(!BoardInventory.EthernetLink(6,false,true,1,1),"virtual NIC");
        Require(BoardInventory.ExternalDisplay(5)&&BoardInventory.ExternalDisplay(10),"HDMI and DP");
        Require(new uint[]{6,11,13,15,17,0x80000000,uint.MaxValue}.All(t=>!BoardInventory.ExternalDisplay(t)),
            "internal panel and wireless excluded");

        var table=new List<byte>{0,3,5,0,0,0,0,0};
        byte handle=0;
        void Record(byte kind,int length,int offset=0,byte value=0) {
            byte[] data=new byte[length+2];
            data[0]=kind;data[1]=(byte)length;data[2]=++handle;
            if(offset>0)data[offset]=value;
            if(kind==16)data[5]=3;
            table.AddRange(data);
        }
        byte[] Bytes() {
            byte[] data=table.ToArray();
            BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(4),data.Length-8);
            return data;
        }
        Record(9,17,7,3);Record(9,17,7,4);Record(9,17,7,2);
        Record(8,9,7,1);Record(8,9);
        Record(16,15,13,2);Record(16,15,13,4);
        Record(41,11,5,0x85);Record(41,11,5,7);
        Require(BoardInventory.Firmware(Bytes())==null,"missing SMBIOS 3 end marker");
        Record(127,4);
        var raw=Bytes();
        var summary=BoardInventory.Firmware(raw)??throw new Exception("SMBIOS fixture rejected");
        Require(summary["mbSlotRecords"]==3&&summary["mbSlotsAvailable"]==1&&summary["mbSlotsInUse"]==1,"slot usage");
        Require(summary["mbConnectorRecords"]==2&&summary["mbExternalConnectors"]==1,"external connectors");
        Require(summary["mbOnboardDevices"]==2&&summary["mbOnboardEnabled"]==1,"enabled onboard devices");
        Require(summary["mbMemorySlots"]==6&&summary["mbSmbiosMinor"]==5,"memory arrays and version");
        Require(!summary.Keys.Any(k=>k.StartsWith("mbPort",StringComparison.Ordinal)),"manual results separate");
        for(int i=0;i<raw.Length;i++)
            Require(BoardInventory.Firmware(raw.AsSpan(0,i))==null,"reject truncation");
        raw[9]=3;
        Require(BoardInventory.Firmware(raw)==null,"undersized record");
        raw=Bytes();raw[10]=2;
        Require(BoardInventory.Firmware(raw)==null,"duplicate handles");
        raw=Bytes();raw[^1]=1;
        Require(BoardInventory.Firmware(raw)==null,"missing terminator");
        table.RemoveRange(8,table.Count-8);
        Record(16,15);Record(127,4);
        var unknown=BoardInventory.Firmware(Bytes());
        Require(unknown!=null&&!unknown.ContainsKey("mbMemorySlots")&&!unknown.ContainsKey("mbSlotRecords"),
            "unknown quantities remain absent");
        Console.WriteLine($"{count} board inventory and probe checks passed");
    }
}
