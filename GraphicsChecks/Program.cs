using ByteBridge;
using System.Reflection;
using System.Runtime.InteropServices;

// CPU only. No driver loading, hardware detection, rendering or stress work.
int checks=0;
void Check(bool ok,string name) {
    if(!ok) throw new InvalidOperationException(name);
    checks++;
}

WindowTests.Run(Check);
// Scene selection must follow the restored checkpoint, even if the device
// was created before the checkpoint was attached to the report.
{
    var plan=new Plan("gpu",1200){Level=1,GpuMode=2,RenderWidth=1920};
    var report=new Report(plan);
    Check(DirectXStress.UseFlow(report),"Flow on a fresh stress run");
    Check(!DirectXStress.UseFlow(new Report(plan with {Combined=true})),"paired cooling probe uses reference");
    Check(!DirectXStress.UseFlow(new Report(new Plan("gpu",0){DxProbe=true})),"compatibility probe uses reference");
    var values=new Dictionary<string,double>();
    report.Resume=new TestProgress(plan,"test",default,default,0,0,values,[],null);
    Check(DirectXStress.UseFlow(report),"old checkpoint before 3D may use Flow");
    values["dxWarmupSec"]=1;
    Check(!DirectXStress.UseFlow(report),"preserve old warmup");
    values.Clear();
    values["dxFrames"]=10;
    Check(!DirectXStress.UseFlow(report),"preserve old renderer after any verified pair");
    values["dxFlowVersion"]=1;
    Check(DirectXStress.UseFlow(report),"Flow checkpoint uses Flow");
}
if(IntPtr.Size!=8) throw new PlatformNotSupportedException("The tester uses the 64-bit Windows ABI.");
foreach(var (name,expected) in new (string,int)[]{
    ("AdapterDesc",312), ("QueryInfo",24), ("OpenAdapter",12), ("AdapterAddress",12),
    ("Mapped",16), ("TextureDesc",44), ("BufferDesc",24), ("RasterDesc",40),
    ("Viewport",24), ("VideoMemoryInfo",32)
}) {
    Type native=typeof(DirectXStress).GetNestedType(name,BindingFlags.NonPublic)!;
    Check(Marshal.SizeOf(native)==expected,"ABI: "+name);
}

string pci=@"PCI\VEN_10DE&DEV_1140&SUBSYS_12AB456F&REV_a1";
Check(DirectXStress.MatchesPci(pci,0x10de,0x1140,0x12ab456f),"PCI match");
Check(!DirectXStress.MatchesPci(pci,0x1002,0x1140,0x12ab456f),"vendor mismatch");
Check(!DirectXStress.MatchesPci(pci,0x10de,0x1141,0x12ab456f),"device mismatch");
Check(!DirectXStress.MatchesPci(pci,0x10de,0x1140,0x12ab4560),"subsystem mismatch");
Check(!DirectXStress.MatchesPci("invalid",0x10de,0x1140,0x12ab4560),"invalid PCI");
Check(DirectXStress.MatchesPci("ven_1002&dev_74c0",0x1002,0x74c0,0),"PCI without subsystem");

const int w=640,h=360,pa=680,pb=710;
const uint f=1991;
var left=new uint[pa*h];
var right=new uint[pb*h];
Array.Fill(right,0xffffffff);
var probeSize=new Plan("gpu",1200);
Check(probeSize.Width==w && probeSize.Height==h,"renderer dimensions");

// Build an independent frontal projection from normalized coordinates. A and B
// deliberately have different padding and nonmatching padding contents.
for(int y=0;y<h;y++) for(int x=0;x<w;x++){
    uint q=unchecked((uint)(x*0x85ebca6bL ^ y*0xc2b2ae35L ^ f*0x9e3779b9L));
    q=(q^(q>>16))&0x3fffffff;
    var r=Math.Sqrt(Math.Pow(x+0.5-320,2)+Math.Pow(y+0.5-180,2))/180d;
    if(Math.Abs(r-.58)<.215) q=0xc0348721|(q&0x3f000000);
    left[y*pa+x]=right[y*pb+x]=q;
}

unsafe int Compare(uint frame,out int first) {
    fixed(uint* a=left,b=right)
        return DirectXStress.Compare(frame,(byte*)a,pa*4,(byte*)b,pb*4,out first);
}

