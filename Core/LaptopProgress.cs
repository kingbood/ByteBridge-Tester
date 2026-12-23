using System.Text.Json;

namespace ByteBridge;

public sealed record CoolingSample(double PeakCpu,double PeakGpu,int? CpuStop=null,int? GpuStop=null);
public sealed record BookPoint(Plan[] Plans,string Gpu,string? Ticket,bool History,string Identity,long Started,
    Dictionary<string,string> Disks,JsonElement[] Stages,Dictionary<string,string> Manual,CoolingSample? Cooling=null,
    Dictionary<string,int>? InspectionTests=null,BoardPorts? Ports=null);

// Only an encrypted local checkpoint can supply earlier steps.
public sealed class LaptopProgress(Plan[] plans,string gpu,PagesJob? target,string identity,long started) {
    public CoolingSample? Cooling {get;set;}
    public Dictionary<string,int>? InspectionTests {get;set;}
    public BoardPorts? Ports {get;set;}
    public PagesJob? Target {get;}=target;
    public long Started {get;}=started;
    public readonly Dictionary<string,string> Disks=new();
    readonly List<object> stages=[];
    public IReadOnlyList<object> Stages=>stages;
    public BookPoint Capture(Dictionary<string,string> manual)=>new(plans,gpu,Target?.Id,Target?.History==true,
        identity,Started,Disks,stages.Select(s=>JsonSerializer.SerializeToElement(s,Wire.Opt)).ToArray(),manual,Cooling,InspectionTests,Ports);
    public static LaptopProgress? Open(BookPoint b,PagesJob? launch,long now){
        if(now<b.Started||now-b.Started>=86400000||b.Plans.Length is not (5 or 6)||b.Stages.Length>b.Plans.Length||
           (b.History?launch!=null||b.Ticket==null:b.Ticket!=launch?.Id)||launch?.Buyer==true)return null;
        var disk=b.Plans.Length==6?"both":b.Plans[1].Kind;
        var width=b.Plans[^1].RenderWidth;
        if(!b.Plans[^1].Valid()||!b.Plans.SequenceEqual(Laptop.Plans(b.Plans[0].Level,disk,b.Plans[^1].GpuMode,width)))return null;
        var cycle=new LaptopProgress(b.Plans,b.Gpu,b.History?PagesJob.ForNotebookHistory(b.Ticket):launch,b.Identity,b.Started);
        cycle.Cooling=b.Cooling;
        try {
            cycle.InspectionTests=NotebookChecks.Inspection(JsonSerializer.SerializeToElement(new{b.InspectionTests},Wire.Opt));
            if(b.Ports!=null)cycle.Ports=BoardPorts.Read(JsonSerializer.SerializeToElement(b.Ports,Wire.Opt));
        }catch(Stop){return null;}
        foreach(var (k,v) in b.Disks)cycle.Disks[k]=v;
        foreach(var s in b.Stages){
            var p=b.Plans[cycle.Next];
            if(s.GetProperty("kind").GetString()!=p.Kind||s.GetProperty("seconds").GetInt32()!=p.Seconds||
                s.GetProperty("state").GetString()!="completed"||s.GetProperty("errors").GetInt64()!=0)return null;
            if(p.Kind=="gpu"&&(!s.TryGetProperty("values",out var values)||!GpuTiming.Complete(p,s,values)||
                TestProgress.GpuFault(values)))return null;
            cycle.stages.Add(s.Clone());
        }
        return cycle;
    }
    // Distinct from standalone tests and from every other stage, notebook and ticket.
    public Plan? Current=>Complete?null:plans[Next];
    public string StageKey=>Wire.Hash(Wire.Json(new{scope="notebook-stage-v1",Started,Target?.Id,identity,gpu,
        Next,Current,disks=Disks.OrderBy(x=>x.Key)}));
    public bool CanResume(TestProgress cp,DateTimeOffset now)=>Current==cp.Plan&&
        now.ToUnixTimeMilliseconds()-Started is >=0 and <86400000&&cp.Started.ToUnixTimeMilliseconds()>=Started&&
        cp.Fresh(now)&&cp.WithinWindow();
    public int Next=>stages.Count;
    public bool Complete=>Next==plans.Length;
    public int CoolingMs=>0;
    public bool Matches(Plan[] current,string? key,string machine,long now)=>
        now>=Started && now-Started<86400000 && gpu==key && identity==machine && current.Length==plans.Length &&
        plans.SkipLast(1).SequenceEqual(current.SkipLast(1)) &&
        (plans[^1]==current[^1]||!Complete&&plans[^1] with {GpuMode=current[^1].GpuMode}==current[^1]);
    public void SelectMode(int mode){
        if(!Complete&&mode is >=1 and <=3)plans[^1]=plans[^1] with {GpuMode=mode};
    }
    public bool DiagnosticOnly {get;private set;}
    public bool KeepFindings(Plan plan,JsonElement report){
        if(Complete||plan!=plans[Next]||!Laptop.FinishedWithFindings(plan,report))return false;
        stages.Add(PagesJob.LaptopStage(report));
        DiagnosticOnly=true;
        return true;
    }
    public bool Accept(Plan plan,JsonElement report){
        if(Complete||plan!=plans[Next]||!Laptop.Passed(plan,report))return false;
        stages.Add(PagesJob.LaptopStage(report));
        return true;
    }
}
