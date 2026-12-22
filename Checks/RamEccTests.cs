using ByteBridge;

static class RamEccTests {
    public static void Run(){
        static void Check(bool ok){
            if(!ok)throw new InvalidOperationException("RAM ECC / memory WHEA classification");
        }
        var r=new Report(new Plan("ram",1800){Level=1});
        foreach(int mode in new[]{3,4,5,6,7}){
            RamEcc.Describe(r,[(3,mode),(3,mode),(4,5)]);
            Check(r.Results["ramEccMode"]==mode&&r.Facts.Count==0);
        }
        foreach(int mode in new[]{0,1,2,8,255}){
            r.Results["ramEccMode"]=5;
            RamEcc.Describe(r,[(3,mode)]);
            Check(!r.Results.ContainsKey("ramEccMode")&&r.Missing.Count>0);
        }
        RamEcc.Describe(r,[(3,5),(3,3)]);
        Check(!r.Results.ContainsKey("ramEccMode"));
        RamEcc.Describe(r,[(4,6)]);
        Check(!r.Results.ContainsKey("ramEccMode"));
        r.Results[RamEcc.Corrected]=0;
        r.Results[RamEcc.Uncorrected]=0;
        RamEcc.Describe(r,[]);
        Check(!r.Results.ContainsKey(RamEcc.Corrected)&&!r.Results.ContainsKey(RamEcc.Uncorrected));
        foreach(int id in new[]{23,47})Check(RamEcc.EventMetric(RamEcc.Logger,id,3)==RamEcc.Corrected);
        foreach(int id in new[]{22,46})Check(RamEcc.EventMetric(RamEcc.Logger,id,2)==RamEcc.Uncorrected);
        foreach(int id in new[]{1,2,17,18,19,20,48,49})
            Check(RamEcc.EventMetric(RamEcc.Logger,id,2)==null&&RamEcc.EventMetric(RamEcc.Logger,id,3)==null);
        Check(RamEcc.EventMetric(null,46,2)==null&&RamEcc.EventMetric(Guid.Empty,23,3)==null);
        Check(RamEcc.EventMetric(RamEcc.Logger,47,null)==null&&RamEcc.EventMetric(RamEcc.Logger,22,3)==null);
        Console.WriteLine("RAM SMBIOS correction modes and memory-specific WHEA metadata passed");
    }
}
