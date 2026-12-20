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
    readonly Queue<Job> jobs=new();
    readonly record struct Job(nint Fence,uint Id,uint Pose,bool Pair,double Start);
    Task<DirectXStress.Comparison>? check;
    double checkStart,pairLatency,start=-1,window,previousPreview=-1,nextPair;
    int previousFrames;
    uint id,program;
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
        fixed(uint* buf=pbo)GenBuffers(2,buf);
        foreach(uint name in pbo){
            BindBuffer(Pack,name);
            BufferData(Pack,bytes,0,0x88E1);
        }
        Check();
        foreach(string key in new[]{"dxFrames","dxPixels","dxErrors","dxStressDraws","sceneFrames"})r.Results[key]=0;
        r.Results["dxFlightVersion"]=1;
        r.Results["glEngine"]=1;
    }
    void Submit(double now,bool pair,int iterations){
        var pose=DirectXStress.FlightPose(now);
        Uniform1ui(uFrame,++id);
        Uniform1ui(uPose,pose);
        Uniform1f(uPhase,(float)(now%8*Math.Tau/8));
        Uniform1ui(uWork,(uint)Math.Clamp(iterations,96,576));
        for(int i=0;i<(pair?2:1);i++){
            Clear(0x0100);
            DrawArrays(4,0,3+(6144+12800+2400)*6);
            if(pair){
                BindBuffer(Pack,pbo[i]);
                ReadPixels(0,0,w,h,0x8D99,0x1401,0);
            }
        }
        nint fence=FenceSync(0x9117,0);
        Flush();Check();
        if(fence==0)throw new Stop("Нет подтверждения OpenGL.",protection:true);
        jobs.Enqueue(new(fence,id,pose,pair,now));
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
        Tick(duty,overlap,96,drain,true);
        return drain&&Empty;
    }
    internal RenderTick Pump(double duty,bool overlap,int iterations,bool drain,bool extra)=>
        Tick(duty,overlap,iterations,drain,false);
    RenderTick Tick(double duty,bool overlap,int iterations,bool drain,bool warm){
        var v=report.Results;
        double now=clock.Elapsed.TotalSeconds;
        if(!warm&&start<0)start=window=now;
        bool off=drain||duty<=0;
        budget.Advance(now,jobs.Count>0,off?1:duty,!off&&overlap&&duty==1);
        bool verified=false,submitted=false;
        if(jobs.TryPeek(out var job)){
            uint state=ClientWaitSync(job.Fence,0,0);
            if(state==0x911D||now-job.Start>=1.5)throw new Stop("OpenGL не отвечает. Нагрузка снята.",protection:true);
            if(state is 0x911A or 0x911C){
                DeleteSync(job.Fence);jobs.Dequeue();
                if(job.Pair){
                    if(!off&&overlap&&duty==1&&jobs.Count==0&&budget.CanSubmit(0,true)){
                        Submit(now,false,iterations);submitted=true;
                    }
                    Fetch(0,left);Fetch(1,right);
                    pairLatency=clock.Elapsed.TotalSeconds-job.Start;
                    checkStart=clock.Elapsed.TotalSeconds;
                    check=Task.Run(()=>Inspect(job));
                }else if(!warm)v["dxStressDraws"]++;
            }
        }
        if(check!=null){
            if(now-checkStart>=1.5)throw new Stop("Сверка OpenGL не отвечает.",protection:true);
            if(check.IsCompleted){
                var result=check.GetAwaiter().GetResult();
                check=null;sampling=false;
                if(result.Errors!=0){
                    v["dxErrors"]+=result.Errors;
                    v["dxPairMismatch"]=result.Different;
                    v["dxRuleMismatch"]=result.InvalidEither;
                    report.AssertCorrect(result.Errors,"OpenGL · ");
                }
                if(now-previousPreview>=.08){
                    fixed(uint* a=left)DirectXStress.Extract((byte*)a,(uint)w*4,preview,w,h);
                    present(preview);
                    previousPreview=now;
                }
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
        if(!submitted&&!off&&jobs.Count<2&&budget.CanSubmit(jobs.Count,overlap&&duty==1)&&clock.Elapsed.TotalSeconds-now<.05){
            bool pair=!sampling&&now>=nextPair;
            if(pair||overlap){
                Submit(clock.Elapsed.TotalSeconds,pair,iterations);submitted=true;
                v["dxQueueDepth"]=Math.Max(v.GetValueOrDefault("dxQueueDepth"),jobs.Count);
            }
        }
        if(!submitted&&!verified&&(!drain||!Empty)){
            long before=Stopwatch.GetTimestamp();
            Thread.Sleep(1);
            if(!warm&&!drain){
                double dt=Stopwatch.GetElapsedTime(before).TotalSeconds;
                if(jobs.Count!=0)v["dxQueuedPollSec"]+=dt;
                else{
                    v["dxNoWorkSleepSec"]+=dt;
                    v[off?"dxProtectSleepSec":budget.Remaining>0?"dxBudgetSleepSec":"dxVerifierSleepSec"]+=dt;
                    if(duty==1)v["dxFullSleepSec"]+=dt;
                }
            }
        }
        return new(verified,Empty,pairLatency);
    }
}
