using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json.Serialization;

namespace ByteBridge;

// Detailed topology is local. Only the aggregate counters belong in a passport.
public sealed record CpuCoreReading(int Group,int Number,int Physical,int EfficiencyClass,
    double Sec=0,long Batches=0,int Errors=0,string State="pending");

public partial class Report {
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public CpuCoreReading[]? CpuCores {get;set;}
}

internal sealed class CpuTopology:IDisposable {
    internal readonly record struct Result(string State,double Seconds=0,string? Mismatch=null);
    internal interface IProbe:IDisposable {
        CpuCoreReading[] Rows {get;}
        Result Run(CpuCoreReading cpu);
    }
    readonly Report report;
    readonly IProbe? probe;
    readonly CpuCoreReading[] rows;
    readonly int[] siblingsLeft;
    int position,attempted,tested,physicalTested,skipped;
    long errors,batches;
    double seconds;

    public int Count=>rows.Length;
    public bool Available=>Count>skipped;
    public bool Exhausted=>attempted==Count;
    public bool Complete=>Count>0&&tested==Count&&errors==0;
    public CpuTopology(Report report):this(report,WindowsProbe.Open()){}
    internal CpuTopology(Report report,IProbe? probe){
        this.report=report;
        this.probe=probe;
        rows=probe?.Rows??[];
        // The currently observed machine can have a different online topology
        // after a reboot. Never credit a logical processor from an older run.
        report.CpuCores=Count>0?rows:null;
        siblingsLeft=new int[rows.Select(x=>x.Physical).Distinct().Count()];
        foreach(var cpu in rows){
            siblingsLeft[cpu.Physical]++;
            if(cpu.State=="restricted")skipped++;
        }
        attempted=skipped;
        Publish();
    }
    void Publish(){
        var v=report.Results;
        v["cpuCoreAvailable"]=Available?1:0;
        v["cpuCoreComplete"]=Complete?1:0;
        v["cpuLogicalTotal"]=Count;
        v["cpuLogicalTested"]=tested;
        v["cpuLogicalSkipped"]=skipped;
        v["cpuPhysicalTotal"]=siblingsLeft.Length;
        v["cpuPhysicalTested"]=physicalTested;
        v["cpuCoreErrors"]=errors;
        v["cpuCoreBatches"]=batches;
        v["cpuCoreSec"]=Math.Round(seconds,6);
    }
    // Called by Engine.Run after the normal power/temperature checks. The
    // regular CPU cycle and its timing, SHA and pass accounting stay separate.
    public bool Step(){
        if(!Available)return false;
        int index;
        CpuCoreReading cpu;
        do{
            index=position;
            position=(position+1)%Count;
            cpu=rows[index];
        }while(cpu.State is "restricted" or "unavailable");
        var result=probe!.Run(cpu);
        bool first=cpu.State=="pending";
        if(first)attempted++;
        if(result.Mismatch!=null){
            errors++;
            seconds+=result.Seconds;
            rows[index]=cpu with {State="error",Errors=cpu.Errors+1,Sec=cpu.Sec+result.Seconds};
            Publish();
            string origin=result.State=="error"?$"группа {cpu.Group}, логический процессор {cpu.Number}":"место выполнения не подтверждено";
            report.AssertCorrect(1,$"CPU · {origin}, {result.Mismatch}. ");
            // Keep visiting this logical CPU. An arithmetic fault is neither
            // an affinity failure nor grounds for skipping subsequent tests.
            return true;
        }
        if(result.State!="tested"){
            // A disappearing CPU must not leave the coverage marked complete.
            if(cpu.Batches>0){
                tested--;
                if(siblingsLeft[cpu.Physical]++==0)physicalTested--;
            }
            skipped++;
            rows[index]=cpu with {State=result.State};
            Publish();
            return false;
        }
        if(cpu.Batches==0){
            tested++;
            if(--siblingsLeft[cpu.Physical]==0)physicalTested++;
        }
        seconds+=result.Seconds;
        batches++;
        rows[index]=cpu with {State="tested",Sec=Math.Round(cpu.Sec+result.Seconds,7),Batches=cpu.Batches+1};
        Publish();
        return true;
    }
    public void Finish(bool required){
        if(Complete)return;
        string why=Count==0?"Windows не предоставила сведения о ядрах CPU.":
            $"Проверено логических процессоров {tested} из {Count}. Ограничено или недоступно {skipped}.";
        report.Miss(why);
        if(required)throw new Stop(why);
    }
    public void Dispose()=>probe?.Dispose();