Check(Compare(f,out int pos)==0 && pos==-1,"valid padded torus");
Check(Compare(f+1,out pos)==w*h && pos==0,"stale frame");
var probe=new Plan("gpu",0){DxProbe=true};
Check(probe.Valid()&&!(probe with{Seconds=900}).Valid()&&!(probe with{Kind="cpu"}).Valid()&&
    !(probe with{Extended=true}).Valid()&&!(probe with{Write=true}).Valid(),"probe scope");
Check(!Wire.Json(new Plan("gpu",1200)).Contains("dxProbe"),"legacy wire");
unsafe {
    fixed(uint* ap=left,bp=right) {
        byte* a=(byte*)ap,b=(byte*)bp;
        const int l=130*pa+224,r=130*pb+224,index=130*w+224;
        left[l]^=1;
        var c=DirectXStress.Inspect(f,a,pa*4,b,pb*4);
        Check(c.First==index&&c.Errors==1&&c.Different==1&&c.InvalidEither==0,"colour mismatch only");
        var ca=DirectXStress.CopyPixels(a,pa*4);
        var cb=DirectXStress.CopyPixels(b,pb*4);
        var temp=Directory.CreateTempSubdirectory();
        try{
            Report Fail(string folder){
                var report=new Report(probe);
                report.Results["dxFrames"]=3;
                DirectXStress.RecordFailure(report,f,c,ca,cb,folder);
                return report;
            }
            var report=Fail(temp.FullName);
            Check(report.Errors==1&&report.Results["dxX"]==224&&report.Results["dxY"]==130,"first location");
            var dir=Path.Combine(temp.FullName,report.Facts["DX · снимки"]);
            var first=File.ReadAllBytes(Path.Combine(dir,"A.bmp"));
            var second=File.ReadAllBytes(Path.Combine(dir,"B.bmp"));
            var point=File.ReadAllBytes(Path.Combine(dir,"point.bmp"));
            int off=54+4*index;
            Check(first.Length==54+w*h*4&&first[off+2]==(byte)left[l]&&second[off+2]==(byte)right[r],"lossless pair");
            Check(point[off+2]==first[off+2]&&BitConverter.ToUInt32(point,off+40)==0xffff0000,"marker");
            var noDisk=Fail(Path.Combine(dir,"A.bmp"));
            Check(noDisk.Errors==1&&noDisk.Facts.ContainsKey("DX · сохранение"),"write failure retains warning");
            DirectXStress.RecordFailure(report,f+1,c,ca,cb,temp.FullName);
            Check(report.Errors==2&&report.Results["dxPairMismatch"]==2&&report.Results["dxErrors"]==2&&
                report.Results["dxSceneId"]==f&&Directory.GetDirectories(temp.FullName).Length==1,
                "repeat mismatch accumulates without overwriting first evidence");
            report.Finish("completed","probe");
            Check(report.State=="fault","mismatches are never certified");

            var live=new Report(new Plan("gpu",1200){RenderWidth=w});
            var writer=DirectXStress.RecordFailure(live,f,c,ca,cb,temp.FullName,shared:true);
            ca[index]^=1; // readback buffers are reused immediately
            var capture=writer!.GetAwaiter().GetResult();
            Check(capture!=null&&File.ReadAllBytes(Path.Combine(temp.FullName,capture,"A.bmp"))[off+2]==first[off+2],
                "nonblocking writer captured immutable evidence");
            DirectXStress.CheckCreditAfterMismatch(live,writer);
            Check(live.Results["dxFrames"]==2&&live.Results["sceneFrames"]==4&&live.Results["dxPixels"]==2*w*h&&
                live.Errors==1&&live.Results["dxErrors"]==1&&live.Facts["DX · снимки"]==capture,
                "a later good pair cannot erase a failed pair");
            DirectXStress.RecordFailure(live,f+2,c,ca,cb,temp.FullName,benchmark:true);
            DirectXStress.RecordFailure(live,f+3,c,ca,cb,temp.FullName,benchmark:true);
            Check(live.Results["dxErrors"]==1&&live.Results["gfxErrors"]==2&&live.Errors==3&&
                live.Results["gfxPairMismatch"]==2&&live.Results["gfxRuleMismatch"]==0,
                "benchmark and stress pixel errors remain separate");
        }finally{temp.Delete(true);}
        left[l]^=1;
        left[l]^=0x40000000;
        c=DirectXStress.Inspect(f,a,pa*4,b,pb*4);
        Check(c.Errors==1&&c.InvalidA==1&&c.InvalidB==0&&c.Different==1,"overlap counted once");
        right[r]^=0x40000000;
        c=DirectXStress.Inspect(f,a,pa*4,b,pb*4);
        Check(c.Errors==1&&c.InvalidEither==1&&c.Different==0&&c.RuleA==DirectXStress.Rule.Depth,"identical invalid pair");
        left[l]^=0x40000000;
        c=DirectXStress.Inspect(f,a,pa*4,b,pb*4);
        Check(c.InvalidA==0&&c.InvalidB==1,"B invalid");
        right[r]^=0x40000000;
    }
}
left[pa*120+410]^=1;  // A only
right[pb*120+411]^=1; // B only
void FlipBoth(int x,int y,uint mask) {
    left[pa*y+x]^=mask;
    right[pb*y+x]^=mask;
}
FlipBoth(412,120,0x1000000);  // identical signature corruption
FlipBoth(413,120,0x40000000); // back face rendered in place of near face
FlipBoth(319,122,1);          // identical RGB corruption off the mesh
Check(Compare(f,out pos)==5 && pos==120*w+410,"fault count and location");
unsafe {
    byte[] preview=new byte[320*320*4];
    fixed(uint* src=right) DirectXStress.Extract((byte*)src,pb*4,preview);
    Check(BitConverter.ToUInt32(preview,(160*320+160)*4)==0,"hide signature in central hole");
    Check(BitConverter.ToUInt32(preview,(160*320+260)*4)==0xff218734,"preserve RGB and remove tag");
}
Array.Clear(left);
Array.Clear(right);
Check(Compare(f,out pos)==w*h,"both frames blank");

