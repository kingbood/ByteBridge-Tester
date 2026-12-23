using System.Diagnostics;
using static ByteBridge.VulkanNative;
using Barrier=ByteBridge.VulkanNative.Barrier;

namespace ByteBridge;

// A Vulkan compute diagnostic, not a graphics FPS score. No rendering, window,
// device group, swap chain or third-party compiler is required.
public sealed unsafe class VulkanStress:IDisposable {
    internal const uint Api11=(1u<<22)|(1u<<12);
    const int Timeout=2,DeviceLost=-4;
    const uint StorageBuffer=7,Compute=0x20;
    const int Bytes=VulkanKernel.Bytes;
    readonly Report? report;
    nint instance,physical,device,queue,buffer,memory,mapped,descriptorLayout,descriptorPool,
        set,layout,module,pipeline,commandPool,command,fence;
    uint family,api;
    uint[] reference=[],readback=[];
    bool pending,disposed;
    long completed;
    double seconds;
    public bool Available=>!disposed&&physical!=0;
    public string Reason {get;private set;}="";

    public static bool Probe(uint vendor,long? luid,out string reason){
        using var probe=new VulkanStress(vendor,luid,null);
        reason=probe.Reason;
        return probe.Available;
    }
    public VulkanStress(Report report,uint vendor,long? luid):this(vendor,luid,report){}
    VulkanStress(uint vendor,long? luid,Report? report){
        this.report=report;
        try{
            Select(vendor,luid);
            if(report!=null){
                Prepare(vendor,luid);
                reference=VulkanKernel.Reference();
                readback=new uint[VulkanKernel.Checks+1];
                var v=report.Results;
                v["vkApiMajor"]=(api>>22)&127;
                v["vkApiMinor"]=(api>>12)&1023;
                foreach(string key in new[]{"vkBatches","vkChecks","vkErrors","vkSec"})v.TryAdd(key,0);
                seconds=v["vkSec"];
            }
        }catch(DllNotFoundException){
            Reason="Не найден системный загрузчик Vulkan. Проверьте драйвер видеокарты.";
        }catch(BadImageFormatException){
            Reason="Загрузчик Vulkan несовместим с этой версией Windows.";
        }catch(EntryPointNotFoundException){
            Reason="Загрузчик Vulkan устарел. Для проверки нужен Vulkan 1.1 или новее.";
        }catch(Stop e)when(!e.Protection||report==null){
            Reason=e.Message;
        }catch{
            Dispose();
            throw;
        }
        if(Reason.Length>0)Dispose();
    }

    static void Check(int result,string operation){
        if(result==0)return;
        if(result==DeviceLost)throw new Stop("Vulkan потерял связь с видеокартой. "+operation,protection:true);
        if(result==-9)throw new Stop("Для выбранной видеокарты нужен совместимый драйвер Vulkan 1.1 или новее.");
        throw new Stop($"Vulkan · {operation}. Код драйвера {result}.");
    }

