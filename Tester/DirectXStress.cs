using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace ByteBridge;

// Single-worker, offscreen D3D11 test. The engine requests one bounded pair at
// a time; it owns sensor polling, pacing, thermal limits and cancellation. The
// supervisor still enforces a deadline if a native driver call never returns.
internal sealed unsafe partial class DirectXStress : IDisposable {
    readonly Report report;
    readonly List<nint> resources=[];
    nint device,ctx,target,color,depth,constants,first,second;
    uint frame;
    internal int ExtraDraws {get;set;}
    double activeSeconds;
    readonly Stopwatch elapsed3D=new();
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

    public DirectXStress(Report report,uint vendor,int? bus,string? pci,long? luid=null) {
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
            } finally { Release(adapter); }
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
    byte[]? preview;
    double nextPreview;
    internal static void Extract(byte* src,uint pitch,byte[] buffer,int Width=640,int Height=360) {
        if(pitch<Width*4||buffer.Length!=320*320*4)throw new ArgumentException();
        fixed(byte* bytes=buffer) {
            uint* dest=(uint*)bytes;
            for(int y=20;y<340;y++) {
                uint* row=(uint*)(src+(y*Height/360)*pitch);
                for(int x=160;x<480;x++) {
                    uint c=row[x*Width/640];
                    *dest++=(c&0x80000000)==0?0u:
                        0xff000000u|((c&255u)<<16)|(c&0xff00u)|((c>>16)&255u);
                }
            }
        }
    }
    public double Step(int iterations){
        if(frame==0&&report.Resume!=null){
            frame=previous=checked((uint)report.Results.GetValueOrDefault("dxFrames"));
            window=report.Results.GetValueOrDefault("sceneElapsed");
            activeSeconds=report.Results.GetValueOrDefault("dxActiveSec");
        }
        return StepScene(frame+1,iterations);
    }
    internal double StepScene(uint scene,int iterations=96) {
        if(iterations is <96 or >576)throw new ArgumentOutOfRangeException(nameof(iterations));
        ObjectDisposedException.ThrowIf(ctx==0,this);
        elapsed3D.Start();
        long start=Stopwatch.GetTimestamp();
        frame++;
        uint* values=stackalloc uint[4]{scene,(uint)iterations,0,0};
        // UpdateSubresource: one 16-byte constant buffer, identical for both renders.
        ((delegate* unmanaged[Stdcall]<nint,nint,uint,nint,void*,uint,uint,void>)Slot(ctx,48))
            (ctx,constants,0,0,values,0,0);
        // Keep the command stream busy between CPU checks. Every bounded
        // batch ends with two independent copies and full pixel verification.
        int extra=report.Plan.DxProbe?0:Math.Clamp(ExtraDraws,0,32);
        for(int i=0;i<extra;i++)Render(0);
        Render(first);
        Render(second);
        ((delegate* unmanaged[Stdcall]<nint,void>)Slot(ctx,111))(ctx); // Flush

        bool show=Present!=null&&elapsed3D.Elapsed.TotalSeconds>=nextPreview;
        Comparison check;
        uint[]? copyA=null,copyB=null;
        var a=Read(first,start);
        try {
            var b=Read(second,start);
            try {
                long inspectStart=Stopwatch.GetTimestamp();
                check=Inspect(scene,a.Data,a.RowPitch,b.Data,b.RowPitch,Width,Height);
                report.Results["dxCpuCheckSec"]=Math.Round(
                    report.Results.GetValueOrDefault("dxCpuCheckSec")+Stopwatch.GetElapsedTime(inspectStart).TotalSeconds,3);
                // Read-only diagnostic sample. Never override the comparison.
                if(report.Plan.DxProbe && scene==1991){
                    uint pixelA=((uint*)(a.Data+130*a.RowPitch))[224];
                    uint pixelB=((uint*)(b.Data+130*b.RowPitch))[224];
                    report.Field("Direct3D · сцена 1991",$"(224, 130) · A {ColorText(pixelA)} · B {ColorText(pixelB)}");
                }
                if(check.Errors!=0){
                    try{
                        copyA=CopyPixels(a.Data,a.RowPitch,Width,Height);
                        copyB=CopyPixels(b.Data,b.RowPitch,Width,Height);
                    }catch(OutOfMemoryException){ /* keep the comparison even without images */ }
                }
                if(show&&check.Errors==0)Extract(a.Data,a.RowPitch,preview??=new byte[320*320*4],Width,Height);
            } finally { Unmap(second); }
        } finally { Unmap(first); }
        double seconds=Math.Max(Stopwatch.GetElapsedTime(start).TotalSeconds,1e-6);
        activeSeconds+=seconds;
        report.Results["dxStressDraws"]=report.Results.GetValueOrDefault("dxStressDraws")+extra;
        report.Results["dxFrames"]=frame;
        report.Results["dxPixels"]=(long)frame*Width*Height;
        report.Results["dxErrors"]=check.Errors;
        report.Results["dxFps"]=Math.Round(frame/activeSeconds,2);
        if(check.Errors!=0) RecordFailure(report,scene,check,copyA,copyB,EvidenceRoot);
        Check(RemovedReason(),"Состояние устройства");
        if(show) {
            Present!(preview!);
            nextPreview=elapsed3D.Elapsed.TotalSeconds+1d/15;
        }
        Timing();
        return 1/seconds;
    }