Check(SeamRegression.Verify(),"closed torus at snapped subpixel precision, scene 1991");
Console.WriteLine($"OK · {checks} CPU graphics checks, no GPU workload");

// Exercise every render size, including the last pixel of a 4K frame.
foreach(int width in Plan.RenderWidths){
    int height=width*9/16;
    foreach(int seconds in new[]{1200,1800})
        Check((new Plan("gpu",seconds){RenderWidth=width}).Valid(),"legal GPU profile");
    uint[] pair=new uint[width*height];
    for(int y=0;y<height;y++)for(int x=0;x<width;x++){
        uint q=unchecked((uint)(x*0x85ebca6bL ^ y*0xc2b2ae35L ^ f*0x9e3779b9L));
        q=(q^(q>>16))&0x3fffffff;
        double dx=(x+.5-width/2d)*2/height,dy=(y+.5-height/2d)*2/height;
        if(Math.Abs(Math.Sqrt(dx*dx+dy*dy)-.58)<.215)q=0xc0348721|(q&0x3f000000);
        pair[y*width+x]=q;
    }
    unsafe{fixed(uint* p=pair){
        uint stride=(uint)width*4;
        var valid=DirectXStress.Inspect(f,(byte*)p,stride,(byte*)p,stride,width,height);
        Check(valid.Errors==0,"scaled annulus");
        DirectXStress.Extract((byte*)p,stride,new byte[320*320*4],width,height);
        pair[^1]^=1;
        var bad=DirectXStress.Inspect(f,(byte*)p,stride,(byte*)p,stride,width,height);
        Check(bad.Errors==1&&bad.First==pair.Length-1&&bad.Different==0,"edge of scaled frame");
    }}
}
foreach(int seconds in new[]{0,120,300,600,899,900,901,2100})Check(!new Plan("gpu",seconds).Valid(),"reject unlisted duration");
foreach(int width in new[]{-1,1024,3839,4096})Check(!new Plan("gpu",1200){RenderWidth=width}.Valid(),"reject arbitrary width");
Report Incident(int different,int invalid){
    var r=new Report(new Plan("gpu",1200)){Errors=1};
    r.Results["dxPairMismatch"]=different;r.Results["dxRuleMismatch"]=invalid;
    r.Finish("fault","D3D");
    return r;
}
Check(Incident(0,1) is {Severity:"review",State:"incomplete",Errors:1},"rule-only stop is ungraded");
Check(Incident(1,0) is {Severity:"critical",State:"fault"},"pair mismatch stops");
Check(Incident(1,1).Severity=="critical","pair mismatch takes priority");
var hotReport=new Report(new Plan("gpu",1200));
try{Guard.Check(new Sample(1,"render",80),80);}catch(Stop e){hotReport.Finish("incomplete",e.Message,e.Protection);}
Check(hotReport.Severity=="critical","thermal shutdown");
var warnReport=new Report(new Plan("gpu",1800));
warnReport.Results["rateChangePct"]=-6;
if(warnReport.Plan.Kind=="gpu") {
    var window=RenderControl.Schedule(warnReport.Plan.Seconds);
    for(int tick=0;tick<window.Render;tick++)
        warnReport.Samples.Add(new Sample(window.Vram+window.Compute+tick,"render",55,Load:92));
}
warnReport.Samples.Add(new Sample(1770,"bench",65));
warnReport.Finish("completed","ok");
Check(warnReport.Severity=="warning"&&warnReport.Results["minute30"]==65,"nonfatal warning and minute 30");
Check(RenderControl.Suggest(["Intel(R) HD Graphics 4000","NVIDIA GeForce GT 720M"])==1,"GT mobile default");
Check(RenderControl.Suggest(["Intel Iris Xe Graphics","NVIDIA GeForce GTX 1080 Ti"])==3,"GTX preference");
Check(RenderControl.Suggest(["NVIDIA GeForce RTX 4070"])==3,"RTX preference");
Check(RenderControl.Suggest(["NVIDIA GeForce RTX 4090","AMD Radeon RX 560"])==1,"multiple cards");
Check(RenderControl.Suggest([])==1,"unknown default");
foreach(int sec in new[]{1200,1800}){
    var a=RenderControl.Schedule(sec);
    Check(a.Vram+a.Compute+a.Render+a.Warm+a.Bench==sec&&a.Render>=600,"mandatory DirectX window");
}
Check(!new Plan("gpu",1200){GpuMode=4}.Valid()&&!new Plan("gpu",0){DxProbe=true,GpuMode=2}.Valid()&&
      !new Plan("cpu",900){GpuMode=1}.Valid()&&new Plan("gpu",1200).SelectedMode==1,"plan constraints");
