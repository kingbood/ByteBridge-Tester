using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace ByteBridge;

// Single-worker D3D11. Each engine step retires one checked pair, with at
// most one further pair in flight. The engine owns pacing and limits. The
// supervisor still enforces a deadline if a native driver call never returns.
internal sealed unsafe partial class DirectXStress : IDisposable {
    Report report;
    // Called after identification and preflight, before any work is queued.
    // The device owner remains on the same thread for the entire pass.
    internal void UseRenderReport(Report target){
        if(streamStarted||target.Plan.Width!=Width||!(target.Plan.DxOnly||target.Plan==report.Plan&&Ring))
            throw new InvalidOperationException();
        bool prepare=target.Plan.FixedFlow&&!Ring;
        report=target;
        if(prepare)PrepareMaterial();
    }
    internal void ResumeBenchmark(Report parent){
        if(!StreamEmpty)throw new Stop("Не завершилась сверка кадров DirectX.");
        EndStream();
        BindSurface(false);
        report=parent;
    }
    readonly List<nint> resources=[];
    nint device,ctx,target,color,depth,constants;
    readonly nint[] first=new nint[2],second=new nint[2];
    nint referenceVs,referencePs,flowVs,flowPs;
    bool flowBound;
    PairWindow? queue;
    internal bool Pipeline {get;set;}
    double mapWait,cpuCheck;
    long stepStart;
    uint frame;
    internal int ExtraDraws {get;set;}
    double activeSeconds;
    readonly Stopwatch elapsed3D=new();
    readonly Stopwatch animationClock=new();
    double window;
    uint previous;
    void Timing() {
        var v=report.Results;
        double now=elapsed3D.Elapsed.TotalSeconds+(report.Resume?.Values.GetValueOrDefault("sceneElapsed")??0);
        v["sceneFrames"]=frame*2d;
        v["sceneElapsed"]=now;
        v["sceneAvg"]=frame*2d/Math.Max(now,1e-6);
        if(now-window<.5)return;
        double fps=2d*(frame-previous)/(now-window);
        v["sceneFps"]=fps;
        v["sceneMin"]=Math.Min(v.GetValueOrDefault("sceneMin",fps),fps);
        v["sceneMax"]=Math.Max(v.GetValueOrDefault("sceneMax",fps),fps);
        v["sceneMs"]=1000/fps;
        previous=frame; window=now;
    }

    public DirectXStress(Report report,uint vendor,int? bus,string? pci,long? luid=null,bool telemetryOnly=false) {
        this.report=report;
        Width=report.Plan.Width;Height=report.Plan.Height;
        try {
            nint adapter=SelectAdapter(vendor,bus,pci,luid);
            try {
                uint level=0xb000; // D3D_FEATURE_LEVEL_11_0
                nint d=0,c=0;
                int hr=D3D11CreateDevice(adapter,0,0,0,&level,1,7,&d,null,&c);
                device=d; ctx=c;
                Check(hr,"Создание устройства FL 11.0");
                ConfirmDevice();
            } finally { Release(adapter); }
            if(telemetryOnly)return;
            Prepare();
            report.Field("Direct3D",$"11 · FL 11.0 · 3D-тор · {Width} × {Height} · двойной рендер вне экрана");
            report.Field("Версия тестера",typeof(DirectXStress).Assembly.GetName().Version?.ToString(3));
            if(report.Plan.DxProbe){
                report.Field("Direct3D · сетка","Тор 128 × 48 · замкнутые индексы по двум осям");
            }
            report.Results["dxWidth"]=Width;
            report.Results["dxHeight"]=Height;
        } catch(Exception e) when(e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException) {
            Dispose();
            throw new Stop("Direct3D 11 · Недоступны системные библиотеки D3D11, DXGI или D3DCompiler 47.");
        } catch { Dispose(); throw; }
    }

