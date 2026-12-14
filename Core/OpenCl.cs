using System.Runtime.InteropServices;
using System.Text;
using System.Runtime.CompilerServices;
[assembly: InternalsVisibleTo("Checks")]
namespace ByteBridge;

public record Card(nint Id, string Name, uint Vendor, long Bytes, int? Bus, string Driver, long? Luid=null, bool Shared=false);
public unsafe sealed class OpenCl : IDisposable {
    const string Lib="OpenCL.dll";
    const int Size=GpuMemoryBudget.SegmentMiB*1024*1024, Words=Size/sizeof(uint);
    public const int MemoryPatterns=12, SamplesPerSegment=256;
    const int Lanes=65536;
    const string Source="""
    uint mix32(uint x) {
        x^=x>>16; x*=0x7feb352du; x^=x>>15; x*=0x846ca68bu; return x^(x>>16);
    }
    uint pattern(uint i,uint pass) {
        uint cycle=pass/12u;
        switch(pass%12u) {
            case 0: return 0;
            case 1: return 0xffffffffu;
            case 2: return 0xaaaaaaaau;
            case 3: return 0x55555555u;
            case 4: return mix32(i^cycle);
            case 5: return ~mix32(i^cycle);
            case 6: return 1u<<((i+cycle)&31u);
            case 7: return ~(1u<<((i+cycle)&31u));
            case 8: return i;
            case 9: return ~i;
            case 10: return (i&1u)==0 ? 0x00ff00ffu : 0xff00ff00u;
            default: return (i&1u)==0 ? 0xff00ff00u : 0x00ff00ffu;
        }
    }
    __kernel void memory(__global uint* data, uint pass, uint baseIndex,
                         uint verify, volatile __global uint* errors) {
        uint i=get_global_id(0);
        uint x=pattern(i+baseIndex,pass);
        if(!verify) data[i]=x;
        else if(data[i]!=x) atomic_inc(errors);
    }
    __kernel void integer_check(__global uint* output,uint salt) {
        uint i=get_global_id(0),value=i^salt;
        for(uint j=0;j<16;j++) value=mix32(value+j);
        output[i]=value;
    }
    __kernel void compute(__global float* table, uint salt, volatile __global uint* errors) {
        uint i=get_global_id(0);
        uint4 index=(i+(uint4)(0,71,143,199))&255u;
        float4 v=1.0f+convert_float4((index+salt)&255u)/1024.0f;
        for(int j=0;j<256;j++) v=fma(v,1.0009765625f,0.0009765625f);
        float4 expected=(float4)(table[index.x],table[index.y],table[index.z],table[index.w]);
        if(any(as_uint4(v)!=as_uint4(expected))) atomic_inc(errors);
    }
    """;
    [DllImport(Lib)] static extern int clGetPlatformIDs(uint n,nint* ids,uint* count);
    [DllImport(Lib)] static extern int clGetDeviceIDs(nint platform,ulong type,uint n,nint* ids,uint* count);
    [DllImport(Lib)] static extern int clGetDeviceInfo(nint id,uint key,nuint n,void* dest,nuint* size);
    [DllImport(Lib)] static extern nint clCreateContext(nint props,uint n,nint* devices,nint notify,nint user,int* code);
    [DllImport(Lib)] static extern nint clCreateCommandQueue(nint context,nint id,ulong flags,int* code);
    [DllImport(Lib)] static extern nint clCreateProgramWithSource(nint c,uint n,byte** src,nuint* lengths,int* code);
    [DllImport(Lib)] static extern int clBuildProgram(nint prog,uint n,nint* ids,string options,nint notify,nint user);
    [DllImport(Lib)] static extern nint clCreateKernel(nint p,string name,int* code);
    [DllImport(Lib)] static extern nint clCreateBuffer(nint ctx,ulong flags,nuint size,void* host,int* code);
    [DllImport(Lib)] static extern int clSetKernelArg(nint k,uint idx,nuint size,void* ptr);
    [DllImport(Lib)] static extern int clEnqueueNDRangeKernel(nint q,nint k,uint dim,nuint* offset,nuint* global,nuint* local,uint n,nint list,nint ev);
    [DllImport(Lib)] static extern int clEnqueueReadBuffer(nint q,nint b,uint block,nuint off,nuint bytes,void* ptr,uint n,nint list,nint ev);
    [DllImport(Lib)] static extern int clEnqueueWriteBuffer(nint q,nint b,uint block,nuint off,nuint bytes,void* ptr,uint n,nint list,nint ev);
    [DllImport(Lib)] static extern int clFinish(nint q);
    [DllImport(Lib)] static extern int clReleaseMemObject(nint b);
    [DllImport(Lib)] static extern int clReleaseKernel(nint k);
    [DllImport(Lib)] static extern int clReleaseProgram(nint p);
    [DllImport(Lib)] static extern int clReleaseCommandQueue(nint q);
    [DllImport(Lib)] static extern int clReleaseContext(nint c);
    static OpenCl() {
        NativeLibrary.SetDllImportResolver(typeof(OpenCl).Assembly,(name,asm,flags)=>
            name!=Lib?0:OperatingSystem.IsWindows()?NativeLibrary.Load(Path.Combine(Environment.SystemDirectory,Lib)):NativeLibrary.Load("libOpenCL.so.1"));
    }
    static void Check(int code,[CallerMemberName]string op="") {
        if(code!=0) throw new Stop($"OpenCL · {op}, код {code}. Обновите драйвер видеокарты или закройте другие программы.");
    }
    static byte[] Info(nint id,uint key) {
        nuint n=0;
        if(clGetDeviceInfo(id,key,0,null,&n)!=0||n==0||n>16384) return [];
        var bytes=new byte[n];
        fixed(byte* ptr=bytes) Check(clGetDeviceInfo(id,key,n,ptr,null));
        return bytes;
    }
    static string Text(nint id,uint key)=>Encoding.UTF8.GetString(Info(id,key)).TrimEnd('\0').Trim();
    public static List<Card> Cards()=>Devices(4);
    internal static List<Card> Devices(ulong type) {
        var list=new List<Card>();
        nint* platforms=stackalloc nint[32]; nint* ids=stackalloc nint[64];
        uint m=0,n=0;
        Check(clGetPlatformIDs(32,platforms,&m));
        for(int p=0;p<Math.Min(32,m);p++) {
            if(clGetDeviceIDs(platforms[p],type,64,ids,&n)!=0) continue;
            for(int j=0;j<Math.Min(64,n);j++) {
                nint id=ids[j];
                uint vendor=BitConverter.ToUInt32(Info(id,0x1001));
                var pci=Info(id,0x410f); // CL_DEVICE_PCI_BUS_INFO_KHR
                int? bus=pci.Length==16 ? BitConverter.ToInt32(pci,4) : null;
                if(bus==null&&vendor==0x10de&&Info(id,0x4008) is {Length:4} nv) bus=BitConverter.ToInt32(nv);
                if(bus==null&&vendor==0x1002&&Info(id,0x4037) is {Length:24} amd && amd[0]==1) bus=amd[21];
                string name=vendor==0x1002 ? Text(id,0x4038):"";
                if(name.Length==0) name=Text(id,0x102b);
                long? luid=null;
                if(Info(id,0x106c) is {Length:4} valid && BitConverter.ToUInt32(valid)==1 &&
                   Info(id,0x106d) is {Length:8} bytes) luid=BitConverter.ToInt64(bytes);
                bool shared=Info(id,0x1035) is {Length:4} uma && BitConverter.ToUInt32(uma)==1;
                list.Add(new(id,name,vendor,BitConverter.ToInt64(Info(id,0x101f)),bus,Text(id,0x102d),luid,shared));
            }
        }
        return list;
    }
    nint ctx,queue,prog,mem,compute,errors,table,integer,output;
    readonly uint[] words=new uint[Lanes];
    readonly List<nint> pages=[];
    public int Segments=>pages.Count;
    public int MiB=>Segments*GpuMemoryBudget.SegmentMiB;
    public long HostWords {get;private set;}
    public string? MemoryFailure {get;private set;}
    public OpenCl(Card card,int maxMiB=256,Action? checkMemory=null) {
        nint id=card.Id;
        int code;
        try {
            ctx=clCreateContext(0,1,&id,0,0,&code); Check(code);
            queue=clCreateCommandQueue(ctx,id,0,&code); Check(code);
            var bytes=Encoding.UTF8.GetBytes(Source+"\0");
            fixed(byte* ptr=bytes) {
                var s=ptr;
                prog=clCreateProgramWithSource(ctx,1,&s,null,&code); Check(code);
            }
            Check(clBuildProgram(prog,1,&id,"",0,0));
            mem=clCreateKernel(prog,"memory",&code); Check(code);
            compute=clCreateKernel(prog,"compute",&code); Check(code);
            integer=clCreateKernel(prog,"integer_check",&code); Check(code);
            output=clCreateBuffer(ctx,1,Lanes*4,null,&code); Check(code);
            uint zero=0;
            errors=clCreateBuffer(ctx,33,4,&zero,&code); Check(code);
            table=clCreateBuffer(ctx,1,1024,null,&code); Check(code);
            // Separate allocations keep dispatches short on older GPUs. The
            // global word index spans the entire allocation, not each page.
            int budget=Math.Min(maxMiB,card.Shared?256:GpuMemoryBudget.MaxMiB);
            int count=(int)Math.Min(card.Bytes/2/Size,budget/GpuMemoryBudget.SegmentMiB);
            if(count*GpuMemoryBudget.SegmentMiB<GpuMemoryBudget.MinMiB) throw new Stop("Недостаточно доступной видеопамяти.");
            for(int p=0;p<count;p++) {
                if(p%8==0) checkMemory?.Invoke();
                nint buffer=clCreateBuffer(ctx,1,Size,null,&code); Check(code); pages.Add(buffer);
            }
            checkMemory?.Invoke();
        } catch { Dispose(); throw; }
    }
    static void Arg<T>(nint k,uint idx,T value) where T:unmanaged => Check(clSetKernelArg(k,idx,(nuint)sizeof(T),&value));
    void Run(nint k,nuint n) => Check(clEnqueueNDRangeKernel(queue,k,1,null,&n,null,0,0,0));
    uint Errors() {
        uint value;
        Check(clEnqueueReadBuffer(queue,errors,1,0,4,&value,0,0,0));
        return value;
    }
    int page;
    bool verify;
    public uint Rounds {get;private set;}
    // Discard any partial write/verify pair at a phase boundary. A fresh
    // cycle always writes all pages before it verifies the first one.
    public void BeginMemoryCycle() {page=0; verify=false;}
    public bool Verifying=>verify;
    public uint IntegerStep(uint salt) {
        Arg(integer,0,output);Arg(integer,1,salt);
        Run(integer,Lanes);
        fixed(uint* ptr=words) Check(clEnqueueReadBuffer(queue,output,1,0,Lanes*4,ptr,0,0,0));
        uint mismatches=0;
        for(uint i=0;i<words.Length;i++) {
            uint value=i^salt;
            for(uint j=0;j<16;j++)value=Patterns.Mix(unchecked(value+j));
            if(words[i]!=value)mismatches++;
        }
        return mismatches;
    }
    public uint MemoryStep() {
        nint buf=pages[page];
        uint offset=(uint)page*Words;
        Arg(mem,0,buf);Arg(mem,1,Rounds);Arg(mem,2,offset);Arg(mem,3,verify?1u:0u);Arg(mem,4,errors);
        Run(mem,Words);
        uint mismatch=0;
        if(verify) {
            // GPU reads every word. Also read one rotating 1 KiB block from
            // each segment to compare against the independent CPU generator.
            uint idx=Patterns.Mix(Rounds^offset)%(Words/SamplesPerSegment)*SamplesPerSegment;
            uint* actual=stackalloc uint[SamplesPerSegment];
            Check(clEnqueueReadBuffer(queue,buf,1,idx*4,SamplesPerSegment*4,actual,0,0,0));
            mismatch=Errors();
            uint hostErrors=0;
            for(uint i=0;i<SamplesPerSegment;i++) if(actual[i]!=Patterns.Word(offset+idx+i,Rounds)) hostErrors++;
            HostWords+=SamplesPerSegment;
            // One corrupted word may have been counted by both checks.
            if(mismatch!=0||hostErrors!=0) {
                MemoryFailure=$"Шаблон {Rounds%MemoryPatterns+1}/{MemoryPatterns}, "+
                    $"сегмент буфера {page+1}/{Segments}. Расхождения на GPU — {mismatch}, "+
                    $"в выборке CPU — {hostErrors} из {SamplesPerSegment}.";
                return Math.Max(mismatch,hostErrors);
            }
        } else Check(clFinish(queue));
        if(++page==pages.Count) {
            page=0;
            if(verify) Rounds++;
            verify=!verify;
        }
        return mismatch;
    }
    internal void CorruptFirstWord() {
        uint value=123;
        Check(clEnqueueWriteBuffer(queue,pages[0],1,0,4,&value,0,0,0));
    }
    public const long OpsPerDispatch=2L*4*256*Lanes;
    public uint ComputeStep(uint salt,int batches) {
        if(batches<1||batches>32) throw new ArgumentOutOfRangeException();
        var reference=Patterns.Reference(salt);
        fixed(float* ptr=reference) Check(clEnqueueWriteBuffer(queue,table,1,0,1024,ptr,0,0,0));
        Arg(compute,0,table);Arg(compute,1,salt);Arg(compute,2,errors);
        for(int i=0;i<batches;i++) Run(compute,Lanes);
        return Errors();
    }
    public void Dispose() {
        foreach(nint b in pages) clReleaseMemObject(b);
        pages.Clear();
        if(errors!=0) clReleaseMemObject(errors);
        if(integer!=0) clReleaseKernel(integer);
        if(output!=0) clReleaseMemObject(output);
        if(table!=0) clReleaseMemObject(table);
        if(mem!=0) clReleaseKernel(mem);
        if(compute!=0) clReleaseKernel(compute);
        if(prog!=0) clReleaseProgram(prog);
        if(queue!=0) clReleaseCommandQueue(queue);
        if(ctx!=0) clReleaseContext(ctx);
        ctx=queue=prog=mem=compute=errors=table=integer=output=0;
    }
}