    internal readonly record struct Adapter(nint Handle,uint Vendor,uint Kind,uint Api,long Luid,bool Valid);
    internal static Adapter Match(IEnumerable<Adapter> adapters,uint vendor,long luid){
        var matches=adapters.Where(a=>a.Handle!=0&&a.Valid&&luid!=0&&a.Luid==luid&&
            vendor!=0&&vendor==a.Vendor&&a.Kind is 1 or 2).ToArray();
        if(matches.Length!=1)
            throw new Stop("Не удалось однозначно связать устройство Vulkan с выбранной видеокартой Windows.");
        var card=matches[0];
        if(card.Api<Api11||card.Api>>29!=0)throw new Stop("Видеокарта не поддерживает Vulkan 1.1 с этим драйвером.");
        return card;
    }
    void Select(uint vendor,long? luid){
        if(vendor==0||luid is null or 0)throw new Stop("Нет идентификатора адаптера Windows для проверки Vulkan.");
        if(!OperatingSystem.IsWindows()||!Environment.Is64BitProcess)throw new Stop("Эта проверка Vulkan требует 64-разрядную Windows.");
        Check(vkEnumerateInstanceVersion(out uint version),"версия загрузчика");
        if(version<Api11)throw new Stop("Установлен старый загрузчик Vulkan. Нужна версия 1.1 или новее.");
        AppInfo app=new(){Api=Api11};
        Check(vkCreateInstance(new InstanceInfo{Type=1,App=&app},0,out var handle),"создание контекста");
        instance=handle;
        uint count=0;
        Check(vkEnumeratePhysicalDevices(instance,ref count,null),"поиск устройств");
        if(count is 0 or >256)throw new Stop("Драйвер Vulkan не вернул пригодный список видеокарт.");
        nint* handles=stackalloc nint[(int)count];
        Check(vkEnumeratePhysicalDevices(instance,ref count,handles),"перечисление устройств");
        var adapters=new List<Adapter>();
        for(int i=0;i<count;i++){
            Identity identity=new(){Type=1000071004};
            Properties props=new(){Type=1000059001,Next=&identity};
            vkGetPhysicalDeviceProperties2(handles[i],&props);
            adapters.Add(new(handles[i],props.Vendor,props.Kind,props.Api,identity.Luid,identity.Valid==1));
        }
        var card=Match(adapters,vendor,luid.Value);
        physical=card.Handle;
        api=card.Api;
        count=0;
        vkGetPhysicalDeviceQueueFamilyProperties(physical,ref count,null);
        if(count is 0 or >256)throw new Stop("Нет доступных очередей Vulkan.");
        QueueFamily* families=stackalloc QueueFamily[(int)count];
        vkGetPhysicalDeviceQueueFamilyProperties(physical,ref count,families);
        for(uint i=0;i<count;i++){
            if(families[i].Count>0&&(families[i].Flags&2)!=0){
                family=i;
                return;
            }
        }
        throw new Stop("На этой видеокарте недоступна вычислительная очередь Vulkan.");
    }

    // Always use host-coherent memory. Prefer host caching for fast readback.
    internal static uint MemoryIndex(ReadOnlySpan<uint> types,uint bits){
        uint choice=uint.MaxValue;
        for(int i=0;i<types.Length&&i<32;i++){
            uint flags=types[i];
            if((bits&(1u<<i))==0||(flags&6)!=6||(flags&0x30)!=0)continue;
            if((flags&8)!=0)return (uint)i;
            if(choice==uint.MaxValue)choice=(uint)i;
        }
        if(choice==uint.MaxValue)throw new Stop("Vulkan не может выделить общий буфер для сверки с процессором.");
        return choice;
    }
    void Prepare(uint vendor,long? luid){
        float priority=.5f;
        QueueInfo request=new(){Type=2,Family=family,Count=1,Priorities=&priority};
        Check(vkCreateDevice(physical,new DeviceInfo{Type=3,QueueCount=1,Queues=&request},0,out var h),"открытие устройства");
        device=h;
        vkGetDeviceQueue(device,family,0,out queue);
        if(queue==0)throw new Stop("Не удалось получить очередь Vulkan.");
        // The logical device was created from this exact physical handle.
        // Confirm driver identity again before allocating or enqueuing work.
        Identity identity=new(){Type=1000071004};
        Properties props=new(){Type=1000059001,Next=&identity};
        vkGetPhysicalDeviceProperties2(physical,&props);
        GpuSelection.Confirm(luid,identity.Valid==1&&props.Vendor==vendor?identity.Luid:null,"Vulkan");
        Check(vkCreateBuffer(device,new BufferInfo{Type=12,Size=Bytes,Usage=0x20},0,out h),"создание буфера");
        buffer=h;
        vkGetBufferMemoryRequirements(device,buffer,out var req);
        vkGetPhysicalDeviceMemoryProperties(physical,out var properties);
        if(properties.Count is 0 or >32||req.Size<Bytes||req.Size>16*1024*1024)
            throw new Stop("Неподходящие требования драйвера к памяти Vulkan.");
        Span<uint> flags=stackalloc uint[(int)properties.Count];
        for(int i=0;i<flags.Length;i++)flags[i]=properties.Types[2*i];
        AllocationInfo allocation=new(){Type=5,Size=req.Size,Index=MemoryIndex(flags,req.TypeBits)};
        Check(vkAllocateMemory(device,allocation,0,out h),"выделение памяти");
        memory=h;
        Check(vkBindBufferMemory(device,buffer,memory,0),"привязка буфера");
        Check(vkMapMemory(device,memory,0,Bytes,0,out h),"доступ к буферу");
        mapped=h;
        PreparePipeline();
        Record();
    }

