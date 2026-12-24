using System.Text.RegularExpressions;

namespace ByteBridge;

public enum GpuPlatform { Unknown, Desktop, Mobile }

// Absolute Celsius only. Driver and OEM limits can tighten our ceilings, never lift them.
// A throttling threshold is not a recommended operating temperature.
public sealed partial class GpuThermals {
    public GpuPlatform Platform {get;}
    public int Core {get;}
    readonly int conservativeControl;
    public GpuCoreReadings? CoreReadings {get;set;}
    public bool Tracked {get;private set;}
    public int RegulationC=>Tracked?Core:conservativeControl;
    readonly int? normalRest;
    readonly bool flight;
    public bool ShortFlight {get;}
    public bool Standalone {get;}
    public bool Direct {get;}
    public bool MonitoredCycle {get;}
    bool sustained;
    readonly Report? fullQueueReport;
    public bool FullQueueActive {get;private set;}
    bool fixedSession,reboundUsed;
    public void BeginFullQueue(){
        BeginSustained();
        fixedSession=true;
    }
    // Same supervisor on the last poll after draining. Any protective
    // trip ends the experiment, including the hand-off to a second API.
    public void CheckFullQueue(Sample sample){
        Check(sample);
        if(!FullQueueActive||Resting)
            throw new Stop("Не удалось подтвердить безопасное состояние GPU после прогрева.",protection:true);
        if(sample.Temp>=RestC)
            throw new Stop($"Достигнут температурный предел полной подачи GPU · {sample.Temp:0.#} °C при пороге {RestC} °C. Нагрузка снята.",protection:true);
        if(sample.Hotspot>=HotspotStop||sample.MemoryC>=MemoryStop)
            throw new Stop("Достигнут температурный предел полной подачи Hotspot или VRAM. Нагрузка снята.",protection:true);
        RequireTemperature();
    }
    void RequireTemperature(){
        if(CoreReadings is not {Channels:>0})
            throw new Stop("Нет показаний температуры ядра GPU. Нагрузка снята.",protection:true);
    }
    public void BeginSustained(){
        if(!ShortFlight||Resting)throw new InvalidOperationException();
        sustained=true;
    }
    public bool QuickRiseCheck {get;private set;}
    public bool VerifyingRestart {get;private set;}
    bool restartUsed,confirmedPeak;
    double recoveredAt=double.NegativeInfinity;
    double lastJump=double.NegativeInfinity;
    public int TrackedStopC {get;}
    public int? RestC=>Tracked?TrackedStopC:normalRest;
    readonly int startLimit;
    public bool Resting {get;private set;}
    double pauseSince,pauseTemperature;
    bool graphics;
    public int Hotspot {get;}
    public int Memory {get;}
    public string Source {get;}
    public const int Reserve=5;
    // Independent last line of defence in the parent. Never promote a
    // lower board-specific limit to this absolute ceiling.
    public const int EmergencyC=100;
    public const int BetaStopC=Guard.StressStopC, BetaEmergencyC=105;
    // The full-load policy already returns effective stops. Historical
    // verification profiles keep their original, separately applied margin.
    public int HotspotStop=>Hotspot-secondaryReserve;
    public int MemoryStop=>Memory-secondaryReserve;
    readonly int secondaryReserve;
    public static int SupervisorLimit(Plan? plan)=>plan is {LocalGpu:not null} or {FixedFlow:true,FlowTenMinutes:true,Seconds:>=600}
        ?BetaEmergencyC:EmergencyC;
    public static void CheckSupervisor(double core,Plan? plan=null,bool dualCycle=false) {
        int cutoff=dualCycle?BetaEmergencyC:SupervisorLimit(plan);
        if(!double.IsFinite(core)||core>=cutoff)
            throw new Stop($"Аварийная остановка GPU · температура ядра {core:0.#} °C, предел {cutoff} °C.",protection:true);
    }
    public static GpuPlatform Detect(string name,int systemType,IEnumerable<int> chassis,bool battery) {
        var cases=chassis.Select(t=>t&127).ToArray();
        if(battery||systemType is 2 or 8||cases.Any(t=>t is 8 or 9 or 10 or 11 or 14 or 30 or 31 or 32)||
           Regex.IsMatch(name,@"\b(?:laptop|notebook|mobile|max[- ]?q|(?:GTX?|RTX|RX|MX)\s*\d{3,4}(?:M(?:X|S|\s*XT)?|S)|MX\s*\d{3}|A\d{3}M|M\d{3,4}X?)\b",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant))
            return GpuPlatform.Mobile;
        return systemType is 1 or 3 or 4 or 5 or 7 || cases.Any(t=>t is 3 or 4 or 5 or 6 or 7 or 15 or 16 or 17 or 23 or 24)
            ? GpuPlatform.Desktop : GpuPlatform.Unknown;
    }
    // D3DKMT_ADAPTER_PERFDATACAPS reports deci-Celsius. Zero and sentinel values mean unavailable.
    public static int? DeciC(uint raw)=>raw is >=400 and <=1450?(int)(raw/10):null;

