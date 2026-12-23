using ByteBridge;

// Synthetic input only. These checks cover permission to keep queuing
// work, and independently the evidence required from a real GPU sensor.
static class SaturationTests {
    public static void Run(){
        int checks=0;
        void Check(bool ok,string label){
            if(!ok)throw new Exception("Flow 99: "+label);
            checks++;
        }
        void Protected(Action action,string label){
            try{action();}catch(Stop e) when(e.Protection&&!e.Fault){checks++;return;}
            throw new Exception("Missing protection: "+label);
        }
        var local=new Plan("gpu",1200){Level=1,GpuMode=2,RenderWidth=1920,Flow99=true};
        Check(local.Valid()&&!(local with{Level=2,Seconds=2700}).Valid(),"isolated Basic only");
        var raw=new Sample(1,"render",79){CoreSources=new(78,79,null)};
        Check(Wire.Json(raw).Contains("coreSources")&&!Wire.Json(raw with{CoreSources=null}).Contains("coreSources"),"raw temperature channels isolated");
        foreach(var fault in new[]{"ok","rising","timeout","repeat","lost","limit"}){
            var rr=new Report(local);
            var pair=new GpuCoreReadings(rr);
            var guard=new GpuThermals(rr,GpuPlatform.Mobile,localSaturation:true){CoreReadings=pair};
            Sample? prev=null;
            double time=0;
            void Poll(double c,bool loss=false){
                var sample=new Sample(time+=.25,"render",c,Mhz:888,Load:39);
                pair.Observe(c,loss?null:c,null);
                guard.Check(sample);
                guard.ObserveRest(sample,prev);
                if(prev!=null)guard.CheckRise(prev,sample);
                prev=sample;
            }
            foreach(int c in new[]{65,66,66,68,67,79})Poll(c);
            Check(guard.VerifyingRise&&guard.Resting,"67 to 79 suspends submission");
            if(fault=="ok"){
                for(int i=0;i<6;i++)Poll(67);
                Check(guard.Resting,"one cold sample cannot resume");
                for(int i=0;i<4;i++)Poll(67);
                Check(!guard.Resting&&!guard.VerifyingRise,"confirmed cooldown");
            }else Protected(()=>{
                switch(fault){
                    case "rising":Poll(83);break;
                    case "timeout":for(int i=0;i<65;i++)Poll(78);break;
                    case "repeat":Poll(66);Poll(79);break;
                    case "lost":Poll(67,true);break;
                    case "limit":Poll(100);break;
                }
            },fault);
        }
        {
            var rr=new Report(local);
            var pair=new GpuCoreReadings(rr);
            var guard=new GpuThermals(rr,GpuPlatform.Mobile,localSaturation:true){CoreReadings=pair};
            var ctrl=new ContinuousGovernor(2,true);
            for(int i=0;i<80;i++){
                double c=i%2==0?67:76;
                var sample=new Sample(i*.75,"render",c,Mhz:888,Load:40);
                pair.Observe(c,c,null);
                guard.ObserveRest(sample);
                ctrl.Observe(sample,guard,false);
                if(i>50)Check(ctrl.Duty==1&&!ctrl.RiseCut,"bounded oscillations allow recovery");
            }
            ctrl.Observe(new Sample(60,"render",85,Mhz:888,Load:40),guard,false);
            Check(ctrl.RiseCut&&ctrl.Duty<1,"new peak limited");
        }
        Check(GpuThermals.EmergencyC==100,"absolute supervisor ceiling");
        GpuThermals.CheckSupervisor(99.999);
        foreach(double c in new[]{100,100.1,120,double.NaN,double.NegativeInfinity,double.PositiveInfinity})
            Protected(()=>GpuThermals.CheckSupervisor(c),"supervisor temperature");

        foreach(int mode in new[]{2,3}){
            var plan=new Plan("gpu",1200){Level=1,GpuMode=mode,RenderWidth=1920};
            var report=new Report(plan);
            var limits=new GpuThermals(report,GpuPlatform.Mobile);
            var values=report.Results;
            values["dxFlow99"]=1;
            values["dxWarmupSec"]=30;
            Sample Reading(double t,double load=99,double c=59)=>new(t,t<390?"gpuWarmup":"render",
                Temp:c,Hotspot:mode==3?65:null,MemoryC:mode==3?62:null,Mhz:738,Load:load);
            Check(RenderControl.Automatic([Reading(360)],limits)==mode,"auto selects the available sensors");
            var governor=new ContinuousGovernor(mode,true);
            var normal=new ContinuousGovernor(mode);
            // 30 seconds to ramp up. A warm-up trace never earns time
            // toward the 600-second result, even if it is already busy.
            for(int i=0;i<40;i++){
                var sample=Reading(360+.75*i);
                report.Samples.Add(sample);
                double previous=governor.Duty;
                governor.Observe(sample,limits,false);
                normal.Observe(sample,limits,false);
                Check(governor.Duty<=previous+.030001,"bounded ramp");
                if(i==0)Check(governor.Duty==.18&&!governor.Ready,"cold start");
                if(governor.Duty<1)Check(!governor.Ready,"no early exit on a peak");
            }
            Check(governor.Duty==1&&governor.Ready,"calibration at 59 C");
            if(mode==2)Check(normal.Duty<.90,"no change to ordinary standard sessions");
            Check(!GpuLoadEvidence.ProfileReached(report)&&!values.ContainsKey("dx99Sec"),"no warm-up credit");
            var budget=new RenderBudget();
            for(int i=0;i<=800;i++){
                var sample=Reading(390+i*.75,99+(i%2));
                report.Samples.Add(sample);
                governor.Observe(sample,limits,false);
                budget.Advance(sample.Sec,i!=0,governor.Duty);
                Check(governor.Duty==1&&governor.Overlap&&governor.Extra&&!governor.Cooling&&
                    budget.CanSubmit(1,governor.Overlap)&&!budget.CanSubmit(2,true),
                    "continuous bounded queue without a pulse timeout");
            }
            Check(GpuLoadEvidence.ProfileReached(report)&&values["dx99Sec"]==600&&
                values["dx99LongestSec"]==600&&values["dxTargetSec"]==600&&
                values["dxObservedSec"]==600&&!values.ContainsKey("dx70Sec"),"full measured window");
            values.Remove("dxWarmupSec");
            Check(!GpuLoadEvidence.ProfileReached(report)&&!values.ContainsKey("dx99LongestSec"),
                "missing calibration time cannot fall back to unbounded legacy timing");
            foreach(double bad in new[]{-1,12.345,60.01,double.NaN}){
                values["dxWarmupSec"]=bad;
                Check(!GpuLoadEvidence.ProfileReached(report)&&!values.ContainsKey("dx99Sec"),
                    "invalid calibration time cannot retain evidence");
            }
            values["dxWarmupSec"]=30;
            var weak=new Report(plan with{GpuMode=1});
            weak.Results["dxWarmupSec"]=30;
            weak.Results["dxFlow99"]=1;
            weak.Samples.AddRange(report.Samples);
            Check(!GpuLoadEvidence.ProfileReached(weak),"gentle mode cannot certify Flow 99");
            values["dxPulseCount"]=0;
            Check(GpuLoadEvidence.ProfileReached(report)&&!values.ContainsKey("dx70Sec"),
                "never mislabel 99 percent as the legacy adaptive counter");
            values.Remove("dxPulseCount");
            report.Finish("diagnostic","local");
            Check(report.State=="diagnostic"&&!GpuLoadEvidence.Sustained(report),"diagnostics cannot certify a sale");

            var middle=report.Samples[440];
            foreach(var bad in new[]{middle with{Load=98.99},middle with{Phase="idle"},middle with{Load=null},middle with{GpuCooling=true}}){
                report.Samples[440]=bad;
                Check(!GpuLoadEvidence.ProfileReached(report)&&values["dx99LongestSec"]==299.25&&
                    values["dx99Sec"]==598.5,"one dip, restart or missing observation breaks continuity");
            }
            report.Samples[440]=middle;
            report.Samples.RemoveAt(report.Samples.Count-1);
            Check(!GpuLoadEvidence.ProfileReached(report)&&values["dx99LongestSec"]==599.25,"partial run");
            report.Samples.Add(Reading(990));
            for(int i=40;i<report.Samples.Count;i++)report.Samples[i]=report.Samples[i] with {Load=95};
            values["dxDutyAvg"]=1;
            Check(!GpuLoadEvidence.ProfileReached(report)&&values["dx99Sec"]==0&&values["dxHighSec"]==600,
                "full requested duty does not prove 99 percent");
            values.Remove("dxFlow99");
            Check(GpuLoadEvidence.ProfileReached(report)&&values["dxProfileSec"]==600,
                "ordinary completed profiles keep their original criteria");

            governor.Observe(Reading(991) with{Mhz=550},limits,false);
            Check(governor.ClockDrop&&!governor.Holding&&governor.Duty==1&&governor.Overlap,
                "clock collapse at high measured load is diagnostic");
            governor.Observe(Reading(992),limits,false);
            Check(!governor.ClockDrop&&!governor.Holding,"clock recovery without a software hold");
            for(int t=993;t<=1020;t++)governor.Observe(Reading(t),limits,false);
            Check(governor.Duty==1&&governor.Overlap,"recovery after a stable interval");
            governor.Observe(Reading(1021),limits,true);
            Check(!governor.ClockDrop&&governor.Duty<=.35&&!governor.Overlap,"independent driver veto");
            governor.Observe(Reading(1024),limits,false);
            Check(governor.Gap&&governor.Duty<=.18&&!governor.Overlap&&!governor.Ready,"gap re-arms conservative start");

            var hot=new ContinuousGovernor(mode,true);
            for(int t=390;t<450;t++)hot.Observe(Reading(t,c:limits.Core-7),limits,false);
            Check(hot.Cooling&&hot.Duty<=.30&&!hot.Overlap&&!hot.Ready,"persistent heat overrules full demand");
            var safe=Reading(450);
            foreach(var invalid in new[]{safe with{Temp=limits.Core},safe with{Hotspot=limits.Hotspot},
                      safe with{MemoryC=limits.Memory},safe with{Temp=null}}){
                Protected(()=>hot.Observe(invalid,limits,false),"unsafe reading");
            }
            foreach(var missing in new[]{safe with{Load=null},safe with{Load=double.NaN},
                      safe with{Mhz=null},safe with{Mhz=0},safe with{Mhz=double.NaN}}){
                var test=new ContinuousGovernor(mode,true);
                test.Observe(safe,limits,false);
                test.Observe(missing with{Sec=451},limits,false);
                Check(!test.ClockDrop&&test.Duty>0,"invalid performance telemetry never stops work or simulates a clock drop");
            }
            if(mode==3)Protected(()=>hot.Observe(safe with{MemoryC=null},limits,false),"required VRAM sensor loss");
            var stricter=new GpuThermals(new Report(plan),GpuPlatform.Mobile,warning:80);
            Check(stricter.Core<limits.Core&&limits.Core<GpuThermals.EmergencyC,"device-specific limit first");
            Protected(()=>hot.Observe(safe with{Temp=stricter.Core},stricter,false),"earlier driver limit");
        }
        var telemetry=new Report(new Plan("gpu",1200));
        var sensors=new GpuCoreReadings(telemetry);
        for(int i=0;i<100;i++)sensors.Observe(60,null,null);
        sensors.Observe(60,null,70);
        sensors.Observe(60,71,70);
        sensors.Observe(60,60,null);
        Protected(()=>sensors.Observe(null,null,null),"no core reading");
        sensors.Observe(60,76,null);
        Check(sensors.Spread==16&&!sensors.Consistent,"conflicting channels retained");
        sensors.Observe(60,60,null);
        sensors.Observe(60,70,null);
        sensors.Observe(60,72,null);
        sensors.Observe(60,71,null);
        Check(telemetry.Results["gpuSensorDisagreement"]>=4&&telemetry.Results["gpuCoreSpreadC"]==16,"sustained disagreement recorded");
        foreach(var platform in new[]{GpuPlatform.Mobile,GpuPlatform.Desktop,GpuPlatform.Unknown}){
            var plan=new Plan("gpu",1200){Level=1,GpuMode=2,RenderWidth=1920};
            var report=new Report(plan);
            var lab=new GpuThermals(report,platform,localSaturation:true);
            var known=new GpuThermals(new Report(plan),platform,nvCore:90,localSaturation:true);
            var basic=new GpuThermals(new Report(plan),platform);
            Check(lab.Core==100&&lab.RestC is 75 or 78&&known.Core<=83,"earlier board limits and independent ceiling");
            Check(basic.Core==(platform==GpuPlatform.Desktop?76:73)&&basic.RestC==null,"no change to production");
            Sample SampleAt(double t,double c)=>new(t,"render",c,Mhz:738,Load:100);
            var ctl=new ContinuousGovernor(2,true);
            for(int i=0;i<60;i++)ctl.Observe(SampleAt(i,67),lab,false);
            Check(ctl.Duty==1&&ctl.Overlap,"stable temperature above old 55 C threshold");
            var warm=SampleAt(60,73);
            lab.Check(warm);
            ctl.Observe(warm,lab,false);
            Check(ctl.Duty<1&&!ctl.Overlap,"reduce, do not abort at 73 C");
            Protected(()=>lab.Check(SampleAt(61,100)),"absolute trip");
            Protected(()=>known.Check(SampleAt(61,known.Core)),"known board trips first");
            Protected(()=>lab.Check(SampleAt(61,80),true),"hot preflight");
            Protected(()=>lab.CheckRise(SampleAt(0,60),SampleAt(1,74)),"rapid temperature rise");
            double rest=lab.RestC!.Value;
            lab.ObserveRest(SampleAt(61,rest));
            Check(lab.Resting,"enter cooling");
            lab.ObserveRest(SampleAt(62,rest-3));
            Check(lab.Resting,"hysteresis");
            lab.ObserveRest(SampleAt(65,rest-6));
            Check(!lab.Resting,"cool board recovers");
            lab.ObserveRest(SampleAt(66,rest));
            Protected(()=>lab.ObserveRest(SampleAt(68,rest+4)),"heating during rest");
            Protected(()=>lab.ObserveRest(SampleAt(96,rest)),"no cooling");
            var trip=new Report(plan);
            var test=new GpuThermals(trip,platform,localSaturation:true);
            trip.Results["dxFlow99"]=1;
            var received=new List<Sample>();
            int reads=0;
            Protected(()=>new Engine(trip,received.Add,()=>{},test).Run(
              ()=>SampleAt(0,++reads==1?50:100),test.Core,_=>"render",_=>throw new Exception("work after stop"),continuous:true),
              "trip during render");
            Check(received[^1].GpuCooling&&received[^1].Temp==100&&trip.Samples[^1]==received[^1],
              "last reading reaches both JSON and supervisor");
        }
        Plateau(Check,Protected);
        Console.WriteLine($"{checks} synthetic Flow 99 scheduling, telemetry and protection checks passed");
    }

