using System.Runtime.InteropServices;
namespace ByteBridge;

internal readonly record struct SystemMemory(long TotalMiB,long AvailableMiB,long CommitMiB) {
    [StructLayout(LayoutKind.Sequential)] struct Status {
        public uint Length,Load;
        public ulong TotalPhysical,AvailablePhysical,TotalPageFile,AvailablePageFile,TotalVirtual,AvailableVirtual,Extended;
    }
    [DllImport("kernel32.dll",SetLastError=true)]
    [return:MarshalAs(UnmanagedType.Bool)]
    static extern bool GlobalMemoryStatusEx(ref Status status);
    public static SystemMemory Read() {
        var status=new Status{Length=(uint)Marshal.SizeOf<Status>()};
        return GlobalMemoryStatusEx(ref status)?new((long)(status.TotalPhysical>>20),(long)(status.AvailablePhysical>>20),(long)(status.AvailablePageFile>>20)):default;
    }
}
