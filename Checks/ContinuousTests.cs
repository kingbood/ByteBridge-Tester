using ByteBridge;

static class ContinuousTests {
    public static void Run(){
        int checks=0;
        void Require(bool good,string label){if(!good)throw new Exception(label);checks++;}
        var budget=new RenderBudget();
        budget.Advance(0,false,1);
        for(int i=1;i<=2000;i++){
            budget.Advance(i*.001,true,1);
            Require(budget.CanSubmit(1,true)&&!budget.CanSubmit(2,true)&&!budget.CanSubmit(1,false),
                "steady GPU work bounded by two events");
        }
        budget.Advance(2.001,false,.35);
        Require(!budget.CanSubmit(0,false),"a sharp thermal cut immediately pauses submission");
        budget.Advance(2.13,false,.35);
        Require(budget.CanSubmit(0,false),"heat limit does not deadlock polling");
        budget.Advance(2.23,true,.35);
        Require(!budget.CanSubmit(1,true)&&!budget.CanSubmit(0,true),"repay completed GPU work before credit");
        budget.Advance(3,false,.35);
        Require(budget.Remaining==0,"never bank negative debt");
        // Polling 1000 times instead of once cannot increase the duty allowance.
        foreach(int steps in new[]{1,10,1000}){
            var scheduled=new RenderBudget();
            scheduled.Advance(0,false,.6);
            for(int i=1;i<=steps;i++)scheduled.Advance(.15*i/steps,true,.6);
            Require(Math.Abs(scheduled.Remaining-.1)<1e-8,"charge elapsed work once");
            scheduled.Advance(.249,false,.6);
            Require(!scheduled.CanSubmit(0,true),"no early submission");
            scheduled.Advance(.251,false,.6);
            Require(scheduled.CanSubmit(0,true),"new batch after budget recovers");
        }
        // No real work is launched. The engine must check the sensor *before*
        // invoking another render callback, including on an auxiliary loss.
        var normal=new Sample(0,"idle",45,50,48,Load:40,Mhz:800);
        foreach(var unsafeSample in new[]{normal with{Temp=73},normal with{Temp=null},
                    normal with{MemoryC=null},normal with{Hotspot=86},normal with{Load=null}}) {
            var r=new Report(new Plan("gpu",1200){GpuMode=3,Level=1}){Model="mobile",Vendor="NVIDIA"};
            var limits=new GpuThermals(r,GpuPlatform.Mobile);
            int reads=0,steps=0;
            try{
                new Engine(r,_=>{},()=>{},limits).Run(()=>++reads==1?normal:unsafeSample,73,_=>"render",_=>{
                    steps++;throw new Exception("work after failed safety check");
                },continuous:true);
                throw new Exception("missing stop");
            }catch(Stop e) when(e.Protection){
                Require(reads==2&&steps==0,"no work under thermal or sensor failure");
            }
        }
        Console.WriteLine($"{checks} continuous graphics scheduling and safety checks passed");
    }
}
