using ByteBridge;
using System.Reflection;
using System.Runtime.InteropServices;

// CPU only. No driver loading, hardware detection, rendering or stress work.
int checks=0;
void Check(bool ok,string name) {
    if(!ok) throw new InvalidOperationException(name);
    checks++;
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
const uint f=6734;
var left=new uint[pa*h];
var right=new uint[pb*h];
Array.Fill(right,0xffffffff);
Check(DirectXStress.Width==w && DirectXStress.Height==h,"renderer dimensions");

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

Console.WriteLine($"OK · {checks} CPU graphics checks, no GPU workload");
