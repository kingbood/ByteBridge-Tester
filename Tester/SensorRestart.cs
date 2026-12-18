using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;

namespace ByteBridge;

sealed partial class MainForm {
    sealed record SensorState(string? Job,string? Browser,Dictionary<string,string> Manual,long Time);
    string? restartKey;
    Dictionary<string,string>? restartManual;
    bool adminOffered;

    internal static void OpenSensorRestart(string key){
        if(!Guid.TryParseExact(key,"N",out _)||!SensorAccess.Elevated())return;
        var state=ProgressStore.Read<SensorState>("sensor/"+key);
        if(state==null||DateTimeOffset.UtcNow.ToUnixTimeSeconds()-state.Time is <0 or >180)return;
        var start=state.Job==null?new Launch(null,null):Launch.Parse([state.Job]);
        if(state.Job!=null&&(Slots.Portable||start.Notebook is not {Buyer:false,History:false}))return;
        using var form=new MainForm(start){restartKey=key,restartManual=state.Manual,
            sourceBrowser=state.Browser,resumeKind="laptop"};
        Application.Run(form);
    }
    bool SignalRestart(){
        if(restartKey==null)return true;
        try{
            using var ready=EventWaitHandle.OpenExisting(@"Local\BB.Sensor."+restartKey);
            return ready.Set();
        }catch{return false;}
    }
    async Task RestartForSensors(JsonElement message){
        void Error(string reason)=>Send(new{type="sensorRestartError",reason});
        if(!adminOffered||!initialized||busy||booting||checking||!LocalOnly||submitted||
            launch.Notebook is {Buyer:true} or {History:true}||SensorAccess.Check(HasPawn())!="denied"){
            Error("Повторите проверку датчика. Доступ мог измениться.");return;
        }
        var manual=Laptop.ReadChecks(message.GetProperty("manual"));
        var key=Guid.NewGuid().ToString("N");
        busy=true;
        try{
            var data=new SensorState(launch.Notebook?.SellerLaunch(),sourceBrowser,manual,DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            if(!ProgressStore.Write("sensor/"+key,data))throw new IOException();
            using var ready=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\BB.Sensor."+key);
            // Pass only a random, short-lived handle. No listing URL or key in process arguments.
            using var child=Process.Start(new ProcessStartInfo(Environment.ProcessPath!,"--sensor-restart "+key){
                WorkingDirectory=AppContext.BaseDirectory,UseShellExecute=true,Verb="runas"
            })??throw new InvalidOperationException();
            for(int i=0;i<180&&!IsDisposed;i++){
                if(ready.WaitOne(0)){Close();return;}
                if(child.HasExited)break;
                await Task.Delay(250);
            }
            Error("Не удалось открыть тестер с правами администратора. Используйте ту же учётную запись Windows. Текущее окно сохранено.");
        }catch(Win32Exception ex) when(ex.NativeErrorCode==1223){
            Error("Перезапуск отменён. Можно продолжить без нагрузки.");
        }catch{Error("Не удалось перезапустить тестер. Текущее окно сохранено.");}
        finally{ProgressStore.Clear("sensor/"+key);busy=false;}
    }
}