    internal Action<byte[]>? Present {get;set;}
    internal int PreviewSize {get;set;}=320;
    byte[]? preview;
    double nextPreview;
    internal static void Extract(byte* src,uint pitch,byte[] buffer,int Width=640,int Height=360) {
        int size=buffer.Length==640*640*4?640:320;
        if(Width<=0||Height<=0||pitch<Width*4||buffer.Length!=size*size*4)throw new ArgumentException();
        fixed(byte* bytes=buffer) {
            uint* dest=(uint*)bytes;
            for(int y=0;y<size;y++) {
                uint* row=(uint*)(src+((y+size/16)*Height/(size*9/8))*pitch);
                for(int x=0;x<size;x++) {
                    uint c=row[(x+size/2)*Width/(size*2)];
                    *dest++=(c&0x80000000)==0?0u:
                        0xff000000u|((c&255u)<<16)|(c&0xff00u)|((c>>16)&255u);
                }
            }
        }
    }
    // Average only verified colours. The central square uses the entire
    // target height so the projected outer fibres do not hit the old crop.
    internal static void ExtractRing(byte* src,uint pitch,byte[] buffer,int width,int height) {
        int size=buffer.Length==640*640*4?640:320;
        if(width<height||height<1||pitch<width*4||buffer.Length!=size*size*4)throw new ArgumentException();
        int taps=Math.Clamp((int)Math.Round((double)height/size),1,3);
        Span<int> index=stackalloc int[size*taps];
        for(int i=0;i<index.Length;i++)index[i]=(2*i+1)*height/(2*index.Length);
        int start=(width-height)/2;
        fixed(byte* bytes=buffer){
            uint* dest=(uint*)bytes;
            for(int y=0;y<size;y++)for(int x=0;x<size;x++){
                uint count=0,r=0,g=0,b=0;
                for(int j=0;j<taps;j++){
                    uint* row=(uint*)(src+index[y*taps+j]*pitch)+start;
                    for(int i=0;i<taps;i++){
                        uint c=row[index[x*taps+i]];
                        if((c&0x80000000u)==0)continue;
                        count++;r+=c&255;g+=(c>>8)&255;b+=(c>>16)&255;
                    }
                }
                *dest++=count==0?0:((count*255/(uint)(taps*taps))<<24)|((r/count)<<16)|((g/count)<<8)|(b/count);
            }
        }
    }