    public GpuThermals(Report r,GpuPlatform platform,int? warning=null,int? damage=null,
        uint? nvCore=null,uint? nvMemory=null,bool localSaturation=false,bool dualCycle=false,bool direct=false) {
        Direct=direct;
        if(dualCycle&&(localSaturation||!DualEvidence.Eligible(r)))throw new ArgumentException("Expected a dual GPU profile");
        Standalone=r.Plan.LocalGpu!=null&&r.Plan.Valid()&&!dualCycle&&!localSaturation;
        if(Standalone||Direct)CoreReadings=new GpuCoreReadings(r);
        MonitoredCycle=dualCycle;
        if(dualCycle)CoreReadings=new GpuCoreReadings(r);
        if(localSaturation&&(r.Plan is not {Kind:"gpu",Level:1,Seconds:1200 or 600 or 120 or 900 or 1350 or 2700,Combined:false,Scenario:false,DxProbe:false}
           ||r.Resume!=null))throw new ArgumentException("Only a new standalone Basic diagnostic");
        Platform=platform;
        flight=localSaturation&&r.Plan.DxOnly;
        ShortFlight=flight&&r.Plan.FixedFlow;
        if(ShortFlight)fullQueueReport=r;
        bool compact=platform!=GpuPlatform.Desktop, dual=r.Plan.Combined;
        bool beta=Direct||Standalone||dualCycle||ShortFlight&&SupervisorLimit(r.Plan)==BetaEmergencyC;
        secondaryReserve=beta?0:Reserve;
        int cap=dual?(compact?70:72):(compact?75:80);
        Hotspot=beta?BetaStopC:dual?(compact?82:85):(compact?86:92);
        int memory=beta?BetaStopC:dual?(compact?78:80):(compact?82:88);
        var bounds=new List<(int stop,string source)>();
        void Bound(int? value,int desktopGap,int mobileGap,string source) {
            if(value is not (>=40 and <=145))return;
            r.Field(source+", °C",value);
            bounds.Add((value.Value-(compact?mobileGap:desktopGap),source));
        }
        // Never attach a desktop reference to a laptop, even if the driver omits the suffix.
        if(!compact&&r.Vendor=="NVIDIA"&&Specifications.Nvidia(r.Model) is {} spec) {
            r.Field("Память по справочнику NVIDIA (не замер)",spec.Memory);
            Bound(spec.MaxC,10,12,"Предел NVIDIA");
        }
        if(nvCore is >=40 and <=145)Bound((int)nvCore,7,10,"Порог драйвера NVML");
        Bound(warning,7,10,"Начало троттлинга WDDM");
        Bound(damage,12,15,"Предельная температура WDDM");
        if(nvMemory is >=40 and <=145){
            r.Field("Предел VRAM NVML, °C",nvMemory);
            memory=Math.Min(memory,(int)nvMemory-(compact?10:7));
        }
        Memory=memory;
        // The cold-start margin still applies before the first workload.
        bool fallback=!bounds.Any(x=>x.source!="Предельная температура WDDM");
        startLimit=Math.Min(cap,fallback?(compact?73:76):cap);
        // Preserve the six-degree guard below each device-specific bound.
        // The global stop and the supervisor cutoff are independent.
        int deviceGuard=bounds.Count==0?int.MaxValue:bounds.Min(x=>x.stop)-6;
        if(Direct||Standalone||localSaturation||dualCycle){
            cap=beta?BetaStopC:EmergencyC;
            bounds.Add((cap,beta?"Защитная остановка ядра":"Аварийный предел ядра"));
        }else if(fallback)bounds.Add((compact?73:76,"Резервный порог"));
        var lowest=bounds.MinBy(x=>x.stop);
        Core=Math.Min(cap,lowest.stop);
        if(Direct||Standalone||dualCycle)Core=Math.Min(Core,deviceGuard);
        TrackedStopC=beta?Math.Min(Core,deviceGuard):Math.Min(Core-6,EmergencyC-10);
        if(beta){
            r.Results["gpuTrackedStopC"]=TrackedStopC;
            r.Results["gpuEmergencyC"]=BetaEmergencyC;
            r.Field("Аварийная отсечка GPU, °C",BetaEmergencyC);
        }
        Source=lowest.stop<=cap?lowest.source:"Ограничение ByteBridge";
        conservativeControl=localSaturation&&!beta?Math.Min(Core,compact?81:84):Core;
        if(dualCycle){
            r.Results["computeStopC"]=Core;
            r.Field("Контроль температуры GPU","VRAM и OpenCL · контроль показаний ядра без регулирования нагрузки");
        }
        if(localSaturation){
            // The fan and clock controllers remain entirely under the OEM.
            // Back off before this point and stop dispatching work here.
            // Production DX and GL share the device-capped stop even when
            // only one core source exists. Sensor loss still vetoes dispatch.
            normalRest=beta?TrackedStopC:conservativeControl-6;
            r.Results["gpuRestC"]=normalRest.Value;
            if(!beta)r.Field("Пауза охлаждения GPU","Применяем фактические границы этапа. После снижения на 6 °C тестер проверяет возможность возврата нагрузки.");
        }
        var profile=platform switch {GpuPlatform.Mobile=>"Ноутбук",GpuPlatform.Desktop=>"Стационарный ПК",_=>"Тип ПК неизвестен · щадящие пороги"};
        r.Field("Термозащита GPU",profile+" · "+Source);
        r.Field("Остановка GPU / Hotspot / VRAM, °C",$"{Core} / {Hotspot} / {Memory}");
        r.Results["stopC"]=Core;
        r.Results["hotspotStopC"]=Hotspot;
        r.Results["vramStopC"]=Memory;
    }

