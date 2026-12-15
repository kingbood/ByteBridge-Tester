using System.Management;
using System.Runtime.InteropServices;
namespace ByteBridge;

// Invoked in the local inspector process only, independent of stress plans.
// No OpenCL initialization, disk handles, vendor DLLs, ring-0 drivers or writes.
internal static class SystemOverview {
    [DllImport("kernel32.dll")]
    static extern uint GetSystemFirmwareTable(uint provider,uint id,[Out] byte[]? data,uint length);
    [DllImport("kernel32.dll")]
    static extern bool GetLogicalProcessorInformationEx(int relation,[Out] byte[]? data,ref uint length);
    [DllImport("kernel32.dll")]
    static extern uint GetActiveProcessorCount(ushort group);
    [DllImport("kernel32.dll")]
    static extern bool GetFirmwareType(out int kind);

    public static Dictionary<string,string> Read() {
        var info=new Dictionary<string,string>();
        void ReadPart(string key,Action read) {
            try {read();}
            catch(Exception){info.TryAdd(key,"Данные недоступны");}
        }
        info["Система · ОС"]=RuntimeInformation.OSDescription+" · "+RuntimeInformation.OSArchitecture;
        ReadPart("Процессор · CPUID",()=>Inventory.Processor(info));
        ReadPart("Процессор · Топология",()=>{
            uint threads=GetActiveProcessorCount(ushort.MaxValue);
            if(threads>0)info["Процессор · Логических процессоров"]=threads.ToString();
            uint length=0;
            const int all=0xffff;
            GetLogicalProcessorInformationEx(all,null,ref length);
            if(length is >0 and <=4194304){
                var data=new byte[length];
                if(GetLogicalProcessorInformationEx(all,data,ref length))
                    Inventory.Topology(data.AsSpan(0,(int)length),info);
            }
            if(!info.ContainsKey("Процессор · Ядер"))info["Процессор · Топология"]="Данные недоступны";
        });
        ReadPart("BIOS · SMBIOS",()=>{
            const uint rsmb=0x52534d42;
            uint size=GetSystemFirmwareTable(rsmb,0,null,0);
            if(size is >=8 and <=2097152){
                byte[] raw=new byte[size];
                if(GetSystemFirmwareTable(rsmb,0,raw,size)==size&&Inventory.Firmware(raw,info))return;
            }
            info["BIOS · SMBIOS"]="Таблица недоступна или неполна";
        });
        ReadPart("BIOS · Загрузка",()=>{
            if(GetFirmwareType(out int kind))info["BIOS · Загрузка"]=kind switch {1=>"Legacy BIOS",2=>"UEFI",_=>"Не определено"};
        });
        ReadPart("ОЗУ · Объём",()=>{
            var memory=SystemMemory.Read();
            if(memory.TotalMiB>0) {
                info["ОЗУ · Видит Windows"]=$"{memory.TotalMiB} МиБ";
                info["ОЗУ · Доступно сейчас"]=$"{memory.AvailableMiB} МиБ";
            }
        });
        if(!info.ContainsKey("Плата · Модель"))info["Плата · Модель"]="Нет данных SMBIOS";
        if(!info.ContainsKey("ОЗУ · Слот 1"))info["ОЗУ · Модули"]="Нет сведений о слотах SMBIOS";
        ReadPart("Видеокарты · DXGI",()=>DirectXStress.DescribeAdapters(info));
        ReadPart("Видеокарты · Драйверы",()=>ReadDisplayDrivers(info));
        ReadPart("Накопители · Диски",()=>ReadDisks(info));
        return info;
    }

    static void ReadDisplayDrivers(Dictionary<string,string> info) {
        // Keep WMI display modes separate from DXGI adapters: enumerations
        // can differ on hybrid notebooks and on virtual desktops.
        using var search=new ManagementObjectSearcher(@"root\cimv2",
            "SELECT Name,DriverVersion,CurrentHorizontalResolution,CurrentVerticalResolution,CurrentRefreshRate FROM Win32_VideoController");
        search.Options.Timeout=TimeSpan.FromSeconds(2);
        using var rows=search.Get();
        int index=0;
        foreach(ManagementObject row in rows)using(row){
            string name=Inventory.Clean(row["Name"]?.ToString());
            string version=Inventory.Clean(row["DriverVersion"]?.ToString());
            if(name==""||version=="")continue;
            string text=$"{name} · {version}";
            if(row["CurrentHorizontalResolution"] is uint w&&w>0&&row["CurrentVerticalResolution"] is uint h&&h>0){
                text+=$" · {w} × {h}";
                if(row["CurrentRefreshRate"] is uint hz&&hz is >1 and <=2000)text+=$" · {hz} Гц";
            }
            info[$"Видеокарты · Драйвер Windows {++index}"]=text;
            if(index>=16)break;
        }
    }