    public double Step(int iterations){
        if(queue==null){
            frame=previous=checked((uint)report.Results.GetValueOrDefault("dxFrames"));
            window=report.Results.GetValueOrDefault("sceneElapsed");
            activeSeconds=report.Results.GetValueOrDefault("dxActiveSec");
            mapWait=report.Results.GetValueOrDefault("dxMapWaitSec");
            cpuCheck=report.Results.GetValueOrDefault("dxCpuCheckSec");
            queue=new PairWindow(frame,Submit,Retire);
        }
        elapsed3D.Start();
        stepStart=Stopwatch.GetTimestamp();
        bool overlap=Pipeline&&!report.Plan.DxProbe;
        queue.Step(iterations,Math.Clamp(ExtraDraws,0,32),overlap);
        if(overlap)report.Results["dxOverlapPairs"]=report.Results.GetValueOrDefault("dxOverlapPairs")+1;
        report.Results["dxQueueDepth"]=Math.Max(report.Results.GetValueOrDefault("dxQueueDepth"),overlap?2:1);
        return 1/Math.Max(Stopwatch.GetElapsedTime(stepStart).TotalSeconds,1e-6);
    }
    internal bool Drain() {
        stepStart=Stopwatch.GetTimestamp();
        bool retired=queue?.Drain()==true;
        elapsed3D.Stop();
        return retired;
    }
    // Probes and paired notebook checks retain the single-pair path.
    internal double StepScene(uint scene,int iterations=96) {
        elapsed3D.Start();
        stepStart=Stopwatch.GetTimestamp();
        Retire(SubmitReference(scene,iterations));
        return 1/Math.Max(Stopwatch.GetElapsedTime(stepStart).TotalSeconds,1e-6);
    }
    // Fixed scene parameters and synchronous verification. No preview, no
    // adaptive shader work and no credit towards stress-test speed or pairs.
    internal double Benchmark(uint scene) {
        if(queue?.Pending==true||!StreamEmpty)throw new InvalidOperationException("Direct3D 11 · Не завершена проверка кадров.");
        var pair=SubmitReference(scene,96);
        Verify(pair,true);
        return Math.Max(Stopwatch.GetElapsedTime(pair.Submitted).TotalSeconds,1e-6);
    }
    // Checkpoint values arrive after device creation. A resumed stress
    // window must never mix checked pairs from two different materials.
    internal static bool UseFlow(Report r) =>
        !r.Plan.DxProbe&&!r.Plan.Combined&&
        (r.Resume==null||r.Resume.Values.GetValueOrDefault("dxFlowVersion")==1||
         r.Resume.Values.GetValueOrDefault("dxFrames")==0&&r.Resume.Values.GetValueOrDefault("dxWarmupSec")==0);
    bool Ring=>report.Plan.FixedFlow||report.Plan.LocalGpu is "dx" or "auto";
    void PrepareMaterial(){
            string material=Ring?RingScene.Source:FlowScene;
            flowVs=Shader("VS","vs_5_0",12,material);
            flowPs=Shader("PS","ps_5_0",15,material);
            if(Ring){
                var seeds=RingScene.Seeds();
                nint table=0;
                BufferDesc fibers=new(){ByteWidth=(uint)seeds.Length*4,BindFlags=4};
                Check(((delegate* unmanaged[Stdcall]<nint,BufferDesc*,nint,nint*,int>)Slot(device,3))
                    (device,&fibers,0,&table),"Параметры нитей Flow");
                Keep(table);
                fixed(float* ptr=seeds)
                    ((delegate* unmanaged[Stdcall]<nint,nint,uint,nint,void*,uint,uint,void>)Slot(ctx,48))
                        (ctx,table,0,0,ptr,0,0);
                ((delegate* unmanaged[Stdcall]<nint,uint,uint,nint*,void>)Slot(ctx,7))(ctx,1,1,&table);
            }
    }
    void BindSurface(bool flow){
        ((delegate* unmanaged[Stdcall]<nint,nint,nint,uint,void>)Slot(ctx,11))(ctx,flow?flowVs:referenceVs,0,0);
        ((delegate* unmanaged[Stdcall]<nint,nint,nint,uint,void>)Slot(ctx,9))(ctx,flow?flowPs:referencePs,0,0);
        ((delegate* unmanaged[Stdcall]<nint,uint,void>)Slot(ctx,24))(ctx,flow&&Ring?5u:4u);
        flowBound=flow;
    }
    uint SetScene(uint scene,int iterations,bool reference=false) {
        if(iterations is <96 or >576)throw new ArgumentOutOfRangeException(nameof(iterations));
        ObjectDisposedException.ThrowIf(ctx==0,this);
        bool flow=!reference&&UseFlow(report);
        if(flowBound!=flow){
            BindSurface(flow);
            if(flow){
                report.Results["dxFlowVersion"]=1;
                report.Field("Direct3D · стресс-тест",Ring?"ByteBridge Flow · 730 нитей":report.Plan.DxOnly?"ByteBridge Flow · полёт в пространстве":"ByteBridge Flow 1 · металлические нити и частицы");
                if(Ring||report.Plan.DxOnly)report.Results["dxFlightVersion"]=Ring?2:1;
            }
        }
        uint* values=stackalloc uint[4]{scene,(uint)iterations,0,0};
        // Elapsed time keeps the animation independent of verification rate.
        // Capture once, so both renders receive bit-identical constants.
        if(flow){
            if(!animationClock.IsRunning)animationClock.Start();
            double now=animationClock.Elapsed.TotalSeconds;
            float phase=(float)(now%8*(Math.Tau/8));
            if(Ring||report.Plan.DxOnly)values[3]=Ring?RingScene.Pose(phase):FlightPose(now);
            values[2]=BitConverter.SingleToUInt32Bits(phase);
        }
        // UpdateSubresource: one 16-byte constant buffer, identical for both renders.
        ((delegate* unmanaged[Stdcall]<nint,nint,uint,nint,void*,uint,uint,void>)Slot(ctx,48))
            (ctx,constants,0,0,values,0,0);
        return values[3];
    }
    Pair SubmitReference(uint scene,int iterations) {
        ObjectDisposedException.ThrowIf(ctx==0,this);
        if(flowBound)BindSurface(false);
        return SubmitPair(scene,0,iterations,0,true);
    }
    Pair Submit(uint scene,int slot,int iterations,int extra)=>SubmitPair(scene,slot,iterations,extra,false);
    Pair SubmitPair(uint scene,int slot,int iterations,int extra,bool reference) {
        long start=Stopwatch.GetTimestamp();
        uint pose=SetScene(scene,iterations,reference);
        // Keep the command stream busy between CPU checks. Every bounded
        // batch ends with two independent copies and full pixel verification.
        for(int i=0;i<extra;i++)Render(0);
        Render(first[slot]);
        Render(second[slot]);
        ((delegate* unmanaged[Stdcall]<nint,void>)Slot(ctx,111))(ctx); // Flush

        return new Pair(scene,slot,extra,start,Pose:pose);
    }
    void Retire(Pair pair) {
        Verify(pair,false);
        activeSeconds+=Stopwatch.GetElapsedTime(stepStart).TotalSeconds;
        CommitPair(pair,pair.PriorActive+Stopwatch.GetElapsedTime(pair.Submitted).TotalSeconds);
    }
    void CommitPair(Pair pair,double latency) {
        frame++;
        var v=report.Results;
        v["dxStressDraws"]=v.GetValueOrDefault("dxStressDraws")+pair.Extra;
        v["dxFrames"]=frame;
        v["dxPixels"]=(long)frame*Width*Height;
        v.TryAdd("dxErrors",0);
        v["dxFps"]=Math.Round(frame/Math.Max(activeSeconds,1e-6),2);
        // Dispatch to completion minus deliberate inter-step pacing. Do not
        // infer GPU headroom from a near-instant read of an older pair.
        v["dxPairLatencySec"]=Math.Round(latency,6);
        Timing();
    }
    void Verify(Pair pair,bool benchmark) {
        PollSnapshot();
        uint scene=pair.Scene;
        nint aTex=first[pair.Slot],bTex=second[pair.Slot];
        bool show=!benchmark&&Present!=null&&elapsed3D.Elapsed.TotalSeconds>=nextPreview;
        Comparison check;
        uint[]? copyA=null,copyB=null;
        var a=Read(aTex,pair,benchmark);
        try {
            var b=Read(bTex,pair,benchmark);
            try {
                long inspectStart=Stopwatch.GetTimestamp();
                check=Inspect(scene,a.Data,a.RowPitch,b.Data,b.RowPitch,Width,Height,pair.Pose);
                if(!benchmark&&!preheating) {
                    cpuCheck+=Stopwatch.GetElapsedTime(inspectStart).TotalSeconds;
                    report.Results["dxCpuCheckSec"]=Math.Round(cpuCheck,6);
                }
                // Read-only diagnostic sample. Never override the comparison.
                if(report.Plan.DxProbe && scene==1991){
                    uint pixelA=((uint*)(a.Data+130*a.RowPitch))[224];
                    uint pixelB=((uint*)(b.Data+130*b.RowPitch))[224];
                    report.Field("Direct3D · сцена 1991",$"(224, 130) · A {ColorText(pixelA)} · B {ColorText(pixelB)}");
                }
                if(check.Errors!=0&&!report.Facts.ContainsKey("Direct3D · первое расхождение")){
                    try{
                        copyA=CopyPixels(a.Data,a.RowPitch,Width,Height);
                        copyB=CopyPixels(b.Data,b.RowPitch,Width,Height);
                    }catch(OutOfMemoryException){ /* keep the comparison even without images */ }
                }
                if(show&&check.Errors==0)Extract(a.Data,a.RowPitch,preview??=new byte[PreviewSize*PreviewSize*4],Width,Height);
            } finally { Unmap(bTex); }
        } finally { Unmap(aTex); }
        if(check.Errors!=0) {
            var saving=RecordFailure(report,scene,check,copyA,copyB,EvidenceRoot,benchmark);
            if(saving!=null)snapshot=saving;
        }
        Check(RemovedReason(),"Состояние устройства");
        if(show&&check.Errors==0) {
            Present!(preview!);
            nextPreview=elapsed3D.Elapsed.TotalSeconds+1d/15;
        }
    }

