using System.Buffers.Binary;
using System.Management;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace ByteBridge;

// Passive Windows inventory. No device activation, scans for wireless
// networks, media streams, drive sector reads or changes to power settings.
internal static class NotebookProbe {
    const string BatteryScope=@"root\wmi";
    static readonly Guid BatteryClass=new("72631E54-78A4-11D0-BCF7-00AA00B7B32A");
    static readonly Guid CameraClass=new("E5323777-F976-4F5B-9B55-B94699C46E44");
    static readonly Guid KeyboardClass=new("884B96C3-56EF-11D1-BC8C-00A0C91405DD");
    static readonly Guid BluetoothClass=new("0850302A-B344-4FDA-9BE9-90576B8D46F0");

    sealed record Packs(NotebookBattery[] Readings,int? Count);
    static Task<T?> TryRead<T>(Func<T> read) where T:class =>
        Task.Run(()=>{try{return read();}catch(Exception){return null;}});
    static Task<Dictionary<string,int>?> Count(string key,Func<int?> read) =>
        TryRead(()=>{
            var row=new Dictionary<string,int>();
            NotebookMeasurements.SetCount(row,key,read());
            return row;
        });

    // Local display only. SYSTEM_POWER_STATUS is an aggregate, not a
    // per-battery measurement or a substitute for missing design capacity.
    [DllImport("kernel32.dll")]
    static extern bool GetSystemPowerStatus([Out] byte[] value);
    public static int? WindowsCharge() {
        var status=new byte[12];
        return GetSystemPowerStatus(status)?NotebookMeasurements.WindowsCharge(status[1],status[2]):null;
    }

    public static NotebookReadings Capture() {
        // Each task has a private result. No task can append measurements
        // after a snapshot has been returned, including after a WMI timeout.
        var batteries=TryRead(Batteries);
        var counts=new[]{
            Count("camera",()=>Interfaces(CameraClass).Length),
            Count("keyboard",()=>Interfaces(KeyboardClass).Length),
            Count("bluetooth",()=>Interfaces(BluetoothClass).Length),
            Count("audio",()=>BoardWindows.Audio().Count()),
            Count("wifi",()=>Wireless()),
            Count("screen",()=>Panels()),
            Count("touchpad",Touchpads),
            TryRead(Drives)
        };
        Task.WaitAll(counts.Cast<Task>().Append(batteries).ToArray(),2800);
        var devices=new Dictionary<string,int>();
        foreach(var job in counts)
            if(job.IsCompletedSuccessfully&&job.Result is {} fields)
                foreach(var (key,value) in fields)devices[key]=value;
        var packs=batteries.IsCompletedSuccessfully?batteries.Result:null;
        NotebookMeasurements.SetCount(devices,"battery",packs?.Count);
        return new(packs?.Readings??[],devices);
    }

