using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace ByteBridge;

// All sources are read-only. Never pick an adapter by friendly name, fall
// back to the first display device, or load an arbitrary user-supplied ROM.
internal static class GpuFirmware {
    const string DisplayClass="{4d36e968-e325-11ce-bfc1-08002be10318}";
    const uint Acpi=0x41435049,Vfct=0x54434656;

    public static void Inspect(Report r,string? windowsPnp,string? dxgiPci,string? bios){
        var dx=GpuFirmwareData.Pci(dxgiPci);
        var win=GpuFirmwareData.Pci(windowsPnp);
        // Publish only canonical PCI board identifiers. The PnP instance
        // suffix stays private and cannot be used to track a machine.
        if(dx.HasValue)r.Field("VBIOS · PCI DXGI",dx.Value.ToString());
        if(win.HasValue)r.Field("VBIOS · PCI Windows",win.Value.ToString());
        bool conflict=false;
        string ids="Нет двух источников для сравнения PCI.";
        if(dx is FirmwarePci gpu&&win is FirmwarePci os){
            bool same=gpu.Vendor==os.Vendor&&gpu.Device==os.Device;
            r.Results["vbiosPciMatch"]=same?1:0;
            conflict=!same;
            ids=same?"PCI совпадает, номер платы доступен не везде.":"Windows и DXGI сообщают разные PCI ID.";
            if(same&&gpu.Subsystem!=null&&os.Subsystem!=null){
                conflict=gpu.Subsystem!=os.Subsystem;
                r.Results["vbiosSubsystemMatch"]=conflict?0:1;
                ids=conflict?"Различается идентификатор платы SUBSYS.":"PCI и SUBSYS совпадают в Windows и DXGI.";
            }
        }
        r.Field("VBIOS · идентификаторы",ids);
        if(conflict)r.Miss("VBIOS · идентификаторы не совпадают, чтение дополнительных источников пропущено");

        FirmwareAddress? address=null;
        string? windows=null,nvidia=null;
        byte[]? image=null;
        if(!conflict&&dx is FirmwarePci {Subsystem:not null} target&&OperatingSystem.IsWindows()){
            if(win==target&&GpuFirmwareData.IsInstance(windowsPnp)){
                address=Try(()=>ReadAddress(windowsPnp!));
                windows=Try(()=>WindowsVersion(windowsPnp!,target));
                if(target.Vendor==0x1002&&address is FirmwareAddress location)
                    image=Try(()=>VfctImage(target,location));
            }
            if(target.Vendor==0x10de&&Environment.Is64BitProcess)
                nvidia=Try(()=>NvidiaVersion(target,address));
        }

        if(windows!=null)r.Field("VBIOS · Windows",windows);
        if(nvidia!=null)r.Field("VBIOS · NVAPI",nvidia);
        if(string.IsNullOrWhiteSpace(bios)&&(nvidia??windows) is string found){
            r.Field("VBIOS",found);
            r.Field("Источник VBIOS",nvidia!=null?"NVAPI":"Windows");
            r.Missing.Remove("VBIOS");
        }
        var sameVersion=GpuFirmwareData.VersionsAgree(bios,windows,nvidia);
        if(sameVersion.HasValue)r.Results["vbiosVersionMatch"]=sameVersion.Value?1:0;
        r.Field("VBIOS · версии",sameVersion switch{
            true=>"Версии совпадают. Источники могут использовать один драйвер.",
            false=>"Версии различаются. Windows могла сохранить прежние данные драйвера.",
            null=>"Для сравнения нужны две версии одного формата."
        });
        if(sameVersion==false)r.Miss("VBIOS · источники сообщают разные версии");

        if(image==null||dx==null){
            r.Field("VBIOS · образ","Подлинность не подтверждена. Нет доступного образа для этой карты.");
            r.Miss("Подлинность и история изменений VBIOS");
            return;
        }
        var result=GpuFirmwareData.Inspect(image,dx.Value);
        r.Results["vbiosImageBytes"]=image.Length;
        r.Field("VBIOS · источник образа","ACPI VFCT");
        r.Results["vbiosStructureOk"]=result.StructureOk?1:0;
        if(result.ChecksumOk.HasValue)r.Results["vbiosChecksumOk"]=result.ChecksumOk.Value?1:0;
        r.Field("VBIOS · SHA-256",result.Sha256);
        r.Field("VBIOS · образ","Копия из таблицы ACPI VFCT. "+(!result.StructureOk?
            "Структура PCI ROM или связь образа с картой не подтверждена.":
            result.ChecksumOk switch{
                true=>"Структура и контрольная сумма раздела x86 проверены.",
                false=>"Контрольная сумма раздела x86 не совпала.",
                null=>"Структура EFI проверена. Раздела x86 нет."
            }));
        bool? match=null;
        if(result.StructureOk&&result.ChecksumOk!=false)
            match=Try(()=>Reference(dx.Value,result,image.Length));
        if(match.HasValue)r.Results["vbiosReferenceMatch"]=match.Value?1:0;
        r.Field("VBIOS · эталон",match switch{
            true=>"Копия из ACPI совпадает с образцом из подписанного каталога ByteBridge. Чтение микросхемы не проводилось.",
            false=>"Подлинность не подтверждена. Отличие от образцов может объясняться официальным обновлением.",
            null=>"Подлинность не подтверждена. Нет сверки с подписанным образцом этой платы."
        });
        r.Miss("Содержимое микросхемы и история изменений VBIOS");
    }

    static T? Try<T>(Func<T?> read){
        try{return read();}
        catch(Exception e)when(e is not OutOfMemoryException){return default;}
    }