    static void Plateau(Action<bool,string> check,Action<Action,string> protect){
        var plan=new Plan("gpu",1200){Level=1,GpuMode=2,RenderWidth=1920};
        var r=new Report(plan);
        r.Results["dxFlow99"]=1;
        r.Results["dxWarmupSec"]=60;
        var channels=new GpuCoreReadings(r);
        var limits=new GpuThermals(r,GpuPlatform.Mobile,localSaturation:true){CoreReadings=channels};
        var ctl=new ContinuousGovernor(2,true);
        Sample At(double t,double c,string phase="render")=>new(t,phase,c,Load:99,Mhz:738);
        // Input model only. The reported utilization is synthetic. A 32 C
        // rise in 30 s must not be interpreted as a single abrupt spike.
        bool predicted=false;
        for(int i=0;i<=880;i++){
            double t=.75*i,core=Math.Round(Math.Min(87,55+t*32/30));
            var sample=At(360+t,core,t<60?"gpuWarmup":"render");
            channels.Observe(core,core,null);
            limits.Check(sample);
            limits.ObserveRest(sample);
            ctl.Observe(sample,limits,limits.Resting);
            predicted|=ctl.PredictedHeat;
            check(!limits.Resting,"expected heating is not a rest");
            if(t>=60)check(ctl.Duty==1&&ctl.Overlap&&ctl.Ready&&!ctl.Cooling,"stable plateau permits continuous work");
            r.Samples.Add(sample);
        }
        check(predicted,"four-second forecast during rise");
        protect(()=>limits.CheckRise(At(0,60),At(1,84)),"sudden jumps still stop in the tracked profile");
        check(limits.Tracked&&limits.RestC==90&&GpuLoadEvidence.ProfileReached(r)&&r.Results["dx99LongestSec"]==600,
              "600 seconds of continuous synthetic evidence");
        limits.ObserveRest(At(1021,90));
        check(limits.Resting,"hold before absolute ceiling");
        limits.ObserveRest(At(1022,84));
        check(!limits.Resting,"resume after cooling");
        limits.ObserveRest(At(1023,84,"warmVram"));
        check(!limits.Tracked&&limits.Resting&&limits.RestC==75,"3D envelope never used for VRAM");
        limits.ObserveRest(At(1024,84));
        check(limits.Resting&&limits.RestC==75,"never relax a hold");
        limits.ObserveRest(At(1025,69));
        channels.Observe(70,80,null);
        limits.ObserveRest(At(1026,80));
        check(!limits.Tracked&&limits.Resting,"disagreement vetoes full work on same poll");
        var limited=new GpuThermals(new Report(plan),GpuPlatform.Mobile,nvCore:90,localSaturation:true){CoreReadings=channels};
        limited.ObserveRest(At(0,65));
        for(int i=0;i<10;i++)channels.Observe(65,65,null);
        check(!channels.Consistent,"identical frozen readings do not establish temperature tracking");
        channels.Observe(65,66,null);
        check(!channels.Consistent,"a single moving path is insufficient");
        channels.Observe(66,66,null);
        check(channels.Consistent,"both channels moving");
        channels.Observe(65,70,null);
        check(!channels.Consistent,"disagreement invalidates tracking immediately");
        for(int i=0;i<3;i++)channels.Observe(65+i,65+i,null);
        limited.ObserveRest(At(1,67));
        check(limited.Tracked&&limited.Core==80&&limited.RestC==74,"driver ceiling has priority");
        protect(()=>limited.Check(At(1,81)),"earlier board-specific limit even during plateau");
    }
}
