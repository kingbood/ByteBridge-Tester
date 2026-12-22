namespace ByteBridge;

public static class GpuMemoryBudget {
    public const int LocalMaxMiB=32768;
    // Dedicated OpenCL buffers are written in place. Reserve potential Windows
    // commit for the entire target but measure actual RAM at every new page.
    public static int LocalGoal(double free)=>double.IsFinite(free)&&free>=512?
        (int)Math.Min(LocalMaxMiB,Math.Min(Math.Ceiling(free*.8),Math.Floor(free-256))):0;
    public static int LocalDriverMiB(long bytes)=>(int)Math.Clamp(Math.Ceiling(bytes/(1024d*1024)*.8),0,LocalMaxMiB);
    public const long StartMiB=512, ReserveMiB=384, StopMiB=256;
    public const int SegmentMiB=16, MinMiB=32, DefaultMaxMiB=8192, MaxMiB=16384;
    public static int LocalRequest(Plan plan,double? free,int safeMiB,bool shared) {
        if(plan.LocalGpu!="vram"||!plan.Valid())throw new Stop("Некорректный запрос VRAM.");
        if(plan.VramMiB>0)return plan.VramMiB;
        if(plan.VramPercent==0)return safeMiB;
        // UMA has no independent pool. Use the approved shared-memory
        // allowance, not the entire system RAM, as its reference.
        double basis=shared?safeMiB:free??throw new Stop("Нет данных о свободной VRAM. Выберите объём в МиБ.");
        if(!double.IsFinite(basis)||basis<=0)throw new Stop("Не удалось определить бюджет видеопамяти.");
        double requested=basis*plan.VramPercent/100;
        return (int)Math.Min(int.MaxValue,shared?Math.Floor(requested):Math.Ceiling(requested));
    }
    public static int LocalSize(int requested,int safeMiB,bool exact=false){
        int step=exact?1:SegmentMiB;
        int size=Math.Min(requested,safeMiB)/step*step;
        if(size<MinMiB)throw new Stop($"Для теста нужно не менее {MinMiB} МиБ. Проверьте объём и свободную память.");
        return size;
    }
    // Dedicated allocations are probed in 16 MiB steps. Account for the render
    // surfaces once. Shared or unknown adapters keep the conservative baseline.
    public const long ProbeStartMiB=ReserveMiB+SegmentMiB;
    public static (long Ram,long Commit) StartRequirements(long renderMiB,bool dedicated){
        if(renderMiB<0||renderMiB>int.MaxValue)throw new ArgumentOutOfRangeException(nameof(renderMiB));
        return ((dedicated?ProbeStartMiB:StartMiB)+renderMiB,StartMiB+renderMiB);
    }
    public static void CheckStart(long physical,long commit,long renderMiB,bool dedicated){
        Check(physical,commit);
        var need=StartRequirements(renderMiB,dedicated);
        if(physical<need.Ram||commit<need.Commit)
            throw new Stop($"Недостаточно свободной памяти. ОЗУ: {physical} из необходимых {need.Ram} МиБ. "+
                $"Запас выделения Windows: {commit} из необходимых {need.Commit} МиБ. "+
                "Закройте лишние программы и повторите проверку.");
    }
    public static void Check(long physicalMiB,long commitMiB,bool starting=false) {
        long minimum=starting?StartMiB:StopMiB;
        if(physicalMiB<=0||commitMiB<=0)
            throw new Stop("Windows не вернула доступный объём памяти. Перезапустите программу.");
        if(Math.Min(physicalMiB,commitMiB)<minimum)
            throw new Stop($"Недостаточно свободной памяти. ОЗУ: {physicalMiB} МиБ, запас выделения Windows: {commitMiB} МиБ. "+
                $"Нужно не менее {minimum} МиБ. Закройте браузер и другие программы или перезагрузите компьютер, затем запустите проверку снова.");
    }
    // Record the triggering sample before stopping. Never infer physical RAM
    // use from the VRAM buffer size or from Windows' remaining commit.
    public static void Observe(Report report,long physicalMiB,long commitMiB,string? phase=null) {
        var values=report.Results;
        void Minimum(string key,long value) {
            if(!values.TryGetValue(key,out var old)||value<old)values[key]=value;
        }
        if(physicalMiB>0&&commitMiB>0){
            Minimum("ramMinMiB",physicalMiB);
            Minimum("commitMinMiB",commitMiB);
            if(phase is "vram" or "stress" or "render" or "warmVram" or "bench")
                Minimum(phase+"RamMinMiB",physicalMiB);
        }
        Check(physicalMiB,commitMiB);
    }
    // Windows controls residency. Dedicated VRAM can still require host
    // backing when the driver evicts pages during the long DirectX phase.
    public static (int Size,int Reason) StressBudget(long physical,long commit,double? free,bool shared) {
        var baseline=Budget(physical,commit,free,shared,false);
        if(shared || free is not double available || physical<StartMiB || available<512)return baseline;
        // With <=1 GiB available, keep the target at most 1 GiB (half of
        // a 2 GiB card). Recover the usual budget gradually as RAM frees up.
        // This is an upper bound, never a minimum or a residency guarantee.
        long lowRamCap=1024+4*Math.Max(0,physical-1024);
        long host=Math.Min(commit-ReserveMiB,Math.Min(3*(physical-ReserveMiB),lowRamCap));
        double video=Math.Min(available*.8,available-256);
        double cap=Math.Min(DefaultMaxMiB,Math.Min(host,video));
        int size=(int)(cap/SegmentMiB)*SegmentMiB;
        if(size<=baseline.Size)return baseline;
        return (size,cap==DefaultMaxMiB?5:cap==video?3:host==commit-ReserveMiB?2:1);
    }
    public readonly record struct Allocation(int Size,int Reason,int Required,bool Probe,bool Exact=false) {
        public void CheckFit(int? restoredMiB=null) {
            // Keep historical checkpoint sizes and partial diagnostics for cards
            // beyond the 32-bit OpenCL word-index range. Never assert full coverage.
            if(restoredMiB is int prior) {
                if(prior<MinMiB||prior>(Exact?LocalMaxMiB:MaxMiB)||!Exact&&prior%SegmentMiB!=0)
                    throw new Stop("Параметры задания не совпали. Начните новый тест.");
                if(prior>Size)throw new Stop($"Недостаточно свободной памяти. Для продолжения нужен прежний буфер VRAM {prior} МиБ. "+
                    $"Сейчас доступно для теста {Size} МиБ. Закройте браузер и графические приложения и попробуйте продолжить снова.");
                return;
            }
            if(Required>(Exact?LocalMaxMiB:MaxMiB)||Size>=Required)return;
            string help=Reason switch {
                3=>"Закройте игры и другие программы, использующие видеокарту.",
                6=>"Драйвер OpenCL сообщает меньший объём. Сверьте характеристики и обновите драйвер.",
                4=>"Проверьте драйвер видеокарты и доступность показаний памяти.",
                _=>"Закройте браузер и лишние программы или перезагрузите компьютер."
            };
            throw new Stop($"Для оценки нужно проверить {Required} МиБ видеопамяти. Сейчас для теста доступно {Size} МиБ. {help} Повторите запуск.");
        }
    }

