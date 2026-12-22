using System.Runtime.InteropServices;

namespace ByteBridge;

public sealed unsafe partial class Dx12Diagnostic {
    [StructLayout(LayoutKind.Sequential)]
    struct Geometry {
        public uint Type,Flags;
        public ulong Transform;
        public uint IndexFormat,VertexFormat,IndexCount,VertexCount;
        public ulong IndexBuffer,VertexBuffer,Stride;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct BuildInputs {
        public uint Type,Flags,Count,Layout;
        public ulong Descriptions;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct BuildDesc {
        public ulong Destination;
        public BuildInputs Inputs;
        public ulong Source,Scratch;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Prebuild {
        public ulong Result,Scratch,UpdateScratch;
    }

    ulong vertices,instances,blas,tlas,scratch;

    static ulong Address(nint buffer){
        ulong address=((delegate* unmanaged[Stdcall]<nint,ulong>)Method(buffer,11))(buffer);
        if(address==0||address%256!=0)throw new Stop("DXR · нет выровненного адреса видеопамяти.");
        return address;
    }
    internal static ulong AlignBytes(ulong size){
        if(size is 0 or > 16*1024*1024)
            throw new Stop("DXR · драйвер вернул недопустимый размер служебного буфера.");
        return (size+255)&~255UL;
    }
    Prebuild Measure(BuildInputs inputs){
        Prebuild info=default;
        ((delegate* unmanaged[Stdcall]<nint,BuildInputs*,Prebuild*,void>)Method(device,63))
            (device,&inputs,&info);
        info.Result=AlignBytes(info.Result);
        info.Scratch=AlignBytes(info.Scratch);
        return info;
    }
    Geometry Triangle()=>new(){Flags=1,VertexFormat=6,VertexCount=3,VertexBuffer=vertices,Stride=12};
    static BuildInputs Bottom(Geometry* g)=>new(){Type=1,Count=1,Descriptions=(ulong)g};
    BuildInputs Top()=>new(){Count=1,Descriptions=instances};

    // One opaque triangle in z=0. One identity-transformed instance.
    // Allocate and populate CPU-visible inputs only. No queue submission
    // occurs here or in Probe; the first Step owns the admission gate.
    void PrepareRays(){
        nint upload=Resource(512,2,GenericRead);
        vertices=Address(upload);
        instances=vertices+256;
        Geometry g=Triangle();
        var bottom=Measure(Bottom(&g));
        var top=Measure(Top());
        blas=Address(Resource(bottom.Result,1,Acceleration,UnorderedAccess));
        tlas=Address(Resource(top.Result,1,Acceleration,UnorderedAccess));
        scratch=Address(Resource(Math.Max(bottom.Scratch,top.Scratch),1,Uav,UnorderedAccess));
        ulong* range=stackalloc ulong[2]{0,0};
        void* data=null;
        Check(((delegate* unmanaged[Stdcall]<nint,uint,ulong*,void**,int>)Method(upload,8))
            (upload,0,range,&data),"Map DXR upload");
        try{
            if(data==null)throw new Stop("DXR · нет буфера для геометрии.");
            ReadOnlySpan<float> positions=[-1,-1,0, 1,-1,0, -1,1,0];
            positions.CopyTo(new Span<float>(data,9));
            // D3D12_RAYTRACING_INSTANCE_DESC, 64 bytes.
            byte* instance=(byte*)data+256;
            new Span<byte>(instance,64).Clear();
            float* m=(float*)instance;
            m[0]=1;m[5]=1;m[10]=1;
            *(uint*)(instance+48)=0xff00002a; // visibility mask 255, ID 42
            *(ulong*)(instance+56)=blas;
            range[1]=320;
        }finally{
            ((delegate* unmanaged[Stdcall]<nint,uint,ulong*,void>)Method(upload,9))(upload,0,range);
        }
    }

    void Build(BuildInputs inputs,ulong address){
        BuildDesc desc=new(){Destination=address,Inputs=inputs,Scratch=scratch};
        ((delegate* unmanaged[Stdcall]<nint,BuildDesc*,uint,void*,void>)Method(commands,72))
            (commands,&desc,0,null);
        // Includes the shared scratch allocation and all acceleration writes.
        BarrierCommand(new(){Kind=2});
    }
    void RecordRays(uint seed,bool first){
        if(first){
            Geometry g=Triangle();
            Build(Bottom(&g),blas);
            Build(Top(),tlas);
        }
        ((delegate* unmanaged[Stdcall]<nint,nint,void>)Method(commands,29))(commands,root);
        ((delegate* unmanaged[Stdcall]<nint,uint,uint,uint,void>)Method(commands,33))(commands,0,seed,0);
        ((delegate* unmanaged[Stdcall]<nint,uint,ulong,void>)Method(commands,39))(commands,1,tlas);
        ((delegate* unmanaged[Stdcall]<nint,uint,ulong,void>)Method(commands,41))(commands,2,Address(output));
        ((delegate* unmanaged[Stdcall]<nint,uint,uint,uint,void>)Method(commands,14))(commands,Side/8,Side/8,1);
        Transition(Uav,CopySource);
        ((delegate* unmanaged[Stdcall]<nint,nint,ulong,nint,ulong,ulong,void>)Method(commands,15))
            (commands,readback,0,output,0,Bytes);
        Transition(CopySource,Uav);
    }
}
