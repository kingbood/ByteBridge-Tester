using System.Text.Json;
using System.Text.RegularExpressions;

namespace ByteBridge;
sealed partial class MainForm {
    static BootRamImport? ReadBootReport(string file){
        try{
            if((File.GetAttributes(file)&(FileAttributes.ReparsePoint|FileAttributes.Directory))!=0)return null;
            using var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read);
            if(stream.Length is <=0 or >=512)return null;
            var bytes=new byte[(int)stream.Length];
            stream.ReadExactly(bytes);
            if(stream.ReadByte()!=-1)return null;
            return BootRamImport.Read(bytes);
        }catch(Exception e)when(e is IOException or UnauthorizedAccessException or JsonException or Stop or FormatException){return null;}
    }
    static List<BootRamImport> RemovableReports(){
        var results=new List<BootRamImport>();
        foreach(var drive in DriveInfo.GetDrives()){
            try{
                if(drive.DriveType!=DriveType.Removable||!drive.IsReady)continue;
                foreach(var file in Directory.EnumerateFiles(drive.RootDirectory.FullName,"BBRAM????.JSON",SearchOption.TopDirectoryOnly).Take(128)){
                    if(!Regex.IsMatch(Path.GetFileName(file),@"^BBRAM\d{4}\.JSON$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant))continue;
                    var r=ReadBootReport(file);
                    if(r!=null&&!results.Any(x=>x.Id==r.Id))results.Add(r);
                }
            }catch(Exception e)when(e is IOException or UnauthorizedAccessException){}
        }
        return results;
    }
    async Task ImportBootRam(bool scan){
        if(scan){
            var reports=await Task.Run(RemovableReports);
            if(!IsDisposed&&LocalOnly&&!busy)Send(new{type="bootRamFiles",reports,scan=true});
            return;
        }
        using var picker=new OpenFileDialog{Title="Результат ByteBridge Memory Test",Filter="ByteBridge Memory Test|BBRAM????.JSON|JSON|*.json",CheckFileExists=true,Multiselect=false,RestoreDirectory=true};
        if(picker.ShowDialog(this)!=DialogResult.OK)return;
        var item=ReadBootReport(picker.FileName);
        Send(new{type="bootRamFiles",reports=item==null?Array.Empty<BootRamImport>():new[]{item},scan=false});
    }
}
