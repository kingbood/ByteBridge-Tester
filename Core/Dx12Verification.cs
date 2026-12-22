namespace ByteBridge;

public sealed unsafe partial class Dx12Diagnostic {
    // Algebraic oracle for the shader's 96 add/multiply steps, modulo 2^32.
    internal static uint Pixel(uint index,uint seed){
        unchecked {
            uint x=index&255,y=index>>8;
            if(x is >=64 and <192&&y is >=64 and <192)seed=~seed;
            uint a=(index^seed)*0x9e3779b9u;
            uint d=((seed>>17)^index)|1u;
            const uint n=96,sum=n*(n+1)/2,squares=n*(n+1)*(2*n+1)/6;
            uint total=n*a*a+2*a*d*sum+d*d*squares;
            return (total^seed^index)|0x80000000u;
        }
    }

    // Orthogonal rays with a quarter-pixel offset from the axes.
    // The hypotenuse test u+v<=1 reduces to x+y<256. No ray is on an edge.
    internal static uint Ray(uint index,uint seed){
        unchecked {
            uint p=index^seed;
            bool hit=(p&255)+((p>>8)&255)<Side;
            uint key=((seed*0x9e3779b9u)^(index*0x85ebca6bu))&0x3fffffffu;
            return (hit?0x80000000u:0x40000000u)|key;
        }
    }
    internal static Dx12Batch Verify(ReadOnlySpan<uint> data,uint seed,bool rayTracing){
        if(data.Length!=Outputs)throw new ArgumentException("Неверный размер кадра DirectX 12.");
        int hits=0,misses=0,errors=0,first=-1;
        for(int i=0;i<data.Length;i++){
            uint expected=rayTracing?Ray((uint)i,seed):Pixel((uint)i,seed);
            if(data[i]!=expected){
                errors++;
                if(first<0)first=i;
            }else if(rayTracing){
                if((expected&0x80000000u)!=0)hits++;
                else misses++;
            }
        }
        // Hits and misses include only confirmed classifications. Errors
        // cover bad tags, barycentrics, distances, stale frames and missing writes.
        return new(Outputs,errors,hits,misses,first);
    }
    internal static bool LayoutValid()=>sizeof(AdapterDesc)==312&&sizeof(RootParameter)==32&&
        sizeof(RootDesc)==40&&sizeof(ResourceDesc)==56&&sizeof(Barrier)==32&&sizeof(TextureLocation)==48&&
        sizeof(Shader)==16&&sizeof(ComputePipeline)==56&&sizeof(GraphicsPipeline)==656&&
        sizeof(Geometry)==56&&sizeof(BuildInputs)==24&&sizeof(BuildDesc)==48&&sizeof(Prebuild)==24;
}
