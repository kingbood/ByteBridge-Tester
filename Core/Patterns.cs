namespace ByteBridge;
public static class Patterns {
    public static uint Mix(uint x) {
        unchecked { x^=x>>16; x*=0x7feb352du; x^=x>>15; x*=0x846ca68bu; return x^(x>>16); }
    }
    public static uint Word(uint address,uint pass) => (pass%12) switch {
        0=>0,1=>uint.MaxValue,2=>0xaaaaaaaa,3=>0x55555555,
        4=>Mix(address^(pass/12)),5=>~Mix(address^(pass/12)),
        6=>1u<<(int)((address+pass/12)&31),7=>~(1u<<(int)((address+pass/12)&31)),
        8=>address,9=>~address,
        10=>(address&1)==0?0x00ff00ffu:0xff00ff00u,_=>(address&1)==0?0xff00ff00u:0x00ff00ffu
    };
    public static void Fill(Span<uint> data,uint offset,uint pass) {
        for(int i=0;i<data.Length;i++) data[i]=Word(offset+(uint)i,pass);
    }
    public static long Verify(ReadOnlySpan<uint> data,uint offset,uint pass) {
        long errors=0;
        for(int i=0;i<data.Length;i++) if(data[i]!=Word(offset+(uint)i,pass)) errors++;
        return errors;
    }
    // A repeatable integer workload, checked against previously calculated independent digests.
    public static byte[] Block(int index) {
        var block=new byte[512*1024];
        for(int i=0;i<block.Length;i++) block[i]=(byte)Mix((uint)(i+index*block.Length));
        return block;
    }
    public static float[] Reference(uint salt) {
        var table = new float[256];
        for(uint i=0;i<256;i++) {
            // Keep all 256 trajectories within [1,2). There the addend is
            // an even integral number of ulps. Even legacy split multiply/add
            // produces the same result as one correctly rounded FMA.
            float v=1+((i+salt)&255)/1024f;
            for(int j=0;j<256;j++) v=(float)((double)v*1.0009765625+0.0009765625); // exact in binary64, round once
            table[i]=v;
        }
        return table;
    }
}