    // A hold never extends the measured window. Poll the sensors and
    // retire pending work, but submit nothing until the board cools.
    public bool VerifyingRise {get;private set;}
    double verifySince,returnBelow,verifyPeak,lastCheck;
    int stableChecks;
    public bool Reconciling {get;private set;}
    public bool FastCheck {get;private set;}
    public bool ChannelRecovered {get;private set;}
    double channelCeiling;
    int verifyMask;
    double agreeSince,agreeStart,agreeLow,agreeHigh;
    int agreeCount;
    // The two APIs may update at different times. Never average them or
    // grant work during this window. Require fresh agreement at rest.
    void Reconcile(Sample s,Sample prior,double t,GpuCoreReadings pair){
        double age=s.Sec-pauseSince;
        if(!graphics||pair.Mask!=verifyMask||pair.Channels<2||pair.Spread>=10||
           s.Sec-lastCheck is <=0 or >1.5||age>=15||s.Load is not (>=0 and <=100)||
           s.Mhz is not (>0 and <=30000)||t>=Core-12||t>=EmergencyC-10||
           s.Hotspot>=Hotspot-12||s.MemoryC>=Memory-12||t-prior.Temp>=12)
            throw new Stop("Не удалось безопасно сверить температуру ядра. Нагрузка снята.",protection:true);
        lastCheck=s.Sec;
        // Allow one short sensor refresh interval for the lagging API.
        // A brief sensor mismatch is a validation problem, not by itself
        // evidence of excess heat. Always block submissions while checking.
        // A fresh pair can be cooling rapidly but still be above the
        // return threshold. Preserve eligibility only, never count those
        // samples towards the three stable readings below the threshold.
        bool descending=sustained&&age<=.6&&t<prior.Temp&&pair.Spread<=2&&
            s.CoreSources is {BeforeRetry:null}&&!(s.Hotspot>prior.Hotspot||s.MemoryC>prior.MemoryC);
        if(t>channelCeiling||age>1.5||pair.Spread>4||(t>returnBelow&&!descending)||
           s.Hotspot>=Hotspot-16||s.MemoryC>=Memory-16)FastCheck=false;
        if(pair.Spread>4){
            if(age>=1.5||t>=verifyPeak+8)
                throw new Stop("Источники температуры GPU не согласовались после снятия нагрузки.",protection:true);
            agreeCount=0;return;
        }
        if(t>=verifyPeak+4)
            throw new Stop("Температура GPU продолжает расти без нагрузки.",protection:true);
        if(t<=returnBelow){
            // A cool range can oscillate without climbing. Require agreement
            // throughout and no net rise, not just two matching endpoints.
            if(agreeCount==0||t>agreeLow+3||t<agreeHigh-3){
                agreeCount=0;agreeSince=s.Sec;agreeStart=agreeLow=agreeHigh=t;
            }
            agreeLow=Math.Min(agreeLow,t);agreeHigh=Math.Max(agreeHigh,t);
            bool quick=FastCheck&&agreeHigh-agreeLow<=2;
            if(++agreeCount>=3&&s.Sec-agreeSince>=(quick ? .16 : 1.5)&&t<=agreeStart&&pair.Consistent){
                ChannelRecovered=quick;
                FastCheck=false;
                Reconciling=Resting=false;
                Tracked=true;
            }
        }else agreeCount=0;
    }
    public void ObserveRest(Sample s,Sample? prior=null) {
        if(normalRest==null)return;
        CoreReadings?.CheckReviewTime(s,prior);
        // Only the explicit 3D diagnostic can enter this envelope. Require
        // working, consistent core telemetry, utilization and clock. If
        // confidence falls, contain the next dispatch on the same poll.
        // Never raise a rest threshold while waiting for recovery.
        bool nowGraphics=s.Phase is "render" or "gpuWarmup";
        if(nowGraphics&&!graphics){
            if(Continuing)CheckMonitorStart(s,fullQueueReport!.Plan.SelectedMode);
            else if(!FromCompute)CoreReadings?.ResetWindow();
        }
        graphics=nowGraphics;
        ChannelRecovered=false;
        if(fixedSession&&nowGraphics){
            Tracked=CoreReadings?.Consistent==true;
            RequireTemperature();
            Check(s);
            if(s.Temp>=RestC)throw new Stop($"Достигнут температурный предел GPU · {s.Temp:0.#} °C при пороге {RestC} °C.",protection:true);
            if(s.Phase=="render"){
                FullQueueActive=true;
                CheckFullQueue(s);
            }else if(Continuing)CheckGlProbe(s);
            return;
        }
        bool previouslyTracked=Tracked;
        bool eligible=graphics&&CoreReadings?.Consistent==true&&
            s.Load is >=0 and <=100&&s.Mhz is >0 and <=30000;
        Tracked=eligible&&(!Resting||Tracked);
        int threshold=RestC!.Value;
        if(s.Temp is not double t||!double.IsFinite(t))throw new Stop("Потерян датчик GPU.",protection:true);
        if(Reconciling){
            if(prior?.Temp==null||CoreReadings==null)throw new Stop("Потерян канал температуры GPU.",protection:true);
            Reconcile(s,prior,t,CoreReadings);
            return;
        }
        if(graphics&&!Resting&&CoreReadings is {Channels:>=2,Spread:>4 and <10} pair&&
           prior?.Temp!=null&&s.Sec-prior.Sec is >0 and <=1.5&&
           t-prior.Temp<16&&t<Core-12&&t<EmergencyC-10&&
           !(s.Hotspot>=Hotspot-12||s.MemoryC>=Memory-12)){
            channelCeiling=Math.Min(Core-16,EmergencyC-16);
            FastCheck=flight&&previouslyTracked&&t<=channelCeiling&&t-prior.Temp<12&&
                s.Load is >=0 and <=100&&s.Mhz is >0 and <=30000&&
                !(s.Hotspot>=Hotspot-16||s.MemoryC>=Memory-16);
            Reconciling=Resting=true;
            pauseSince=lastCheck=s.Sec;
            verifyPeak=t;verifyMask=pair.Mask;agreeCount=0;
            returnBelow=Math.Min(threshold-6,prior.Temp.Value+2);
            return;
        }
        // A restart can reproduce the previous warm peak from a much
        // colder trough. Only the very first small warm-up grant after a
        // confirmed cool-down can qualify, once, with the same two paths.
        // Always revoke submissions. There is NO fast resume for this case.
        bool restart=sustained&&!restartUsed&&confirmedPeak&&s.Phase=="gpuWarmup"&&
            prior is {Phase:"gpuWarmup",Temp:not null,Dispatch:{Duty:>0 and <=.22,Overlap:false}}&&
            prior.Sec==recoveredAt&&s.Sec-prior.Sec is >0 and <=.4&&
            t-prior.Temp is >16 and <=17&&t<=verifyPeak+3&&t<=70&&
            t<=threshold-16&&Margin(s)>=25&&
            s.CoreSources is {BeforeRetry:null}&&prior.CoreSources is {BeforeRetry:null}&&
            CoreReadings is {Spread:<=1,Channels:>=2}&&CoreReadings.Mask==verifyMask&&
            !(s.Hotspot>prior.Hotspot||s.MemoryC>prior.MemoryC);
        // Never defer auxiliary, near-limit or untracked jumps.
        if(prior!=null && t-prior.Temp>=12 && Tracked && !Resting &&
           prior.Phase is ("render" or "gpuWarmup") && s.Sec-prior.Sec is >0 and <=1.5 &&
           (restart || t-prior.Temp<16 || (flight && t-prior.Temp==16 && Margin(s)>=16 && (CoreReadings is {Spread:<=1,Channels:>=2}||
               sustained&&CoreReadings is {Spread:<=4,Channels:>=2}&&Margin(s)>=20&&t<=threshold-10))) && Margin(s)>12 &&
           (t<threshold-4 || (t<=threshold-3 && CoreReadings is {Spread:<=1,Channels:>=2}))){
            // Always stop dispatch first. An isolated, corroborated step
            // well inside all limits may cool and settle before 1.5 s.
            QuickRiseCheck=ShortFlight&&(s.Sec-lastJump>=4||sustained&&s.Sec-lastJump>=2&&t<=verifyPeak&&Margin(s)>=20)&&t-prior.Temp<16&&
                Margin(s)>=18&&t<=threshold-8&&CoreReadings is {Spread:<=2,Channels:>=2}&&
                !(s.Hotspot>prior.Hotspot||s.MemoryC>prior.MemoryC);
            lastJump=s.Sec;
            VerifyingRestart=restart;
            restartUsed|=restart;
            confirmedPeak=s.CoreSources is {BeforeRetry:null}&&CoreReadings is {Spread:<=1,Channels:>=2};
            VerifyingRise=Resting=true;
            pauseSince=lastCheck=s.Sec;
            verifyMask=CoreReadings!.Mask;
            pauseTemperature=verifyPeak=t;
            returnBelow=Math.Min(threshold-6,prior.Temp!.Value+2);
            stableChecks=0;
        }else if(VerifyingRise){
            if(VerifyingRestart&&(prior?.Temp==null||s.CoreSources is not {BeforeRetry:null}||CoreReadings?.Spread>2||t>verifyPeak||
               t>prior.Temp+2||s.Hotspot>prior.Hotspot||s.MemoryC>prior.MemoryC||
               Margin(s)<25||s.Sec-pauseSince>=.6&&t>verifyPeak-4))
                throw new Stop("После возврата нагрузки датчики не подтвердили охлаждение GPU. Проверка остановлена.",protection:true);
            if(!Tracked||CoreReadings?.Mask!=verifyMask||s.Sec-lastCheck is <=0 or >1.5||t>=threshold||Margin(s)<=12||
               t>=verifyPeak+4||s.Sec-pauseSince>=15||prior==null||t-prior.Temp>=12)
                throw new Stop("После скачка температуры безопасное продолжение не подтверждено. Нагрузка снята.",protection:true);
            lastCheck=s.Sec;
            if(CoreReadings!.Spread>2||Margin(s)<18||t>verifyPeak||
               s.Hotspot>prior.Hotspot||s.MemoryC>prior.MemoryC||s.Sec-pauseSince>1.5)
                QuickRiseCheck=false;
            if(t<=returnBelow && Math.Abs(t-prior.Temp!.Value)<=2){
                if(stableChecks++==0)verifySince=s.Sec;
                if(stableChecks>=3&&s.Sec-verifySince>=(QuickRiseCheck?.18:1.5)&&
                   (!QuickRiseCheck||t<=prior.Temp&&t<=verifyPeak-6)){
                    recoveredAt=s.Sec;
                    QuickRiseCheck=VerifyingRestart=false;
                    VerifyingRise=Resting=false;
                }
            }else stableChecks=0;
            return;
        }
        if(VerifyingRise)return;
        if(!Resting){
            if(t<threshold)return;
            Resting=true;
            pauseSince=s.Sec;pauseTemperature=t;
        }
        if(t>=pauseTemperature+4||s.Sec-pauseSince>=30)
            throw new Stop("GPU не остывает при снятой нагрузке. Проверьте охлаждение.",protection:true);
        if(t<=threshold-6)Resting=false;
    }

