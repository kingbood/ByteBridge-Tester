namespace ByteBridge;

// Bound a short cooling check separately from scored benchmark plans.
public static class NotebookGuard {
    public static int PairGpu(GpuThermals limits)=>limits.Core;
    public static int PairCpu(int? target,bool hasMargin=true)=>(int)Guard.Limit("cpu",target);
    public static int MainCpu(int? target,bool hasMargin)=>PairCpu(target,hasMargin);

    public static string? StartIssue(Sample cpu,Sample gpu,GpuThermals limits,bool paired,bool hasMargin=true,int? target=null) {
        string? CheckChannel(string name,double? value,int stop) =>
            value>=stop-8 && value<=145
                ? $"Недостаточный запас по температуре. {name} · {value:0.###} °C. Для старта нужно ниже {stop-8} °C."
                : null;
        return CheckChannel("Процессор",cpu.Temp,paired?PairCpu(target,hasMargin):MainCpu(target,hasMargin))
            ?? CheckChannel("Видеокарта",gpu.Temp,paired?PairGpu(limits):limits.Core)
            ?? CheckChannel("Горячая точка видеокарты",gpu.Hotspot,limits.Hotspot)
            ?? CheckChannel("Видеопамять",gpu.MemoryC,limits.Memory);
    }
    public static void Check(Sample cpu,Sample gpu,GpuThermals limits,bool paired,bool start,
                             Sample? priorCpu=null,Sample? priorGpu=null,bool hasMargin=true,int? target=null) {
        if(start&&StartIssue(cpu,gpu,limits,paired,hasMargin,target) is string reason)throw new Stop(reason,protection:true);
        Guard.Check(cpu,paired?PairCpu(target,hasMargin):MainCpu(target,hasMargin),start);
        limits.Check(gpu,start);
        if(!paired)return;
        if(priorGpu?.Hotspot!=null&&gpu.Hotspot==null||
           priorGpu?.MemoryC!=null&&gpu.MemoryC==null)
            throw new Stop("Совместная проба остановлена. Потерян термодатчик GPU.",protection:true);
    }
}
