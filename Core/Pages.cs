using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ByteBridge;

// A Pages job only names an existing local draft or order. Neither the command line nor
// a remote page may select an arbitrary callback, shell command or workload.
public sealed class PagesJob {
    public const string Site="https://kingbood.github.io/ByteBridge/";
    public string Id {get;}
    public bool Buyer {get;}
    public bool History {get;private init;}
    public static PagesJob LaptopJob(string id,string secret,bool compare=false)=>new(id,"laptop",secret,compare);
    // A separate, domain-separated key authenticates export files from this browser launch.
    public JsonElement NotebookPacket(JsonElement report){
        if(Kind!="laptop")throw new InvalidOperationException();
        var data=JsonSerializer.SerializeToUtf8Bytes(report);
        var recovery=HMACSHA256.HashData(key,Encoding.ASCII.GetBytes("bb-nb-export/"+Id));
        return JsonSerializer.SerializeToElement(new{schema="bb-nb-export-1",payload=Convert.ToBase64String(data),
            mac=Convert.ToHexStringLower(HMACSHA256.HashData(recovery,data))});
    }
    public string LaptopLink(JsonElement report){
        if(Kind!="laptop")throw new InvalidOperationException();
        var plain=JsonSerializer.SerializeToUtf8Bytes(report);
        var bytes=new byte[plain.Length+28];
        RandomNumberGenerator.Fill(bytes.AsSpan(0,12));
        using var aes=new AesGcm(key,16);
        aes.Encrypt(bytes.AsSpan(0,12),plain,bytes.AsSpan(12,plain.Length),bytes.AsSpan(bytes.Length-16),Encoding.ASCII.GetBytes("bb-laptop-1/"+Id));
        return Site+"#laptop/"+Convert.ToBase64String(bytes);
    }
    // Reserve the listing identity before the first measurement so future buyer checks use the same salt.
    public static PagesJob ForNotebookHistory(string? savedId=null)=>new(savedId??Guid.NewGuid().ToString("N"),"laptop",Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32)),false){History=true};
    public static PagesJob ForHistory(string kind){
        if(!Plan.Options.ContainsKey(kind))throw new ArgumentException(nameof(kind));
        return new PagesJob(Guid.NewGuid().ToString("N"),kind,Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32)),false){History=true};
    }
    public string HistoryUrl=>History?Site+"#bb-history/"+Kind+"/"+Id+"/"+Convert.ToHexStringLower(key):throw new InvalidOperationException();
    public string Kind {get;}
    public Plan? SellerPlan {get;private init;}
    public int Seconds=>SellerPlan?.Seconds??Plan.Options[Kind][0];
    readonly byte[] key;
    // Only the Windows recovery store may persist this capability. Never send it to the UI.
    public string SellerLaunch(){
        if(Buyer||History)throw new InvalidOperationException();
        return "bytebridge://"+(Kind=="laptop"?"laptop/":"pages/"+Kind+"/")+Id+"/"+Convert.ToHexStringLower(key);
    }
    public PagesJob NotebookRecovery(){
        if(Kind!="laptop"||Buyer||History)throw new InvalidOperationException();
        var export=HMACSHA256.HashData(key,Encoding.ASCII.GetBytes("bb-nb-export/"+Id));
        return LaptopJob(Id,Wire.Hash("bb-nb-resume-v1/"+Id+"/"+Convert.ToHexStringLower(export)));
    }
    public string ProfileFragment=>"#bb-profile/"+Convert.ToHexStringLower(HMACSHA256.HashData(key,Encoding.ASCII.GetBytes("bb-profile-v1/"+Id)));
    internal string ReturnProof=>Convert.ToHexStringLower(HMACSHA256.HashData(key,Encoding.ASCII.GetBytes("bb-tab-v1/"+Id)));
    PagesJob(string id,string kind,string secret,bool buyer) {
        Buyer=buyer;
        Id=id;Kind=kind;key=Convert.FromHexString(secret);
    }
    internal System.Text.Json.JsonElement? Comparison(string token,string fragment){
        try{
            var data=Convert.FromBase64String(token);
            if(data.Length<29||data.Length>45000)return null;
            var plain=new byte[data.Length-28];
            using var aes=new AesGcm(key,16);
            aes.Decrypt(data.AsSpan(0,12),data.AsSpan(12,plain.Length),data.AsSpan(data.Length-16),plain,
                Encoding.UTF8.GetBytes("bb-compare-v1/"+fragment));
            var card=JsonSerializer.Deserialize<JsonElement>(plain);
            if(card.ValueKind==JsonValueKind.Object&&card.TryGetProperty("rows",out var rows)&&rows.ValueKind==JsonValueKind.Array&&rows.GetArrayLength()<=32)return card;
        }catch(Exception e)when(e is CryptographicException or JsonException or FormatException){}
        return null;
    }
    public static PagesJob? Parse(string arg) {
        const string fields=@"(?<kind>gpu|cpu|ram|ssd|hdd|mb){S}(?<id>[a-f0-9]{32}){S}(?<key>[a-f0-9]{64})(?:{S}(?<seconds>[1-9][0-9]{2,4}){S}(?<modeId>[0-3]){S}(?<width>0|[1-9][0-9]{2,3})(?:{S}(?<level>[123]))?)?";
        var m=Regex.Match(arg,@"\A(?:bytebridge://(?<mode>pages|order)/"+fields.Replace("{S}","/")+@"/?|ByteBridge-(?<mode>pages|order)-"+fields.Replace("{S}","-")+@"(?: \(\d{1,3}\))?\.exe)\z",RegexOptions.CultureInvariant);
        if(!m.Success)return null;
        bool buyer=m.Groups["mode"].Value=="order";
        string kind=m.Groups["kind"].Value;
        Plan? locked=null;
        if(m.Groups["seconds"].Success){
            locked=new Plan(kind,int.Parse(m.Groups["seconds"].Value)){
                Level=m.Groups["level"].Success?int.Parse(m.Groups["level"].Value):0,
                RenderWidth=int.Parse(m.Groups["width"].Value),GpuMode=int.Parse(m.Groups["modeId"].Value)};
            if(!buyer||locked.Level==0&&kind!="gpu"||kind=="gpu"&&(locked.RenderWidth==0||locked.GpuMode==0)||!locked.Valid())return null;
        }
        return new(m.Groups["id"].Value,kind,m.Groups["key"].Value,buyer){SellerPlan=locked};
    }
    static string Trim(string? text,int max) {
        string clean=(text??"").Trim();
        return clean.Length<=max?clean:clean[..(max-1)]+"…";
    }
    static readonly HashSet<string> Fields=["PCI ID","Прошивка","VRAM, МиБ","Тип видеопамяти","VBIOS","OpenCL · драйвер","Глобальная память OpenCL, МиБ","Ядра","Потоки","Сокет","Модулей","Настроено 1, MT/s","Ёмкость, байт","Интерфейс","SMART","Ревизия","BIOS","Установленный процессор","Слоты RAM по SMBIOS","Установлено модулей",
        "Шина памяти, бит","Термозащита GPU","Порог драйвера NVML, °C","Предел NVIDIA, °C","Память по справочнику NVIDIA (не замер)",
        "Производитель","Источник отпечатка","Серийный номер платы","Частота WMI, МГц","Кэш L2, КиБ","Кэш L3, КиБ",
        "ОЗУ, МиБ","Опрошено устройств PnP","PCI Vendor","HealthStatus Windows","Датчик температуры","Контроль троттлинга","Direct3D","Direct3D · первое расхождение","VRAM · место расхождения","Память GPU","PawnIO","Термодатчики DIMM"];
    static readonly string[] Groups=["Устройства PCI / PCIe","Контроллеры SATA","USB","Сеть","Аудио"];
    static bool PublicField(string k)=>GraphicsInfo.IsSource(k)||Fields.Contains(k)||Groups.Any(g=>k==g||k==g+" · устройств")
        ||Regex.IsMatch(k,@"\A(Модуль [0-9]+|(Настроено|Паспортная скорость) [0-9]+, MT/s|SPD [0-9]+ · [^, ]{1,24}, нс)\z");
    // Drop optional descriptions first. Preserve the comparison keys used by
    // identity.js, especially the GPU fingerprint source (UUID vs board ID).
    static int Priority(string name)=>name switch {
        "SMART" or "BIOS" or "Опрошено устройств PnP" or "VRAM, МиБ" or "ОЗУ, МиБ" or "Интерфейс"=>-2,
        "Источник отпечатка" or "PCI ID" or "VBIOS" or "Тип видеопамяти" or "Ядра" or "Потоки" or
            "Модулей" or "Ревизия" or "Ёмкость, байт" or "Прошивка"=>-1,
        // Detailed GPU reports can exhaust the URL budget. Keep the sources
        // of the thermal readings ahead of optional marketing descriptions.
        "Термозащита GPU" or "Датчик температуры" or "Контроль троттлинга"=>0,
        _ when GraphicsInfo.IsSource(name)=>0,
        _=>Groups.Contains(name)?4:name.StartsWith("SPD ")?3:Fields.Contains(name)?1:2
    };
    static byte[] Pack(byte[] bytes) {
        using var buffer=new MemoryStream();
        using(var gzip=new GZipStream(buffer,CompressionLevel.Optimal,true))gzip.Write(bytes);
        return buffer.ToArray();
    }
    // 0.8 wire dictionary shared with tester-pages.js. Append only. Unknown metrics
    // are sent by literal key, preserving the complete public report schema.
    static readonly string[] Metrics="activeSec stopC tempSamples idleC meanC marginC stressLoad stressMhz stressWatts earlyRate lateRate rateChangePct clockChangePct thermalFlags throttleReads slowdownFlags powerFlags sensorLosses minTjMarginC wheaEvents displayResets diskEvents availableRamMiB availableCommitMiB gpuPreflightErrors vramBufferMiB vramSegments vramPatterns vramHostWords vramInitialRounds vramWarmRounds vramRounds vramErrors computeErrors integerErrors integerRuns checkedGflops dxWidth dxHeight dxFrames dxErrors dxPixels dxFps dxActiveSec dxHresult vramSec stressSec renderSec warmVramSec benchSec rampSec fillSec verifySec workers shaErrors sha256MiBs cpuFloatChecks cpuFloatErrors cpuIntegerChecks cpuIntegerErrors bufferMiB ramErrors ramPatterns ramVerifiedMiB smartSamples readCoveragePct sampleMiB sampleReadMiBs readErrors readMaxMs slowReads availableSpare spareThreshold unsafeShutdowns powerOnHours percentageUsed pending reallocated mediaErrors criticalWarning uncorrectable minute1 minute2 minute3 minute4 minute5 minute6 minute7 minute8 minute9 minute10 minute11 minute12 minute13 minute14 minute15".Split(' ');
    static readonly string[] Channels=["temp","hotspot","memoryC","load","mhz","memoryMhz","watts","rpm","rate"];
    static readonly JsonSerializerOptions Compact=new(JsonSerializerDefaults.Web){Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping};
    public static object LaptopStage(JsonElement r) {
        var plan=r.GetProperty("plan").Deserialize<Plan>(Wire.Opt)!;
        var (peaks,values)=Measurements(r);
        var facts=r.GetProperty("facts").EnumerateObject()
            .Where(p=>PublicField(p.Name)&&!p.Name.Contains("Серийный",StringComparison.OrdinalIgnoreCase))
            .ToDictionary(p=>p.Name,p=>Trim(p.Value.GetString(),156));
        return new {v=2,version=r.GetProperty("version").GetString(),kind=plan.Kind,plan.Level,plan.Seconds,
            state=r.GetProperty("state").GetString(),severity=r.GetProperty("severity").GetString(),
            finished=r.GetProperty("finished").GetDateTimeOffset().ToUnixTimeMilliseconds(),
            model=Trim(r.GetProperty("model").GetString(),98),errors=r.GetProperty("errors").GetInt64(),
            passes=r.GetProperty("passes").GetInt64(),elapsed=r.GetProperty("elapsed").GetDouble(),
            peaks,values,facts,gpuChart=plan.Kind=="gpu"?GpuTimeline.Pack(r):null,missingCount=r.GetProperty("missing").GetArrayLength()};
    }
    static (Dictionary<string,double>,Dictionary<string,double>) Measurements(JsonElement r) {
        var peaks=new Dictionary<string,double>();
        foreach(var sample in r.GetProperty("samples").EnumerateArray()) {
            foreach(var k in Channels) {
                if(k=="rate"&&sample.GetProperty("phase").GetString() is "render" or "gpuWarmup")continue;
                if(sample.TryGetProperty(k,out var v)&&v.ValueKind==JsonValueKind.Number&&v.TryGetDouble(out var n)&&double.IsFinite(n))
                    peaks[k]=Math.Max(peaks.GetValueOrDefault(k,double.MinValue),Math.Round(n,2));
            }
        }
        // Only totals cross over for the extended checks. Worker IDs and exact
        // offsets are useful locally but unnecessary in the public comparison.
        var values=r.GetProperty("results").EnumerateObject()
            .Where(x=>x.Value.ValueKind==JsonValueKind.Number&&x.Name is not
                ("warmVramWaitSec" or "warmVramWorkSec" or "renderWallSec" or "benchBytes" or "benchWorkSec" or "readWorstOffset" or "ramFaultOffset" or "ramFaultBits" or "ramFaultPattern" or "cpuFaultWorker" or "cpuFaultElement"))
            .ToDictionary(x=>x.Name,x=>Math.Round(x.Value.GetDouble(),x.Name is "extendedMiB" or "readUniqueMiB" or "readCoveragePct" or "dxActiveSec" or "cpuMixedMiB" or "disk4kSec" or "readIoSec"?6:2));
        return (peaks,values);
    }
    // Never pass a long encrypted payload to ShellExecute. Opening the existing
    // listing/order wakes its authenticated loopback receiver in the original profile.
    public string ListingUrl=>Site+(Buyer?"#orders/":"#product/")+Guid.ParseExact(Id,"N").ToString("D");
    public string BrowserDestination(string link) {
        if(link.Length<1900)return link;
        return ListingUrl;
    }
    public string ReturnLink(JsonElement r) {
        Plan? plan=r.GetProperty("plan").Deserialize<Plan>(Wire.Opt);
        if(plan==null||plan.Isolated||plan.Kind!=Kind||plan.DxProbe||plan.Combined||plan.Scenario||(plan.LocalSensors&&!History)||
           plan.CpuProfile!=null||plan.CpuThreads!=0||(plan.Level==0&&Kind!="gpu"&&plan.Seconds!=Seconds)||(SellerPlan!=null&&plan!=SellerPlan)||(Buyer&&SellerPlan==null&&plan.Level!=0)||!plan.Valid())
            throw new Stop("Неверное задание.");
        var (peaks,values)=Measurements(r);
        // Keep new CPU instruction and GPU sensor counters in values, even
        // when skipped (zero). Older sites reject unknown packed positions.
        var packed=Metrics.Select(k=>values.Remove(k,out var n)?(double?)n:null).ToArray();
        Array.Resize(ref packed,Array.FindLastIndex(packed,n=>n.HasValue)+1);
        var facts=r.GetProperty("facts").EnumerateObject().Where(p=>PublicField(p.Name)&&(!History||p.Name!="Серийный номер платы"))
            .OrderBy(p=>Priority(p.Name))
            .ToDictionary(p=>p.Name,p=>Trim(p.Value.GetString(),156));
        var absent=r.GetProperty("missing").EnumerateArray().Select(p=>Trim(p.GetString(),140)).ToList();
        var missingCount=absent.Count;
        var unit=r.TryGetProperty("unitHash",out var u)&&u.ValueKind==JsonValueKind.String ? u.GetString() : null;
        if(unit==null||!Regex.IsMatch(unit,@"\A[a-f0-9]{64}\z")) unit=null;
        var state=r.GetProperty("state").GetString();
        var reason=Trim(r.GetProperty("reason").GetString(),144);
        var model=Trim(r.GetProperty("model").GetString(),98);
        bool truncated=facts.Values.Any(x=>x.EndsWith('…'));
        byte[] plain;
        // Graphs and disk latency maps use the local listener when the link
        // is long. Keep SMART facts and explicit missing fields intact.
        var gpuChart=Kind=="gpu"?GpuTimeline.Pack(r):null;
        bool mappedDisk=(Kind is "ssd" or "hdd")&&values.ContainsKey("diskReadVersion");
        int maxBytes=gpuChart!=null?38000:Kind=="gpu"&&values.ContainsKey("gpuProof")?11900:mappedDisk||Kind=="mb"?6000:1280;
        while(true){
            plain=Pack(JsonSerializer.SerializeToUtf8Bytes(new{
                v=2,version=r.GetProperty("version").GetString(),truncated,unit,buyer=Buyer,kind=Kind,level=plan.Level,seconds=plan.Seconds,model,state,reason=state=="completed"?"":reason,
                finished=r.GetProperty("finished").GetDateTimeOffset().ToUnixTimeMilliseconds(),
                elapsed=Math.Round(r.GetProperty("elapsed").GetDouble(),values.ContainsKey("dxWarmupSec")?2:1),
                errors=r.GetProperty("errors").GetInt64(),passes=r.GetProperty("passes").GetInt64(),
                values,packed,peaks,facts,absent,missingCount,gpuChart
            },Compact));
            if(plain.Length<=maxBytes && facts.Count<=96 && absent.Count<=128)break;
            truncated=true;
            if(facts.Count>96||facts.Count>0&&Groups.Contains(facts.Keys.Last()))facts.Remove(facts.Keys.Last());
            else if(absent.Count!=0)absent.RemoveAt(absent.Count-1);
            else if(facts.Count!=0)facts.Remove(facts.Keys.Last());

            else if(reason.Length>54)reason=Trim(reason,54);
            else if(model.Length>54)model=Trim(model,54);
            else throw new Stop("Сводка слишком велика для ссылки.");
        }
        // Only ciphertext goes into the fragment. The 256-bit key stays in the
        // original profile and its downloaded file or explicit protocol link.
        var packet=new byte[12+plain.Length+16];
        RandomNumberGenerator.Fill(packet.AsSpan(0,12));
        using var aes=new AesGcm(key,16);
        aes.Encrypt(packet.AsSpan(0,12),plain,packet.AsSpan(12,plain.Length),packet.AsSpan(12+plain.Length),
            Encoding.ASCII.GetBytes((History?"bb-history1/":Buyer?"bb-order1/":"bb1/")+Id+"/"+Kind));
        return Site+"#bb-result/"+Id+"."+Convert.ToBase64String(packet).TrimEnd('=').Replace('+','-').Replace('/','_');
    }
}
