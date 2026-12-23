using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace ByteBridge;

internal static class SensorAccess {
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true,ExactSpelling=true)]
    static extern SafeFileHandle CreateFileW(string path,uint access,uint share,IntPtr security,uint creation,uint flags,IntPtr template);

    internal static bool Elevated(){
        if(!OperatingSystem.IsWindows())return false;
        using var id=WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
    }
    internal static string Classify(bool? installed,int error,bool elevated)=>error switch {
        0=>"open",
        5 or 1314=>elevated?"restricted":"denied",
        2 or 3 or 55 or 1167=>installed switch{true=>"inactive",false=>"missing",_=>"unknown"},
        32 or 33=>"occupied",
        _=>"unknown"
    };
    internal static string Check(bool? installed){
#if BYTEBRIDGE_HARDWARE_SERVICE
        // The standalone PawnChecks project probes the driver directly, without the service.
        if(HardwareBridge.Active)return "open";
#endif
        try{
            // Match LibreHardwareMonitor 0.9.6 LoadModuleFromResource access and sharing.
            // Only open and close the handle. No IOCTL, module loading or register writes.
            using var handle=CreateFileW(@"\\?\GLOBALROOT\Device\PawnIO",(uint)FileAccess.ReadWrite,
                (uint)FileShare.ReadWrite,IntPtr.Zero,3,0x80,IntPtr.Zero);
            int error=handle.IsInvalid?Marshal.GetLastWin32Error():0;
            return Classify(installed,error,Elevated());
        }catch{return "unknown";}
    }
}
