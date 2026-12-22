using System.Buffers.Binary;

namespace ByteBridge;

// The complete public payload. No battery tag, interface path, PnP ID,
// manufacturer, serial, radio address, network or audio endpoint names.
public sealed record NotebookBattery(int design,int full,int? cycles=null,int? remaining=null,
    int? percent=null,int? voltage=null,bool? charging=null,bool? discharging=null,int? rate=null);
public sealed record NotebookReadings(NotebookBattery[] batteries,Dictionary<string,int> devices);

public static class NotebookMeasurements {
    const uint SystemBattery=0x80000000,Relative=0x40000000,ShortTerm=0x20000000;
    public static bool IsSystem(uint flags)=>(flags&(SystemBattery|ShortTerm))==SystemBattery;

    // BATTERY_INFORMATION and BATTERY_STATUS. Microsoft specifies that zero
    // cycle count can mean "unsupported", so it is not evidence of no use.
    public static NotebookBattery? Decode(uint startTag,uint endTag,ReadOnlySpan<byte> info,ReadOnlySpan<byte> status) {
        if(startTag==0||startTag!=endTag||info.Length!=36)return null;
        static uint U32(ReadOnlySpan<byte> bytes,int index)=>BinaryPrimitives.ReadUInt32LittleEndian(bytes[index..]);
        var basis=Capacity(U32(info,0),U32(info,12),U32(info,16),U32(info,32));
        if(basis==null||status.Length!=16)return basis;
        return WithStatus(basis,U32(status,0),U32(status,4),U32(status,8),
            BinaryPrimitives.ReadInt32LittleEndian(status[12..]));
    }
    public static NotebookBattery? Capacity(uint flags,uint design,uint full,uint? cycles=null) {
        if(!IsSystem(flags)||(flags&Relative)!=0||design is 0 or >=1000000||full is 0 or >=1000000||
           full*4>design*5)return null;
        return new((int)design,(int)full,cycles is >0 and <=1000000?(int)cycles.Value:null);
    }
    public static NotebookBattery WithStatus(NotebookBattery basis,uint? power,uint? capacity,uint? voltage,int? rate) {
        int? current=capacity is <=1250000&&capacity.Value<=basis.full?(int)capacity.Value:null;
        // A contradictory state is not a valid zero watt or idle reading.
        bool valid=power is <=15&&(power.Value&6)!=6;
        bool? charging=valid?(power!.Value&4)!=0:null;
        bool? discharging=valid?(power!.Value&2)!=0:null;
        if(!valid||rate is <-500000 or >500000||
           rate>0&&charging!=true||rate<0&&discharging!=true||
           rate==0&&(charging==true||discharging==true))rate=null;
        return basis with {
            remaining=current,
            percent=current.HasValue?(int)Math.Round(100d*current.Value/basis.full,MidpointRounding.AwayFromZero):null,
            voltage=voltage is >0 and <=100000?(int)voltage.Value:null,
            charging=charging,discharging=discharging,rate=rate
        };
    }
    public static bool InternalPanel(uint output)=>output is 6 or 11 or 13 or 0x80000000;
    public static bool PrecisionTouchpad(IEnumerable<string> compatible) =>
        compatible.Any(id=>id.Equals("HID_DEVICE_UP:000D_U:0005",StringComparison.OrdinalIgnoreCase));
    public static bool ElanPointer(string? pnpClass,string? id) =>
        string.Equals(pnpClass,"Mouse",StringComparison.OrdinalIgnoreCase)&&id!=null&&
        (id.StartsWith(@"ACPI\ETD",StringComparison.OrdinalIgnoreCase)||
         id.StartsWith(@"ACPI\ELAN",StringComparison.OrdinalIgnoreCase));
    public static int? PointerCount(IEnumerable<uint?> states) {
        int count=0;
        foreach(var code in states) {
            if(code!=0)return null; // Present can be true even with CM_PROB_DEVICE_NOT_THERE.
            count++;
        }
        return count;
    }
    // Both rates are SInt32 in Windows root\wmi. Some providers report
    // discharge as a magnitude. Never negate the unknown INT_MIN sentinel.
    public static int? WmiRate(int? charge,int? discharge) {
        if(charge==int.MinValue)charge=null;
        if(discharge==int.MinValue)discharge=null;
        if(charge is >0 and <=500000&&discharge is null or 0)return charge;
        if(discharge is >=-500000 and <=500000 and not 0&&charge is null or 0)return -Math.Abs(discharge.Value);
        return charge==0&&discharge==0?0:null;
    }
    public static int? WindowsCharge(byte flags,byte percent)=>
        flags!=255&&(flags&128)==0&&percent<=100?percent:null;
    public static bool InternalDisk(ushort bus)=>bus is 1 or 3 or 8 or 10 or 11 or 17;
    public static void SetCount(Dictionary<string,int> devices,string key,int? value) {
        if(value is >=0 and <=255)devices[key]=value.Value;
    }
}