    // Only the measured allocation path may go beyond StressBudget. The 16 GiB
    // ceiling is exactly 2^32 words, the last index is UINT_MAX. A second sweep
    // of the same pages is never counted towards the requested capacity.
    public static Allocation PlanAllocation(long physical,long commit,double? free,bool shared,long? totalMiB,long openClBytes,bool localVram=false,bool fullCycle=false) {
        var (size,reason)=StressBudget(physical,commit,free,shared);
        int required=shared?128:totalMiB is >0 and <=1048576?
            Math.Max(MinMiB,(int)((totalMiB.Value+31)/32)*SegmentMiB):0;
        bool probe=false;
        if(!shared&&required>size&&required<=MaxMiB&&physical>=StartMiB&&free is >=512) {
            // Dedicated allocations need not be mirrored in physical system
            // memory. Try the minimum qualifying size ONLY with measured writes,
            // full commit backing, a known video budget and a live host reserve.
            // A low-RAM computer remains capped at 1 GiB. Large cards retain
            // the 3:1 guard and require sufficient RAM beyond that floor.
            long host=Math.Max(1024,Math.Min(3*(physical-ReserveMiB),1024+4*Math.Max(0,physical-1024)));
            double video=Math.Min(free.Value*.8,free.Value-256);
            double cap=Math.Min(host,Math.Min(commit-ReserveMiB,video));
            int target=(int)(Math.Min(cap,required)/SegmentMiB)*SegmentMiB;
            if(target>size) {
                size=target;
                reason=cap==video?3:cap==commit-ReserveMiB?2:1;
                probe=true;
            }
        }
        // Both full and local runs use the same measured allocation on a dedicated
        // device with a known budget. Require a live probe even for small requests.
        if((localVram||fullCycle)&&!shared&&required>0&&physical>=ProbeStartMiB&&commit>=StartMiB&&free is >=512) {
            int video=LocalGoal(free.Value);
            int driverMiB=LocalDriverMiB(openClBytes);
            int target=(int)Math.Min(Math.Min(video,driverMiB),commit-ReserveMiB);
            if(target>=MinMiB)
                return new(target,target==LocalMaxMiB?5:target==video?3:target==driverMiB?6:2,required,true,true);
        }
        int driver=OpenCl.PageLimit(openClBytes,shared,localVram)*SegmentMiB;
        if(size>driver){size=driver;reason=6;}
        return new(size,reason,required,probe);
    }

