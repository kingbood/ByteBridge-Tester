using ByteBridge;
static class Beta102Tests {
    public static void Run(){
        var budget=new RenderBudget();
        budget.Advance(0,false,.3);
        budget.Advance(.1,true,.6,true);
        if(budget.CanSubmit(0,true))throw new Exception("Premature full clearance");
        budget.Advance(.11,false,1);
        if(budget.CanSubmit(0,true))throw new Exception("Drain cancelled pacing");
        budget.Advance(.12,false,1,true);
        if(!budget.CanSubmit(1,true)||budget.CanSubmit(2,true))throw new Exception("Queue depth");
        budget.Advance(.13,true,.35,true);
        if(budget.CanSubmit(0,true))throw new Exception("Thermal cut lost");
        foreach(var fault in new[]{"ok","near","lost","repeat","stale","hot","driver","unstable","mismatch","flags"}){
            var report=new Report(new Plan("gpu",600){Level=1,Flow99=true,RenderWidth=1920,GpuMode=2});
            var pair=new GpuCoreReadings(report);
            var limits=new GpuThermals(report,GpuPlatform.Mobile,localSaturation:true){CoreReadings=pair};
            var control=new ContinuousGovernor(2,true);
            Sample? previous=null;
            double time=0;
            void Poll(int c,double? other,double dt=.25,bool driver=false){
                var s=new Sample(time+=dt,"render",c,Mhz:936,Load:83);
                pair.Observe(c,other,null);
                limits.Check(s);
                limits.ObserveRest(s,previous);
                if(previous!=null)limits.CheckRise(previous,s);
                s=s with {GpuCooling=limits.Resting};
                control.Observe(s,limits,driver||limits.Resting,driver);
                if(limits.Resting&&control.Overlap)throw new Exception("Work during recheck");
                previous=s;
            }
            Poll(70,70);Poll(71,71);Poll(72,72);Poll(73,73);Poll(77,77);Poll(77,74);Poll(73,72,.784);
            var safe=fault is "ok" or "driver" or "flags";
            try{
                if(fault=="near")Poll(88,88,.776);
                else Poll(87,fault=="mismatch"?84:87,.776);
                if(!limits.Resting||!limits.VerifyingRise)throw new Exception("Missing recheck");
                switch(fault){
                    case "lost":Poll(73,null);break;
                    case "repeat":Poll(73,73);Poll(87,87);break;
                    case "stale":Poll(73,73,1.51);break;
                    case "hot":Poll(100,100);break;
                    case "unstable":for(int i=0;i<62;i++)Poll(83,83);break;
                }
                if(!safe)throw new Exception("Missed protection "+fault);
                for(int i=0;i<16;i++){
                    Poll(73,73,driver:fault=="driver"||fault=="flags"&&i==5);
                    if(i<7&&!limits.Resting)throw new Exception("Early recovery");
                }
                if(limits.Resting||(control.Duty==1)!=(fault=="ok"))throw new Exception("Recovery "+fault);
                if(fault=="ok"){
                    for(int i=0;i<2400;i++){
                        Poll(73,73);
                        if(control.Duty!=1||!control.Overlap)throw new Exception("Artificial idle");
                    }
                    Poll(74,74,driver:true);
                    if(control.Duty>.35||control.Overlap)throw new Exception("Driver veto");
                }
            }catch(Stop e)when(e.Protection&&!safe){}
        }
        Console.WriteLine("DX11 73 to 87, full clearance, 600 s plateau and protection passed");
    }
}
