using System.Runtime.CompilerServices;

namespace ByteBridge;

// Compare a native full 64x64 product with independent 32-bit partial products,
// including carries across the middle word. The operands depend on lane and pass.
public static class CpuIntegers {
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static (ulong High,ulong Low) Reference(ulong a,ulong b) {
        unchecked {
            ulong al=(uint)a,ah=a>>32,bl=(uint)b,bh=b>>32;
            ulong x=al*bl,y=ah*bl,z=al*bh;
            ulong middle=(x>>32)+(uint)y+(uint)z;
            return (ah*bh+(y>>32)+(z>>32)+(middle>>32),(middle<<32)|(uint)x);
        }
    }
    public static bool Verify(ulong index) {
        unchecked {
            ulong a=(index+1)*0x9e3779b97f4a7c15ul;
            ulong b=(~index ^ (a>>17))*0xd1342543de82ef95ul;
            ulong high=Math.BigMul(a,b,out ulong low);
            var expected=Reference(a,b);
            return high==expected.High && low==expected.Low;
        }
    }
}
