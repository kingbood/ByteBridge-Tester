using Microsoft.Win32;
using System.Diagnostics;

namespace ByteBridge;

internal static partial class Slots {
    const string CommandKey=@"Software\Classes\bytebridge\shell\open\command";
    static string Command(string exe)=>$"\"{exe}\" \"%1\"";

    // Installers through 1.4.5 parse URLs before checking the active version.
    // Repair only our own HKCU registration after the signed update is committed.
    public static bool RepairProtocol(){
        if(Portable||!InSlot||Here.Name!=Read(Active))return true;
        try{
            var launcher=Path.Combine(BaseDir,"ByteBridge.exe");
            var version=FileVersionInfo.GetVersionInfo(launcher);
            if(new Version(version.FileMajorPart,version.FileMinorPart,version.FileBuildPart)>=new Version(1,4,6))return true;
            using var key=Registry.CurrentUser.OpenSubKey(CommandKey,true);
            if(key?.GetValue(null) is not string command)return false;
            var target=Command(Path.Combine(Here.FullName,"ByteBridge.exe"));
            if(command.Equals(target,StringComparison.OrdinalIgnoreCase))return true;
            var previous=Read(Previous);
            if(!command.Equals(Command(launcher),StringComparison.OrdinalIgnoreCase)&&
               !(Guid.TryParseExact(previous,"N",out _)&&command.Equals(Command(Path.Combine(FileAt(previous),"ByteBridge.exe")),StringComparison.OrdinalIgnoreCase)))return false;
            if(Here.Name!=Read(Active))return true;
            key.SetValue("",target,RegistryValueKind.String);
            return true;
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException or System.Security.SecurityException){return false;}
    }

    // A shell invocation of a migrated handler must still validate the signed
    // active slot. The verified child carries the ordinary Ready/Go handshake.
    public static bool RouteProtocol(string[] args){
        if(Portable||Token!=null||args is not [string uri]||uri.Length>240||
            !uri.StartsWith("bytebridge://",StringComparison.Ordinal))return false;
        var active=Read(Active);
        if(active=="")return false;
        try{
            if(LaunchSlot(active,false))return true;
        }catch(Exception e) when(e is not OutOfMemoryException){}
        // A bad URI must never change the active or previous pointer.
        throw new ArgumentException();
    }
}
