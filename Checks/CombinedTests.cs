using ByteBridge;

static class CombinedTests {
    public static void Run() {
        var plan=new Plan("gpu",60){Combined=true};
        void Assert(bool b){if(!b)throw new Exception("Combined protection");}
        Assert(plan.Valid()&&!(plan with{Kind="cpu"}).Valid()&&!(plan with{Seconds=1200}).Valid()
            &&!(plan with{DxProbe=true}).Valid()&&!(plan with{Write=true}).Valid()
            &&!(plan with{GpuMode=1}).Valid()&&!(plan with{RenderWidth=640}).Valid());
        Assert(!Wire.Json(new Plan("gpu",1200)).Contains("combined")&&!Wire.Json(new Sample(0,"")).Contains("cpuC"));
        var gate=new CombinedCycle(new Report(plan),82,80);
        Sample c=new(0,"",44),g=new(0,"",42,50,45);
        var prev=g with{CpuC=c.Temp};
        Assert(gate.Check(c,g,0,null)==.1&&gate.Check(c,g,30,prev)==.30);
        Assert(gate.Check(c with{Temp=73},g,31,prev with{CpuC=70})<=.051);
        foreach(var mode in new[]{"normal","cpu","gpu","hot","memory","rapid","cpuLoss","gpuLoss","auxLoss","power","stale","cpuError","gpuError","delay","cancel","nan","start"}) {
            double t=0;
            int sent=0,dispatches=0,slices=0;
            var r=new Report(plan);
            var controller=new CombinedCycle(r,82,80);
            bool late()=>t>=.5;
            Sample Cpu() {
                if(mode=="start")return c with{Temp=68};
                if(!late())return c;
                if(mode=="stale")t+=2;
                return mode switch{"cpu"=>c with{Temp=75},"cpuLoss"=>c with{Temp=null},"rapid"=>c with{Temp=56},_=>c};
            }
            Sample Gpu()=>!late()?g:mode switch{
                "gpu"=>g with{Temp=72},"gpuLoss"=>g with{Temp=null},"hot"=>g with{Hotspot=85},
                "memory"=>g with{MemoryC=80},"auxLoss"=>g with{MemoryC=null},"nan"=>g with{Temp=double.NaN},_=>g};
            try {
                controller.RunCore(Cpu,Gpu,_=>{dispatches++;t+=mode=="delay"?1.2:.005;return mode=="gpuError"?1u:0;},
                    ()=>{if(mode=="power"&&late())throw new Stop("AC lost");if(mode=="cancel"&&late())throw new OperationCanceledException();},
                    s=>{sent++;Assert(s.CpuC==44&&s.Temp==42);},()=>t,ms=>t+=ms*.001,_=>{slices++;return mode=="cpuError"?-1:1;});
                Assert(mode=="normal"&&sent>100&&r.Elapsed>=60&&r.Passes>0);
                r.Finish("completed","");Assert(r.State=="diagnostic");
            } catch(Stop e) {
                Assert(mode!="normal"&&(mode=="power"||e.Fault||e.Protection));
                Assert(sent<=1);
                if(mode=="start")Assert(dispatches==0);
                if(mode is "cpuError" or "gpuError" or "delay")Assert(dispatches==1);
            } catch(OperationCanceledException) {Assert(mode=="cancel"&&sent==1);}
            Assert(dispatches==slices);
            _=Wire.Json(r);
        }
        Console.WriteLine("CPU + GPU local plan, independent cutoffs, loss, AC, timeout, cancellation and faults passed");
    }
}
