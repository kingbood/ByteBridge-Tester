using System.Runtime.InteropServices;

namespace ByteBridge;

public readonly record struct Dx12Support(bool DirectX12,bool RayTracing,string Reason);
public readonly record struct Dx12Batch(int Checked,int Errors,int Hits,int Misses,int FirstMismatch);

// Offscreen D3D12 rasterization and DXR 1.1 inline triangle queries. There is
// no software fallback, display selection, runtime shader compilation or swap
// chain. Bind the real LUID previously verified by the adapter selector.
public sealed unsafe partial class Dx12Diagnostic : IDisposable {
    public const int Side=256,Outputs=Side*Side;
    const int Bytes=Outputs*4;
    readonly bool rays;
    readonly List<nint> refs=new(24);
    nint device,queue,allocator,commands,root,pipeline,output,readback,fence;
    readonly object gate=new();
    readonly AutoResetEvent ready=new(false);
    ulong submitted;
    bool closed,recorded,failed,inFlight;

    [DllImport("dxgi.dll",ExactSpelling=true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern int CreateDXGIFactory1(Guid* iid,nint* factory);
    [DllImport("d3d12.dll",ExactSpelling=true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern int D3D12CreateDevice(nint adapter,uint minimumLevel,Guid* iid,nint* device);
    [DllImport("d3d12.dll",ExactSpelling=true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern int D3D12SerializeRootSignature(RootDesc* desc,uint version,nint* blob,nint* message);

    [StructLayout(LayoutKind.Sequential)]
    struct AdapterDesc {
        public fixed char Name[128];
        public uint Vendor,Device,Subsystem,Revision;
        public ulong Video,System,Shared;
        public long Luid;
        public uint Flags;
    }
    static nint Method(nint obj,int index)=>((nint**)obj)[0][index];
    static void Release(nint obj){
        if(obj!=0)((delegate* unmanaged[Stdcall]<nint,uint>)Method(obj,2))(obj);
    }
    static void Check(int hr,string op){
        if(hr<0)throw new Stop($"DirectX 12 · {op} (0x{hr:X8}).");
    }
    static void ObjectResult(int hr,nint value,string op){
        Check(hr,op);
        if(value==0)throw new Stop($"DirectX 12 · {op} не вернул объект.");
    }
    nint Keep(int hr,nint value,string op){
        ObjectResult(hr,value,op);
        refs.Add(value);
        return value;
    }
    static int Query(nint obj,Guid iid,nint* ptr)=>
        ((delegate* unmanaged[Stdcall]<nint,Guid*,nint*,int>)Method(obj,0))(obj,&iid,ptr);

    internal static bool Matches(long requested,long found,uint vendor,uint flags)=>
        requested!=0 && requested==found && (flags&3)==0 && vendor is 0x10de or 0x1002 or 0x8086;

    static nint Open(long luid){
        if(!OperatingSystem.IsWindows()||RuntimeInformation.ProcessArchitecture!=Architecture.X64)
            throw new Stop("DirectX 12 доступен в Windows x64.");
        if(!LayoutValid())throw new Stop("DirectX 12 · неподдерживаемая структура системного интерфейса.");
        if(luid==0)throw new Stop("Не подтверждён LUID выбранной видеокарты.");
        Guid factoryId=new("770aae78-f26f-4dba-a829-253c83d1b387"); // IDXGIFactory1
        Guid deviceId=new("189819f1-1db6-4b57-be54-1821339b85f7"); // ID3D12Device
        nint factory=0;
        try{
            int hr=CreateDXGIFactory1(&factoryId,&factory);
            ObjectResult(hr,factory,"CreateDXGIFactory1");
            var enumerate=(delegate* unmanaged[Stdcall]<nint,uint,nint*,int>)Method(factory,12);
            for(uint index=0;index<128;index++){
                nint adapter=0;
                try{
                    hr=enumerate(factory,index,&adapter);
                    if((uint)hr==0x887a0002)break;
                    ObjectResult(hr,adapter,"EnumAdapters1");
                    AdapterDesc desc=default;
                    Check(((delegate* unmanaged[Stdcall]<nint,AdapterDesc*,int>)Method(adapter,10))
                        (adapter,&desc),"GetDesc1");
                    if(!Matches(luid,desc.Luid,desc.Vendor,desc.Flags))continue;
                    // D3D12 is an API. It can expose hardware at feature level
                    // 11_0 with a WDDM 2.x driver. Do not require DXR or SM6 here.
                    nint result=0;
                    hr=D3D12CreateDevice(adapter,0xb000,&deviceId,&result);
                    ObjectResult(hr,result,"D3D12CreateDevice (FL 11_0)");
                    // On Windows a COM method returning a struct uses an
                    // explicit caller-provided result, including LUID.
                    long actual=0;
                    ((delegate* unmanaged[Stdcall]<nint,long*,long*>)Method(result,43))(result,&actual);
                    if(actual!=luid){
                        Release(result);
                        throw new Stop("DirectX 12 · LUID устройства не совпал с выбранной видеокартой.");
                    }
                    return result;
                }finally{Release(adapter);}
            }
            throw new Stop("DirectX 12 · выбранный аппаратный адаптер недоступен.");
        }finally{Release(factory);}
    }

    static bool Feature(nint dev,int feature,void* value,int bytes)=>
        ((delegate* unmanaged[Stdcall]<nint,int,void*,int,int>)Method(dev,13))(dev,feature,value,bytes)>=0;

    static void RequireRenderTarget(nint dev){
        uint* format=stackalloc uint[3]{42,0,0}; // R32_UINT, support1, support2
        if(!Feature(dev,3,format,12)||(format[1]&0x4000)==0)
            throw new Stop("DirectX 12 · видеокарта не поддерживает целочисленный буфер отрисовки R32_UINT.");
    }
    internal static bool RaySupport(int tier,int shaderModel,bool device5)=>
        device5&&tier>=11&&shaderModel>=0x65;

    static nint RayDevice(nint dev){
        // OPTIONS5: SRVOnlyTiledResourceTier3, RenderPassesTier, RaytracingTier.
        int* opt=stackalloc int[3]{0,0,0};
        int sm=0x65;
        if(!Feature(dev,27,opt,12)||!Feature(dev,7,&sm,4)||!RaySupport(opt[2],sm,true))return 0;
        nint newer=0;
        Guid id=new("8b4f173b-2fea-4b80-8f58-4307191ab95d");
        return Query(dev,id,&newer)>=0?newer:0;
    }
    const string NoRays="Для трассировки лучей нужны аппаратный DXR 1.1 и Shader Model 6.5 на выбранной видеокарте.";
    public static Dx12Support Probe(long luid){
        nint dev=0,newer=0;
        try{
            dev=Open(luid);
            RequireRenderTarget(dev);
            newer=RayDevice(dev);
            return new(true,newer!=0,newer!=0?"":NoRays);
        }catch(Stop e){return new(false,false,e.Message);}
        catch(Exception e)when(e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException){
            return new(false,false,"В Windows недоступен DirectX 12.");
        }finally{Release(newer);Release(dev);}
    }

    public Dx12Diagnostic(long luid,bool rayTracing){
        rays=rayTracing;
        try{
            device=Open(luid);
            refs.Add(device);
            RequireRenderTarget(device);
            if(rays){
                var newer=RayDevice(device);
                if(newer==0)throw new Stop(NoRays);
                refs.Add(newer);
                device=newer;
            }
            CreateObjects();
        }catch{Dispose();throw;}
    }

    public Dx12Batch Step(uint seed,Func<bool>? allowed=null){
        lock(gate){
            ObjectDisposedException.ThrowIf(closed,this);
            if(ringRoot!=0)throw new InvalidOperationException();
            if(failed)throw new Stop("DirectX 12 · очередь остановлена. Начните новый тест.");
            try{
                if(recorded){
                    Check(((delegate* unmanaged[Stdcall]<nint,int>)Method(allocator,8))(allocator),"Reset allocator");
                    Check(((delegate* unmanaged[Stdcall]<nint,nint,nint,int>)Method(commands,10))
                        (commands,allocator,pipeline),"Reset command list");
                }
                if(rays)RecordRays(seed,submitted==0);
                else RecordFrame(seed);
                Check(((delegate* unmanaged[Stdcall]<nint,int>)Method(commands,9))(commands),"Close command list");
                recorded=true;
                // This list has not been submitted and may safely be reset.
                // Keep the first BLAS/TLAS build pending across a sensor pause.
                if(allowed!=null&&!allowed())return new(0,0,0,0,-1);
                Submit();
                return ReadResults(seed);
            }catch{failed=true;throw;}
        }
    }

    ulong Completed()=>((delegate* unmanaged[Stdcall]<nint,ulong>)Method(fence,8))(fence);
    int DeviceStatus()=>((delegate* unmanaged[Stdcall]<nint,int>)Method(device,37))(device);

    void Submit(bool wait=true){
        nint one=commands;
        ++submitted;
        inFlight=true;
        ((delegate* unmanaged[Stdcall]<nint,uint,nint*,void>)Method(queue,10))(queue,1,&one);
        Check(((delegate* unmanaged[Stdcall]<nint,nint,ulong,int>)Method(queue,14))
            (queue,fence,submitted),"Signal");
        if(!wait)return;
        if(Completed()<submitted){
            Check(((delegate* unmanaged[Stdcall]<nint,ulong,nint,int>)Method(fence,9))
                (fence,submitted,ready.SafeWaitHandle.DangerousGetHandle()),"SetEventOnCompletion");
            if(!ready.WaitOne(1200))
                throw new Stop("DirectX 12 · очередь не ответила за 1,2 с.",protection:true);
        }
        ulong done=Completed();
        if(done<submitted)throw new Stop("DirectX 12 · выполнение команд не подтверждено.");
        inFlight=false;
        if(done==ulong.MaxValue){
            Check(DeviceStatus(),"Потеря устройства");
            throw new Stop("DirectX 12 · потеря устройства.");
        }
    }
    Dx12Batch ReadResults(uint seed){
        void* data=null;
        ulong* range=stackalloc ulong[2]{0,Bytes};
        Check(((delegate* unmanaged[Stdcall]<nint,uint,ulong*,void**,int>)Method(readback,8))
            (readback,0,range,&data),"Map readback");
        try{
            if(data==null)throw new Stop("DirectX 12 · нет данных для сверки.");
            return Verify(new ReadOnlySpan<uint>(data,Outputs),seed,rays);
        }finally{
            range[1]=0;
            ((delegate* unmanaged[Stdcall]<nint,uint,ulong*,void>)Method(readback,9))(readback,0,range);
        }
    }
    void FreeObjects(){
        for(int i=refs.Count-1;i>=0;i--)Release(refs[i]);
        refs.Clear();
        ready.Dispose();
    }
    public void Dispose(){
        lock(gate){
            if(closed)return;
            closed=true;
            // Do not unmap or release buffers still being written by a stalled
            // GPU. The fault exits this worker. If it is still alive, release
            // as soon as the queue retires or the device is lost.
            if(!inFlight||Completed()>=submitted||DeviceStatus()<0)FreeObjects();
            else ThreadPool.QueueUserWorkItem(_=>{
                while(Completed()<submitted&&DeviceStatus()>=0)Thread.Sleep(100);
                FreeObjects();
            });
        }
    }
}