    public double Margin(Sample s)=>Math.Min(RegulationC-(s.Temp??double.PositiveInfinity),
        Math.Min(Hotspot-(s.Hotspot??0),Memory-(s.MemoryC??0)));

    public bool HasStartMargin(Sample s)=>Margin(s)>8&&s.Temp<startLimit-8;
    public void Check(Sample s,bool idle=false) {
        if(Standalone&&s.Temp is not (>=5 and <=145))throw new Stop(GpuSensorWindow.TimeoutMessage,protection:true);
        void Verify(string name,double? value,int limit) {
            if(value>=limit)
                throw new Stop($"Достигнут температурный предел {name} · {value:0.#} °C при пороге {limit} °C.",protection:true);
        }
        if((fullQueueReport!=null||MonitoredCycle||Standalone)&&s.Temp is double core)
            CheckSupervisor(core,fullQueueReport?.Plan,MonitoredCycle||Standalone);
        Verify("GPU",s.Temp,Core);
        Verify("Hotspot",s.Hotspot,Hotspot);
        Verify("VRAM",s.MemoryC,Memory);
        Guard.Check(s,Core,idle&&!Standalone);
        if(MonitoredCycle){
            RequireTemperature();
            if(s.Hotspot>=HotspotStop||s.MemoryC>=MemoryStop)
                throw new Stop("Достигнут температурный предел полной подачи Hotspot или VRAM. Нагрузка снята.",protection:true);
        }
        if(!Standalone&&idle&&!HasStartMargin(s))throw new Stop("Недостаточный запас по температуре до старта. Проверьте охлаждение.",protection:true);
    }

