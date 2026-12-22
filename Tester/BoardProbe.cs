using System.Buffers.Binary;
using System.Management;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace ByteBridge;

internal sealed partial class Worker {
    // Separate probe process. Only local opaque IDs cross the pipe. Never
    // place identifiers, endpoint names or device paths in a Report.
    internal static void ProbeBoard() {
        var shape=Task.Run(BoardWindows.FormFactor);
        var tasks=new Dictionary<string,Task<string[]?>> {
            ["usb"]=Capture("usb",BoardWindows.Usb),
            ["display"]=Capture("display",BoardWindows.Displays),
            ["lan"]=Capture("lan",BoardWindows.Links),
            ["audio"]=Capture("audio",BoardWindows.Audio),
            ["card"]=Capture("card",BoardWindows.Cards)
        };
        static Task<string[]?> Capture(string channel,Func<IEnumerable<string>> read) =>
            Task.Run<string[]?>(()=>{
                try {return BoardInventory.LocalHashes(channel,read());}
                catch(Exception){return null;}
            });
        Task.WaitAll(tasks.Values.Cast<Task>().Append(shape).ToArray(),2500);
        int format=shape.IsCompletedSuccessfully?shape.Result:0;
        var channels=new Dictionary<string,string[]>();
        foreach(var (key,task) in tasks)
            if(task.IsCompletedSuccessfully&&task.Result is {} ids)channels[key]=ids;
        Send(new{type="boardProbe",format,channels});
    }

    internal static void InspectBoard(Report report) {
        // Only the calling thread updates the report. If a provider exceeds
        // the budget its private result is ignored, even if it finishes later.
        static Task<Dictionary<string,double>> Collect(Action<Dictionary<string,double>> read) =>
            Task.Run(()=>{
                var data=new Dictionary<string,double>();
                try {read(data);}catch(Exception){}
                return data;
            });
        var jobs=new[] {
            Collect(d=>d["mbFormat"]=BoardWindows.FormFactor()),
            Collect(BoardWindows.Firmware),
            Collect(BoardWindows.Tpm),
            Collect(BoardWindows.Smbios),
            Collect(d=>d["mbPciDevices"]=BoardWindows.PciCount()),
            Collect(d=>d["mbUsbControllers"]=BoardWindows.UsbControllers())
        };
        Task.WaitAll(jobs,2500);
        report.Results["mbFormat"]=0;
        foreach(var job in jobs)
            if(job.IsCompletedSuccessfully)
                foreach(var (key,value) in job.Result)report.Results[key]=value;
    }
}

internal static class BoardWindows {
    const string Cim=@"root\cimv2";
    // Unlike Optional(), preserve the distinction between an unsupported
    // provider and a successful enumeration of zero devices.
    static void Enumerate(string scope,string query,Action<ManagementObject> visit) {
        using var search=new ManagementObjectSearcher(scope,query);
        search.Options.Timeout=TimeSpan.FromMilliseconds(1500);
        search.Options.Rewindable=false;
        using var list=search.Get();
        int n=0;
        foreach(ManagementObject row in list)using(row) {
            if(++n>512)throw new InvalidDataException();
            visit(row);
        }
    }
    public static int FormFactor() {
        try {
            var types=new List<int>();
            Enumerate(Cim,"SELECT ChassisTypes FROM Win32_SystemEnclosure",row=>{
                if(row["ChassisTypes"] is ushort[] t)types.AddRange(t.Select(v=>(int)v));
            });
            return BoardInventory.Format(types);
        } catch(Exception){return 0;}
    }
    public static int UsbControllers() {
        int count=0;
        Enumerate(Cim,"SELECT ConfigManagerErrorCode FROM Win32_USBController",row=>{
            if(row["ConfigManagerErrorCode"] is not uint error)throw new InvalidDataException();
            if(error==0)count++;
        });
        return count;
    }

