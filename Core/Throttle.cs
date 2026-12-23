namespace ByteBridge;

// Only decode live status bits. The sticky history bits of IA32_PACKAGE_THERM_STATUS,
// NVML idle/display/application clocks and Intel software frequency ranges aren't faults.
public readonly record struct ThrottleFlags(bool Thermal, bool? Power, bool? Slowdown) {
    public static ThrottleFlags Nvidia(ulong bits) =>
        new((bits & 0x60)!=0, (bits & 0x04)!=0, (bits & 0x88)!=0);
    public static ThrottleFlags IntelGpu(uint bits) =>
        new((bits & 0x08)!=0, (bits & 0x07)!=0, (bits & 0x10)!=0);
    public static ThrottleFlags? IntelPackage(uint bits) =>
        (bits & 0x80000000)==0 ? null : new((bits & 0x11)!=0, (bits & 0x400)!=0, (bits & 0x04)!=0);
}

public sealed class ThrottleMonitor(Report report) {
    public static Stop Lost(Report report,string channel) {
        report.Results["sensorLosses"]=report.Results.GetValueOrDefault("sensorLosses")+1;
        return new Stop($"Потерян канал контроля «{channel}». Нагрузка снята.");
    }

    public void Observe(string source,ThrottleFlags? flags) {
        var values=report.Results;
        bool graphics=report.Plan.Kind=="gpu";
        void Warning()=>values["gpuThrottleWarnings"]=values.GetValueOrDefault("gpuThrottleWarnings")+1;
        void Missing(){
            if(graphics)Warning();
            else values["throttleMissing"]=values.GetValueOrDefault("throttleMissing")+1;
        }
        if(flags is not { } sample) {
            if(values.ContainsKey("throttleReads"))Missing();
            return;
        }
        report.Field("Контроль троттлинга",source);
        void Count(string key,bool? value) {
            if(value.HasValue) values[key]=values.GetValueOrDefault(key)+(value.Value?1:0);
            else if(values.ContainsKey(key))Missing();
        }
        Count("throttleReads",true);
        Count("thermalFlags",sample.Thermal);
        Count("powerFlags",sample.Power);
        Count("slowdownFlags",sample.Slowdown);
        if(graphics){
            if(sample.Thermal||sample.Slowdown==true)Warning();
            return;
        }
        if(report.Plan.Kind is "cpu" or "ram")return;
        if(sample.Thermal) throw new Stop($"{source} сообщает о температурном ограничении. Проверьте охлаждение.");
        if(sample.Slowdown==true) throw new Stop($"{source} сообщает об аппаратном замедлении или сигнале защиты. Проверьте питание и охлаждение.");
    }
}
