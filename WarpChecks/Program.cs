using ByteBridge;
using System.Diagnostics;

// A bounded D3D11 software test, independent of the installed graphics adapter.
// No seller result, stress score or utilization evidence is generated.
if(!OperatingSystem.IsWindows())throw new PlatformNotSupportedException("Windows WARP required");
var report=new Report(new Plan("gpu",1200){Level=1,GpuMode=3,RenderWidth=640});
using var dx=new DirectXStress(report);
var timer=Stopwatch.StartNew();
int verified=0;
double Metric(string key)=>report.Results.GetValueOrDefault(key);
void Require(bool ok,string reason) {
    if(!ok)throw new InvalidOperationException($"WARP: {reason} after {verified} pairs");
}

bool Tick(bool drain) {
    Require(timer.Elapsed<TimeSpan.FromSeconds(20),"deadline exceeded");
    // No duty wait for this small software fixture. A very slow WARP
    // renderer might otherwise finish every CPU comparison during the wait.
    var tick=dx.Pump(1,!drain,96,drain);
    if(tick.Verified)verified++;
    Require(Metric("dxFrames")==verified,"unchecked or duplicate pair");
    Require(Metric("sceneFrames")==2*verified,"unverified frame counted towards FPS");
    Require(Metric("dxPixels")==verified*report.Plan.Width*report.Plan.Height,"pixel count");
    Require(Metric("dxErrors")==0&&report.Errors==0,"verification failure");
    Require(Metric("dxQueueDepth") is >=1 and <=2,"invalid queue depth");
    return tick.Empty;
}

int previews=0;
dx.PreviewSize=640;
dx.Present=pixels=>{
    Require(pixels.Length==640*640*4,"preview dimensions");
    Require(pixels[3]==0&&pixels[(320*640+320)*4+3]==0,"clear background and hole");
    Require(pixels[(320*640+520)*4+3]==255,"visible strand surface");
    previews++;
};
while(Metric("dxCalPairs")==0){
    Require(timer.Elapsed<TimeSpan.FromSeconds(10),"warmup deadline");
    dx.Warmup(.5,false);
}
while(!dx.Warmup(.5,true)){}
Require(previews>0&&Metric("dxWarmupDraws")>=3&&Metric("dxCalLatencyMs")>0&&Metric("dxFlowVersion")==1,
    "missing Flow warmup, latency or checked preview");
Console.WriteLine($"Flow warmup: {previews} checked previews without frame credit");
Require(Metric("dxFrames")==0&&Metric("sceneFrames")==0&&Metric("dxStressDraws")==0&&Metric("dxPixels")==0,
    "warmup must not grant frame or measured draw credit");
// Even an immediate switch to duty 1 must repay the last warm-up draw.
// An empty poll before the first submission has no measured queue yet.
while(true){
    Require(timer.Elapsed<TimeSpan.FromSeconds(15),"warmup cooldown deadline");
    var first=dx.Pump(1,true,96,false);
    Require(!first.Verified&&Metric("dxFrames")==0&&Metric("sceneFrames")==0&&Metric("dxPixels")==0,
        "cooldown or submission granted frame credit");
    if(!first.Empty)break;
    Require(Metric("dxQueueDepth")==0&&Metric("dxStressDraws")==0,"measured work during cooldown");
}
Require(Metric("dxQueueDepth")==1,"first measured submission must have exactly one event");
bool blocked=false;
try { dx.Benchmark(1); }
catch(InvalidOperationException) { blocked=true; }
Require(blocked,"benchmark started before drain");
while(verified<4||Metric("dxStressDraws")==0)Tick(false);
while(!Tick(true)){}
Require(Metric("dxPendingSec")>0&&Metric("dxPendingSec")<=timer.Elapsed.TotalSeconds,
    "queue time must be measured once per in-flight interval");
int drained=verified;
double draws=Metric("dxStressDraws");
Require(Tick(true)&&verified==drained&&Metric("dxStressDraws")==draws,"draining twice changed counters");
Require(dx.Benchmark(1)>0&&Metric("dxFrames")==drained&&Metric("sceneFrames")==2*drained,
    "benchmark must not affect stress counters");
dx.CheckDevice();
Console.WriteLine($"D3D11 WARP passed: {verified} verified pairs, {Metric("dxStressDraws")} separate stress draws, queue drained, benchmark isolated");
using var second=new DirectXStress(new Report(report.Plan));
second.BlockedVerifier();
Console.WriteLine("D3D11 independent draws and fail-closed CPU verifier passed");
foreach(bool draining in new[]{false,true}){
    using var refill=new DirectXStress(new Report(report.Plan));
    refill.VerifyRefill(draining);
}
using var calibration=new DirectXStress(new Report(report.Plan));
calibration.VerifyWarmupDrain();
Console.WriteLine("D3D11 full-budget refill, headroom and warmup drain passed");
using var rest=new DirectXStress(new Report(report.Plan));
rest.VerifyRest();
Console.WriteLine("D3D11 thermal rest blocks submissions and drains checked pairs");

var flightReport=new Report(new Plan("gpu",600){Level=1,GpuMode=2,Flow99=true,RenderWidth=640});
using var flight=new DirectXStress(flightReport);
flight.VerifyRefill(false);
Require(flightReport.Results["dxFlightVersion"]==1&&flightReport.Results["dxFrames"]==1,"verified moving flight pair");
Console.WriteLine("DX11 flight shader and moving CPU silhouette passed");

var ringReport=new Report(new Plan("gpu",600){Level=1,GpuMode=2,Flow99=true,FlowTenMinutes=true,RenderWidth=640});
using var ring=new DirectXStress(ringReport);
ring.VerifyRefill(false);
Require(ringReport.Results["dxFlightVersion"]==2&&ringReport.Results["dxFrames"]==1&&
    ringReport.Results.GetValueOrDefault("dxErrors")==0,"Flow strands verification");
Console.WriteLine("DX11 Flow, 730 GPU strands and perspective silhouette passed");
