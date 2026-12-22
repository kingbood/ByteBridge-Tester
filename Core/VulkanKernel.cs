namespace ByteBridge;

// One compute thread writes a uint and the bit pattern of a float. Both are
// checked, not sampled. A different permutation and mask on every dispatch
// prevent an old readback from passing the next check.
internal static class VulkanKernel {
    internal const int Lanes=65536, Width=64, Rounds=128, Checks=2*Lanes;
    internal const int Bytes=(Checks+1)*sizeof(uint);
    internal static uint Seed(long batch)=>unchecked((uint)(batch+1)*0x9e3779b9u);
    internal static (uint integer,uint fp32) Expected(uint index){
        uint x=index;
        float y=1+index/524288f;
        for(int i=0;i<Rounds;i++){
            x=unchecked(x*1664525u+1013904223u)^(x>>13);
            // Exact intermediate in binary64, then round to binary32. All
            // values stay in [1,2), and the addend is an even number of ULPs.
            y=(float)((double)y*1.0009765625+0.0009765625);
        }
        return (x,BitConverter.SingleToUInt32Bits(y));
    }
    internal static uint[] Reference(){
        var values=new uint[Checks];
        for(uint i=0;i<Lanes;i++)(values[i],values[i+Lanes])=Expected(i);
        return values;
    }
    internal static int Verify(ReadOnlySpan<uint> data,ReadOnlySpan<uint> reference,uint seed){
        if(data.Length!=Checks+1||reference.Length!=Checks)throw new ArgumentException();
        int mismatches=data[0]==seed?0:1;
        for(int lane=0;lane<Lanes;lane++){
            int i=(lane+(int)(seed&(Lanes-1)))&(Lanes-1);
            if(data[1+lane]!=(reference[i]^seed))mismatches++;
            if(data[1+Lanes+lane]!=(reference[Lanes+i]^seed))mismatches++;
        }
        return mismatches;
    }

    // Reproducible SPIR-V 1.3, Vulkan 1.1. Generated directly from the
    // instructions below so shipping the tester does not require an SDK,
    // a runtime compiler or a separate shader binary. Constants and opcodes
    // follow Khronos SPIR-V unified1/spirv.h.
    internal static uint[] Module(){
        var words=new List<uint>{0x07230203,0x00010300,0,0,0};
        void Op(uint code,params ReadOnlySpan<uint> args){
            words.Add(((uint)args.Length+1)<<16|code);
            foreach(uint arg in args)words.Add(arg);
        }
        const uint Void=1,Fn=2,U=3,F=4,V3=5,Input=6,Gid=7,Array=8,Block=9,Storage=10,Buffer=11,
            Cell=12,Zero=13,One=14,Mask=15,Shift=16,Bias=17,Factor=18,Offset=19,Right=20,
            Scale=21,Delta=22,Second=23,Main=24,Label=25;
        uint next=Label+1;
        uint Binary(uint op,uint type,uint a,uint b){
            uint id=next++;Op(op,type,id,a,b);return id;
        }
        uint Address(uint offset){
            uint id=next++;Op(65,Cell,id,Buffer,Zero,offset);return id;
        }
        uint Bitcast(uint type,uint value){
            uint id=next++;Op(124,type,id,value);return id;
        }
        Op(17,1);                                  // OpCapability Shader
        Op(14,0,1);                                // Logical GLSL450
        Op(15,5,Main,0x6e69616d,0,Gid);            // GLCompute "main"
        Op(16,Main,17,Width,1,1);                  // LocalSize
        Op(71,Gid,11,28);                          // BuiltIn GlobalInvocationId
        Op(71,Array,6,4);                          // ArrayStride
        Op(72,Block,0,35,0);                       // Offset 0
        Op(71,Block,2);                            // Block
        Op(71,Buffer,34,0);Op(71,Buffer,33,0);     // set 0, binding 0
        Op(19,Void);Op(33,Fn,Void);
        Op(21,U,32,0);Op(22,F,32);Op(23,V3,U,3);
        Op(32,Input,1,V3);Op(59,Input,Gid,1);     // input uvec3
        Op(29,Array,U);Op(30,Block,Array);
        Op(32,Storage,12,Block);Op(59,Storage,Buffer,12);
        Op(32,Cell,12,U);                          // StorageBuffer uint*
        Op(43,U,Zero,0);Op(43,U,One,1);Op(43,U,Mask,Lanes-1);
        Op(43,U,Shift,4);Op(43,U,Bias,0x3f800000);
        Op(43,U,Factor,1664525);Op(43,U,Offset,1013904223);Op(43,U,Right,13);
        Op(43,F,Scale,BitConverter.SingleToUInt32Bits(1.0009765625f));
        Op(43,F,Delta,BitConverter.SingleToUInt32Bits(.0009765625f));
        Op(43,U,Second,Lanes+1);
        Op(54,Void,Main,0,Fn);Op(248,Label);
        uint gid=next++,lane=next++,seed=next++;
        Op(61,V3,gid,Gid);Op(81,U,lane,gid,0);Op(61,U,seed,Address(Zero));
        uint x=Binary(199,U,Binary(128,U,lane,seed),Mask);
        uint y=Bitcast(F,Binary(197,U,Bias,Binary(196,U,x,Shift)));
        for(int i=0;i<Rounds;i++){
            uint product=Binary(132,U,x,Factor);
            x=Binary(198,U,Binary(128,U,product,Offset),Binary(194,U,x,Right));
            y=Binary(129,F,Binary(133,F,y,Scale),Delta);
        }
        Op(62,Address(Binary(128,U,lane,One)),Binary(198,U,x,seed));
        Op(62,Address(Binary(128,U,lane,Second)),Binary(198,U,Bitcast(U,y),seed));
        Op(253);Op(56);
        words[3]=next;
        return words.ToArray();
    }
}
