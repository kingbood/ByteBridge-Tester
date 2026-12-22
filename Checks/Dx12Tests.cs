using ByteBridge;
using System.Buffers.Binary;

internal static class Dx12Tests {
    public static void Run(){
        int checks=0;
        void Require(bool good,string message){
            if(!good)throw new InvalidOperationException("DX12/DXR: "+message);
            ++checks;
        }
        if(Environment.Is64BitProcess)Require(Dx12Diagnostic.LayoutValid(),"x64 structures");
        Require(!Dx12Diagnostic.Probe(0).DirectX12,"never select default adapter");
        foreach(uint vendor in new[]{0x10deu,0x1002u,0x8086u}){
            const long id=unchecked((long)0x8000000000001234UL);
            Require(Dx12Diagnostic.Matches(id,id,vendor,0),"exact signed LUID");
            Require(!Dx12Diagnostic.Matches(id,0x1234,vendor,0),"missing high half");
            Require(!Dx12Diagnostic.Matches(id,id,vendor,1)&&!Dx12Diagnostic.Matches(id,id,vendor,2),
                "remote and software flags");
        }
        Require(!Dx12Diagnostic.Matches(4,4,0x1414,0),"no WARP");
        Require(Dx12Diagnostic.RaySupport(11,0x65,true)&&Dx12Diagnostic.RaySupport(12,0x68,true),"DXR 1.1 + SM 6.5");
        Require(!Dx12Diagnostic.RaySupport(10,0x65,true)&&!Dx12Diagnostic.RaySupport(11,0x64,true)&&
            !Dx12Diagnostic.RaySupport(11,0x65,false),"no tier, shader or interface fallback");
        Require(Dx12Diagnostic.AlignBytes(1)==256&&Dx12Diagnostic.AlignBytes(257)==512,"AS alignment");
        foreach(ulong size in new[]{0ul,16777217ul,ulong.MaxValue}){
            try{Dx12Diagnostic.AlignBytes(size);throw new InvalidOperationException("DXR allocation too large");}
            catch(Stop){checks++;}
        }

        // Validate the actual embedded bytecode, even in Linux CI.
        foreach(var (data,kind) in new[]{(Dx12Shaders.Vertex,"vs"),(Dx12Shaders.Pixel,"ps"),(Dx12Shaders.Rays,"cs")}){
            Require(data.AsSpan(0,4).SequenceEqual("DXBC"u8)&&BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(24))==data.Length,
                "shader container "+kind);
            bool program=false;
            int chunks=BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(28));
            for(int j=0;j<chunks;j++){
                int offset=BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(32+4*j));
                var chunk=data.AsSpan(offset);
                if(kind=="cs"?!chunk.StartsWith("DXIL"u8):!chunk.StartsWith("SHEX"u8))continue;
                int version=BinaryPrimitives.ReadInt32LittleEndian(chunk[8..]);
                Require(version==(kind switch {"vs"=>0x10050,"ps"=>0x50,_=>0x50065}),"shader stage and model "+kind);
                program=true;
            }
            Require(program,"missing program "+kind);
        }

        var fixture=new uint[Dx12Diagnostic.Outputs];
        foreach(uint seed in new[]{0u,37u,0xabcdef97u,uint.MaxValue}){
            // Exact GPU-style recurrence across both scissor regions.
            unchecked {
                for(int i=0;i<fixture.Length;i++){
                    int x=i%256,y=i/256;
                    uint s=x>=64&&x<192&&y>=64&&y<192?~seed:seed;
                    uint v=((uint)i^s)*0x9e3779b9u,d=((s>>17)^(uint)i)|1u,sum=0;
                    for(int j=0;j<96;j++){v+=d;sum+=v*v;}
                    fixture[i]=(sum^s^(uint)i)|0x80000000u;
                }
            }
            var clean=Dx12Diagnostic.Verify(fixture,seed,false);
            Require(clean==new Dx12Batch(65536,0,0,0,-1),"raster oracle");
            fixture[64*256+64]^=1;fixture[^1]^=2;
            var fault=Dx12Diagnostic.Verify(fixture,seed,false);
            Require(fault.Errors==2&&fault.FirstMismatch==64*256+64,"pixel corruption");
            for(int i=0;i<fixture.Length;i++){
                double u=((i%256^(int)(seed&255))+.25)/256;
                double v=((i/256^(int)((seed>>8)&255))+.25)/256;
                uint tag=u+v<=1?0x80000000u:0x40000000u;
                fixture[i]=tag|(unchecked((seed*0x9e3779b9u)^((uint)i*0x85ebca6bu))&0x3fffffffu);
            }
            Require(Dx12Diagnostic.Verify(fixture,seed,true)==new Dx12Batch(65536,0,32896,32640,-1),
                "triangle hits and misses");
            Require(Dx12Diagnostic.Verify(fixture,seed^16,true).Errors>0,"stale ray result");
            fixture[0]=0;
            var rayFault=Dx12Diagnostic.Verify(fixture,seed,true);
            Require(rayFault.Errors==1&&rayFault.FirstMismatch==0&&rayFault.Hits+rayFault.Misses==65535,
                "invalid ray tags receive no credit");
        }
        try{
            Dx12Diagnostic.Verify(fixture.AsSpan(1),0,true);
            throw new InvalidOperationException("incomplete frame accepted");
        }catch(ArgumentException){checks++;}
        Console.WriteLine($"{checks} D3D12 and inline DXR shader, selection and readback checks passed (no GPU submission)");
    }
}