    static void ReadDisks(Dictionary<string,string> info) {
        int count=0;
        void Query(bool physical) {
            string query=physical?
                "SELECT FriendlyName,Size,MediaType,BusType,PhysicalSectorSize,LogicalSectorSize,FirmwareVersion,SpindleSpeed,HealthStatus FROM MSFT_PhysicalDisk":
                "SELECT Model,Size,FirmwareRevision FROM Win32_DiskDrive";
            using var search=new ManagementObjectSearcher(physical?@"root\Microsoft\Windows\Storage":@"root\cimv2",query);
            search.Options.Timeout=TimeSpan.FromSeconds(4);
            using var rows=search.Get();
            foreach(ManagementObject row in rows)using(row){
                string Text(string key)=>Inventory.Clean(row[key]?.ToString());
                ulong Number(string key)=>ulong.TryParse(Text(key),out ulong n)?n:0;
                var parts=new List<string>();
                string model=Text(physical?"FriendlyName":"Model");
                if(model!="")parts.Add(model);
                ulong size=Number("Size");
                if(size>0)parts.Add($"{size/1073741824d:0.##} ГиБ");
                if(physical){
                    string type=Number("MediaType") switch {3=>"HDD",4=>"SSD",5=>"SCM",_=>""};
                    if(type!="")parts.Add(type);
                    string bus=Number("BusType") switch {1=>"SCSI",3=>"ATA",7=>"USB",8=>"RAID",10=>"SAS",11=>"SATA",12=>"SD",13=>"MMC",17=>"NVMe",_=>""};
                    if(bus!="")parts.Add(bus);
                    if(Number("SpindleSpeed") is >0 and <100000)parts.Add($"{Number("SpindleSpeed")} об/мин");
                    string status=Text("HealthStatus") switch {"0"=>"норма","1"=>"предупреждение","2"=>"неисправность",_=>""};
                    if(status!="")parts.Add("состояние по Windows · "+status);
                    ulong logical=Number("LogicalSectorSize"),native=Number("PhysicalSectorSize");
                    if(logical>0&&native>0)parts.Add($"сектор лог. / физ. {logical} / {native} Б");
                }
                string firmware=Text(physical?"FirmwareVersion":"FirmwareRevision");
                if(firmware!="")parts.Add("прошивка "+firmware);
                if(parts.Count>0)info[$"Накопители · Диск {++count}"]=string.Join(" · ",parts);
                if(count>=32)break;
            }
        }
        try {Query(true);}catch(Exception){/* Older Windows storage providers can reject a property. */}
        if(count==0)Query(false);
        if(count==0)info["Накопители · Диски"]="Нет данных WMI";
    }
}

internal sealed unsafe partial class DirectXStress {
    // IDXGIAdapter1.GetDesc1 has a pointer-sized memory count, unlike the
    // 32-bit AdapterRAM returned by Win32_VideoController.
    internal static void DescribeAdapters(Dictionary<string,string> info) {
        Guid iid=new("770aae78-f26f-4dba-a829-253c83d1b387");
        nint factory=0;
        if(CreateDXGIFactory1(&iid,&factory)<0||factory==0)throw new InvalidOperationException();
        try {
            var enumerate=(delegate* unmanaged[Stdcall]<nint,uint,nint*,int>)Slot(factory,12);
            int count=0;
            for(uint i=0;i<32;i++){
                nint current=0;
                int hr=enumerate(factory,i,&current);
                if((uint)hr==0x887A0002)break;
                if(hr<0||current==0)throw new InvalidOperationException();
                try {
                    AdapterDesc desc=default;
                    if(((delegate* unmanaged[Stdcall]<nint,AdapterDesc*,int>)Slot(current,10))(current,&desc)<0)continue;
                    if((desc.Flags&3)!=0)continue;
                    string model=Inventory.Clean(new string(desc.Description,0,128).TrimEnd('\0'));
                    string pci=$"{desc.Vendor:X4}:{desc.Device:X4}";
                    info[$"Видеокарты · Адаптер {++count}"]=$"{model} · PCI {pci} · выделено по DXGI {desc.DedicatedVideo>>20} МиБ";
                    if(desc.Shared>0)info[$"Видеокарты · Адаптер {count} · общая память DXGI"]=$"До {desc.Shared>>20} МиБ ОЗУ";
                    if(desc.Subsystem!=0&&desc.Subsystem!=uint.MaxValue)
                        info[$"Видеокарты · Адаптер {count} · PCI Subsystem"]=$"{desc.Subsystem:X8} · ревизия {desc.Revision:X2}";
                } finally {Release(current);}
            }
            if(count==0)info["Видеокарты · DXGI"]="Нет сведений об аппаратных адаптерах";
        } finally {Release(factory);}
    }
}
