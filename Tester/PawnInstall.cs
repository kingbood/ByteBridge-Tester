using System.ComponentModel;
using System.Diagnostics;
using System.Net.Http;
using System.Security.Cryptography;

namespace ByteBridge;

sealed partial class MainForm {
    bool pawnOffered;
    void SensorHelp(bool? pawn,string? sensor,System.Text.Json.JsonElement? firmware){
        string access=sensor=="legacyAmd"?"legacyAmd":SensorAccess.Check(pawn);
        pawnOffered=access=="missing";
        adminOffered=access=="denied";
        Send(new{type="cpuUnavailable",pawn,access,sensor,firmware,legacyHelp=sensor=="legacyAmd"?LegacyAmdReference.Help():null});
    }
    static bool? HasPawn(){
        try{return LibreHardwareMonitor.PawnIo.PawnIo.IsInstalled;}catch{return null;}
    }
    async Task InstallPawn(){
        void Notify(string state,string message){
            if(!IsDisposed&&!updateCancel.IsCancellationRequested)Send(new{type="pawnInstall",state,message});
        }
        if(!pawnOffered||!LocalOnly||!initialized||busy||checking||booting||submitted||launch.Notebook?.Buyer==true){
            Notify("retry","Дождитесь окончания проверки и повторите попытку.");return;
        }
        busy=true;
        DirectoryInfo? folder=null;
        string? file=null;
        var cancel=updateCancel.Token;
        try{
            if(HasPawn()!=false){
                pawnOffered=false;
                Notify("check","Установка не требуется или статус изменился. Проверьте датчик ещё раз.");return;
            }
            if(!await DrainInspector()){Notify("retry","Закройте мониторинг и повторите попытку.");return;}
            Notify("working","Скачиваем PawnIO 2.2.0 с GitHub…");
            folder=Directory.CreateTempSubdirectory("ByteBridge-PawnIO-");
            file=Path.Combine(folder.FullName,"PawnIO_setup.exe");
            await PawnPackage.Download(file,cancel);
            Notify("working","Проверяем файл и цифровую подпись Windows…");
            using var locked=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read);
            await Task.Run(()=>PawnPackage.Verify(locked),cancel);
            cancel.ThrowIfCancellationRequested();
            Notify("working","Подтвердите установку PawnIO в окне Windows. Дождитесь завершения.");
            // Standard signed edition only. Never allow WebView-supplied paths or switches.
            using var setup=Process.Start(new ProcessStartInfo(file,"-install -silent"){
                UseShellExecute=true,Verb="runas",WorkingDirectory=folder.FullName
            })??throw new InvalidOperationException();
            await setup.WaitForExitAsync();
            if(setup.ExitCode==3010){
                pawnOffered=false;
                Notify("restart","Драйвер установлен. Сохраните работу и перезагрузите ноутбук, затем откройте тестер.");return;
            }
            if(setup.ExitCode!=0){
                Notify("retry","Не удалось установить PawnIO. Код Windows "+setup.ExitCode+". Можно продолжить без нагрузки.");return;
            }
            pawnOffered=false;
            Notify("done","Установка завершена. Проверяем датчик без нагрузки…");
        }catch(Win32Exception ex) when(ex.NativeErrorCode==1223){
            Notify("retry","Установка отменена. Можно повторить попытку или продолжить без нагрузки.");
        }catch(Exception ex) when(ex is InvalidDataException or CryptographicException){
            Notify("retry","Не удалось подтвердить подлинность файла. Установщик не запущен. Проверьте дату и подключение к интернету.");
        }catch(Exception ex) when(ex is OperationCanceledException or HttpRequestException){
            Notify("retry","Не удалось скачать драйвер. Проверьте подключение к интернету и повторите попытку.");
        }catch(Exception){
            Notify("retry","Windows не смогла завершить установку. Проверьте права администратора. Не отключайте защиту Windows.");
        }finally{
            busy=false;
            try{if(file!=null)File.Delete(file);folder?.Delete();}catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }
}
