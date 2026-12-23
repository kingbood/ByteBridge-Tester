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
    internal bool ConfirmedBand {get;private set;}
    internal bool ConfirmedCooling {get;private set;}
    // The sensor callback does not own the session clock. If the stamped
    // sample arrived late, restore the original disagreement before the
    // thermal guard chooses its rest threshold or considers a restart.
    internal void CheckReviewTime(Sample s,Sample? prior){
        if(!ConfirmedCooling||prior!=null&&s.Sec-prior.Sec is >0 and <=.35)return;
        if(s.CoreSources?.BeforeRetry is not {} first)
            throw new Stop("Нет времени подтверждения температуры GPU.",protection:true);
        Observe(first.Lhm,first.Nvml,first.Wddm);
    }
    enum Review { None, History, Band, Cooling, AlignedFall, Asynchronous }
    // Decide whether to suspend the queue for ONE independent sensor poll.
    // The sample has no timestamp until Engine stamps it. All windows here
    // end at the previous observation. The governor checks the final gap.
    Review ReviewFor(Sample s,GpuThermals limits,double spread){
        var rows=report.Samples;
        if(!limits.ShortFlight||!limits.Tracked||!Consistent||limits.Resting||Channels<2||
           rows.Count<2||s.Load is not (>=85 and <=100)||s.Mhz is not (>0 and <=30000)||
           s.Temp==null||s.Hotspot>=limits.Hotspot-16||s.MemoryC>=limits.Memory-16||
           s.CoreSources is not {BeforeRetry:null} source||Mask!=SourceMask(source)||
           rows[^1] is not {Phase:"render",GpuCooling:false,Temp:not null,
               CoreSources:{BeforeRetry:null},Dispatch:{Duty:>=.85}} last||
           s.Mhz<last.Mhz*.95||s.Hotspot>last.Hotspot||s.MemoryC>last.MemoryC)return Review.None;
        double room=limits.RestC!.Value-s.Temp.Value;
        if(room<2||limits.Margin(s)<12)return Review.None;
        // A disagreement over four degrees is not a usable temperature.
        // Only a second pair tracking the cooler reading can confirm a fall.
        // A hotter, stale or still disputed pair invokes the original hold.
        if(spread is >4 and <=6&&room>=5&&limits.Margin(s)>=15&&s.Temp<last.Temp&&
           last.Dispatch.Duty<1&&limits.CoreReadings!.Spread<=1&&
           rows[^2] is {Phase:"render",GpuCooling:false,Dispatch:{Duty:>=.85},CoreSources:{BeforeRetry:null}} prev&&
           prev.Temp>=last.Temp&&last.Sec-prev.Sec is >0 and <=.35&&
           Mask==SourceMask(prev.CoreSources)&&Mask==SourceMask(last.CoreSources))
            return Review.Cooling;

        bool band=spread is >=2 and <=4&&room==2&&Math.Abs(s.Temp.Value-last.Temp.Value)<=2;
        bool atEdge=spread==0&&room==2&&s.Temp-last.Temp==1;
        bool drift=spread<=1&&room==4&&limits.Margin(s)>=14&&s.Temp-last.Temp==3&&
            rows[^2].Temp==s.Temp-1;
        if(!band&&(!(atEdge||drift)||s.Load<99))return Review.None;
        // Use elapsed time rather than a fixed index or one particular
        // previous utilization. A confirmed grant must be recent and on
        // the same sensor paths. No carry across stops or repeated retries.
        int near=0,count=0,skew=0;
        double age=0,lastTime=last.Sec;
        for(int i=rows.Count-1;i>=0;i--){
            var p=rows[i];
            if(last.Sec-p.Sec>2.1)break;
            if(p is not {Phase:"render",Temp:not null,GpuCooling:false,Load:>=85 and <=100,
                Mhz:>0,Dispatch:{Duty:>=.85},CoreSources:{BeforeRetry:null} c}||
               SourceMask(c)!=Mask||lastTime-p.Sec>.35||s.Mhz<p.Mhz*.95||
               s.Hotspot>p.Hotspot||s.MemoryC>p.MemoryC)break;
            double gap=s.Temp.Value-p.Temp.Value;
            bool lag=p.Temp-c.Lhm>1||p.Temp-c.Nvml>1||p.Temp-c.Wddm>1;
            if(band){
                if(gap<0||gap>3||lag)break;
                if(gap==0&&p.Dispatch.Reason is ("taper" or "thermal"))return count>=2&&p.Dispatch.Duty>=.90?Review.Band:Review.None;
                if(p.Load>=99&&p.Dispatch.Overlap&&gap<=1)near++;
            }else{
                if(p.Load<99||!p.Dispatch.Overlap||p.Dispatch.Duty!=1||gap<=0||gap>3||lastTime-p.Sec>.30)break;
                if(lag){
                    if(!atEdge||count<4||p.Temp-c.Lhm>3||p.Temp-c.Nvml>3||p.Temp-c.Wddm>3)return Review.None;
                    skew++;
                }else if(atEdge&&gap>2)break;
                if(gap==1)near++;
            }
            age=last.Sec-p.Sec;
            lastTime=p.Sec;
            count++;
            if(!band&&age>=.95)break;
        }
        if(band)return near>=4&&age>=1?Review.Band:Review.None;
        return age>=.95&&count>=5&&near>=2&&(drift||skew==1)?Review.History:Review.None;
    }
    internal static int SourceMask(CoreChannels c)=>(c.Lhm.HasValue?1:0)|(c.Nvml.HasValue?2:0)|(c.Wddm.HasValue?4:0);
    // A fan speed or PCIe query must not postpone a known thermal interlock.
    public void CheckBeforeTelemetry(GpuThermals limits,double? core,double? hot,double? memory){
        if(SuspendSubmissions==null)return;
        if(limits.Standalone){
            if(core>=limits.Core||hot>=limits.Hotspot||memory>=limits.Memory)SuspendSubmissions();
            return;
        }
        var last=report.Samples.LastOrDefault();
        if(core==null||core>=limits.RestC||hot>=limits.Hotspot-GpuThermals.Reserve||memory>=limits.Memory-GpuThermals.Reserve||
           !report.Plan.FixedFlow&&(core-last?.Temp>=12||hot-last?.Hotspot>=12||memory-last?.MemoryC>=12))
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
        if(report.Plan.FixedFlow||limits.MonitoredCycle||limits.Standalone){
            // Several valid driver interfaces can sample at different times.
            // Keep the high reading for protection and let the next normal
            // poll update agreement. No queue hold or extra vote is needed.
            Observe(c.Lhm,c.Nvml,c.Wddm);
            double hottest=Math.Max(c.Lhm??0,Math.Max(c.Nvml??0,c.Wddm??0));
            return first with{Temp=Math.Max(hottest,first.Temp??0),CoreSources=c};
        }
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
            last is {Phase:"render",Dispatch:{Reason:"taper" or "thermal",Duty:>.94 and <.96},CoreSources:{BeforeRetry:null}}&&
            last.Temp==s.Temp&&s.Temp==limits.RestC-2&&limits.Margin(s)>=12&&
            spread is >=2 and <=4&&c.Wddm==null&&c.Lhm==s.Temp&&c.Nvml<c.Lhm&&
            c.Nvml<last.CoreSources.Nvml&&s.Load is >=85 and <=100&&s.Mhz>=last.Mhz*.95&&
            !(s.Hotspot>=limits.Hotspot-16||s.MemoryC>=limits.Memory-16);
        // The driver interfaces do not sample simultaneously. During a
        // measured pass one brief discrepancy may be checked with the grant
        // revoked. No retries on a new/lost source, repeated discrepancies,
        // an unqualified pair, a large difference or a thermal alarm.
        Review review;
        if(limits.FullQueueActive){
            if(spread>4)SuspendSubmissions?.Invoke();
            if(!(spread is >4 and <10 && SuspendSubmissions!=null && limits.Tracked && Consistent &&
                 Mask==SourceMask(c) && c.BeforeRetry==null &&
                 last is {Phase:"render",GpuCooling:false,CoreSources:{BeforeRetry:null},Dispatch:{Duty:1}} &&
                 s.Load is >=0 and <=100 && s.Mhz is >0 and <=30000 &&
                 limits.Margin(s)>GpuThermals.Reserve && s.Temp<limits.RestC-GpuThermals.Reserve &&
                 s.Temp-last.Temp<12 && !(s.Hotspot-last.Hotspot>=12||s.MemoryC-last.MemoryC>=12))){
                Observe(c.Lhm,c.Nvml,c.Wddm);
                return s;
            }
            review=Review.Asynchronous;
        }else{
            review=edge?Review.AlignedFall:ReviewFor(s,limits,spread);
            if(review==Review.None&&Consistent&&!limits.Resting&&spread is >4 and <10&&limits.Margin(s)>=16&&
               s.Temp<limits.RestC-5&&s.Load is >=0 and <=100&&s.Mhz is >0 and <=30000)
                review=Review.Asynchronous;
            if(spread>4||review!=Review.None)SuspendSubmissions?.Invoke();
        }
        if(review!=Review.None){
            limits.Check(s);
            var v=report.Results;
            void Count(string key)=>v[key]=v.GetValueOrDefault(key)+1;
            v["gpuCoreSpreadC"]=Math.Max(v.GetValueOrDefault("gpuCoreSpreadC"),spread);
            Count("dxSensorRetries");
            var start=System.Diagnostics.Stopwatch.GetTimestamp();
            var next=reread();
            var ms=System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            // Wall time with submissions revoked is not proof of GPU idle.
            if(last?.Phase=="render")v["dxReviewReadSec"]=v.GetValueOrDefault("dxReviewReadSec")+ms/1000;
            if(limits.FullQueueActive)limits.CheckFullQueue(next);
            else limits.Check(next);
            if(next.CoreSources is not {} n||SourceMask(c)!=SourceMask(n))
                throw new Stop("Не удалось подтвердить показания GPU · при повторном опросе изменился набор термодатчиков.",protection:true);
            double retrySpread=Range(n);
            v["gpuCoreSpreadC"]=Math.Max(v["gpuCoreSpreadC"],retrySpread);
            if(first.Hotspot.HasValue&&!next.Hotspot.HasValue||first.MemoryC.HasValue&&!next.MemoryC.HasValue||
               retrySpread>=10||ms>=500)
                throw new Stop("Не удалось подтвердить показания GPU при повторном опросе.",protection:true);
            double current=Select(n)!.Value;
            // Every retry produces exactly one observation. Never discard a
            // hot reading, load dip or clock drop when a sensor is polled twice.
            var combined=next with{Temp=Peak(first.Temp,next.Temp),Hotspot=Peak(first.Hotspot,next.Hotspot),
                MemoryC=Peak(first.MemoryC,next.MemoryC),
                Load=first.Load is >=0 and <=100&&next.Load is >=0 and <=100?Math.Min(first.Load.Value,next.Load.Value):null,
                Mhz=first.Mhz is >0 and <=30000&&next.Mhz is >0 and <=30000?Math.Min(first.Mhz.Value,next.Mhz.Value):null,
                CoreSources=n with{PrimaryC=current,BeforeRetry=c,RetryMs=Math.Round(ms,3)}};
            if(limits.FullQueueActive){
                // Accept convergence only within the observed temperature
                // band. The monitor still applies its original poll timestamp
                // and all limits to the hottest value from either reading.
                if(ms>150||retrySpread>2||next.Temp>first.Temp||next.Temp<first.Temp-spread||
                   limits.Margin(combined)<=GpuThermals.Reserve)
                    throw new Stop($"Не удалось подтвердить показания GPU · разброс температур ядра {spread:0.#} °C, при повторе {retrySpread:0.#} °C за {ms:0} мс.",protection:true);
                Count("dxSensorAligned");
                Observe(n.Lhm,n.Nvml,n.Wddm);
                return combined with{GpuTelemetryGap=true};
            }
            if(review is Review.History or Review.Band or Review.Cooling){
                bool consistent=ms<=90&&Range(n)<=1&&next.Temp<=first.Temp&&
                    next.Mhz>=first.Mhz*.95&&!(next.Hotspot>first.Hotspot||next.MemoryC>first.MemoryC);
                bool cooled=Math.Abs(next.Temp!.Value-(first.Temp!.Value-spread))<=1;
                bool matchedPair=consistent&&combined.Load>=85&&combined.Mhz>=last!.Mhz*.95&&
                    (review==Review.Cooling?cooled:first.Temp-next.Temp<=1||review==Review.Band&&cooled);
                // Failed reviews must not erase the original dispute.
                var reads=!matchedPair&&spread>Range(n)?c:n;
                Observe(reads.Lhm,reads.Nvml,reads.Wddm);
                ConfirmedReview=review==Review.History&&matchedPair&&combined.Load>=99;
                ConfirmedBand=review==Review.Band&&matchedPair;
                ConfirmedCooling=review==Review.Cooling&&matchedPair;
                string prefix=review switch {Review.History=>"dxEarly",Review.Band=>"dxBand",_=>"dxFalling"};
                Count(prefix+"Retries");
                if(ConfirmedReview||ConfirmedBand||ConfirmedCooling)Count(prefix+"Confirmed");
                return combined;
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
                return combined;
            }
            bool matched=ms<=150&&Range(n)<=2&&limits.Margin(next)>=16&&
                (falling||(Math.Abs(current-chosen)<=4||caughtUp)&&Math.Abs(next.Temp!.Value-first.Temp!.Value)<=4);
            if(matched&&falling)v["dxAlignedFalling"]=v.GetValueOrDefault("dxAlignedFalling")+1;
            if(matched)v["dxSensorAligned"]=v.GetValueOrDefault("dxSensorAligned")+1;
            var evidence=matched?n:c;
            Observe(evidence.Lhm,evidence.Nvml,evidence.Wddm);
            return combined;
        }
        Observe(c.Lhm,c.Nvml,c.Wddm);
        return s;
    }
    readonly double?[] baseline=new double?[3];
    int changed;
    public double Spread {get;private set;}
    public int Channels {get;private set;}
    public int Mask {get;private set;}
    // Retain evidence that both sources moved under DX load. Require
    // three new matching polls in GL before reusing that qualification.
    internal void ContinueWindow(GpuCoreReadings prior){
        if(!prior.Consistent||Channels!=0)throw new InvalidOperationException();
        prior.baseline.CopyTo(baseline,0);
        changed=prior.changed;
        agreeing=0;
    }
    public void ResetWindow(){agreeing=changed=0;Array.Clear(baseline);}
    // These are two read paths, not necessarily different physical sensors.
    // Agreement is a consistency check, never a source of a thermal rating.
    public bool Consistent=>agreeing>=3&&System.Numerics.BitOperations.PopCount((uint)changed)>=2;
    public void Observe(double? lhm,double? nvml,double? windows) {
        ConfirmedEdgeFall=ConfirmedReview=ConfirmedBand=ConfirmedCooling=false;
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
        // The current dual test uses the hottest channel. A disagreement
        // invalidates corroboration but never substitutes a colder reading.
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
        if(report.Plan.Kind=="gpu"){
            if(Spread>4)v["gpuSensorDisagreement"]=v.GetValueOrDefault("gpuSensorDisagreement")+1;
            return;
        }
        disagreements=max-min>=10?disagreements+1:0;
        if(max-min>=16||disagreements>=3){
            report.Field("Показания температуры ядра",$"От {min:0.#} до {max:0.#} °C");
            throw new Stop("Источники температуры ядра GPU расходятся. Нагрузка снята. Проверьте датчики.",protection:true);
        }
    }
}
