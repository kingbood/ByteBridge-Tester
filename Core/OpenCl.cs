using System.Runtime.InteropServices;
using System.Text;
using System.Runtime.CompilerServices;
[assembly: InternalsVisibleTo("Checks")]
namespace ByteBridge;

public record Card(nint Id, string Name, uint Vendor, long Bytes, int? Bus, string Driver, long? Luid=null, bool Shared=false){
    public GraphicsAddress? Address {get;init;}
    public string? Uuid {get;init;}
    public string? PhysicalKey {get;init;}
    public bool WindowsIntegrated {get;init;}
    public int DisplayX {get;init;}
    public int DisplayY {get;init;}
}
public unsafe sealed partial class OpenCl : IDisposable {
    const string Lib="OpenCL.dll";
    const int Words=VramEvidence.Words, Size=Words*sizeof(uint);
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
    // First reporting lane owns the diagnostic words. The counter keeps
    // counting all mismatches until the end of this bounded dispatch.
    void compare_word(uint i,uint expected,uint actual,volatile __global uint* errors) {
        if(actual!=expected && atomic_inc(errors)==0u) {
            errors[1]=i;
            errors[2]=expected;
            errors[3]=actual;
        }
    }
    // Unlike the original address-dependent walk, an entire allocation now
    // also sees one uniform active (or cleared) bit, moved each cycle.
    uint extra_word(uint i,uint pass,uint high) {
        uint slot=pass%12u, cycle=pass/12u;
        uint val=slot<5u ? (i^(i>>1))^(high*0x85ebca6bu)^((cycle+1u)*0x9e3779b9u) : 1u<<(cycle&31u);
        return (slot&2u)!=0u ? ~val : val;
    }
    __kernel void memory(__global uint* data, uint pass, uint baseIndex,
                         uint op, volatile __global uint* errors, uint keep, uint high) {
        uint i=get_global_id(0);
        uint x=pattern(i+baseIndex,pass);
        if(op==1u) compare_word(i,x,data[i],errors);
        else if(op==2u) {
            compare_word(i,x,data[i],errors);
            data[i]=extra_word(i+baseIndex,pass,high);
        } else if(op==3u) {
            compare_word(i,extra_word(i+baseIndex,pass-1u,high),data[i],errors);
            data[i]=x;
        }
        else if(keep>=20u || i%20u!=keep) data[i]=x;
    }
    // The in-order queue completes all neighbour writes before this kernel.
    // First verify the held 1/20 against the previous pass, then complete
    // the inversion. The regular verify still checks every word afterwards.
    __kernel void retained(__global uint* data,uint pass,uint baseIndex,
                           volatile __global uint* errors,uint keep) {
        uint i=keep+20u*get_global_id(0);
        compare_word(i,pattern(i+baseIndex,pass-1u),data[i],errors);
        data[i]=pattern(i+baseIndex,pass);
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
    [DllImport(Lib)] static extern int clGetCommandQueueInfo(nint queue,uint key,nuint n,nint* data,nuint* actual);
    [DllImport(Lib)] static extern nint clGetExtensionFunctionAddressForPlatform(nint platform,string name);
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
                var uuid=Info(id,0x106a);
                var address=GraphicsAddress.FromOpenCl(pci,bus);
                list.Add(new(id,name,vendor,BitConverter.ToInt64(Info(id,0x101f)),bus,Text(id,0x102d),luid,shared){
                    Address=address,Uuid=uuid.Length==16?Wire.Id(Convert.ToHexString(uuid)):null
                });
            }
        }
        return list;
    }
    // cl_khr_d3d11_sharing provides a direct mapping on legacy integrated
    // drivers that expose neither a device LUID nor a PCI bus number.
    public static bool SharesAdapter(Card card,nint adapter){
        if(card.Id==0||adapter==0)return false;
        try{
            nint platform=0;
            if(clGetDeviceInfo(card.Id,0x1031,(nuint)sizeof(nint),&platform,null)!=0||platform==0)return false;
            var ptr=clGetExtensionFunctionAddressForPlatform(platform,"clGetDeviceIDsFromD3D11KHR");
            if(ptr==0)return false;
            nint* ids=stackalloc nint[64];
            uint n=0;
            var query=(delegate* unmanaged[Stdcall]<nint,uint,nint,uint,uint,nint*,uint*,int>)ptr;
            if(query(platform,0x401a,adapter,0x401c,64,ids,&n)!=0||n>64)return false;
            for(int i=0;i<n;i++)if(ids[i]==card.Id)return true;
        }catch(EntryPointNotFoundException){}
        return false;
    }
    nint ctx,queue,prog,mem,retained,compute,errors,table,integer,output;
    readonly uint[] words=new uint[Lanes];
    readonly uint[] hostReads;
    readonly List<nint> pages=[];
    public int Segments=>pages.Count;
    public int MiB {get;private set;}
    int PageWords(int index)=>Math.Min(Words,(MiB-index*GpuMemoryBudget.SegmentMiB)*262144);
    public long HostWords {get;private set;}
    public long HostCoverageKiB {get;private set;}
    public uint RetentionRounds {get;private set;}
    public uint AddressRounds {get;private set;}
    public uint WalkingRounds {get;private set;}
    public string? MemoryFailure {get;private set;}
    public static int PageLimit(long bytes,bool shared,bool localVram=false) =>
        (int)Math.Clamp((shared?bytes/2:bytes/5*4)/Size,0,(shared?256:localVram?GpuMemoryBudget.LocalMaxMiB:GpuMemoryBudget.MaxMiB)/GpuMemoryBudget.SegmentMiB);
    public OpenCl(Card card,int maxMiB=256,Action? checkMemory=null,Action<int>? probe=null,bool localVram=false,Func<bool>? endGrowth=null,Func<int>? finalPage=null) {
        nint id=card.Id;
        int code;
        try {
            ctx=clCreateContext(0,1,&id,0,0,&code); Check(code);
            queue=clCreateCommandQueue(ctx,id,0,&code); Check(code);
            nint executing=0;
            Check(clGetCommandQueueInfo(queue,0x1091,(nuint)sizeof(nint),&executing,null));
            GpuSelection.ConfirmQueue(id,executing);
            if(card.Uuid!=null&&Wire.Id(Convert.ToHexString(Info(id,0x106a)))!=card.Uuid)
                throw new Stop("OpenCL · физическое устройство изменилось после выбора.",protection:true);
            var bytes=Encoding.UTF8.GetBytes(Source+"\0");
            fixed(byte* ptr=bytes) {
                var s=ptr;
                prog=clCreateProgramWithSource(ctx,1,&s,null,&code); Check(code);
            }
            Check(clBuildProgram(prog,1,&id,"",0,0));
            mem=clCreateKernel(prog,"memory",&code); Check(code);
            retained=clCreateKernel(prog,"retained",&code); Check(code);
            compute=clCreateKernel(prog,"compute",&code); Check(code);
            integer=clCreateKernel(prog,"integer_check",&code); Check(code);
            output=clCreateBuffer(ctx,1,Lanes*4,null,&code); Check(code);
            uint* zero=stackalloc uint[4]{0,0,0,0};
            errors=clCreateBuffer(ctx,33,16,zero,&code); Check(code);
            table=clCreateBuffer(ctx,1,1024,null,&code); Check(code);
            // Separate allocations keep dispatches short on older GPUs. The
            // global word index spans the entire allocation, not each page.
            int budget=Math.Min(maxMiB,probe==null?GpuMemoryBudget.DefaultMaxMiB:localVram?GpuMemoryBudget.LocalMaxMiB:GpuMemoryBudget.MaxMiB);
            int count=Math.Min(PageLimit(card.Bytes,card.Shared,localVram),budget/GpuMemoryBudget.SegmentMiB);
            bool exact=localVram&&!card.Shared&&probe!=null&&endGrowth!=null;
            if(exact){
                budget=Math.Min(budget,GpuMemoryBudget.LocalDriverMiB(card.Bytes));
                count=(budget+GpuMemoryBudget.SegmentMiB-1)/GpuMemoryBudget.SegmentMiB;
                if(budget<GpuMemoryBudget.MinMiB)throw new Stop("Недостаточно доступной видеопамяти.");
            }
            if(count*GpuMemoryBudget.SegmentMiB<GpuMemoryBudget.MinMiB) throw new Stop("Недостаточно доступной видеопамяти.");
            hostReads=new uint[count];
            probe?.Invoke(0);
            for(int p=0;p<count;p++) {
                checkMemory?.Invoke();
                int size=exact?Math.Min(GpuMemoryBudget.SegmentMiB,budget-MiB):GpuMemoryBudget.SegmentMiB;
                bool last=exact&&finalPage?.Invoke() is >0;
                if(last)size=Math.Min(size,finalPage!());
                nint buffer=clCreateBuffer(ctx,1,(nuint)size*1048576,null,&code);
                Check(code); pages.Add(buffer);MiB+=size;
                if(probe!=null) {
                    // clCreateBuffer may defer allocation until first use. Fill
                    // each page with absolute indices, in place, with no host copy.
                    // This is a placement probe, not a verified test round.
                    Arg(mem,0,buffer);Arg(mem,1,8u);Arg(mem,2,unchecked((uint)p*Words));Arg(mem,6,(uint)(((ulong)p*Words)>>32));
                    Arg(mem,3,0u);Arg(mem,4,errors);Arg(mem,5,VramEvidence.Stride);
                    Run(mem,(nuint)PageWords(p));
                    Check(clFinish(queue));
                    probe(MiB);
                    if(exact&&(last||endGrowth!()))break;
                }
            }
            checkMemory?.Invoke();
        } catch { Dispose(); throw; }
    }
    static void Arg<T>(nint k,uint idx,T value) where T:unmanaged => Check(clSetKernelArg(k,idx,(nuint)sizeof(T),&value));
    void Run(nint k,nuint n) => Check(clEnqueueNDRangeKernel(queue,k,1,null,&n,null,0,0,0));
    // VRAM and FMA use the same device-side atomic counter. Clear it only
    // after a mismatch, before the next dispatch. This keeps the first
    // mismatch reportable even if a subsequent driver operation fails.
    bool resetErrors;
    void PrepareErrors() {
        if(!resetErrors)return;
        uint zero=0;
        Check(clEnqueueWriteBuffer(queue,errors,1,0,4,&zero,0,0,0));
        resetErrors=false;
    }
    uint Errors() {
        uint value;
        Check(clEnqueueReadBuffer(queue,errors,1,0,4,&value,0,0,0));
        resetErrors=value!=0;
        return value;
    }
    int page;
    bool verify,holdNeighbours,pendingExtra;
    public uint Rounds {get;private set;}
    // Discard any partial write/verify pair at a phase boundary. A fresh
    // cycle always writes all pages before it verifies the first one.
    public void ResumeRounds(Dictionary<string,double> values){
        // Discard any partial page sweep. Refill all new buffers before the next verify.
        BeginMemoryCycle();
        Rounds=checked((uint)values.GetValueOrDefault("vramRounds"));
        AddressRounds=checked((uint)values.GetValueOrDefault("vramAddressRounds"));
        WalkingRounds=checked((uint)values.GetValueOrDefault("vramWalkingRounds"));
        RetentionRounds=checked((uint)values.GetValueOrDefault("vramRetentionRounds"));
        Array.Fill(hostReads,Rounds);
        HostWords=(long)Rounds*Segments*SamplesPerSegment;
        HostCoverageKiB=0;
        for(int i=0;i<Segments;i++)
            HostCoverageKiB+=Math.Min((long)Rounds,PageWords(i)/SamplesPerSegment);
    }
    public void BeginMemoryCycle() {page=0; verify=false;holdNeighbours=false;pendingExtra=false;}
    public bool Verifying=>verify;
    // Read the cursor only after MemoryStep has completed. Rewrites and
    // additional patterns never increase distinct bytes touched by this run.
    internal static (int Written,int Compared) MemoryProgress(int sizeMiB,int nextPage,bool reading,uint rounds){
        int prefix=Math.Min(sizeMiB,nextPage*GpuMemoryBudget.SegmentMiB);
        return (rounds>0||reading?sizeMiB:prefix,rounds>0?sizeMiB:reading?prefix:0);
    }
    internal (int Written,int Compared) Transfers=>MemoryProgress(MiB,page,verify,Rounds);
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
        PrepareErrors();
        nint buf=pages[page];
        int pageWords=PageWords(page), blocks=pageWords/SamplesPerSegment;
        // A segment never crosses a 2^32-word boundary. Base passes 8/9
        // identify the low word, extra Gray tags distinguish equal lows in different banks.
        ulong offset=(ulong)page*Words;
        uint low=unchecked((uint)offset);
        uint keep=holdNeighbours&&!verify ? VramEvidence.ProtectedStart(offset,RetentionRounds):VramEvidence.Stride;
        // 0 write, 1 verify, 2 verify then fill extra, 3 verify extra then
        // write. No extra allocation or larger dispatch. All segments must
        // finish operation 2 before any segment can start operation 3.
        uint op=verify?(VramEvidence.ExtraAfter(Rounds)?2u:1u):pendingExtra?3u:0u;
        Arg(mem,0,buf);Arg(mem,1,Rounds);Arg(mem,2,low);Arg(mem,6,(uint)(offset>>32));Arg(mem,3,op);Arg(mem,4,errors);
        Arg(mem,5,keep);
        uint mismatch=0,hostErrors=0;
        VramMismatch? hostFault=null;
        if(verify||pendingExtra) {
            // Read BEFORE an in-place transition. Extra tests independently
            // recheck the same window and never inflate base sample coverage.
            uint idx=VramEvidence.SampleWord(offset,hostReads[page]-(pendingExtra?1u:0u),blocks);
            uint* actual=stackalloc uint[SamplesPerSegment];
            Check(clEnqueueReadBuffer(queue,buf,1,idx*4,SamplesPerSegment*4,actual,0,0,0));
            hostErrors=VramEvidence.VerifyHost(new ReadOnlySpan<uint>(actual,SamplesPerSegment),offset+idx,
                pendingExtra?Rounds-1:Rounds,out hostFault,pendingExtra);
            if(verify) {
                if(hostReads[page]++<blocks)HostCoverageKiB++;
                HostWords+=SamplesPerSegment;
            }
        }
        Run(mem,(nuint)pageWords);
        if(verify||pendingExtra)mismatch=Errors();
        else if(holdNeighbours) {
            Arg(retained,0,buf);Arg(retained,1,Rounds);Arg(retained,2,low);
            Arg(retained,3,errors);Arg(retained,4,keep);
            Run(retained,VramEvidence.ProtectedCount(keep,(uint)pageWords));
            mismatch=Errors();
        } else Check(clFinish(queue));
        if((mismatch!=0||hostErrors!=0)&&MemoryFailure==null) {
            var detail=pendingExtra?$"{ExtraName(Rounds-1)}, CPU {hostErrors}/{SamplesPerSegment}." :
                verify?$"Шаблон {Rounds%MemoryPatterns+1}/{MemoryPatterns}, CPU {hostErrors}/{SamplesPerSegment}." :
                $"Удержание Modulo 20, смещение {RetentionRounds%VramEvidence.Stride}.";
            MemoryFailure=$"Сегмент {page+1}/{Segments}, проход {Rounds+1}. {detail} GPU: {mismatch}. Смещения от начала тестового буфера.";
            if(mismatch!=0) {
                uint* fault=stackalloc uint[3];
                // A failed supplemental read must not mask a confirmed fault.
                if(clEnqueueReadBuffer(queue,errors,1,4,12,fault,0,0,0)==0&&fault[0]<pageWords)
                    MemoryFailure+=" "+new VramMismatch(offset+fault[0],fault[1],fault[2]).Describe("GPU");
            }
            if(hostFault is {} f)MemoryFailure+=" "+f.Describe("CPU");
        }
        // Even a mismatching pass performed its writes in-place. Advance
        // exactly once so the following page sees the expected pattern.
        if(++page==pages.Count) {
            page=0;
            if(verify) {
                if(holdNeighbours)RetentionRounds++;
                // Only protect cells after a complete, verified pass 11.
                // A phase boundary discards any pending protection.
                holdNeighbours=Rounds%MemoryPatterns==10;
                pendingExtra=VramEvidence.ExtraAfter(Rounds);
                Rounds++;
            } else if(pendingExtra) {
                if((Rounds-1)%MemoryPatterns<5)AddressRounds++;
                else WalkingRounds++;
                pendingExtra=false;
            }
            verify=!verify;
        }
        // A GPU and a host mismatch may concern the same word.
        return Math.Max(mismatch,hostErrors);
    }
    static string ExtraName(uint pass) => (pass%MemoryPatterns) switch {
        1=>"Адресный код Грея", 3=>"Инверсия кода Грея",
        5=>"Бегущая единица", _=>"Бегущий ноль"
    };
    internal void CorruptFirstWord() {
        uint value=123;
        Check(clEnqueueWriteBuffer(queue,pages[0],1,0,4,&value,0,0,0));
    }
    public const long OpsPerDispatch=2L*4*256*Lanes;
    public uint ComputeStep(uint salt,int batches) {
        if(batches<1||batches>32) throw new ArgumentOutOfRangeException();
        PrepareErrors();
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
        if(retained!=0) clReleaseKernel(retained);
        if(compute!=0) clReleaseKernel(compute);
        if(prog!=0) clReleaseProgram(prog);
        if(queue!=0) clReleaseCommandQueue(queue);
        if(ctx!=0) clReleaseContext(ctx);
        ctx=queue=prog=mem=retained=compute=errors=table=integer=output=0;
    }
}
