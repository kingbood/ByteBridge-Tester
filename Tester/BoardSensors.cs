using System.Diagnostics;
using System.Globalization;
using System.Management;

namespace ByteBridge;

// Local display only. Never feed an ambient zone, an OEM value or a third-party
// WMI publication into the thermal watchdog, a verdict or an identity. All
// queries have fixed local scopes. No methods, ports, EC, services or drivers.
internal sealed class BoardSensors {
    enum Source { Zones,Acpi,Dell,Hp,Cim,Libre,Open }
    sealed record Sample(BoardReading Reading,long FileTime);
    sealed record Batch(long Started,Sample[] Items);
    sealed class Provider(Source kind,string scope,string query,string name) {
        public readonly Source Kind=kind;
        public readonly string Scope=scope,Query=query,Name=name;
        public readonly Dictionary<string,int> Keys=new(StringComparer.OrdinalIgnoreCase);
        public long RetryAt;
        public volatile Batch? Latest;
    }

    readonly Provider[] providers=[
        new(Source.Zones,@"root\cimv2","SELECT * FROM Win32_PerfRawData_Counters_ThermalZoneInformation","Тепловые зоны ACPI"),
        new(Source.Acpi,@"root\wmi","SELECT InstanceName,Active,CurrentTemperature FROM MSAcpi_ThermalZoneTemperature","ACPI"),
        new(Source.Dell,@"root\dcim\sysman","SELECT * FROM DCIM_NumericSensor","Dell"),
        new(Source.Hp,@"root\HPQ","SELECT * FROM HP_NumericSensor","HP"),
        new(Source.Cim,@"root\cimv2","SELECT * FROM CIM_NumericSensor","Windows CIM"),
        new(Source.Libre,@"root\LibreHardwareMonitor","SELECT Identifier,Parent,SensorType,Name,Value FROM Sensor","LibreHardwareMonitor"),
        new(Source.Open,@"root\OpenHardwareMonitor","SELECT Identifier,Parent,SensorType,Name,Value FROM Sensor","Open Hardware Monitor")
    ];
    Task? pending;
    long next;

    // WMI can hang in Connect even with a query timeout. Do not block a live
    // inspector or queue new work behind a stuck provider. The enclosing child
    // process remains the hard lifetime boundary for these background reads.
    public BoardReading[] Poll(){
        long now=Environment.TickCount64;
        if(now>=next&&pending is not {IsCompleted:false}){
            next=now+4000;
            pending=Task.Run(()=>Refresh(long.MaxValue));
        }
        return Current();
    }

    public static BoardReading[] Snapshot(int timeoutMs=1500){
        if(!OperatingSystem.IsWindows()||timeoutMs<=0)return [];
        int limit=Math.Min(timeoutMs,3000);
        var sensors=new BoardSensors();
        long deadline=Environment.TickCount64+limit;
        var job=Task.Run(()=>sensors.Refresh(deadline));
        try {job.Wait(limit);} catch(AggregateException){return [];}
        return sensors.Current();
    }

    // Bound the optional fallback to the worker. No ACPI value enters ProcessorMonitor.
    internal static object[] FirmwareTemperatures(){
        var sensors=new BoardSensors();
        long deadline=Environment.TickCount64+1800;
        var job=Task.Run(()=>sensors.Refresh(deadline,true));
        try{job.Wait(1800);}catch(AggregateException){return [];}
        return sensors.Current().Where(r=>r.Unit=="°C").OrderByDescending(r=>r.Label.StartsWith("CPU · "))
            .Take(8).Select(r=>(object)new{cpuLabel=r.Label.StartsWith("CPU · "),celsius=Math.Round(r.Value,1)}).ToArray();
    }

    BoardReading[] Current(){
        long now=DateTime.UtcNow.ToFileTimeUtc();
        var rows=new List<BoardReading>();
        bool zones=false,libre=false;
        foreach(var p in providers){
            if((p.Kind==Source.Acpi&&zones)||(p.Kind==Source.Open&&libre))continue;
            var batch=p.Latest;
            if(batch==null||Stopwatch.GetElapsedTime(batch.Started)>TimeSpan.FromSeconds(6))continue;
            foreach(var item in batch.Items){
                if(item.Reading.Timestamped&&!Inventory.ZoneTimestampValid(item.FileTime,now))continue;
                rows.Add(item.Reading);
                if(p.Kind==Source.Zones)zones=true;
                if(p.Kind==Source.Libre)libre=true;
                if(rows.Count>=48)return rows.ToArray();
            }
        }
        return rows.ToArray();
    }

