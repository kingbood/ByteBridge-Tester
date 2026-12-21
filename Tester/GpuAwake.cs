using System.Runtime.InteropServices;

namespace ByteBridge;

// Execution state belongs to the calling OS thread. Worker.MainLoop is
// synchronous and owns the request across both APIs, including the handoff.
// Windows discards the state on thread exit, including a killed worker.
internal sealed class GpuAwake : IDisposable {
    const uint Continuous=0x80000000, SystemRequired=1, DisplayRequired=2;
    [DllImport("kernel32.dll",ExactSpelling=true)]
    internal static extern uint SetThreadExecutionState(uint flags);

    readonly Func<uint,uint> set;
    uint previous;
    internal GpuAwake(Func<uint,uint>? executionState=null){
        set=executionState??SetThreadExecutionState;
        previous=set(Continuous|SystemRequired|DisplayRequired);
    }
    internal bool Accepted=>previous!=0;
    internal void Record(Report report){
        report.Results["windowsAwakeRequestAccepted"]=Accepted?1:0;
        report.Field("Запрос к Windows на время проверки",Accepted?
            "Windows приняла запрос сохранять экран включённым и не переходить в сон при бездействии.":
            "Windows не приняла запрос. Экран может погаснуть, компьютер может перейти в сон.");
    }
    public void Dispose(){
        if(previous==0)return;
        set(previous|Continuous);
        previous=0;
    }
}
