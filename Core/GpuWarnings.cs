namespace ByteBridge;

// A pass owns its own counters. The worker sends totals across the API
// boundary in a copy; only DualEvidence.Merge commits them to the report.
public static class GpuWarnings {
    public static readonly string[] Keys=[
        "gpuLoadMissing","gpuClockMissing","gpuSensorDisagreement","gpuPerformanceDrops",
        "gpuThrottleWarnings","gpuTemperatureRetries","gpuTemperatureRecoveries","gpuPowerLost",
        "gpuTemperatureRise","gpuIncompleteStages","gpuLoadZeroDrops"];
    internal static readonly string[] Totals=[..Keys,"thermalFlags","sensorLosses","powerFlags","slowdownFlags","throttleReads"];
    static readonly string[] PriorStages=["gpuPreflightErrors","computeErrors","integerErrors","vramErrors","vramInitialErrors"];
    public static void CopyPrevious(Report parent,Dictionary<string,double> target,bool gl){
        foreach(var key in Totals){
            if(!parent.Results.TryGetValue(key,out var count))continue;
            target[key]=key=="gpuPowerLost"?1:target.GetValueOrDefault(key)+count;
        }
        foreach(string key in PriorStages)
            if(parent.Results.TryGetValue(key,out var value))target[key]=value;
        if(gl){
            if(target.TryGetValue("dxErrors",out var errors))target["glErrors"]=errors;
            target["dxErrors"]=parent.Results.GetValueOrDefault("dxErrors");
        }
    }
    // The sample owner writes its own dictionary. A nested graphics pass
    // propagates this sticky flag via DualEvidence.Merge after its final poll.
    public static void ObservePower(Report current,bool pluggedIn,bool paired=false){
        if(pluggedIn)return;
        if(current.Plan.Kind!="gpu"||current.Plan.Combined||paired)
            throw new Stop("Подключите компьютер к сети питания. Нагрузка от батареи отключена.");
        current.Results["gpuPowerLost"]=1;
    }
}
