using System.Diagnostics;

namespace ByteBridge;

// Sample every selected operation on the first allocated page. Measurements
// include the parallel join. No sampled bytes count as checked memory.
internal sealed class RamEstimate(Plan plan) {
    const int Samples=5;
    readonly double[] times=new double[Samples];
    int step;
    double perMiB;
    internal double MicrosecondsPerMiB=>Math.Round(perMiB*1e6,1);
    internal bool Sample(RamTeam team,uint[] page){
        int op=step/Samples;
        int regular=plan.RamPattern==0?24:4;
        uint pass=(uint)(plan.RamPattern+op/4*2+(op%4==2?1:0));
        var mode=op>=regular?(RamOp)((int)RamOp.Scatter+op-regular):(RamOp)(op%4);
        long stamp=Stopwatch.GetTimestamp();
        team.Work(page,(step%Samples)*(long)RamSweep.WordsPerMiB,pass,mode);
        times[step%Samples]=Stopwatch.GetElapsedTime(stamp).TotalSeconds;
        if(++step%Samples==0){
            Array.Sort(times);
            perMiB+=Math.Max(.0001,times[Samples/2]);
        }
        return step==(regular+3)*Samples;
    }
    // Approximate available work under the same progressive ramp as Guard.
    // Leave margin for sampling, scheduler ticks, later pressure and cooling.
    static double Work(double sec)=>.18*Math.Clamp(sec,0,10)+.36*Math.Clamp(sec-10,0,15)+
        .55*Math.Clamp(sec-25,0,20)+.78*Math.Max(0,sec-45);
    internal static int Fit(int max,double start,double deadline,int hold,double cost) {
        double possible=Math.Max(0,Work(deadline-hold)-Work(start))*.8/cost;
        int size=(int)Math.Min(possible,max);
        return Math.Max(RamBudget.MinMiB,size/RamBudget.PageMiB*RamBudget.PageMiB);
    }
    internal int Fit(int max,double start,int hold)=>Fit(max,start,plan.Seconds,hold,perMiB);
    internal double Remaining(int size,double start,int hold,double fraction) {
        double target=Work(start)+size*perMiB*Math.Clamp(fraction,0,1)/.8;
        double low=start,high=45+target/.78+start;
        for(int i=0;i<24;i++){
            double mid=(low+high)/2;
            if(Work(mid)<target)low=mid;
            else high=mid;
        }
        return Math.Ceiling(high-start+hold);
    }
}