    void Refresh(long deadline,bool firmwareOnly=false){
        bool zones=false,libre=false;
        foreach(var p in providers){
            if(firmwareOnly&&p.Kind is not (Source.Acpi or Source.Zones))continue;
            long now=Environment.TickCount64;
            if(now>=deadline)return;
            if(now<p.RetryAt||(p.Kind==Source.Acpi&&zones)||(p.Kind==Source.Open&&libre))continue;
            long started=Stopwatch.GetTimestamp();
            try {
                using var search=new ManagementObjectSearcher(p.Scope,p.Query);
                search.Options.Timeout=TimeSpan.FromSeconds(1);
                search.Options.ReturnImmediately=true;
                search.Options.Rewindable=false;
                using var result=search.Get();
                var samples=new List<Sample>();
                int inspected=0;
                foreach(ManagementObject row in result)using(row){
                    if(++inspected>512||Environment.TickCount64>=deadline)break;
                    if(Parse(p,row) is { } sample)samples.Add(sample);
                }
                // Refuse ambiguous identities instead of taking the last value.
                var unique=samples.GroupBy(s=>s.Reading.Id).Where(g=>g.Count()==1).Select(g=>g.First()).ToArray();
                if(unique.Length>0&&Stopwatch.GetElapsedTime(started)<TimeSpan.FromSeconds(4)){
                    p.Latest=new(started,unique);
                    if(p.Kind==Source.Zones)zones=true;
                    if(p.Kind==Source.Libre)libre=true;
                    continue;
                }
            } catch(Exception){/* Optional namespace, inaccessible provider or disconnected device. */}
            p.Latest=null;
            p.RetryAt=Environment.TickCount64+60000;
        }
    }

    static Sample? Parse(Provider provider,ManagementObject row){
        var fields=new Dictionary<string,PropertyData>(StringComparer.OrdinalIgnoreCase);
        foreach(PropertyData property in row.Properties)fields[property.Name]=property;
        object? Field(string key)=>fields.GetValueOrDefault(key)?.Value;
        string Text(string key)=>Inventory.Clean(Field(key)?.ToString());
        long? Integer(string key)=>long.TryParse(Text(key),NumberStyles.Integer,CultureInfo.InvariantCulture,out long n)?n:null;
        Sample? Make(string key,string label,string unit,double value,long timestamp=0){
            if(key.Length==0||!Inventory.BoardValueValid(unit,value))return null;
            if(!provider.Keys.TryGetValue(key,out int index)){
                if(provider.Keys.Count>=24)return null;
                provider.Keys.Add(key,index=provider.Keys.Count+1);
            }
            // Instance names and device IDs may identify the PC. Never emit them.
            if((provider.Kind is Source.Zones or Source.Acpi)&&Inventory.ProcessorZoneLabel(key))label="CPU · зона "+index;
            if(label.Length==0)label=(unit switch {"°C"=>"Зона","В"=>"Напряжение",_=>"Вентилятор"})+" "+index;
            bool timed=timestamp>0;
            string source=timed?provider.Name:provider.Name+" · WMI · справочно";
            return new(new($"board-{provider.Kind}-{index}",source,label,unit,value,timed),timestamp);
        }
        switch(provider.Kind){
            case Source.Zones:{
                string name=Text("Name");
                if(name=="_Total")return null;
                long stamp=Integer("Timestamp_Sys100NS")??0;
                double? c=Inventory.ZoneTemperature((ulong)(Integer("Temperature")??0),
                    (ulong)(Integer("HighPrecisionTemperature")??0),stamp,DateTime.UtcNow.ToFileTimeUtc());
                return c.HasValue?Make(name,"","°C",c.Value,stamp):null;
            }
            case Source.Acpi:{
                if(Field("Active") is not true||Integer("CurrentTemperature") is not long raw)return null;
                return Make(Text("InstanceName"),"","°C",Math.Round(raw/10d-273.15,2));
            }
            case Source.Libre or Source.Open:{
                // These programs must already be publishing board channels.
                // Neither a control setting nor an unknown zero is an RPM.
                if(!double.TryParse(Convert.ToString(Field("Value"),CultureInfo.InvariantCulture),
                    NumberStyles.Float,CultureInfo.InvariantCulture,out var number))return null;
                var unit=Inventory.PublishedBoardUnit(Text("Parent"),Text("SensorType"),number);
                return unit!=null?Make(Text("Identifier"),Text("Name"),unit,number):null;
            }
            default:{
                if(Integer("EnabledState") is 3 or 4 or 6 or 9 or 10)return null;
                if(Integer("SensorType") is not long type||Integer("BaseUnits") is not long units||
                   Integer("UnitModifier") is not long modifier||Integer("CurrentReading") is not long current)return null;
                var reading=Inventory.CimSensor(checked((int)type),checked((int)units),checked((int)modifier),
                    checked((int)(Integer("RateUnits")??0)),current);
                if(!reading.HasValue)return null;
                string name=Text("ElementName");
                return Make(Text("DeviceID"),name.Length>0?name:Text("Name"),reading.Value.Unit,reading.Value.Value);
            }
        }
    }
}
