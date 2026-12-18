using System.Text.Json;

namespace ByteBridge;

// Session only. Neither WebView nor an imported report can supply completed steps.
public sealed class LaptopProgress(Plan[] plans,string gpu,PagesJob? target,string identity,long started) {
    public PagesJob? Target {get;}=target;
    public long Started {get;}=started;
    public readonly Dictionary<string,string> Disks=new();
    readonly List<object> stages=[];
    public IReadOnlyList<object> Stages=>stages;
    public int Next=>stages.Count;
    public bool Complete=>Next==plans.Length;
    long cooledAt;
    public int CoolingMs=>(int)Math.Clamp(cooledAt-Environment.TickCount64,0,120000);
    public bool Matches(Plan[] current,string? key,string machine,long now)=>
        now>=Started && now-Started<86400000 && gpu==key && identity==machine && current.Length==plans.Length &&
        plans.SkipLast(1).SequenceEqual(current.SkipLast(1)) &&
        (plans[^1]==current[^1]||!Complete&&plans[^1] with {GpuMode=current[^1].GpuMode}==current[^1]);
    public void SelectMode(int mode){
        if(!Complete&&mode is >=1 and <=3)plans[^1]=plans[^1] with {GpuMode=mode};
    }
    public bool Accept(Plan plan,JsonElement report){
        if(Complete||plan!=plans[Next]||!Laptop.Passed(plan,report))return false;
        stages.Add(PagesJob.LaptopStage(report));
        cooledAt=Environment.TickCount64+120000;
        return true;
    }
}
