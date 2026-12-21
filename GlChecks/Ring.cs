namespace ByteBridge;
internal sealed unsafe partial class GlFlight {
    // Inject into readback only, then exercise the actual owner-thread
    // counters and continuation after a bad warm-up and a measured pair.
    internal void CheckContinuation(){
        var v=report.Results;
        v["glProbePairs"]=0;
        for(int i=0;i<3;i++){
            Submit(clock.Elapsed.TotalSeconds,true,96);
            var pair=jobs.Dequeue();
            Fetch(0,left);Fetch(1,right);DeleteSync(pair.Fence);
            if(i<2)right[0]^=1;
            checkedScene=pair.Id;
            checkStart=clock.Elapsed.TotalSeconds;
            check=Task.FromResult(Inspect(pair));
            var tick=Tick(0,false,96,true,i==0,false,false);
            int errors=Math.Min(i+1,2);
            if(!tick.Empty||tick.Verified!=(i>0)||v["glProbePairs"]!=1||
                v["dxFrames"]!=i||v["sceneFrames"]!=i*2||v["dxPixels"]!=i*w*h||
                report.Errors!=errors||v["dxErrors"]!=errors||v["dxPairMismatch"]!=errors||
                v["dxRuleMismatch"]!=errors||!report.Facts["OpenGL · первое расхождение"].StartsWith("Сцена 1,"))
                throw new Exception("OpenGL mismatch credit or continuation");
        }
        report.Finish("diagnostic","checked");
        if(report.State!="fault")throw new Exception("OpenGL error certified");
    }

    public void CheckRing(string? path){
        var watch=System.Diagnostics.Stopwatch.StartNew();
        var seeds=RingScene.Seeds();
        if(seeds.Length!=730*4||Math.Abs(seeds[0]-3.6922922f)>1e-6f)
            throw new Exception("Reference strand seed changed");
        for(int i=0;i<32;i++){
            Submit(i*.25,true,96);
            var pair=jobs.Dequeue();
            Fetch(0,left);Fetch(1,right);DeleteSync(pair.Fence);
            var actual=Inspect(pair);
            if(path!=null&&i%2==0){
                fixed(uint* data=left)DirectXStress.ExtractRing((byte*)data,(uint)w*4,preview,w,h);
                File.WriteAllBytes(Path.Combine(path,$"ring-{i}.bgra"),preview);
            }
            if(actual.Errors!=0)Console.WriteLine($"frame {i} errors {actual.Errors}, {actual.Different} mismatches, rule {actual.RuleA}, at {actual.First%w},{actual.First/w}");
            else{
                right[0]^=1;
                if(Inspect(pair).Errors!=1)throw new Exception("Background mismatch missed");
                int k=Array.FindIndex(left,x=>(x&0x80000000u)!=0);
                if(k<0)throw new Exception("No ring");
                right[k]=left[k]^=0x01000000u;
                if(Inspect(pair).Errors!=2)throw new Exception("Identical tag error missed");
            }
            if(actual.Errors!=0)Environment.ExitCode=1;
        }
        Console.WriteLine($"GPU ring cycle sampled in {watch.Elapsed.TotalSeconds:F2}s");
    }
}
