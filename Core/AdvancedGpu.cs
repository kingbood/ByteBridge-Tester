using System.Diagnostics;

namespace ByteBridge;

// The adapter is selected once, by LUID. The capability check never counts
// as evidence. Only a completed GPU readback advances the counters.
public sealed record GraphicsSupport(bool Dx12,bool Ray,bool Vulkan,string DxReason,string VkReason) {
    public static GraphicsSupport Detect(uint vendor,long? luid,bool dx=true,bool vk=true) {
        if(luid is not long id)return new(false,false,false,"Нет идентификатора адаптера","Нет идентификатора адаптера");
        bool d=false,r=false,v=false;
        string why="",other="";
        if(dx){
            var s=Dx12Diagnostic.Probe(id);
            d=s.DirectX12;r=d&&s.RayTracing;why=s.Reason;
        }
        if(vk)v=VulkanStress.Probe(vendor,id,out other);
        return new(d,r,v,why,other);
    }
    public string Resolve(string test)=>test switch{
        "auto"=>Dx12?"dx12":"dx",
        "dx12" when !Dx12=>throw new Stop("DirectX 12 недоступен. "+DxReason),
        "rt" when !Ray||!Dx12=>throw new Stop("Трассировка DXR недоступна на выбранном адаптере. "+DxReason),
        "vulkan" when !Vulkan=>throw new Stop("Vulkan недоступен. "+VkReason),
        _=>test
    };
    public string[] ExtraTests()=>new[]{Dx12?"dx12":"",Vulkan?"vulkan":"",Dx12&&Ray?"rt":""}.Where(x=>x!="").ToArray();
    public void Record(Report report,bool dx,bool vk) {
        if(dx){
            report.Results["dx12Available"]=Dx12?1:0;
            report.Field("DirectX 12",Dx12?"Доступен":string.IsNullOrWhiteSpace(DxReason)?"Недоступен":DxReason);
            if(Ray)report.Field("Трассировка лучей","Запросы лучей DXR 1.1 доступны");
        }
        if(vk){
            report.Results["vkAvailable"]=Vulkan?1:0;
            report.Field("Vulkan",Vulkan?"Доступен":string.IsNullOrWhiteSpace(VkReason)?"Недоступен":VkReason);
        }
    }
}

public sealed class GraphicsChecks(Report report,uint vendor,long luid,string[] tests):IDisposable {
    Dx12Diagnostic? dx;
    VulkanStress? vk;
    int index;
    double started;
    long count;
    string Test=>tests[index];
    string Prefix=>Test=="vulkan"?"vk":Test;
    public string Label=>Test switch{"dx12"=>"DirectX 12","vulkan"=>"Vulkan",_=>"DXR 1.1"};
    public bool Pending=>index<tests.Length;
    // Keep at most one extra device alive. A command guard can expire during
    // compilation. Return to the sensor loop, never submit on a stale reading.
    void Prepare(double time){
        started=time;
        count=0;
        if(Test=="vulkan"){
            vk=new VulkanStress(report,vendor,luid);
            if(!vk.Available)throw new Stop("Vulkan · "+vk.Reason);
        }else dx=new Dx12Diagnostic(luid,Test=="rt");
        report.Field(Label+" · проверка","Подготовлено к сверке");
    }
    public void Tick(double now,Func<bool> allowed,bool local){
        if(!Pending)return;
        if(dx==null&&vk==null){Prepare(now);return;}
        if(!local&&count>0&&now-started>=8){CloseTest();return;}
        if(!allowed())return;
        var v=report.Results;
        string k=Prefix;
        if(vk!=null){
            double old=v.GetValueOrDefault("vkBatches");
            var previous=report.CanSubmitGraphics;
            try{report.CanSubmitGraphics=allowed;vk.Step();}
            finally{report.CanSubmitGraphics=previous;}
            if(v.GetValueOrDefault("vkBatches")==old)return;
        }else{
            long begin=Stopwatch.GetTimestamp();
            var b=dx!.Step(unchecked((uint)v.GetValueOrDefault(k+"Batches")+1),allowed);
            if(b.Checked<=0)return;
            void Add(string name,double value)=>v[k+name]=v.GetValueOrDefault(k+name)+value;
            Add("Batches",1);Add("Checks",b.Checked);Add("Errors",b.Errors);
            Add("Sec",Stopwatch.GetElapsedTime(begin).TotalSeconds);
            if(Test=="rt"){Add("Hits",b.Hits);Add("Misses",b.Misses);}
            if(b.Errors>0){
                v.TryAdd(k+"FirstMismatch",b.FirstMismatch);
                report.AssertCorrect(b.Errors,Label+" · сверка с CPU");
            }
        }
        count++;
        if(local)report.Passes=count;
    }
    void CloseTest(){
        if(count==0)throw new Stop("Нет завершённых сверок · "+Label);
        vk?.Finish();
        var v=report.Results;
        if(Test=="rt"&&(v.GetValueOrDefault("rtHits")==0||v.GetValueOrDefault("rtMisses")==0))
            throw new Stop("Для трассировки нужны попадания и промахи лучей.");
        report.Field(Label+" · проверка",v.GetValueOrDefault(Prefix+"Errors")==0?"Сверка завершена":"Обнаружены расхождения");
        Dispose();
        index++;
    }
    public void Finish(){
        if(!Pending)return;
        if(dx!=null||vk!=null)CloseTest();
        if(Pending)throw new Stop("Не все дополнительные проверки GPU завершены.");
    }
    public void Dispose(){
        vk?.Dispose();vk=null;
        dx?.Dispose();dx=null;
    }
}

public sealed partial class Engine {
    double graphicsSubmitUntil;
    public void LocalAdvanced(Func<Sample> read,GraphicsChecks extra){
        if(report.Plan.LocalGpu is not ("auto" or "vulkan" or "dx12" or "rt")||gpuLimits==null)
            throw new Stop("Неверный профиль проверки графики.");
        report.GraphicsApi=extra.Label;
        Run(read,gpuLimits.Core,_=>"stress",t=>{
            extra.Tick(t,()=>Active<localSubmitUntil&&Active<Deadline,true);
            return null;
        });
        extra.Finish();
    }
}
