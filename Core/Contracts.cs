using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ByteBridge;
public record Plan(string Kind, int Seconds, bool Write = false, bool Extended = false) {
    // Stable wire values: 1 Basic, 2 Standard, 3 Pro. Zero is reserved for
    // legacy orders, diagnostics and the separate local scenario editor.
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int Level {get;init;}
    public static readonly Dictionary<string,int[]> Levels = new() {
        ["gpu"]=[1200,2700,5400], ["cpu"]=[900,2700,5400], ["ram"]=[1800,5400,14400],
        ["ssd"]=[300,1200,86400], ["hdd"]=[900,3600,86400], ["mb"]=[300,1800,3600]
    };
    public static readonly Dictionary<string,int[]> Options = new() {
        ["gpu"]=[1200,1800], ["cpu"]=[900,120,300,600], ["ram"]=[900,300,600],
        ["ssd"]=[60], ["hdd"]=[120], ["mb"]=[0]
    };
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool LocalSensors {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Scenario {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int CpuThreads {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? CpuProfile {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Combined {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool DxProbe {get;init;}
    // New tests use one of three 16:9 sizes. Keep older plans valid for
    // buyer retests, encrypted checkpoints and the small diagnostic probe.
    public const int DefaultRenderWidth=1920;
    public static readonly int[] SelectableRenderWidths=[DefaultRenderWidth,2560,3840];
    public static readonly int[] RenderWidths=[640,960,1280,1600,1920,2560,3840];
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int RenderWidth {get;init;}
    [System.Text.Json.Serialization.JsonIgnore] public int Width=>RenderWidth==0?640:RenderWidth;
    [System.Text.Json.Serialization.JsonIgnore] public int Height=>Width/16*9;
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int GpuMode {get;init;}
    [System.Text.Json.Serialization.JsonIgnore] public int SelectedMode=>GpuMode==0?1:GpuMode;
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Flow99 {get;init;}
    // Unmarked 600 s reports predate the fixed queue and use Flight.
    // Keep their rendering, thermal policy and evidence semantics distinct.
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool FlowTenMinutes {get;init;}
    [System.Text.Json.Serialization.JsonIgnore] public bool FixedFlow=>DxOnly&&(Seconds==120||FlowTenMinutes);
    // Omit on the original dual pass and all non-beta plans.
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? SingleApi {get;init;}
    [System.Text.Json.Serialization.JsonIgnore] public bool DxOnly=>Flow99&&Kind=="gpu"&&Level==1&&Seconds is 120 or 600 or 900 or 1350 or 2700;
    // Only the desktop can launch isolated diagnostics. Keep signed plans byte-compatible.
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? LocalGpu {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int VramPercent {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int VramMiB {get;init;}

    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? LocalTask {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int RamMiB {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int RamPercent {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int RamThreads {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool RamAutoTime {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int CacheKiB {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int CacheLevel {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? CpuWork {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Steady {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int RamPattern {get;init;}
    [System.Text.Json.Serialization.JsonIgnore] public bool Isolated=>LocalGpu!=null||LocalTask!=null;
    public bool Valid() {
        if(CpuWork!=null&&(LocalTask!="cpu"||CpuProfile!="auto"||
           CpuWork is not ("integer" or "fpu" or "memory" or "cache" or "cores" or "variable" or "maximum" or "benchmark")))return false;
        if(CpuWork=="cores"&&CpuThreads!=0)return false;
        if(Steady&&CpuWork is not ("integer" or "fpu" or "memory" or "cache"))return false;
        if(CacheLevel!=0&&(CpuWork!="cache"||CacheLevel is <1 or >3||CacheKiB!=0))return false;
        if(CpuWork=="cache"&&CacheLevel==0?CacheKiB is not (16 or 256 or 2048):CacheKiB!=0)return false;
        if(RamThreads!=0&&(LocalTask!="ram"||RamThreads is <1 or >8))return false;
        if(RamAutoTime&&(LocalTask!="ram"||Seconds!=3600))return false;
        if(RamPercent!=0&&(LocalTask!="ram"||RamMiB!=0||RamPercent is <1 or >90))return false;
        if(RamPattern!=0&&(LocalTask!="ram"||RamPattern is not (4 or 6 or 8)))return false;
        if(CpuWork=="memory"){
            if(RamMiB is not (64 or 128 or 256 or 512 or 1024))return false;
        }else if(RamMiB!=0&&(LocalTask!="ram"||RamMiB is <RamBudget.MinMiB or >RamBudget.MaxMiB||RamMiB%RamBudget.PageMiB!=0))return false;
        if(LocalTask!=null){
            if(LocalGpu!=null||VramPercent!=0||VramMiB!=0||Level!=0||Scenario||Write!=(LocalTask=="file")||Combined||DxProbe||
               Flow99||FlowTenMinutes||SingleApi!=null||GpuMode!=0||RenderWidth!=0||
               (LocalSensors&&Kind!="mb")||Extended!=(LocalTask is "sequential" or "surface")||
               (LocalTask!="cpu"&&(CpuProfile!=null||CpuThreads!=0)))return false;
            bool timed=Seconds is >=60 and <=3600&&Seconds%60==0;
            return LocalTask switch {
                "cpu"=>Kind=="cpu"&&timed&&CpuThreads>=0&&CpuThreads<=CpuProfiles.MaxThreads&&
                    CpuProfile!=null&&CpuProfiles.Supported(CpuProfile),
                "ram"=>Kind=="ram"&&timed,
                "smart"=>Kind is "ssd" or "hdd"&&Seconds==0,
                "sample" or "random"=>Kind is "ssd" or "hdd"&&Seconds==(Kind=="ssd"?60:120),
                "sequential" or "mixed"=>Kind is "ssd" or "hdd"&&timed,
                "surface"=>Kind is "ssd" or "hdd"&&Seconds==86400,
                "file"=>Kind is "ssd" or "hdd"&&Seconds==(Kind=="ssd"?60:120),
                "board" or "ports"=>Kind=="mb"&&Seconds==0,
                "observe"=>Kind=="mb"&&timed,
                _=>false
            };
        }
        if(VramPercent!=0||VramMiB!=0){
            if(LocalGpu!="vram"||!(VramPercent is >=1 and <=100&&VramMiB==0||
                VramPercent==0&&VramMiB is >=GpuMemoryBudget.MinMiB and <=GpuMemoryBudget.LocalMaxMiB))return false;
        }
        if(LocalGpu!=null)return Kind=="gpu" && Seconds is >=60 and <=3600 && Seconds%60==0 &&
            !Write&&!Extended&&!Scenario&&!Combined&&!DxProbe&&!LocalSensors&&!Flow99&&!FlowTenMinutes&&
            SingleApi==null&&Level==0&&CpuThreads==0&&CpuProfile==null&&GpuMode is >=1 and <=3&&
            (LocalGpu switch {
                "vram" or "compute" or "rt" or "vulkan"=>RenderWidth==0,
                "dx12"=>RenderWidth==0||SelectableRenderWidths.Contains(RenderWidth),
                "dx" or "gl" or "auto"=>SelectableRenderWidths.Contains(RenderWidth),
                _=>false
            });
        if(FlowTenMinutes&&(!DxOnly||Seconds<600))return false;
        if(SingleApi!=null&&(!FixedFlow||SingleApi is not ("DirectX 11" or "OpenGL")))return false;
        if(DxOnly)return !Combined&&!Write&&!Extended&&!Scenario&&!DxProbe&&!LocalSensors&&CpuProfile==null&&CpuThreads==0&&GpuMode is >=1 and <=3&&SelectableRenderWidths.Contains(RenderWidth);
        if(Flow99&&(Kind!="gpu"||Level!=1||Seconds!=1200))return false;
        if(Combined)return false;
        if(Level!=0){
            if(Level is <1 or >3 || Kind==null || !Levels.TryGetValue(Kind,out var levels) || Seconds!=levels[Level-1] ||
                Scenario || Write || Extended || DxProbe || CpuProfile!=null || CpuThreads!=0 || LocalSensors&&Kind!="mb")return false;
            return Kind=="gpu"?GpuMode is >=1 and <=3 && RenderWidths.Contains(RenderWidth):GpuMode==0 && RenderWidth==0;
        }
        if(LocalSensors&&(Kind!="mb"||Scenario))return false;
        if(Scenario&&(DxProbe||Write||Extended))return false;
        if(CpuThreads!=0||CpuProfile!=null) {
            if(!Scenario||Kind!="cpu"||CpuThreads<0||CpuThreads>CpuProfiles.MaxThreads||
               CpuProfile is not ("auto" or "fpu" or "sse2" or "avx" or "avx2" or "avx512"))return false;
        }
        if(Scenario&&Kind=="cpu"&&CpuProfile==null)return false;
        return
        (GpuMode==0||Kind=="gpu"&&!DxProbe&&GpuMode is >=1 and <=3) && (RenderWidth==0||Kind=="gpu"&&!DxProbe&&RenderWidths.Contains(RenderWidth)) && (DxProbe ? Kind=="gpu"&&Seconds==0&&!Write&&!Extended : Kind != null && Options.TryGetValue(Kind,out var list) &&
        (Extended ? (Kind is "ssd" or "hdd") && Seconds==3600 && !Write : list.Contains(Seconds) && (!Write || Kind=="ssd")));
    }
}
public record Launch(string? Ticket, string? Local, PagesJob? Pages=null) {
    public PagesJob? Notebook {get;init;}
    public static Launch Parse(string[] args) {
        if(args.Length==0) return new(null,null);
        if(args.Length!=1) throw new ArgumentException();
        if(args[0].Length>240)throw new ArgumentException();
        var notebook=Regex.Match(args[0],@"\Abytebridge://laptop/([a-f0-9]{32})/([a-f0-9]{64})(/check)?/?\z");
        if(notebook.Success)return new Launch(null,null){Notebook=PagesJob.LaptopJob(notebook.Groups[1].Value,notebook.Groups[2].Value,notebook.Groups[3].Success)};
        if(PagesJob.Parse(args[0]) is { } pages)return new(null,pages.Kind,pages);
        var m=Regex.Match(args[0],@"\A(?:bytebridge://(?:test/([0-9a-f]{48})|local/([a-z]{2,3}))/?|ByteBridge-([0-9a-f]{48}|[a-z]{2,3})(?: \(\d{1,3}\))?\.exe)\z",RegexOptions.CultureInvariant);
        if(!m.Success) throw new ArgumentException();
        string value=m.Groups.Cast<Group>().Skip(1).First(g=>g.Success).Value;
        return value.Length==48 ? new(value,null) : Plan.Options.ContainsKey(value) ? new(null,value) : throw new ArgumentException();
    }
}
public class Stop(string text, bool fault=false,bool protection=false) : Exception(text) {
    public bool Protection {get;}=protection;
    public bool Fault { get; }=fault;
}
public record Sample(double Sec, string Phase, double? Temp=null, double? Hotspot=null, double? MemoryC=null,
    double? Mhz=null, double? MemoryMhz=null, double? Watts=null, double? Rpm=null, double? Load=null, double? Rate=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] double? CpuC=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] double? CpuLoad=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool GpuCooling=false) {
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CoreChannels? CoreSources {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public FanSample? Fans {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ThrottleFlags? Flags {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public GpuDispatch? Dispatch {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool GpuTelemetryGap {get;init;}
    // Internal offset from read() entry to the start of a recovered sample.
    // Sec is already adjusted before this sample is published.
    [System.Text.Json.Serialization.JsonIgnore] public double GpuRetryOffset {get;init;}
}
public record GpuDispatch(double Duty,bool Overlap,string Reason);
public record CoreChannels(double? Lhm,double? Nvml,double? Wddm){
    public double? PrimaryC {get;init;}
    public CoreChannels? BeforeRetry {get;init;}
    public double? RetryMs {get;init;}
    // End-to-end API timings, not the age of the driver's internal reading.
    public double? LhmMs {get;init;}
    public double? NvmlMs {get;init;}
    public double? ReadGapMs {get;init;}
}
public partial class Report(Plan plan) {
    // Revalidate after blocking driver calls, immediately before submitting a batch.
    [System.Text.Json.Serialization.JsonIgnore] public bool SingleDraw {get;internal set;}
    [System.Text.Json.Serialization.JsonIgnore] public Func<bool>? CanSubmitGraphics {get;internal set;}
    [System.Text.Json.Serialization.JsonIgnore] public TestProgress? Resume {get;set;}
    [System.Text.Json.Serialization.JsonIgnore] public Action<double,DiskReadProfile?>? Checkpoint {get;set;}
    public const string CurrentVersion="0.8.0";
    public string Version {get;}=CurrentVersion;
    public Plan Plan {get;private set;}=plan;
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? LocalPassportId {get;}=plan.Isolated?Guid.NewGuid().ToString("N"):null;
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public GpuTrace? GpuTelemetry {get;private set;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public GpuTrace? GlTelemetry {get;set;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<Sample>? GlSamples {get;set;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<Sample>? GpuRestSamples {get;set;}
    public void CaptureDirectX(GpuTrace? trace)=>GpuTelemetry=trace;
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? GraphicsApi {get;set;}
    public void SelectGpuLoad(int mode) {
        if(Plan.Kind!="gpu" || Plan.DxProbe || Plan.Scenario || Plan.Combined || Resume!=null ||
           Samples.Count!=0 || mode is <1 or >3)throw new InvalidOperationException();
        Plan=Plan with {GpuMode=mode};
        Results["dxMode"]=mode;
    }
    public DateTimeOffset Started {get;set;}=DateTimeOffset.UtcNow;
    public DateTimeOffset? Finished {get;set;}
    public string Severity {get;private set;}="incomplete";
    public string State {get;set;}="incomplete";
    public string Reason {get;set;}="";
    public string Model {get;set;}="";
    public string Vendor {get;set;}="";
    public string? UnitHash {get;set;}
    public string? DeviceId {get;set;}
    public string? Configuration {get;set;}
    public string? Snapshot {get;set;}
    public Dictionary<string,string> Facts {get;}=new();
    public Dictionary<string,double> Results {get;}=new();
    public List<string> Missing {get;}=[];
    public List<Sample> Samples {get;}=[];
    public long Errors {get;set;}
    public long Passes {get;set;}
    public double Elapsed {get;set;}
    public void Field(string name, object? value) {
        var label=value?.ToString()?.Trim();
        if(string.IsNullOrEmpty(label)) Miss(name);
        else Facts[name]=label.Length>512?label[..512]:label;
    }
    public void Miss(string name) { if(!Missing.Contains(name)) Missing.Add(name); }
    // A counter describes observations, never a synthetic replacement sample.
    // Throttling is recorded separately from clock/performance changes.
    public void ObserveGpuSignals(Sample s,Sample? prior=null){
        if(Plan.Kind!="gpu")return;
        void Note(string key)=>Results[key]=Results.GetValueOrDefault(key)+1;
        if(Plan.LocalGpu!=null&&(s.Temp-prior?.Temp>=12||s.Hotspot-prior?.Hotspot>=12||s.MemoryC-prior?.MemoryC>=12))
            Note("gpuTemperatureRise");
        if(s.Load is not (>=0 and <=100))Note("gpuLoadMissing");
        if(s.Mhz is not (>0 and <=30000))Note("gpuClockMissing");
        if(prior==null||s.Phase!=prior.Phase||s.GpuTelemetryGap||prior.GpuTelemetryGap)return;
        if(prior.Load>0&&s.Load==0){
            Note("gpuLoadZeroDrops");
            Results.TryAdd("gpuFirstZeroSec",s.Sec);
        }
        if(prior.Mhz is >0 and <=30000&&s.Mhz>=0&&s.Mhz<prior.Mhz*.8){
            Note("gpuPerformanceDrops");
            if(Plan.LocalGpu!=null)Results.TryAdd("gpuFirstClockDropSec",s.Sec);
        }
    }
    public void AssertCorrect(long errors,string operation="") {
        Errors+=errors;
        if(errors>0&&(Plan.Isolated||Plan.Write||Plan.Kind is "cpu" or "ram")){
            Results["localErrors"]=Errors;
            if(Plan.Kind is "cpu" or "ram" or "ssd" or "hdd"){
                Results.TryAdd("firstErrorSec",Elapsed);
                Facts.TryAdd("Первое расхождение",operation.Trim());
            }
        }
        if(Plan.Kind is "cpu" or "ram"||Plan.Write)return;
        if(Errors!=0&&Plan.Kind!="gpu") throw new Stop(operation+"Найдены несовпадения данных. Нагрузка снята. Сохраните JSON и не повторяйте нагрузку до выяснения причины.",true);
    }
    // A prior mismatch can grade even a cancelled pass as fault or review.
    // Preserve the actual exit path for the live DX-to-GL handoff only.
    internal bool DiagnosticCompleted {get;private set;}
    public void Finish(string state,string reason,bool protectionStop=false) {
        DiagnosticCompleted=state=="diagnostic"&&!protectionStop;
        Finished=DateTimeOffset.UtcNow;
        if((Plan.Combined||Plan.Isolated) && state=="completed")state="diagnostic";
        if(!string.IsNullOrWhiteSpace(Vendor))Field("Производитель",Vendor);
        if(Plan.Kind is "gpu" or "cpu") {
            if(!Samples.Any(s=>s.Temp.HasValue)) Miss("Температура");
            if(!Samples.Any(s=>s.Mhz.HasValue)) Miss("Частота ядра");
            if(!Samples.Any(s=>s.Load.HasValue)) Miss("Загрузка");
            if(!Samples.Any(s=>s.Watts.HasValue)) Miss("Энергопотребление");
            if(Plan.LocalGpu==null&&Plan.CpuWork==null&&!Plan.DxOnly&&!Samples.Any(s=>s.Phase=="bench")) Miss("Бенчмарк");
            if(Plan.Kind=="gpu") {
                if(Plan.LocalGpu is null or "vram")GraphicsInfo.MemoryCoverage(this);
                if(!Samples.Any(s=>s.Hotspot.HasValue)) Miss("Hotspot");
                if(!Samples.Any(s=>s.Rpm.HasValue)) Miss("Обороты вентиляторов");
                if(!Samples.Any(s=>s.MemoryC.HasValue)) Miss("Температура видеопамяти");
                if(!Samples.Any(s=>s.MemoryMhz.HasValue)) Miss("Частота видеопамяти");
                if(Plan.LocalGpu is null or "vram" && !Plan.DxOnly&&Results.GetValueOrDefault("vramInitialRounds")<12) Miss("Сверка двенадцати шаблонов VRAM");
                if(Plan.LocalGpu==null&&!Plan.DxOnly&&Results.GetValueOrDefault("vramWarmRounds")<12) Miss("Повторная сверка VRAM после нагрузки");
                if(Plan.LocalGpu is null or "compute" && !Plan.DxOnly&&Results.GetValueOrDefault("integerRuns")==0) Miss("Сверка целочисленных расчётов GPU с CPU");
            if((Plan.LocalGpu is null or "dx" or "gl" or "auto" or "dx12") && (Results.GetValueOrDefault("dxFrames")<(Plan.DxProbe?3:60)|| !Results.TryGetValue("dxErrors",out var dx)||dx!=0))
                    Miss("Графическая нагрузка "+(GraphicsApi??"Direct3D 11")+" со сверкой кадров");
                Miss("3DMark Time Spy и графические артефакты в играх");
                Miss("Часы работы и процент деградации GPU");
            }
        }
        if(Plan.Kind=="cpu" && Plan.CpuWork is null or "integer" or "memory" && Results.GetValueOrDefault("cpuIntegerChecks")==0) Miss("Целочисленная сверка CPU");
        if(Plan.Kind=="ram" && Plan.RamPattern==0 && Results.GetValueOrDefault("ramCompletedPatterns",Passes)<12) Miss("Полный набор из 12 шаблонов ОЗУ");
        if(Plan.Kind is "gpu" or "cpu" or "ram") Diagnostics.Summarize(this);
        if(state=="completed" && Errors==0 && Plan.Kind=="gpu" && !Plan.DxProbe && !Plan.Combined && Plan.Valid()) {
            string? missing=Results.GetValueOrDefault("gpuIncompleteStages")!=0?"Недостаточно данных об одном из этапов проверки GPU. Подробности в отчёте.":
                Results.ContainsKey("dualApi")&&DualEvidence.Missing(Results) is {} issue?issue:!GpuTiming.Complete(this)?"Не подтверждена полная длительность проверки после прогрева.":
                Results.ContainsKey("gpuProof")?GraphicsBenchmark.Missing(this):null;
            if(missing!=null){
                state="incomplete";
                reason=missing;
                Miss(missing);
            } else if(!GpuLoadEvidence.ProfileReached(this)) {
                state="incomplete";
                reason="Недостаточно данных о длительной нагрузке GPU. Стресс-тест не подтверждён. Проверьте график и температурные ограничения.";
                Miss("Подтверждённая нагрузка GPU в выбранном диапазоне");
            }
        }
        // This marker is only written for a returned workload. Cancellation,
        // driver failures and protection stops must never advance a sequence.
        if(state is "completed" or "diagnostic" && !protectionStop&&
            (Errors>0||Results.GetValueOrDefault("thermalFlags")>0||Results.GetValueOrDefault("slowdownFlags")>0))
            Results["workloadComplete"]=1;
        bool gpu=Plan.Kind=="gpu";
        if(gpu&&protectionStop)Results["gpuProtectionStop"]=1;
        if(state!="completed") Miss("Полный цикл выбранного профиля");
        // An identical pair violating a model rule is inconclusive. Keep
        // the evidence and error count, never certify or resume this run.
        double Count(string name)=>Results.GetValueOrDefault(name);
        bool ruleOnly=gpu&&Errors>0&&Count("dxRuleMismatch")+Count("glRuleMismatch")+Count("gfxRuleMismatch")==Errors&&
            Count("dxPairMismatch")+Count("glPairMismatch")+Count("gfxPairMismatch")==0;
        bool gpuWarning=gpu&&(GpuWarnings.Keys.Any(k=>Count(k)>0)||Count("powerFlags")>0||
            Count("slowdownFlags")>0||Count("thermalFlags")>0||Count("rateChangePct")<=-5);
        if(Errors>0){
            if(state is "completed" or "diagnostic"){
                reason=ruleOnly?"Сверка с правилами сцены не пройдена. Источник расхождения не установлен.":
                    $"Проверка завершена с расхождениями ({Errors}). Подробности в отчёте.";
            }
            state=ruleOnly?"incomplete":"fault";
        }else if(gpuWarning&&state=="completed"){
            reason="Проверка завершена с предупреждениями. Откройте подробности.";
        }
        Severity=ruleOnly&&!protectionStop?"review": state=="fault"||Results.ContainsKey("dxHresult")||
            Results.GetValueOrDefault("displayResets")>0||!gpu&&Results.GetValueOrDefault("thermalFlags")>0||
            Results.GetValueOrDefault("wheaEvents")>0||Results.GetValueOrDefault("gpuPreflightErrors")>0||
            protectionStop?"critical":
            state=="incomplete"?"incomplete":
            state=="completed"&&(gpuWarning||Missing.Count>0||Results.GetValueOrDefault("rateChangePct")<=-5)?"warning":"ok";
        State=state; Reason=reason;
        if(Model!="") {
            string key=Plan.Kind+"|"+Vendor+"|"+Model;
            if(UnitHash!=null) DeviceId=Wire.Hash(key+"|"+UnitHash);
            Configuration=Wire.Hash(key+"|"+Wire.Json(Facts.Where(x=>!BoardSensorReport.IsReading(x.Key)&&!GraphicsInfo.IsSource(x.Key)).OrderBy(x=>x.Key,StringComparer.Ordinal)));
        }
        if(Plan.FlowTenMinutes&&Plan.Valid())GpuTelemetry=GpuTrace.Build(this);
        Snapshot=Wire.Hash(Wire.Json(new{State,Started,Finished,Samples,Results,Errors,Passes}));
    }
}
public static class Wire {
    public static readonly JsonSerializerOptions Opt=new(JsonSerializerDefaults.Web);
    public static string Json<T>(T value)=>JsonSerializer.Serialize(value,Opt);
    public static string Hash(string s)=>Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(s)));
    public static string? Id(string? id) {
        if(string.IsNullOrWhiteSpace(id)) return null;
        string s=id.Trim().ToUpperInvariant();
        if(s.Length<4 || s.Distinct().Count()<2 || Regex.IsMatch(s,@"^(GPU-)?(0+|F+)(-(0+|F+))*$") || Regex.IsMatch(s,"DEFAULT|UNKNOWN|OEM|O.E.M.|TO BE FILLED|NOT SPECIFIED|SERIAL NUMBER|NONE|12345678|01234567|NOT APPLICABLE|N/A|INVALID|UNDEFINED|SYSTEM SERIAL")) return null;
        return Hash(s);
    }
}
public static class Guard {
    public const int StressStopC=100;
    public static double Limit(string kind,double? vendor=null) {
        if(kind is "cpu" or "ram" or "gpu")
            return vendor is >30 and <130?Math.Min(StressStopC,vendor.Value):StressStopC;
        double max=kind switch {"ssd"=>60,"hdd"=>48,_=>throw new ArgumentException()};
        if(vendor is > 30 and < 130) max=Math.Min(max,vendor.Value-7);
        return max;
    }
    public static void Check(Sample s,double limit,bool idle=false) {
        if(s.Temp is null || !double.IsFinite(s.Temp.Value) || s.Temp<5 || s.Temp>145)
            throw new Stop("Нет достоверной температуры. Нагрузка заблокирована.",protection:true);
        if((s.Hotspot is double h && (!double.IsFinite(h) || h<5)) ||
           (s.MemoryC is double m && (!double.IsFinite(m) || m<5)))
            throw new Stop("Некорректные данные дополнительного датчика. Нагрузка заблокирована.",protection:true);
        if(s.Hotspot>=StressStopC||s.MemoryC>=StressStopC)
            throw new Stop($"Достигнут температурный предел {(s.Hotspot>=StressStopC?"Hotspot":"памяти")} {StressStopC} °C.",protection:true);
        if(s.Temp>=limit)
            throw new Stop($"Достигнут температурный предел. Дайте устройству остыть. Порог основного датчика {limit:0.#} °C.",protection:true);
        if(idle && s.Temp>=limit-8) throw new Stop("Недостаточный запас по температуре до старта. Проверьте охлаждение.",protection:true);
    }

}
