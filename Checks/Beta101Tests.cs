using ByteBridge;
static class Beta101Tests {
    public static void Run(){
        foreach(var scenario in new[]{"recover","lag","persistent","stuck","lost","shutdown","hotspot","rising","repeat","gap","near","driver"}){
            var report=new Report(new Plan("gpu",600){Level=1,Flow99=true,RenderWidth=1920,GpuMode=2});
            var pair=new GpuCoreReadings(report);
            var guard=new GpuThermals(report,GpuPlatform.Mobile,localSaturation:true){CoreReadings=pair};
            var control=new ContinuousGovernor(2,true);
            Sample? previous=null;
            double time=0;
            void Poll(double a,double? b,double step=.25,bool driver=false,double hot=60){
                pair.Observe(a,b,null);
                var sample=new Sample(time+=step,"render",Math.Max(a,b??a),hot,Mhz:936,Load:15);
                guard.Check(sample);
                guard.ObserveRest(sample,previous);
                if(previous!=null)guard.CheckRise(previous,sample);
                sample=sample with{GpuCooling=guard.Resting};
                control.Observe(sample,guard,guard.Resting||driver);
                if(guard.Resting&&control.Overlap)throw new Exception("Overlap during pause");
                previous=sample;
            }
            foreach(int c in new[]{65,64,63,63,63})Poll(c,c);
            bool recover=scenario is "recover" or "lag" or "driver";
            try{
                if(scenario=="near")Poll(89,83);
                else if(scenario=="lag"){Poll(64,69);Poll(75,70,.768);}
                else Poll(78,72,.768);
                if(!guard.Resting||!guard.Reconciling)throw new Exception("Missing sensor hold");
                switch(scenario){
                    case "persistent":for(int i=0;i<8;i++)Poll(78,72);break;
                    case "stuck":for(int i=0;i<65;i++)Poll(72,72);break;
                    case "lost":Poll(63,null);break;
                    case "shutdown":Poll(100,99);break;
                    case "hotspot":Poll(63,63,hot:86);break;
                    case "rising":Poll(83,83);break;
                    case "repeat":Poll(63,63);Poll(78,72);break;
                    case "gap":Poll(63,63,1.51);break;
                }
                if(!recover)throw new Exception("No protective stop: "+scenario);
                for(int i=0;i<6;i++){
                    Poll(63,63);
                    if(!guard.Resting)throw new Exception("Early resume");
                }
                for(int i=0;i<26;i++)Poll(63,63,driver:scenario=="driver");
                if(guard.Resting||!guard.Tracked||((control.Duty==1)!=(scenario!="driver")))
                    throw new Exception("Bad recovery: "+scenario);
            }catch(Stop e)when(e.Protection&&!recover){}
        }
        Console.WriteLine("DX11 asynchronous temperatures, bounded recovery and protection passed");
    }
}
