using System.Text.Json;
using System.Text.Json.Serialization;

namespace ByteBridge;

internal sealed record ProTask(string Id,Plan Plan,string? GraphicsKey);
internal sealed record ProGroup(ProTask[] Tasks,int Repeat,int PauseSeconds,bool Cooldown=false);
internal sealed record ProSuite(string Mode,string Name,int Cycles,bool StopOnError,ProGroup[] Groups) {
    // Pauses separate runs. Explicit timed cooling includes the final run.
    [JsonIgnore] public int Duration=>checked((int)(Groups.Sum(g=>(long)(g.Tasks.Max(t=>t.Plan.Seconds)+g.PauseSeconds)*g.Repeat)*Cycles-
        (Groups[^1].Cooldown?0:Groups[^1].PauseSeconds)));
}

internal sealed record ProAdapter(string? Key,string Name,long Mb,bool Dx12,bool Ray,bool Vulkan,
    string? DxReason,string? VkReason,string Vendor,string? Pci,int? Bus,string? Luid,bool Integrated,
    long? SharedMiB,long? DedicatedMiB,bool OpenCl,bool Dx11,bool OpenGl,bool Selectable,string? Reason){
    public double? FreeMiB{get;init;}
    public double? BudgetMiB{get;init;}
}
internal sealed record ProBudget(long AvailableMiB,long CommitMiB,long PlannedRamMiB,long PlannedCommitMiB,
    IReadOnlyDictionary<string,long> VideoMiB);

internal sealed partial class ProRunner {
    static readonly HashSet<string> Fields=["kind","seconds","cpuThreads","cpuProfile","cpuWork","steady",
        "cacheKiB","cacheLevel","localTask","localGpu","gpuMode","renderWidth","vramMiB","vramPercent",
        "ramMiB","ramPercent","ramThreads","ramPattern","ramAutoTime","write","extended"];