    void PreparePipeline(){
        Binding binding=new(){Kind=StorageBuffer,Count=1,Stages=Compute};
        SetLayoutInfo descriptor=new(){Type=32,Count=1,Bindings=&binding};
        Check(vkCreateDescriptorSetLayout(device,descriptor,0,out var h),"разметка буфера");
        descriptorLayout=h;
        PoolSize poolSize=new(){Kind=StorageBuffer,Count=1};
        PoolInfo pool=new(){Type=33,MaxSets=1,Count=1,Sizes=&poolSize};
        Check(vkCreateDescriptorPool(device,pool,0,out h),"пул дескрипторов");
        descriptorPool=h;
        nint bindingLayout=descriptorLayout;
        SetInfo sets=new(){Type=34,Pool=descriptorPool,Count=1,Layouts=&bindingLayout};
        Check(vkAllocateDescriptorSets(device,sets,out set),"описание буфера");
        BufferRange range=new(){Buffer=buffer,Range=Bytes};
        WriteInfo write=new(){Type=35,Set=set,Count=1,Kind=StorageBuffer,Buffers=&range};
        vkUpdateDescriptorSets(device,1,write,0,0);
        LayoutInfo pipelineLayout=new(){Type=30,Count=1,Layouts=&bindingLayout};
        Check(vkCreatePipelineLayout(device,pipelineLayout,0,out h),"разметка вычислений");
        layout=h;
        var words=VulkanKernel.Module();
        fixed(uint* code=words){
            ShaderInfo shader=new(){Type=16,Size=(nuint)(4*words.Length),Code=code};
            Check(vkCreateShaderModule(device,shader,0,out h),"создание вычислительного шейдера");
            module=h;
        }
        fixed(byte* name="main\0"u8){
            StageInfo stage=new(){Type=18,Stage=Compute,Module=module,Name=name};
            PipelineInfo pipelineInfo=new(){Type=29,Stage=stage,Layout=layout,Index=-1};
            Check(vkCreateComputePipelines(device,0,1,pipelineInfo,0,out h),"компиляция шейдера");
            pipeline=h;
        }
    }

    void Record(){
        Check(vkCreateCommandPool(device,new CommandPoolInfo{Type=39,Family=family},0,out var h),"пул команд");
        commandPool=h;
        Check(vkAllocateCommandBuffers(device,new CommandInfo{Type=40,Pool=commandPool,Count=1},out command),"буфер команд");
        Check(vkBeginCommandBuffer(command,new BeginInfo{Type=42}),"начало записи команд");
        // Host seed -> shader read, shader writes -> host read. Each command
        // buffer is resubmitted only after its previous fence has signaled.
        const uint host=0x4000,shader=0x0800;
        vkCmdPipelineBarrier(command,host,shader,0,1,new Barrier{Type=46,Source=0x4000,Destination=0x20},0,0,0,0);
        vkCmdBindPipeline(command,1,pipeline);
        vkCmdBindDescriptorSets(command,1,layout,0,1,set,0,0);
        vkCmdDispatch(command,VulkanKernel.Lanes/VulkanKernel.Width,1,1);
        vkCmdPipelineBarrier(command,shader,host,0,1,new Barrier{Type=46,Source=0x40,Destination=0x2000},0,0,0,0);
        Check(vkEndCommandBuffer(command),"завершение записи команд");
        Check(vkCreateFence(device,new FenceInfo{Type=8},0,out h),"синхронизация");
        fence=h;
    }

