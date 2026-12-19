namespace ByteBridge;

// Latency is an upper bound on the time a submitted batch took. Never
// convert this or the request budget to GPU utilization. Only fresh cool
// telemetry may allow additional shader work. Each session starts at min.
public sealed class FlowCalibration(int mode) {
    readonly int maximum=mode switch {2=>288,3=>576,_=>96};
    int fast,settle;
    public int Iterations { get; private set; }=96;
    public int Batch { get; private set; }=1;
    public double Milliseconds { get; private set; }
    public void Observe(double latency,bool headroom) {
        if(!(latency>0&&double.IsFinite(latency)))throw new ArgumentOutOfRangeException(nameof(latency));
        Milliseconds=Milliseconds==0?latency*1000:Milliseconds*.875+latency*125;
        if(!headroom||latency>=.04){
            Iterations=96;
            Batch=1;
            fast=0;
            settle=4;
            return;
        }
        if(latency>=.016){
            fast=0;
            settle=4;
            if(Batch>1)Batch=(Batch+1)/2;
            else Iterations=Math.Max(96,Iterations-48);
            return;
        }
        if(settle>0){settle--;return;}
        if(latency>=.006){fast=0;return;}
        if(++fast<5)return;
        // First raise work per draw, then coalesce only very short draws.
        fast=0;
        if(Iterations<maximum)Iterations+=48;
        else if(mode>1)Batch=Math.Min(8,Batch+1);
    }
}
