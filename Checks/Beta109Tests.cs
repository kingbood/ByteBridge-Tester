using ByteBridge;
static class Beta109Tests {
    public static void Run(){
        // Recreate the two releases from rest on a mobile GPU. Deliberately
        // keep the input temperatures independent of the new grants.
        foreach(string variant in new[]{"settles","rises","missing","stays","disagrees","aux","tooHigh","repeat","late","render","unknown","retryMismatch","priorMismatch","above"}){
            var plan=new Plan("gpu",120){Level=1,Flow99=true,RenderWidth=1920,GpuMode=2};
            var report=new Report(plan){Vendor="NVIDIA"};
            var channels=new GpuCoreReadings(report);
            var limits=new GpuThermals(report,GpuPlatform.Mobile,localSaturation:true){CoreReadings=channels};
            limits.BeginSustained();
            var regulator=new SustainedGovernor(2);
            string phase=variant=="render"?"render":"gpuWarmup";
            Sample? last=null;
            void Poll(double time,double? a,double? b,double? retryA=null,double? retryB=null,double? hot=null){
                Sample Raw(double? x,double? y)=>new(time,phase,x==null?y:y==null?x:Math.Max(x.Value,y.Value),
                    Hotspot:hot,Mhz:936,Load:84){CoreSources=new(x,y,null)};
                var s=channels.Resolve(Raw(a,b),limits,()=>Raw(retryA,retryB));
                limits.Check(s);
                limits.ObserveRest(s,last);
                if(last!=null)limits.CheckRise(last,s);
                s=s with{GpuCooling=limits.Resting};
                double previous=regulator.Duty;
                regulator.Observe(s,limits,limits.Resting);
                var duty=regulator.Duty;
                if(limits.Resting&&(duty!=0||regulator.Overlap||regulator.Extra))throw new Exception("Grant during recheck");
                if(previous==0&&duty>.22||previous>0&&duty>previous+.100001)throw new Exception("Exceeded slew limit");
                if(duty<1&&(regulator.Overlap||regulator.Extra))throw new Exception("Overlapping ramp");
                if(previous!=0&&regulator.Cooling&&duty>previous)throw new Exception("Warning increased grant");
                last=s with{Dispatch=new(duty,regulator.Overlap,"test")};
                report.Samples.Add(last);
            }
            void Trip(Action action){
                try{action();}catch(Stop e)when(e.Protection&&!e.Fault){return;}
                throw new Exception("Missing protection "+variant);
            }
            Poll(.002,49,49);Poll(.166,51,50);Poll(.329,56,58);
            if(regulator.Duty>.30)throw new Exception("High grant on startup watch");
            Poll(.492,57,55);Poll(.653,55,57);Poll(.818,51,51);Poll(.982,60,54,53,51);
            Poll(1.187,51,58,58,54);Poll(1.34,53,51);Poll(1.448,51,50);Poll(1.543,51,50);
            if(limits.Resting||regulator.Duty!=.22)throw new Exception("Channel recovery");
            Poll(1.704,60,59);Poll(1.869,61,61);Poll(2.033,60,61);Poll(2.284,65,65);
            Poll(2.45,54,54);Poll(2.703,66,variant=="priorMismatch"?64:66);
            if(!limits.VerifyingRise)throw new Exception("First spike missed");
            Poll(2.795,59,57);Poll(2.887,54,54);Poll(2.983,53,52);Poll(3.076,52,52);Poll(3.168,51,52);
            if(regulator.Duty!=.22||limits.Resting)throw new Exception("Spike recovery");
            if(variant=="retryMismatch"){Trip(()=>Poll(3.42,69,64,65,65));continue;}
            if(variant=="priorMismatch"){Trip(()=>Poll(3.42,68,69));continue;}
            if(variant=="above"){Trip(()=>Poll(3.42,70,70));continue;}
            if(variant=="tooHigh"){Trip(()=>Poll(3.42,71,71));continue;}
            if(variant=="render"){Trip(()=>Poll(3.42,68,69));continue;}
            if(variant=="late"){Trip(()=>Poll(3.75,68,69));continue;}
            if(variant=="unknown"){Trip(()=>Poll(3.42,null,69));continue;}
            Poll(3.42,68,69);
            if(!limits.VerifyingRestart||!limits.Resting||limits.QuickRiseCheck)throw new Exception("Unsafe restart");
            // Everything after 3.42 s is synthetic.
            if(variant=="rises"){Trip(()=>Poll(3.55,70,70));continue;}
            if(variant=="missing"){Trip(()=>Poll(3.55,null,null));continue;}
            if(variant=="stays"){Trip(()=>Poll(4.1,69,69));continue;}
            if(variant=="disagrees"){Trip(()=>Poll(3.55,61,65));continue;}
            if(variant=="aux"){Trip(()=>Poll(3.55,61,61,hot:limits.Hotspot));continue;}
            Poll(3.56,55,55);
            for(int i=1;i<=16;i++)Poll(3.56+.1*i,52,52);
            if(!limits.Resting)throw new Exception("Premature restart");
            Poll(5.3,52,52);
            if(limits.Resting||regulator.Duty!=.22)throw new Exception("New ramp after confirmed cooling");
            if(variant=="repeat"){Trip(()=>Poll(5.5,68,69));continue;}
            for(int i=1;i<=12;i++)Poll(5.3+.2*i,52+i%2,52+i%2);
            if(!regulator.Overlap||!regulator.Extra||regulator.Duty!=1)throw new Exception("No full clearance");
            Poll(7.95,56,56);
            if(regulator.Duty<.90||regulator.Duty>=1||regulator.Overlap)throw new Exception("Deep cut on small rise");
        }
        Console.WriteLine("Beta 1.0.9 warm-up, ramp, off-load recheck and interlocks passed");
    }
}
