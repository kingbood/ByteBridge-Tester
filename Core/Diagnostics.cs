namespace ByteBridge;

// All derived values refer to observed samples. Do not extrapolate into missing intervals.
public static class Diagnostics {
    public static void Summarize(Report r) {
        var values=r.Results;
        if(r.Plan.Kind is "gpu" or "cpu" && !values.ContainsKey("throttleReads")) {
            r.Miss("Прямые флаги троттлинга");
            if(!r.Facts.ContainsKey("Контроль троттлинга"))
                r.Field("Контроль троттлинга","Флаги недоступны. Изменение частоты не доказывает перегрев.");
        }

        // Where the engine could not time individual steps, use the observed intervals
        // assigned to the phase active at the start of each sample interval.
        var timing=new Dictionary<string,double>();
        for(int i=1;i<r.Samples.Count;i++) {
            var prior=r.Samples[i-1];
            if(prior.Phase is not ("vram" or "stress" or "render" or "warmVram" or "bench" or "ramp" or "fill" or "verify"))continue;
            double seconds=r.Samples[i].Sec-prior.Sec;
            if(seconds is >0 and <=3) timing[prior.Phase]=timing.GetValueOrDefault(prior.Phase)+seconds;
        }
        foreach(var p in timing) values.TryAdd(p.Key+"Sec",Math.Round(p.Value,3));
        GpuLoadEvidence.Summarize(r);

        var rows=r.Samples.Where(s=>s.Phase!="idle" && s.Temp.HasValue).ToArray();
        if(rows.Length==0)return;
        values["tempSamples"]=rows.Length;
        if(r.Samples.FirstOrDefault(x=>x.Phase=="idle")?.Temp is double idle) values["idleC"]=Math.Round(idle,2);
        values["meanC"]=Math.Round(rows.Average(s=>s.Temp!.Value),2);
        if(values.TryGetValue("stopC",out var limit))
            values["marginC"]=Math.Round(limit-r.Samples.Max(s=>s.Temp??0),2);
        var stress=rows.Where(x=>x.Phase=="stress").ToArray();
        void Mean(string name,Func<Sample,double?> read) {
            var present=stress.Select(read).OfType<double>().Where(double.IsFinite).ToArray();
            if(present.Length!=0)values[name]=Math.Round(present.Average(),2);
        }
        var renderLoad=rows.Where(x=>x.Phase=="render").Select(x=>x.Load)
            .OfType<double>().Where(double.IsFinite).ToArray();
        if(r.GpuTelemetry?.Summary.LoadPct.Average is double average)values["dxLoad"]=Math.Round(average,2);
        else if(renderLoad.Length>0)values["dxLoad"]=Math.Round(renderLoad.Average(),2);
        Mean("stressLoad",s=>s.Load);
        Mean("stressMhz",s=>s.Mhz);
        Mean("stressWatts",s=>s.Watts);
        if(stress.Length>0) {
            double from=stress[0].Sec,until=stress[^1].Sec;
            if(until-from>=120) {
                void Compare(Func<Sample,double?> read,string name,bool keepEndpoints) {
                    static double Median(double[] a)=>(a[(a.Length-1)/2]+a[a.Length/2])/2;
                    double[] Window(Func<Sample,bool> where)=>stress.Where(where).Select(read).OfType<double>()
                        .Where(x=>x>0 && double.IsFinite(x)).Order().ToArray();
                    var start=Window(x=>x.Sec<from+60);
                    var end=Window(x=>x.Sec>until-60);
                    if(start.Length<20||end.Length<20)return;
                    if(keepEndpoints) {
                        values["earlyRate"]=Math.Round(Median(start),2);
                        values["lateRate"]=Math.Round(Median(end),2);
                    }
                    values[name]=Math.Round((Median(end)/Median(start)-1)*100,2);
                }
                Compare(s=>s.Rate,"rateChangePct",true);
                Compare(s=>s.Mhz,"clockChangePct",false);
            }
            if(!values.ContainsKey("clockChangePct"))r.Miss("Динамика частоты · нужны два интервала по 60 с с 20 замерами в каждом");
        }
        int minutes=(int)Math.Ceiling((r.Plan.Seconds+GpuTiming.Warmup(r))/60);
        // Long profiles also have packed temperature bins for the full run.
        for(int i=0;i<Math.Min(r.Plan.Seconds==1800?31:30,minutes);i++) {
            var peak=rows.Where(s=>s.Sec>=i*60&&(s.Sec<(i+1)*60||i==minutes-1)).Max(s=>s.Temp);
            if(peak.HasValue)values["minute"+(i+1)]=Math.Round(peak.Value,1);
        }
    }
}
