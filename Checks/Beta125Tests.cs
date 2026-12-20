using ByteBridge;
static class Beta125Tests {
    public static void Run(){
        var plan=new Plan("gpu",600){Level=1,GpuMode=2,Flow99=true,FlowTenMinutes=true,RenderWidth=1920};
        foreach(uint initial in new uint[]{0x80000000,0x80000001,0x80000002,0x80000003}){
            foreach(bool stop in new[]{false,true}){
                uint state=initial;
                int calls=0;
                var dx=new Report(plan){GraphicsApi="DirectX 11"};
                var gl=new Report(plan){GraphicsApi="OpenGL"};
                var keep=new GpuAwake(flags=>{calls++;uint prior=state;state=flags;return prior;});
                try{
                    using(keep){
                        foreach(var pass in new[]{dx,gl}){
                            keep.Record(pass);
                            if(state!=0x80000003||calls!=1||pass.Results["windowsAwakeRequestAccepted"]!=1)
                                throw new Exception("Lost request between graphics APIs");
                        }
                        if(stop)throw new OperationCanceledException();
                    }
                }catch(OperationCanceledException)when(stop){}
                keep.Dispose();
                if(state!=initial||calls!=2)throw new Exception("Execution state restoration");
            }
        }
        int denied=0;
        var report=new Report(plan);
        using(var rejected=new GpuAwake(_=>{denied++;return 0;}))rejected.Record(report);
        if(denied!=1||report.Results["windowsAwakeRequestAccepted"]!=0)throw new Exception("Rejected request");
        Console.WriteLine("Beta 1.0.25 display + idle sleep across DX/GL, cancellation, restore and rejection passed");
    }
}
