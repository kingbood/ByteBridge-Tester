using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace ByteBridge;

// Windows storage *queries* only. No raw ATA passthrough, formatting,
// setting features, failure-prediction enable/disable or writable handles.
internal sealed class SmartDevice : IDisposable {
    const uint DeviceNumber=0x002D1080,QueryProperty=0x002D1400,
        GeometryEx=0x000700A0,PredictFailure=0x002D1100;
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true,ExactSpelling=true)]
    static extern SafeFileHandle CreateFileW(string path,uint access,uint share,nint security,
                                               uint creation,uint flags,nint template);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool DeviceIoControl(SafeFileHandle h,uint control,[In] byte[]? query,int queryLength,
                                         [Out] byte[] response,int maxBytes,out int returned,nint async);
    readonly int number;
    readonly ulong size;
    readonly SafeFileHandle handle;
    readonly byte[] numberReply=new byte[12],nvmeReply=new byte[NvmeHealth.RequestBytes],prediction=new byte[516];
    readonly byte[] nvmeQuery=NvmeHealth.Query();
    readonly (uint Bus,string? Serial) identity;
    public int Binding {get;}
    public bool IsNativeNvme=>identity.Bus==17;
    public bool IsAta=>identity.Bus is 3 or 11;
    public SmartDevice(int number,ulong size,string? serial) {
        this.number=number;
        this.size=size;
        if(number<0||size==0)throw new Stop("Не подтверждён номер или размер физического накопителя.");
        // Zero desired access permits metadata queries without opening
        // physical sectors for read or write. OPEN_EXISTING cannot create.
        handle=CreateFileW(@"\\.\PhysicalDrive"+number,0,3,0,3,0,0);
        if(handle.IsInvalid) {
            int error=Marshal.GetLastPInvokeError();
            handle.Dispose();
            throw new Stop($"Не удалось открыть выбранное устройство для опроса SMART. Код Windows {error}.");
        }
        try {
            identity=Inspect(handle);
            bool? same=SmartIdentity.SameSerial(serial,identity.Serial,IsAta);
            if(same==false)throw new Stop("Серийный номер накопителя в SMART отличается от номера Windows. Выберите диск заново.");
            Binding=same==true?2:1;
        } catch {handle.Dispose();throw;}
    }

    static int Query(SafeFileHandle h,uint control,byte[]? query,byte[] reply,bool optional=false) {
        if(!DeviceIoControl(h,control,query,query?.Length??0,reply,reply.Length,out int received,0)) {
            int error=Marshal.GetLastPInvokeError();
            // The first unsupported property can select a fallback. Media
            // removal or an I/O fault is never treated as missing support.
            if(optional&&error is 1 or 5 or 50 or 87 or 120)return 0;
            throw new Stop($"Не удалось опросить физический накопитель. Код Windows {error}. Проверьте подключение и драйвер.");
        }
        if(received<=0||received>reply.Length)throw new Stop("Windows вернула неверный размер ответа накопителя.");
        return received;
    }
    void Number(SafeFileHandle h) {
        int n=Query(h,DeviceNumber,null,numberReply);
        if(!SmartIdentity.IsPhysicalDrive(numberReply.AsSpan(0,n),number))
            throw new Stop("Номер физического диска не совпадает с выбранным. Опрос остановлен.");
    }
    (uint Bus,string? Serial) Inspect(SafeFileHandle h) {
        Number(h);
        var geometry=new byte[256];
        if(Query(h,GeometryEx,null,geometry)<32||BinaryPrimitives.ReadUInt64LittleEndian(geometry.AsSpan(24))!=size)
            throw new Stop("Размер физического накопителя не совпадает с выбранным. Чтение отменено.");
        var descriptor=new byte[4096];
        int n=Query(h,QueryProperty,new byte[12],descriptor); // StorageDeviceProperty
        return SmartIdentity.Descriptor(descriptor.AsSpan(0,n));
    }
    public void VerifyHandle(SafeFileHandle h) {
        if(Inspect(h)!=identity)
            throw new Stop("Чтение и SMART относятся к разным устройствам. Выберите накопитель заново.");
    }
    public void VerifyPresent()=>Number(handle);

    public Dictionary<string,double>? Nvme(bool optional,out double? temperature) {
        temperature=null;
        if(!IsNativeNvme)return null;
        int n=Query(handle,QueryProperty,nvmeQuery,nvmeReply,optional);
        return n==0?null:NvmeHealth.Parse(nvmeReply.AsSpan(0,n),out temperature);
    }
    public bool? Predict(bool optional) {
        if(!IsAta)return null;
        int n=Query(handle,PredictFailure,null,prediction,optional);
        return n==0?null:SmartIdentity.PredictFailure(prediction.AsSpan(0,n));
    }
    public void Dispose()=>handle.Dispose();
}
