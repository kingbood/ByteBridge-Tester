namespace ByteBridge;

// Bound a short cooling check separately from scored benchmark plans.
public static class NotebookGuard {
    public static void Check(Sample cpu,Sample gpu,GpuThermals limits,bool paired,bool start,
                             Sample? priorCpu=null,Sample? priorGpu=null) {
        Guard.Check(cpu,paired?60:70,start);
        limits.Check(gpu,start);
        if(!paired)return;
        if(gpu.Temp>=65||limits.Margin(gpu)<=6||
           priorGpu?.Hotspot!=null&&gpu.Hotspot==null||
           priorGpu?.MemoryC!=null&&gpu.MemoryC==null||
           cpu.Temp-priorCpu?.Temp>=8||gpu.Temp-priorGpu?.Temp>=8)
            throw new Stop("Совместная проба остановлена. Проверьте охлаждение и датчики.",protection:true);
        if(priorGpu!=null)limits.CheckRise(priorGpu,gpu);
    }
}
