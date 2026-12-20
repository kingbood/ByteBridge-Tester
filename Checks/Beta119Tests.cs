using ByteBridge;

static class Beta119Tests {
    public static void Run(){
        static void Check(bool ok,string label){
            if(!ok)throw new Exception("Beta 1.0.19: "+label);
        }
        static bool Near(double a,double b)=>Math.Abs(a-b)<1e-8;
        static void Protected(Action poll){
            try{poll();}catch(Stop e)when(e.Protection&&!e.Fault){return;}
            throw new Exception("Sensor deadline failed open");
        }
        var w=new GpuSensorWindow();
        // Recreate the 720M poll cadence with a 104.101 ms monitor call.
        w.Validate(11.454,11.49,130);
        Check(Near(w.SubmitUntil,11.654),"200 ms permit");
        w.Validate(11.551,11.655101,130);
        Check(!w.Stale&&Near(w.WaitSeconds,.001101)&&Near(w.RefreshAge,.201101)&&
            Near(w.SubmitUntil,11.751)&&Near(w.StopAt,12.201),"fresh poll after brief delay");
        w.Validate(11.66,11.70,130);
        Check(w.WaitSeconds==0,"no carry over");
        w=new();
        w.Validate(10,10.03,130);
        w.Validate(10+GpuSensorWindow.PollPeriod,10+GpuSensorWindow.PollPeriod+.104101,130);
        Check(!w.Stale&&w.WaitSeconds==0,"normal cadence");
        w=new();
        w.Validate(10,10.03,130);
        w.Validate(10.08,10.32,130);
        Check(w.Stale&&Near(w.WaitSeconds,.12)&&Near(w.SubmitUntil,10.2)&&Near(w.StopAt,10.65),"late poll cannot renew");
        w.Validate(10.33,10.36,130);
        Check(!w.Stale&&Near(w.WaitSeconds,.04)&&Near(w.SubmitUntil,10.53),"wait counted once");
        w=new();
        w.Validate(10,10.03,130);
        w.Validate(10.08,10.32,130);
        w.Validate(10.33,10.54,130);
        Protected(()=>w.Validate(10.55,10.65,130));
        Protected(()=>new GpuSensorWindow().Validate(0,.65,130));
        Protected(()=>new GpuSensorWindow().Validate(2,1,130));
        Protected(()=>new GpuSensorWindow().Validate(double.NaN,1,130));
        w=new();
        w.Validate(9,9.1,9.23);
        w.Validate(9.15,9.25,9.23);
        Check(Near(w.WaitSeconds,.03)&&w.SubmitUntil==9.23&&w.StopAt==9.23,"deadline clipping");
        foreach(var api in new[]{"DirectX 11","OpenGL"}){
            var plan=new Plan("gpu",120){Flow99=true,Level=1,GpuMode=2,RenderWidth=1920,SingleApi=api};
            var r=new Report(plan){GraphicsApi=api};
            var v=r.Results;
            v["dxFlow99"]=1;
            v["dxWarmupSec"]=10;
            v["dx99RequestedSec"]=120;
            for(int i=0;i<=120;i++)r.Samples.Add(new(10+i,"render",61,Load:100));
            Check(GpuLoadEvidence.ProfileReached(r)&&v["dx99Sec"]==120,api+" uninterrupted");
            r.Samples[60]=r.Samples[60] with{GpuTelemetryGap=true};
            Check(!GpuLoadEvidence.ProfileReached(r)&&v["dx95Sec"]==118&&v["dx95LongestSec"]==59&&
                v["dx99Sec"]==118&&v["dx99LongestSec"]==59,api+" no credit across sensor waits");
        }
        Console.WriteLine("Beta 1.0.19 sensor delays, recovery, deadlines and evidence passed");
    }
}
