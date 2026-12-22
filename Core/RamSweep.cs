using System.Numerics;

namespace ByteBridge;

// Adjacent patterns in Patterns.Word are complements. Each complete pair:
// fill A, ascend checking A and writing B, descend checking B and restoring A,
// then check A again. Keep the existing 12-pattern pass accounting; count the
// extra readback separately. Never expose a process pointer or infer a DIMM.
internal sealed class RamSweep(bool gentle,int chunkWords=262144) {
    enum Phase { Fill, Forward, Reverse, Restored, ReadOnly }
    Phase phase;
    int processed;
    public uint Passes {get;private set;}
    public void Restore(long passes){
        if(passes<0||passes>uint.MaxValue||passes%2!=0||processed!=0||phase!=Phase.Fill)throw new InvalidDataException();
        Passes=(uint)passes;
    }
    public bool Filling=>phase==Phase.Fill;

    // One bounded piece, at most 1 MiB. The caller checks memory pressure and
    // returns to the thermal/power controller between all pieces.
    public void Step(Span<uint> data,Report report) {
        if(chunkWords is <=0 or >262144 || data.Length<=processed)throw new ArgumentOutOfRangeException();
        bool reverse=phase==Phase.Reverse;
        int length=Math.Min(chunkWords,data.Length-processed);
        int start=reverse?data.Length-processed-length:processed;
        Span<uint> slice=data.Slice(start,length);
        uint pass=reverse?Passes+1:Passes;
        if(report.Plan.RamPattern>0)
            pass=(uint)report.Plan.RamPattern+pass%2+pass/2*12;
        if(Filling)Patterns.Fill(slice,(uint)start,pass);
        else {
            bool invert=phase is Phase.Forward or Phase.Reverse;
            for(int i=reverse?length-1:0; (uint)i<(uint)length; i+=reverse?-1:1){
                uint expected=Patterns.Word((uint)(start+i),pass), actual=slice[i];
                if(actual!=expected){
                    uint diff=actual^expected;
                    long offset=(long)(start+i)*4+BitOperations.TrailingZeroCount(diff)/8;
                    report.Results["ramErrors"]=1;
                    report.Results["ramFaultOffset"]=offset;
                    report.Results["ramFaultBits"]=BitOperations.PopCount(diff);
                    report.Results["ramFaultPattern"]=pass%12+1;
                    report.AssertCorrect(1,$"ОЗУ · шаблон №{pass%12+1}, смещение в буфере {offset} байт. Ожидалось {expected:X8}, получено {actual:X8}. ");
                }
                if(invert)slice[i]=~expected;
            }
            report.Results["ramErrors"]=0;
        }
        processed+=length;
        if(processed<data.Length)return;
        processed=0;
        switch(phase){
            case Phase.Fill: phase=gentle?Phase.ReadOnly:Phase.Forward;return;
            case Phase.Forward: phase=Phase.Reverse;return;
            case Phase.Reverse: phase=Phase.Restored;return;
            case Phase.Restored: Passes+=2;break;
            case Phase.ReadOnly: Passes++;break;
        }
        phase=Phase.Fill;
        report.Passes=Passes;
        double mib=(double)data.Length/262144;
        report.Results["ramVerifiedMiB"]=Passes*mib;
        report.Results["ramInversions"]=gentle?0:Passes;
        report.Results["ramRestoredMiB"]=gentle?0:(Passes/2)*mib;
    }
}
