using DiskInfoToolkit;
using DiskInfoToolkit.Enums.Interop;
using DiskInfoToolkit.Interop.Enums;
using Microsoft.Win32.SafeHandles;

namespace ByteBridge;

// One instance per selected disk and worker. Attribute thresholds are
// discovery metadata only. Every reported reading comes from this poll.
internal sealed class SmartSession : IDisposable {
    readonly Storage disk;
    readonly bool ssd,ata;
    readonly Dictionary<string,double> results;
    readonly SmartDevice device;
    readonly AtaThresholds? thresholds;
    int source;
    bool? predictionSupported;
    bool good;
    Stop? pending;
    public string Status {get;private set;}="Unknown";
    public SmartSession(Storage disk,bool ssd,Dictionary<string,double> results,Action<string> miss) {
        this.disk=disk;
        this.ssd=ssd;
        this.results=results;
        device=new SmartDevice(disk.DriveNumber,disk.TotalSize,disk.SerialNumber);
        try {
            ata=!disk.IsNVMe&&device.IsAta&&disk.BusType is StorageBusType.BusTypeSata or StorageBusType.BusTypeAta;
            if(device.Binding==1)miss("Серийный номер не удалось сверить с Windows. Проверены номер, тип шины и объём диска.");
            if(ata) {
                thresholds=new AtaThresholds(disk.Smart.SmartAttributes.Where(a=>a!=null)
                    .Select(a=>(a.Attribute.ID,a.Attribute.Threshold)));
                if(thresholds.Count>0)results["ataThresholdCount"]=thresholds.Count;
            }
        } catch {device.Dispose();throw;}
    }
    public void VerifyHandle(SafeFileHandle h)=>device.VerifyHandle(h);
    public void Dispose()=>device.Dispose();

    public double? Refresh() {
        Status="Unknown";
        pending=null;
        device.VerifyPresent();
        Dictionary<string,double>? sample=null;
        double? temperature=null;
        if(disk.IsNVMe&&source!=2)sample=device.Nvme(source==0,out temperature);
        if(sample!=null) {
            source=3;
            good=sample["criticalWarning"]==0&&disk.Smart.DiskStatus is not (DiskStatus.Bad or DiskStatus.Caution);
        } else {
            if(source==3)throw new Stop("Пропал прямой ответ контроллера NVMe. Чтение остановлено.");
            source=disk.IsNVMe?2:1;
            sample=Toolkit(out temperature);
            good=disk.Smart.DiskStatus==DiskStatus.Good;
            if(ata&&predictionSupported!=false) {
                bool? failure=device.Predict(predictionSupported==null);
                predictionSupported=failure.HasValue;
                if(failure.HasValue)sample["windowsPredictFailure"]=failure.Value?1:0;
            }
        }
        try {
            SmartTrend.Observe(results,sample,source,device.Binding);
            SmartTrend.Check(results,ssd,disk.IsNVMe,good,null);
            if(temperature is >=5 and <=145)Status="Good";
        } catch(Stop ex) {
            pending=ex;
            Status=ex is MissingSmartEvidence||!good&&disk.Smart.DiskStatus==DiskStatus.Unknown?"Unknown":"Caution";
        }
        return temperature;
    }
    public void Check(long? windowsHealth) {
        if(pending!=null)throw pending;
        SmartTrend.Check(results,ssd,disk.IsNVMe,good,windowsHealth);
    }

