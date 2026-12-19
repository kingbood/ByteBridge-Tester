namespace ByteBridge;

// Compiled only by WarpChecks. The shipping tester must select the requested
// physical adapter and must never fall back to a software renderer.
internal sealed unsafe partial class DirectXStress {
    internal DirectXStress(Report report) {
        this.report=report;
        Width=report.Plan.Width;
        Height=report.Plan.Height;
        const uint warp=5; // D3D_DRIVER_TYPE_WARP
        uint level=0xb000;
        nint d=0,c=0;
        try {
            int hr=D3D11CreateDevice(0,warp,0,0,&level,1,7,&d,null,&c);
            device=d;
            ctx=c;
            Check(hr,"WARP FL 11.0");
            Prepare();
        } catch {Dispose();throw;}
    }
}

internal sealed unsafe partial class DirectXStress {
    // Let a pair finish without filling the second slot. With full approval
    // the very next event must precede CPU verification. During a drain the
    // same event must leave the queue empty, irrespective of approval.
    internal void VerifyRefill(bool drain){
        Pump(1,true,96,false);
        if(pending!=1||!sampling)throw new InvalidOperationException("expected one queued pair");
        int ready=0;
        while(true){
            int hr=((delegate* unmanaged[Stdcall]<nint,nint,int*,uint,uint,int>)Slot(ctx,29))
                (ctx,events[head],&ready,4,1);
            Check(hr,"WARP readiness");
            if(hr==0&&ready!=0)break;
            if(elapsed3D.Elapsed.TotalSeconds>=1.5)throw new TimeoutException("WARP pair timeout");
            Thread.Sleep(1);
        }
        Pump(1,true,96,drain);
        if(sampling||cpuSince==0||pending!=(drain?0:1)||
           !drain&&(ring[head].Sample||ring[head].Pair.Submitted>cpuSince))
            throw new InvalidOperationException("incorrect submission before CPU verification");
        while(!Pump(1,false,96,true).Empty){}
        if(frame!=1||report.Results.GetValueOrDefault("dxStressDraws")!=(drain?0:1))
            throw new InvalidOperationException("incorrect checked-pair or independent-draw count");
    }

    internal void VerifyRest(){
        for(int i=0;i<8;i++)Warmup(0,false,false);
        if(pending!=0||drawScene!=0)throw new InvalidOperationException("warmup dispatch during rest");
        while(!Warmup(0,true,false)){}
        Pump(1,true,96,false);
        if(pending!=1)throw new InvalidOperationException("missing pair before rest");
        while(!Pump(0,false,96,false).Empty){}
        for(int i=0;i<5;i++)Pump(0,false,96,false);
        if(report.Results.GetValueOrDefault("dxProtectSleepSec")<=0||report.Results.GetValueOrDefault("dxFullSleepSec")!=0)throw new InvalidOperationException("rest accounting");
        if(frame!=1||pending!=0||drawScene!=0)throw new InvalidOperationException("submission or skipped pair at rest");
        while(!Pump(1,false,96,true).Empty){}
    }

    internal void VerifyWarmupDrain(){
        // Full budget without permission for additional work stays serial.
        for(int i=0;i<6;i++) {
            Warmup(1,false,false);
            if(pending>1)throw new InvalidOperationException("warmup ignored headroom");
        }
        for(int i=0;i<50;i++){
            Warmup(1,false,true);
            if(pending>2)throw new InvalidOperationException("warmup exceeded event limit");
        }
        uint issued=drawScene;
        while(!Warmup(1,true,true)){}
        if(drawScene!=issued||!StreamEmpty||frame!=0||report.Results.ContainsKey("dxFrames"))
            throw new InvalidOperationException("warmup crossed the drain boundary");
    }

    // Replace the CPU task only in this isolated software fixture. Keep it
    // pending until a real load-only D3D11 batch has completed. Then ensure
    // the owner propagates a verifier exception before granting any credit.
    internal void BlockedVerifier(){
        BeginStream();
        var delayed=new TaskCompletionSource<Checked>(TaskCreationOptions.RunContinuationsAsynchronously);
        cpuSince=System.Diagnostics.Stopwatch.GetTimestamp();
        comparison=delayed.Task;
        while(report.Results.GetValueOrDefault("dxStressDraws")==0){
            if(Pump(1,true,96,false).Verified||pending>2||frame!=0)
                throw new InvalidOperationException("credited unverified work");
        }
        if(!(report.Results.GetValueOrDefault("dxParallelBatches")>0))
            throw new InvalidOperationException("no GPU submission during verification");
        if(report.Results.GetValueOrDefault("dxNoWorkSleepSec")!=0)throw new InvalidOperationException("full queue paused for verifier");
        delayed.SetException(new InvalidDataException("intentional verifier failure"));
        try{
            Pump(1,true,96,false);
            throw new InvalidOperationException("lost verifier failure");
        }catch(InvalidDataException e) when(e.Message=="intentional verifier failure"&&frame==0){}
    }
}
