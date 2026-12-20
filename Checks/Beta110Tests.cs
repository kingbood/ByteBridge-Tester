using ByteBridge;
static class Beta110Tests {
    public static void Run(){
        foreach(var test in new[]{"return","persistent","warmer","pause","driver","frequency","low","untracked",
                "retry","skew","hotspot","auxRise","deadline","slow","jump","oem","lost","emergency","coldStart","warmup"}){
            var plan=new Plan("gpu",120){Level=1,Flow99=true,RenderWidth=1920,GpuMode=2};
            var r=new Report(plan){GraphicsApi="DirectX 11",Vendor="NVIDIA"};
            var channels=new GpuCoreReadings(r);
            var limits=new GpuThermals(r,GpuPlatform.Mobile,warning:test=="oem"?105:null,localSaturation:true){CoreReadings=channels};
            limits.BeginSustained();
            var g=new SustainedGovernor(2);
            Sample? last=null;
            void Poll(double time,double c,double? secondary=null,double load=100,bool driver=false,
                    double mhz=936,bool retry=false,double? aux=null){
                var b=test=="untracked"?null:secondary??(double?)c;
                channels.Observe(c,b,null);
                var s=new Sample(time,test=="warmup"?"gpuWarmup":"render",c,Mhz:mhz,Load:load,Hotspot:aux){
                    CoreSources=new(c,b,null){BeforeRetry=retry?new(c-5,c,null):null}};
                limits.Check(s);limits.ObserveRest(s,last);
                if(last!=null)limits.CheckRise(last,s);
                s=s with{GpuCooling=limits.Resting};
                g.Observe(s,limits,driver||limits.Resting,driver);
                if(g.Duty>GpuThermals.DutyCeiling(limits.Margin(s),true)+1e-10||
                   g.Tapering&&(g.Overlap||g.Extra||g.Duty>=1||!g.Cooling))
                    throw new Exception("Invalid grant: "+test);
                last=s;
            }
            void Expect(double duty,bool tapered=false){
                if(Math.Abs(g.Duty-duty)>.00001||g.Tapering!=tapered)
                    throw new Exception($"Thermal edge {test}: {g.Duty} (wanted {duty})");
            }
            void Trip(Action action){
                try{action();}catch(Stop e)when(e.Protection&&!e.Fault){return;}
                throw new Exception("Missing protection "+test);
            }
            // Stable, independently timestamped load before a one-degree step.
            for(int i=0;i<48;i++){
                double temp=i<5||test=="untracked"?55+i%2:test=="jump"?85+i%2:86+i%2;
                if(i>=5&&i<21&&test!="untracked")temp=58+Math.Floor((i-5)*1.8);
                Poll(i*.25,temp,load:test=="coldStart"&&i==45?75:100,aux:test=="auxRise"?60:null);
            }
            if(test=="untracked"){
                for(int i=1;i<=5;i++)Poll(12+i*.25,56+i*4);
                Expect(0);continue;
            }
            if(test=="oem"){
                Poll(12,88);
                if(g.Tapering||g.Duty>.25)throw new Exception("OEM override");
                continue;
            }
            if(g.Duty!=1||test!="coldStart"&&!g.Ready)throw new Exception("Missing plateau "+test);
            switch(test){
                case "slow":Poll(12.16,88);Expect(.25);continue;
                case "low":Poll(12,88,load:65);Expect(.25);continue;
                case "frequency":Poll(12,88,mhz:800);Expect(.25);continue;
                case "driver":Poll(12,88,driver:true);Expect(.25);continue;
                case "retry":Poll(12,88,retry:true);Expect(.25);continue;
                case "skew":Poll(12,88,86);Expect(.25);continue;
                case "hotspot":Poll(12,88,aux:72);Expect(.25);continue;
                case "auxRise":Poll(12,88,aux:61);Expect(.25);continue;
                case "coldStart":case "warmup":case "jump":Poll(12,88);Expect(.25);continue;
            }
            Poll(12,88,87,mhz:900);Expect(.95,true);
            switch(test){
                case "return":Poll(12.12,87);Poll(12.37,87);Expect(1);break;
                case "persistent":
                    Poll(12.10,88);Expect(.90,true);
                    Poll(12.20,88);Expect(.85,true);
                    Poll(12.30,88);Expect(.85);
                    if(!g.Balanced||!g.FastPoll||g.Overlap||g.Extra)throw new Exception("Unbounded plateau");
                    Poll(12.40,89);Expect(.25);break;
                case "deadline":Poll(12.24,88);Expect(.90,true);Poll(12.37,88);Expect(.25);break;
                case "warmer":Poll(12.1,89);Expect(.25);break;
                case "pause":Poll(12.1,90);Expect(0);break;
                case "emergency":Trip(()=>Poll(12.1,limits.Core));break;
                case "lost":Trip(()=>channels.Observe(null,null,null));break;
            }
        }
        Console.WriteLine("Beta 1.0.10 bounded thermal taper and overrides passed");
    }
}
