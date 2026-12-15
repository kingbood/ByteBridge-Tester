using LibreHardwareMonitor.Hardware;

namespace ByteBridge;
internal sealed partial class Worker {
    void Combined(Computer comp,Card card,GpuThermals limits,Func<Sample> read,Func<double?> free,Action check) {
        var cpus=comp.Hardware.Where(h=>h.HardwareType==HardwareType.Cpu).ToArray();
        if(cpus.Length!=1)throw new Stop("Для нагрузочного теста требуется один установленный процессор.");
        using var processor=new ProcessorMonitor(r,comp);
        var idle=processor.Read();
        double cpuLimit=processor.HasMargin||cpus[0].Name.Contains("Ryzen",StringComparison.OrdinalIgnoreCase)?75:60;
        var cycle=new CombinedCycle(r,cpuLimit,limits.Core,limits);
        Guard.Check(idle,cpuLimit,true);
        r.Field("CPU",cpus[0].Name);
        r.Field("CPU + GPU","Один поток FP64 и вычисления OpenCL · 60 с · без оценки БП");
        var mem=SystemMemory.Read();
        GpuMemoryBudget.Budget(mem.AvailableMiB,mem.CommitMiB,free(),false,false);
        using var workload=new OpenCl(card,GpuMemoryBudget.MinMiB,check);
        WarmSensors(comp);
        Identify();
        cycle.Run(processor.Read,read,s=>workload.ComputeStep(s,1),check,
            sample=>Send(new{type="sample",sample,counters=r.Results,r.Passes}));
    }
}
