namespace ByteBridge;

// No work is submitted during this check. Reserve both physical memory
// and Windows commit for the render targets before enforcing StartMiB.
public static class GpuStartMemory {
    public const int WaitSeconds=20;
    public static long RenderMiB(int width,int height)=>
        width<=640?0:((long)width*height*32+1048575)/1048576;

    public static (long physical,long commit) Check(Report report,long renderMiB,
        Func<(long physical,long commit)> read,Action<int,long,long,long> waiting,Action pause,Action power){
        var values=report.Results;
        long required=GpuMemoryBudget.StartMiB+renderMiB;
        values["gpuStartRequiredMiB"]=required;
        values["gpuRenderReserveMiB"]=renderMiB;
        bool retry=report.Plan.DxOnly&&report.Plan.Seconds==120&&report.GraphicsApi=="OpenGL";
        bool previousReady=false;
        for(int i=0;;i++){
            power();
            var (physical,commit)=read();
            values["availableRamMiB"]=physical;
            values["availableCommitMiB"]=commit;
            if(i==0){
                values["gpuInitialRamMiB"]=physical;
                values["gpuInitialCommitMiB"]=commit;
            }
            values["gpuMemoryRetries"]=i;
            if(physical<=0||commit<=0)GpuMemoryBudget.Check(physical,commit,true);
            long available=Math.Min(physical,commit);
            bool ready=available>=required;
            if(ready&&(i==0||previousReady)){
                GpuMemoryBudget.Check(physical-renderMiB,commit-renderMiB,true);
                return (physical,commit);
            }
            if(!retry||i>=WaitSeconds*2){
                string resource=physical<=commit?"ОЗУ":"запас выделения Windows";
                string reason=ready?"Не подтверждён стабильный запас памяти.":
                    $"Не хватает {required-available} МиБ.";
                throw new Stop($"Недостаточно свободной памяти. {resource} · {available} МиБ. Для запуска нужно {required} МиБ, включая {renderMiB} МиБ для графики. {reason} Закройте лишние программы и повторите проверку.");
            }
            if(i%2==0)waiting(i/2,physical,commit,required);
            previousReady=ready;
            pause();
        }
    }
}
