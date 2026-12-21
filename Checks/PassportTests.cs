using ByteBridge;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

static class PassportTests {
    public static void Run() {
        var metrics=new Dictionary<string,Dictionary<string,double>> {
            ["gpu"]=new(){["hotspotStopC"]=86,["vramStopC"]=82,["vramRetentionRounds"]=48,["vramHostCoverageKiB"]=16384,
                ["vramAddressRounds"]=32,["vramWalkingRounds"]=24,
                ["dxObservedSec"]=598.93,["dxHighSec"]=530.41,["dxLongestHighSec"]=218.35,
                ["dxWarmupSec"]=12.34,["dxTargetSec"]=405.24,["dxCoolingSec"]=27.08,
                ["gpuComputeUnits"]=24,["gpuPcieMaxGen"]=4,["gpuPcieMaxWidth"]=16,
                ["gpuPciePeakGen"]=3,["gpuPciePeakWidth"]=8,["gpuMemoryBusBits"]=192,["gpuVramPeakUsedMiB"]=7204.35,
                ["gpuMemoryBusyPeakPct"]=99,["gpuCorePeakMv"]=1087.25},
            ["cpu"]=new(){["cpuFp64Checks"]=1048320,["cpuFp64Errors"]=0,
                ["cpuAvxChecks"]=512,["cpuAvx2Checks"]=256,["cpuAvx512Checks"]=0,["cpuFpuChecks"]=256,["cpuVectorErrors"]=0},
            ["ram"]=new(){["ramInversions"]=12,["ramRestoredMiB"]=3072},
            ["ssd"]=new(){["readOps"]=128,["readIOPS"]=867.25,["readMeanMs"]=1.15,
                ["nvmeCriticalMinutes"]=1,["nvmeWarningMinutes"]=32,["readP50Ms"]=1.03,["readP95Ms"]=1.65,["readP99Ms"]=3.46},
            ["hdd"]=new(){["sataCrcRaw"]=7}
        };
        var localOnly=new[]{"readWorstOffset","ramFaultOffset","ramFaultBits","ramFaultPattern","cpuFaultWorker","cpuFaultElement"};
        var id=Guid.NewGuid().ToString("N");
        byte[] key=RandomNumberGenerator.GetBytes(32);
        foreach(var (kind,values) in metrics){
            var job=PagesJob.Parse($"bytebridge://pages/{kind}/{id}/{Convert.ToHexStringLower(key)}")!;
            var r=new Report(new Plan(kind,job.Seconds)){Model="Fixture",Finished=DateTimeOffset.UtcNow};
            foreach(var pair in values)r.Results.Add(pair.Key,pair.Value);
            foreach(string k in localOnly)r.Results.Add(k,12345);
            r.Results["activeSec"]=20;
            // Deliberately exceed a typical report's entropy to test trimming.
            for(int i=1;i<=64;i++)r.Field("Модуль "+i,Convert.ToHexString(RandomNumberGenerator.GetBytes(64)));
            if(kind=="gpu"){
                r.Elapsed=job.Seconds+12.34;
                foreach(string k in new[]{"Производитель","OpenCL · драйвер","Датчик температуры","Контроль троттлинга",
                    "Глобальная память OpenCL, МиБ","Порог драйвера NVML, °C","Предел NVIDIA, °C","Шина памяти, бит",
                    "Память по справочнику NVIDIA (не замер)","Direct3D","Память GPU","PawnIO"})
                    r.Field(k,Convert.ToHexString(RandomNumberGenerator.GetBytes(75)));
                r.Field("Источник отпечатка","Номер платы");
                r.Field("PCI ID","VEN_10DE&DEV_2786&SUBSYS_12345678");
                r.Field("VBIOS","95.04.12.45");
                r.Field("VRAM, МиБ","12288");
                r.Field("Тип видеопамяти","GDDR6");
            }
            var url=job.ReturnLink(JsonSerializer.SerializeToElement(r,Wire.Opt));
            string token=url.Split('.').Last().Replace('-','+').Replace('_','/');
            if(url.Length>=1900||token.Length>1760)throw new Exception("Oversized handoff");
            var bytes=Convert.FromBase64String(token.PadRight((token.Length+3)/4*4,'='));
            var zipped=new byte[bytes.Length-28];
            using var aes=new AesGcm(key,16);
            aes.Decrypt(bytes.AsSpan(0,12),bytes.AsSpan(12,zipped.Length),bytes.AsSpan(12+zipped.Length),zipped,Encoding.ASCII.GetBytes("bb1/"+id+"/"+kind));
            using var gzip=new GZipStream(new MemoryStream(zipped),CompressionMode.Decompress);
            using var parsed=JsonDocument.Parse(gzip);
            var root=parsed.RootElement;
            if(!root.GetProperty("truncated").GetBoolean()||root.GetProperty("packed")[0].GetDouble()!=20)throw new Exception("Legacy dictionary or truncation changed");
            if(kind=="gpu")foreach(string k in new[]{"Источник отпечатка","PCI ID","VBIOS","VRAM, МиБ","Тип видеопамяти"})
                if(root.GetProperty("facts").GetProperty(k).GetString()!=r.Facts[k])throw new Exception("Missing identity field "+k);
            if(kind=="gpu"&&(root.GetProperty("elapsed").GetDouble()!=r.Elapsed||root.GetProperty("seconds").GetInt32()!=job.Seconds))
                throw new Exception("GPU warm-up changed the job or lost precision");
            var sent=root.GetProperty("values");
            foreach(var pair in values)
                if(sent.GetProperty(pair.Key).GetDouble()!=pair.Value)throw new Exception("Missing metric "+pair.Key);
            foreach(var k in localOnly)
                if(sent.TryGetProperty(k,out _))throw new Exception("Local diagnostic escaped "+k);
        }
        // A full GPU report can exceed Windows' URL budget. Preserve all charts
        // for the local receiver and restrict the shell command to the original route.
        var large=new Report(new Plan("gpu",1200){Level=1,GpuMode=2,RenderWidth=640}){Finished=DateTimeOffset.UtcNow};
        large.Results["gpuProof"]=1;
        for(int i=0;i<200;i++)large.Results["counter"+i]=Random.Shared.NextInt64(1L<<50);
        foreach(var mode in new[]{"pages","order"}) {
            var suffix=mode=="order"?"/1200/2/640/1":"";
            var target=PagesJob.Parse($"bytebridge://{mode}/gpu/{id}/{Convert.ToHexStringLower(key)}{suffix}")!;
            var link=target.ReturnLink(JsonSerializer.SerializeToElement(large,Wire.Opt));
            string route=mode=="pages"?"product":"orders";
            if(link.Length<=1900||link.Length>16100||target.BrowserDestination(link)!=PagesJob.Site+"#"+route+"/"+Guid.Parse(id).ToString("D"))
                throw new Exception("GPU loopback size or fallback route");
        }
        // Basic and Pro use the same timeline codec. Include a reading with no
        // load, a true zero and a short gap while switching graphics APIs.
        var dual=new Report(new Plan("gpu",5400){Level=3,GpuMode=2,RenderWidth=1920}){Finished=DateTimeOffset.UtcNow};
        dual.Results["dualApi"]=dual.Results["gpuProof"]=1;
        dual.Samples.Add(new(100,"vram",42));
        dual.Samples.Add(new(1620,"gpuWarmup",50,Load:0));
        var rng=new Random(35);
        for(int i=0;i<3601;i++)dual.Samples.Add(new(1630+.75*i,"render",rng.Next(500,900)/10d,Load:rng.Next(1001)/10d));
        dual.Samples.Add(new(4331,"warmVram",60));
        dual.GlSamples=[new(4330.25,"handoff",76.5){GpuTelemetryGap=true},new(4330.5,"gpuWarmup",76,Load:7)];
        for(int i=0;i<801;i++)dual.GlSamples.Add(new(4334+.75*i,"render",rng.Next(500,900)/10d,Load:rng.Next(1001)/10d));
        dual.GlSamples.Add(new(4935,"afterGl",65));
        var rawDual=JsonSerializer.SerializeToElement(dual,Wire.Opt);
        var stage=JsonSerializer.SerializeToElement(PagesJob.LaptopStage(rawDual),Wire.Opt);
        string chart=stage.GetProperty("gpuChart").GetString()!;
        var binary=Convert.FromBase64String(chart[2..]);
        if(binary.Length!=4405*5||binary[2]!=244||binary[3]!=0||binary[4]!=1||
           binary[3602*5]!=250||binary[3602*5+3]!=255||binary[3602*5+4]!=174||
           binary[^1]>>4!=4)throw new Exception("GPU timeline loss");
        var dualLink=PagesJob.Parse($"bytebridge://pages/gpu/{id}/{Convert.ToHexStringLower(key)}")!.ReturnLink(rawDual);
        if(dualLink.Length>52100||dualLink.Length<16000)throw new Exception("GPU timeline packet size");
        var encoded=dualLink.Split('.').Last().Replace('-','+').Replace('_','/');
        var data=Convert.FromBase64String(encoded.PadRight((encoded.Length+3)/4*4,'='));
        var compressed=new byte[data.Length-28];
        using(var cipher=new AesGcm(key,16))
            cipher.Decrypt(data.AsSpan(0,12),data.AsSpan(12,compressed.Length),data.AsSpan(data.Length-16),compressed,Encoding.ASCII.GetBytes("bb1/"+id+"/gpu"));
        using(var unzip=new GZipStream(new MemoryStream(compressed),CompressionMode.Decompress))
        using(var doc=JsonDocument.Parse(unzip))
            if(doc.RootElement.GetProperty("gpuChart").GetString()!=chart)throw new Exception("GPU timeline mismatch");
        Console.WriteLine($"GPU timeline in both passport formats, {binary.Length/5} points, {dualLink.Length} chars");
        // The 32-row cap applies to the summary only. All other metrics are
        // delivered as expandable groups in the same authenticated packet.
        var buyer=PagesJob.Parse($"bytebridge://order/gpu/{id}/{Convert.ToHexStringLower(key)}/1800/3/3840")!;
        foreach(var job in new[]{buyer,PagesJob.Parse($"bytebridge://pages/gpu/{id}/{Convert.ToHexStringLower(key)}")!}){
            Reject(job,new Plan("gpu",60){Combined=true});
            Reject(job,new Plan("gpu",1200){Scenario=true});
        }
        var cpu=PagesJob.Parse($"bytebridge://pages/cpu/{id}/{Convert.ToHexStringLower(key)}")!;
        Reject(cpu,new Plan("cpu",900){Scenario=true,CpuProfile="auto",CpuThreads=1});
        Reject(cpu,new Plan("cpu",900){CpuProfile="avx2"});
        Reject(cpu,new Plan("cpu",900){CpuThreads=1});
        var mb=PagesJob.Parse($"bytebridge://pages/mb/{id}/{Convert.ToHexStringLower(key)}")!;
        Reject(mb,new Plan("mb",0){LocalSensors=true});
        static void Reject(PagesJob job,Plan plan){
            var report=new Report(plan){Finished=DateTimeOffset.UtcNow};
            try{
                job.ReturnLink(JsonSerializer.SerializeToElement(report,Wire.Opt));
                throw new Exception("Local-only diagnostic escaped into a marketplace passport");
            }catch(Stop){}
        }
        var detail=Enumerable.Range(1,130).Select(i=>new[]{"GPU "+i,"42","0 %","42"}).ToArray();
        const string fragment="#bb-result/fixture";
        JsonElement? Card(int count){
            var data=JsonSerializer.SerializeToUtf8Bytes(new{rows=detail.Take(count),groups=new object[][]{["GPU",detail]}});
            var iv=RandomNumberGenerator.GetBytes(12);
            var cipher=new byte[data.Length];
            var tag=new byte[16];
            using var aes=new AesGcm(key,16);
            aes.Encrypt(iv,data,cipher,tag,Encoding.UTF8.GetBytes("bb-compare-v1/"+fragment));
            return buyer.Comparison(Convert.ToBase64String([..iv,..cipher,..tag]),fragment);
        }
        if(Card(20)?.GetProperty("groups")[0][1].GetArrayLength()!=130||Card(32)==null||Card(33)!=null)
            throw new Exception("Buyer comparison row budget changed");
        Console.WriteLine("Extended passport metrics, local-only details and bounded handoff passed");
    }
}
