using System.Diagnostics;
using System.Text;
namespace ByteBridge;

// The owning WGL context is private and destroyed with all its resources
// after this pass. No calls to GL outside the worker thread.
internal sealed unsafe partial class GlFlight {
    const uint Fbo=0x8D40, Rbo=0x8D41, Pack=0x88EB;
    readonly Report report;
    readonly int w,h,bytes;
    readonly Action<byte[]> present;
    readonly byte[] preview;
    readonly uint[] pbo=new uint[2],left,right;
    readonly Stopwatch clock=Stopwatch.StartNew();
    readonly RenderBudget budget=new();
    readonly FlowCalibration flow;
    readonly Queue<Job> jobs=new();
    readonly record struct Job(nint Fence,uint Id,uint Pose,bool Pair,double Start,bool Warm);
    Task<DirectXStress.Comparison>? check;
    double checkStart,pairLatency,start=-1,window,previousPreview=-1,nextPair;
    int previousFrames;
    uint id,program,checkedScene;
    int uFrame,uPose,uPhase,uWork;
    bool sampling;
    void Check(){
        uint code=GetError();
        if(code!=0)throw new Stop($"Ошибка драйвера OpenGL 0x{code:X}. Нагрузка снята.",protection:true);
    }
    void Shader(uint kind,string source){
        uint shader=CreateShader(kind);
        fixed(byte* ptr=Encoding.UTF8.GetBytes(source+"\0")){
            byte* src=ptr;
            ShaderSource(shader,1,&src,null);
        }
        CompileShader(shader);
        int ok=0;
        GetShaderiv(shader,0x8B81,&ok);
        if(ok!=1){
            byte* log=stackalloc byte[512];int length=0;
            GetShaderInfoLog(shader,512,&length,log);
            throw new Stop("Драйвер не собрал шейдер Flight · "+Encoding.UTF8.GetString(log,length));
        }
        AttachShader(program,shader);
    }
    int Location(string name){
        fixed(byte* ptr=Encoding.ASCII.GetBytes(name+"\0")){
            int location=GetUniformLocation(program,ptr);
            return location<0?throw new Stop("Не найден параметр OpenGL "+name):location;
        }
    }
    void Surface(uint format,uint attachment){
        uint buffer;
        GenRenderbuffers(1,&buffer);
        BindRenderbuffer(Rbo,buffer);
        RenderbufferStorage(Rbo,format,w,h);
        FramebufferRenderbuffer(Fbo,attachment,Rbo,buffer);
    }
    internal GlFlight(Report r,Func<string,nint> get,Action<byte[]> show,int size){
        report=r;present=show;preview=new byte[size*size*4];
        flow=new FlowCalibration(r.Plan.SelectedMode);
        w=r.Plan.Width;h=r.Plan.Height;bytes=checked(w*h*4);
        left=new uint[w*h];right=new uint[w*h];
        Bind(get);
        uint vao,fb;
        GenVertexArrays(1,&vao);BindVertexArray(vao);
        GenFramebuffers(1,&fb);BindFramebuffer(Fbo,fb);
        Surface(0x8D7C,0x8CE0); // RGBA8UI
        Surface(0x81A6,0x8D00); // DEPTH_COMPONENT24
        if(CheckFramebufferStatus(Fbo)!=0x8CD5)throw new Stop("Недоступен буфер изображения OpenGL.");
        Viewport(0,0,w,h);Enable(0x0B71);
        program=CreateProgram();
        Shader(0x8B31,Vertex);Shader(0x8B30,Fragment);
        LinkProgram(program);
        int ok=0;
        GetProgramiv(program,0x8B82,&ok);
        if(ok!=1)throw new Stop("Драйвер не связал шейдеры OpenGL.");
        UseProgram(program);
        uFrame=Location("frame");uPose=Location("pose");uPhase=Location("clockPhase");uWork=Location("workIterations");
        // The only std140 block defaults to binding 0.
        uint table;
        var seeds=RingScene.Seeds();
        GenBuffers(1,&table);
        BindBuffer(0x8A11,table);
        fixed(float* ptr=seeds)BufferData(0x8A11,seeds.Length*4,(nint)ptr,0x88E4);
        BindBufferBase(0x8A11,0,table);
        fixed(uint* buf=pbo)GenBuffers(2,buf);
        foreach(uint name in pbo){
            BindBuffer(Pack,name);
            BufferData(Pack,bytes,0,0x88E1);
        }
        Check();
        foreach(string key in new[]{"dxFrames","dxPixels","dxErrors","dxStressDraws","sceneFrames"})r.Results[key]=0;
        r.Results["dxFlightVersion"]=2;
        r.Results["glEngine"]=1;
    }
    void Submit(double now,bool pair,int iterations){
        float phase=(float)(now%8*Math.Tau/8);
        var pose=RingScene.Pose(phase);
        Uniform1ui(uFrame,++id);
        Uniform1ui(uPose,pose);
        Uniform1f(uPhase,phase);
        Uniform1ui(uWork,(uint)Math.Clamp(iterations,96,576));
        for(int i=0;i<(pair?2:1);i++){
            Clear(0x0100);
            DrawArrays(5,0,RingScene.Vertices);
            if(pair){
                BindBuffer(Pack,pbo[i]);
                ReadPixels(0,0,w,h,0x8D99,0x1401,0);
            }
        }
        nint fence=FenceSync(0x9117,0);
        Flush();Check();
        if(fence==0)throw new Stop("Нет подтверждения OpenGL.",protection:true);
        jobs.Enqueue(new(fence,id,pose,pair,now,start<0));
        if(pair){sampling=true;nextPair=now+.10;}
    }
    void Fetch(int index,uint[] data){
        BindBuffer(Pack,pbo[index]);
        fixed(uint* dest=data)GetBufferSubData(Pack,0,bytes,dest);
        Check();
    }
    DirectXStress.Comparison Inspect(Job job){
        fixed(uint* a=left,b=right)
            return DirectXStress.Inspect(job.Id,(byte*)a,(uint)w*4,(byte*)b,(uint)w*4,w,h,job.Pose);
    }
    bool Empty=>jobs.Count==0&&check==null;
    internal bool Warmup(double duty,bool drain,bool extra,bool overlap){
        bool carry=drain&&overlap&&duty==1&&report.CanSubmitGraphics!=null;
        Tick(duty,overlap,96,drain&&!carry,true,extra,carry);
        return drain&&(Empty||carry&&!sampling&&check==null);
    }
    internal RenderTick Pump(double duty,bool overlap,int iterations,bool drain,bool extra)=>
        Tick(duty,overlap,iterations,drain,false,extra);
    RenderTick Tick(double duty,bool overlap,int iterations,bool drain,bool warm,bool extra,bool carry=false){
        var v=report.Results;
        double now=clock.Elapsed.TotalSeconds;
        if(!warm&&start<0){start=window=now;nextPair=0;}
        bool off=drain||duty<=0;
        bool full=!off&&overlap&&duty==1;
        bool headroom=full&&extra;
        bool paced=!warm&&report.CanSubmitGraphics!=null&&!overlap&&duty is >0 and <1;
        if(!warm&&!drain&&report.CanSubmitGraphics!=null&&(off||report.SingleDraw))
            nextPair=Math.Max(nextPair,now+.20);
        if(off)budget.Pause(now,jobs.Count>0);
        else budget.Advance(now,jobs.Count>0,duty,full);
        bool verified=false,submitted=false;
        void Issue(bool pair){
            // A warm-up preview must not double the first job after a hold.
            if(carry||warm&&!full||report.SingleDraw)pair=false;
            if(report.CanSubmitGraphics?.Invoke()==false)return;
            int work=report.SingleDraw||paced&&!pair?96:headroom?Math.Max(iterations,flow.Iterations):iterations;
            Submit(clock.Elapsed.TotalSeconds,pair,work);
            submitted=true;
            if(warm)return;
            if(paced){
                if(pair)nextPair=Math.Max(nextPair,now+.25);
                else v["dxPacedDrawsSent"]=v.GetValueOrDefault("dxPacedDrawsSent")+1;
            }
            v["dxQueueDepth"]=Math.Max(v.GetValueOrDefault("dxQueueDepth"),jobs.Count);
            v["dxMaxIterations"]=Math.Max(v.GetValueOrDefault("dxMaxIterations"),work);
            if(check is {IsCompleted:false})v["dxParallelBatches"]=v.GetValueOrDefault("dxParallelBatches")+1;
        }
        if(jobs.TryPeek(out var job)){
            // Windows Thread.Sleep(1) can last a full scheduler quantum.
            // If both slots are full, wake directly on the oldest fence.
            // Otherwise poll without waiting so we can fill the free slot.
            bool wait=!budget.CanSubmit(jobs.Count,full)&&check?.IsCompleted!=true;
            uint state=ClientWaitSync(job.Fence,0,wait?1_000_000UL:0UL);
            double polled=clock.Elapsed.TotalSeconds;
            if(wait&&!warm&&!drain)v["dxQueuedPollSec"]+=polled-now;
            if(state==0x911D||polled-job.Start>=1.5)throw new Stop("OpenGL не отвечает. Нагрузка снята.",protection:true);
            if(state is 0x911A or 0x911C){
                DeleteSync(job.Fence);jobs.Dequeue();
                if(job.Pair){
                    // Retired pair frees a slot, even if a draw-only fence
                    // remains. Keep that slot working throughout both copies.
                    if(full&&polled-now<.05&&budget.CanSubmit(jobs.Count,true))Issue(false);
                    Fetch(0,left);Fetch(1,right);
                    pairLatency=clock.Elapsed.TotalSeconds-job.Start;
                    if(pairLatency>=1.5)throw new Stop("Чтение OpenGL не отвечает.",protection:true);
                    // Bound expensive readbacks on slow GPUs, never dropping
                    // verification in favour of unverified FPS.
                    if(full||paced)nextPair=Math.Max(nextPair,job.Start+Math.Clamp(pairLatency*5,warm||paced?.25:.10,.75));
                    checkStart=clock.Elapsed.TotalSeconds;
                    checkedScene=job.Id;
                    check=Task.Run(()=>Inspect(job));
                }else{
                    flow.Observe(polled-job.Start,headroom);
                    if(!job.Warm)v["dxStressDraws"]++;
                }
            }
        }
        if(check!=null){
            if(clock.Elapsed.TotalSeconds-checkStart>=1.5)throw new Stop("Сверка OpenGL не отвечает.",protection:true);
            if(check.IsCompleted){
                var result=check.GetAwaiter().GetResult();
                check=null;sampling=false;
                if(result.Errors!=0){
                    DirectXStress.CountMismatch(report,result);
                    if(!report.Facts.ContainsKey("OpenGL · первое расхождение"))
                        report.Field("OpenGL · первое расхождение",$"Сцена {checkedScene}, точка ({result.First%w}, {result.First/w})");
                }
                // A mismatch is a result, not a driver failure. Refill
                // after recording it and count the completed comparison.
                if(!submitted&&full&&budget.CanSubmit(jobs.Count,true)&&clock.Elapsed.TotalSeconds-now<.05)
                    Issue(clock.Elapsed.TotalSeconds>=nextPair);
                if(result.Errors==0&&now-previousPreview>=.08){
                    fixed(uint* a=left)DirectXStress.ExtractRing((byte*)a,(uint)w*4,preview,w,h);
                    present(preview);
                    previousPreview=now;
                }
                if(warm&&v.ContainsKey("glProbePairs"))v["glProbePairs"]++;
                if(!warm){
                    verified=true;
                    v["dxFrames"]++;
                    v["dxPixels"]+=w*h;
                    v["sceneFrames"]+=2;
                    v["sceneElapsed"]=now-start;
                    v["sceneAvg"]=v["sceneFrames"]/Math.Max(.001,now-start);
                    if(now-window>=1){
                        double fps=(v["sceneFrames"]-previousFrames)/(now-window);
                        v["sceneFps"]=fps;
                        v["sceneMin"]=Math.Min(v.GetValueOrDefault("sceneMin",fps),fps);
                        v["sceneMax"]=Math.Max(v.GetValueOrDefault("sceneMax"),fps);
                        previousFrames=(int)v["sceneFrames"];window=now;
                    }
                }
            }
        }
        if(!submitted&&!off&&clock.Elapsed.TotalSeconds-now<.05){
            var next=budget.Choose(jobs.Count,full,paced,sampling,clock.Elapsed.TotalSeconds>=nextPair,report.SingleDraw);
            if(next!=RenderJob.Wait)Issue(next==RenderJob.Pair);
        }
        // On a slow driver poll with fresh clearance, return to the
        // supervisor immediately. Only a mandatory thermal wait can outlive a new full grant.
        if((!full||budget.Remaining>0)&&!submitted&&!verified&&jobs.Count==0&&(!drain||!Empty)){
            long before=Stopwatch.GetTimestamp();
            if(paced&&budget.ShortWait(duty))Thread.Yield();
            else Thread.Sleep(1);
            if(!warm&&!drain){
                double dt=Stopwatch.GetElapsedTime(before).TotalSeconds;
                v["dxNoWorkSleepSec"]+=dt;
                v["dxSleepSec"]=v.GetValueOrDefault("dxSleepSec")+dt;
                v[off?"dxProtectSleepSec":budget.Remaining>0?"dxBudgetSleepSec":"dxVerifierSleepSec"]+=dt;
                if(!off&&budget.Remaining>0)
                    v["dxBudgetOvershootSec"]=v.GetValueOrDefault("dxBudgetOvershootSec")+Math.Max(0,dt-budget.Remaining);
                if(duty==1)v["dxFullSleepSec"]+=dt;
            }
        }
        return new(verified,Empty,pairLatency);
    }
}
