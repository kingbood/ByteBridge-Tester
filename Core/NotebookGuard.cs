namespace ByteBridge;

// Bound a short cooling check separately from scored benchmark plans.
public static class NotebookGuard {
    // Product ceilings for the optional ten-second pulse only. The driver
    // limits already include a reserve. Never relax the existing GPU stop.
    public static int PairGpu(GpuThermals limits)=>Math.Min(65,limits.Core-6);
    public static int PairCpu(int? target,bool hasMargin=true)=>
        hasMargin && target is >=80 and <=110 ? Math.Clamp(target.Value-35,60,70):60;
    public static int MainCpu(int? target,bool hasMargin)=>
        !hasMargin?60:target is >=80 and <=110?Math.Min(70,target.Value-15):70;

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
        if(gpu.Temp>=PairGpu(limits)||limits.Margin(gpu)<=6||
           priorGpu?.Hotspot!=null&&gpu.Hotspot==null||
           priorGpu?.MemoryC!=null&&gpu.MemoryC==null||
           cpu.Temp-priorCpu?.Temp>=8||gpu.Temp-priorGpu?.Temp>=8)
            throw new Stop("Совместная проба остановлена. Проверьте охлаждение и датчики.",protection:true);
        if(priorGpu!=null)limits.CheckRise(priorGpu,gpu);
    }
}
