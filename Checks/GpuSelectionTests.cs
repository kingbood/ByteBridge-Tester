using ByteBridge;

static class GpuSelectionTests {
    public static void Run(){
        int checks=0;
        void Require(bool ok,string field){
            if(!ok)throw new InvalidOperationException("GPU selection: "+field);
            checks++;
        }
        void Refuse(Action action,string field){
            try{action();}catch(Stop){checks++;return;}
            throw new InvalidOperationException("Unsafe GPU selection: "+field);
        }
        var a=new PhysicalGpu(51,"Equal board",0x10de,0x24b0,0x81231043,8192,4096,1,0,0);
        var b=a with{Luid=52,Bus=2};
        var i=new PhysicalGpu(53,"Integrated",0x8086,0x1234,0x11111111,128,4096,0,2,0);
        var first=new Card(101,a.Name,a.Vendor,8192L<<20,a.Bus,"1.0",a.Luid){Uuid="u1"};
        var second=first with{Id=102,Bus=b.Bus,Luid=b.Luid,Uuid="u2"};
        var igpu=new Card(103,i.Name,i.Vendor,4096L<<20,null,"2.0",i.Luid,true);
        var all=GpuSelection.Bind([a,b,i,a with{Flags=2,Luid=66},a with{Flags=1,Luid=67},i],[igpu,first,second,first]);
        Require(all.Length==3&&all.Select(x=>x.Key).Distinct().Count()==3,"duplicate and software exclusion");
        Require(GpuSelection.Bind([a with{AdapterType=0x80},a with{AdapterType=4}],[]).Length==0,"paravirtual and software");
        Require(GpuSelection.Bind([i with{AdapterType=0x20}],[]).Single().Integrated,"integrated DXGI without CL");
        Require(GpuSelection.Bind([a with{AdapterType=0x400}],[first]).Single().Adapter.Detachable,"detachable adapter");
        Require(all.Single(x=>x.Integrated).Adapter.Luid==i.Luid,"hybrid identification");
        var key=all.Single(x=>x.Adapter==a).Key!;
        Require(key.Length==64&&!key.Contains(first.Name),"opaque key");
        var moved=a with{Luid=801,Bus=7,Name="Renamed"};
        var replaced=first with{Id=200,Luid=moved.Luid,Bus=moved.Bus,Name=moved.Name,Driver="2.0"};
        var after=GpuSelection.Bind([i,b,moved],[second,igpu,replaced]);
        Require(GpuSelection.Select(after,key).Resolve("compute").Id==200,"revalidate after reorder and changed LUID");
        Require(GpuSelection.Select(after,key).Resolve("gl").Luid==801,"new runtime LUID");
        Refuse(()=>GpuSelection.Select(GpuSelection.Bind([b],[second]),key),"disconnected eGPU");
        Refuse(()=>GpuSelection.Select(GpuSelection.Bind([a],[first with{Uuid="different"}]),key),"changed UUID");
        Refuse(()=>GpuSelection.Select([all[0],all[0]],all[0].Key!),"ambiguous persisted key");
        Refuse(()=>GpuSelection.Requested(key,new string('d',64)),"pin mismatch");
        Refuse(()=>GpuSelection.Requested(null,"0"),"invalid child target");
        Require(GpuSelection.Requested(null,key)==key&&GpuSelection.Requested(key,null)==key,"single source of selection");
        var old=first with{Luid=null,Uuid=null};
        var oldBinding=GpuSelection.Bind([a,b],[old]).Single(x=>x.Adapter==a);
        Require(oldBinding.Compute==old,"legacy bus with a unique adapter");
        Require(GpuSelection.Bind([a with{Luid=72}], [old]).Single().Key==oldBinding.Key,"BDF stable on reboot");
        Require(GpuSelection.Bind([a,b with{Bus=a.Bus,Slot=1}],[old]).All(x=>x.Compute==null),"same bus is ambiguous");
        var pci=old with{Address=new GraphicsAddress(0,1,0,0)};
        Require(GpuSelection.Bind([a,b with{Bus=a.Bus,Slot=1}],[pci]).Single(x=>x.Compute!=null).Adapter==a,"full BDF");
        Require(GpuSelection.Bind([a],[first with{Bus=2}]).Single().Compute==null,"PCI versus LUID conflict");
        var unknown=first with{Luid=null,Bus=null,Uuid=null};
        Require(GpuSelection.Bind([a],[unknown]).Single().Compute==null,"no name matching");
        Require(GpuSelection.Bind([a with{Interop=[unknown.Id]}],[unknown]).Single().Compute==unknown,"DXGI sharing");
        Require(GpuSelection.Bind([a with{PhysicalCount=2}],[first]).Single().Key==null,"linked physical adapters");
        Require(GpuSelection.Bind([i],[igpu,igpu with{Id=205}]).Single().Compute==null,"ambiguous OpenCL ICDs");
        var dx=GpuSelection.Bind([a],[]).Single();
        foreach(var engine in new[]{"dx","dx12","rt","vulkan","auto"})Require(dx.Resolve(engine).Luid==51,"DXGI-only "+engine);
        foreach(var engine in new string?[]{null,"gl","compute","vram"})Refuse(()=>dx.Resolve(engine),"engine requires CL");
        Refuse(()=>GpuSelection.Confirm(51,52,"D3D"),"wrong runtime adapter");
        Refuse(()=>GpuSelection.Confirm(0,0,"Vulkan"),"unconfirmed LUID");
        Refuse(()=>GpuSelection.ConfirmQueue(101,102),"wrong OpenCL command queue");
        Refuse(()=>GpuSelection.ConfirmQueue(0,0),"no OpenCL device");
        Require(!GpuSelection.SensorMatch(a,[a,b],a.Pci),"identical sensors require BDF");
        Require(GpuSelection.SensorMatch(a,[a,b],a.Pci,1,0),"bound to the correct board");
        Require(!GpuSelection.SensorMatch(a,[a,b],a.Pci,2,0),"other board is never a fallback");
        Require(!GpuSelection.SensorMatch(a,[a],null),"missing identity");
        Require(!GpuSelection.SensorMatch(a,[a],i.Pci,1,0),"wrong vendor/device sensor");
        Require(GpuSelection.SensorMatch(i,[a,i],i.Pci),"hybrid unique PCI");
        Require(OpenCl.MemoryProgress(39,1,false,0)==(16,0),"only finished writes count");
        Require(OpenCl.MemoryProgress(39,0,true,0)==(39,0),"short final write");
        Require(OpenCl.MemoryProgress(39,2,true,0)==(39,32),"partial comparison");
        Require(OpenCl.MemoryProgress(39,0,false,1)==(39,39),"complete comparison");
        Require(OpenCl.MemoryProgress(39,1,true,13)==(39,39),"patterns never multiply coverage");
        Console.WriteLine($"{checks} GPU selection and sensor checks passed (no driver or workload)");
    }
}
