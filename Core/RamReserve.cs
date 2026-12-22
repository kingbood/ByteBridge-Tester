using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;

namespace ByteBridge;

// RAM-only growth policy. Keep commit headroom independent of available
// physical RAM. No changes to the common start/stop or GPU thresholds.
internal sealed class RamReserve : IDisposable {
    internal const int Stable=320, Fallback=384, Pressure=6;
    readonly SafeWaitHandle? notification;
    readonly Func<bool?> read;
    long low=long.MaxValue,high;
    internal int Current {get;private set;}=Stable;
    internal bool Low {get;private set;}
    internal bool Unknown {get;private set;}
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern SafeWaitHandle CreateMemoryResourceNotification(int type);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool QueryMemoryResourceNotification(SafeWaitHandle handle,out int state);

    internal RamReserve(Func<bool?>? probe=null){
        if(probe!=null){read=probe;return;}
        if(OperatingSystem.IsWindows())notification=CreateMemoryResourceNotification(0);
        read=()=>notification is {IsInvalid:false}&&QueryMemoryResourceNotification(notification,out int state)
            ?state!=0:null;
    }
    internal void Sample(long physical,int writtenMiB=0){
        // Subtract the effect of our own writes on the available counter.
        // Never allow reclamation by Windows to increase the initial target.
        long adjusted=physical+writtenMiB;
        low=Math.Min(low,adjusted);
        high=Math.Max(high,adjusted);
        bool? signal=read();
        Low|=signal==true;
        Unknown|=signal==null;
        int fluctuation=(int)Math.Min(64,high-low);
        Current=Unknown||Low?Fallback:Stable+fluctuation/16*16;
    }
    internal static bool Valid(double n)=>n is >=Stable and <=Fallback && n%16==0;
    public void Dispose()=>notification?.Dispose();
}