    // SYSTEM_CPU_SET_INFORMATION is a sequence of variable-length records.
    // CoreIndex is only unique within one processor group. Do not equate SMT
    // siblings or a higher EfficiencyClass with any particular marketing name.
    internal static CpuCoreReading[] Parse(ReadOnlySpan<byte> data,HashSet<ushort> groups,
        ushort primary,ulong mask,HashSet<uint> defaults,HashSet<uint> selected){
        var cpus=new List<(ushort group,byte number,byte core,byte efficiency,bool allowed)>();
        var seen=new HashSet<(ushort,byte)>();
        var ids=new HashSet<uint>();
        while(!data.IsEmpty){
            if(data.Length<8)return [];
            int size=BinaryPrimitives.ReadInt32LittleEndian(data);
            if(size<8||size>data.Length)return [];
            if(BinaryPrimitives.ReadUInt32LittleEndian(data[4..])==0){
                if(size<20)return [];
                uint id=BinaryPrimitives.ReadUInt32LittleEndian(data[8..]);
                ushort group=BinaryPrimitives.ReadUInt16LittleEndian(data[12..]);
                byte number=data[14],flags=data[19];
                if(number>=64||!seen.Add((group,number))||!ids.Add(id))return [];
                bool reserved=(flags&2)!=0&&(flags&4)==0;
                bool allowed=!reserved&&groups.Contains(group)&&
                    (group!=primary||(mask&(1UL<<number))!=0)&&
                    (defaults.Count==0||defaults.Contains(id))&&(selected.Count==0||selected.Contains(id));
                cpus.Add((group,number,data[15],data[18],allowed));
            }
            data=data[size..];
        }
        var physical=new Dictionary<(ushort,byte),int>();
        return cpus.OrderBy(x=>x.group).ThenBy(x=>x.number).Select(x=>{
            var key=(x.group,x.core);
            physical.TryAdd(key,physical.Count);
            return new CpuCoreReading(x.group,x.number,physical[key],x.efficiency,State:x.allowed?"pending":"restricted");
        }).ToArray();
    }

    // One reproducible chunk. Check scalar products by partial products,
    // floats against a separate FP64 reference, and FP64 against integer sums.
    internal static string? CheckChunk(ulong seed,float[] reference,CpuMatrix matrix){
        for(uint i=0;i<16384;i++)
            if(!CpuIntegers.Verify(unchecked(seed*16384+i)))return $"целые числа, элемент {i+1}";
        for(int i=0;i<256;i++){
            int x=(int)((seed+(uint)i)&255);
            float value=1+x/1024f;
            for(int j=0;j<256;j++)value=MathF.FusedMultiplyAdd(value,1.0009765625f,0.0009765625f);
            if(value!=reference[x])return $"FP32, элемент {x+1}";
        }
        int bad=matrix.Verify((long)(seed%CpuMatrix.Side));
        return bad<0?null:$"FP64, элемент {bad+1}";
    }

    // Keep batches short. An inconclusive affinity check is never credited to
    // a processor, even if the arithmetic happened to produce the right answer.
    internal static Result Measure(CpuCoreReading cpu,Func<bool> here,Func<ulong,string?> check,Action restore){
        try{
            if(!here())return new Result("unavailable");
            long started=Stopwatch.GetTimestamp();
            ulong key=((ulong)cpu.Group<<40)|((ulong)cpu.Number<<34);
            for(uint i=0;i<64;i++){
                ulong seed=key|(((ulong)cpu.Batches*64+i)&((1UL<<34)-1));
                string? why=check(seed);
                double elapsed=Stopwatch.GetElapsedTime(started).TotalSeconds;
                if(why!=null)why+=$", набор {seed}";
                if(!here())return new Result("unavailable",0,why);
                if(why!=null)return new Result("error",elapsed,why);
                if(elapsed>=0.012||i==63)return new Result("tested",elapsed);
            }
            return new Result("unavailable");
        }finally{
            restore();
        }
    }

    // Pin only this private, synchronous worker. A process or thread pool
    // affinity change could constrain unrelated stages on multi-group systems.
    sealed class WindowsProbe:IProbe {
        [StructLayout(LayoutKind.Sequential)]
        struct GroupAffinity { public ulong Mask; public ushort Group,Reserved1,Reserved2,Reserved3; }
        [StructLayout(LayoutKind.Sequential)]
        struct ProcessorNumber { public ushort Group; public byte Number,Reserved; }
        const string Kernel="kernel32.dll";
        [DllImport(Kernel)] static extern nint GetCurrentThread();
        [DllImport(Kernel)] static extern nint GetCurrentProcess();
        [DllImport(Kernel)] static extern uint GetActiveProcessorCount(ushort group);
        [DllImport(Kernel)] static extern ushort GetActiveProcessorGroupCount();
        [DllImport(Kernel)] static extern bool GetProcessGroupAffinity(nint process,ref ushort count,[Out] ushort[] groups);
        [DllImport(Kernel)] static extern bool GetProcessAffinityMask(nint process,out ulong processMask,out ulong systemMask);
        [DllImport(Kernel)] static extern bool GetSystemCpuSetInformation([Out] byte[]? info,uint length,out uint bytes,nint process,uint flags);
        [DllImport(Kernel)] static extern bool GetProcessDefaultCpuSets(nint process,[Out] uint[] ids,uint max,out uint count);
        [DllImport(Kernel)] static extern bool GetThreadSelectedCpuSets(nint thread,[Out] uint[] ids,uint max,out uint count);
        [DllImport(Kernel)] static extern bool GetThreadGroupAffinity(nint thread,out GroupAffinity group);
        [DllImport(Kernel)] static extern bool SetThreadGroupAffinity(nint thread,in GroupAffinity group,out GroupAffinity previous);
        [DllImport(Kernel)] static extern void GetCurrentProcessorNumberEx(out ProcessorNumber actual);