    void Render(nint staging) {
        float* clear=stackalloc float[4]{0,0,0,0};
        ((delegate* unmanaged[Stdcall]<nint,nint,float*,void>)Slot(ctx,50))(ctx,color,clear);
        ((delegate* unmanaged[Stdcall]<nint,nint,uint,float,byte,void>)Slot(ctx,53))(ctx,depth,1,1,0);
        ((delegate* unmanaged[Stdcall]<nint,uint,uint,void>)Slot(ctx,13))(ctx,flowBound?(Ring?RingScene.Vertices:FlowVertices):Vertices,0); // Draw
        if(staging!=0)((delegate* unmanaged[Stdcall]<nint,nint,nint,void>)Slot(ctx,47))(ctx,staging,target); // CopyResource
    }

    Mapped Read(nint staging,Pair pair,bool benchmark) {
        long waitStart=Stopwatch.GetTimestamp();
        Mapped map=default;
        var read=(delegate* unmanaged[Stdcall]<nint,nint,uint,uint,uint,Mapped*,int>)Slot(ctx,14);
        var spin=new SpinWait();
        while(true) {
            int hr=read(ctx,staging,0,1,0x100000,&map); // MAP_READ | MAP_FLAG_DO_NOT_WAIT
            if((uint)hr!=0x887A000A) { Check(hr,"Чтение кадра"); break; }
            if(pair.PriorActive+Stopwatch.GetElapsedTime(pair.Submitted).TotalSeconds>=1.5) {
                Check(RemovedReason(),"Ожидание кадра");
                throw new Stop("Direct3D 11 · Превышено время ожидания кадра. Нагрузка снята.",protection:true);
            }
            spin.SpinOnce(-1);
        }
        if(!benchmark&&!preheating) {
            mapWait+=Stopwatch.GetElapsedTime(waitStart).TotalSeconds;
            report.Results["dxMapWaitSec"]=Math.Round(mapWait,6);
        }
        if(map.Data==null || map.RowPitch<Width*4 || map.RowPitch>int.MaxValue/Height) {
            Unmap(staging);
            throw new Stop("Direct3D 11 · Драйвер не вернул корректный буфер кадра.");
        }
        return map;
    }

