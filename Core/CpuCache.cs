using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;

namespace ByteBridge;

// Size of one data/unified cache, not the sum of caches on the machine.
// Zero means that a level could not be identified reliably.
public sealed record CpuCacheInfo(int L1KiB,int L2KiB,int L3KiB,int LineBytes,
    int L1Sharing,int L2Sharing,int L3Sharing);

public sealed record CpuCachePlan(int KiBPerWorker,int TotalKiB,int LineBytes,
    int DetectedKiB,int Level,bool Limited);

public static class CpuCache {
    static readonly CpuCacheInfo Unknown=new(0,0,0,0,0,0,0);
    static readonly Lazy<CpuCacheInfo> Detected=new(Read);
    const int RelationCache=2;
    const int MaxBudgetKiB=128*1024;
    const int BufferTooSmall=122;

    [DllImport("kernel32.dll",SetLastError=true)]
    [return:MarshalAs(UnmanagedType.Bool)]
    static extern bool GetLogicalProcessorInformationEx(int relationship,[Out] byte[]? buffer,ref uint length);

    public static CpuCacheInfo Detect()=>Detected.Value;

    static CpuCacheInfo Read(){
        if(!OperatingSystem.IsWindows()||IntPtr.Size!=8)return Unknown;
        try {
            uint bytes=0;
            if(GetLogicalProcessorInformationEx(RelationCache,null,ref bytes)||
               Marshal.GetLastWin32Error()!=BufferTooSmall)return Unknown;
            for(int attempt=0;attempt<2;attempt++){
                if(bytes is <56 or >4*1024*1024)return Unknown;
                var records=new byte[bytes];
                if(GetLogicalProcessorInformationEx(RelationCache,records,ref bytes))
                    return bytes<=records.Length?Parse(records.AsSpan(0,(int)bytes)):Unknown;
                if(Marshal.GetLastWin32Error()!=BufferTooSmall)return Unknown;
            }
        }catch(Exception e)when(e is DllNotFoundException or EntryPointNotFoundException){}
        return Unknown;
    }

    static bool ValidLine(int n)=>n is >=16 and <=1024&&BitOperations.IsPow2(n);

    // x64 SYSTEM_LOGICAL_PROCESSOR_INFORMATION_EX, RelationCache.
    // Older Windows versions expose a single GROUP_AFFINITY and reserve
    // the GroupCount field. Never sum all per-core L1/L2 capacities.
    internal static CpuCacheInfo Parse(ReadOnlySpan<byte> records){
        Span<int> sizes=stackalloc int[4];
        Span<int> sharing=stackalloc int[4];
        sizes.Clear();sharing.Clear();
        int lineBytes=0;
        while(!records.IsEmpty){
            if(records.Length<56)return Unknown;
            int kind=BinaryPrimitives.ReadInt32LittleEndian(records);
            int bytes=BinaryPrimitives.ReadInt32LittleEndian(records[4..]);
            if(kind!=RelationCache||bytes<56||bytes>records.Length)return Unknown;
            var row=records[..bytes];
            records=records[bytes..];
            int level=row[8];
            int type=BinaryPrimitives.ReadInt32LittleEndian(row[16..]);
            int groups=BinaryPrimitives.ReadUInt16LittleEndian(row[38..]);
            if(groups==0)groups=1;
            if(groups>(bytes-40)/16)return Unknown;
            if(level is <1 or >3||type is not (0 or 2))continue;
            int line=BinaryPrimitives.ReadUInt16LittleEndian(row[10..]);
            uint size=BinaryPrimitives.ReadUInt32LittleEndian(row[12..]);
            if(!ValidLine(line)||size<1024||size%1024!=0)continue;
            int peers=0;
            for(int i=0;i<groups;i++)
                peers+=BitOperations.PopCount(BinaryPrimitives.ReadUInt64LittleEndian(row[(40+16*i)..]));
            if(peers==0)continue;
            // A migrated thread may land on the smaller of two core types.
            int kib=(int)(size/1024);
            sizes[level]=sizes[level]==0?kib:Math.Min(sizes[level],kib);
            sharing[level]=Math.Max(sharing[level],peers);
            lineBytes=Math.Max(lineBytes,line);
        }
        return new(sizes[1],sizes[2],sizes[3],lineBytes,sharing[1],sharing[2],sharing[3]);
    }

    public static CpuCachePlan Plan(int level,int workers,int safeMiB)=>Plan(Detect(),level,workers,safeMiB);
    internal static CpuCachePlan Plan(CpuCacheInfo info,int level,int workers,int safeMiB){
        if(workers is <1 or >32||safeMiB<=0)throw new Stop("Недостаточно памяти или неверно выбрано число потоков для проверки кэша.");
        var (size,sharing)=level switch {
            1=>(info.L1KiB,info.L1Sharing),2=>(info.L2KiB,info.L2Sharing),
            3=>(info.L3KiB,info.L3Sharing),
            _=>throw new Stop("Выберите кэш L1, L2 или L3.")
        };
        if(size<1||sharing<1||!ValidLine(info.LineBytes))
            throw new Stop($"Не удалось определить размер кэша L{level}. Выберите размер блока вручную.");
        // The working-set size targets a cache, but task migration,
        // hardware prefetch and shared caches prevent exclusive residency.
        int target=(int)(size*3L/(4*Math.Min(workers,sharing)));
        int budget=(int)Math.Min(MaxBudgetKiB,safeMiB*1024L);
        int perWorker=Math.Min(target,budget/workers);
        if(perWorker<1)throw new Stop($"Не удалось подобрать блок для L{level}. Уменьшите число потоков.");
        return new(perWorker,perWorker*workers,info.LineBytes,size,level,perWorker<target);
    }

    // Use a co-prime cache-line stride, alternating direction. Touch all
    // words exactly once even for a partial last line. The caller controls
    // the bounded batch size and owns the sample, pressure and stop checks.
    public static int Exchange(Span<uint> data,int start,uint generation,bool fixedData,int lineBytes=64){
        if(!ValidLine(lineBytes)||start<0||data.Length>int.MaxValue-start)
            throw new ArgumentOutOfRangeException();
        if(data.IsEmpty)return -1;
        int width=lineBytes/sizeof(uint),lines=1+(data.Length-1)/width;
        int stride=lines/2+1;
        while(stride<lines&&Gcd(stride,lines)!=1)stride++;
        if(stride>=lines)stride=1;
        bool reverse=(generation&1)!=0;
        int line=reverse?lines-1:0;
        uint prior=fixedData?0:unchecked(generation-1),next=fixedData?0:generation;
        for(int n=0;n<lines;n++){
            int first=line*width;
            int count=Math.Min(width,data.Length-first);
            for(int k=0;k<count;k++){
                int i=first+(reverse?count-1-k:k);
                uint address=(uint)(start+i);
                if(generation!=0&&Volatile.Read(ref data[i])!=Patterns.Mix(address^prior))return i;
                Volatile.Write(ref data[i],Patterns.Mix(address^next));
            }
            line+=reverse?-stride:stride;
            if(line<0)line+=lines;
            if(line>=lines)line-=lines;
        }
        return -1;
    }
    static int Gcd(int a,int b){while(b!=0)(a,b)=(b,a%b);return a;}
}
