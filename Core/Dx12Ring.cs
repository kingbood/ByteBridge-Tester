namespace ByteBridge;

// Standalone DirectX 12. The same DIRECT list renders the integer reference
// and the Flow mesh. Two independent copies share one aligned readback buffer.
// Two allocators bound the queue to two lists. Poll the fence between sensor reads.
public sealed unsafe partial class Dx12Diagnostic {
    nint ringRoot,ringPipeline,ringColor,ringReadback;
    ulong ringTarget,ringDepth,fibers;
    uint width,height,pitch,verticesPerDraw;
    ulong slice,retired;
    nint secondAllocator;

    ulong RingView(bool depth){
        uint* desc=stackalloc uint[4]{depth?3u:2u,1,0,0};
        nint heap=CreateFromDesc(14,desc,new("8efb471d-616c-4f49-90f7-127bb763fa51"),"Flow descriptor heap");
        ulong handle=0;
        ((delegate* unmanaged[Stdcall]<nint,ulong*,ulong*>)Method(heap,9))(heap,&handle);
        if(handle==0)throw new Stop("DirectX 12 · нет дескриптора Flow.");
        nint surface=depth?Resource(0,1,16,2,true,width,height,40):ringColor;
        ((delegate* unmanaged[Stdcall]<nint,nint,void*,ulong,void>)Method(device,depth?21:20))(device,surface,null,handle);
        return handle;
    }

    public void PrepareRing(int w,int h,uint vertices,byte[] vs,byte[] ps,float[] seeds){
        if(closed||rays||recorded||ringRoot!=0||!Plan.RenderWidths.Contains(w)||h!=w/16*9||
            vertices==0||seeds.Length!=730*4)throw new InvalidOperationException();
        width=(uint)w;height=(uint)h;verticesPerDraw=vertices;
        pitch=(width*4+255)&~255u;
        slice=((ulong)pitch*height+511)&~511UL;
        Guid iid=new("6102dee4-af59-4b09-b999-b44d73f09b24");
        nint value=0;
        int hr=((delegate* unmanaged[Stdcall]<nint,uint,Guid*,nint*,int>)Method(device,9))(device,0,&iid,&value);
        secondAllocator=Keep(hr,value,"Flow allocator");
        ringRoot=Signature(true);
        fixed(byte* v=vs,p=ps){
            GraphicsPipeline desc=new(){
                Signature=ringRoot,Vertex=new(v,(nuint)vs.Length),Pixel=new(p,(nuint)ps.Length),
                Src=2,Dst=1,Blend=1,SrcAlpha=2,DstAlpha=1,BlendAlpha=1,Logic=4,Mask=15,
                SampleMask=uint.MaxValue,Fill=3,Cull=1,DepthClip=1,DepthEnabled=1,DepthWrite=1,
                DepthFunc=2,DepthFormat=40,Topology=3,Targets=1,Format=30,Samples=1
            };
            for(int i=0;i<8;i++)desc.Stencil[i]=i%4==3?8u:1u;
            ringPipeline=CreateFromDesc(10,&desc,new("765a30f3-f624-4c6f-a828-ace948622445"),"Flow pipeline");
        }
        ringColor=Resource(0,1,RenderTarget,1,true,width,height,30);
        ringReadback=Resource(2*slice,3,CopyDest);
        ringTarget=RingView(false);ringDepth=RingView(true);
        nint upload=Resource(AlignBytes((ulong)seeds.Length*4),2,GenericRead);
        fibers=Address(upload);
        ulong* range=stackalloc ulong[2]{0,0};
        void* data=null;
        Check(((delegate* unmanaged[Stdcall]<nint,uint,ulong*,void**,int>)Method(upload,8))(upload,0,range,&data),"Map Flow");
        try{
            if(data==null)throw new Stop("DirectX 12 · нет буфера нитей.");
            seeds.CopyTo(new Span<float>(data,seeds.Length));
            range[1]=(ulong)seeds.Length*4;
        }finally{((delegate* unmanaged[Stdcall]<nint,uint,ulong*,void>)Method(upload,9))(upload,0,range);}
    }