    static string? WindowsVersion(string pnp,FirmwarePci target){
        using var node=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\"+pnp,false);
        if(node?.GetValue("Driver") is not string driver||!driver.StartsWith(DisplayClass+@"\",StringComparison.OrdinalIgnoreCase)||
           !Regex.IsMatch(driver[39..],@"\A[0-9]{4}\z"))return null;
        using var key=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\"+driver,false);
        if(key==null)return null;
        if(GpuFirmwareData.Pci(key.GetValue("MatchingDeviceId") as string) is FirmwarePci id&&
            (id.Vendor!=target.Vendor||id.Device!=target.Device||id.Subsystem!=null&&id.Subsystem!=target.Subsystem))return null;
        return GpuFirmwareData.Version(key.GetValue("HardwareInformation.BiosString",null,RegistryValueOptions.DoNotExpandEnvironmentNames));
    }

    [DllImport("cfgmgr32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern uint CM_Locate_DevNodeW(out uint node,string id,uint flags);
    [DllImport("cfgmgr32.dll",ExactSpelling=true)]
    static extern uint CM_Get_DevNode_Registry_PropertyW(uint node,uint property,out uint type,out uint value,ref uint length,uint flags);
    static FirmwareAddress? ReadAddress(string pnp){
        if(CM_Locate_DevNodeW(out uint node,pnp,0)!=0)return null;
        uint? Read(uint property){
            uint size=4;
            return CM_Get_DevNode_Registry_PropertyW(node,property,out uint type,out uint value,ref size,0)==0&&
                type==4&&size==4?value:null;
        }
        if(Read(0x16) is not uint bus||Read(0x1d) is not uint address||
            bus>255||(address>>16)>31||(address&65535)>7)return null;
        return new(bus,address>>16,address&65535);
    }
    [DllImport("kernel32.dll")] static extern uint EnumSystemFirmwareTables(uint provider,[Out] uint[]? names,uint bytes);
    [DllImport("kernel32.dll")] static extern uint GetSystemFirmwareTable(uint provider,uint id,[Out] byte[]? data,uint bytes);
    static byte[]? VfctImage(FirmwarePci target,FirmwareAddress address){
        uint length=EnumSystemFirmwareTables(Acpi,null,0);
        if(length is 0 or >65536||length%4!=0)return null;
        var ids=new uint[length/4];
        if(EnumSystemFirmwareTables(Acpi,ids,length)!=length||ids.Count(id=>id==Vfct)!=1)return null;
        length=GetSystemFirmwareTable(Acpi,Vfct,null,0);
        if(length is <76 or >GpuFirmwareData.MaxTable)return null;
        var data=new byte[length];
        if(GetSystemFirmwareTable(Acpi,Vfct,data,length)!=length)return null;
        return GpuFirmwareData.FromVfct(data,target,address);
    }

    // Public NVAPI query IDs from NVIDIA's nvapi_interface.h. No private
    // EEPROM entry points or flash utilities are used.
    [DllImport("nvapi64.dll",EntryPoint="nvapi_QueryInterface",CallingConvention=CallingConvention.Cdecl,ExactSpelling=true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern nint Query(uint id);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int Session();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] unsafe delegate int Enumerate(nint* handles,out uint count);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int PciIds(nint handle,out uint id,out uint subsystem,out uint revision,out uint external);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int Bus(nint handle,out uint bus);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] unsafe delegate int ReadVersion(nint handle,byte* text);
    static T? Api<T>(uint id)where T:Delegate{
        var address=Query(id);
        return address==0?null:Marshal.GetDelegateForFunctionPointer<T>(address);
    }
    static unsafe string? NvidiaVersion(FirmwarePci target,FirmwareAddress? address){
        var init=Api<Session>(0x0150e828);
        var unload=Api<Session>(0xd22bdd7e);
        if(init==null||unload==null||init()!=0)return null;
        try{
            var enumerate=Api<Enumerate>(0xe5ac921f);
            var pci=Api<PciIds>(0x2ddfb66e);
            var bus=Api<Bus>(0x1be0b8e5);
            var read=Api<ReadVersion>(0xa561fd7d);
            nint* handles=stackalloc nint[64];
            if(pci==null||read==null||enumerate==null||enumerate(handles,out uint count)!=0||count is 0 or >64)return null;
            nint chosen=0;
            for(int i=0;i<count;i++){
                var h=handles[i];
                if(h==0||pci(h,out uint id,out uint sub,out _,out _)!=0)return null;
                if((id&65535)!=target.Vendor||id>>16!=target.Device||sub!=target.Subsystem)continue;
                if(address is FirmwareAddress location){
                    if(bus==null||bus(h,out uint value)!=0)return null;
                    if(value!=location.Bus)continue;
                }
                if(chosen!=0)return null;
                chosen=h;
            }
            if(chosen==0)return null;
            byte* text=stackalloc byte[64];
            new Span<byte>(text,64).Clear();
            if(read(chosen,text)!=0)return null;
            return GpuFirmwareData.Version(Encoding.ASCII.GetString(new ReadOnlySpan<byte>(text,64)));
        }finally{unload();}
    }

    static bool? Reference(FirmwarePci target,FirmwareImage result,int size){
        var root=AppContext.BaseDirectory;
        string catalog=Path.Combine(root,GpuFirmwareData.CatalogPath);
        if(!File.Exists(catalog))return null;
        static byte[] Bytes(string path,int max){
            using var stream=File.OpenRead(path);
            if(stream.Length<=0||stream.Length>max)throw new InvalidDataException();
            byte[] data=new byte[stream.Length];
            stream.ReadExactly(data);
            return data;
        }
        string origin=typeof(GpuFirmware).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(x=>x.Key=="BridgeOrigin").Value!;
        return GpuFirmwareData.SignedReference(Bytes(Path.Combine(root,"release.json"),512*1024),
            origin,Bytes(catalog,4*1024*1024),target,result,size);
    }
}
