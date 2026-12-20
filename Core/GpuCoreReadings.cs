namespace ByteBridge;

// Compare only channels describing the same adapter's *core*. A hotspot
// or memory junction normally runs at a different temperature. The existing
// per-source loss watchdog remains responsible for channels disappearing.
public sealed class GpuCoreReadings(Report report) {
    internal Action? SuspendSubmissions {get;set;}
    // Set only by a real, synchronous second poll. A repeated high,
    // a changed channel or a slow read may not qualify.
    internal bool ConfirmedEdgeFall {get;private set;}
    internal bool ConfirmedReview {get;private set;}
    // A single, older channel lag at the beginning of a short plateau
    // or a new one-degree high after one shallow dip. A review only
    // requests another physical poll. The governor still checks timing,
    // driver vetoes, the retained peak and the actual measured load.
    bool NeedsReview(Sample s,GpuThermals limits,double spread){
        if(!limits.ShortFlight||!limits.Tracked||!Consistent||limits.Resting||
           report.Samples.Count<6||s.Load is not (>=99 and <=100)||s.Mhz is not (>0 and <=30000)||
           s.Temp==null||s.Hotspot>=limits.Hotspot-16||s.MemoryC>=limits.Memory-16||
           s.CoreSources is not {BeforeRetry:null} source||Mask!=SourceMask(source)||Channels<2)return false;
        var samples=report.Samples;
        var last=samples[^1];
        bool edge=limits.RestC-s.Temp==2&&spread==0&&limits.Margin(s)>=12&&s.Temp-last.Temp==1;
        bool drift=limits.RestC-s.Temp==4&&spread<=1&&limits.Margin(s)>=14&&s.Temp-last.Temp==3&&
            samples[^2].Temp==s.Temp-1;
        if(!edge&&!drift)return false;
        // The short run begins exactly five readings back. Do not retry
        // an already-qualified long plateau or a series of low readings.
        if(edge&&samples[^6] is not {Phase:"render",Load:>=95 and <99,GpuCooling:false,
                Dispatch:{Duty:1,Overlap:true}})return false;
        int near=0;
        for(int i=1;i<=5;i++){
            var p=samples[^i];
            if(p is not {Phase:"render",Temp:not null,GpuCooling:false,Load:>=99 and <=100,
                Mhz:>0,Dispatch:{Duty:1,Overlap:true},CoreSources:{BeforeRetry:null} c}||
               SourceMask(c)!=Mask||p.Temp>=s.Temp||s.Temp-p.Temp>3||s.Mhz<p.Mhz*.95||
               s.Hotspot>p.Hotspot||s.MemoryC>p.MemoryC||
               i>1&&samples[^(i-1)].Sec-p.Sec is <=0 or >.30)return false;
            bool lag=p.Temp-c.Lhm>1||p.Temp-c.Nvml>1||p.Temp-c.Wddm>1;
            if(edge&&i==5){
                if(!lag||p.Temp-c.Lhm>3||p.Temp-c.Nvml>3||p.Temp-c.Wddm>3)return false;
            }else if(lag||edge&&s.Temp-p.Temp>2)return false;
            if(s.Temp-p.Temp==1)near++;
        }
        return near>=2;
    }
    static int SourceMask(CoreChannels c)=>(c.Lhm.HasValue?1:0)|(c.Nvml.HasValue?2:0)|(c.Wddm.HasValue?4:0);
    // A fan speed or PCIe query must not postpone a known thermal interlock.
    public void CheckBeforeTelemetry(GpuThermals limits,double? core,double? hot,double? memory){
        if(SuspendSubmissions==null)return;
        var last=report.Samples.LastOrDefault();
        if(core==null||core>=limits.RestC||hot>=limits.Hotspot-5||memory>=limits.Memory-5||
           core-last?.Temp>=12||hot-last?.Hotspot>=12||memory-last?.MemoryC>=12)
            SuspendSubmissions();
    }
    int disagreements,agreeing;
    string? primary;
    double? Select(CoreChannels c){
        if(primary==null){
            primary=report.Vendor=="NVIDIA"&&c.Nvml.HasValue?"NVML":
                c.Lhm.HasValue?"LibreHardwareMonitor":c.Wddm.HasValue?"Windows WDDM":"NVML";
            report.Field("Основной канал GPU",primary);
        }
        return primary switch{"NVML"=>c.Nvml,"Windows WDDM"=>c.Wddm,_=>c.Lhm};
    }
    // A single asynchronous mismatch is eligible for one immediate, no-submit
    // resample. Keep every upper bound and never count both polls as agreement.
    public Sample Resolve(Sample first,GpuThermals limits,Func<Sample> reread){
        var c=first.CoreSources!;
        var chosen=Select(c)??throw new Stop("Потерян основной канал температуры GPU.",protection:true);
        c=c with{PrimaryC=chosen};
        var s=first with{CoreSources=c};
        static double Range(CoreChannels x){
            var values=new[]{x.Nvml,x.Lhm,x.Wddm}.OfType<double>().ToArray();
            if(values.Length==0||values.Any(t=>!double.IsFinite(t)||t<5||t>145))
                throw new Stop("Некорректная температура GPU.",protection:true);
            return values.Max()-values.Min();
        }
        static double? Peak(double? a,double? b)=>a.HasValue&&b.HasValue?Math.Max(a.Value,b.Value):a??b;
        double spread=Range(c);
        // The first short taper sometimes catches the earlier (LHM)
        // channel at the peak and the later (NVML) channel already falling.
        // Freeze submissions before ONE fresh poll. Never lower a peak or
        // apply this path to an actual (>4 degree) channel dispute.
        var last=report.Samples.LastOrDefault();
        bool edge=limits.ShortFlight&&limits.Tracked&&Consistent&&!limits.Resting&&
            last is {Phase:"render",Dispatch:{Reason:"taper",Duty:>.94 and <.96},CoreSources:{BeforeRetry:null}}&&
            last.Temp==s.Temp&&s.Temp==limits.RestC-2&&limits.Margin(s)>=12&&
            spread is >=2 and <=4&&c.Wddm==null&&c.Lhm==s.Temp&&c.Nvml<c.Lhm&&
            c.Nvml<last.CoreSources.Nvml&&s.Load is >=85 and <=100&&s.Mhz>=last.Mhz*.95&&
            !(s.Hotspot>=limits.Hotspot-16||s.MemoryC>=limits.Memory-16);
        bool review=NeedsReview(s,limits,spread);
        if(spread>4||edge||review)SuspendSubmissions?.Invoke();
        if(edge||review||Consistent&&!limits.Resting&&spread is >4 and <10&&limits.Margin(s)>=16&&
           s.Temp<limits.RestC-5&&s.Load is >=0 and <=100&&s.Mhz is >0 and <=30000){
            limits.Check(s);
            var v=report.Results;
            v["gpuCoreSpreadC"]=Math.Max(v.GetValueOrDefault("gpuCoreSpreadC"),spread);
            v["dxSensorRetries"]=v.GetValueOrDefault("dxSensorRetries")+1;
            var start=System.Diagnostics.Stopwatch.GetTimestamp();
            var next=reread();
            var ms=System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            limits.Check(next);
            var n=next.CoreSources!;
            if(c.Lhm.HasValue!=n.Lhm.HasValue||c.Nvml.HasValue!=n.Nvml.HasValue||c.Wddm.HasValue!=n.Wddm.HasValue||
                next.Mhz is not (>0 and <=30000)||next.Load is not (>=0 and <=100)||Range(n)>=10||ms>=500)
                throw new Stop("Не удалось подтвердить показания GPU при повторном опросе.",protection:true);
            double current=Select(n)!.Value;
            if(review){
                // Never combine two reads into extra time at the target.
                // Freeze the queue, retain the hotter readings and weaker
                // load, and reject a late, rising or inconsistent second poll.
                if(first.Hotspot.HasValue&&!next.Hotspot.HasValue||first.MemoryC.HasValue&&!next.MemoryC.HasValue)
                    throw new Stop("Потерян датчик GPU при повторном опросе.",protection:true);
                Observe(n.Lhm,n.Nvml,n.Wddm);
                ConfirmedReview=ms<=90&&Spread<=1&&first.Temp-next.Temp is >=0 and <=1&&
                    next.Load>=99&&next.Mhz>=first.Mhz*.95&&
                    !(next.Hotspot>first.Hotspot||next.MemoryC>first.MemoryC);
                v["dxEarlyRetries"]=v.GetValueOrDefault("dxEarlyRetries")+1;
                if(ConfirmedReview)v["dxEarlyConfirmed"]=v.GetValueOrDefault("dxEarlyConfirmed")+1;
                return next with{Temp=Peak(first.Temp,next.Temp),Hotspot=Peak(first.Hotspot,next.Hotspot),
                    MemoryC=Peak(first.MemoryC,next.MemoryC),Load=Math.Min(first.Load!.Value,next.Load!.Value),
                    CoreSources=n with{PrimaryC=current,BeforeRetry=c,RetryMs=Math.Round(ms,3)}};
            }
            // The preferred path may be the lagging one. Accept catch-up to
            // the already observed high only with fresh agreement, no new peak.
            bool caughtUp=current>chosen&&current>=first.Temp-1&&next.Temp<=first.Temp;
            // LHM is polled first. On falling edges NVML can already see the
            // cooler value. Require the next LHM read to confirm the previous
            // NVML read and both fresh readings to agree. Retain the hot peak.
            bool falling=report.Samples.LastOrDefault()?.Temp is double prior&&first.Temp-prior<12&&
                c.Lhm>c.Nvml&&c.Wddm==null&&n.Lhm<=c.Lhm&&n.Nvml<=c.Nvml+1&&
                Math.Abs(n.Lhm!.Value-c.Nvml!.Value)<=1&&c.Lhm-n.Nvml<=10&&
                !(next.Hotspot>first.Hotspot||next.MemoryC>first.MemoryC);
            if(edge){
                // Even if the second reading is cooler, all safety checks
                // see the higher value from each source over both polls.
                Observe(n.Lhm,n.Nvml,n.Wddm);
                ConfirmedEdgeFall=ms<=90&&falling&&Spread<=1&&next.Temp<first.Temp&&
                    next.Mhz>=first.Mhz*.95&&next.Load is >=85 and <=100&&limits.Margin(next)>=12;
                v["dxEdgeRetries"]=v.GetValueOrDefault("dxEdgeRetries")+1;
                if(ConfirmedEdgeFall)v["dxEdgeConfirmed"]=v.GetValueOrDefault("dxEdgeConfirmed")+1;
                return next with{Temp=Peak(first.Temp,next.Temp),Hotspot=Peak(first.Hotspot,next.Hotspot),
                    MemoryC=Peak(first.MemoryC,next.MemoryC),CoreSources=n with{PrimaryC=current,BeforeRetry=c,RetryMs=Math.Round(ms,3)}};
            }
            bool matched=ms<=150&&Range(n)<=2&&limits.Margin(next)>=16&&
                (falling||(Math.Abs(current-chosen)<=4||caughtUp)&&Math.Abs(next.Temp!.Value-first.Temp!.Value)<=4);
            if(matched&&falling)v["dxAlignedFalling"]=v.GetValueOrDefault("dxAlignedFalling")+1;
            if(matched)v["dxSensorAligned"]=v.GetValueOrDefault("dxSensorAligned")+1;
            var evidence=matched?n:c;
            Observe(evidence.Lhm,evidence.Nvml,evidence.Wddm);
            return next with{Temp=Peak(first.Temp,next.Temp),Hotspot=Peak(first.Hotspot,next.Hotspot),
                MemoryC=Peak(first.MemoryC,next.MemoryC),CoreSources=n with{PrimaryC=current,BeforeRetry=c,RetryMs=Math.Round(ms,3)}};
        }
        Observe(c.Lhm,c.Nvml,c.Wddm);
        return s;
    }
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
        ConfirmedEdgeFall=ConfirmedReview=false;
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
