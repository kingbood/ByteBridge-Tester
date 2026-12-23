using System.ComponentModel;
using System.Diagnostics;

namespace ByteBridge;

internal static class HardwareProvision {
    // Called by the installer, newly activated updates and explicit repair only.
    // No URI, job data or externally supplied paths enter the elevated process.
    internal static async Task<int> Ensure(){
        if(HardwareBridge.Configured)return 0;
        var root=AppContext.BaseDirectory;
        string exe=Path.Combine(root,"ByteBridgeHardwareSetup.exe");
        try{
            if(!File.Exists(exe)||(File.GetAttributes(exe)&FileAttributes.ReparsePoint)!=0)return 2;
            using var setup=Process.Start(new ProcessStartInfo(exe,"--install"){
                UseShellExecute=true,Verb="runas",WorkingDirectory=Environment.SystemDirectory
            });
            if(setup==null)return 1603;
            await setup.WaitForExitAsync().ConfigureAwait(false);
            if(setup.ExitCode!=0)return setup.ExitCode;
            return HardwareBridge.Configured?0:1603;
        }catch(Win32Exception error){return error.NativeErrorCode;}
        catch(Exception){return 1603;}
    }

    internal static string? Notice(int code)=>code switch{
        0=>null,
        3010=>"Для завершения установки PawnIO перезагрузите компьютер.",
        1223=>"Настройка датчиков отменена. Некоторые проверки будут недоступны.",
        _=>"Не удалось настроить все датчики. Проверьте подключение к интернету, службу ByteBridge Hardware и драйвер PawnIO. Код "+code+"."
    };
}