    public double? Step(){
        if(!Available||report==null)throw new Stop(Reason.Length>0?Reason:"Проверка Vulkan уже закрыта.");
        if(pending)throw new Stop("Предыдущая команда Vulkan не завершилась.",protection:true);
        long started=Stopwatch.GetTimestamp();
        var values=report.Results;
        uint seed=VulkanKernel.Seed((long)values["vkBatches"]);
        *(uint*)mapped=seed;
        Check(vkResetFences(device,1,fence),"сброс синхронизации");
        nint cmd=command;
        SubmitInfo submit=new(){Type=4,CommandCount=1,Commands=&cmd};
        if(report.CanSubmitGraphics?.Invoke()==false)return null;
        Check(vkQueueSubmit(queue,1,submit,fence),"отправка команд");
        pending=true;
        int result=vkWaitForFences(device,1,fence,1,1_000_000_000);
        if(result is 0 or DeviceLost)pending=false;
        if(result==Timeout)throw new Stop("За секунду видеокарта не завершила вычисления Vulkan.",protection:true);
        Check(result,"завершение команд");
        // A bulk read avoids interleaved uncached reads from a mapped BAR.
        new ReadOnlySpan<uint>((void*)mapped,readback.Length).CopyTo(readback);
        int errors=VulkanKernel.Verify(readback,reference,seed);
        double elapsed=Stopwatch.GetElapsedTime(started).TotalSeconds;
        completed++;
        seconds+=elapsed;
        values["vkBatches"]++;
        values["vkChecks"]+=VulkanKernel.Checks;
        values["vkErrors"]+=errors;
        values["vkSec"]=Math.Round(seconds,6);
        if(errors!=0)report.AssertCorrect(errors,"Vulkan · сверка целых чисел и FP32. ");
        // Throughput includes the submission, wait and CPU comparison.
        return elapsed>0?VulkanKernel.Checks*4d/1048576/elapsed:null;
    }

    public void Finish(){
        if(!Available||report==null)throw new Stop(Reason.Length>0?Reason:"Проверка Vulkan уже закрыта.");
        if(completed==0||pending)throw new Stop("Нет завершённой сверки данных Vulkan.");
    }

    public void Dispose(){
        if(disposed)return;
        disposed=true;
        if(!pending){
            Release();
            return;
        }
        // Never block the engine in vkDeviceWaitIdle, and never free resources
        // that are still in flight. If a failed driver does not drain even on
        // this last attempt, let Windows reclaim them when the worker exits.
        ThreadPool.QueueUserWorkItem(_=>{
            int status=vkWaitForFences(device,1,fence,1,2_000_000_000);
            if(status is 0 or DeviceLost)Release();
        });
    }
    void Release(){
        if(fence!=0)vkDestroyFence(device,fence,0);
        if(commandPool!=0)vkDestroyCommandPool(device,commandPool,0);
        if(pipeline!=0)vkDestroyPipeline(device,pipeline,0);
        if(module!=0)vkDestroyShaderModule(device,module,0);
        if(layout!=0)vkDestroyPipelineLayout(device,layout,0);
        if(descriptorPool!=0)vkDestroyDescriptorPool(device,descriptorPool,0);
        if(descriptorLayout!=0)vkDestroyDescriptorSetLayout(device,descriptorLayout,0);
        if(mapped!=0)vkUnmapMemory(device,memory);
        if(buffer!=0)vkDestroyBuffer(device,buffer,0);
        if(memory!=0)vkFreeMemory(device,memory,0);
        if(device!=0)vkDestroyDevice(device,0);
        if(instance!=0)vkDestroyInstance(instance,0);
    }
}