    Dictionary<string,double> Toolkit(out double? temperature) {
        var before=disk.Smart.SmartAttributes.FirstOrDefault(a=>a!=null);
        disk.Update();
        var smart=disk.Smart;
        var rows=smart.SmartAttributes;
        var first=rows.FirstOrDefault(a=>a!=null);
        if(first==null||ReferenceEquals(before,first))
            throw new Stop("Не подтверждено обновление данных SMART. Нагрузка остановлена.");
        var sample=new Dictionary<string,double>(20);
        ulong? Attr(SmartAttributeType type,int id=-1) {
            var row=rows.FirstOrDefault(a=>a?.Info?.Type==type&&(id<0||a.Attribute.ID==id));
            if(row==null||row.Attribute.RawValue is not {Length:>0} bytes)return null;
            if(bytes.Length>8&&bytes.AsSpan(8).IndexOfAnyExcept((byte)0)>=0)
                throw new Stop("Слишком большое значение SMART. Точный результат недоступен.");
            return row.Attribute.RawValueULong;
        }
        void Put(string key,ulong? value) {
            if(value.HasValue)sample[key]=value.Value;
        }
        if(thresholds!=null) {
            var missing=thresholds.Missing(rows.Where(a=>a!=null)
                .Select(a=>(a.Attribute.ID,a.Attribute.Threshold,a.Attribute.CurrentValue)),out var margin);
            if(margin.HasValue){
                sample["ataNormalizedMinMargin"]=margin.Value.Points;
                sample["ataMarginAttribute"]=margin.Value.Id;
            }
            // DiskInfoToolkit 1.1.2 replaces the whole list on success, often
            // dropping the independent thresholds page. Restore only by ID.
            foreach(var row in rows) {
                if(row==null||!missing.TryGetValue(row.Attribute.ID,out byte limit))continue;
                var data=row.Attribute;
                data.Threshold=limit;
                row.Attribute=data;
            }
            if(missing.Count>0)results["ataThresholdRestores"]=results.GetValueOrDefault("ataThresholdRestores")+1;
        }
        var hours=Attr(SmartAttributeType.PowerOnHours);
        var cycles=Attr(SmartAttributeType.PowerCycleCount);
        if(hours.HasValue) {
            var converted=Math.Max(smart.DetectedPowerOnHours,smart.MeasuredPowerOnHours);
            Put("powerOnHours",disk.IsNVMe||converted==0?hours:converted);
        }
        if(cycles.HasValue)Put("powerCycles",disk.IsNVMe||smart.PowerOnCount==0?cycles:smart.PowerOnCount);
        if(ssd) {
            if(Attr(SmartAttributeType.HostDataWritten).HasValue)Put("hostWritesGiB",smart.HostWrites);
            if(Attr(SmartAttributeType.HostDataRead).HasValue)Put("hostReadsGiB",smart.HostReads);
            Put("percentageUsed",Attr(SmartAttributeType.PercentageUsed));
            Put("mediaErrors",Attr(disk.IsNVMe?SmartAttributeType.MediaAndDataIntegrityErrors:SmartAttributeType.UncorrectableErrors)
                ??Attr(SmartAttributeType.UncorrectableSectorCount)??Attr(SmartAttributeType.OfflineUncorrectableErrors));
        } else {
            Put("reallocated",Attr(SmartAttributeType.ReallocatedSectorsCount));
            Put("pending",Attr(SmartAttributeType.PendingSectorCount));
            Put("uncorrectable",Attr(SmartAttributeType.UncorrectableSectorCount)??Attr(SmartAttributeType.OfflineUncorrectableErrors));
            Put("readErrorRateRaw",Attr(SmartAttributeType.ReadErrorRate));
        }
        if(disk.IsNVMe) {
            Put("criticalWarning",Attr(SmartAttributeType.CriticalWarning));
            Put("availableSpare",Attr(SmartAttributeType.AvailableSpare));
            Put("spareThreshold",Attr(SmartAttributeType.AvailableSpareThreshold));
            Put("unsafeShutdowns",Attr(SmartAttributeType.UnsafeShutdownCount));
            Put("nvmeCriticalMinutes",Attr(SmartAttributeType.CriticalCompositeTemperatureTime));
            Put("nvmeWarningMinutes",Attr(SmartAttributeType.WarningCompositeTemperatureTime));
            Put("nvmeBusyMinutes",Attr(SmartAttributeType.ControllerBusyTime));
            Put("nvmeHostReadCommands",Attr(SmartAttributeType.HostReadCommands));
            Put("nvmeHostWriteCommands",Attr(SmartAttributeType.HostWriteCommands));
            Put("nvmeErrorLogEntries",Attr(SmartAttributeType.NumberOfErrorInformationLogEntries));
        } else if(ata) {
            Put("sataCrcRaw",Attr(SmartAttributeType.CRCErrorCount,0xC7));
            if(!ssd) {
                Put("ataReallocationEvents",Attr(SmartAttributeType.ReallocationEventCount,0xC4));
                Put("ataSpinRetries",Attr(SmartAttributeType.SpinRetryCount,0x0A));
                Put("ataStartStopCycles",Attr(SmartAttributeType.StartStopCount,0x04));
                Put("ataLoadUnloadCycles",Attr(SmartAttributeType.LoadUnloadCycleCount,0xC1));
            } else if(disk.SmartKey==SmartKey.KingstonSA400) {
                var e7=rows.FirstOrDefault(a=>a?.Attribute.ID==0xE7);
                if(e7!=null&&SmartTrend.KingstonLife(disk.SmartKey==SmartKey.KingstonSA400,
                    e7.Info?.Type==SmartAttributeType.WearLevelingCount,e7.Attribute.ID,
                    e7.Attribute.RawValue,smart.Life) is int remaining) {
                    sample["ataLifeRemainingPct"]=remaining;
                    sample["ataKingstonE7"]=1;
                }
            } else if(smart.Life is >=0 and <=100 && rows.Any(a=>a?.Info?.Type is SmartAttributeType.RemainingLife
                or SmartAttributeType.LifetimeUsed or SmartAttributeType.MediaWearoutIndicator)) {
                sample["ataLifeRemainingPct"]=smart.Life.Value;
            }
        }
        bool hasTemp=disk.IsNVMe?Attr(SmartAttributeType.CompositeTemperature)>0:
            rows.Any(a=>a?.Info?.Type is SmartAttributeType.Temperature or SmartAttributeType.AirflowTemperature
                &&a.Attribute.ID is 0xC2 or 0xBE or 0xF3&&a.Attribute.RawValue is {Length:>0} raw&&raw[0]>0);
        temperature=hasTemp?smart.Temperature:null;
        return sample;
    }
}
