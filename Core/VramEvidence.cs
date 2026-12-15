using System.Numerics;

namespace ByteBridge;

// Coordinates belong to the tester's concatenated buffers. OpenCL exposes
// neither a physical VRAM address nor a unique bank/chip for an allocation.
internal readonly record struct VramMismatch(uint Index, uint Expected, uint Actual) {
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
    internal static uint SampleWord(uint segmentStart,uint readNumber) =>
        unchecked((Patterns.Mix(segmentStart)+readNumber*0x9e3779b9u) % Blocks)*OpenCl.SamplesPerSegment;

    internal static uint ProtectedStart(uint segmentStart,uint round) =>
        (round%Stride + Stride - segmentStart%Stride)%Stride;
    internal static uint ProtectedCount(uint start) => (Words-1-start)/Stride+1;

    internal static uint VerifyHost(ReadOnlySpan<uint> data,uint start,uint pass,out VramMismatch? first) {
        first=null;
        uint errors=0;
        for(int i=0;i<data.Length;i++) {
            uint index=start+(uint)i, expected=Patterns.Word(index,pass);
            if(data[i]==expected)continue;
            errors++;
            first??=new VramMismatch(index,expected,data[i]);
        }
        return errors;
    }
}
