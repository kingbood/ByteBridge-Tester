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
        delayed.SetException(new InvalidDataException("intentional verifier failure"));
        try{
            Pump(1,true,96,false);
            throw new InvalidOperationException("lost verifier failure");
        }catch(InvalidDataException e) when(e.Message=="intentional verifier failure"&&frame==0){}
    }
}
