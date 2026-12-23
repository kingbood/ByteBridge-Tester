using ByteBridge;
using System.Text;

static class GraphicsInfoTests {
    public static void Run() {
        GpuSelectionTests.Run();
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
        GraphicsInfo.Driver(r,nvidia,"20180323000000.000000+000","23.21.13.9135");
        Require(r.Facts["Ревизия PCI"]=="A1"&&r.Facts["Дата видеодрайвера Windows"]=="2018-03-23"
            &&r.Facts["Версия видеодрайвера Windows"]=="23.21.13.9135","driver details");
        Require(!r.Facts.Values.Any(x=>x.Contains("instance")),"private PnP suffix excluded");
        GraphicsInfo.Driver(absent,nvidia[..29],"20261232","v / path");
        GraphicsInfo.ObserveLink(absent,255,255);
        GraphicsInfo.BusWidth(absent,7);
        GraphicsInfo.ObserveMemory(absent,false,1024,530);
        GraphicsInfo.ObserveMemory(absent,true,1024,double.NaN);
        GraphicsInfo.ObserveMemory(absent,true,1024,1035);
        Require(GraphicsInfo.PhysicalFreeMiB(2048,2048,57,1990)==1990,"separate MiB truncation");
        Require(GraphicsInfo.PhysicalFreeMiB(2048,2048,2017,32)==31,"never overstate available VRAM");
        Require(GraphicsInfo.PhysicalFreeMiB(2048,2048,2048,0)==0,"zero free VRAM is a reading");
        Require(GraphicsInfo.PhysicalFreeMiB(2048,1024,500,524)==null,"capacity mismatch");
        Require(GraphicsInfo.PhysicalFreeMiB(2048,2048,10,2000)==null,"inconsistent VRAM channels");
        Require(GraphicsInfo.PhysicalFreeMiB(2048,2048,double.NaN,2000)==null,"invalid used VRAM");
        Require(GraphicsInfo.PhysicalFreeMiB(2048,2048,100,null)==null,"missing free VRAM");
        GraphicsInfo.AmdMemory(absent,new byte[271]);
        Require(absent.Results.Count==0&&absent.Facts.Count==0,"reject malformed memory, link and driver information");
        GraphicsInfo.ObserveLink(r,1,1);
        GraphicsInfo.ObserveLink(r,3,8);
        GraphicsInfo.ObserveLink(r,4,16);
        GraphicsInfo.ObserveLink(r,2,4);
        Require(r.Results["gpuPciePeakGen"]==3&&r.Results["gpuPciePeakWidth"]==8,"observed link within reported limits");
        GraphicsInfo.BusWidth(r,128);
        Require(r.Results["gpuMemoryBusBits"]==128,"memory bus separate from PCIe");
        GraphicsInfo.ObserveMemory(r,true,2048,0);
        Require(r.Results["gpuVramPeakUsedMiB"]==0,"idle GPU");
        GraphicsInfo.ObserveMemory(r,true,2048,863.1357);
        GraphicsInfo.ObserveMemory(r,true,2048,64);
        Require(r.Results["gpuVramPeakUsedMiB"]==863.14,"dedicated memory peak");
        byte[] adl=new byte[272];
        BitConverter.GetBytes(8L<<30).CopyTo(adl,0);
        BitConverter.GetBytes(224000L).CopyTo(adl,264);
        GraphicsInfo.AmdMemory(r,adl);
        Require(r.Facts["Объём памяти по AMD ADL, МиБ"]=="8192"&&
            r.Facts["Пропускная способность памяти по AMD ADL, МБ/с"]=="224000","ADL byte and decimal bandwidth units");
        data[0x1030]=Encoding.ASCII.GetBytes("cl_nv_device_attribute_query cl_amd_device_attribute_query cl_intel_device_attribute_query\0");
        data[0x4000]=Bytes(2); data[0x4001]=Bytes(1); data[0x4003]=Bytes(32);
        data[0x404a]=Bytes(10); data[0x404b]=Bytes(3); data[0x4043]=Bytes(64);
        data[0x4252]=Bytes(4); data[0x4253]=Bytes(8); data[0x4254]=Bytes(16);
        data[0x101c]=Bytes(2); data[0x101d]=Bytes(128); data[0x101e]=BitConverter.GetBytes(512UL<<10);
        data[0x1024]=Bytes(0);
        Report ReadVendor(uint id) {
            var report=new Report(new Plan("gpu",1200));
            OpenCl.Describe(card with {Vendor=id},report,key=>data.GetValueOrDefault(key,[]));
            return report;
        }
        var nv=ReadVendor(0x10de);
        Require(nv.Facts["NVIDIA Compute Capability"]=="2.1"&&nv.Facts["Потоков в группе Warp NVIDIA"]=="32"
            &&!nv.Facts.ContainsKey("Ширина Wavefront AMD"),"GT 720M OpenCL");
        Require(nv.Facts["Кэш глобальной памяти OpenCL, КиБ"]=="512"&&nv.Facts["Строка кэша OpenCL, байт"]=="128","cache units");
        var amd=ReadVendor(0x1002);
        Require(amd.Facts["Версия AMD GFX IP"]=="10.3"&&amd.Facts["Ширина Wavefront AMD"]=="64"
            &&!amd.Facts.ContainsKey("Секций GPU Intel"),"AMD extensions");
        var intel=ReadVendor(0x8086);
        Require(intel.Facts["Секций GPU Intel"]=="4"&&intel.Facts["Блоков EU в подсекции Intel"]=="16"
            &&!intel.Facts.ContainsKey("NVIDIA Compute Capability"),"Intel extensions");
        data.Remove(0x1030);
        Require(!ReadVendor(0x10de).Facts.ContainsKey("NVIDIA Compute Capability"),"no guessed vendor properties");
        Require(GraphicsInfo.MemoryClass(8)=="Burst Synchronous DRAM (WMI)"&&
            GraphicsInfo.MemoryClass(12)=="SDRAM (WMI)"&&GraphicsInfo.MemoryClass(2)==null,"WMI memory categories");
        var sample=new Report(new Plan("gpu",1200));
        GraphicsInfo.ObserveLink(sample,1,1,"idle");
        GraphicsInfo.ObserveLink(sample,3,8,"render");
        GraphicsInfo.ObserveLink(sample,2,4,"render");
        GraphicsInfo.ObserveLink(sample,4,16);
        Require(sample.Results["gpuPcieIdleGen"]==1&&sample.Results["gpuPcieIdleWidth"]==1&&
            sample.Results["gpuPcieRenderGen"]==3&&sample.Results["gpuPcieRenderWidth"]==8&&
            sample.Results["gpuPciePeakGen"]==4,"separate idle and 3D PCIe readings");
        var m=sample.Results;
        m["gpuShared"]=0;
        m["vramTotalMiB"]=2048;
        void Allocate(int size){
            m["vramBufferMiB"]=size;
            m["vramSegments"]=size/16;
            GraphicsInfo.MemoryCoverage(sample);
        }
        Allocate(1344);
        Require(m["vramCheckedMiB"]==0&&!GraphicsInfo.MemorySufficient(sample),"allocated does not mean verified");
        m["vramRounds"]=24;m["vramInitialRounds"]=12;m["vramWarmRounds"]=12;m["vramErrors"]=0;
        GraphicsInfo.MemoryCoverage(sample);
        Require(m["vramCoveragePct"]==65.62&&m["vramCheckedMiB"]==1344&&
            GraphicsInfo.MemorySufficient(sample),"GT 720M buffer, not cumulative bytes");
        m["vramErrors"]=1;
        Require(!GraphicsInfo.MemorySufficient(sample),"VRAM mismatch");
        m["vramErrors"]=0;
        m["vramWarmRounds"]=11;
        Require(!GraphicsInfo.MemorySufficient(sample),"incomplete warm verification");
        m["vramWarmRounds"]=12;
        Allocate(208);
        Require(!GraphicsInfo.MemorySufficient(sample),"small 208 MiB buffer");
        Allocate(1024);
        Require(GraphicsInfo.MemorySufficient(sample),"50% coverage");
        m.Remove("vramTotalMiB");
        GraphicsInfo.MemoryCoverage(sample);
        Require(!m.ContainsKey("vramCoveragePct")&&!GraphicsInfo.MemorySufficient(sample),"unknown denominator");
        m["gpuShared"]=1;
        Allocate(64);
        Require(!m.ContainsKey("vramCoveragePct")&&!GraphicsInfo.MemorySufficient(sample),"small shared buffer");
        Allocate(128);
        Require(!m.ContainsKey("vramCoveragePct")&&GraphicsInfo.MemorySufficient(sample),"shared memory buffer");
        Console.WriteLine($"{count} GPU inventory and sensor checks passed");
    }
}