    void Unmap(nint staging) =>
        ((delegate* unmanaged[Stdcall]<nint,nint,uint,void>)Slot(ctx,15))(ctx,staging,0);

    void Prepare() {
        // R8G8B8A8_UINT, D32_FLOAT, then independent readback surfaces for each queued pair.
        target=Texture(30,0x20);
        color=View(9,target);
        depth=View(10,Texture(40,0x40));
        for(int i=0;i<(report.Plan.DxProbe?1:2);i++) {
            first[i]=Texture(30,0);
            second[i]=Texture(30,0);
        }

        nint buffer=0;
        BufferDesc desc=new(){ByteWidth=16,BindFlags=4};
        Check(((delegate* unmanaged[Stdcall]<nint,BufferDesc*,nint,nint*,int>)Slot(device,3))
            (device,&desc,0,&buffer),"Буфер параметров");
        constants=Keep(buffer);
        foreach(int slot in new[]{7,16}) // VS/PSSetConstantBuffers
            ((delegate* unmanaged[Stdcall]<nint,uint,uint,nint*,void>)Slot(ctx,slot))(ctx,0,1,&buffer);

        referenceVs=Shader("VS","vs_5_0",12,Scene);
        referencePs=Shader("PS","ps_5_0",15,Scene);
        if(!report.Plan.DxProbe&&!report.Plan.Combined){
            PrepareMaterial();
        }
        BindSurface(false);
        ((delegate* unmanaged[Stdcall]<nint,uint,void>)Slot(ctx,24))(ctx,4); // TRIANGLELIST
        RasterDesc raster=new(){FillMode=3,CullMode=1,DepthClip=1};
        nint state=0;
        Check(((delegate* unmanaged[Stdcall]<nint,RasterDesc*,nint*,int>)Slot(device,22))
            (device,&raster,&state),"Растеризация");
        ((delegate* unmanaged[Stdcall]<nint,nint,void>)Slot(ctx,43))(ctx,Keep(state));
        Viewport viewport=new(){Width=Width,Height=Height,MaxDepth=1};
        ((delegate* unmanaged[Stdcall]<nint,uint,Viewport*,void>)Slot(ctx,44))(ctx,1,&viewport);
        nint rtv=color;
        // Default depth state: LESS, writes enabled.
        ((delegate* unmanaged[Stdcall]<nint,uint,nint*,nint,void>)Slot(ctx,33))(ctx,1,&rtv,depth);
        Check(RemovedReason(),"Настройка графического конвейера");
    }

