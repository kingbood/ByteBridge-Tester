using ByteBridge;
using System.Text;

static class GraphicsInfoTests {
    public static void Run() {
        int count=0;
        void Require(bool good,string label) {
            if(!good)throw new InvalidOperationException("GPU inventory: "+label);
            count++;
        }
        byte[] Bytes(params uint[] values)=>values.SelectMany(BitConverter.GetBytes).ToArray();
        const string nvidia=@"PCI\VEN_10DE&DEV_1140&SUBSYS_12341043&REV_A1\instance";
        Require(!GraphicsInfo.PciDisagrees(nvidia,"ven_10de&dev_1140&subsys_12341043"),"case-insensitive PCI");
        Require(!GraphicsInfo.PciDisagrees(nvidia,"VEN_10DE&DEV_1140&SUBSYS_00000000"),"absent subsystem");
        Require(!GraphicsInfo.PciDisagrees(nvidia,null),"optional source");
        Require(GraphicsInfo.PciDisagrees(nvidia,"VEN_8086&DEV_0166"),"hybrid mismatch");
        Require(GraphicsInfo.PciDisagrees(nvidia,"VEN_10DE&DEV_1234"),"different GPU");
        Require(GraphicsInfo.PciDisagrees(nvidia,"VEN_10DE&DEV_1140&SUBSYS_00011043"),"different board");
        var card=new Card(0,"GeForce GT 720M",0x10de,2L<<30,1,"391.35");
        var data=new Dictionary<uint,byte[]> {
            [0x410f]=Bytes(1,1,3,2),[0x1002]=Bytes(2),[0x100c]=Bytes(776),[0x100d]=Bytes(64),
            [0x1010]=BitConverter.GetBytes(512UL<<20),[0x1023]=BitConverter.GetBytes(32768UL),[0x1022]=Bytes(1),
            [0x102f]=Encoding.UTF8.GetBytes("OpenCL 1.1 CUDA\0"),[0x103d]=Encoding.UTF8.GetBytes("OpenCL C 1.1\0")
        };
        var r=new Report(new Plan("gpu",1200));
        var address=OpenCl.Describe(card,r,key=>data.GetValueOrDefault(key,[]));
        Require(address?.ToString()=="0001:01:03.2","domain, device, function");
        Require(address!.Value.MatchesNvidiaPci(Bytes(0,0,0,0,1,1,3,0x114010de,0)),"NVML match");
        Require(!address.Value.MatchesNvidiaPci(Bytes(0,0,0,0,0,1,3,0x114010de,0)),"different domain");
        Require(!address.Value.MatchesNvidiaPci(Bytes(0,0,0,0,1,1,3,0x01668086,0)),"non-NVIDIA");
        Require(!address.Value.MatchesNvidiaPci([]),"truncated NVML");
        Require(GraphicsAddress.FromOpenCl(Bytes(0,1,32,0),1)==null,"invalid device");
        Require(GraphicsAddress.FromOpenCl(Bytes(0,1,0,8),1)==null,"invalid function");
        Require(GraphicsAddress.FromOpenCl(Bytes(0,1,0,0),2)==null,"different bus");
        Require(r.Results["gpuComputeUnits"]==2&&r.Facts["Версия OpenCL"]=="OpenCL 1.1 CUDA","selected GPU");
        Require(r.Facts["Предел одного буфера OpenCL, МиБ"]=="512"&&!r.Facts.ContainsKey("VRAM, МиБ"),"allocation is not VRAM");
        Require(r.Facts["Разрядность адреса OpenCL, бит"]=="64"&&!r.Facts.ContainsKey("Шина памяти, бит"),"address is not bus");
        bool stopped=false;
        try {OpenCl.Describe(card with {Bus=2},new Report(new Plan("gpu",1200)),key=>data.GetValueOrDefault(key,[]));}
        catch(Stop e) when(e.Protection){stopped=true;}
        Require(stopped,"changed OpenCL address blocks load");
        var absent=new Report(new Plan("gpu",1200));
        OpenCl.Describe(card with {Bus=null,Shared=true},absent,key=>key==0x1010?BitConverter.GetBytes(ulong.MaxValue):Bytes(uint.MaxValue));
        Require(absent.Facts.Count==0&&absent.Results.Count==0,"reject malformed inventory");
        GraphicsInfo.PcieLimits(absent,255,255);
        GraphicsInfo.RecordPeaks(absent,101,double.PositiveInfinity);
        GraphicsInfo.RecordPeaks(absent,double.NaN,0);
        Require(absent.Results.Count==0,"invalid optional metrics");
        GraphicsInfo.PcieLimits(r,3,8);
        Require(r.Results["gpuPcieMaxGen"]==3&&r.Results["gpuPcieMaxWidth"]==8,"PCIe limits");
        GraphicsInfo.RecordPeaks(r,0,null);
        Require(r.Results["gpuMemoryBusyPeakPct"]==0&&!r.Results.ContainsKey("gpuCorePeakMv"),"measured zero vs missing");
        GraphicsInfo.RecordPeaks(r,67,0.939);
        GraphicsInfo.RecordPeaks(r,38,0.833);
        Require(r.Results["gpuMemoryBusyPeakPct"]==67&&r.Results["gpuCorePeakMv"]==939,"preserve voltage and load peaks");
        Console.WriteLine($"{count} GPU inventory and sensor checks passed");
    }
}
