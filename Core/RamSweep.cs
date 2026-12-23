using System.Numerics;
using System.Runtime.InteropServices;

namespace ByteBridge;

// Adjacent patterns are complements. Fill A, ascend checking A and writing B,
// descend checking B and restoring A, then check A again. Never expose a
// process pointer or infer the physical module from a logical byte offset.
internal sealed class RamSweep(bool gentle,int chunkWords=RamSweep.WordsPerMiB) {
    internal const int WordsPerMiB=1<<18;
    enum Phase { Fill, Forward, Reverse, Restored, ReadOnly }
    Phase phase;
    long processed;
    public uint Passes {get;private set;}
    public void Restore(long passes){
        if(passes<0||passes>uint.MaxValue||passes%2!=0||processed!=0||phase!=Phase.Fill)throw new InvalidDataException();
        Passes=(uint)passes;
    }
    public bool Filling=>phase==Phase.Fill;
    bool Reverse=>phase==Phase.Reverse;
    internal uint FirstPattern(Plan plan)=>Pattern(plan);
    uint Pattern(Plan plan){
        uint pass=Reverse?Passes+1:Passes;
        if(plan.RamPattern>0)pass=(uint)plan.RamPattern+pass%2+pass/2*12;
        return pass;
    }

    // One bank holds 2^32 words (16 GiB). The upper bits must contribute
    // to both address-derived families, with independent salts. Chunks are
    // aligned so no chunk crosses a bank boundary.
    internal static uint Seed(long first,uint pass) {
        uint bank=(uint)(first>>32);
        return unchecked((uint)first+bank*(pass%12 is 4 or 5 ? 0x85ebca6bu:0x9e3779b9u));
    }
    internal void Fill(Span<uint> data,long start,Plan plan){
        Write(data,start,Pattern(plan));
    }
    internal static void Write(Span<uint> data,long start,uint pass){
        if(pass%12<=3)data.Fill(Patterns.Word(0,pass));
        else Patterns.Fill(data,Seed(start,pass),pass);
    }
    internal void EndFirstFill(){
        if(!Filling||processed!=0)throw new InvalidOperationException();
        phase=gentle?Phase.ReadOnly:Phase.Forward;
    }

    // The test surface also supports small unaligned buffers for fault injection.
    public void Step(Span<uint> data,Report report) {
        if(chunkWords is <=0 or >WordsPerMiB||data.Length<=processed)throw new ArgumentOutOfRangeException();
        int length=Math.Min(chunkWords,data.Length-(int)processed);
        int start=Reverse?data.Length-(int)processed-length:(int)processed;
        Step(data.Slice(start,length),start,data.Length,report);
    }

    internal void Step(List<uint[]> pages,Report report,RamTeam team){
        const int pageWords=RamBudget.PageMiB*WordsPerMiB;
        long words=(long)pages.Count*pageWords;
        long start=Reverse?words-processed-WordsPerMiB:processed;
        var op=phase switch {
            Phase.Fill=>RamOp.Fill, Phase.Forward=>RamOp.Forward, Phase.Reverse=>RamOp.Reverse, _=>RamOp.Check
        };
        team.Work(pages[(int)(start/pageWords)],start,Pattern(report.Plan),op);
        Advance(WordsPerMiB,words,report);
    }

    void Step(Span<uint> data,long start,long words,Report report) {
        if(Filling)Fill(data,start,report.Plan);
        else {
            uint pass=Pattern(report.Plan);
            Check(data,start,pass,report,Reverse,phase is Phase.Forward or Phase.Reverse);
        }
        Advance(data.Length,words,report);
    }

    void Advance(int length,long words,Report report){
        if(!Filling){
            report.Results.TryAdd("ramErrors",0);
            if(phase is Phase.Forward or Phase.ReadOnly && report.Results.ContainsKey("ramProof"))
                report.Results["ramFirstReadMiB"]=Math.Max(report.Results.GetValueOrDefault("ramFirstReadMiB"),(processed+length)/(double)WordsPerMiB);
        }
        processed+=length;
        if(processed<words)return;
        processed=0;
        switch(phase){
            case Phase.Fill: EndFirstFill();return;
            case Phase.Forward: phase=Phase.Reverse;return;
            case Phase.Reverse: phase=Phase.Restored;return;
            case Phase.Restored: Passes+=2;break;
            case Phase.ReadOnly: Passes++;break;
        }
        phase=Phase.Fill;
        report.Passes=Passes;
        double mib=(double)words/WordsPerMiB;
        var v=report.Results;
        v["ramVerifiedMiB"]=Passes*mib;
        v["ramInversions"]=gentle?0:Passes;
        v["ramRestoredMiB"]=gentle?0:(Passes/2)*mib;
        if(v.ContainsKey("ramProof")){
            v["ramCheckedMiB"]=mib;
            v["ramCoveragePct"]=Math.Round(mib*100/v["availableRamMiB"],2);
            v["ramCompletedPatterns"]=Math.Min(Passes-v.GetValueOrDefault("ramSeriesBase"),v["ramPatterns"]);
        }
    }

    internal static void Check(Span<uint> data,long start,uint pass,Report? report,bool reverse,bool invert,Action<long,uint,uint,uint>? record=null){
        void Mismatch(long word,uint expected,uint actual){
            if(record!=null)record(word,pass,expected,actual);
            else Fault(report,word,pass,expected,actual);
        }
        uint seed=Seed(start,pass);
        if(pass%12<=3&&Vector.IsHardwareAccelerated&&data.Length%Vector<uint>.Count==0){
            // Check before writing, including on the descending traversal.
            // Re-read a mismatching vector from the captured lanes only.
            var expected=new Vector<uint>(Patterns.Word(0,pass));
            var vectors=MemoryMarshal.Cast<uint,Vector<uint>>(data);
            for(int j=0;j<vectors.Length;j++){
                int k=reverse?vectors.Length-j-1:j;
                var actual=vectors[k];
                if(actual!=expected){
                    for(int n=0;n<Vector<uint>.Count;n++){
                        int lane=reverse?Vector<uint>.Count-n-1:n;
                        if(actual[lane]!=expected[lane])
                            Mismatch(start+k*Vector<uint>.Count+lane,expected[lane],actual[lane]);
                    }
                }
                if(invert)vectors[k]=~expected;
            }
            return;
        }
        for(int i=reverse?data.Length-1:0;(uint)i<(uint)data.Length;i+=reverse?-1:1){
            uint expected=Patterns.Word(unchecked(seed+(uint)i),pass), actual=data[i];
            if(actual!=expected)Mismatch(start+i,expected,actual);
            if(invert)data[i]=~expected;
        }
    }
    internal static void Fault(Report? report,long word,uint pass,uint expected,uint actual,long count=1){
        if(report==null)throw new RamMismatch(word,pass,expected,actual);
        uint diff=actual^expected;
        long offset=word*4+BitOperations.TrailingZeroCount(diff)/8;
        report.Results["ramErrors"]=report.Results.GetValueOrDefault("ramErrors")+count;
        report.Results.TryAdd("ramFaultOffset",offset);
        report.Results.TryAdd("ramFaultBits",BitOperations.PopCount(diff));
        report.Results.TryAdd("ramFaultPattern",pass%12+1);
        report.AssertCorrect(count,$"ОЗУ · шаблон №{pass%12+1}, смещение в буфере {offset} байт. Ожидалось {expected:X8}, получено {actual:X8}. ");
    }
}