    public static IEnumerable<string> Links() {
        var links=new List<string>();
        Enumerate(@"root\StandardCimv2",
            "SELECT InterfaceGuid,InterfaceType,HardwareInterface,Virtual,MediaConnectState,InterfaceOperationalStatus "+
            "FROM MSFT_NetAdapter WHERE InterfaceType=6 AND HardwareInterface=TRUE AND Virtual=FALSE",row=>{
                if(row["InterfaceType"] is not uint type||row["HardwareInterface"] is not bool hardware||
                   row["Virtual"] is not bool virtualNic||row["MediaConnectState"] is not uint link||
                   row["InterfaceOperationalStatus"] is not uint status||link is not (1 or 2))
                    throw new InvalidDataException();
                if(!BoardInventory.EthernetLink(type,hardware,virtualNic,link,status))return;
                if(!Guid.TryParse(row["InterfaceGuid"] as string,out Guid guid)||guid==Guid.Empty)
                    throw new InvalidDataException();
                links.Add(guid.ToString("N"));
            });
        return links;
    }

    public static IEnumerable<string> Cards() {
        // BusTypeSd only. A USB disk or an empty reader is not evidence that
        // a memory card was recognized. No drive letters or volume reads.
        var cards=new List<string>();
        Enumerate(@"root\Microsoft\Windows\Storage",
            "SELECT Number,Size,BusType FROM MSFT_Disk WHERE BusType=12",row=>{
                if(row["BusType"] is not ushort bus||bus!=12||row["Size"] is not ulong size||
                   row["Number"] is not uint number)throw new InvalidDataException();
                if(size>0)cards.Add(FormattableString.Invariant($"{number}:{size}"));
            });
        return cards;
    }

    [DllImport("kernel32.dll")] static extern bool GetFirmwareType(out int kind);
    [DllImport("kernel32.dll")] static extern uint GetSystemFirmwareTable(uint provider,uint id,[Out] byte[]? data,uint length);
    [DllImport("tbs.dll",ExactSpelling=true)] static extern uint Tbsi_GetDeviceInfo(uint size,[Out] uint[] info);
    public static void Firmware(Dictionary<string,double> data) {
        if(!GetFirmwareType(out int kind)||kind is not (1 or 2))return;
        data["mbFirmware"]=kind;
        if(kind!=2)return;
        using var state=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\SecureBoot\State",false);
        if(state?.GetValue("UEFISecureBootEnabled") is int enabled&&enabled is 0 or 1)
            data["mbSecureBoot"]=enabled;
    }
    public static void Tpm(Dictionary<string,double> data) {
        // Tbsi_GetDeviceInfo is metadata only. No TPM commands or key access.
        var info=new uint[4];
        if(Tbsi_GetDeviceInfo(16,info)==0&&info[0]==1&&info[1] is 1 or 2)
            data["mbTpmVersion"]=info[1]==1?12:20;
    }
    public static void Smbios(Dictionary<string,double> data) {
        const uint raw=0x52534D42;
        uint length=GetSystemFirmwareTable(raw,0,null,0);
        if(length is <14 or >2097152)return;
        var buffer=new byte[length];
        try {
            if(GetSystemFirmwareTable(raw,0,buffer,length)==length&&BoardInventory.Firmware(buffer) is {} values)
                foreach(var (key,value) in values)data[key]=value;
        } finally {Array.Clear(buffer);}
    }