        internal static IProbe? Open(){
            if(!OperatingSystem.IsWindowsVersionAtLeast(10)||!Environment.Is64BitProcess)return null;
            try{
                nint process=GetCurrentProcess(),thread=GetCurrentThread();
                uint active=GetActiveProcessorCount(ushort.MaxValue);
                ushort count=GetActiveProcessorGroupCount();
                if(count==0||active is 0 or >65536)return null;
                ushort[] groups=new ushort[count];
                if(!GetProcessGroupAffinity(process,ref count,groups)||count==0||count>groups.Length||
                   !GetThreadGroupAffinity(thread,out var caller))return null;
                // ProcessAffinityMask is not meaningful when threads already
                // span several processor groups. Bind failures are still checked.
                if(count==1){
                    if(!GetProcessAffinityMask(process,out ulong mask,out _)||mask==0)return null;
                    caller.Mask&=mask;
                }
                var defaults=new uint[active];
                var selected=new uint[active];
                if(!GetProcessDefaultCpuSets(process,defaults,active,out uint dc)||dc>active||
                   !GetThreadSelectedCpuSets(thread,selected,active,out uint sc)||sc>active)return null;
                GetSystemCpuSetInformation(null,0,out uint bytes,process,0);
                if(bytes is 0 or >4*1024*1024)return null;
                var raw=new byte[bytes];
                if(!GetSystemCpuSetInformation(raw,bytes,out uint written,process,0)||written>bytes)return null;
                var rows=Parse(raw.AsSpan(0,(int)written),groups.Take(count).ToHashSet(),caller.Group,caller.Mask,
                    defaults.Take((int)dc).ToHashSet(),selected.Take((int)sc).ToHashSet());
                if(rows.Length!=active)return null;
                return new WindowsProbe(rows);
            }catch(Exception e)when(e is EntryPointNotFoundException or DllNotFoundException or UnauthorizedAccessException){
                return null;
            }
        }

        public CpuCoreReading[] Rows {get;}
        readonly Thread worker;
        readonly AutoResetEvent start=new(false),done=new(false);
        readonly float[] reference=Patterns.Reference(0);
        readonly CpuMatrix matrix=new(0);
        volatile bool quitting;
        CpuCoreReading? next;
        Result result;
        Exception? error;
        WindowsProbe(CpuCoreReading[] rows){
            Rows=rows;
            worker=new Thread(Loop){IsBackground=true,Name="ByteBridge CPU"};
            worker.Start();
        }
        public Result Run(CpuCoreReading cpu){
            next=cpu;
            start.Set();
            if(!done.WaitOne(2000))throw new Stop("Проверка логического процессора не ответила за две секунды.",protection:true);
            if(error is Stop stop)throw stop;
            if(error!=null)throw new Stop($"Не удалось выполнить проверку CPU. {error.Message}");
            return result;
        }
        void Loop(){
            while(true){
                start.WaitOne();
                if(quitting)return;
                try{
                    result=Pinned(next!);
                }catch(Exception e){
                    error=e;
                }finally{
                    done.Set();
                }
            }
        }
        Result Pinned(CpuCoreReading cpu){
            var thread=GetCurrentThread();
            var target=new GroupAffinity{Group=(ushort)cpu.Group,Mask=1UL<<cpu.Number};
            GroupAffinity previous=default;
            bool Here(){
                GetCurrentProcessorNumberEx(out var current);
                return current.Group==target.Group&&current.Number==cpu.Number&&
                    GetThreadGroupAffinity(thread,out var actual)&&actual.Group==target.Group&&actual.Mask==target.Mask;
            }
            void Restore(){
                if(!SetThreadGroupAffinity(thread,in previous,out _)||!GetThreadGroupAffinity(thread,out var restored)||
                   restored.Group!=previous.Group||restored.Mask!=previous.Mask)
                    throw new Stop("Windows не восстановила исходную привязку потока CPU.",protection:true);
            }
            if(!SetThreadGroupAffinity(thread,in target,out previous))return new Result("restricted");
            return Measure(cpu,Here,seed=>CheckChunk(seed,reference,matrix),Restore);
        }
        public void Dispose(){
            quitting=true;
            start.Set();
            if(worker.Join(2200)){
                start.Dispose();
                done.Dispose();
            }
        }
    }
}
