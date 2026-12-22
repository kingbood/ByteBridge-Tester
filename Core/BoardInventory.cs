using System.Buffers.Binary;

namespace ByteBridge;

// All results describe records or active interfaces. No connector count
// constitutes evidence that individual ports or slots have been exercised.
public static class BoardInventory {
    public static int Format(IEnumerable<int> enclosureTypes) {
        int formats=0;
        // Some firmware providers retain the high bit for chassis lock.
        foreach(int type in enclosureTypes)if((uint)type<=255)formats|=(type&127) switch {
            3 or 4 or 5 or 6 or 7 or 13 or 15 or 16 or 24 or 35 or 36=>1,
            8 or 9 or 10 or 14 or 31 or 32=>2,
            _=>0
        };
        // Docking station, tablet, server and conflicting records do not
        // establish one of the two supported case types by themselves.
        return formats is 1 or 2?formats:0;
    }
    public static bool UsbDevice(string id) {
        // Count the parent VID/PID device once, not every function of a
        // composite device, a root hub or a software-enumerated endpoint.
        if(!id.StartsWith(@"USB\VID_",StringComparison.OrdinalIgnoreCase))return false;
        int split=id.IndexOf('\\',4);
        if(split<21||split==id.Length-1)return false;
        var model=id.AsSpan(4,split-4);
        return model.Length==17&&model[8..13].Equals("&PID_",StringComparison.OrdinalIgnoreCase)&&
            IsHex(model[4..8])&&IsHex(model[13..]);
        static bool IsHex(ReadOnlySpan<char> digits) {
            foreach(char c in digits)if(!char.IsAsciiHexDigit(c))return false;
            return true;
        }
    }
    public static bool EthernetLink(uint ifType,bool physical,bool virtualNic,uint link,uint operational) =>
        ifType==6&&physical&&!virtualNic&&link==1&&operational==1;
    public static bool ExternalDisplay(uint technology)=>technology is
        0 or 1 or 2 or 3 or 4 or 5 or 8 or 9 or 10 or 12 or 14 or 16 or 18;
    public static string[] LocalHashes(string channel,IEnumerable<string> ids) {
        var seen=new HashSet<string>(StringComparer.Ordinal);
        foreach(var id in ids) {
            if(string.IsNullOrWhiteSpace(id)||id.Length>2048||id.Contains('\0'))
                throw new FormatException("Invalid device token");
            seen.Add(Wire.Hash("ByteBridge.Board.1\0"+channel+"\0"+id.Trim().ToUpperInvariant()));
            if(seen.Count>256)throw new FormatException("Too many device tokens");
        }
        return seen.Order(StringComparer.Ordinal).ToArray();
    }

    // RawSMBIOSData header, followed by DSP0134 structures. Do not copy
    // strings (serial numbers, manufacturer strings, user asset tags).
    public static Dictionary<string,double>? Firmware(ReadOnlySpan<byte> raw) {
        if(raw.Length is <14 or >2097152||raw[1] is <2 or >9||
           BinaryPrimitives.ReadUInt32LittleEndian(raw[4..])!=raw.Length-8)return null;
        static ushort U16(ReadOnlySpan<byte> data,int offset)=>BinaryPrimitives.ReadUInt16LittleEndian(data[offset..]);
        int slots=0,free=0,used=0,connectors=0,external=0,memory=0,devices=0,enabled=0;
        bool unknownMemory=false;
        var handles=new HashSet<ushort>();
        var rest=raw[8..];
        bool ended=false;
        while(!rest.IsEmpty) {
            if(rest.Length<6||handles.Count>8192)return null;
            int length=rest[1];
            if(length<4||length>rest.Length-2)return null;
            int end=rest[length..].IndexOf("\0\0"u8);
            if(end<0)return null;
            var record=rest[..length];
            rest=rest[(length+end+2)..];
            if(record[0]==127){ended=true;break;}
            if(record[0]==126)continue;
            if(!handles.Add(U16(record,2)))return null;
            switch(record[0]){
                case 8: // Port Connector Information
                    if(length<9)return null;
                    connectors++;
                    if(record[7] is not (0 or 255))external++;
                    break;
                case 9: // System Slots. Unknown usage is neither free nor in use.
                    if(length<12)return null;
                    slots++;
                    if(record[7]==3)free++;
                    if(record[7]==4)used++;
                    break;
                case 16: // System RAM only, exclude video and cache arrays.
                    if(length<15)return null;
                    if(record[5]==3) {
                        int n=U16(record,13);
                        if(n is 0 or >4096)unknownMemory=true;
                        else memory+=n;
                    }
                    break;
                case 41: // Onboard Devices Extended Information
                    if(length<11)return null;
                    devices++;
                    if((record[5]&128)!=0)enabled++;
                    break;
            }
        }
        if(!ended&&raw[1]>=3)return null;
        var result=new Dictionary<string,double>{{"mbSmbiosMajor",raw[1]},{"mbSmbiosMinor",raw[2]}};
        if(slots>0) {
            result["mbSlotRecords"]=slots;
            result["mbSlotsAvailable"]=free;
            result["mbSlotsInUse"]=used;
        }
        if(connectors>0) {
            result["mbConnectorRecords"]=connectors;
            result["mbExternalConnectors"]=external;
        }
        if(memory>0&&!unknownMemory)result["mbMemorySlots"]=memory;
        if(devices>0) {
            result["mbOnboardDevices"]=devices;
            result["mbOnboardEnabled"]=enabled;
        }
        return result;
    }
}