    nint Texture(uint format,uint bindFlags) {
        TextureDesc desc=new(){
            Width=(uint)Width,Height=(uint)Height,MipLevels=1,ArraySize=1,Format=format,SampleCount=1,BindFlags=bindFlags,
            Usage=bindFlags==0?3u:0u,CpuAccessFlags=bindFlags==0?0x20000u:0u
        };
        nint texture=0;
        Check(((delegate* unmanaged[Stdcall]<nint,TextureDesc*,nint,nint*,int>)Slot(device,5))
            (device,&desc,0,&texture),"Текстура");
        return Keep(texture);
    }

    nint View(int slot,nint texture) {
        nint view=0;
        Check(((delegate* unmanaged[Stdcall]<nint,nint,nint,nint*,int>)Slot(device,slot))
            (device,texture,0,&view),"Цвет и глубина");
        return Keep(view);
    }

    internal static byte[] CompileRing(string entry,string profile){
        nint blob=0,diagnostics=0;
        try{
            byte[] source=Encoding.ASCII.GetBytes(RingScene.Source);
            fixed(byte* data=source)
                if(D3DCompile(data,(nuint)source.Length,0,0,0,entry,profile,0,0,&blob,&diagnostics)<0)
                    throw new Stop("DirectX 12 · не удалось собрать шейдер "+profile);
            nint code=((delegate* unmanaged[Stdcall]<nint,nint>)Slot(blob,3))(blob);
            nuint length=((delegate* unmanaged[Stdcall]<nint,nuint>)Slot(blob,4))(blob);
            return new ReadOnlySpan<byte>((void*)code,checked((int)length)).ToArray();
        }finally{Release(diagnostics);Release(blob);}
    }
    nint Shader(string entry,string profile,int slot,string material) {
        nint blob=0,diagnostics=0;
        try {
            byte[] source=Encoding.ASCII.GetBytes(material);
            fixed(byte* data=source)
                Check(D3DCompile(data,(nuint)source.Length,0,0,0,entry,profile,0,0,&blob,&diagnostics),"Компиляция "+profile);
            nint code=((delegate* unmanaged[Stdcall]<nint,nint>)Slot(blob,3))(blob);
            nuint length=((delegate* unmanaged[Stdcall]<nint,nuint>)Slot(blob,4))(blob);
            nint shader=0;
            Check(((delegate* unmanaged[Stdcall]<nint,nint,nuint,nint,nint*,int>)Slot(device,slot))
                (device,code,length,0,&shader),"Создание "+profile);
            return Keep(shader);
        } finally { Release(diagnostics); Release(blob); }
    }

