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
    // Validate division independently of DIV using full-width multiplication
    // and a bounded remainder. Reject incorrect results that wrap modulo 2^64.
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static bool DivisionMatches(ulong dividend,ulong divisor,ulong quotient,ulong remainder){
        if(remainder>=divisor)return false;
        var product=Reference(quotient,divisor);
        return product.High==0&&product.Low<=dividend&&dividend-product.Low==remainder;
    }

    public static bool Verify(ulong index) {
        unchecked {
            ulong a=(index+1)*0x9e3779b97f4a7c15ul;
            ulong b=(~index ^ (a>>17))*0xd1342543de82ef95ul;
            ulong high=Math.BigMul(a,b,out ulong low);
            var expected=Reference(a,b);
            if(high!=expected.High||low!=expected.Low)return false;
            // Cycle short and wide divisors to vary the quotient width and
            // force both remainder and carry paths without dividing by zero.
            ulong divisor=b>>(int)(index&63);
            if(divisor==0)divisor=1;
            ulong dividend=low+high;
            ulong carry=((ulong)(uint)low+(uint)high)>>32;
            ulong upper=(low>>32)+(high>>32)+carry;
            if((uint)(dividend>>32)!=(uint)upper||(dividend<low)!=(upper>>32!=0))return false;
            var (q,r)=Math.DivRem(dividend,divisor);
            return DivisionMatches(dividend,divisor,q,r);
        }
    }
}
