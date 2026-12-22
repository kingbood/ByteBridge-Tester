using ByteBridge;
using System.Buffers.Binary;
using System.Text.Json;

public static class NotebookProbeTests {
    public static void Run() {
        int count=0;
        void Require(bool ok,string detail) {
            if(!ok)throw new Exception("Notebook probe · "+detail);
            count++;
        }
        const uint battery=0x80000000;
        static void Set(byte[] buffer,int at,uint n)=>BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(at),n);
        var info=new byte[36];
        Set(info,0,battery);
        Set(info,12,50000);
        Set(info,16,48000);
        Set(info,32,104);
        var status=new byte[16];
        Set(status,0,2);
        Set(status,4,12000);
        Set(status,8,12100);
        Set(status,12,unchecked((uint)-6500));
        var b=NotebookMeasurements.Decode(12,12,info,status)??throw new Exception("Missing battery");
        Require(b.design==50000&&b.full==48000&&b.cycles==104,"same battery design and full");
        Require(b.remaining==12000&&b.percent==25&&b.voltage==12100,"percentage uses actual full");
        Require(b.charging==false&&b.discharging==true&&b.rate==-6500,"signed discharge");
        Require(NotebookMeasurements.Decode(12,13,info,status)==null,"battery changed");
        Require(NotebookMeasurements.Decode(0,0,info,status)==null,"no battery tag");
        Require(NotebookMeasurements.Decode(12,12,info.AsSpan(0,35),status)==null,"truncated static page");
        Require(NotebookMeasurements.Decode(12,12,info,status.AsSpan(0,15)) is {remaining:null,percent:null,rate:null},
            "truncated status");
        Set(status,0,5);Set(status,12,10250);Set(status,4,48000);
        Require(NotebookMeasurements.Decode(1,1,info,status) is {charging:true,discharging:false,percent:100,rate:10250},
            "charging on mains");
        Set(status,4,0);Set(status,12,0);
        Require(NotebookMeasurements.Decode(1,1,info,status) is {remaining:0,percent:0,rate:null},
            "empty is valid but no charge rate");
        Set(info,32,0);
        Require(NotebookMeasurements.Decode(1,1,info,status)?.cycles==null,"unsupported cycles are unknown");
        Set(info,32,uint.MaxValue);
        Require(NotebookMeasurements.Decode(1,1,info,status)?.cycles==null,"invalid cycles");
        Set(status,0,6);Set(status,4,uint.MaxValue);Set(status,8,uint.MaxValue);Set(status,12,0x80000000);
        Require(NotebookMeasurements.Decode(1,1,info,status) is
            {charging:null,discharging:null,rate:null,remaining:null,percent:null,voltage:null},"contradiction and sentinels");
        Require(NotebookMeasurements.Capacity(0xc0000000,500,450)==null,"no relative units");
        Require(NotebookMeasurements.Capacity(0xa0000000,500,450)==null,"no UPS");
        Require(NotebookMeasurements.Capacity(0,500,450)==null,"not a system battery");
        Require(NotebookMeasurements.Capacity(battery,0,450)==null&&
                NotebookMeasurements.Capacity(battery,500,0)==null,"zero capacity");
        Require(NotebookMeasurements.Capacity(battery,800000,1000000)==null&&
                NotebookMeasurements.Capacity(battery,1000000,800000)==null,"capacity bounds");
        Require(NotebookMeasurements.Capacity(battery,40000,50001)==null&&
                NotebookMeasurements.Capacity(battery,40000,50000,1000000)?.cycles==1000000,"full vs design ceiling");
        Require(NotebookMeasurements.WithStatus(b,1,49999,0,0) is
            {remaining:null,percent:null,voltage:null,charging:false,discharging:false,rate:0},"no clipping above full");
        Require(NotebookMeasurements.WithStatus(b,2,10000,100001,15000) is
            {voltage:null,rate:null,discharging:true},"inconsistent sign");
        Require(NotebookMeasurements.WithStatus(b,2,10000,100000,-500000) is
            {voltage:100000,rate:-500000},"telemetry limits");
        Require(NotebookMeasurements.WithStatus(b,4,10000,100000,500001).rate==null,"implausible power");
        Require(NotebookMeasurements.WithStatus(b,null,null,null,null) is
            {voltage:null,rate:null,charging:null,discharging:null},"unavailable data");
        Require(NotebookMeasurements.Capacity(battery,uint.MaxValue,uint.MaxValue)==null,"unknown battery cannot provide a capacity");
        Require(NotebookMeasurements.WindowsCharge(0,255)==null&&NotebookMeasurements.WindowsCharge(128,97)==null&&
                NotebookMeasurements.WindowsCharge(255,97)==null,"unavailable system charge is never 100%");
        Require(NotebookMeasurements.WindowsCharge(0,95)==95&&NotebookMeasurements.WindowsCharge(8,0)==0,
            "known system charge");
        Require(NotebookMeasurements.WmiRate(0,int.MinValue)==null&&NotebookMeasurements.WmiRate(0,4900)==-4900&&
                NotebookMeasurements.WmiRate(0,-4900)==-4900&&NotebookMeasurements.WmiRate(4800,0)==4800&&
                NotebookMeasurements.WmiRate(100,50)==null,"signed WMI rate");
        Require(NotebookMeasurements.ElanPointer("Mouse",@"ACPI\ETD0000")&&
                NotebookMeasurements.ElanPointer("mouse",@"ACPI\ELAN0000")&&
                !NotebookMeasurements.ElanPointer("Keyboard",@"ACPI\ELAN0000")&&
                !NotebookMeasurements.ElanPointer("Mouse",@"HID\VID_0000"),"ELAN legacy pointing device");
        Require(NotebookMeasurements.PointerCount([])==0&&NotebookMeasurements.PointerCount([0])==1&&
                NotebookMeasurements.PointerCount([24])==null&&NotebookMeasurements.PointerCount([null])==null,
            "code 24 is not a confirmed absent or working touchpad");
        Require(NotebookMeasurements.InternalPanel(0x80000000)&&NotebookMeasurements.InternalPanel(11)&&
                !NotebookMeasurements.InternalPanel(10)&&!NotebookMeasurements.InternalPanel(5),"internal panel only");
        Require(NotebookMeasurements.PrecisionTouchpad(["HID_DEVICE_UP:000D_U:0005"])&&
                !NotebookMeasurements.PrecisionTouchpad(["HID_DEVICE_UP:000D_U:0004","HID_DEVICE_SYSTEM_MOUSE"]),
            "distinguish touchscreen and mouse");
        Require(NotebookMeasurements.InternalDisk(11)&&NotebookMeasurements.InternalDisk(17)&&
                !NotebookMeasurements.InternalDisk(7)&&!NotebookMeasurements.InternalDisk(12)&&
                !NotebookMeasurements.InternalDisk(14),"skip USB, SD and virtual drives");
        var devices=new Dictionary<string,int>();
        NotebookMeasurements.SetCount(devices,"camera",null);
        NotebookMeasurements.SetCount(devices,"screen",0);
        NotebookMeasurements.SetCount(devices,"bluetooth",-1);
        NotebookMeasurements.SetCount(devices,"audio",256);
        NotebookMeasurements.SetCount(devices,"keyboard",255);
        Require(devices.Count==2&&devices["screen"]==0&&devices["keyboard"]==255,"absence versus zero");
        var json=JsonSerializer.SerializeToElement(new NotebookReadings([b],devices),Wire.Opt);
        var pack=json.GetProperty("batteries")[0];
        Require(json.EnumerateObject().Count()==2&&json.GetProperty("devices").GetProperty("screen").GetInt32()==0,
            "known top-level fields");
        string[] fields=["design","full","cycles","remaining","percent","voltage","charging","discharging","rate"];
        Require(pack.EnumerateObject().Count()==fields.Length&&pack.EnumerateObject().All(p=>fields.Contains(p.Name)),
            "no local IDs in battery packet");
        Console.WriteLine($"{count} notebook battery and device checks passed");
    }
}
