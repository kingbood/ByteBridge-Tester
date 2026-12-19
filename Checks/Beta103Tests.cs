using ByteBridge;
static class Beta103Tests {
    public static void Run(){
        foreach(var fault in new[]{"ok","near","lost","repeat","stale","hot","driver","flags","unstable","mismatch","inactive","clock","hotspot","gap","rise","missing","invalid","unavailable"}){
            var r=new Report(new Plan("gpu",600){Level=1,Flow99=true,RenderWidth=1920,GpuMode=2});
            var pair=new GpuCoreReadings(r);
            var limits=new GpuThermals(r,GpuPlatform.Mobile,localSaturation:true){CoreReadings=pair};
            var ctl=new FlightGovernor(2);
            Sample? previous=null;
            double time=0;
            void Poll(int c,double? other,double dt=.25,bool driver=false,double? mhz=936,double? load=99,double hot=50){
                var s=new Sample(time+=dt,"render",c,hot,Mhz:mhz,Load:load);
                pair.Observe(c,other,null);
                limits.Check(s);
                limits.ObserveRest(s,previous);
                if(previous!=null)limits.CheckRise(previous,s);
                s=s with {GpuCooling=limits.Resting};
                ctl.Observe(s,limits,driver||limits.Resting,driver);
                if(limits.Resting&&(ctl.Overlap||ctl.Duty!=0))throw new Exception("Work during recheck");
                if(ctl.Duty>GpuThermals.DutyCeiling(limits.Margin(s),true))throw new Exception("Reserve");
                previous=s;
            }
            Poll(64,64);Poll(65,65);Poll(66,66);
            for(int i=0;i<60;i++)Poll(67,67);
            if(!ctl.Ready||ctl.Duty!=1)throw new Exception("Ramp");
            bool fails=fault is "near" or "lost" or "repeat" or "stale" or "hot" or "unstable" or "mismatch" or "hotspot" or "missing" or "invalid" or "unavailable";
            try{
                if(fault=="near")Poll(84,84);
                if(fault=="missing")Poll(67,67,mhz:null);
                if(fault=="invalid")Poll(67,67,load:double.NaN);
                if(fault=="unavailable")Poll(67,67,load:null);
                if(fault=="hotspot")Poll(67,67,hot:86);
                Poll(83,fault=="mismatch"?80:83,.77);
                if(!limits.VerifyingRise||!limits.Resting)throw new Exception("67 to 83");
                switch(fault){
                    case "lost":Poll(67,null);break;
                    case "repeat":Poll(67,67);Poll(83,83);break;
                    case "stale":Poll(67,67,1.51);break;
                    case "hot":Poll(100,100);break;
                    case "unstable":for(int i=0;i<62;i++)Poll(79,79);break;
                }
                if(fails)throw new Exception("Protection missing "+fault);
                for(int i=0;i<18;i++){
                    Poll(67,67,driver:fault=="driver"||fault=="flags"&&i==5);
                    if(i<7&&!limits.Resting)throw new Exception("Early recovery");
                }
                if(limits.Resting||(ctl.Duty==1)==(fault is "driver" or "flags"))throw new Exception("Recovery "+fault);
                switch(fault){
                    case "ok":
                        for(int i=0;i<2400;i++){
                            Poll(67,67);
                            if(ctl.Duty!=1||!ctl.Overlap)throw new Exception("Artificial idle");
                        }
                        break;
                    case "clock":Poll(67,67,mhz:500);if(!ctl.ClockDrop||ctl.Overlap)throw new Exception("Clock veto");break;
                    case "gap":Poll(67,67,2);if(!ctl.Gap||ctl.Overlap)throw new Exception("Stale");break;
                    case "rise":Poll(76,76);if(!ctl.RiseCut||ctl.Duty>.30)throw new Exception("Heat");break;
                    case "inactive":for(int i=0;i<24;i++)Poll(67,67,load:35);if(ctl.Ready)throw new Exception("False credit");break;
                }
            }catch(Stop e)when(e.Protection&&fails){}
        }
        Console.WriteLine("Flight controller, plateau and safety passed");
    }
}