    // All probed pages remain allocated and are re-used for both memory stages.
    // Charge fresh physical/commit readings before every write and after the
    // final one. Refuse further growth under pressure, even with ample VRAM.
    // Only a fully placed prefix may be used if another segment cannot fit.
    // Unknown readings and any violation of the current reserve still stop.
    // At a pressure boundary, one final *short* page can still fit.
    // It must be the last one because all page offsets use SegmentMiB.
    public static int FinalPageMiB(int touched,int target,long physical,long commit,double? video){
        CheckProbe(touched,touched,physical,commit,video);
        double room=Math.Min(physical-ReserveMiB,Math.Min(commit-ReserveMiB,video!.Value-256));
        return (int)Math.Max(0,Math.Min(Math.Clamp(target-touched,0,SegmentMiB),Math.Floor(room)));
    }
    public static int GrowthLimit(int touched,int target,long physical,long commit,double? video) {
        CheckProbe(touched,touched,physical,commit,video);
        int next=Math.Clamp(target-touched,0,SegmentMiB);
        if(physical<ReserveMiB+next)return 1;
        if(commit-ReserveMiB<target-touched)return 2;
        if(video<256+next)return 3;
        return 0;
    }
    public static void CheckProbe(int touched,int target,long physical,long commit,double? video) {
        Check(physical,commit);
        int next=Math.Clamp(target-touched,0,SegmentMiB);
        if(Math.Min(physical,commit)<ReserveMiB+next||commit-ReserveMiB<target-touched)
            throw new Stop($"Нельзя безопасно выделить {target} МиБ для проверки видеопамяти. Закройте браузер и лишние программы и повторите запуск.");
        if(video is not double available||!double.IsFinite(available)||available<256+next)
            throw new Stop($"Для проверки {target} МиБ не хватает запаса видеопамяти. Закройте игры и графические программы и повторите запуск.");
    }
    public static int BufferMiB(long physicalMiB,long commitMiB,double? freeVramMiB,bool shared=false) =>
        Budget(physicalMiB,commitMiB,freeVramMiB,shared,true).Size;
    // The D3D device itself can consume some of the initial 512 MiB. Keep
    // small systems eligible only when a full reserve fits after setup.
    public static int AfterDeviceMiB(long physicalMiB,long commitMiB,double? freeVramMiB,bool shared) =>
        Budget(physicalMiB,commitMiB,freeVramMiB,shared,false).Size;
    public static (int Size,int Reason) Budget(long physicalMiB,long commitMiB,double? freeVramMiB,bool shared,bool starting) {
        Check(physicalMiB,commitMiB,starting);
        if(freeVramMiB.HasValue&&(!double.IsFinite(freeVramMiB.Value)||freeVramMiB.Value<=64))
            throw new Stop("Недостаточно свободной видеопамяти. Закройте игры и другие графические программы.");
        // Leave headroom for Windows and the driver, including host backing
        // for dedicated VRAM. Keep every allocation a whole 16 MiB page.
        long spare=Math.Min(physicalMiB,commitMiB)-ReserveMiB;
        long host=spare>=MinMiB?Math.Max(MinMiB,spare/4):0;
        // Only dedicated cards with a measured video budget can borrow
        // additional headroom. Keep the reserve and cap the increase.
        if(!shared&&freeVramMiB.HasValue&&host>0)
            host=Math.Max(host,Math.Min(spare/2,host+256));
        // The free-memory query is a snapshot, not an allocation guarantee.
        // Leave at least half the reported space and 64 MiB free, whichever
        // is greater. UMA and unknown budgets use the small profile.
        double video=freeVramMiB is double v?Math.Min(v/2,v-64):256;
        int cap=(int)(Math.Min(Math.Min(host,video),shared?256:DefaultMaxMiB)/SegmentMiB)*SegmentMiB;
        if(cap<MinMiB)throw new Stop("Недостаточно памяти для минимального буфера GPU. Закройте другие программы и повторите проверку.");
        int reason=physicalMiB<=commitMiB?1:2;
        if(video<host)reason=freeVramMiB.HasValue?3:4;
        if(Math.Min(video,host)>(shared?256:DefaultMaxMiB))reason=shared?4:5;
        return (cap,reason);
    }
}
