using ByteBridge;
static class Beta104Tests {
    public static void Run(){
        foreach(string test in new[]{"return","lost","persistent","hot","spike","driver","time","gap","errors","pixels"}){
            var r=new Report(new Plan("gpu",600){Level=1,Flow99=true,RenderWidth=1920,GpuMode=2});
            var pair=new GpuCoreReadings(r);
            var guard=new GpuThermals(r,GpuPlatform.Mobile,localSaturation:true){CoreReadings=pair};
            var control=new FlightGovernor(2);
            Sample? previous=null;
            double sec=0;
            void Poll(double a,double? b,double step=.1,bool driver=false){
                var s=new Sample(sec+=step,"render",Math.Max(a,b??a),Mhz:936,Load:70);
                pair.Observe(a,b,null);
                guard.Check(s);
                guard.ObserveRest(s,previous);
                if(previous!=null)guard.CheckRise(previous,s);
                s=s with{GpuCooling=guard.Resting};
                control.Observe(s,guard,guard.Resting||driver,driver);
                if(guard.Resting&&(control.Duty!=0||control.Overlap))throw new Exception("Work during recheck");
                previous=s;
            }
            Poll(65,65);Poll(66,66);
            for(int i=0;i<30;i++)Poll(67,67,.25);
            if(control.Duty!=1)throw new Exception("Flight ramp");
            if(test=="spike"){
                Poll(79,73);
                if(guard.FastCheck||!guard.Resting)throw new Exception("Spike fast path");
                continue;
            }
            Poll(74,68);
            if(!guard.FastCheck||!guard.Resting)throw new Exception("Mismatch ignored");
            if(test is "time" or "pixels" or "errors"){
                r.Elapsed=658.536;
                var v=r.Results;
                v["dxWarmupSec"]=58.51;v["dxFrames"]=905;
                v["dxErrors"]=test=="errors"?1:0;v["dxPixels"]=test=="pixels"?1:905*1920*1080;
                try{Engine.ValidateDxWindow(r,true,guard);throw new Exception("Hold accepted");}
                catch(Stop e){
                    if((test=="time")!=(e.Message.Contains("905")&&e.Message.Contains("сверки датчиков"))||
                       (test=="time")!=v.ContainsKey("dxPairsVerified"))throw;
                }
                continue;
            }
            try{
                if(test=="lost")Poll(66,null);
                if(test=="gap")Poll(66,66,1.51);
                if(test=="hot")Poll(100,100);
                if(test=="persistent")for(int i=0;i<20;i++)Poll(74,68);
                if(test is not ("driver" or "return"))throw new Exception("Protection missing "+test);
                Poll(66,66);Poll(66,66);
                if(!guard.Resting)throw new Exception("Premature recovery");
                Poll(66,66,driver:test=="driver");
                if(!guard.ChannelRecovered||guard.Resting||(control.Duty>.5)!=(test=="return"))
                    throw new Exception("Invalid recovery "+test);
            }catch(Stop e)when(e.Protection&&test is ("lost" or "gap" or "hot" or "persistent")){}
        }
        Console.WriteLine("DX11 fast channel validation, driver override, end-of-window evidence passed");
    }
}
