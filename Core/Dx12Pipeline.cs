using System.Runtime.InteropServices;

namespace ByteBridge;

// Windows x64 ABI, D3D12 vtables and layout from the Microsoft.Direct3D.D3D12
// 1.614.1 public header. Only core Windows runtime entry points are used.
public sealed unsafe partial class Dx12Diagnostic {
    const uint RenderTarget=4,Uav=8,CopyDest=0x400,CopySource=0x800,
        GenericRead=0xac3,Acceleration=0x400000;
    const uint UnorderedAccess=4;
    const int R32UInt=42;

    [StructLayout(LayoutKind.Explicit,Size=32)]
    struct RootParameter {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(8)] public uint Register;
        [FieldOffset(16)] public uint Constants;
    }
    [StructLayout(LayoutKind.Explicit,Size=40)]
    struct RootDesc {
        [FieldOffset(0)] public uint Count;
        [FieldOffset(8)] public RootParameter* Parameters;
    }
    [StructLayout(LayoutKind.Explicit,Size=56)]
    struct ResourceDesc {
        [FieldOffset(0)] public uint Dimension;
        [FieldOffset(16)] public ulong Width;
        [FieldOffset(24)] public uint Height;
        [FieldOffset(28)] public ushort Depth;
        [FieldOffset(30)] public ushort Mips;
        [FieldOffset(32)] public uint Format;
        [FieldOffset(36)] public uint Samples;
        [FieldOffset(44)] public uint Layout;
        [FieldOffset(48)] public uint Flags;
    }
    [StructLayout(LayoutKind.Explicit,Size=32)]
    struct Barrier {
        [FieldOffset(0)] public uint Kind;
        [FieldOffset(8)] public nint Resource;
        [FieldOffset(16)] public uint Subresource;
        [FieldOffset(20)] public uint Before;
        [FieldOffset(24)] public uint After;
    }
    [StructLayout(LayoutKind.Explicit,Size=48)]
    struct TextureLocation {
        [FieldOffset(0)] public nint Resource;
        [FieldOffset(8)] public uint Type;
        [FieldOffset(16)] public ulong Offset;
        [FieldOffset(24)] public uint Format;
        [FieldOffset(28)] public uint Width;
        [FieldOffset(32)] public uint Height;
        [FieldOffset(36)] public uint Depth;
        [FieldOffset(40)] public uint Pitch;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Shader(byte* pointer,nuint size) {
        public byte* Pointer=pointer;
        public nuint Length=size;
    }
    [StructLayout(LayoutKind.Explicit,Size=56)]
    struct ComputePipeline {
        [FieldOffset(0)] public nint Signature;
        [FieldOffset(8)] public Shader Compute;
    }
    [StructLayout(LayoutKind.Explicit,Size=656)]
    struct GraphicsPipeline {
        [FieldOffset(0)] public nint Signature;
        [FieldOffset(8)] public Shader Vertex;
        [FieldOffset(24)] public Shader Pixel;
        // First render target. IndependentBlendEnable, BlendEnable and
        // LogicOpEnable are false. Unused render targets have no bindings.
        [FieldOffset(136)] public uint Src;
        [FieldOffset(140)] public uint Dst;
        [FieldOffset(144)] public uint Blend;
        [FieldOffset(148)] public uint SrcAlpha;
        [FieldOffset(152)] public uint DstAlpha;
        [FieldOffset(156)] public uint BlendAlpha;
        [FieldOffset(160)] public uint Logic;
        [FieldOffset(164)] public byte Mask;
        [FieldOffset(448)] public uint SampleMask;
        [FieldOffset(452)] public uint Fill;
        [FieldOffset(456)] public uint Cull;
        [FieldOffset(476)] public uint DepthClip;
        [FieldOffset(496)] public uint DepthEnabled;
        [FieldOffset(500)] public uint DepthWrite;
        [FieldOffset(504)] public uint DepthFunc;
        [FieldOffset(516)] public fixed uint Stencil[8];
        [FieldOffset(572)] public uint Topology;
        [FieldOffset(576)] public uint Targets;
        [FieldOffset(580)] public uint Format;
        [FieldOffset(612)] public uint DepthFormat;
        [FieldOffset(616)] public uint Samples;
    }

    nint CreateFromDesc(int slot,void* desc,Guid iid,string name){
        nint value=0;
        int hr=((delegate* unmanaged[Stdcall]<nint,void*,Guid*,nint*,int>)Method(device,slot))
            (device,desc,&iid,&value);
        return Keep(hr,value,name);
    }
    nint Signature(bool ring=false){
        RootParameter* p=stackalloc RootParameter[3]{
            new(){Type=1,Constants=1},new(){Type=3},new(){Type=4}
        }; // b0: one uint. Additionally t0: TLAS and u0: raw buffer for DXR.
        RootDesc desc=new(){Count=rays?3u:1u,Parameters=p};
        if(ring){
            desc.Count=2;
            p[0].Constants=4;
            p[1]=new(){Type=2,Register=1};
        }
        nint blob=0,errors=0;
        try{
            int hr=D3D12SerializeRootSignature(&desc,1,&blob,&errors);
            ObjectResult(hr,blob,"SerializeRootSignature");
            void* ptr=((delegate* unmanaged[Stdcall]<nint,void*>)Method(blob,3))(blob);
            nuint length=((delegate* unmanaged[Stdcall]<nint,nuint>)Method(blob,4))(blob);
            Guid iid=new("c54a6b66-72df-4ee8-8be5-a946a1429214");
            nint value=0;
            hr=((delegate* unmanaged[Stdcall]<nint,uint,void*,nuint,Guid*,nint*,int>)Method(device,16))
                (device,0,ptr,length,&iid,&value);
            return Keep(hr,value,"CreateRootSignature");
        }finally{Release(errors);Release(blob);}
    }
    nint Pipeline(){
        Guid iid=new("765a30f3-f624-4c6f-a828-ace948622445");
        if(rays){
            fixed(byte* cs=Dx12Shaders.Rays){
                ComputePipeline desc=new(){Signature=root,Compute=new(cs,(nuint)Dx12Shaders.Rays.Length)};
                return CreateFromDesc(11,&desc,iid,"CreateComputePipelineState (DXR)");
            }
        }
        fixed(byte* vs=Dx12Shaders.Vertex,ps=Dx12Shaders.Pixel){
            GraphicsPipeline desc=new(){
                Signature=root,Vertex=new(vs,(nuint)Dx12Shaders.Vertex.Length),Pixel=new(ps,(nuint)Dx12Shaders.Pixel.Length),
                Src=2,Dst=1,Blend=1,SrcAlpha=2,DstAlpha=1,BlendAlpha=1,Logic=4,Mask=15,
                SampleMask=uint.MaxValue,Fill=3,Cull=1,DepthClip=1,DepthFunc=8,
                Topology=3,Targets=1,Format=R32UInt,Samples=1
            };
            for(int i=0;i<8;i++)desc.Stencil[i]=i%4==3?8u:1u;
            return CreateFromDesc(10,&desc,iid,"CreateGraphicsPipelineState");
        }
    }
    nint Resource(ulong bytes,uint heapType,uint initial,uint flags=0,bool texture=false,uint width=Side,uint height=Side,uint format=R32UInt){
        uint* heap=stackalloc uint[5]{heapType,0,0,1,1};
        ResourceDesc desc=new(){Dimension=texture?3u:1u,Width=texture?width:bytes,Height=texture?height:1u,
            Depth=1,Mips=1,Format=texture?format:0u,Samples=1,Layout=texture?0u:1u,Flags=flags};
        Guid iid=new("696442be-a72e-4059-bc79-5b5c98040fad");
        nint value=0;
        int hr=((delegate* unmanaged[Stdcall]<nint,uint*,uint,ResourceDesc*,uint,void*,Guid*,nint*,int>)Method(device,27))
            (device,heap,0,&desc,initial,null,&iid,&value);
        return Keep(hr,value,"CreateCommittedResource");
    }
    void CreateObjects(){
        uint* queueDesc=stackalloc uint[4]{0,0,0,0};
        queue=CreateFromDesc(8,queueDesc,new("0ec870a6-5d7e-4c22-8cfc-5baae07616ed"),"CreateCommandQueue");
        Guid iid=new("6102dee4-af59-4b09-b999-b44d73f09b24");
        nint value=0;
        int hr=((delegate* unmanaged[Stdcall]<nint,uint,Guid*,nint*,int>)Method(device,9))(device,0,&iid,&value);
        allocator=Keep(hr,value,"CreateCommandAllocator");
        iid=new("0a753dcf-c4d8-4b91-adf6-be5a60d95a76");
        value=0;
        hr=((delegate* unmanaged[Stdcall]<nint,ulong,uint,Guid*,nint*,int>)Method(device,36))(device,0,0,&iid,&value);
        fence=Keep(hr,value,"CreateFence");
        root=Signature();
        pipeline=Pipeline();
        iid=new("5b160d0f-ac1b-4185-8ba8-b3ae42a5a455");
        value=0;
        hr=((delegate* unmanaged[Stdcall]<nint,uint,uint,nint,nint,Guid*,nint*,int>)Method(device,12))
            (device,0,0,allocator,pipeline,&iid,&value);
        commands=Keep(hr,value,"CreateCommandList");
        readback=Resource(Bytes,3,CopyDest);
        if(rays){
            value=0;
            hr=Query(commands,new("8754318e-d3a9-4541-98cf-645b50dc4874"),&value);
            commands=Keep(hr,value,"ID3D12GraphicsCommandList4");
            output=Resource(Bytes,1,Uav,UnorderedAccess);
            PrepareRays();
        }else{
            output=Resource(Bytes,1,RenderTarget,1,true);
            uint* heapDesc=stackalloc uint[4]{2,1,0,0};
            nint heap=CreateFromDesc(14,heapDesc,new("8efb471d-616c-4f49-90f7-127bb763fa51"),"CreateDescriptorHeap");
            ulong handle=0;
            ((delegate* unmanaged[Stdcall]<nint,ulong*,ulong*>)Method(heap,9))(heap,&handle);
            if(handle==0)throw new Stop("DirectX 12 · дескриптор буфера отрисовки недоступен.");
            targetHandle=handle;
            ((delegate* unmanaged[Stdcall]<nint,nint,void*,ulong,void>)Method(device,20))(device,output,null,handle);
        }
    }

    ulong targetHandle;
    void BarrierCommand(Barrier b)=>
        ((delegate* unmanaged[Stdcall]<nint,uint,Barrier*,void>)Method(commands,26))(commands,1,&b);
    void Transition(uint from,uint to)=>BarrierCommand(new(){
        Resource=output,Subresource=uint.MaxValue,Before=from,After=to
    });
    void RecordFrame(uint seed){
        ((delegate* unmanaged[Stdcall]<nint,nint,void>)Method(commands,30))(commands,root);
        ((delegate* unmanaged[Stdcall]<nint,uint,void>)Method(commands,20))(commands,4); // TRIANGLELIST
        float* viewport=stackalloc float[6]{0,0,Side,Side,0,1};
        ((delegate* unmanaged[Stdcall]<nint,uint,float*,void>)Method(commands,21))(commands,1,viewport);
        ulong handle=targetHandle;
        ((delegate* unmanaged[Stdcall]<nint,uint,ulong*,int,void*,void>)Method(commands,46))(commands,1,&handle,0,null);
        // Two draws. The second overwrites only the central square, so the
        // readback checks both scissor edges and both frame constants.
        Draw(seed,0,Side);
        Draw(~seed,Side/4,3*Side/4);
        Transition(RenderTarget,CopySource);
        TextureLocation source=new(){Resource=output};
        TextureLocation dest=new(){
            Resource=readback,Type=1,Format=R32UInt,Width=Side,Height=Side,Depth=1,Pitch=Side*4
        };
        ((delegate* unmanaged[Stdcall]<nint,TextureLocation*,uint,uint,uint,TextureLocation*,void*,void>)Method(commands,16))
            (commands,&dest,0,0,0,&source,null);
        Transition(CopySource,RenderTarget);
    }
    void Draw(uint seed,int low,int high){
        int* rect=stackalloc int[4]{low,low,high,high};
        ((delegate* unmanaged[Stdcall]<nint,uint,int*,void>)Method(commands,22))(commands,1,rect);
        ((delegate* unmanaged[Stdcall]<nint,uint,uint,uint,void>)Method(commands,34))(commands,0,seed,0);
        ((delegate* unmanaged[Stdcall]<nint,uint,uint,uint,uint,void>)Method(commands,12))(commands,3,1,0,0);
    }
}