    [DllImport("cfgmgr32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern uint CM_Get_Device_ID_List_SizeW(out uint chars,string filter,uint flags);
    [DllImport("cfgmgr32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern uint CM_Get_Device_ID_ListW(string filter,[Out] char[] buffer,uint chars,uint flags);
    [DllImport("cfgmgr32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern uint CM_Locate_DevNodeW(out uint dev,string id,uint flags);
    [DllImport("cfgmgr32.dll")]
    static extern uint CM_Get_DevNode_Status(out uint status,out uint problem,uint dev,uint flags);
    static string[] Present(string bus) {
        const uint filter=0x101; // CM_GETIDLIST_FILTER_ENUMERATOR | CM_GETIDLIST_FILTER_PRESENT
        for(int attempt=0;attempt<2;attempt++) {
            if(CM_Get_Device_ID_List_SizeW(out uint chars,bus,filter)!=0||chars is 0 or >524288)break;
            var list=new char[chars];
            uint rc=CM_Get_Device_ID_ListW(bus,list,chars,filter);
            if(rc==0x1A)continue; // CR_BUFFER_SMALL during hot plug
            if(rc!=0||list[^1]!='\0')break;
            return new string(list).Split('\0',StringSplitOptions.RemoveEmptyEntries);
        }
        throw new InvalidDataException();
    }
    public static int PciCount()=>Present("PCI").Length;
    public static IEnumerable<string> Usb() {
        foreach(string id in Present("USB")) {
            if(!BoardInventory.UsbDevice(id))continue;
            if(CM_Locate_DevNodeW(out uint dev,id,0)!=0||
               CM_Get_DevNode_Status(out uint flags,out uint problem,dev,0)!=0)throw new InvalidDataException();
            if((flags&0x408)==8&&problem==0)yield return id; // DN_STARTED, no DN_HAS_PROBLEM
        }
    }

    [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint flags,out uint paths,out uint modes);
    [DllImport("user32.dll")] static extern int QueryDisplayConfig(uint flags,ref uint paths,[Out] byte[] pathData,
        ref uint modes,[Out] byte[] modeData,nint topology);
    public static IEnumerable<string> Displays() {
        // DISPLAYCONFIG_PATH_INFO contains a 20-byte source, a 48-byte
        // target and flags. No EDID, user monitor names or settings needed.
        const uint active=2; // QDC_ONLY_ACTIVE_PATHS
        for(int attempt=0;attempt<2;attempt++) {
            if(GetDisplayConfigBufferSizes(active,out uint paths,out uint modes)!=0||paths>256||modes>512)break;
            if(paths==0)return [];
            var pathData=new byte[paths*72];
            var modeData=new byte[Math.Max(1u,modes)*64];
            int result=QueryDisplayConfig(active,ref paths,pathData,ref modes,modeData,0);
            if(result==122)continue; // ERROR_INSUFFICIENT_BUFFER on topology change
            if(result!=0||paths>pathData.Length/72)break;
            var displays=new List<string>();
            for(int i=0;i<paths;i++) {
                var path=pathData.AsSpan(i*72,72);
                if(BinaryPrimitives.ReadUInt32LittleEndian(path[60..])==0||
                   !BoardInventory.ExternalDisplay(BinaryPrimitives.ReadUInt32LittleEndian(path[36..])))continue;
                // LUID and target ID identify the active output for this boot.
                displays.Add(Convert.ToHexString(path[20..32]));
            }
            return displays;
        }
        throw new InvalidDataException();
    }

    [ComImport,Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class AudioEnumerator {}
    [ComImport,Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioEnumerator {void EnumAudioEndpoints(int flow,uint mask,out IAudioCollection devices);}
    [ComImport,Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioCollection {void GetCount(out uint n);void Item(uint index,out IAudioDevice device);}
    [ComImport,Guid("D666063F-1587-4E43-81F1-B948E807363F"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioDevice {
        void Activate(ref Guid iid,uint context,nint parameters,out nint value);
        void OpenPropertyStore(uint access,out nint store);
        void GetId([MarshalAs(UnmanagedType.LPWStr)]out string id);
    }
    public static IEnumerable<string> Audio() {
        var ids=new List<string>();
        var enumerator=(IAudioEnumerator)new AudioEnumerator();
        try {
            enumerator.EnumAudioEndpoints(2,1,out var endpoints); // eAll, DEVICE_STATE_ACTIVE
            try {
                endpoints.GetCount(out uint n);
                if(n>256)throw new InvalidDataException();
                for(uint i=0;i<n;i++) {
                    endpoints.Item(i,out var device);
                    try {device.GetId(out string id);ids.Add(id);}
                    finally {Marshal.ReleaseComObject(device);}
                }
            } finally {Marshal.ReleaseComObject(endpoints);}
        } finally {Marshal.ReleaseComObject(enumerator);}
        return ids;
    }
}
