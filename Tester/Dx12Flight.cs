using System.Diagnostics;
namespace ByteBridge;

// Single owner of the native DX12 queue. During a CPU check, only draw-only
// commands are allowed. A verified pair alone advances the preview and FPS.
internal sealed unsafe class Dx12Flight {
    readonly Report report;
    readonly Dx12Diagnostic gpu;
    readonly Action<byte[]> present;
    readonly uint[] left,right;
    readonly byte[] preview;
    readonly FlowCalibration flow;
    readonly RenderBudget budget=new();
    readonly Stopwatch clock=new();
    readonly record struct Job(uint Id,uint Pose,bool Pair,double Start,int Draws);
    readonly Queue<Job> pending=new(2);
    bool reading;
    readonly record struct CheckedPair(Dx12Batch Reference,DirectXStress.Comparison Image,double CopyMs);
    Task<CheckedPair>? check;
    uint scene;
    double nextPair,latency,checkStart,window,previousFrames;
    readonly int w,h;

    internal Dx12Flight(Report report,Dx12Diagnostic gpu,Action<byte[]> present,int size){
        this.report=report;this.gpu=gpu;this.present=present;
        w=report.Plan.Width;h=report.Plan.Height;
        flow=new FlowCalibration(report.Plan.SelectedMode);
        gpu.PrepareRing(w,h,RingScene.Vertices,DirectXStress.CompileRing("VS","vs_5_0"),
            DirectXStress.CompileRing("PS","ps_5_0"),RingScene.Seeds());
        left=new uint[w*h];right=new uint[w*h];preview=new byte[size*size*4];
        foreach(var key in new[]{"dxFrames","dxPixels","dxErrors","dxStressDraws","sceneFrames",
                "dx12Checks","dx12Errors","dx12Batches","dx12Sec"})report.Results[key]=0;
        report.Results["dxFlightVersion"]=3;
        report.Results["dxWidth"]=w;report.Results["dxHeight"]=h;
        report.Field("Direct3D · стресс-тест",$"DirectX 12 · ByteBridge Flow · 730 нитей · {w} × {h}");
    }
    CheckedPair Inspect(Job job){
        long start=Stopwatch.GetTimestamp();
        var reference=gpu.CopyRing(job.Id,left,right);
        double copyMs=Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        fixed(uint* a=left,b=right){
            var result=DirectXStress.Inspect(job.Id,(byte*)a,(uint)w*4,(byte*)b,(uint)w*4,w,h,job.Pose);
            // The verification task owns both arrays until the pump collects it.
            // Downsample here so the queue owner can submit draws meanwhile.
            if(result.Errors==0)DirectXStress.ExtractRing((byte*)a,(uint)w*4,preview,w,h);
            return new(reference,result,copyMs);
        }
    }
    internal RenderTick Pump(double duty,bool overlap,int iterations,bool drain,bool extra){
        if(!clock.IsRunning)clock.Start();
        double now=clock.Elapsed.TotalSeconds;
        bool full=overlap&&duty==1,off=drain||duty<=0,verified=false;
        if(off)budget.Pause(now,pending.Count>0);
        else budget.Advance(now,pending.Count>0,duty,full);
        var v=report.Results;
        bool Allowed()=>!off&&report.CanSubmitGraphics?.Invoke()==true;
        void Issue(bool pair){
            if(!Allowed()||!budget.CanSubmit(pending.Count,full))return;
            int work=extra?Math.Max(iterations,flow.Iterations):96;
            int draws=pair?2:extra?flow.Batch:1;
            double start=clock.Elapsed.TotalSeconds;
            uint pose=RingScene.Pose((float)(start%8*Math.Tau/8));
            if(!gpu.SubmitRing(++scene,pose,work,pair,draws,Allowed))return;
            pending.Enqueue(new(scene,pose,pair,start,draws));
            reading|=pair;
            v["dxQueueDepth"]=Math.Max(pending.Count,v.GetValueOrDefault("dxQueueDepth"));
            v["dxMaxIterations"]=Math.Max(work,v.GetValueOrDefault("dxMaxIterations"));
        }
        // Both fences may have completed during a readback or a driver call.
        // Reclaim the original jobs only, never spin on freshly issued work.
        int outstanding=pending.Count;
        for(int i=0;i<outstanding&&pending.TryPeek(out var job);i++){
            if(now-job.Start>=1.2)throw new Stop("DirectX 12 · очередь не ответила за 1,2 с.",protection:true);
            if(!gpu.RetireRing())break;
            pending.Dequeue();
            double elapsed=now-job.Start;
            v["dx12Sec"]=now;
            if(job.Pair){
                latency=elapsed;
                nextPair=job.Start+Math.Clamp(elapsed*4,.10,.65);
                checkStart=clock.Elapsed.TotalSeconds;
                var pairJob=job;
                check=Task.Run(()=>Inspect(pairJob));
            }else{
                v["dxStressDraws"]+=job.Draws;
                flow.Observe(elapsed,extra);
            }
        }
        if(check!=null){
            if(now-checkStart>=1.5)throw new Stop("Сверка DirectX 12 не отвечает.",protection:true);
            if(check.IsCompleted){
                var (b,result,copyMs)=check.GetAwaiter().GetResult();
                check=null;reading=false;
                v["dx12CopyMaxMs"]=Math.Max(v.GetValueOrDefault("dx12CopyMaxMs"),Math.Round(copyMs,3));
                v["dx12Batches"]++;v["dx12Checks"]+=b.Checked;v["dx12Errors"]+=b.Errors;
                report.Passes=(long)v["dx12Batches"];
                if(b.Errors>0){
                    v.TryAdd("dx12FirstMismatch",b.FirstMismatch);
                    report.AssertCorrect(b.Errors,"DirectX 12 · сверка с CPU");
                }
                if(result.Errors!=0)DirectXStress.CountMismatch(report,result);
                else present(preview);
                verified=true;
                v["dxFrames"]++;v["dxPixels"]+=w*h;v["sceneFrames"]+=2;
                v["sceneElapsed"]=now;v["sceneAvg"]=v["sceneFrames"]/Math.Max(.001,now);
                if(now-window>=1){
                    double fps=(v["sceneFrames"]-previousFrames)/(now-window);
                    v["sceneFps"]=fps;
                    v["sceneMin"]=Math.Min(v.GetValueOrDefault("sceneMin",fps),fps);
                    v["sceneMax"]=Math.Max(v.GetValueOrDefault("sceneMax"),fps);
                    previousFrames=v["sceneFrames"];window=now;
                }
            }
        }
        // SubmitRing checks the live permission again immediately before submit.
        // Restore both slots on start and recovery, without duplicating a pair.
        if(!off){
            Issue(!reading&&clock.Elapsed.TotalSeconds>=nextPair);
            if(full&&pending.Count==1)Issue(false);
        }
        bool empty=pending.Count==0&&check==null;
        if(!verified&&(!drain||!empty)&&(off||!budget.CanSubmit(pending.Count,full)))Thread.Sleep(1);
        return new(verified,empty,latency);
    }
}
