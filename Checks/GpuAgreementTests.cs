using ByteBridge;

static class GpuAgreementTests {
    static void Check(bool ok,string label){
        if(!ok)throw new Exception("GPU channel review: "+label);
    }
    static void Veto(Action work,string reason){
        try{work();}catch(Stop e)when(e.Protection&&!e.Fault&&e.Message.Contains(reason)){return;}
        throw new Exception("Missing GPU channel veto: "+reason);
    }
    static Sample Poll(int a,int b)=>new(10.1,"render",Math.Max(a,b),Mhz:797,Load:100){CoreSources=new(a,b,null)};
    static Beta120Tests.Session Begin(string api){
        var test=new Beta120Tests.Session(api,ten:true,dual:true);
        for(int i=0;i<100;i++)test.Poll(i/10d,86+i%2);
        test.Poll(10,87,warm:false);
        Check(test.limits.FullQueueActive&&test.limits.Tracked,"missing full grant");
        return test;
    }
    public static void Run(){
        foreach(var api in new[]{"DirectX 11","OpenGL"}){
            foreach(var initial in new[]{Poll(81,88),Poll(88,81)}){
                var test=Begin(api);
                var guard=test.limits;
                var source=guard.CoreReadings!;
                int revokes=0,retries=0;
                source.SuspendSubmissions=()=>revokes++;
                var reading=source.Resolve(initial,guard,()=>{
                    Check(revokes==1,"retry before revoke");
                    retries++;
                    return Poll(87,87) with{Load=93,Mhz=740};
                });
                Check(retries==1&&reading.GpuTelemetryGap&&reading.Temp==88&&reading.Mhz==740&&reading.Load==93&&
                      reading.CoreSources?.BeforeRetry!=null,"missing evidence");
                var pass=test.Report;
                guard.ObserveRest(reading,pass.Samples[^1]);
                test.Policy.Observe(reading,guard,false);
                Check(test.Policy.Duty==1&&test.Policy.Overlap&&guard.Tracked,"demand not restored");
                pass.Samples.Add(reading with{Dispatch=new(1,true,"full")});
                pass.Results["dxWarmupSec"]=10;
                pass.Results["dxFlow99"]=1;
                GpuLoadEvidence.Summarize(pass);
                Check(!pass.Results.ContainsKey("dxObservedSec"),"credited disputed poll");
                var parent=new Report(new Plan("gpu",1200){Level=1,GpuMode=2,RenderWidth=1920});
                parent.Results["stopC"]=100;
                DualEvidence.Merge(parent,pass,360);
                string prefix=api=="OpenGL"?"gl":"dx";
                Check(parent.Results[prefix+"SensorRetries"]==1&&parent.Results[prefix+"SensorAligned"]==1&&
                      parent.Results[prefix+"CoreSpreadC"]==7,"missing review counters");
                Veto(()=>test.Read(initial with{Sec=10.2}),"расходятся");
            }
            foreach(var (retry,reason) in new[]{
                (Poll(89,82),"разброс"),(Poll(89,89),"разброс"),
                (Poll(87,87) with{CoreSources=new(87,null,null)},"набор"),
                (Poll(87,87) with{Load=null},"загрузки"),
                (Poll(100,100),"предел GPU"),(Poll(105,105),"Аварийная"),
                (Poll(87,87) with{MemoryC=77},"VRAM"),(Poll(87,87) with{Hotspot=81},"Hotspot")
            }){
                var test=Begin(api);
                var guard=test.limits;
                var source=guard.CoreReadings!;
                source.SuspendSubmissions=()=>{};
                Veto(()=>guard.ObserveRest(source.Resolve(Poll(81,88),guard,()=>retry)),reason);
            }
            foreach(var (first,reason) in new[]{
                (Poll(88,78),"расходятся"),(Poll(96,90),"расходятся"),(Poll(100,94),"предел GPU"),
                (Poll(87,87) with{Load=null},"загрузки"),(Poll(87,87) with{Mhz=0},"частоты"),
                (Poll(87,87) with{CoreSources=new(null,87,null)},"согласование")
            }){
                var test=Begin(api);
                test.limits.CoreReadings!.SuspendSubmissions=()=>{};
                Veto(()=>test.Read(first),reason);
            }
        }
        Console.WriteLine("DX11 and GL transient channel skew, evidence gaps, failed rechecks and temperature stops passed");
    }
}
