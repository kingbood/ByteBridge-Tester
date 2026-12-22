namespace ByteBridge;

// Parallel.For's maximum is a limit, not a count of concurrently observed workers.
internal sealed class CpuConcurrency {
    int active,peak;
    internal readonly struct Lease(CpuConcurrency parent):IDisposable {
        public void Dispose()=>Interlocked.Decrement(ref parent.active);
    }
    internal Lease Enter(){
        int n=Interlocked.Increment(ref active),old;
        while((old=Volatile.Read(ref peak))<n&&Interlocked.CompareExchange(ref peak,n,old)!=old){}
        return new(this);
    }
    internal void Publish(Dictionary<string,double> x)=>x["cpuPeakWorkers"]=Math.Max(x.GetValueOrDefault("cpuPeakWorkers"),peak);
}
