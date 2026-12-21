using ByteBridge;

static class VramTests {
    static void Check(bool ok,string detail) {
        if(!ok)throw new Exception("VRAM: "+detail);
    }

    public static void Run() {
        var seen=new HashSet<uint>();
        const uint last=511u*VramEvidence.Words;
        foreach(uint origin in new[]{0u,(uint)VramEvidence.Words,last}) {
            seen.Clear();
            for(uint n=0;n<VramEvidence.Blocks;n++) {
                uint index=VramEvidence.SampleWord(origin,n);
                Check(index%OpenCl.SamplesPerSegment==0&&index+OpenCl.SamplesPerSegment<=VramEvidence.Words,"host window bounds");
                Check(seen.Add(index),"no duplicate host samples");
            }
            Check(VramEvidence.SampleWord(origin,0)==VramEvidence.SampleWord(origin,VramEvidence.Blocks),"host wrap");

            uint held=0;
            for(uint round=0;round<VramEvidence.Stride;round++) {
                uint start=VramEvidence.ProtectedStart(origin,round);
                uint count=VramEvidence.ProtectedCount(start);
                uint end=start+VramEvidence.Stride*(count-1);
                Check((origin+start)%VramEvidence.Stride==round,"continuous protected stripe");
                Check(end<VramEvidence.Words&&end+VramEvidence.Stride>=VramEvidence.Words,"held word bounds");
                Check(Patterns.Word(origin+end,10)==~Patterns.Word(origin+end,11),"neighbour inversion");
                held+=count;
            }
            Check(held==VramEvidence.Words,"all words covered after 20 rotations");
        }
        uint[] sample=new uint[OpenCl.SamplesPerSegment];
        uint offset=last+VramEvidence.Words-OpenCl.SamplesPerSegment;
        Patterns.Fill(sample,offset,10);
        Check(VramEvidence.VerifyHost(sample,offset,10,out var empty)==0&&empty==null,"clean reference");
        sample[^1]^=0x80000001u;
        Check(VramEvidence.VerifyHost(sample,offset,10,out var fault)==1&&
            fault is {ByteOffset:8589934588UL,Mask:0x80000001u},"8 GiB fault offset and flipped bits");
        sample[2]^=1;
        Check(VramEvidence.VerifyHost(sample,offset,10,out fault)==2&&fault?.Index==offset+2,"first host fault");
        uint allBits=0;
        for(uint pass=0;pass<32*12;pass+=12) {
            uint gray=VramEvidence.ExtraWord(last,pass+1);
            Check(gray==~VramEvidence.ExtraWord(last,pass+3),"inverse Gray address");
            Check(gray!=VramEvidence.ExtraWord(0,pass+1),"cross-segment addressing");
            Check(System.Numerics.BitOperations.PopCount(gray^VramEvidence.ExtraWord(last+1,pass+1))==1,"one address bit changes");
            uint active=VramEvidence.ExtraWord(last,pass+5);
            Check(active==~VramEvidence.ExtraWord(0,pass+7)&&
                System.Numerics.BitOperations.PopCount(active)==1,"uniform walking pair");
            allBits|=active;
        }
        Check(allBits==uint.MaxValue,"all data bit positions");
        for(uint i=0;i<sample.Length;i++)sample[i]=VramEvidence.ExtraWord(offset+i,3);
        (sample[11],sample[79])=(sample[79],sample[11]);
        Check(VramEvidence.VerifyHost(sample,offset,3,out fault,true)==2&&fault?.Index==offset+11,"swapped word addresses");
        Console.WriteLine("VRAM sample permutation, Gray address, walking bits, retention stripes and fault diagnostics passed");

        if(Environment.GetCommandLineArgs().Contains("--opencl"))CheckOpenCl(OpenCl.Devices(2).First());
    }

