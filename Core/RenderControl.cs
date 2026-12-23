namespace ByteBridge;

// Profiles select the duration and evidence requirements. They cannot
// set the graphics queue depth, sleeping time or shader complexity.
public static class RenderControl {
    // Wall-clock schedule. Keep the 10-minute graphics window even in the short cycle.
    public static (int Vram,int Compute,int Render,int Warm,int Bench) Schedule(int seconds)=>seconds switch{
        1200=>(120,240,600,120,120),
        1800=>(180,360,900,180,180),
        2700=>(270,540,1350,270,270),
        5400=>(540,1080,2700,540,540),
        _=>throw new ArgumentOutOfRangeException(nameof(seconds))
    };

    public static int Suggest(IEnumerable<string> names) {
        var cards=names.Where(n=>!System.Text.RegularExpressions.Regex.IsMatch(n,@"(?i)Intel.*(?:HD Graphics|Iris (?:Xe|Plus))")).ToArray();
        return cards.Length==1 && System.Text.RegularExpressions.Regex.IsMatch(cards[0],
            @"(?i)\bNVIDIA\b.*\b(?:GTX|RTX)\s*\d") ? 3 : 1;
    }

    public static int Automatic(IEnumerable<Sample> readings,GpuThermals limits) {
        var blocked=ModeBlocks(readings,limits.Core,limits);
        for(int i=2;i>=0;i--)if(blocked[i]==null)return i+1;
        throw new Stop(blocked[0]!,protection:true);
    }

    public static string?[] ModeBlocks(IEnumerable<Sample> readings,double limit,GpuThermals? limits=null) {
        var samples=readings.ToArray();
        return Enumerable.Range(1,3).Select(mode=>{
            try {
                if(samples.Length==0)return "Нет показаний GPU.";
                foreach(var sample in samples)CheckStart(mode,sample,limit,limits);
                return null;
            }catch(Stop stop){return stop.Message;}
        }).ToArray();
    }
    public static void CheckStart(int mode,Sample s,double limit,GpuThermals? limits=null) {
        limits?.Check(s,true);
        Guard.Check(s,limit,true);
        CheckSensors(mode,s);
        if(mode==3&&(limits?.Margin(s)<=12||s.Temp>=limit-12||s.Hotspot>=80||s.MemoryC>=76))
            throw new Stop("Недостаточный запас по температуре до старта. Проверьте охлаждение.",protection:true);
    }

    public static void CheckSensors(int mode,Sample s) {
        if(mode==3 && (s.Hotspot==null||s.MemoryC==null))
            throw new Stop("Интенсивный режим недоступен. Нужны датчики Hotspot и температуры видеопамяти.",protection:true);
    }

}
