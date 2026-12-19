namespace ByteBridge;

public static class GpuMemoryBudget {
    public const long StartMiB=512, ReserveMiB=384, StopMiB=256;
    public const int SegmentMiB=16, MinMiB=32, MaxMiB=8192;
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
        double cap=Math.Min(MaxMiB,Math.Min(host,video));
        int size=(int)(cap/SegmentMiB)*SegmentMiB;
        if(size<=baseline.Size)return baseline;
        return (size,cap==MaxMiB?5:cap==video?3:host==commit-ReserveMiB?2:1);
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
        int cap=(int)(Math.Min(Math.Min(host,video),shared?256:MaxMiB)/SegmentMiB)*SegmentMiB;
        if(cap<MinMiB)throw new Stop("Недостаточно памяти для минимального буфера GPU. Закройте другие программы и повторите проверку.");
        int reason=physicalMiB<=commitMiB?1:2;
        if(video<host)reason=freeVramMiB.HasValue?3:4;
        if(Math.Min(video,host)>(shared?256:MaxMiB))reason=shared?4:5;
        return (cap,reason);
    }
}
