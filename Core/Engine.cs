using System.Diagnostics;
using System.Security.Cryptography;

namespace ByteBridge;

// All workloads return to the thermal controller after one bounded unit of work.
public sealed class Engine(Report report, Action<Sample> notify, Action checkPower) {
    readonly Stopwatch clock = new();
    readonly RenderControl? control=report.Plan.Kind=="gpu"&&!report.Plan.DxProbe?new(report.Plan.SelectedMode):null;
    public void Run(Func<Sample> read, double limit, Func<double,string> stage, Func<double,double?> step, bool gentle=false) {
        void CheckDimm(Sample value) {
            if(report.Plan.Kind=="ram"&&value.MemoryC is double dimm) {
                if(!double.IsFinite(dimm)||dimm<5) throw new Stop("Нет достоверной температуры модуля ОЗУ.",protection:true);
                if(dimm>=65) throw new Stop("Температура модуля ОЗУ достигла 65 °C.",protection:true);
            }
        }
        report.Results["stopC"]=limit;
        var last=read() with {Phase="idle",Sec=0};
        report.Samples.Add(last); notify(last); checkPower();
        CheckDimm(last);
        if(!gentle || last.Temp.HasValue) Guard.Check(last,limit,true);
        if(control!=null)RenderControl.CheckStart(report.Plan.SelectedMode,last,limit);
        bool hasCore=last.Temp.HasValue, hasHot=last.Hotspot.HasValue, hasMem=last.MemoryC.HasValue;
        double next=0, activity=0, tm=0, sampleAt=0, waitCredit=0;
        double? rate=null;
        string? measuredPhase=null;
        var durations=new Dictionary<string,double>();
        string? durationKey=null,lastPhase=null;
        void Account(string phase,double begin) {
            // Include cooling pauses in each phase but exclude sensor reads.
            if(phase!=lastPhase) { lastPhase=phase;durationKey=phase+"Sec"; }
            var end=clock.Elapsed.TotalSeconds;
            durations[phase]=durations.GetValueOrDefault(phase)+(end-begin);
            report.Elapsed=Math.Round(end,3);
            report.Results[durationKey!]=Math.Round(durations[phase],6);
        }
        clock.Restart();
        while(true) {
            double sec=clock.Elapsed.TotalSeconds;
            if(sec>=next || sec>=report.Plan.Seconds) {
                sampleAt=sec;
                checkPower();
                var phase=stage(sec);
                var current=read() with {Sec=Math.Round(sec,3), Phase=phase, Rate=phase==measuredPhase?rate:null};
                var stamp=clock.Elapsed.TotalSeconds;
                if(stamp-tm>3) throw new Stop("Измерение заняло слишком много времени. Проверка прервана.",protection:true);
                tm=stamp; report.Elapsed=Math.Round(stamp,3);
                report.Samples.Add(current);notify(current);
                CheckDimm(current);
                if(!gentle || hasCore || current.Temp.HasValue) Guard.Check(current,limit);
                if((hasHot&&current.Hotspot==null)||(hasMem&&current.MemoryC==null)) throw new Stop("Потерян дополнительный термодатчик.",protection:true);
                if(current.Temp.HasValue && last.Temp.HasValue && current.Temp-last.Temp>15 && current.Temp>limit-10)
                    throw new Stop("Быстрый рост температуры у порога остановки.",protection:true);
                if(control!=null && phase=="render"){
                    control.Observe(current,limit);
                    report.Results["dxCooling"]=control.Cooling?1:0;
                    if(control.Cooling)report.Results["dxCoolingSamples"]=report.Results.GetValueOrDefault("dxCoolingSamples")+1;
                }
                hasCore|=current.Temp.HasValue;hasHot|=current.Hotspot.HasValue;hasMem|=current.MemoryC.HasValue;
                next=stamp+.75;last=current;
                if(stamp>=report.Plan.Seconds) break;
            }
            // Slow batches can require several seconds of cooling. Wait in
            // short slices so temperature, power and memory are still polled.
            if(waitCredit>=.001 || (gentle&&waitCredit>0)) {
                double start=clock.Elapsed.TotalSeconds;
                var span=Math.Min(waitCredit,Math.Min(.2,Math.Min(next,report.Plan.Seconds)-start));
                if(span>0) Thread.Sleep(Math.Max(1,(int)(span*1000)));
                // Windows may round a short sleep up by one timer tick.
                // Count this idle time once, never bank long scheduler stalls.
                bool credit=measuredPhase=="render"&&control?.CanCreditSleep==true;
                waitCredit=Math.Max(credit?-.016:0,waitCredit-(clock.Elapsed.TotalSeconds-start));
                Account(report.Plan.Kind=="ram"?measuredPhase!:stage(start),start);
                continue;
            }
            double duty=gentle?.06:Guard.Duty(sec,last.Temp!.Value,limit);
            if(!gentle && report.Plan.Kind=="gpu") {
                if(last.Hotspot is double hot) duty=Math.Min(duty,Guard.Duty(sec,hot,92));
                if(last.MemoryC is double memory) duty=Math.Min(duty,Guard.Duty(sec,memory,88));
            }
            if(report.Plan.Kind=="ram"&&last.MemoryC is double dimm)
                duty=Math.Min(duty,Guard.Duty(sec,dimm,65));
            var begin=clock.Elapsed.TotalSeconds;
            if(begin-sampleAt>2.5) throw new Stop("Нет свежей температуры.",protection:true);
            measuredPhase=stage(begin);
            if(measuredPhase=="render"&&control!=null) duty=duty<.78?Math.Min(duty,control.Duty):control.Duty;
            if(waitCredit<0&&(measuredPhase!="render"||control?.CanCreditSleep!=true||duty<control.Duty))waitCredit=0;
            try {
                rate=step(begin);
                double cost=clock.Elapsed.TotalSeconds-begin;
                activity+=cost;
                waitCredit+=Math.Max(gentle?.020:0,Math.Max(cost,.0001)*(1/duty-1));
            } finally {
                Account(measuredPhase,begin);
            }
        }
        report.Results["activeSec"]=Math.Round(activity,3);
    }
    public void Gpu(OpenCl gpu,Func<Sample> read,double limit,Func<int,double> render) {
        report.Results["vramBufferMiB"]=gpu.MiB;
        report.Results["vramPatterns"]=OpenCl.MemoryPatterns;
        report.Results["vramSegments"]=gpu.Segments;
        var schedule=RenderControl.Schedule(report.Plan.Seconds);
        double? renderStart=null,renderEnd=null;
        string Phase(double t) {
            if(t<schedule.Vram)return "vram";
            if(t<schedule.Vram+schedule.Compute)return "stress";
            renderStart??=t;
            if(t-renderStart.Value<schedule.Render)return "render";
            // Include sensor polling and cooling in elapsed stage time.
            // dxActiveSec separately records render and comparison work.
            if(renderEnd==null){
                renderEnd=t;
                report.Results["renderSec"]=Math.Round(t-renderStart.Value,6);
                report.Results["dxCooling"]=0;
            }
            return t<report.Plan.Seconds-schedule.Bench?"warmVram":"bench";
        }
        int batches=1; bool preflight=true;
        double time=0,renderTime=0;long runs=0, dispatches=0, integers=0;
        uint? warmStart=null;
        void Verify(string field,uint errors,string label) {
            report.Results[field]=errors;
            report.AssertCorrect(errors,label+" · ");
        }
        void Memory(string? phase) {
            bool checking=gpu.Verifying;
            uint errors=gpu.MemoryStep();
            if(checking) {
                report.Results["vramHostWords"]=gpu.HostWords;
                if(errors!=0) report.Field("VRAM · место расхождения",gpu.MemoryFailure);
                Verify("vramErrors",errors,"VRAM");
            }
            report.Results["vramRounds"]=gpu.Rounds;
            if(phase=="vram")report.Results["vramInitialRounds"]=gpu.Rounds;
            if(phase=="warmVram")report.Results["vramWarmRounds"]=gpu.Rounds-warmStart!.Value;
        }
        void CheckRender() {
            // Count only frames for which both renders were read and compared.
            double frames=report.Results.GetValueOrDefault("dxFrames");
            if(renderEnd==null || renderTime<=0 || frames<Math.Ceiling(Math.Min(60,report.Plan.Seconds/8d)) ||
               !report.Results.TryGetValue("dxErrors",out var errors) || errors!=0 ||
               report.Results.GetValueOrDefault("dxPixels")!=frames*report.Plan.Width*report.Plan.Height)
                throw new Stop("Не удалось проверить достаточно пар кадров Direct3D 11.");
        }
        Run(read,limit,Phase,t=>{
            if(preflight) {
                var diff=gpu.ComputeStep(0,1);
                report.Results["gpuPreflightErrors"]=diff;
                if(diff!=0) throw new Stop("Пробная сверка OpenCL не совпала с эталоном. Нагрузка снята. Сохраните JSON для диагностики. Причина может быть в драйвере, программе или оборудовании.");
                preflight=false;
                return null;
            }
            string phase=Phase(t);
            if(phase=="vram"){ Memory(phase);return null; }
            if(report.Results.GetValueOrDefault("vramInitialRounds")<OpenCl.MemoryPatterns)
                throw new Stop("Не завершена первая серия из 12 шаблонов VRAM.");
            if(phase=="render") {
                if(integers==0||runs==0) throw new Stop("Не завершён вычислительный этап OpenCL.");
                var start=Stopwatch.GetTimestamp();
                int iterations=control!.Iterations;
                double pairsPerSecond=render(iterations);
                control.PairCompleted(Stopwatch.GetElapsedTime(start).TotalSeconds);
                report.Results["dxMaxIterations"]=Math.Max(iterations,report.Results.GetValueOrDefault("dxMaxIterations"));
                renderTime+=Stopwatch.GetElapsedTime(start).TotalSeconds;
                report.Results["dxActiveSec"]=Math.Round(renderTime,6);
                return pairsPerSecond;
            }
            if(phase=="warmVram") {
                if(warmStart==null) {
                    CheckRender();
                    gpu.BeginMemoryCycle();warmStart=gpu.Rounds;
                }
                Memory(phase);return null;
            }
            if(phase=="bench"&&report.Results.GetValueOrDefault("vramWarmRounds")<OpenCl.MemoryPatterns)
                throw new Stop("Не завершена сверка 12 шаблонов VRAM после прогрева.");
            if(runs>0&&runs%32==0)Memory(null);
            if(runs%64==0){
                Verify("integerErrors",gpu.IntegerStep((uint)runs),"Целочисленная сверка GPU с CPU");
                report.Results["integerRuns"]=++integers;
            }
            var st=Stopwatch.GetTimestamp();
            Verify("computeErrors",gpu.ComputeStep((uint)runs++,batches),"Вычисления OpenCL");
            var seconds=Stopwatch.GetElapsedTime(st).TotalSeconds;
            var speed=Math.Round(batches*OpenCl.OpsPerDispatch/Math.Max(.000001,seconds)/1e9,2);
            if(phase=="bench") {time+=seconds; dispatches+=batches;}
            batches=seconds<.002?Math.Min(batches*2,32):seconds>.015?Math.Max(1,batches/2):batches;
            report.Passes=runs;
            return speed;
        });
        CheckRender();
        if(report.Results.GetValueOrDefault("vramWarmRounds")<OpenCl.MemoryPatterns||integers==0||dispatches==0||time<=0)
            throw new Stop("Недостаточно проходов по VRAM или измерений скорости.");
        report.Results["checkedGflops"]=Math.Round(dispatches*OpenCl.OpsPerDispatch/time/1e9,2);
    }
    public void Cpu(Func<Sample> read, double limit) {
        int n=Math.Clamp(Environment.ProcessorCount-1,1,32);
        var blocks=Enumerable.Range(0,n).Select(Patterns.Block).ToArray();
        var hashes=blocks.Select(b=>SHA256.HashData(b)).ToArray();
        // Independent double reference for binary32 results, generated once.
        var expected=Patterns.Reference(0);
        long bytes=0;
        double time=0;
        report.Results["workers"]=n;
        Run(read,limit,t=>t<30?"ramp":t<report.Plan.Seconds*.8?"stress":"bench",t=>{
            int errors=0,floatErrors=0,integerErrors=0;
            var st=Stopwatch.GetTimestamp();
            Parallel.For(0,n,new ParallelOptions{MaxDegreeOfParallelism=n},i=>{
                for(int lane=0;lane<64;lane++) {
                    if(!CpuIntegers.Verify((ulong)((report.Passes/4+i)*64+lane))) Interlocked.Increment(ref integerErrors);
                    int x=(int)((report.Passes/4+i+lane)&255);
                    float value=1+x/1024f;
                    for(int step=0;step<256;step++)value=MathF.FusedMultiplyAdd(value,1.0009765625f,0.0009765625f);
                    if(value!=expected[x])Interlocked.Increment(ref floatErrors);
                }
                Span<byte> digest=stackalloc byte[32];
                for(int j=0;j<4;j++) {
                    SHA256.HashData(blocks[i],digest);
                    if(!digest.SequenceEqual(hashes[i])) Interlocked.Increment(ref errors);
                }
            });
            report.Results["shaErrors"]=errors;
            report.Results["cpuFloatErrors"]=floatErrors;
            report.Results["cpuFloatChecks"]=(report.Passes/4+n)*64;
            report.Results["cpuIntegerChecks"]=(report.Passes/4+n)*64;
            report.Results["cpuIntegerErrors"]=integerErrors;
            report.AssertCorrect(errors+floatErrors+integerErrors,"SHA-256, FP32 и целые числа · ");
            var delta=Math.Max(Stopwatch.GetElapsedTime(st).TotalSeconds,.000001);
            report.Passes+=n*4;
            if(t>=report.Plan.Seconds*.8) {time+=delta;bytes+=n*4*blocks[0].Length;}
            return Math.Round(n*2/delta,2);
        });
        if(time==0) throw new Stop("Нет измерений SHA-256.");
        report.Results["sha256MiBs"]=Math.Round(bytes/time/1048576,2);
    }
    internal static int RamBuffer(long physical,long commit,bool gentle) {
        GpuMemoryBudget.Check(physical,commit,true);
        long headroom=Math.Min(physical,commit)-GpuMemoryBudget.ReserveMiB;
        // Limit the first allocation to 64 MiB on a small machine. The
        // working set and commit are rechecked before touching each MiB.
        return (int)Math.Clamp(headroom/4/16*16,64,gentle?128:4096);
    }
    public void Ram(Func<Sample> read,Func<(long physical,long commit)> available,bool gentle) {
        var before=available();
        report.Results["availableRamMiB"]=before.physical;
        report.Results["availableCommitMiB"]=before.commit;
        int mib=RamBuffer(before.physical,before.commit,gentle);
        if(gentle) report.Miss("Полная нагрузка ОЗУ без термодатчика CPU недоступна");
        report.Results["bufferMiB"]=mib;
        report.Results["ramPatterns"]=12;
        var buffer=GC.AllocateUninitializedArray<uint>(mib*262144);
        int start=0; uint pass=0;
        bool verify=false;
        Run(read,Math.Min(70,Guard.Limit("ram")),_=>verify?"verify":"fill",t=>{
            var now=available();
            GpuMemoryBudget.Check(now.physical,now.commit);
            var slice=buffer.AsSpan(start,Math.Min(262144,buffer.Length-start));
            var stamp=Stopwatch.GetTimestamp();
            if(verify) {
                var errors=Patterns.Verify(slice,(uint)start,pass);
                report.Results["ramErrors"]=errors;
                report.AssertCorrect(errors,"ОЗУ · ");
            }
            else Patterns.Fill(slice,(uint)start,pass);
            if((start+=slice.Length)==buffer.Length) {
                start=0;
                if(verify) {
                    report.Passes=++pass;
                    report.Results["ramVerifiedMiB"]=report.Passes*mib;
                }
                if(gentle&&pass>=8) throw new Stop("Проверены восемь шаблонов на малой выборке. Без температуры CPU полный тест ОЗУ недоступен.");
                verify=!verify;
            }
            return Math.Round(1/Math.Max(.000001,Stopwatch.GetElapsedTime(stamp).TotalSeconds),2);
        },gentle);
        if(pass<12) throw new Stop("Не все 12 шаблонов ОЗУ проверены.");
        if(gentle) throw new Stop("Проверена только малая выборка ОЗУ без интенсивной нагрузки. Термодатчик CPU недоступен.");
    }
}
