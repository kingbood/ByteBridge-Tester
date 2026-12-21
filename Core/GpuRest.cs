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
        // The signed profile defines the rest window. Keep actual poll times,
        // even if the previous stage handed off a little later than planned.
        double origin=report.Plan.Seconds*.3,next=0;
        Sample? pending=null;
        bool gap=false;
        void Incomplete(){
            report.Results["gpuIncompleteStages"]=1;
            report.Miss("Недостаточно свежих замеров перед DirectX 11 за минуту отдыха.");
        }
        void Save(Sample row){
            double previous=rows.Count==0?origin-.005:rows[^1].Sec;
            // Publication coverage uses rounded profile time. A gap at its
            // boundary must not abort a recovered, still-monitored GPU test.
            if(rows.Count>=85||row.Sec<=previous||row.Sec-previous>2||row.Sec>origin+62)Incomplete();
            if(rows.Count>=85||row.Sec<=previous)return;
            report.ObserveGpuSignals(row,rows.LastOrDefault());
            rows.Add(row);
            report.Results["gpuRestSec"]=Math.Min(Seconds,Math.Round(row.Sec-start,3));
            publish(row);
        }
        while(true){
            checkPower();
            double at=clock();
            var reading=read();
            at+=reading.GpuRetryOffset;
            var point=reading with{Sec=Math.Round(start+at,3),Phase="gpuRest",Rate=null};
            limits.Check(point);
            watch.Validate(at,clock(),double.MaxValue);
            gap|=point.GpuTelemetryGap||watch.Stale||watch.WaitSeconds>0;
            if(watch.Stale)continue; // Check limits even on late replies, then retry immediately.
            if(gap)point=point with{GpuTelemetryGap=true};
            // End with a fresh poll. If it recovered from a delay keep its
            // true timestamp instead of backdating it to exactly 60 seconds.
            bool done=at>=Seconds;
            if(done?gap:at>=next){
                // The normal 750 ms cadence can hide a fresh pre-gap poll.
                // Keep it only if needed for the server's 2 s coverage check.
                if(pending!=null&&rows.Count>0&&point.Sec-rows[^1].Sec>2)Save(pending);
                Save(point);
                pending=null;
                gap=false;
                next=at+.75;
            }else pending=point;
            if(done)break;
            double left=Seconds-clock();
            if(left>0)sleep(Math.Clamp((int)Math.Ceiling(left*1000),1,125));
        }
        if(rows.Count<30||rows[^1].Sec<origin+58)Incomplete();
        report.Results["gpuRestSec"]=Seconds;
        report.Field("Пауза перед DirectX 11","60 с без нагрузки · вне зачёта");
    }
}