Sample Cool(double t)=>new Sample(t,"render",55,65,60,Load:20);
// Exercise the shipping guard separately from the legacy controller.
foreach(var secondary in new[]{Cool(1) with{Hotspot=99.9},Cool(1) with{MemoryC=99.9}}){
    Guard.Check(secondary,100);
    var atLimit=secondary.Hotspot>99?secondary with{Hotspot=100}:secondary with{MemoryC=100};
    bool stopped=false;
    try{Guard.Check(atLimit,100);}catch(Stop e){stopped=e.Protection;}
    Check(stopped,"secondary sensor stops at 100 C");
}
bool Blocked(int mode,Sample sample,bool idle=false){
    try{
        if(idle)RenderControl.CheckStart(mode,sample,80);
        else new LegacyRenderControl(mode).Observe(sample,80);
        return false;
    }catch(Stop e){return e.Protection;}
}
foreach(var (mode,cap,maxIter,target) in new[]{(1,.78,96,50),(2,.90,288,76),(3,1d,576,100)}){
    var regulator=new LegacyRenderControl(mode);
    Check(regulator.Duty==.18&&regulator.Iterations==96,"low start");
    for(int i=0;i<60;i++){
        var before=regulator.Duty;
        regulator.Observe(Cool(i*1.5),80);
        Check(regulator.Duty<=cap&&regulator.Duty<=before+.04001,"bounded ramp");
    }
    Check(regulator.Duty==cap&&regulator.Iterations==maxIter,"profile ceiling");
    regulator.Observe(Cool(90) with{Load=target},80);
    Check(regulator.Duty==cap&&regulator.Iterations==maxIter,"maintain target");
    regulator.Observe(Cool(92) with{Load=99},80);
    Check(mode==3?regulator.Duty==cap:regulator.Duty<cap,"reduce only above target");
    regulator.PairCompleted(.081);
    Check(regulator.Iterations==96,"slow pair");
    foreach(var hot in new[]{Cool(95) with{Temp=73},Cool(95) with{Hotspot=83},Cool(95) with{MemoryC=81}}){
        var test=new LegacyRenderControl(mode);
        for(int i=0;i<50;i++)test.Observe(Cool(i*1.5),80);
        test.Observe(hot,80);
        double reduced=test.Duty;
        Check(test.Cooling&&reduced<cap&&test.Iterations==96,"heat overrides target");
        test.Observe(Cool(99),80);
        Check(test.Cooling&&test.Duty<=reduced,"hold before recovery");
        test.Observe(Cool(102),80);
        Check(!test.Cooling&&test.Duty>reduced,"bounded recovery");
    }
    foreach(var bad in new[]{Cool(1) with{Temp=null},Cool(1) with{Temp=80},Cool(1) with{Hotspot=92},Cool(1) with{MemoryC=88},Cool(1) with{Temp=double.NaN}})
        Check(Blocked(mode,bad),"hard thermal stop");
    Check(!Blocked(mode,Cool(1) with{Load=null})&&!Blocked(mode,Cool(1) with{Load=null},true),
        "missing utilization cannot veto setup or a running pass");
    Check(Blocked(mode,Cool(1) with{MemoryC=null})==(mode==3),"memory sensor requirement");
    Check(Blocked(mode,Cool(1) with{Hotspot=null})==(mode==3),"hotspot requirement");
    Check(Blocked(mode,Cool(1) with{Temp=69},true)==(mode==3),"starting headroom");
}
// Slow mobile DirectX pairs: 172 ms including preview at 1080p,
// 45% utilization on the standard profile. Never synthesize load readings.
Sample Mobile(double t)=>new Sample(t,"render",65,Load:45);
var mobile=new LegacyRenderControl(2);
void MobileInterval(double t,int pairs=4,double seconds=.172,double temp=65,double load=45) {
    for(int i=0;i<pairs;i++)mobile.PairCompleted(seconds);
    mobile.Observe(Mobile(t) with {Temp=temp,Load=load},80);
}
for(int i=0;i<60;i++){
    int before=mobile.Iterations;
    MobileInterval(i*.8);
    Check(mobile.Iterations<=128&&mobile.Iterations<=before+8,"slow bounded ramp");
}
Check(mobile.Duty==.90&&mobile.Iterations==128,"mobile work can grow on stable low load");
MobileInterval(48,load:75);
Check(!mobile.CanCreditSleep&&mobile.Iterations==128,"no extra work at target");
MobileInterval(49,temp:67);
Check(mobile.Iterations==96,"mobile minimum headroom");
for(int i=50;i<61;i++)MobileInterval(i,seconds:.191);
Check(mobile.Iterations==96,"unstable pair does not qualify");
for(int i=61;i<70;i++)MobileInterval(i);
Check(mobile.Iterations>96,"mobile recovery");
mobile.PairCompleted(.225);
Check(mobile.Iterations==96&&!mobile.CanCreditSleep,"stall backs off immediately");
for(int i=70;i<75;i++)MobileInterval(i);
Check(mobile.Iterations==96&&!mobile.CanCreditSleep,"five second stall hold");
for(int i=75;i<83;i++)MobileInterval(i,pairs:0);
Check(mobile.Iterations==96,"no growth without completed pairs");
MobileInterval(83,temp:68);
Check(mobile.Cooling&&mobile.Iterations==96&&!mobile.CanCreditSleep,"mobile cooling wins");
var fast=new LegacyRenderControl(2);
fast.PairCompleted(.172);
for(int i=0;i<80;i++){
    fast.PairCompleted(.010);
    fast.Observe(Mobile(i),80);
}
Check(fast.Iterations==288,"cold first frame does not permanently cap a fast adapter");
var quiet=new LegacyRenderControl(1);
for(int i=0;i<60;i++){
    quiet.PairCompleted(.172);
    quiet.Observe(Mobile(i) with{Load=20},80);
}
Check(quiet.Iterations==96&&quiet.Duty==.78,"gentle complexity unchanged");
Console.WriteLine($"Total {checks} graphics and safety checks passed");
