using System.Globalization;

namespace ByteBridge;

public sealed record BoardReading(string Id,string Source,string Label,string Unit,double Value,bool Timestamped);

public static class BoardSensorReport {
    const string Title="Датчики платы";
    static readonly (string Unit,string Name)[] Channels=[
        ("°C","Температура"), ("об/мин","Вентилятор"), ("В","Напряжение")
    ];
    public static bool IsReading(string key)=>key==Title||key.StartsWith(Title+" · ",StringComparison.Ordinal);

    // Sensor labels may contain user-defined names. Gate the actual read, not
    // just the display, and never put them into identity fields or counters.
    public static void Collect(Report report,Func<BoardReading[]> snapshot) {
        if(report.Plan.Kind!="mb"||!(report.Plan.Scenario||report.Plan.LocalSensors))return;
        var readings=snapshot()
            .Where(s=>Inventory.BoardValueValid(s.Unit,s.Value))
            .Select(s=>s with {Source=Inventory.Clean(s.Source),Label=Inventory.Clean(s.Label)})
            .Where(s=>s.Source.Length>0&&s.Label.Length>0&&!string.IsNullOrWhiteSpace(s.Id))
            .DistinctBy(s=>(s.Source,s.Id,s.Unit))
            .ToArray();
        if(readings.Length==0) {
            report.Field(Title,"Нет доступных показаний. По этим данным нельзя оценить состояние платы.");
            report.Miss("Показания датчиков платы");
            return;
        }
        int timed=readings.Count(s=>s.Timestamped);
        bool zones=readings.Any(s=>s.Source.Contains("ACPI",StringComparison.OrdinalIgnoreCase));
        report.Field(Title,$"Разовый опрос без нагрузки. Каналов с показаниями — {readings.Length}. "+
            (timed==0?"Время измерений неизвестно.":$"С отметкой времени — {timed}.")+
            (zones?" Тепловая зона ACPI может относиться к другому компоненту.":"")+
            " Эти данные не влияют на оценку.");
        var ru=CultureInfo.GetCultureInfo("ru-RU");
        foreach(var (unit,name) in Channels) {
            int n=0;
            foreach(var reading in readings.Where(s=>s.Unit==unit)) {
                string value=reading.Value.ToString("0.###",ru);
                string note=reading.Timestamped?"":" · время замера неизвестно";
                report.Field($"{Title} · {name} {++n}",$"{value} {unit} · {reading.Label} · {reading.Source}{note}");
            }
            if(n==0)report.Miss($"{Title} · {name}");
        }
    }
}