    static void Check(bool allowed,string reason){
        if(!allowed)throw new Stop(reason);
    }
    static void Schema(JsonElement item,params string[] allowed){
        Check(item.ValueKind==JsonValueKind.Object,"Ожидался объект настроек.");
        HashSet<string> seen=[];
        foreach(var p in item.EnumerateObject())
            Check(seen.Add(p.Name)&&allowed.Contains(p.Name),"Недопустимый или повторный параметр сценария.");
    }
    static bool IsKey(string? key)=>key?.Length==64&&key.All(char.IsAsciiHexDigit);
    internal static ProSuite Parse(JsonElement request,bool template=false){
        try {
            Schema(request,"action","mode","name","cycles","stopOnError","groups","consent","share");
            if(template){
                Check(!request.TryGetProperty("action",out _)&&!request.TryGetProperty("consent",out _)&&!request.TryGetProperty("share",out _),
                    "В шаблоне допустимы только параметры проверок.");
            }else{
                Check((!request.TryGetProperty("action",out var action)||action.GetString()=="proStart")&&
                    request.GetProperty("consent").GetBoolean()&&!request.GetProperty("share").GetBoolean(),
                    "Подтвердите запуск локальных проверок без публикации.");
            }
            var mode=request.GetProperty("mode").GetString()??"";
            var name=request.GetProperty("name").GetString()?.Trim()??"";
            int cycles=request.GetProperty("cycles").GetInt32();
            bool stop=request.GetProperty("stopOnError").GetBoolean();
            var groups=request.GetProperty("groups");
            Check(mode is "multiTest" or "multiGpu" or "scenario" or "queue","Неизвестный режим проверки.");
            Check(name.Length is >=1 and <=100&&!name.Any(char.IsControl),"Введите название длиной до 100 знаков.");
            Check(cycles is >=1 and <=1440&&groups.GetArrayLength() is >=1 and <=64,"Проверьте число циклов и групп.");
            List<ProGroup> result=[];
            HashSet<string> ids=[];
            foreach(var group in groups.EnumerateArray()){
                Schema(group,"tasks","repeat","pauseSeconds","cooldown");
                bool cooldown=group.TryGetProperty("cooldown",out var rest)&&rest.GetBoolean();
                int repeat=group.GetProperty("repeat").GetInt32(),pause=group.GetProperty("pauseSeconds").GetInt32();
                var raw=group.GetProperty("tasks");
                Check(repeat is >=1 and <=1440&&pause is >=0 and <=86400&&raw.GetArrayLength() is >=1 and <=32,
                    "Проверьте количество задач, повторов и паузу.");
                List<ProTask> tasks=[];
                foreach(var task in raw.EnumerateArray()){
                    Schema(task,"id","plan","graphicsKey");
                    string id=task.GetProperty("id").GetString()??"";
                    var item=task.GetProperty("plan");
                    Schema(item,[..Fields]);
                    var plan=item.Deserialize<Plan>(Wire.Opt)??throw new Stop("Пустой план.");
                    var key=task.TryGetProperty("graphicsKey",out var k)?k.GetString():null;
                    Check(id.Length is >=1 and <=64&&id.All(c=>char.IsAsciiLetterOrDigit(c)||c is '-' or '_')&&ids.Add(id),
                        "Для каждой задачи нужен уникальный идентификатор.");
                    Check(plan.Valid()&&plan.Isolated&&plan.Kind is "cpu" or "ram" or "gpu"&&!plan.Write&&!plan.RamAutoTime,
                        $"Задача {id}. Выберите поддерживаемый локальный профиль CPU, ОЗУ, GPU или VRAM и длительность от 1 до 60 минут.");
                    Check(key==null||plan.Kind=="gpu"&&IsKey(key),"Проверьте выбор видеокарты.");
                    tasks.Add(new(id,plan,key?.ToLowerInvariant()));
                }
                Check(tasks.Count(t=>t.Plan.Kind=="cpu")<=1,"В одной группе возможна только одна проверка процессора.");
                Check(tasks.Count(t=>t.Plan.Kind=="ram")<=1,"ОЗУ проверяется одним процессом на группу.");
                var graphics=tasks.Where(t=>t.Plan.Kind=="gpu").ToArray();
                if(graphics.Length>1)
                    Check(graphics.All(t=>t.GraphicsKey!=null)||graphics.All(t=>t.GraphicsKey==null),
                        "Выберите видеокарту отдельно для каждой задачи GPU.");
                foreach(var device in graphics.GroupBy(t=>t.GraphicsKey))
                    Check(device.Count(t=>t.Plan.LocalGpu=="vram")<=1&&device.Count(t=>t.Plan.LocalGpu!="vram")<=1,
                        "Одна видеокарта поддерживает один движок и одну проверку VRAM в группе.");
                if(mode is "multiTest" or "multiGpu")
                    Check(groups.GetArrayLength()==1&&tasks.Count>=2,"Выберите минимум две параллельные проверки в одной группе.");
                if(mode=="multiGpu")
                    Check(graphics.Length==tasks.Count&&graphics.Select(t=>t.GraphicsKey).Distinct().Count()>=2,
                        "Выберите как минимум две разные видеокарты.");
                Check(!cooldown||pause>0,"Для охлаждения укажите длительность в секундах.");
                result.Add(new(tasks.ToArray(),repeat,pause,cooldown));
            }
            var suite=new ProSuite(mode,name,cycles,stop,result.ToArray());
            Check(suite.Duration<=86400,"Суммарное время с паузами и повторами не должно превышать 24 часа.");
            return suite;
        }catch(Exception e) when(e is JsonException or InvalidOperationException or FormatException or OverflowException or KeyNotFoundException){
            throw new Stop("Проверьте формат настроек, параметры задач и предел 24 часа.");
        }
    }

    internal static IEnumerable<string> RequiredFeatures(ProSuite suite){
        HashSet<string> keys=[suite.Mode];
        if(suite.Cycles>1||suite.Groups.Any(g=>g.Repeat>1))keys.Add("loops");
        foreach(var group in suite.Groups){
            var cards=group.Tasks.Where(t=>t.Plan.Kind=="gpu").Select(t=>t.GraphicsKey).Distinct().Count();
            if(cards>=2)keys.Add("multiGpu");
            if(group.Tasks.Length>1&&group.Tasks.Length>cards)keys.Add("multiTest");
        }
        return keys;
    }

    internal static ProSuite Bind(ProSuite suite,ProAdapter[] devices){
        ProTask BindOne(ProTask task){
            if(task.Plan.Kind!="gpu")return task;
            var found=devices.Where(d=>task.GraphicsKey==null||string.Equals(d.Key,task.GraphicsKey,StringComparison.OrdinalIgnoreCase)).ToArray();
            Check(found.Length==1,$"Задача {task.Id}. Устройство не найдено или выбор неоднозначен. Выберите конкретную видеокарту.");
            var d=found[0];
            Check(d.Selectable&&IsKey(d.Key),d.Reason??"Не удалось подтвердить выбранный адаптер.");
            string engine=task.Plan.LocalGpu!;
            bool supported=engine switch {
                "auto"=>d.Dx11||d.Dx12,"dx"=>d.Dx11,"dx12"=>d.Dx12,"rt"=>d.Dx12&&d.Ray,
                "gl"=>d.OpenGl,"vulkan"=>d.Vulkan,"compute" or "vram"=>d.OpenCl,_=>false
            };
            Check(supported,$"{d.Name}. Движок {engine} недоступен. "+(engine=="vulkan"?d.VkReason:engine is "dx12" or "rt"?d.DxReason:null));
            return task with{GraphicsKey=d.Key!.ToLowerInvariant()};
        }
        var groups=suite.Groups.Select(g=>g with{Tasks=g.Tasks.Select(BindOne).ToArray()}).ToArray();
        return suite with{Groups=groups};
    }