    void Render(nint staging) {
        float* clear=stackalloc float[4]{0,0,0,0};
        ((delegate* unmanaged[Stdcall]<nint,nint,float*,void>)Slot(ctx,50))(ctx,color,clear);
        ((delegate* unmanaged[Stdcall]<nint,nint,uint,float,byte,void>)Slot(ctx,53))(ctx,depth,1,1,0);
        ((delegate* unmanaged[Stdcall]<nint,uint,uint,void>)Slot(ctx,13))(ctx,Vertices,0); // Draw
        if(staging!=0)((delegate* unmanaged[Stdcall]<nint,nint,nint,void>)Slot(ctx,47))(ctx,staging,target); // CopyResource
    }

    Mapped Read(nint staging,long start) {
        long waitStart=Stopwatch.GetTimestamp();
        Mapped map=default;
        var read=(delegate* unmanaged[Stdcall]<nint,nint,uint,uint,uint,Mapped*,int>)Slot(ctx,14);
        var spin=new SpinWait();
        while(true) {
            int hr=read(ctx,staging,0,1,0x100000,&map); // MAP_READ | MAP_FLAG_DO_NOT_WAIT
            if((uint)hr!=0x887A000A) { Check(hr,"Чтение кадра"); break; }
            if(Stopwatch.GetElapsedTime(start).TotalSeconds>=1.5) {
                Check(RemovedReason(),"Ожидание кадра");
                throw new Stop("Direct3D 11 · Превышено время ожидания кадра. Нагрузка снята.",protection:true);
            }
            spin.SpinOnce(-1);
        }
        report.Results["dxMapWaitSec"]=Math.Round(
            report.Results.GetValueOrDefault("dxMapWaitSec")+Stopwatch.GetElapsedTime(waitStart).TotalSeconds,3);
        if(map.Data==null || map.RowPitch<Width*4 || map.RowPitch>int.MaxValue/Height) {
            Unmap(staging);
            throw new Stop("Direct3D 11 · Драйвер не вернул корректный буфер кадра.");
        }
        return map;
    }

    void Unmap(nint staging) =>
        ((delegate* unmanaged[Stdcall]<nint,nint,uint,void>)Slot(ctx,15))(ctx,staging,0);

    void Prepare() {
        // R8G8B8A8_UINT, D32_FLOAT, then two CPU-readable copies. 16 bytes per pixel across all four buffers.
        target=Texture(30,0x20);
        color=View(9,target);
        depth=View(10,Texture(40,0x40));
        first=Texture(30,0);
        second=Texture(30,0);

        nint buffer=0;
        BufferDesc desc=new(){ByteWidth=16,BindFlags=4};
        Check(((delegate* unmanaged[Stdcall]<nint,BufferDesc*,nint,nint*,int>)Slot(device,3))
            (device,&desc,0,&buffer),"Буфер параметров");
        constants=Keep(buffer);
        foreach(int slot in new[]{7,16}) // VS/PSSetConstantBuffers
            ((delegate* unmanaged[Stdcall]<nint,uint,uint,nint*,void>)Slot(ctx,slot))(ctx,0,1,&buffer);

        nint vs=Shader("VS","vs_5_0",12), ps=Shader("PS","ps_5_0",15);
        ((delegate* unmanaged[Stdcall]<nint,nint,nint,uint,void>)Slot(ctx,11))(ctx,vs,0,0);
        ((delegate* unmanaged[Stdcall]<nint,nint,nint,uint,void>)Slot(ctx,9))(ctx,ps,0,0);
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

    nint Shader(string entry,string profile,int slot) {
        nint blob=0,diagnostics=0;
        try {
            byte[] source=Encoding.ASCII.GetBytes(Scene);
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
        if(ctx!=0) ((delegate* unmanaged[Stdcall]<nint,void>)Slot(ctx,110))(ctx); // ClearState
        for(int i=resources.Count-1;i>=0;i--) Release(resources[i]);
        resources.Clear();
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
