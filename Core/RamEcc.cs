namespace ByteBridge;

// Firmware reports the correction method of a physical array, not whether
// a specific DIMM corrected any errors. This is not a live controller test.
public static class RamEcc {
    public static readonly Guid Logger=new("c26c4f3c-3f66-4e99-8f8a-39405cfed220");
    public const string Corrected="ramWheaCorrected",Uncorrected="ramWheaUncorrected";
    public static void Describe(Report report,IEnumerable<(long Use,long Correction)> arrays) {
        // A resumed job must not inherit observations that can no longer be read.
        report.Results.Remove("ramEccMode");
        report.Results.Remove(Corrected);
        report.Results.Remove(Uncorrected);
        // SMBIOS Type 16, Use 3 = system memory. Exclude video/cache arrays.
        var modes=arrays.Where(a=>a.Use==3).Select(a=>a.Correction).Distinct().ToArray();
        if(modes.Length==1&&modes[0] is >=3 and <=7)report.Results["ramEccMode"]=modes[0];
        else report.Miss(modes.Length>1?"Единый режим коррекции ОЗУ по SMBIOS":"Режим коррекции ОЗУ по SMBIOS");
    }

    // Only the explicit memory templates of Microsoft-Windows-WHEA-Logger.
    // CPU machine checks, PCIe errors and generic CPERs stay in wheaEvents.
    public static string? EventMetric(Guid? provider,int id,byte? level)=>provider==Logger?(id,level) switch {
        (23 or 47,3)=>Corrected,
        (22 or 46,2)=>Uncorrected,
        _=>null
    }:null;
}
