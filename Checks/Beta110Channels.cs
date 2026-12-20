using ByteBridge;

static class Beta110Channels {
    public static void Run(){
        var plan=new Plan("gpu",120){Level=1,Flow99=true,RenderWidth=1920,GpuMode=2};
        foreach(var test in new[]{"cool","legacy","flat","rise","skew","late","aux","lost","persistent","hot"}){
            var report=new Report(plan){GraphicsApi="OpenGL",Vendor="NVIDIA"};
            var pair=new GpuCoreReadings(report);
            var limits=new GpuThermals(report,GpuPlatform.Mobile,localSaturation:true){CoreReadings=pair};
            if(test!="legacy")limits.BeginSustained();
            Sample? last=null;
            void Poll(double time,double a,double? b,double memory=60,bool retry=false){
                Sample Raw(double x,double? y)=>new(time,"render",Math.Max(x,y??x),MemoryC:memory,Mhz:936,Load:59){
                    CoreSources=new(x,y,null)};
                var s=pair.Resolve(Raw(a,b),limits,()=>retry?Raw(78,82):throw new Exception("Unexpected retry"));
                limits.Check(s);
                limits.ObserveRest(s,last);
                if(last!=null)limits.CheckRise(last,s);
                last=s with{GpuCooling=limits.Resting};
                report.Samples.Add(last);
            }
            void Held(){
                if(!limits.Resting||!limits.Reconciling||limits.ChannelRecovered)
                    throw new Exception("Premature channel recovery: "+test);
            }
            for(int i=1;i<=8;i++){
                int core=i<5?68+i%2:76-i%2;
                Poll(i*.25,core,core);
            }
            // End of a 1.0.9 GL pass. Keep the highest reading across
            // both polls. No dispatch or evidence during the hold.
            Poll(2.176,73,79,retry:true);
            Held();
            if(!limits.FastCheck||last?.Temp!=82)throw new Exception("Unverified peak");
            try{
                if(test=="lost")Poll(2.271,75,null);
                if(test=="hot")Poll(2.271,limits.Core,limits.Core);
                if(test=="persistent")for(int i=1;i<=16;i++)Poll(2.176+i*.1,75,69);
                if(test is "lost" or "hot" or "persistent")throw new Exception("Missing protection: "+test);
            }catch(Stop e)when(e.Protection&&test is ("lost" or "hot" or "persistent")){continue;}
            if(test=="late")Poll(2.9,75,73);
            else if(test=="skew")Poll(2.271,75,69);
            else Poll(2.271,75,73,memory:test=="aux"?61:60);
            Held();
            if(test=="flat")Poll(2.35,75,75);
            if(test=="rise")Poll(2.35,76,76);
            Held();
            if(limits.FastCheck!=(test=="cool"))throw new Exception("Incorrect fast eligibility: "+test);
            double t=test=="late"?3:2.446;
            Poll(t,69,69);Held();
            Poll(t+.174,68,68);Held();
            Poll(t+.347,67,67);
            if(test=="cool"){
                if(!limits.ChannelRecovered||limits.Resting||!pair.Consistent)
                    throw new Exception("No recovery after three fresh agreements");
            }else Held();
        }
        Console.WriteLine("Beta 1.0.10 cooling channel recovery and safety interlocks passed");
    }
}
