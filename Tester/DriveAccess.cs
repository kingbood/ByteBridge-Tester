using DiskInfoToolkit;
using Microsoft.Win32.SafeHandles;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace ByteBridge;
internal sealed partial class Worker {
    internal record DriveCard(int DriveNumber,ulong TotalSize,string? Model,string? Vendor,string? UnitHash,
        string Key,string BusType,string? Firmware,bool IsDynamicDisk,string[] Roots,bool Matched,long? Health,double Limit);
    internal record PollResult(double? Temperature,string Status,Dictionary<string,double> Counters,string[] Missing,
        string? Reason,bool Fault,bool Protection);
    internal sealed unsafe class DriveAccess:IDisposable {
        readonly HardwareBridge? bridge;
        readonly bool ssd;
        readonly DiskInfoToolkit.Storage[] list=[];
        public DriveCard[] Cards {get;}
        DiskInfoToolkit.Storage? selected;
        DriveCard? card;
        SmartSession? health;
        readonly Dictionary<string,double> counters=new();
        readonly List<string> missing=[];
        SafeFileHandle? h;
        void* ptr;
        int sector;
        long fresh;
        public DriveAccess(bool ssd){
            this.ssd=ssd;
            if(HardwareBridge.Active){
                bridge=new();
                try{Cards=bridge.Ask<DriveCard[]>((byte)(ssd?2:3));return;}
                catch{bridge.Dispose();throw;}
            }
        var physical=Optional("SELECT DeviceId,MediaType,SerialNumber,FriendlyName,Size,HealthStatus FROM MSFT_PhysicalDisk",Storage);
        StorageManager.ReloadStorages();
        list=StorageManager.Storages.Where(d=>!d.IsRemoveableMedia&&d.DriveNumber>=0&&d.TotalSize>=16*MiB).Where(d=>{
            var meta=physical.FirstOrDefault(x=>SmartIdentity.MatchWindows(d.DriveNumber,d.SerialNumber,d.TotalSize,
                x.Get("DeviceId"),x.Get("SerialNumber"),x.Get("Size")));
            long type=meta?.Num("MediaType")??0;
            if(type==4||type==3) return (type==4)==ssd && (ssd||!(d.IsSSD||d.IsNVMe));
            return ssd && (d.IsNVMe||d.IsSSD);
        }).ToArray();

            Cards=list.Select(d=>{
                var meta=physical.SingleOrDefault(x=>SmartIdentity.MatchWindows(d.DriveNumber,d.SerialNumber,d.TotalSize,
                    x.Get("DeviceId"),x.Get("SerialNumber"),x.Get("Size")));
                return new DriveCard(d.DriveNumber,d.TotalSize,d.Model,d.Vendor,Wire.Id(d.SerialNumber),
                    Wire.Hash(Wire.Json(new{d.DriveNumber,d.Model,d.TotalSize,d.SerialNumber,d.Firmware})),d.BusType.ToString(),
                    d.Firmware,d.IsDynamicDisk,d.Partitions.Where(p=>p.DriveLetter.HasValue).Select(p=>p.DriveLetter+@":\").ToArray(),
                    meta!=null,long.TryParse(meta?.Get("HealthStatus"),out var status)?status:null,
                    Guard.Limit(ssd?"ssd":"hdd",d.Smart.TemperatureWarning));
            }).ToArray();
        }
        public bool Select(int i){
            if(bridge!=null)return bridge.Ask<bool>(4,0,i);
            if(card!=null||(uint)i>=(uint)list.Length)throw new IOException();
            selected=list[i];card=Cards[i];
            health=new SmartSession(selected,ssd,counters,missing.Add);
            return true;
        }
        public PollResult Poll(){
            if(bridge!=null)return bridge.Ask<PollResult>(5);
            fresh=0;
            if(selected==null||!StorageManager.Storages.Contains(selected))throw new Stop("Накопитель отключён.");
            long start=Stopwatch.GetTimestamp();
            double? t=health!.Refresh();
            Stop? fail=null;
            try{health.Check(card!.Health);}catch(Stop e){fail=e;}
            if(fail==null&&t is >0&&t<card!.Limit)fresh=start;
            return new(t,health.Status,counters,missing.ToArray(),fail?.Message,fail?.Fault??false,fail?.Protection??false);
        }
        public int Open(){
            if(bridge!=null)return bridge.Ask<int>(6);
            if(card==null||h!=null)throw new IOException();
            var disk=card;
        const uint GenericRead=0x80000000,NoBuffering=0x20000000,GeometryEx=0x000700A0;
        // Never request write access, lock a volume or inspect the contents of blocks.
        h=CreateFileW(@"\\.\PhysicalDrive"+disk.DriveNumber,GenericRead,3,0,3,NoBuffering,0);
        if(h.IsInvalid)return 0;
        byte[] geometry=new byte[256];
        // DISK_GEOMETRY_EX places BytesPerSector at byte 20 and DiskSize at byte 24.
        if(!DeviceIoControl(h,GeometryEx,0,0,geometry,geometry.Length,out int received,0)||received<32||
           BitConverter.ToUInt64(geometry,24)!=disk.TotalSize||disk.TotalSize>long.MaxValue)
            throw new Stop("Размер открытого физического диска не подтверждён. Чтение отменено.");
        health!.VerifyHandle(h);

            sector=BitConverter.ToInt32(geometry,20);
            if(sector is not (512 or 1024 or 2048 or 4096))throw new Stop("Неподдерживаемый размер сектора.");
            ptr=NativeMemory.AlignedAlloc(MiB,4096);
            if(ptr==null)throw new OutOfMemoryException();
            return sector;
        }
        public double Block(long offset,int count){
            if(bridge!=null)return bridge.Ask<double>(7,offset,count);
            if(h==null||ptr==null||count is <=0 or >MiB||offset<0||offset%sector!=0||count%sector!=0||
               (ulong)offset>card!.TotalSize-(uint)count)throw new IOException();
            if(fresh==0||Stopwatch.GetElapsedTime(fresh).TotalSeconds>3)
                throw new Stop("Нет свежей температуры SMART для чтения диска.",protection:true);
            long start=Stopwatch.GetTimestamp();
            bool ok=SetFilePointerEx(h,offset,out long pos,0);
            int n=0;
            if(ok&&pos==offset)ok=ReadFile(h,(nint)ptr,count,out n,0);
            if(!ok||pos!=offset||n!=count){
                string code=!ok?$"Windows · {Marshal.GetLastPInvokeError()}":"Неполный блок";
                throw new Stop($"Ошибка чтения с позиции {offset} байт. {code}. Проверьте копию данных и подключение.");
            }
            return Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }
        public bool Verify(){
            if(bridge!=null)return bridge.Ask<bool>(8);
            if(h==null)throw new IOException();
            health!.VerifyHandle(h);
            return true;
        }
        public void Dispose(){
            if(ptr!=null){
                CryptographicOperations.ZeroMemory(new Span<byte>(ptr,MiB));
                NativeMemory.AlignedFree(ptr);ptr=null;
            }
            h?.Dispose();health?.Dispose();bridge?.Dispose();
        }
    }
}
