using System.Collections.Concurrent;

namespace ByteBridge;

// Single producer (sensor thread), one independent writer to the supervisor.
// Only immutable samples and owned snapshots leave the monitor. Never drop
// a safety reading or let a batch of PNG writes create an unbounded queue.
public sealed class GpuLiveFeed : IDisposable {
    readonly BlockingCollection<(Sample sample,Dictionary<string,double> counters,long passes)> pending=new(8);
    readonly Task writer;
    readonly Report report;
    public GpuLiveFeed(Report source,Action<Sample,Dictionary<string,double>,long> send){
        report=source;
        writer=Task.Factory.StartNew(()=>{
            foreach(var item in pending.GetConsumingEnumerable())
                send(item.sample,item.counters,item.passes);
        },CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default);
    }
    public void Publish(Sample sample){
        // A stalled supervisor still cannot renew a permit. Backpressure
        // applies once the small queue fills, with normal expiry in the pump.
        if(writer.IsCompleted)writer.GetAwaiter().GetResult();
        long at=System.Diagnostics.Stopwatch.GetTimestamp();
        var item=(sample,new Dictionary<string,double>(report.Results),report.Passes);
        while(!pending.TryAdd(item,25))if(writer.IsCompleted)writer.GetAwaiter().GetResult();
        var ms=System.Diagnostics.Stopwatch.GetElapsedTime(at).TotalMilliseconds;
        report.Results["dxMaxUiEnqueueMs"]=Math.Max(report.Results.GetValueOrDefault("dxMaxUiEnqueueMs"),Math.Round(ms,3));
    }
    public void Dispose(){
        pending.CompleteAdding();
        try{writer.GetAwaiter().GetResult();}
        finally{pending.Dispose();}
    }
}
