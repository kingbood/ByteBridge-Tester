using System.Numerics;

namespace ByteBridge;

// Coordinates belong to the tester's concatenated buffers. OpenCL exposes
// neither a physical VRAM address nor a unique bank/chip for an allocation.
internal readonly record struct VramMismatch(ulong Index, uint Expected, uint Actual) {
    internal ulong ByteOffset => (ulong)Index * sizeof(uint);
    internal uint Mask => Expected ^ Actual;
    internal string Describe(string source) =>
        $"{source} +{ByteOffset} Б, ожидалось 0x{Expected:X8}, получено 0x{Actual:X8}, "+
        $"XOR 0x{Mask:X8}, различий в битах: {BitOperations.PopCount(Mask)}.";
}

internal static class VramEvidence {
    internal const int Words=GpuMemoryBudget.SegmentMiB*1024*1024/sizeof(uint);
    internal const int Blocks=Words/OpenCl.SamplesPerSegment;
    internal const uint Stride=20;

    // Blocks is a power of two. Odd stride gives a permutation of the whole
    // segment; each segment advances independently even across a phase reset.
    internal static uint SampleWord(ulong segmentStart,uint readNumber,int blocks=Blocks) =>
        // The last segment may contain 1..15 MiB. 65537 is coprime to
        // every supported block count. Keep the original full-page sequence.
        blocks!=Blocks?(uint)(((ulong)Patterns.Mix((uint)segmentStart^(uint)(segmentStart>>32))+readNumber*65537UL)%(uint)blocks)*OpenCl.SamplesPerSegment:
        unchecked((Patterns.Mix((uint)segmentStart^(uint)(segmentStart>>32))+readNumber*0x9e3779b9u) % Blocks)*OpenCl.SamplesPerSegment;

    internal static uint ProtectedStart(ulong segmentStart,uint round) =>
        (round%Stride + Stride - (uint)(segmentStart%Stride))%Stride;
    internal static uint ProtectedCount(uint start,uint words=Words) => (words-1-start)/Stride+1;

    // Interleave after complete pairs only, leaving both halves of every
    // base inversion consecutive. Each tag is verified in a separate dispatch.
    internal static bool ExtraAfter(uint pass) => pass%OpenCl.MemoryPatterns is 1 or 3 or 5 or 7;

    internal static uint ExtraWord(ulong address,uint pass) {
        uint index=unchecked((uint)address);
        uint high=(uint)(address>>32);
        uint cycle=pass/OpenCl.MemoryPatterns;
        uint gray=(index^(index>>1))^unchecked(high*0x85ebca6bu)^unchecked((cycle+1)*0x9e3779b9u);
        uint walking=1u<<(int)(cycle&31);
        return (pass%OpenCl.MemoryPatterns) switch {
            1=>gray, 3=>~gray, 5=>walking, 7=>~walking,
            _=>throw new ArgumentOutOfRangeException(nameof(pass))
        };
    }

    internal static uint VerifyHost(ReadOnlySpan<uint> data,ulong start,uint pass,out VramMismatch? first,bool extra=false) {
        first=null;
        uint errors=0;
        for(int i=0;i<data.Length;i++) {
            ulong index=start+(uint)i;
            uint expected=extra?ExtraWord(index,pass):Patterns.Word(unchecked((uint)index),pass);
            if(data[i]==expected)continue;
            errors++;
            first??=new VramMismatch(index,expected,data[i]);
        }
        return errors;
    }
}
