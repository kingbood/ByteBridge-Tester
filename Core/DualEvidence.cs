namespace ByteBridge;

// The signed profile retains its full DX duration. OpenGL has a separate
// 600 second clock, so a warm-up, handoff or pause cannot satisfy either test.
public static class DualEvidence {
    public static bool Eligible(Report r)=>r.Plan is {Kind:"gpu",DxProbe:false,Scenario:false,Combined:false,Flow99:false,SelectedMode:>=2}
        &&Plan.SelectableRenderWidths.Contains(r.Plan.Width)&&
        (r.Resume==null||r.Resume.Seconds<r.Plan.Seconds*.3&&r.Resume.Values.GetValueOrDefault("dxFrames")==0);
    public static Plan Window(Plan p,int seconds)=>new("gpu",seconds){
        Level=1,GpuMode=p.SelectedMode,RenderWidth=p.Width,Flow99=true,FlowTenMinutes=true};
    public static bool Complete(Dictionary<string,double> v){
        double Get(string key)=>v.GetValueOrDefault(key,-1);
        if(Get("gpuEmergencyC")==GpuThermals.BetaEmergencyC||Get("computeStopC")>80){
            if(!(Get("gpuEmergencyC")==GpuThermals.BetaEmergencyC&&Get("computeStopC")==Get("gpuTrackedStopC")&&
                 Get("computeStopC")<=Get("dxStopC")&&Get("dxStopC")<=GpuThermals.BetaStopC&&
                 Get("computePeakC")>=5&&Get("computePeakC")<Get("computeStopC")))return false;
        }
        if((v.ContainsKey("gpuRestPlanSec")||v.ContainsKey("gpuRestSec"))&&
           (Get("gpuRestPlanSec")!=GpuRest.Seconds||Get("gpuRestSec")!=GpuRest.Seconds))return false;
        return Get("dualApi")==1&&Get("renderSec")>=600&&Get("dxObservedSec")>=Get("renderSec")*.9-.01&&
            Get("dxHighSec")>=Math.Floor(Get("renderSec"))*.8&&Get("dxLongestHighSec")>=60&&
            Get("glExtensionSec") is >=600 and <=720&&Get("glSec") is >=600 and <=603&&Get("glFrames")>=60&&
            Get("glErrors")==0&&Get("glVerified")==1&&Get("glLoad") is >=0 and <=100&&
            Get("glObservedSec") is >=540 and <=600&&Get("glHighSec")>=480&&Get("glHighSec")<=Get("glObservedSec")&&
            Get("glLongestHighSec")>=60&&Get("glLongestHighSec")<=Get("glHighSec")&&
            Get("glPeakC")>=5&&Get("glPeakC")<Get("glStopC")&&Get("glStopC")<=100;
    }
    public static void Merge(Report parent,Report pass,double start){
        bool gl=pass.GraphicsApi=="OpenGL";
        var v=parent.Results;
        var source=pass.Results;
        parent.Errors+=pass.Errors;
        foreach(var key in GpuWarnings.Totals)
            if(source.TryGetValue(key,out var value))v[key]=key=="gpuPowerLost"?1:v.GetValueOrDefault(key)+value;
        // The parent receives a reduced trace without the individual sensor
        // channels. Keep the high-water mark and reconciliation count per API.
        string prefix=gl?"gl":"dx";
        if(source.TryGetValue("gpuCoreSpreadC",out var spread))v[prefix+"CoreSpreadC"]=spread;
        foreach(string name in new[]{"SensorRetries","SensorAligned","ReviewReadSec"})
            if(source.TryGetValue("dx"+name,out var value))v[prefix+name]=value;
        if(!gl){
            parent.CaptureDirectX(pass.GpuTelemetry);
            foreach(var (name,text) in pass.Facts)
                if(name.StartsWith("DX · ",StringComparison.Ordinal)||name=="Direct3D · первое расхождение")
                    parent.Field(name,text);
            foreach(var (key,value) in source)
                if(key.StartsWith("fpsBin")||key.StartsWith("scene")||key is
                    "dxX" or "dxY" or "dxSceneId" or "dxInvalidA" or "dxInvalidB" or "dxFrames" or "dxPixels" or "dxErrors" or "dxHresult" or "dxFps" or "dxActiveSec" or
                    "dxFlowVersion" or "dxWarmupSec" or "dxWarmupReady" or "dxWarmupDraws" or "dxContinuous" or
                    "renderSec" or "dxSleepSec" or "dxSensorWaitSec" or "dxPairMismatch" or "dxRuleMismatch" or
                    "dxLoadPeak" or "dxPairsVerified" or "dxSafetyHeldSec" or "dxRestC")
                    v[key]=value;
            if(v.TryGetValue("dxActiveSec",out var active)&&v.TryGetValue("renderSec",out var wall))
                v["dxActiveSec"]=Math.Min(active,wall);
            v["computeStopC"]=v["stopC"];
            v["computePeakC"]=Math.Max(v.GetValueOrDefault("computePeakC"),parent.Samples.Where(s=>s.Phase is "stress" or "vram").Max(s=>s.Temp)??0);
            v["stopC"]=Math.Max(v["stopC"],source["stopC"]);
            v["dxStopC"]=source["stopC"];
            parent.Field("Direct3D · стресс-тест","ByteBridge Flow · 730 нитей");
            if(pass.GpuTelemetry?.Summary.LoadPct.Average is double avg)v["dxRawLoad"]=avg;
            if(pass.GpuTelemetry?.Summary.TempC.Max is double peakDx)v["dxPeakC"]=peakDx;
            parent.Field("Термозащита GPU",$"3D до {source["stopC"]} °C · OpenCL {v["computeStopC"]} °C");
            return;
        }
        parent.GlTelemetry=pass.GpuTelemetry;
        foreach(var (key,name) in new Dictionary<string,string>{
            ["renderSec"]="glSec",["dxLoad"]="glLoad",["dxLoadPeak"]="glLoadPeak",["dx99Sec"]="gl99Sec",
            ["dxObservedSec"]="glObservedSec",["dxHighSec"]="glHighSec",["dxLongestHighSec"]="glLongestHighSec",
            ["dxRuleMismatch"]="glRuleMismatch",["dxPairMismatch"]="glPairMismatch",["dxFrames"]="glFrames",["dxErrors"]="glErrors",["sceneAvg"]="glFps",["dxWarmupSec"]="glWarmupSec",
            ["stopC"]="glStopC",["dxSensorWaitSec"]="glSensorWaitSec",["dxSleepSec"]="glSleepSec"})
            if(source.TryGetValue(key,out var value))v[name]=value;
        if(pass.GpuTelemetry?.Summary.TempC.Max is double peak)v["glPeakC"]=peak;
        if(pass.GpuTelemetry?.Summary.TempC.Average is double mean)v["glMeanC"]=mean;
        if(pass.GpuTelemetry?.Summary.HotspotC.Max is double hot)v["glHotspotC"]=hot;
        if(pass.GpuTelemetry?.Summary.MemoryC.Max is double mem)v["glMemoryC"]=mem;
        v["glVerified"]=pass.State=="diagnostic"&&pass.Severity=="ok"&&pass.Errors==0&&
            source.GetValueOrDefault("dxPairsVerified")==1&&source.GetValueOrDefault("glProbePassed")==1&&
            source.GetValueOrDefault("dxPixels")==source.GetValueOrDefault("dxFrames")*parent.Plan.Width*parent.Plan.Height?1:0;
        foreach(var (k,value) in pass.Facts)if(k.Contains("OpenGL"))parent.Field(k,value);
    }
}
