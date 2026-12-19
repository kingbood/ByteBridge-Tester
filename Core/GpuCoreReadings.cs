namespace ByteBridge;

// Compare only channels describing the same adapter's *core*. A hotspot
// or memory junction normally runs at a different temperature. The existing
// per-source loss watchdog remains responsible for channels disappearing.
public sealed class GpuCoreReadings(Report report) {
    int disagreements,agreeing;
    readonly double?[] baseline=new double?[3];
    int changed;
    public double Spread {get;private set;}
    public int Channels {get;private set;}
    public int Mask {get;private set;}
    public void ResetWindow(){agreeing=changed=0;Array.Clear(baseline);}
    // These are two read paths, not necessarily different physical sensors.
    // Agreement is a consistency check, never a source of a thermal rating.
    public bool Consistent=>agreeing>=3&&System.Numerics.BitOperations.PopCount((uint)changed)>=2;
    public void Observe(double? lhm,double? nvml,double? windows) {
        double min=double.PositiveInfinity,max=double.NegativeInfinity;
        int count=0;
        void Include(double? reading){
            if(reading is not double c)return;
            if(!double.IsFinite(c)||c<5||c>145)throw new Stop("Некорректная температура ядра GPU.",protection:true);
            count++;min=Math.Min(min,c);max=Math.Max(max,c);
        }
        Include(lhm);Include(nvml);Include(windows);
        Mask=(lhm.HasValue?1:0)|(nvml.HasValue?2:0)|(windows.HasValue?4:0);
        Channels=count;
        Spread=max-min;
        if(count==0)throw new Stop("Нет показаний температуры ядра GPU. Нагрузка снята.",protection:true);
        if(count<2){disagreements=0;ResetWindow();return;}
        var v=report.Results;
        v["gpuCoreSpreadC"]=Math.Max(v.GetValueOrDefault("gpuCoreSpreadC"),max-min);
        // Asynchronous polls can disagree briefly. Abort immediately for
        // gross disagreement, otherwise require three consecutive readings.
        // Require three consecutive agreements on the same channels
        // and a real change on at least two of them under graphics load.
        if(max-min>4){
            ResetWindow();
            // The disputed poll never counts as agreement. Keep it as a
            // reference so a subsequent fall on BOTH channels is observable.
            baseline[0]=lhm;baseline[1]=nvml;baseline[2]=windows;
        }
        else{
            if(baseline[0].HasValue!=lhm.HasValue||baseline[1].HasValue!=nvml.HasValue||
                baseline[2].HasValue!=windows.HasValue)ResetWindow();
            void Track(int channel,double? reading){
                if(reading is not double c)return;
                baseline[channel]??=c;
                if(Math.Abs(c-baseline[channel]!.Value)>=1)changed|=1<<channel;
            }
            Track(0,lhm);Track(1,nvml);Track(2,windows);
            agreeing=Math.Min(3,agreeing+1);
        }
        disagreements=max-min>=10?disagreements+1:0;
        if(max-min>=16||disagreements>=3){
            report.Field("Показания температуры ядра",$"От {min:0.#} до {max:0.#} °C");
            throw new Stop("Источники температуры ядра GPU расходятся. Нагрузка снята. Проверьте датчики.",protection:true);
        }
    }
}
