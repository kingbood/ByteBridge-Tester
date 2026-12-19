namespace ByteBridge;

// Compare only channels describing the same adapter's *core*. A hotspot
// or memory junction normally runs at a different temperature. The existing
// per-source loss watchdog remains responsible for channels disappearing.
public sealed class GpuCoreReadings(Report report) {
    int disagreements;
    public void Observe(double? lhm,double? nvml,double? windows) {
        double min=double.PositiveInfinity,max=double.NegativeInfinity;
        int count=0;
        void Include(double? reading){
            if(reading is not double c)return;
            if(!double.IsFinite(c)||c<5||c>145)throw new Stop("Некорректная температура ядра GPU.",protection:true);
            count++;min=Math.Min(min,c);max=Math.Max(max,c);
        }
        Include(lhm);Include(nvml);Include(windows);
        if(count==0)throw new Stop("Нет показаний температуры ядра GPU. Нагрузка снята.",protection:true);
        if(count<2){disagreements=0;return;}
        var v=report.Results;
        v["gpuCoreSpreadC"]=Math.Max(v.GetValueOrDefault("gpuCoreSpreadC"),max-min);
        // Asynchronous polls can disagree briefly. Abort immediately for
        // gross disagreement, otherwise require three consecutive readings.
        disagreements=max-min>=10?disagreements+1:0;
        if(max-min>=16||disagreements>=3){
            report.Field("Показания температуры ядра",$"От {min:0.#} до {max:0.#} °C");
            throw new Stop("Источники температуры ядра GPU расходятся. Нагрузка снята. Проверьте датчики.",protection:true);
        }
    }
}