    public bool SubmitRing(uint id,uint pose,int work,bool pair,int draws,Func<bool> allowed){
        if(closed||submitted-retired>=2||ringPipeline==0||work is <96 or >576||draws is <1 or >8)throw new InvalidOperationException();
        if(recorded){
            nint slot=(submitted&1)==0?allocator:secondAllocator;
            Check(((delegate* unmanaged[Stdcall]<nint,int>)Method(slot,8))(slot),"Reset allocator");
            Check(((delegate* unmanaged[Stdcall]<nint,nint,nint,int>)Method(commands,10))(commands,slot,pipeline),"Reset list");
        }
        if(pair)RecordFrame(id);
        ((delegate* unmanaged[Stdcall]<nint,nint,void>)Method(commands,25))(commands,ringPipeline);
        ((delegate* unmanaged[Stdcall]<nint,nint,void>)Method(commands,30))(commands,ringRoot);
        ((delegate* unmanaged[Stdcall]<nint,uint,void>)Method(commands,20))(commands,5);
        float* viewport=stackalloc float[6]{0,0,width,height,0,1};
        int* rect=stackalloc int[4]{0,0,(int)width,(int)height};
        ((delegate* unmanaged[Stdcall]<nint,uint,float*,void>)Method(commands,21))(commands,1,viewport);
        ((delegate* unmanaged[Stdcall]<nint,uint,int*,void>)Method(commands,22))(commands,1,rect);
        ulong color=ringTarget,depth=ringDepth;
        ((delegate* unmanaged[Stdcall]<nint,uint,ulong*,int,ulong*,void>)Method(commands,46))(commands,1,&color,0,&depth);
        uint* constants=stackalloc uint[4]{id,(uint)work,pose&0x7fffffffu,pose};
        ((delegate* unmanaged[Stdcall]<nint,uint,ulong,void>)Method(commands,38))(commands,1,fibers);
        for(int i=0;i<(pair?2:draws);i++){
            if(!pair)constants[0]=id+(uint)i;
            ((delegate* unmanaged[Stdcall]<nint,uint,uint,uint*,uint,void>)Method(commands,36))(commands,0,4,constants,0);
            ((delegate* unmanaged[Stdcall]<nint,ulong,uint,float,byte,uint,void*,void>)Method(commands,47))(commands,depth,1,1,0,0,null);
            ((delegate* unmanaged[Stdcall]<nint,uint,uint,uint,uint,void>)Method(commands,12))(commands,verticesPerDraw,1,0,0);
            if(!pair)continue;
            BarrierCommand(new(){Resource=ringColor,Subresource=uint.MaxValue,Before=RenderTarget,After=CopySource});
            TextureLocation src=new(){Resource=ringColor};
            TextureLocation dst=new(){Resource=ringReadback,Type=1,Offset=(ulong)i*slice,Format=30,Width=width,Height=height,Depth=1,Pitch=pitch};
            ((delegate* unmanaged[Stdcall]<nint,TextureLocation*,uint,uint,uint,TextureLocation*,void*,void>)Method(commands,16))
                (commands,&dst,0,0,0,&src,null);
            BarrierCommand(new(){Resource=ringColor,Subresource=uint.MaxValue,Before=CopySource,After=RenderTarget});
        }
        Check(((delegate* unmanaged[Stdcall]<nint,int>)Method(commands,9))(commands),"Close Flow");
        recorded=true;
        if(!allowed())return false;
        Submit(false);
        return true;
    }

    public bool RetireRing(){
        if(closed||!inFlight)throw new InvalidOperationException();
        ulong done=Completed();
        if(done<=retired)return false;
        if(done==ulong.MaxValue)throw new Stop("DirectX 12 · потеря устройства.");
        inFlight=++retired<submitted;
        return true;
    }

    // The pair fence has retired. Only draw-only lists may run until the
    // verifier returns. Keep these two resources alive independently if
    // cancellation or a driver timeout disposes the queue in the meantime.
    public Dx12Batch CopyRing(uint id,uint[] left,uint[] right){
        lock(gate){
            if(closed||ringReadback==0||left.Length!=width*height||right.Length!=left.Length)throw new InvalidOperationException();
            ((delegate* unmanaged[Stdcall]<nint,uint>)Method(readback,1))(readback);
            ((delegate* unmanaged[Stdcall]<nint,uint>)Method(ringReadback,1))(ringReadback);
        }
        try{return CopyCompletedPair(id,left,right);}
        finally{Release(ringReadback);Release(readback);}
    }

    Dx12Batch CopyCompletedPair(uint id,uint[] left,uint[] right){
        var reference=ReadResults(id);
        ulong* range=stackalloc ulong[2]{0,2*slice};
        void* data=null;
        Check(((delegate* unmanaged[Stdcall]<nint,uint,ulong*,void**,int>)Method(ringReadback,8))(ringReadback,0,range,&data),"Map Flow pair");
        try{
            if(data==null)throw new Stop("DirectX 12 · нет пары кадров.");
            for(uint y=0;y<height;y++){
                byte* row=(byte*)data+y*pitch;
                new ReadOnlySpan<uint>(row,(int)width).CopyTo(left.AsSpan((int)(y*width)));
                new ReadOnlySpan<uint>(row+slice,(int)width).CopyTo(right.AsSpan((int)(y*width)));
            }
        }finally{
            range[1]=0;
            ((delegate* unmanaged[Stdcall]<nint,uint,ulong*,void>)Method(ringReadback,9))(ringReadback,0,range);
        }
        return reference;
    }
}