    internal void CheckDevice()=>Check(RemovedReason(),"Состояние устройства");
    int RemovedReason() => device==0 ? 0 : ((delegate* unmanaged[Stdcall]<nint,int>)Slot(device,39))(device);

    void Check(int hr,string operation) {
        if(hr>=0) return;
        int reason=RemovedReason();
        uint code=unchecked((uint)(reason<0?reason:hr));
        report.Results["dxHresult"]=code;
        string detail=code switch {
            0x887A0005 => "устройство отключено",
            0x887A0006 => "графическая команда зависла",
            0x887A0007 => "устройство сброшено",
            0x887A0020 => "внутренняя ошибка драйвера",
            0x8007000E => "недостаточно памяти",
            _ => "ошибка Direct3D"
        };
        throw new Stop($"Direct3D 11 · {operation} — {detail} (0x{code:X8}). Тест остановлен.");
    }

    static nint Slot(nint instance,int index) => (*(nint**)instance)[index];
    nint Keep(nint pointer) { resources.Add(pointer); return pointer; }
    static void Release(nint pointer) {
        if(pointer!=0) ((delegate* unmanaged[Stdcall]<nint,uint>)Slot(pointer,2))(pointer);
    }

    public void Dispose() {
        EndStream();
        if(ctx!=0) ((delegate* unmanaged[Stdcall]<nint,void>)Slot(ctx,110))(ctx); // ClearState
        for(int i=resources.Count-1;i>=0;i--) Release(resources[i]);
        resources.Clear();
        // D3D11 defers destruction. Flush after removing bindings and
        // releasing the views, before the next API measures free memory.
        if(ctx!=0&&Ring&&StreamEmpty)
            ((delegate* unmanaged[Stdcall]<nint,void>)Slot(ctx,111))(ctx);
        preview=null;
        Present=null;
        Release(ctx); ctx=0;
        Release(device); device=0;
        Release(adapter3); adapter3=0;
    }

    [StructLayout(LayoutKind.Sequential)] struct Mapped { public byte* Data; public uint RowPitch,DepthPitch; }
    [StructLayout(LayoutKind.Sequential)] struct TextureDesc {
        public uint Width,Height,MipLevels,ArraySize,Format,SampleCount,SampleQuality,Usage,BindFlags,CpuAccessFlags,Misc;
    }
    [StructLayout(LayoutKind.Sequential)] struct BufferDesc {
        public uint ByteWidth,Usage,BindFlags,CpuAccessFlags,Misc,Stride;
    }
    [StructLayout(LayoutKind.Sequential)] struct RasterDesc {
        public uint FillMode,CullMode,FrontCounterClockwise;
        public int DepthBias;
        public float BiasClamp,SlopeBias;
        public uint DepthClip,Scissor,Multisample,AntialiasedLine;
    }
    [StructLayout(LayoutKind.Sequential)] struct Viewport { public float X,Y,Width,Height,MinDepth,MaxDepth; }

    [DllImport("d3d11.dll",ExactSpelling=true),DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern int D3D11CreateDevice(nint adapter,uint driverType,nint software,uint flags,uint* levels,uint count,
        uint sdk,nint* device,uint* feature,nint* context);
    [DllImport("d3dcompiler_47.dll",ExactSpelling=true,CharSet=CharSet.Ansi),DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern int D3DCompile(byte* data,nuint size,nint fileName,nint defines,nint include,string entry,string profile,
        uint flags,uint flags2,nint* code,nint* diagnostics);
}
