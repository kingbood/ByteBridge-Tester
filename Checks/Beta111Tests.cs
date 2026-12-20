using ByteBridge;

static class Beta111Tests {
    static void CheckCadence(){
        var budget=new RenderBudget();
        RenderJob Job(bool busy,bool due,int pending=0,bool single=false)=>
            budget.Choose(pending,false,true,busy,due,single);
        budget.Advance(0,false,.9919);
        if(Job(true,true)!=RenderJob.Draw||Job(false,false)!=RenderJob.Draw||
           Job(false,true)!=RenderJob.Pair||Job(false,true,single:true)!=RenderJob.Draw||
           Job(true,true,1)!=RenderJob.Wait||Job(false,true,1)!=RenderJob.Wait||
           budget.Choose(0,false,false,true,true,false)!=RenderJob.Wait)
            throw new Exception("Verification starved, staging reused or queue exceeded");
        budget.Advance(.1,true,.9919);
        if(Job(true,true)!=RenderJob.Wait||!budget.ShortWait(.9919))
            throw new Exception("Lost sub-millisecond debt");
        budget.Advance(.101,false,.9919);
        if(Job(false,true)!=RenderJob.Pair)throw new Exception("Missed verification");
        budget.Advance(.11,false,.25);
        if(Job(true,false)!=RenderJob.Wait||budget.ShortWait(.25))
            throw new Exception("Thermal drop interlock bypassed");
        budget.Pause(.5,false);
        if(Job(true,false)!=RenderJob.Wait||Job(false,true)!=RenderJob.Wait)
            throw new Exception("Work at rest");
    }
    public static void Run(){
        CheckCadence();
        foreach(var test in new[]{"oneGap","twoGaps","longGap","latestGap","dx","gl","driver",
                "rise","retry","backToEdge","hotspot","expired","rest","lost","emergency"}){
            var plan=new Plan("gpu",120){Level=1,Flow99=true,RenderWidth=1920,GpuMode=2};
            var report=new Report(plan){GraphicsApi=test=="gl"?"OpenGL":"DirectX 11",Vendor="NVIDIA"};
            var channels=new GpuCoreReadings(report);
            var limits=new GpuThermals(report,GpuPlatform.Mobile,localSaturation:true){CoreReadings=channels};
            limits.BeginSustained();
            var g=new SustainedGovernor(2);
            Sample? last=null;
            double offset=0;
            void Poll(double time,double c,double load=100,bool driver=false,bool retry=false,double? hotspot=null){
                double first=test=="dx"&&c==80?76:c;
                channels.Observe(first,c,null);
                var s=new Sample(time+offset,"render",c,Mhz:937,Load:load,Hotspot:hotspot){
                    CoreSources=new(first,c,null){BeforeRetry=retry?new(c-5,c,null):null}};
                limits.Check(s);
                limits.ObserveRest(s,last);
                if(last!=null)limits.CheckRise(last,s);
                s=s with{GpuCooling=limits.Resting};
                g.Observe(s,limits,driver||limits.Resting,driver);
                if(g.Duty>GpuThermals.DutyCeiling(limits.Margin(s),true)+1e-10||
                   limits.Resting&&g.Duty!=0||g.Duty<1&&(g.Overlap||g.Extra))
                    throw new Exception("Unsafe thermal grant "+test);
                last=s;
            }
            void Expect(double duty){
                if(Math.Abs(g.Duty-duty)>.00001)
                    throw new Exception($"{test}: expected {duty}, got {g.Duty}");
            }
            void Trip(Action action){
                try{action();}catch(Stop e)when(e.Protection&&!e.Fault){return;}
                throw new Exception("Missing protection "+test);
            }

            // Ramp gradually until both paths are tracked and stable.
            for(int i=0;i<48;i++){
                double temp=i<5?55+i%2:i<21?58+Math.Floor((i-5)*1.8):86+i%2;
                Poll(i*.25,temp);
            }
            offset=2;
            if(!g.Ready||!g.Overlap)throw new Exception("Missing steady plateau "+test);

            // Seven historical readings in the 2.1 s window. Only the
            // selected intervals exceed 350 ms. Keep the final gap separate.
            double firstGap=test=="twoGaps"?.356:.270;
            double secondGap=test switch{"oneGap" or "twoGaps"=>.356,"longGap"=>.380,_=>.270};
            Poll(10.050,86);
            Poll(10.050+firstGap,87);
            Poll(10.620,86);
            Poll(10.900,87);
            Poll(10.900+secondGap,87);
            Poll(11.470,86);
            Poll(11.750,87);
            Poll(test=="latestGap"?12.106:12,88);
            if(test is "twoGaps" or "longGap" or "latestGap"){
                Expect(.25);
                if(g.Tapering)throw new Exception("Unsafe jitter allowance "+test);
                continue;
            }
            Expect(.95);
            if(!g.Tapering||!g.Cooling)throw new Exception("Missed taper "+test);
            if(test=="oneGap")continue;

            // Synthetic recovery from a single taper, then one return
            // below the recent peak. Isolate time, sensor and heat vetoes.
            Poll(12.093,test=="gl"?85:86);
            Poll(test=="expired"?12.270:12.254,test switch{"gl"=>78,"rise"=>77,_=>80});
            if(test=="lost"){Trip(()=>channels.Observe(null,null,null));continue;}
            if(test=="emergency"){Trip(()=>Poll(12.507,limits.Core));continue;}
            if(test=="rest"){
                Poll(12.507,90);
                Expect(0);
                if(!limits.Resting)throw new Exception("Missed cooling pause");
                continue;
            }
            Poll(test=="expired"?12.610:12.507,test=="backToEdge"?88:87,
                test=="gl"?83:86,driver:test=="driver",retry:test=="retry",
                hotspot:test=="hotspot"?limits.Hotspot-11:null);
            if(test is "dx" or "gl"){
                Expect(.88);
                if(!g.Rebound||!g.Tapering||!g.Cooling||g.Overlap||g.Extra)
                    throw new Exception("Unbounded return "+test);
                Poll(12.610,87);
                if(g.Rebound||g.Tapering)throw new Exception("Return grant repeated "+test);
            }else if(g.Rebound||g.Duty>=.88||g.Overlap||g.Extra)
                throw new Exception("Unjustified soft return "+test);
        }
        Console.WriteLine("Beta 1.0.11 historical timing jitter, bounded return and protection passed");
    }
}
