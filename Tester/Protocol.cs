using Microsoft.Win32;
using System.Diagnostics;

namespace ByteBridge;

internal static partial class Slots {
    const string CommandKey=@"Software\Classes\bytebridge\shell\open\command";
    static string Command(string exe)=>$"\"{exe}\" \"%1\"";

    // A registry value can outlive a slot (skipped update, reinstall, or a
    // locked key during activation). Match only our exact command and directory.
    static bool OwnedCommand(string command,string launcher){
        if(command.Equals(Command(launcher),StringComparison.OrdinalIgnoreCase))return true;
        string prefix="\""+Root+Path.DirectorySeparatorChar;
        if(!command.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)||command.Length<prefix.Length+32)return false;
        string slot=command.Substring(prefix.Length,32);
        return Guid.TryParseExact(slot,"N",out _)&&
            command.Equals(Command(Path.Combine(FileAt(slot),"ByteBridge.exe")),StringComparison.OrdinalIgnoreCase);
    }
    const string ProtocolKey=@"Software\Classes\bytebridge";
    const string UninstallKey=@"Software\Microsoft\Windows\CurrentVersion\Uninstall\ByteBridgeTester";
    public static bool RepairProtocol(){
        if(Portable||InSlot&&Here.Name!=Read(Active))return true;
        try{
            string launcher=Path.Combine(BaseDir,"ByteBridge.exe");
            var version=FileVersionInfo.GetVersionInfo(launcher);
            bool legacy=new Version(version.FileMajorPart,version.FileMinorPart,version.FileBuildPart)<new Version(1,4,6);
            // Legacy launchers parse the URI before dispatch. Modern launchers
            // stay put even as the signed active slot changes.
            string target=Command(legacy&&InSlot?Path.Combine(Here.FullName,"ByteBridge.exe"):launcher);
            using var registration=Registry.CurrentUser.OpenSubKey(CommandKey);
            var prior=registration?.GetValue(null,null,RegistryValueOptions.DoNotExpandEnvironmentNames);
            if(prior is string cmd&&cmd.Length>0){
                if(!OwnedCommand(cmd,launcher))return false;
            }else{
                // Only a recognized per-user installation may recreate a missing key.
                using var install=Registry.CurrentUser.OpenSubKey(UninstallKey);
                if(prior is not (null or "")||!string.Equals(install?.GetValue("UninstallString") as string,
                   "\""+Path.Combine(BaseDir,"Uninstall.exe")+"\"",StringComparison.OrdinalIgnoreCase)||
                   !File.Exists(Path.Combine(BaseDir,"Uninstall.exe")))return false;
            }
            using var current=Registry.CurrentUser.OpenSubKey(ProtocolKey);
            if(target.Equals(prior as string,StringComparison.OrdinalIgnoreCase)&&current?.GetValue("URL Protocol") is string)return true;
            if(InSlot&&Here.Name!=Read(Active))return true;
            using var root=Registry.CurrentUser.CreateSubKey(ProtocolKey);
            using var key=root.CreateSubKey(@"shell\open\command");
            if(!Equals(key.GetValue(null,null,RegistryValueOptions.DoNotExpandEnvironmentNames),prior))return false;
            if(root.GetValue(null)==null)root.SetValue("","URL:ByteBridge Hardware Tester");
            root.SetValue("URL Protocol","");
            key.SetValue("",target,RegistryValueKind.String);
            return true;
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException or System.Security.SecurityException){return false;}
    }

    // A previous launcher can point straight into bb-versions. Keep that
    // slot until Windows actually points elsewhere, even if repair failed.
    static string? RegisteredCommand(){
        try{
            using var registration=Registry.CurrentUser.OpenSubKey(CommandKey);
            return registration?.GetValue(null) as string??"";
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException or System.Security.SecurityException){return null;}
    }

    // Route before parsing so an old launcher can delegate newer URI formats.
    // If the slot is missing, older than the installer or fails verification,
    // the installed copy can still validate this exact job and check for updates.
    public static bool RouteProtocol(string[] args,out bool useInstaller){
        useInstaller=false;
        if(Portable||Token!=null||args is not [string uri]||uri.Length>240||
            !uri.StartsWith("bytebridge://",StringComparison.Ordinal))return false;
        var active=Read(Active);
        if(active=="")return false;
        try{
            if(LaunchSlot(active,false))return true;
        }catch(Exception e) when(e is not OutOfMemoryException){}
        // Never start an unverified slot, retry the same child, or roll back
        // active/previous on the strength of an external URL. Main parses next.
        if(InSlot)throw new ArgumentException();
        useInstaller=true;
        return false;
    }
}