    [DllImport("cfgmgr32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern uint CM_Get_Device_Interface_List_SizeW(out uint chars,ref Guid cls,nint filter,uint flags);
    [DllImport("cfgmgr32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern uint CM_Get_Device_Interface_ListW(ref Guid cls,nint filter,[Out] char[] result,uint chars,uint flags);
    static string[] Interfaces(Guid cls) {
        // CM_GET_DEVICE_INTERFACE_LIST_PRESENT = 0. Do not query old,
        // disconnected devices from installation history.
        for(int i=0;i<2;i++) {
            if(CM_Get_Device_Interface_List_SizeW(out uint n,ref cls,0,0)!=0||n is 0 or >262144)break;
            var multi=new char[n];
            uint rc=CM_Get_Device_Interface_ListW(ref cls,0,multi,n,0);
            if(rc==0x1A)continue;
            if(rc!=0||multi[^1]!='\0')break;
            return new string(multi).Split('\0',StringSplitOptions.RemoveEmptyEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }
        throw new InvalidDataException();
    }

    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern SafeFileHandle CreateFileW(string path,uint access,uint share,nint security,
                                               uint creation,uint flags,nint template);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool DeviceIoControl(SafeFileHandle h,uint control,[In] byte[] input,int size,
                                         [Out] byte[] output,int length,out int returned,nint async);
    // Windows battery class: IOCTL_BATTERY_QUERY_TAG, _INFORMATION and
    // _STATUS use FILE_READ_ACCESS. Never send IOCTL_BATTERY_SET_INFORMATION.
    const uint QueryTag=0x294040,QueryInfo=0x294044,QueryState=0x29404C;
    static bool Read(SafeFileHandle handle,uint operation,byte[] input,byte[] result) =>
        DeviceIoControl(handle,operation,input,input.Length,result,result.Length,out int received,0)&&received==result.Length;
    static uint Tag(SafeFileHandle handle) {
        var tag=new byte[4];
        return Read(handle,QueryTag,new byte[4],tag)?BinaryPrimitives.ReadUInt32LittleEndian(tag):0;
    }
    static Packs NativeBatteries() {
        var list=new List<NotebookBattery>();
        var paths=Interfaces(BatteryClass);
        if(paths.Length>16)throw new InvalidDataException();
        int count=0;
        bool partial=false;
        foreach(string path in paths) {
            if(!path.StartsWith(@"\\?\",StringComparison.Ordinal)){partial=true;continue;}
            using var handle=CreateFileW(path,0x80000000,3,0,3,0,0); // GENERIC_READ, OPEN_EXISTING
            if(handle.IsInvalid){partial=true;continue;}
            uint tag=Tag(handle);
            if(tag==0){partial=true;continue;}
            var query=new byte[12]; // BatteryInformation = 0
            BinaryPrimitives.WriteUInt32LittleEndian(query,tag);
            var info=new byte[36];
            if(!Read(handle,QueryInfo,query,info)){partial=true;continue;}
            if(!NotebookMeasurements.IsSystem(BinaryPrimitives.ReadUInt32LittleEndian(info)))continue;
            var wait=new byte[20]; // BATTERY_WAIT_STATUS, timeout = 0
            BinaryPrimitives.WriteUInt32LittleEndian(wait,tag);
            var status=new byte[16];
            if(!Read(handle,QueryState,wait,status))status=[];
            uint after=Tag(handle);
            if(after!=tag){partial=true;continue;}
            count++;
            if(NotebookMeasurements.Decode(tag,after,info,status) is {} battery)list.Add(battery);
        }
        return new(list.ToArray(),partial?null:count);
    }
    static Packs Batteries() {
        Packs? native=null;
        try {native=NativeBatteries();}catch(Exception){}
        // Never concatenate identities reported independently by the two APIs.
        if(native!=null&&(native.Readings.Length>0||native.Count.HasValue))return native;
        try {return WmiBatteries();}catch(Exception){return native??new([],null);}
    }

    static void Query(string scope,string sql,Action<ManagementObject> visit) {
        using var search=new ManagementObjectSearcher(scope,sql);
        search.Options.Timeout=TimeSpan.FromMilliseconds(1200);
        search.Options.Rewindable=false;
        using var items=search.Get();
        int seen=0;
        foreach(ManagementObject row in items)using(row) {
            if(++seen>512)throw new InvalidDataException();
            visit(row);
        }
    }
    // A replacement battery can reuse the previous instance path. Pair WMI
    // rows only by both that local path and the current nonzero tag.
    readonly record struct PackKey(string Instance,uint Tag);
    static Dictionary<PackKey,T> PackRows<T>(string table,string fields,Func<ManagementObject,T> read) {
        var values=new Dictionary<PackKey,T>();
        Query(BatteryScope,"SELECT Active,InstanceName,Tag,"+fields+" FROM "+table,row=>{
            if(row["Active"] is false)return;
            if(row["InstanceName"] is not string path||string.IsNullOrWhiteSpace(path)||
               row["Tag"] is not uint tag||tag==0||row["Active"] is not true||
               !values.TryAdd(new(path.ToUpperInvariant(),tag),read(row)))throw new InvalidDataException();
        });
        return values;
    }
    static Packs WmiBatteries() {
        var design=PackRows("BatteryStaticData","Capabilities,DesignedCapacity",
            row=>((uint)row["Capabilities"],(uint)row["DesignedCapacity"]));
        var full=PackRows("BatteryFullChargedCapacity","FullChargedCapacity",row=>(uint)row["FullChargedCapacity"]);
        var cycles=new Dictionary<PackKey,uint>();
        try {cycles=PackRows("BatteryCycleCount","CycleCount",row=>(uint)row["CycleCount"]);}catch(Exception){}
        var list=new Dictionary<PackKey,NotebookBattery>();
        int count=0;
        foreach(var (key,(caps,nominal)) in design) {
            if(!NotebookMeasurements.IsSystem(caps))continue;
            count++;
            if(full.TryGetValue(key,out uint capacity)&&
               NotebookMeasurements.Capacity(caps,nominal,capacity,cycles.GetValueOrDefault(key)) is {} reading)
                list.Add(key,reading);
        }
        try {
            var states=PackRows("BatteryStatus","RemainingCapacity,Voltage,Charging,Discharging,ChargeRate,DischargeRate",
                row=>(remaining:row["RemainingCapacity"] as uint?,voltage:row["Voltage"] as uint?,
                      charging:row["Charging"] as bool?,discharging:row["Discharging"] as bool?,
                      pos:row["ChargeRate"] as int?,neg:row["DischargeRate"] as int?));
            foreach(var (key,s) in states) {
                if(!list.TryGetValue(key,out var battery))continue;
                uint? power=s.charging.HasValue&&s.discharging.HasValue?
                    (s.charging.Value?4u:0)|(s.discharging.Value?2u:0):null;
                int? rate=NotebookMeasurements.WmiRate(s.pos,s.neg);
                list[key]=NotebookMeasurements.WithStatus(battery,power,s.remaining,s.voltage,rate);
            }
        } catch(Exception){}
        return new(list.Values.ToArray(),count);
    }

    static int Wireless() {
        int count=0;
        Query(@"root\StandardCimv2","SELECT InterfaceType FROM MSFT_NetAdapter "+
            "WHERE InterfaceType=71 AND HardwareInterface=TRUE AND Virtual=FALSE",row=>{
                if(row["InterfaceType"] is not uint type||type!=71)throw new InvalidDataException();
                count++;
            });
        return count;
    }
    static int Panels() {
        int count=0;
        Query(BatteryScope,"SELECT VideoOutputTechnology FROM WmiMonitorConnectionParams WHERE Active=TRUE",row=>{
            uint tech=row["VideoOutputTechnology"] switch {
                uint value=>value,int value=>unchecked((uint)value),_=>throw new InvalidDataException()
            };
            if(NotebookMeasurements.InternalPanel(tech))count++;
        });
        return count;
    }
    static int? Touchpads() {
        var states=new List<uint?>();
        Query(@"root\cimv2","SELECT CompatibleID,HardwareID,PNPClass,PNPDeviceID,ConfigManagerErrorCode FROM Win32_PnPEntity "+
            "WHERE Present=TRUE AND (PNPClass='HIDClass' OR PNPClass='Mouse')",row=>{
                var ids=(row["CompatibleID"] as string[]??[]).Concat(row["HardwareID"] as string[]??[]);
                if(NotebookMeasurements.PrecisionTouchpad(ids)||
                   NotebookMeasurements.ElanPointer(row["PNPClass"] as string,row["PNPDeviceID"] as string))
                    states.Add(row["ConfigManagerErrorCode"] as uint?);
            });
        return NotebookMeasurements.PointerCount(states);
    }
    static Dictionary<string,int> Drives() {
        int ssd=0,hdd=0;
        bool unknown=false;
        Query(@"root\Microsoft\Windows\Storage","SELECT BusType,MediaType FROM MSFT_PhysicalDisk",row=>{
            if(row["BusType"] is not ushort bus||bus==0){unknown=true;return;}
            if(!NotebookMeasurements.InternalDisk(bus))return;
            if(row["MediaType"] is not ushort media){unknown=true;return;}
            if(media==4)ssd++;
            else if(media==3)hdd++;
            else unknown=true;
        });
        var data=new Dictionary<string,int>();
        if(!unknown||ssd>0)NotebookMeasurements.SetCount(data,"ssd",ssd);
        if(!unknown||hdd>0)NotebookMeasurements.SetCount(data,"hdd",hdd);
        return data;
    }
}
