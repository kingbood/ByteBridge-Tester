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
