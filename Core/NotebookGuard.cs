namespace ByteBridge;

// Bound a short cooling check separately from scored benchmark plans.
public static class NotebookGuard {
    public static string? StartIssue(Sample cpu,Sample gpu,GpuThermals limits,bool paired,bool hasMargin=true) {
        string? CheckChannel(string name,double? value,int stop) =>
            value>=stop-8 && value<stop
                ? $"Недостаточный запас по температуре. {name} · {value:0.###} °C. Для старта нужно ниже {stop-8} °C."
                : null;
        return CheckChannel("Процессор",cpu.Temp,paired||!hasMargin?60:70)
            ?? CheckChannel("Видеокарта",gpu.Temp,limits.Core)
            ?? CheckChannel("Горячая точка видеокарты",gpu.Hotspot,limits.Hotspot)
            ?? CheckChannel("Видеопамять",gpu.MemoryC,limits.Memory);
    }
    public static void Check(Sample cpu,Sample gpu,GpuThermals limits,bool paired,bool start,
                             Sample? priorCpu=null,Sample? priorGpu=null,bool hasMargin=true) {
        if(start&&StartIssue(cpu,gpu,limits,paired,hasMargin) is string reason)throw new Stop(reason,protection:true);
        if(!hasMargin)Guard.Check(cpu,60,start);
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
