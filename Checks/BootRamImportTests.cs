using ByteBridge;
using System.Text;
static class BootRamImportTests {
    public static void Run(){
        string report="""{"schema":"bytebridge.bootram.v1","state":"completed","pageBytes":4096,"availablePages":1048576,"targetPages":943616,"allocatedPages":943300,"verifiedPages":943300,"fullPages":943300,"patternsCompleted":12,"patternsTotal":12,"errors":0}""";
        BootRamImport Parse(string s)=>BootRamImport.Read(Encoding.ASCII.GetBytes(s));
        var parsed=Parse(report);
        if(parsed.FullPages!=943300||parsed.Errors!=0)throw new Exception("UEFI completed");
        string partial=report.Replace("completed","cancelled").Replace("fullPages\":943300","fullPages\":0").Replace("Completed\":12","Completed\":4");
        if(Parse(partial).FullPages!=0)throw new Exception("Cancelled");
        string fault=partial.Replace("cancelled","mismatch").Replace("errors\":0","errors\":1,\"faultAddress\":\"0x0000000000100000\",\"expected\":\"0x0000000000000000\",\"actual\":\"0x0000000000000001\"");
        if(Parse(fault).Errors!=1)throw new Exception("UEFI fault");
        foreach(var s in new[]{report.Replace("completed","cancelled"),report.Replace("943616","943617"),
            report.Replace("943300","999999"),report.Replace("4096","8192"),report.Replace("errors\":0","errors\":0,\"errors\":1"),
            fault.Replace("00000001\"","00000000\""),fault.Replace("00100000","00000000"),partial.Replace("Completed\":4","Completed\":3"),
            report+new string(' ',512)}){
            try{Parse(s);throw new Exception("Unexpected UEFI acceptance");}catch(Stop){}
        }
        Console.WriteLine("UEFI offline reports validated");
    }
}
