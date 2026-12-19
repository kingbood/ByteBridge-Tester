namespace ByteBridge;

// BB DX11 v1. Same adapter, chosen resolution, fixed torus and shader.
// No stress draws, warmup credit, or host preview. Includes pacing, readback
// and full comparison. Interrupted runs replay the whole benchmark.
public sealed class GraphicsBenchmark(Report report) {
    double? start;
    uint pairs;
    public void Step(double t,Func<uint,double> draw,Func<double> clock) {
        var m=report.Results;
        if(start==null){
            start=t;
            m["gfxVersion"]=1;
            m["gfxIterations"]=96;
            m["gfxErrors"]=0;
        }
        if(m.GetValueOrDefault("gfxSec")>=30)return;
        draw(pairs+1);
        double seconds=clock()-start.Value;
        if(!double.IsFinite(seconds)||seconds<=0)throw new Stop("Нет времени измерения графической сцены DirectX.");
        m["gfxPairs"]=++pairs;
        m["gfxSec"]=Math.Floor(seconds*1e6)/1e6;
        m["gfxFps"]=Math.Round(2*pairs/seconds,2);
    }

    public static string? Missing(Report r) {
        var m=r.Results;
        if(!GraphicsInfo.MemorySufficient(r))return "Недостаточно проверенной памяти GPU. Сверьте объём и число проходов.";
        if(m.GetValueOrDefault("gfxVersion")!=1||m.GetValueOrDefault("gfxIterations")!=96||
            m.GetValueOrDefault("gfxSec") is not (>=30 and <=33)||m.GetValueOrDefault("gfxPairs")<30||
            m.GetValueOrDefault("gfxErrors",-1)!=0||!(m.GetValueOrDefault("gfxFps")>0))
            return "Не удалось подтвердить 30 секунд графического бенчмарка.";
        if(m.GetValueOrDefault("computeErrors",-1)!=0||m.GetValueOrDefault("integerErrors",-1)!=0||
            m.GetValueOrDefault("integerRuns")<1||!(m.GetValueOrDefault("checkedGflops")>0)||
            m.GetValueOrDefault("gpuPreflightErrors",-1)!=0||
            m.GetValueOrDefault("dxErrors",-1)!=0||m.GetValueOrDefault("dxFrames")<60||
            m.GetValueOrDefault("dxPixels")!=m["dxFrames"]*r.Plan.Width*r.Plan.Height||
            m.GetValueOrDefault("sceneFrames")!=2*m["dxFrames"])
            return "Не хватает подтверждённых кадров или результатов вычислений.";
        if(new[]{"thermalFlags","sensorLosses","displayResets","wheaEvents"}.Any(k=>m.GetValueOrDefault(k)>0))
            return "Проверку ограничили показания датчиков или события системы. Причина требует уточнения.";
        return null;
    }
}
