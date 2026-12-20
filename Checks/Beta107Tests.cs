using ByteBridge;
static class Beta107Tests {
    public static void Run(){
        var plan=new Plan("gpu",120){Level=1,Flow99=true,RenderWidth=1920,GpuMode=2};
        static Sample At(double t,double a,double b,double load=99)=>new(t,"render",Math.Max(a,b),Mhz:936,Load:load){
            CoreSources=new(a,b,null)};
        foreach(string test in new[]{"step","fall","drift","same","repeat","rise","cut","driver","near","hot","lost","cooldown","stable"}){
            var r=new Report(plan){GraphicsApi="DirectX 11",Vendor="NVIDIA"};
            var channels=new GpuCoreReadings(r);
            var guard=new GpuThermals(r,GpuPlatform.Mobile,localSaturation:true){CoreReadings=channels};
            var control=new FlightGovernor(2);
            Sample? last=null;
            void Poll(Sample first,Sample? second=null,bool driver=false){
                var s=channels.Resolve(first,guard,()=>second??throw new Exception("Unexpected retry"));
                guard.Check(s);guard.ObserveRest(s,last);
                if(last!=null)guard.CheckRise(last,s);
                s=s with{GpuCooling=guard.Resting};
                control.Observe(s,guard,guard.Resting||driver,driver);
                if(guard.Resting&&(control.Duty!=0||control.Overlap))throw new Exception("Draw during hold");
                if(control.Duty>GpuThermals.DutyCeiling(guard.Margin(s),true))throw new Exception("Thermal cap");
                r.Samples.Add(s);last=s;
            }
            if(test=="cooldown"){
                var gate=new GpuCooldown(guard);
                channels.Observe(55,55,null);
                for(int i=0;i<16;i++){
                    if(gate.Ready(At(i*.5,64,64,1)))throw new Exception("Still hot");
                }
                if(gate.Ready(At(8,55,55,50)))throw new Exception("External load");
                bool ready=false;
                for(int i=17;i<=29;i++)ready=gate.Ready(At(i*.5,55,55,1));
                if(!ready||gate.Target!=60)throw new Exception("Cool restart");
                if(gate.Ready(At(15,57,57,1)))throw new Exception("Warming");
                continue;
            }
            for(int i=1;i<=30;i++)Poll(At(i*.25,56+i%2,56+i%2));
            if(control.Duty!=1)throw new Exception("Missing full clearance");
            if(test is "fall" or "drift" or "same"){
                var raw=At(7.75,61,55);
                var retry=test=="drift"?At(7.75,51,50):test=="same"?raw:At(7.75,55,53);
                Poll(raw,retry);
                if(last!.Temp!=61||guard.Resting==(test=="fall"))throw new Exception("Retry "+test);
                continue;
            }
            if(test=="stable"){
                var budget=new RenderBudget();
                for(int i=1;i<=600;i++){
                    double t=7.5+i*.2;
                    Poll(At(t,56+i%2,56+i%2));
                    budget.Advance(t,true,control.Duty,control.Overlap);
                    if(control.Duty!=1||!control.Overlap||budget.Remaining>0)throw new Exception("Pacing on plateau");
                }
                continue;
            }
            if(test=="driver"){
                Poll(At(7.75,56,56),driver:true);
                if(control.Overlap||control.Duty>.35)throw new Exception("Driver veto");
                continue;
            }
            if(test=="cut"){
                Poll(At(7.75,65,65));
                if(!control.RiseCut||control.Duty>.30)throw new Exception("New peak");
                continue;
            }
            if(test=="near"){
                for(int i=1;i<=27;i++)Poll(At(7.5+i*.25,56+i,56+i));
                try{Poll(At(14.5,95,95));}catch(Stop e)when(e.Protection){continue;}
                throw new Exception("Near limit");
            }
            Poll(At(8.27,67,68));
            if(!guard.VerifyingRise||!guard.QuickRiseCheck)throw new Exception("No step verification");
            try{
                if(test=="hot")Poll(At(8.38,100,100));
                if(test=="lost")Poll(At(8.38,58,58) with{CoreSources=new(null,58,null)});
                if(test=="rise")Poll(At(8.38,72,72));
                if(test is "hot" or "lost" or "rise")throw new Exception("Missed stop "+test);
                Poll(At(8.38,50,50));Poll(At(8.5,49,49));Poll(At(8.61,49,49));
                if(!guard.Resting)throw new Exception("Resumed before agreement");
                Poll(At(8.72,49,49));
                if(guard.Resting)throw new Exception("Confirmed return blocked");
                if(test=="repeat"){
                    Poll(At(9,62,62));
                    if(!guard.Resting||guard.QuickRiseCheck)throw new Exception("Repeated jump");
                }
            }catch(Stop e)when(e.Protection&&test is ("hot" or "lost" or "rise")){}
        }
        Console.WriteLine("Beta 1.0.7 falling edge, rapid rise, interlocks, continuous budget and cooldown passed");
    }
}
