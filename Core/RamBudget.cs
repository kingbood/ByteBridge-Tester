namespace ByteBridge;

// All sizes are MiB. A commit allowance is not a measurement of free RAM.
// Compute a request from the latter, then apply both independent ceilings.
internal readonly record struct RamBudget(int Target,int Planned,int Limit) {
    internal const int MinMiB=64, PageMiB=16, MaxMiB=128*1024;
    internal const int DefaultPercent=80;
    internal const int Physical=1, Commit=2, NoSensor=3, Allocation=4;
    internal static RamBudget Select(Plan plan,long physical,long commit,bool gentle,int reserve=RamReserve.Fallback) {
        GpuMemoryBudget.Check(physical,commit,true);
        if(!RamReserve.Valid(reserve)||gentle)reserve=RamReserve.Fallback;
        int percent=plan.RamPercent==0?DefaultPercent:plan.RamPercent;
        if(percent is <1 or >90 || plan.RamMiB!=0 &&
            (plan.RamPercent!=0||plan.RamMiB is <MinMiB or >MaxMiB||plan.RamMiB%PageMiB!=0))
            throw new Stop("Проверьте объём ОЗУ и единицу измерения.");
        int target=plan.RamMiB>0?plan.RamMiB:
            (int)(Math.Min(physical,100L*MaxMiB)*percent/100/PageMiB*PageMiB);
        target=Math.Min(target,MaxMiB);
        if(target<MinMiB)throw new Stop($"По выбранному проценту получается менее {MinMiB} МиБ. Увеличьте процент или выберите объём в МиБ.");
        long spare=Math.Min(physical-reserve,commit-GpuMemoryBudget.ReserveMiB);
        int planned=(int)Math.Min(target,spare/PageMiB*PageMiB);
        int limit=planned==target?0:physical-reserve<=commit-GpuMemoryBudget.ReserveMiB?Physical:Commit;
        if(gentle){
            // Preserve the original small sample when CPU temperature is missing.
            int sample=(int)Math.Clamp(spare/4/PageMiB*PageMiB,MinMiB,128);
            planned=Math.Min(planned,sample);
            limit=NoSensor;
        }
        return new(target,planned,limit);
    }

    internal static int ExpansionLimit(long physical,long commit,int reserve=RamReserve.Fallback) {
        return physical<reserve+PageMiB?Physical:commit<GpuMemoryBudget.ReserveMiB+PageMiB?Commit:0;
    }

    internal static bool ValidCheckpoint(long passes,Dictionary<string,double> values) {
        double V(string key)=>values.GetValueOrDefault(key,double.NaN);
        double size=V("bufferMiB"),free=V("availableRamMiB"),commit=V("availableCommitMiB");
        double reserve=values.GetValueOrDefault("ramReserveMiB",RamReserve.Fallback);
        if(!RamReserve.Valid(reserve)||values.ContainsKey("ramReserveMiB")&&
           (V("ramEngine")!=2||!RamReserve.Valid(V("ramReservePeakMiB"))||V("ramReservePeakMiB")<reserve||
           V("ramPressure") is not (0 or 1)||V("ramLegacyMiB")!=Math.Min(V("ramTargetMiB"),Math.Floor((Math.Min(free,commit)-384)/16)*16)))return false;
        if(passes is <2 or >uint.MaxValue||passes%2!=0||size%PageMiB!=0||size is <MinMiB or >MaxMiB||
           V("ramErrors")!=0||V("ramPatterns")!=12||V("ramVerifiedMiB")!=passes*size||
           V("ramInversions")!=passes||V("ramRestoredMiB")!=passes/2*size||
           free%1!=0||commit%1!=0||free<Math.Max(512,size+reserve)||commit<Math.Max(512,size+GpuMemoryBudget.ReserveMiB))return false;
        if(!values.ContainsKey("ramProof"))return size<=4096&&!values.ContainsKey("ramCheckedMiB");
        double prior=values.GetValueOrDefault("ramSeriesBase");
        return prior>=0&&prior%2==0&&prior<passes&&V("ramProof")==1&&V("ramCheckedMiB")==size&&
            V("ramCompletedPatterns")==Math.Min(12,passes-prior)&&
            V("ramTargetMiB")==Math.Min(MaxMiB,Math.Floor(free/20)*PageMiB)&&size<=V("ramTargetMiB")&&
            V("ramCoveragePct")==Math.Round(100*size/free,2)&&
            V("ramMinMiB")>=GpuMemoryBudget.StopMiB&&V("commitMinMiB")>=GpuMemoryBudget.StopMiB&&
            (size==V("ramTargetMiB")?V("ramLimit")==0:V("ramLimit") is Physical or Commit or Allocation||
                V("ramLimit")==RamReserve.Pressure&&V("ramPressure")==1);
    }
}