    // Explicit CPU OpenCL test only. No driver is required for the pure checks.
    static void CheckOpenCl(Card cpu) {
        using(var gpu=new OpenCl(cpu,32)) {
            for(int i=0;i<48;i++)Check(gpu.MemoryStep()==0,"clean retention cycle");
            Check(gpu.RetentionRounds==1&&gpu.HostCoverageKiB==24,"complete retained round");
            Check(gpu.AddressRounds==2&&gpu.WalkingRounds==2&&gpu.HostWords==24*256,"extra work independent of base counters");
            for(int i=0;i<44;i++)Check(gpu.MemoryStep()==0,"before phase boundary");
            gpu.BeginMemoryCycle();
            for(int i=0;i<4;i++)Check(gpu.MemoryStep()==0,"clean restart");
            Check(gpu.RetentionRounds==1&&gpu.Rounds==24,"no stale retention after reset");
            Check(gpu.AddressRounds==4&&gpu.WalkingRounds==4,"rotated tags across cycles");
        }
        using(var gpu=new OpenCl(cpu,32)) {
            for(int i=0;i<9;i++)Check(gpu.MemoryStep()==0,"interrupt after first extra segment");
            Check(gpu.AddressRounds==0,"partial verification is not a pass");
            gpu.BeginMemoryCycle();
            for(int i=0;i<4;i++)Check(gpu.MemoryStep()==0,"no stale tag after reset");
            Check(gpu.AddressRounds==0&&gpu.Rounds==3,"reset discards incomplete extra tag");
        }
        foreach(var (steps,label) in new[]{(8,"Адресный код Грея"),(16,"Инверсия кода Грея"),(24,"Бегущая единица"),(32,"Бегущий ноль")}) {
            using var gpu=new OpenCl(cpu,32);
            for(int i=0;i<steps;i++)Check(gpu.MemoryStep()==0,"before tag corruption");
            gpu.CorruptFirstWord();
            Check(gpu.MemoryStep()==1&&gpu.MemoryFailure is {} d&&d.Contains(label)&&d.Contains("GPU +0 Б")&&
                d.Contains("0x0000007B")&&gpu.Rounds==steps/4,"detect injected "+label);
            for(int i=0;i<3;i++)Check(gpu.MemoryStep()==0,"clean page after "+label);
            Check(gpu.Rounds==steps/4+1,"next pattern completed after "+label);
        }
        using(var gpu=new OpenCl(cpu,32)) {
            gpu.MemoryStep();gpu.MemoryStep();gpu.CorruptFirstWord();
            Check(gpu.MemoryStep()==1&&gpu.MemoryFailure is {} d&&d.Contains("CPU +0 Б")&&
                d.Contains("GPU +0 Б")&&d.Contains("XOR 0x0000007B"),"same fault seen on GPU and host counted once");
            string? first=gpu.MemoryFailure;
            Check(gpu.ComputeStep(0,1)==0,"VRAM failure is not an FMA failure");
            Check(gpu.MemoryStep()==0&&gpu.Rounds==1,"finish failing round on the next page");
            gpu.MemoryStep();gpu.MemoryStep();gpu.CorruptFirstWord();
            Check(gpu.MemoryStep()==1&&gpu.MemoryFailure==first,"count a second fault and preserve first location");
            for(int i=0;i<41;i++)Check(gpu.MemoryStep()==0,"no carryover after two injected faults");
            Check(gpu.Rounds==12&&gpu.AddressRounds==2&&gpu.WalkingRounds==2&&gpu.RetentionRounds==1&&
                gpu.HostWords==24*OpenCl.SamplesPerSegment,"continue all checks without inflating coverage");
        }
        using(var gpu=new OpenCl(cpu,32)) {
            for(int i=0;i<44;i++)Check(gpu.MemoryStep()==0,"before retained fault");
            gpu.CorruptFirstWord();
            Check(gpu.MemoryStep()==1&&gpu.MemoryFailure is {} d&&d.Contains("Modulo 20")&&
                d.Contains("0x00FF00FF")&&d.Contains("0x0000007B")&&gpu.RetentionRounds==0,"retained corruption before overwrite");
            for(int i=0;i<3;i++)Check(gpu.MemoryStep()==0,"clean page after retention mismatch");
            Check(gpu.Rounds==12&&gpu.RetentionRounds==1,"finish retained pass after mismatch");
        }
        Console.WriteLine("OpenCL retention, phase reset and injected VRAM faults passed");
    }
}