    // Hard stops and preflight margins apply independently. Only a stable
    // renderer can approach these caps; the transient controller cuts sooner.
    public static double DutyCeiling(double margin,bool render=false) {
        if(margin<=Reserve)return .12;
        if(!render||margin<=9)return margin<=12?.12+(margin-Reserve)*.08:1;
        if(margin<=10)return .44+(margin-9)*.24;
        if(margin<=11)return .68+(margin-10)*.17;
        if(margin<=12)return .85+(margin-11)*.10;
        return Math.Min(1,.95+(margin-12)*.05);
    }
    // Distinguish an isolated low poll between matching readings from
    // a new, unbounded increase. This never changes the reported peak,
    // thresholds or cadence. Never infer a rebound from a lone channel.
    bool KnownReturn(Sample before,Sample now){
        if(!FullQueueActive||reboundUsed||!Tracked||Resting||fullQueueReport==null||
           now.Phase!="render"||before.Phase!="render"||now.Sec-before.Sec is <=0 or >.35||
           now.Temp-before.Temp is not (>=12 and <=15)||now.Temp>RestC-2||Margin(now)<12||
           now.Hotspot>before.Hotspot||now.MemoryC>before.MemoryC)return false;
        var rows=fullQueueReport.Samples;
        if(rows.Count<4||rows[^1]!=before)return false;
        // The same two (or three) sources must agree at the low and at
        // the return. Require two preceding hot polls, including one at
        // least as high as the return, all within a short, controlled span.
        bool Confirmed(Sample x,int spread){
            if(x.Phase!="render"||x.GpuCooling||x.GpuTelemetryGap||x.CoreSources is not {BeforeRetry:null} c||
               x.Load is not (>=0 and <=100)||x.Mhz is not (>0 and <=30000))return false;
            var mask=(c.Lhm.HasValue?1:0)|(c.Nvml.HasValue?2:0)|(c.Wddm.HasValue?4:0);
            if(CoreReadings is not {Channels:>=2} live||live.Mask!=mask)return false;
            var peak=Math.Max(c.Lhm??0,Math.Max(c.Nvml??0,c.Wddm??0));
            return peak==x.Temp&&!(peak-c.Lhm>spread||peak-c.Nvml>spread||peak-c.Wddm>spread);
        }
        var a=rows[^3];var b=rows[^2];
        return a.Dispatch is {Duty:1}&&b.Dispatch is {Duty:1}&&before.Dispatch is {Duty:1}&&
            now.Sec-a.Sec<=.65&&b.Sec-a.Sec is >0 and <=.25&&before.Sec-b.Sec is >0 and <=.25&&
            a.Temp>=now.Temp-1&&b.Temp>=now.Temp-1&&(a.Temp>=now.Temp||b.Temp>=now.Temp)&&
            Confirmed(a,2)&&Confirmed(b,2)&&Confirmed(before,1)&&Confirmed(now,1);
    }
    public void CheckRise(Sample before,Sample now) {
        // Every live OpenCL poll has passed the absolute, device and
        // channel checks. A rise alone is not a new temperature limit.
        if(MonitoredCycle||Standalone||Direct)return;
        if(fixedSession||Continuing){
            Check(now);
            if(now.Temp-before.Temp>=12||now.Hotspot-before.Hotspot>=12||now.MemoryC-before.MemoryC>=12){
                var values=fullQueueReport!.Results;
                values["gpuTemperatureRise"]=values.GetValueOrDefault("gpuTemperatureRise")+1;
            }
            return;
        }
        if(Margin(now)>12&&RestC==null)return;
        void Verify(string name,double? from,double? to){
            if(to-from>=12)
                throw new Stop($"Резкий скачок температуры {name} с {from:0.#} до {to:0.#} °C. Нагрузка снята.",protection:true);
        }
        if(!VerifyingRise&&!Reconciling){
            if(now.Temp-before.Temp>=12&&KnownReturn(before,now)){
                reboundUsed=true;
                var values=fullQueueReport!.Results;
                values["dxConfirmedReturns"]=values.GetValueOrDefault("dxConfirmedReturns")+1;
            }else Verify("ядра GPU",before.Temp,now.Temp);
        }
        Verify("Hotspot",before.Hotspot,now.Hotspot);
        Verify("видеопамяти",before.MemoryC,now.MemoryC);
    }
}
