using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ByteBridge;

// Single owner of the D3D11 immediate context. Two EVENT queries bound all
// submitted work, including draws without a readback. The CPU verifier never
// touches a mapped resource, the context, report, or UI.
internal sealed unsafe partial class DirectXStress {
    readonly record struct Batch(Pair Pair,bool Sample,bool Warm);
    readonly record struct Checked(Comparison Result,double Seconds);
    readonly Batch[] ring=new Batch[2];
    readonly nint[] events=new nint[2];
    readonly RenderBudget budget=new();
    int head,pending,drawCount=1;
    bool sampling,timerSet,streamStarted;
    uint drawScene;
    bool preheating,headroom;
    FlowCalibration? flow;
    double nextCalibrationPreview;
    double nextSample,pendingSeconds;
    bool budgetPause;
    // A slow comparison is not a reason to idle the GPU. Sample the full
    // scene periodically, leaving time for draws without staging copies.
    double sampleInterval;
    uint[]? pixelsA,pixelsB;
    Task<Checked>? comparison;
    Pair cpuPair;
    long cpuSince;
    double previousTick,precedingEnd,pairSeconds;
    bool StreamEmpty=>pending==0&&comparison==null;

    [DllImport("winmm.dll",ExactSpelling=true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    internal static extern uint timeBeginPeriod(uint period);
    [DllImport("winmm.dll",ExactSpelling=true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    internal static extern uint timeEndPeriod(uint period);

    void BeginStream(){
        var v=report.Results;
        flow=new FlowCalibration(report.Plan.SelectedMode);
        frame=previous=checked((uint)v.GetValueOrDefault("dxFrames"));
        window=v.GetValueOrDefault("sceneElapsed");
        activeSeconds=v.GetValueOrDefault("dxActiveSec");
        pendingSeconds=v.GetValueOrDefault("dxPendingSec");
        mapWait=v.GetValueOrDefault("dxMapWaitSec");
        cpuCheck=v.GetValueOrDefault("dxCpuCheckSec");
        // Exactly the private pair included in the original evidence budget.
        pixelsA=new uint[checked(Width*Height)];
        pixelsB=new uint[pixelsA.Length];
        uint* desc=stackalloc uint[2]{0,0}; // D3D11_QUERY_EVENT
        for(int i=0;i<2;i++) {
            nint q=0;
            Check(((delegate* unmanaged[Stdcall]<nint,uint*,nint*,int>)Slot(device,24))
                (device,desc,&q),"Создание события Direct3D");
            events[i]=Keep(q);
        }
        timerSet=timeBeginPeriod(1)==0;
        streamStarted=true;
        elapsed3D.Start();
    }
    void EndStream(){
        PollSnapshot();
        if(timerSet){timeEndPeriod(1);timerSet=false;}
        elapsed3D.Stop();
        // On an emergency stop only managed arrays may remain on the CPU
        // worker. No outstanding native access, callbacks, or report writes.
        pixelsA=pixelsB=null;
    }

    void Dispatch(int iterations,bool sample,bool paced=false) {
        if(report.CanSubmitGraphics?.Invoke()==false)return;
        int slot=(head+pending)%2;
        uint scene=sample&&!preheating?checked(frame+(comparison==null?1u:2u)):unchecked(0x40000000u+(++drawScene));
        var pair=new Pair(scene,slot,sample?0:drawCount,Stopwatch.GetTimestamp());
        if(sample) {
            pair=pair with{Pose=SetScene(scene,iterations)};
            Render(first[slot]);
            Render(second[slot]);
            sampling=true;
            nextSample=elapsed3D.Elapsed.TotalSeconds+sampleInterval;
        }else{
            for(int i=0;i<drawCount;i++){
                SetScene(unchecked(scene+(uint)i*997u),iterations);
                Render(0);
            }
        }
        ((delegate* unmanaged[Stdcall]<nint,nint,void>)Slot(ctx,28))(ctx,events[slot]); // End
        ((delegate* unmanaged[Stdcall]<nint,void>)Slot(ctx,111))(ctx); // Flush
        ring[slot]=new(pair,sample,preheating);
        pending++;
        if(preheating)return;
        var v=report.Results;
        if(paced){
            if(sample)nextSample=Math.Max(nextSample,elapsed3D.Elapsed.TotalSeconds+.25);
            else v["dxPacedDrawsSent"]=v.GetValueOrDefault("dxPacedDrawsSent")+1;
        }
        v["dxQueueDepth"]=Math.Max(pending,v.GetValueOrDefault("dxQueueDepth"));
        v["dxMaxIterations"]=Math.Max(iterations,v.GetValueOrDefault("dxMaxIterations"));
        if(comparison is {IsCompleted:false})
            v["dxParallelBatches"]=v.GetValueOrDefault("dxParallelBatches")+1;
    }
    static void CopyRows(Mapped src,uint[] dest,int width,int height) {
        for(int y=0;y<height;y++)
            new ReadOnlySpan<uint>(src.Data+y*src.RowPitch,width).CopyTo(dest.AsSpan(y*width,width));
    }
    static Checked CompareCopy(uint scene,uint pose,uint[] a,uint[] b,int width,int height) {
        long start=Stopwatch.GetTimestamp();
        fixed(uint* left=a,right=b) {
            var c=Inspect(scene,(byte*)left,(uint)width*4,(byte*)right,(uint)width*4,width,height,pose);
            return new(c,Stopwatch.GetElapsedTime(start).TotalSeconds);
        }
    }
    void StartComparison(Pair pair) {
        uint[] a=pixelsA!, b=pixelsB!;
        int w=Width,h=Height;
        nint left=first[pair.Slot],right=second[pair.Slot];
        var l=Read(left,pair,false);
        try{CopyRows(l,a,w,h);}finally{Unmap(left);}
        var r=Read(right,pair,false);
        try{CopyRows(r,b,w,h);}finally{Unmap(right);}
        cpuSince=Stopwatch.GetTimestamp();
        cpuPair=pair;
        comparison=Task.Run(()=>CompareCopy(pair.Scene,pair.Pose,a,b,w,h));
    }

    // Return true if we used this poll's single submission before the CPU copy.
    bool PollGraphics(double pollStart,bool refill,int iterations) {
        var batch=ring[head];
        var pair=batch.Pair;
        int done=0;
        int hr=((delegate* unmanaged[Stdcall]<nint,nint,int*,uint,uint,int>)Slot(ctx,29))
            (ctx,events[head],&done,4,1); // GetData, DONOTFLUSH
        Check(hr,"Событие Direct3D");
        double latency=Stopwatch.GetElapsedTime(pair.Submitted).TotalSeconds;
        if(latency>=1.5){
            CheckDevice();
            throw new Stop("Direct3D 11 · Превышено время ожидания кадра. Нагрузка снята.",protection:true);
        }
        if(hr!=0||done==0)return false; // S_FALSE is pending, not completion
        if(batch.Sample&&comparison!=null)return false;
        double now=elapsed3D.Elapsed.TotalSeconds;
        double cost=Math.Min(latency,now-precedingEnd);
        precedingEnd=now;
        head=1-head;
        pending--;
        bool submitted=false;
        if(batch.Sample){
            sampling=false;
            // Both staging surfaces are complete. Keep the card busy during
            // both Map/copy operations (16 MiB per pair at 1080p). A draw-only
            // submission can reuse the retired EVENT but never the surfaces.
            if(refill&&now-pollStart<.05&&budget.Remaining==0&&budget.CanSubmit(pending,true)){
                drawCount=headroom?flow!.Batch:1;
                Dispatch(headroom?Math.Max(iterations,flow!.Iterations):iterations,false);
                submitted=true;
            }
            StartComparison(pair);
            pairSeconds=cost;
            // Keep at least one requested pair per second even on a
            // slow adapter. Fast adapters retain frequent preview frames.
            // Slow adapters spend more time drawing without readback.
            // Still request a full, independently rendered verification
            // pair at least every .75 s when the safety budget permits.
            sampleInterval=Math.Clamp(cost*5,.033,.75);
            nextSample=Math.Max(nextSample,now+Math.Max(0,sampleInterval-cost));
        }else{
            var v=report.Results;
            string key=batch.Warm?"dxWarmupDraws":"dxStressDraws";
            v[key]=v.GetValueOrDefault(key)+pair.Extra;
            // Driver-confirmed latency, never time between adjacent polls.
            flow!.Observe(latency,headroom);
            if(preheating){
                v["dxCalIterations"]=flow.Iterations;
                v["dxCalBatch"]=flow.Batch;
                v["dxCalLatencyMs"]=Math.Round(flow.Milliseconds,3);
            }
        }
        return submitted;
    }

    bool PollComparison(){
        PollSnapshot();
        if(comparison==null)return false;
        if(!comparison.IsCompleted){
            if(Stopwatch.GetElapsedTime(cpuSince).TotalSeconds>=1.5)
                throw new Stop("Direct3D 11 · Превышено время ожидания кадра. Нагрузка снята.",protection:true);
            return false;
        }
        var result=comparison.GetAwaiter().GetResult();
        comparison=null;
        if(!preheating){
            cpuCheck+=result.Seconds;
            report.Results["dxCpuCheckSec"]=Math.Round(cpuCheck,6);
        }
        if(result.Result.Errors!=0){
            var saving=RecordFailure(report,cpuPair.Scene,result.Result,pixelsA,pixelsB,EvidenceRoot,shared:true);
            if(saving!=null)snapshot=saving;
        }
        CheckDevice();
        if(result.Result.Errors==0&&Present!=null&&elapsed3D.Elapsed.TotalSeconds>=nextPreview) {
            preview??=new byte[PreviewSize*PreviewSize*4];
            fixed(uint* p=pixelsA){
                if(Ring)ExtractRing((byte*)p,(uint)Width*4,preview,Width,Height);
                else Extract((byte*)p,(uint)Width*4,preview,Width,Height);
            }
            Present(preview!);
            nextPreview=elapsed3D.Elapsed.TotalSeconds+1d/15;
        }
        if(preheating){
            // Preview the actual verified scene, without measured-frame,
            // FPS, minute-bin or utilization credit.
            var v=report.Results;
            v["dxCalPairs"]=v.GetValueOrDefault("dxCalPairs")+1;
            return true;
        }
        pairSeconds+=result.Seconds;
        report.Results["dxActiveSec"]=Math.Round(activeSeconds,6);
        CommitPair(cpuPair,Stopwatch.GetElapsedTime(cpuPair.Submitted).TotalSeconds);
        return true;
    }

    // Start with isolated draws. Only overlap after a bounded latency
    // measurement and an explicit full-duty grant with thermal headroom.
    // Retire all warm-up comparisons before measurement. Only draw-only
    // events explicitly tagged Warm can cross the timing boundary.
    bool carryReady;
    void BeginWindow(){
        preheating=carryReady=false;
        budget.RebaseClock();
        previousTick=precedingEnd=nextPreview=nextSample=pairSeconds=0;
        drawCount=1;
        elapsed3D.Restart();
    }
    internal bool Warmup(double duty,bool drain,bool allowBatch=false,bool allowPair=false) {
        if(!streamStarted){
            if(drain)return true;
            BeginStream();
            preheating=true;
        }
        if(!preheating)throw new InvalidOperationException();
        double now=elapsed3D.Elapsed.TotalSeconds;
        bool resting=duty==0;
        bool carry=drain&&allowPair&&duty==1&&report.CanSubmitGraphics!=null;
        bool clear=drain&&!carry;
        headroom=allowBatch&&!clear&&!resting;
        if(clear||resting)budget.Pause(now,pending>0);
        else budget.Advance(now,pending>0,duty,(Ring||report.Plan.DxOnly)&&(headroom||report.Plan.FixedFlow&&allowPair));
        bool overlap=!clear&&!resting&&(headroom||allowPair)&&duty==1&&flow!.Milliseconds is >0 and <=200&&budget.Remaining==0;
        bool submitted=pending>0&&PollGraphics(now,overlap,96);
        PollComparison();
        carryReady=carry&&!sampling&&comparison==null;
        if(submitted)return carryReady;
        if(clear&&StreamEmpty){
            if(report.CanSubmitGraphics==null)BeginWindow();
            else carryReady=true;
            return true;
        }
        drawCount=headroom?flow!.Batch:1;
        if(!clear&&!resting&&budget.CanSubmit(pending,overlap)&&elapsed3D.Elapsed.TotalSeconds-now<.05){
            // Preview pairs cost two draws. Use a single draw while the
            // governor is ramping, even if a preview is overdue.
            bool previewPair=!drain&&(report.CanSubmitGraphics==null||allowPair&&duty==1)&&Present!=null&&!sampling&&comparison==null&&now>=nextCalibrationPreview&&
                report.Results.GetValueOrDefault("dxWarmupDraws")>=3;
            if(previewPair)nextCalibrationPreview=now+.25;
            Dispatch(headroom?flow!.Iterations:96,previewPair);
        }
        else Thread.Sleep(1);
        return carryReady;
    }

    // One bounded poll. A verified result always returns to the engine before
    // issuing another command, so its FPS bin and checkpoint change together.
    internal RenderTick Pump(double duty,bool overlap,int iterations,bool drain,bool allowLoad=true) {
        if(preheating){
            if(!carryReady||sampling||comparison!=null)throw new InvalidOperationException();
            BeginWindow();
        }
        if(!streamStarted){
            if(drain)return new(false,true);
            BeginStream();
        }
        double now=elapsed3D.Elapsed.TotalSeconds;
        double span=now-previousTick;
        previousTick=now;
        var v=report.Results;
        if(!StreamEmpty)activeSeconds+=span;
        // Count each outstanding interval once, even with two events.
        // This is elapsed queue time, not measured GPU utilization.
        if(!drain&&pending>0){
            pendingSeconds+=span;
            v["dxPendingSec"]=Math.Round(pendingSeconds,6);
        }
        bool resting=duty==0;
        headroom=overlap&&allowLoad&&!drain&&!resting;
        if(drain||resting)budget.Pause(now,pending>0);
        else budget.Advance(now,pending>0,duty,(Ring||report.Plan.DxOnly)&&(headroom||report.Plan.FixedFlow&&overlap));
        if(comparison!=null&&Stopwatch.GetElapsedTime(cpuSince).TotalSeconds>=1.5)
            throw new Stop("Direct3D 11 · Сверка кадров не отвечает. Нагрузка снята.",protection:true);
        bool submitted=pending>0&&PollGraphics(now,!drain&&overlap&&duty==1,iterations);
        // A completed load-only event can leave the queue empty just as
        // the verifier returns a preview. Refill before processing that
        // preview. Never start a second readback or exceed the two events.
        // With full clearance keep a second slot ready when a CPU check
        // is about to finish. Never enqueue on a failed or draining pair.
        bool topUp=(Ring||report.Plan.DxOnly)&&headroom&&pending==1&&comparison is {IsCompletedSuccessfully:true}&&
            flow!.Milliseconds is >0 and <=100;
        if(!submitted&&!drain&&overlap&&duty==1&&(pending==0||topUp)&&comparison!=null&&
           (!comparison.IsCompleted||comparison.IsCompletedSuccessfully&&comparison.Result.Result.Errors==0)&&
           elapsed3D.Elapsed.TotalSeconds-now<.05&&budget.CanSubmit(pending,true)){
            drawCount=headroom?flow!.Batch:1;
            Dispatch(headroom?Math.Max(iterations,flow!.Iterations):iterations,false);
            submitted=true;
        }
        if(submitted)budgetPause=false;
        if(PollComparison()){
            if(drain&&StreamEmpty)EndStream();
            return new(true,StreamEmpty,pairSeconds);
        }
        if(drain&&StreamEmpty){
            EndStream();
            return new(false,true);
        }
        // After a slow driver call return to the sensor loop first.
        if(submitted||elapsed3D.Elapsed.TotalSeconds-now>.05)return new(false,StreamEmpty);
        // A protective ceiling restricts queue depth and batch size.
        // Leave verification eligible even during a prolonged limit.
        drawCount=headroom?flow!.Batch:1;
        if(headroom)iterations=Math.Max(iterations,flow!.Iterations);
        bool paced=report.CanSubmitGraphics!=null&&!overlap&&duty is >0 and <1;
        if(!drain&&report.CanSubmitGraphics!=null&&(resting||report.SingleDraw))
            nextSample=Math.Max(nextSample,now+.20);
        var job=budget.Choose(pending,overlap,paced,sampling||comparison!=null,now>=nextSample,report.SingleDraw);
        if(!drain&&!resting&&job!=RenderJob.Wait){
            budgetPause=false;
            bool pair=job==RenderJob.Pair;
            if(report.SingleDraw||paced&&!pair){drawCount=1;iterations=96;}
            Dispatch(iterations,pair,paced);
        }else{
            bool idle=StreamEmpty;
            if(idle&&!drain&&!budgetPause&&budget.Remaining>0){
                budgetPause=true;
                v["dxPauseEvents"]=v.GetValueOrDefault("dxPauseEvents")+1;
            }
            long sleepStart=Stopwatch.GetTimestamp();
            // Only poll again after yielding. Never delay a safety poll for
            // a complete GPU batch, nor wait synchronously for CPU pixels.
            if(paced&&pending==0&&budget.ShortWait(duty))Thread.Yield();
            else Thread.Sleep(idle?Math.Clamp((int)(budget.Remaining*1000),1,8):1);
            if(!drain){
                var elapsed=Stopwatch.GetElapsedTime(sleepStart).TotalSeconds;
                // Separate waits with GPU work pending from sleeps with no
                // graphics command outstanding. Preserve legacy idle totals.
                string key=pending>0?"dxQueuedPollSec":resting?"dxProtectSleepSec":
                    budget.Remaining>0?"dxBudgetSleepSec":"dxVerifierSleepSec";
                v[key]=v.GetValueOrDefault(key)+elapsed;
                if(idle)v["dxSleepSec"]=v.GetValueOrDefault("dxSleepSec")+elapsed;
                if(pending==0){
                    v["dxNoWorkSleepSec"]=v.GetValueOrDefault("dxNoWorkSleepSec")+elapsed;
                    if(!resting&&budget.Remaining>0)
                        v["dxBudgetOvershootSec"]=v.GetValueOrDefault("dxBudgetOvershootSec")+Math.Max(0,elapsed-budget.Remaining);
                    if(duty==1)v["dxFullSleepSec"]=v.GetValueOrDefault("dxFullSleepSec")+elapsed;
                }
            }
        }
        return new(false,StreamEmpty);
    }
}
