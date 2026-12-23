// The release embeds a fixed list of filenames, sizes and SHA-256 digests.
// Never execute or install unverified files from the user's directory.
using System;
using System.IO;
using System.Security.Cryptography;
using System.Diagnostics;
using System.Reflection;
using System.Security.Principal;
using System.ServiceProcess;
using System.Windows.Forms;
using Microsoft.Win32;

static class Setup {
    const string Name="ByteBridgeHardware";
    const string Label="ByteBridge Hardware";
    static readonly string Root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),Label);
    static readonly string Command="\""+Path.Combine(Root,"ByteBridge.exe")+"\" --hardware-service";
    static string Existing(){
        using(var key=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\"+Name))
            return key==null?null:Convert.ToString(key.GetValue("ImagePath"));
    }
    static void Sc(string args){
        var info=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"sc.exe"),args){
            UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Environment.SystemDirectory};
        using(var sc=Process.Start(info)){
            if(!sc.WaitForExit(15000)||sc.ExitCode!=0)throw new IOException("Windows не выполнила команду управления службой.");
        }
    }
    static void Remove(){
        if(Existing()!=Command||!Directory.Exists(Root)||(File.GetAttributes(Root)&FileAttributes.ReparsePoint)!=0)
            throw new IOException("Не удалось подтвердить путь установки.");
        using(var service=new ServiceController(Name)){
            if(service.Status!=ServiceControllerStatus.Stopped){
                if(service.Status!=ServiceControllerStatus.StopPending)service.Stop();
                service.WaitForStatus(ServiceControllerStatus.Stopped,TimeSpan.FromSeconds(15));
            }
        }
        Sc("delete "+Name);
        // Only files supplied by this installer, no recursive deletion.
        foreach(var entry in Payload())File.Delete(Path.Combine(Root,entry[0]));
        if(Directory.GetFileSystemEntries(Root).Length==0)Directory.Delete(Root,false);
    }
    static System.Collections.Generic.IEnumerable<string[]> Payload(){
        using(var reader=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("HardwareFiles"))){
            string line;
            while((line=reader.ReadLine())!=null){
                var entry=line.Split(' ');
                if(entry.Length!=3||entry[0].Length==0||entry[0].IndexOfAny(Path.GetInvalidFileNameChars())!=-1||
                   entry[0]=="."||entry[0]==".."||entry[2].Length!=64)throw new InvalidDataException();
                yield return entry;
            }
        }
    }
    static void CopyVerified(string source,string destination){
        using(var hash=SHA256.Create()){
            foreach(var entry in Payload()){
                string path=Path.Combine(source,entry[0]);
                if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException();
                // Verify the exact bytes staged in Program Files before registering the service.
                using(var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))
                using(var file=new FileStream(Path.Combine(destination,entry[0]),FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None)){
                    if(input.Length!=long.Parse(entry[1]))throw new InvalidDataException();
                    input.CopyTo(file);
                    file.Position=0;
                    if(!String.Equals(BitConverter.ToString(hash.ComputeHash(file)).Replace("-",""),entry[2],StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Проверка целостности не пройдена. Повторно установите ByteBridge.");
                }
            }
        }
    }
    static void Install(){
        if(Existing()!=null||Directory.Exists(Root)||File.Exists(Root))throw new IOException("Служба или её папка уже существует. Проверьте прежнюю установку.");
        Directory.CreateDirectory(Root);
        bool registered=false;
        try{
            CopyVerified(AppDomain.CurrentDomain.BaseDirectory,Root);
            Sc("create "+Name+" binPath= \""+Command.Replace("\"","\\\"")+"\" start= auto DisplayName= \""+Label+"\"");
            registered=true;
            if(Existing()!=Command)throw new IOException("Не удалось подтвердить команду запуска службы.");
            Sc("description "+Name+" \"Локальное чтение датчиков CPU, памяти, SMART и проверка чтения накопителя для ByteBridge Tester.\"");
            using(var service=new ServiceController(Name)){
                service.Start();
                service.WaitForStatus(ServiceControllerStatus.Running,TimeSpan.FromSeconds(20));
            }
        }catch{
            if(registered&&Existing()==Command)Remove();
            else if(!registered){
                foreach(var item in Payload())File.Delete(Path.Combine(Root,item[0]));
                if(Directory.GetFileSystemEntries(Root).Length==0)Directory.Delete(Root,false);
            }
            throw;
        }
    }
    [STAThread] static int Main(string[] args){
        bool interactive=args.Length==0;
        try{
            if(!new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator))return 5;
            bool remove=interactive?Existing()!=null:args.Length==1&&args[0]=="--remove";
            if(!interactive&&!remove&&(args.Length!=1||args[0]!="--install"))return 2;
            if(interactive&&MessageBox.Show(remove?"Остановить и удалить локальную службу ByteBridge Hardware? Завершите проверки перед удалением.":
                "Установить локальную службу ByteBridge Hardware с автоматическим запуском для чтения датчиков CPU, ОЗУ, SMART и проверки чтения диска? Окно тестера останется без прав администратора.",
                Label,MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return 1223;
            if(remove)Remove();else Install();
            if(interactive)MessageBox.Show(remove?"Служба удалена.":"Служба запущена. Можно открыть тестер обычным способом.",Label);
            return 0;
        }catch(Exception e){
            if(interactive)MessageBox.Show(e.Message,Label,MessageBoxButtons.OK,MessageBoxIcon.Error);
            return e.HResult;
        }
    }
}
