using ByteBridge;

// A deterministic queue model, not a graphics driver. One tick is 1 ms.
// Occupancy here is synthetic input for the feedback loop only. No records
// leave this test. Never substitute this estimate for telemetry in Engine.
static class ContinuousSimulationTests {
    public static void Run(){
        int cases=0;
        foreach(int duration in new[]{3,12,25,48,70,100,150}){
            foreach(var kind in new[]{"steady","ripple","hot"}){
                var limits=new GpuThermals(new Report(new Plan("gpu",1200){Level=1,GpuMode=2,RenderWidth=1920}),GpuPlatform.Mobile);
                var controller=new ContinuousGovernor(2);
                var budget=new RenderBudget();
                var events=new Queue<int>();
                int busy=0,previous=0,sequence=0,longest=0,lastPair=0;
                for(int t=0;t<=660000;t++){
                    bool pending=events.Count!=0;
                    if(pending)busy++;
                    if(t%750==0){
                        int feedback=(int)Math.Round(busy/7.5);
                        busy=0;
                        double temperature=kind switch{
                            "hot"=>limits.Core-5,
                            "ripple" when t/750%6==0=>limits.Core-11,
                            _=>limits.Core-17
                        };
                        var sample=new Sample(t/1000d,t<60000?"gpuWarmup":"render",temperature,Load:feedback);
                        controller.Observe(sample,limits,false);
                        if(controller.Duty>GpuThermals.DutyCeiling(limits.Margin(sample),true)||
                            kind=="hot"&&controller.Overlap)throw new Exception("thermal ceiling");
                        if(t>60000){
                            sequence=previous>=70&&feedback>=70?sequence+750:0;
                            longest=Math.Max(longest,sequence);
                        }
                        previous=feedback;
                    }
                    budget.Advance(t/1000d,pending,controller.Duty);
                    if(pending&&events.Peek()<=t)events.Dequeue();
                    if(!budget.CanSubmit(events.Count,controller.Overlap))continue;
                    bool pair=t>=60000&&t-lastPair>=Math.Clamp(duration*10,33,750);
                    if(pair)lastPair=t;
                    events.Enqueue(Math.Max(t,events.LastOrDefault())+duration*(pair?2:1));
                    if(events.Count>2)throw new Exception("unbounded submissions");
                }
                if(longest!=(kind=="hot"?0:600000))throw new Exception($"queue model {kind}, {duration} ms: {longest}");
                cases++;
            }
        }
        Console.WriteLine($"{cases} synthetic scheduler cases passed (not GPU measurements)");
    }
}
