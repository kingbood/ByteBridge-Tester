namespace ByteBridge;

// One decision per sensor interval. A target describes measured GPU utilization,
// not the fraction of wall time spent inside a render call (which also reads
// back, verifies and previews the pair). Never queue additional unchecked pairs.
public sealed class RenderControl {
    readonly int mode, low, high, maxIterations;
    readonly double ceiling;
    public double Duty {get;private set;}=.18;
    public int Iterations {get;private set;}=96;
    public bool Cooling {get;private set;}
    double lastAdjustment=double.NegativeInfinity;
    double previousMargin=double.PositiveInfinity;
    double holdUntil;
    bool slow;
    public RenderControl(int mode) {
        this.mode=mode;
        (low,high,ceiling,maxIterations)=mode switch{
            1=>(40,60,.78,96),
            2=>(70,85,.90,288),
            3=>(90,95,.96,576),
            _=>throw new ArgumentOutOfRangeException(nameof(mode))
        };
    }

    // Wall-clock schedule. Keep the 10-minute graphics window even in the short cycle.
    public static (int Vram,int Compute,int Render,int Warm,int Bench) Schedule(int seconds)=>seconds switch{
        1200=>(120,240,600,120,120),
        1800=>(180,360,900,180,180),
        _=>throw new ArgumentOutOfRangeException(nameof(seconds))
    };

    public static int Suggest(IEnumerable<string> names) {
        var cards=names.Where(n=>!System.Text.RegularExpressions.Regex.IsMatch(n,@"(?i)Intel.*(?:HD Graphics|Iris (?:Xe|Plus))")).ToArray();
        return cards.Length==1 && System.Text.RegularExpressions.Regex.IsMatch(cards[0],
            @"(?i)\bNVIDIA\b.*\b(?:GTX|RTX)\s*\d") ? 3 : 1;
    }

    public static void CheckStart(int mode,Sample s,double limit) {
        Guard.Check(s,limit,true);
        CheckSensors(mode,s);
        if(mode==3&&(s.Temp>=limit-12||s.Hotspot>=80||s.MemoryC>=76))
            throw new Stop("Недостаточный запас по температуре до старта. Проверьте охлаждение.",protection:true);
    }

    public static void CheckSensors(int mode,Sample s) {
        if(mode==3 && (s.Hotspot==null||s.MemoryC==null))
            throw new Stop("Интенсивный режим недоступен. Нужны датчики Hotspot и температуры видеопамяти.",protection:true);
        if(mode>1 && s.Load is not (>=0 and <=100))
            throw new Stop("Нет показаний загрузки GPU для выбранного режима. Нагрузка заблокирована.",protection:true);
    }

    public void Observe(Sample s,double limit) {
        Guard.Check(s,limit);
        CheckSensors(mode,s);
        double margin=Math.Min(limit-s.Temp!.Value,Math.Min(92-(s.Hotspot??0),88-(s.MemoryC??0)));
        bool rising=double.IsFinite(previousMargin)&&previousMargin-margin>=3;
        previousMargin=margin;
        if(margin<=12||rising)holdUntil=s.Sec+5;
        Cooling=margin<=12||s.Sec<holdUntil;
        if(Cooling){
            // Back off immediately, including when load is below the target.
            Duty=Math.Min(Duty,Math.Clamp((margin-2)*.055,.08,.60));
            if(rising)Duty=Math.Max(.08,Duty*.65);
            Iterations=96;
            lastAdjustment=s.Sec;
            return;
        }
        if(s.Load is not (>=0 and <=100)){
            Duty=Math.Min(Duty,.35);
            Iterations=96;
            return;
        }
        if(s.Load>high){
            Duty=Math.Max(.08,Duty-.06);
            Iterations=Math.Max(96,Iterations-32);
            lastAdjustment=s.Sec;
        }else if(s.Load<low && s.Sec-lastAdjustment>=1.5){
            // Grow work only when pauses are already short and a pair is cheap.
            if(Duty>=ceiling&&!slow)Iterations=Math.Min(maxIterations,Iterations+32);
            Duty=Math.Min(ceiling,Duty+.04);
            lastAdjustment=s.Sec;
        }
        slow=false;
    }

    public void PairCompleted(double seconds) {
        if(seconds>=.035)slow=true;
        if(seconds>=.080)Iterations=96;
    }
}
