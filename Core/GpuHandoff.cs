namespace ByteBridge;

// The DX queue is already drained. Recheck the selected board with
// new readings, never wait for the temperature of the original cold start.
public sealed class GpuHandoff(GpuThermals limits,Sample previous) {
    public const int Timeout=60;
    public string? WaitingFor {get;private set;}
    public bool Ready(Sample s){
        limits.Check(s);
        if(s.Temp>=previous.Temp+12||s.Hotspot>=previous.Hotspot+12||s.MemoryC>=previous.MemoryC+12)
            throw new Stop("Скачок температуры при смене движка. Нагрузка снята.",protection:true);
        if(s.CoreSources is not {} channels||previous.CoreSources is not {} prior||
           prior.Lhm!=null&&channels.Lhm==null||prior.Nvml!=null&&channels.Nvml==null||
           prior.Wddm!=null&&channels.Wddm==null||previous.Hotspot!=null&&s.Hotspot==null||
           previous.MemoryC!=null&&s.MemoryC==null||limits.CoreReadings is not {Channels:>0,Spread:<=4}||
           s.Load is not (>=0 and <=100)||s.Mhz is not (>0 and <=30000))
            throw new Stop("При смене движка не удалось подтвердить показания GPU. Нагрузка снята.",protection:true);
        WaitingFor=!limits.HasStartMargin(s)?"temperature":s.Load>25?"load":null;
        if(WaitingFor!=null)return false;
        limits.Check(s,true);
        return true;
    }
}
