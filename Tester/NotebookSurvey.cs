using System.Management;
using System.Text.Json;

namespace ByteBridge;

sealed class MissingCpuTemperature(bool? pawn=null,string? sensor=null,JsonElement? firmware=null) : Stop("Нет показаний температуры процессора. Доступна проверка без нагрузки.",protection:true){public bool? Pawn {get;}=pawn;public string? Sensor {get;}=sensor;public JsonElement? Firmware {get;}=firmware;}

sealed partial class MainForm {
    // Separate from laptopFile, the seller archive, job tickets and rating pipeline.
    string? surveyText;
    JsonElement? basicPacket;
    PagesJob? basicTarget;
    bool sendingBasic;
    async Task SendBasic(){
        if(sendingBasic||basicTarget==null||basicPacket==null||basicTarget!=launch.Notebook)return;
        Send(new{type="basicSending"});
        sendingBasic=true;
        try{await ReturnLaptop(basicTarget,basicPacket.Value,true);}
        finally{sendingBasic=false;}
    }
    static readonly string[] SurveyLabels=["Экран","Клавиатура","Тачпад","Камера","Микрофон","Динамики","Разъёмы","Wi-Fi","Bluetooth","Петли","Зарядка"];
    static Dictionary<string,string> SurveyWindows(object? header){
        var output=new Dictionary<string,string>();
        const string none="Нет данных";
        const string cim=@"root\cimv2";
        void Read(string name,string query,Func<ManagementObject,string?> format,string scope=cim){
            output[name]=none;
            try{
                using var q=new ManagementObjectSearcher(scope,query);
                q.Options.Timeout=TimeSpan.FromSeconds(2);
                using var rows=q.Get();
                var values=new List<string>();
                bool reported=false;
                foreach(ManagementObject row in rows)using(row){
                    if(name=="Устройства Windows"&&row["ConfigManagerErrorCode"]!=null)reported=true;
                    var text=format(row)?.Trim();
                    if(!string.IsNullOrEmpty(text))values.Add(string.Join(" ",text.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries)));
                    if(values.Count>=12)break;
                }
                if(reported&&values.Count==0)output[name]="Среди полученных статусов нет кодов ошибок";
                if(values.Count>0)output[name]=string.Join(" · ",values);
            }catch(Exception){/* One unavailable provider must not hide the rest. */}
        }
        Read("Ноутбук","SELECT Manufacturer, Model FROM Win32_ComputerSystem",o=>$"{o["Manufacturer"]} {o["Model"]}");
        Read("Плата","SELECT Manufacturer, Product FROM Win32_BaseBoard",o=>$"{o["Manufacturer"]} {o["Product"]}");
        Read("Процессор","SELECT Name FROM Win32_Processor",o=>o["Name"]?.ToString());
        Read("ОЗУ по модулям","SELECT Capacity FROM Win32_PhysicalMemory",o=>o["Capacity"]==null?null:$"{Convert.ToDouble(o["Capacity"])/1073741824:0.#} ГиБ");
        Read("Графика","SELECT Name,ConfigManagerErrorCode FROM Win32_VideoController",o=>$"{o["Name"]} · {(o["ConfigManagerErrorCode"]?.ToString() switch {"0"=>"Windows не сообщает о проблемах",null=>"статус неизвестен",var code=>"ошибка Windows (код "+code+")"})}");
        Read("Накопители","SELECT FriendlyName,HealthStatus FROM MSFT_PhysicalDisk",o=>
            o["FriendlyName"]+" · "+(o["HealthStatus"]?.ToString() switch {"0"=>"Windows не сообщает о проблемах","1"=>"предупреждение Windows","2"=>"Windows сообщает о неисправности",_=>"статус неизвестен"}),@"root\Microsoft\Windows\Storage");
        Read("Устройства Windows","SELECT Name, ConfigManagerErrorCode FROM Win32_PnPEntity WHERE Present=True",o=>
            o["ConfigManagerErrorCode"]?.ToString() is string code&&code!="0"?$"{o["Name"]} (код {code})":null);
        try{
            var info=JsonSerializer.SerializeToElement(header??ReadLaptop(true),Wire.Opt);
            var pct=info.GetProperty("batteries").EnumerateArray().Select(b=>
                Math.Round(100*b.GetProperty("full").GetDouble()/b.GetProperty("design").GetDouble())+"% от исходной ёмкости");
            output["Батарея"]=string.Join(" · ",pct.DefaultIfEmpty(none));
        }catch{output["Батарея"]=none;}
        return output;
    }
    Task<Dictionary<string,string>>? pendingSurvey;
    async Task SurveyNotebook(Dictionary<string,string> manual,bool missing,Dictionary<string,int>? inspectionTests){
        busy=true;
        basicPacket=null;basicTarget=null;
        var started=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        try{
            Send(new{type="surveyStart",missing});
            object? header=null;
            try{header=await Task.Run(()=>ReadLaptop(true)).WaitAsync(TimeSpan.FromSeconds(25));}catch{}
            if(pendingSurvey==null||pendingSurvey.IsCompleted)pendingSurvey=Task.Run(()=>SurveyWindows(header));
            Dictionary<string,string> rows;
            try{rows=await pendingSurvey.WaitAsync(TimeSpan.FromSeconds(24));}
            catch{rows=new(){{"Windows","Нет ответа. Сохранены только результаты осмотра."}};}
            var answers=Laptop.Manual.Select((k,i)=>new{label=SurveyLabels[i],answer=manual[k] switch{"ok"=>"Работает","issue"=>"Есть проблема",_=>"Не проверено"}});
            const string notice="Без оценки BB-2. Процессор, память, видеокарта и диски не проверялись под нагрузкой. Стабильность и охлаждение не проверены. Этот текстовый файл нельзя прикрепить к объявлению.";
            var lines=new List<string>{"ByteBridge · Проверка без нагрузки",DateTime.Now.ToString("dd.MM.yyyy HH:mm"),notice};
            if(missing)lines.Add("Температура процессора недоступна. Для полной проверки восстановите показания датчика и повторите тест.");
            lines.AddRange(rows.Select(pair=>pair.Key+" — "+pair.Value));
            lines.Add("Осмотр со слов пользователя");
            lines.AddRange(answers.Select(v=>v.label+" — "+v.answer));
            if(inspectionTests!=null){
                lines.Add("Взаимодействия в окне тестера. Они не подтверждают исправность устройства.");
                foreach(var (key,count) in inspectionTests){
                    var name=key switch{"colors"=>"Заливок экрана","keys"=>"Разных клавиш","audio"=>"Звуковых каналов","clicks"=>"Кнопок указателя",_=>"Замечено движение указателя"};
                    lines.Add(name+" — "+count);
                }
            }
            surveyText=string.Join(Environment.NewLine,lines);
            string? problem=null;
            if(launch.Notebook is {Buyer:false,History:false} seller){
                try{
                    var info=await Task.Run(()=>ReadLaptop(ticket:seller.Id)).WaitAsync(TimeSpan.FromSeconds(35));
                    // Use only public component names and status. Device error lists may identify peripherals.
                    var inventory=new Dictionary<string,string>();
                    foreach(var name in new[]{"Плата","Процессор","ОЗУ по модулям","Графика","Накопители"}){
                        if(rows.TryGetValue(name,out var value))inventory[name]=value[..Math.Min(value.Length,512)];
                    }
                    var finished=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                    var report=JsonSerializer.SerializeToElement(new{schema="bb-laptop-basic-1",ticket=seller.Id,
                        started,finished,info,manual,inspectionTests,inventory,complete=false,stages=Array.Empty<object>()},Wire.Opt);
                    basicPacket=seller.NotebookPacket(report);basicTarget=seller;
                }catch(Exception e){
                    problem=e is Stop?e.Message:"Не удалось определить экземпляр. Повторите проверку из объявления.";
                }
            }
            var summary=NotebookCard(header??new{},manual,inspectionTests,Array.Empty<object>(),started,"survey",launch.Notebook!=null);
            Send(new{type="surveyDone",text=surveyText,missing,basic=basicPacket.HasValue,problem,summary});
        }finally{busy=false;}
    }
}
