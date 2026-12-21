using System.Diagnostics;

namespace ByteBridge;

// Outside both the signed profile clock and the GL extension. No workload
// callback here. Continue checking live sensors and AC power while at rest.
public static class GpuRest {
    public const int Seconds=60;
    public static void Run(Report report,double start,GpuThermals limits,Func<Sample> read,
                           Action checkPower,Action<Sample> publish){
        var timer=Stopwatch.StartNew();
        Run(report,start,limits,read,checkPower,publish,()=>timer.Elapsed.TotalSeconds,Thread.Sleep);
    }

    internal static void Run(Report report,double start,GpuThermals limits,Func<Sample> read,
            Action checkPower,Action<Sample> publish,Func<double> clock,Action<int> sleep){
        if(!limits.MonitoredCycle||report.GpuRestSamples!=null||!DualEvidence.Eligible(report))
            throw new InvalidOperationException("Expected one break before DX11");
        var rows=report.GpuRestSamples=[];
        var watch=new GpuSensorWindow();
        double next=0;
        while(true){
            checkPower();
            double at=clock();
            var point=read() with{Sec=Math.Round(start+Math.Min(at,Seconds),3),Phase="gpuRest",Rate=null};
            limits.Check(point);
            watch.Validate(at,clock(),double.MaxValue);
            if(at>=Seconds&&!watch.Stale)break;
            if(at>=next&&at<Seconds-.05){
                rows.Add(point);
                report.Results["gpuRestSec"]=Math.Round(at,3);
                publish(point);
                next=at+.75;
            }
            double left=Seconds-clock();
            if(left>0)sleep(Math.Clamp((int)Math.Ceiling(left*1000),1,125));
        }
        report.Results["gpuRestSec"]=Seconds;
        report.Field("Пауза перед DirectX 11","60 с без нагрузки · вне зачёта");
    }
}
