namespace ByteBridge;

public sealed class MissingSmartEvidence() : Stop(
    "Опрос выполнен, но ключевые показатели состояния SSD недоступны. Сохранены доступные данные SMART. Нагрузка пропущена.") {}

// All deltas are between two real, compatible polls. The dictionary also
// survives Attach(), so resuming a scan does not erase earlier incidents.
public static class SmartTrend {
    static readonly string[] FixedMetrics=(
        "powerOnHours powerCycles hostReadsGiB hostWritesGiB percentageUsed criticalWarning mediaErrors "+
        "availableSpare spareThreshold unsafeShutdowns reallocated pending uncorrectable readErrorRateRaw "+
        "sataCrcRaw nvmeCriticalMinutes nvmeWarningMinutes nvmeErrorLogEntries nvmeBusyMinutes "+
        "nvmeHostReadCommands nvmeHostWriteCommands ataReallocationEvents ataSpinRetries ataStartStopCycles "+
        "ataLoadUnloadCycles ataLifeRemainingPct ataKingstonE7 windowsPredictFailure ataNormalizedMinMargin ataMarginAttribute"
    ).Split(' ');
    static readonly HashSet<string> Lifetime=[
        "mediaErrors","reallocated","pending","uncorrectable","sataCrcRaw","nvmeCriticalMinutes",
        "nvmeWarningMinutes","unsafeShutdowns","nvmeErrorLogEntries","ataReallocationEvents",
        "ataSpinRetries","percentageUsed","availableSpare"
    ];
    static string Delta(string key)=>key=="availableSpare"?"spareLost":key+"Delta";

    // DiskInfoToolkit 1.1.2 (25319eae) marks KingstonSA400 E7 as
    // WearLevelingCount and computes Life from byte 0 (FlagLifeRawValue).
    // Treat only exact agreement as a model-specific remaining-life estimate.
    // Other models can use the same byte for unrelated counters.
    public static int? KingstonLife(bool sa400,bool wearIndicator,int id,ReadOnlySpan<byte> raw,int? life) =>
        sa400&&wearIndicator&&id==0xE7&&raw.Length>0&&life is >=0 and <=100&&raw[0]==life ? life : null;

    public static void Observe(Dictionary<string,double> values,IReadOnlyDictionary<string,double> sample,
                               int source,int binding) {
        if(source is <1 or >3||binding is <1 or >2)throw new ArgumentOutOfRangeException();
        if(values.TryGetValue("smartSource",out double previous)&&previous!=source||
           values.TryGetValue("smartBinding",out double prior)&&prior!=binding)
            throw new Stop("Изменился источник SMART или способ подтверждения накопителя. Повторите проверку.");
        foreach(var (key,now) in sample)
            if(!double.IsFinite(now)||now<0||now>NvmeHealth.ExactIntegerMax||
               (Lifetime.Contains(key)&&!double.IsInteger(now)))
                throw new Stop("Недостоверный счётчик SMART. Повторите опрос.");
        values["smartSource"]=source;
        values["smartBinding"]=binding;
        var alert=Compare(values,sample,FixedMetrics);
        // Auxiliary NVMe sensors can be absent. Publish the maximum among
        // the currently available sensors, and never carry a stale value.
        if(sample.TryGetValue("nvmeSensorMaxC",out double sensor))values["nvmeSensorMaxC"]=sensor;
        else values.Remove("nvmeSensorMaxC");
        if(alert!=null)throw alert;
    }

    internal static Stop? Compare(Dictionary<string,double> values,IReadOnlyDictionary<string,double> sample,
                                 ReadOnlySpan<string> keys){
        Stop? alert=null;
        foreach(string key in keys) {
            bool had=values.TryGetValue(key,out double before);
            if(!sample.TryGetValue(key,out double now)) {
                if(had){
                    values.Remove(key);
                    values.Remove(Delta(key));
                    alert??=new Stop("Пропал ранее доступный показатель SMART. Чтение остановлено.");
                }
                continue;
            }
            values[key]=now;
            if(!had)continue;
            if(key=="spareThreshold"&&now!=before)
                alert??=new Stop("Изменился порог резерва NVMe. Проверьте выбранный накопитель.");
            if(!Lifetime.Contains(key))continue;
            double diff=key=="availableSpare"?before-now:now-before;
            if(diff<0) {
                values.Remove(Delta(key));
                alert??=new Stop("Счётчик SMART сброшен или изменился в обратную сторону. Проверьте привязку накопителя.");
                continue;
            }
            string deltaKey=Delta(key);
            values[deltaKey]=values.GetValueOrDefault(deltaKey)+diff;
            if(diff<=0)continue;
            string? incident=key switch {
                "sataCrcRaw"=>"Обнаружены новые ошибки передачи SATA. Проверьте подключение накопителя.",
                "nvmeCriticalMinutes"=>"Увеличилось время критического нагрева NVMe. Проверьте охлаждение.",
                "nvmeWarningMinutes"=>"Увеличилось время нагрева NVMe выше порога предупреждения. Проверьте охлаждение.",
                "ataSpinRetries"=>"Потребовались новые попытки раскрутки диска. Проверьте питание и резервную копию.",
                "ataReallocationEvents"=>"Появились новые события переназначения секторов. Сохраните данные.",
                _=>null
            };
            // Error-log entries may represent unsupported commands. Their
            // presence or growth alone does not prove media damage.
            if(incident!=null)alert??=new Stop("SMART · "+incident+" Нагрузка остановлена.",protection:true);
        }
        return alert;
    }

    public static void Check(IReadOnlyDictionary<string,double> values,bool ssd,bool nvme,bool smartGood,long? windowsHealth) {
        if(ssd&&!nvme&&windowsHealth is not (1 or 2)&&
           !values.ContainsKey("windowsPredictFailure")&&!values.ContainsKey("mediaErrors")&&
           !values.ContainsKey("ataLifeRemainingPct")&&!values.ContainsKey("percentageUsed")&&
           !values.ContainsKey("ataNormalizedMinMargin"))
            throw new MissingSmartEvidence();
        if(values.GetValueOrDefault("windowsPredictFailure")!=0)
            throw new Stop("Windows получила от диска прогноз отказа. Остановите нагрузку и сохраните данные.");
        if(values.TryGetValue("ataLifeRemainingPct",out double life)&&life<=0)
            throw new Stop("SSD сообщает об исчерпании расчётного ресурса. Сначала сохраните данные.");
        if(values.ContainsKey("ataLifeRemainingPct")&&values.TryGetValue("percentageUsed",out double used)&&used+life!=100)
            throw new Stop("Показатели остатка и расхода ресурса SSD расходятся. Сверьте данные в программе производителя.");
        if(values.GetValueOrDefault("percentageUsed")>=100&&values.GetValueOrDefault("criticalWarning")==0)
            throw new Stop("SSD израсходовал расчётный ресурс по оценке производителя. Сначала сохраните данные.");
        if(values.GetValueOrDefault("pending")>0)
            throw new Stop("SMART · есть нестабильные секторы, ожидающие повторной проверки. Сначала сохраните данные.");
        if(values.GetValueOrDefault("uncorrectable")>0||values.GetValueOrDefault("mediaErrors")>0)
            throw new Stop("SMART · обнаружены неисправимые ошибки данных. Сначала сохраните резервную копию.");
        if(values.GetValueOrDefault("reallocated")>0)
            throw new Stop("SMART · отмечены переназначенные секторы. Перед нагрузкой сохраните резервную копию.");
        DiskHealth.Check(values,ssd,nvme,smartGood,windowsHealth);
    }
}
