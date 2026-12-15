using ByteBridge;

static class BoardReportTests {
    public static void Run() {
        const string title="Датчики платы";
        static void Check(bool ok,string name) {
            if(!ok)throw new Exception("Board report: "+name);
        }
        var standard=new Plan("mb",0);
        var scenario=standard with {Scenario=true};
        var local=standard with {LocalSensors=true};
        Check(local.Valid()&&scenario.Valid()&&!(scenario with {LocalSensors=true}).Valid()&&
            !(new Plan("gpu",1200){LocalSensors=true}).Valid(),"local board plans only");
        foreach(var plan in new[]{standard,new Plan("gpu",1200){Scenario=true}}) {
            var report=new Report(plan);
            BoardSensorReport.Collect(report,()=>throw new Exception("Unexpected local sensor access"));
            Check(report.Facts.Count==0&&report.Missing.Count==0,"no site or non-board fields");
        }

        var temp=new BoardReading("private-id","WMI","Board","°C",41.5,false);
        var missing=new Report(scenario);
        BoardSensorReport.Collect(missing,()=>[
            temp with {Value=double.NaN},temp with {Unit="MHz"},
            temp with {Label="\0invalid"},temp with {Unit="об/мин",Value=0}
        ]);
        Check(missing.Facts.Count==1&&missing.Facts[title].Contains("Нет доступных показаний")&&
            missing.Missing.Count==1,"unavailable, no placeholder zeroes");

        foreach(var plan in new[]{local,scenario}) {
            var report=new Report(plan);
            report.Results["pnpGroupErrors"]=0;
            BoardSensorReport.Collect(report,()=>[
                temp,temp,temp with {Id="second",Value=46},
                new("fan","Monitor","Fan 1","об/мин",1200,true),
                new("rail","Monitor","+12 V","В",11.982,true)
            ]);
            Check(report.Facts.Count==5&&report.Missing.Count==0,"deduplicate by sensor, not by label");
            Check(report.Facts[title+" · Температура 1"].Contains("41,5 °C · Board · WMI · время замера неизвестно"),"untimed source");
            Check(report.Facts[title+" · Вентилятор 1"]=="1200 об/мин · Fan 1 · Monitor","fan sample");
            Check(report.Facts[title+" · Напряжение 1"].StartsWith("11,982 В"),"rail precision");
            Check(!Wire.Json(report).Contains("private-id")&&report.Results.Count==1&&report.Samples.Count==0&&
                report.Errors==0&&report.Passes==0,"no IDs, grading, or PnP changes");
        }
        var partial=new Report(local);
        BoardSensorReport.Collect(partial,()=>[temp with {Source="ACPI · WMI · справочно",Label="Зона 1"}]);
        Check(partial.Facts[title].Contains("Время измерений неизвестно")&&partial.Missing.Count==2&&
            partial.Facts[title].Contains("другому компоненту"),"partial coverage and ACPI ambiguity");
        string? Configuration(Plan plan,double c,string bios="1.0") {
            var report=new Report(plan){Model="Example"};
            report.Field("BIOS",bios);
            BoardSensorReport.Collect(report,()=>[temp with {Value=c}]);
            report.Finish("completed","");
            return report.Configuration;
        }
        var baseline=Configuration(standard,0);
        Check(baseline!=null&&baseline==Configuration(local,53)&&baseline==Configuration(scenario,39)&&
            baseline==Configuration(local,0)&&baseline!=Configuration(local,53,"2.0"),"readings cannot change board identity");
        Console.WriteLine("Local board snapshot, privacy, unavailable channels and untimed readings passed");
    }
}
