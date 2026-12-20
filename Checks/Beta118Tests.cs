using ByteBridge;

static class Beta118Tests {
    public static void Run(){
        foreach(string api in new[]{"DirectX 11","OpenGL"})
        foreach(string test in new[]{"stream","recorded","clock","hot","repeat","newHigh","tooLarge","late","driver",
                                     "coldMismatch","disagree","sensor","load","hotspot","memory","oem","end","preheat","gap"}){
            var plan=new Plan("gpu",120){Level=1,Flow99=true,RenderWidth=1920,GpuMode=2,SingleApi=api};
            var report=new Report(plan){GraphicsApi=api,Vendor="NVIDIA"};
            var channels=new GpuCoreReadings(report);
            var limits=new GpuThermals(report,GpuPlatform.Mobile,warning:test=="oem"?95:null,
                localSaturation:true){CoreReadings=channels};
            limits.BeginFullQueue();
            var g=new FixedQueueDispatch(2);
            void Require(bool good,string label){
                if(!good)throw new Exception($"1.0.18 {api}/{test} {label}");
            }
            Sample? last=null;
            void Poll(double time,int first,int? second=null,int? load=82,int hot=55,int memory=50,bool driver=false,
                      int mhz=888,bool warm=false,bool single=false){
                int? other=single?null:second??first;
                var raw=new Sample(time,warm?"gpuWarmup":"render",Math.Max(first,other??first),Mhz:mhz,Load:load,
                    Hotspot:hot,MemoryC:memory){CoreSources=new(first,other,null)};
                var s=channels.Resolve(raw,limits,()=>throw new Exception("Unexpected sensor retry"));
                limits.Check(s);
                limits.ObserveRest(s,last);
                if(last!=null)limits.CheckRise(last,s);
                s=s with{GpuCooling=limits.Resting};
                g.Observe(s,limits,limits.Resting||driver,driver);
                if(!warm)Require(limits.FullQueueActive&&g.Duty==1&&GpuSensorWindow.PollPeriod<=.09&&g.Overlap&&g.Extra&&
                    !g.Cooling&&g.Reason=="full"&&!s.GpuCooling,"partial or slow grant");
                last=s with{Dispatch=new(g.Duty,g.Overlap,g.Reason)};
                report.Samples.Add(last);
            }
            void Trip(Action action){
                try{action();}catch(Stop e)when(e.Protection&&!e.Fault){return;}
                throw new Exception($"No protection in {api}/{test}");
            }
            // Warm-up never inherits the fixed grant. An active veto may
            // not disappear at the end of the warm-up interval.
            for(int i=0;i<50;i++)Poll(i*.20,55+i%2,load:99,warm:true,driver:test=="preheat"&&i==49);
            if(test=="preheat"){
                Trip(()=>Poll(10,55));continue;
            }
            Require(g.Duty==1&&limits.Tracked,"unqualified warm-up");
            int top=test=="oem"?78:87;
            for(int i=0;i<40;i++)Poll(10+i*.10,Math.Min(56+i,top));
            if(test=="oem"){Trip(()=>Poll(14,79));continue;}
            if(test=="stream"){
                var queue=new RenderBudget();
                for(int i=0;i<=1200;i++){
                    Poll(14+i*.10,87+i%3,load:i%3==0?61:100,mhz:i%5==0?740:936);
                    queue.Advance(i*.10,true,g.Duty,g.Overlap);
                    Require(queue.Remaining==0&&queue.Choose(1,true,false,true,false,false)==RenderJob.Draw&&
                        queue.Choose(2,true,false,false,true,false)==RenderJob.Wait&&
                        queue.Choose(0,true,false,false,true,false)==RenderJob.Pair,"budget or queue");
                }
                continue;
            }
            if(test=="clock"){
                Poll(14,88,load:100,mhz:936);Poll(14.09,87,load:100,mhz:730);continue;
            }
            if(test=="end"){
                Trip(()=>limits.CheckFullQueue(new Sample(14,"render",90,Mhz:888,Load:90)));continue;
            }
            // The final four polls of the interrupted mobile test. The
            // first high is a retained maximum from the same two paths.
            Poll(14,test=="newHigh"?87:88,86);
            Poll(14.094,87);
            Poll(14.188,test=="tooLarge"?72:75,test=="coldMismatch"?73:null);
            switch(test){
                case "recorded":
                case "repeat":
                    Poll(14.444,87,88,load:72,mhz:900);
                    Require(report.Results.GetValueOrDefault("dxConfirmedReturns")==1,"missing confirmed return");
                    if(test=="repeat"){
                        Poll(14.54,87);Poll(14.63,75);
                        Trip(()=>Poll(14.73,88));
                    }
                    break;
                case "hot":Trip(()=>Poll(14.28,90));break;
                case "tooLarge":case "coldMismatch":case "newHigh":Trip(()=>Poll(14.28,88));break;
                case "late":Trip(()=>Poll(14.55,88));break;
                case "driver":Trip(()=>Poll(14.28,76,driver:true));break;
                case "disagree":Trip(()=>Poll(14.28,78,73));break;
                case "sensor":Trip(()=>Poll(14.28,76,single:true));break;
                case "load":Trip(()=>Poll(14.28,76,load:null));break;
                case "hotspot":Trip(()=>Poll(14.28,76,hot:limits.Hotspot-GpuThermals.Reserve));break;
                case "memory":Trip(()=>Poll(14.28,76,memory:limits.Memory-GpuThermals.Reserve));break;
                case "gap":Trip(()=>Poll(16,76));break;
                default:throw new Exception(test);
            }
        }
        Console.WriteLine("Beta 1.0.18 both APIs: 120 s fixed dispatch, bounded return, fresh sensors and terminal protection passed");
    }
}