    // One admission ledger per simultaneous group. No allocation, throttling or
    // adjustment of Plan fields. The original engines keep their own live probes.
    internal static ProBudget Budget(ProGroup group,ProAdapter[] devices,SystemMemory memory){
        long ram=0,commit=0;
        Dictionary<string,long> video=[];
        var usable=Math.Min(memory.AvailableMiB,memory.CommitMiB);
        Check(usable>0,"Windows не вернула доступный объём ОЗУ или запас выделения.");
        foreach(var task in group.Tasks.OrderBy(t=>t.Plan.LocalGpu=="vram")){
            var p=task.Plan;
            if(p.Kind!="gpu"){
                long buffer=p.RamMiB;
                if(p.Kind=="ram"&&buffer==0)
                    buffer=Math.Min(128*1024,memory.AvailableMiB*(p.RamPercent==0?80:p.RamPercent)/100/16*16);
                if(p.Kind=="ram"){
                    // Default/percentage RAM has the ordinary engine's ceiling.
                    // Explicit buffers remain indivisible admission requests.
                    if(p.RamMiB==0)buffer=Math.Min(buffer,(usable-GpuMemoryBudget.ReserveMiB)/16*16);
                    Check(buffer>=64,"Для выбранного объёма ОЗУ требуется минимум 64 МиБ.");
                }
                ram+=buffer;commit+=buffer;
                continue;
            }
            var card=devices.Single(d=>string.Equals(d.Key,task.GraphicsKey,StringComparison.OrdinalIgnoreCase));
            var id=task.GraphicsKey!;
            long capacity=card.Integrated?Math.Min(card.SharedMiB??memory.AvailableMiB,memory.AvailableMiB):card.DedicatedMiB??card.Mb;
            double? free=card.Integrated?null:card.FreeMiB??card.BudgetMiB;
            if(free is double available){
                Check(double.IsFinite(available)&&available>0,$"{card.Name}. Нет подтверждённого запаса видеопамяти.");
                capacity=(long)Math.Floor(Math.Min(capacity>0?capacity:available,available));
            }
            long render=p.Width>640?((long)p.Width*p.Height*32+1048575)/1048576:0;
            long used=video.GetValueOrDefault(id);
            long request=render+(p.LocalGpu is "compute" or "vram"?GpuMemoryBudget.MinMiB:0);
            if(p.LocalGpu=="vram"){
                if(p.VramMiB>0)request=p.VramMiB;
                else if(card.Integrated){
                    var shared=GpuMemoryBudget.Budget(memory.AvailableMiB-ram,memory.CommitMiB-commit,null,true,true);
                    request=GpuMemoryBudget.LocalRequest(p,null,shared.Size,true);
                }else{
                    double? availableVideo=free-used;
                    int ordinary=availableVideo is >=512?GpuMemoryBudget.LocalGoal(availableVideo.Value):
                        GpuMemoryBudget.StressBudget(memory.AvailableMiB-ram,memory.CommitMiB-commit,availableVideo,false).Size;
                    request=GpuMemoryBudget.LocalRequest(p,availableVideo,ordinary,false);
                }
                Check(request>=GpuMemoryBudget.MinMiB,$"{card.Name}. Не хватает видеопамяти для выбранного объёма.");
            }
            Check(capacity<=0||used+request<=capacity,$"{card.Name}. Общий запрос задач превышает доступный объём видеопамяти.");
            video[id]=used+request;
            if(card.Integrated)ram+=request;
            commit+=request;
        }
        const long reserve=GpuMemoryBudget.ReserveMiB;
        Check(ram+reserve<=memory.AvailableMiB,
            $"Недостаточно свободной ОЗУ. Доступно {memory.AvailableMiB} МиБ, требуется {ram+reserve} МиБ с учётом системного резерва {reserve} МиБ. Закройте ненужные программы и повторите проверку.");
        Check(commit+reserve<=memory.CommitMiB,
            $"Недостаточно запаса выделения памяти Windows. Доступно {memory.CommitMiB} МиБ, требуется {commit+reserve} МиБ с учётом системного резерва {reserve} МиБ. Освободите память или разделите задачи.");
        return new(memory.AvailableMiB,memory.CommitMiB,ram,commit,video);
    }
}
