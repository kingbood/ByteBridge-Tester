namespace ByteBridge;

// ATA thresholds come from a different SMART page than current values.
// Keep only nonzero metadata from this device's own discovery. Never carry
// forward health, temperature, current values or any prior sample.
public sealed class AtaThresholds {
    readonly Dictionary<byte,byte> limits=new();
    public int Count=>limits.Count;
    public AtaThresholds(IEnumerable<(byte Id,byte Limit)> rows){
        var seen=new HashSet<byte>();
        foreach(var (id,limit) in rows){
            if(id==0)continue;
            if(!seen.Add(id))
                throw new Stop("Дублируются идентификаторы порогов SMART. Чтение отменено.");
            if(limit!=0)limits.Add(id,limit);
        }
    }
    public Dictionary<byte,byte> Missing(IEnumerable<(byte Id,byte Limit,byte Current)> rows){
        return Missing(rows,out _);
    }
    public Dictionary<byte,byte> Missing(IEnumerable<(byte Id,byte Limit,byte Current)> rows,
                                        out (byte Id,int Points)? smallest){
        smallest=null;
        var missing=new Dictionary<byte,byte>();
        var seen=new HashSet<byte>();
        foreach(var (id,limit,current) in rows){
            if(id==0)continue;
            byte initial=limits.GetValueOrDefault(id);
            if(!seen.Add(id)||limit!=0&&limit!=initial)
                throw new Stop("Изменились пороги SMART накопителя. Чтение остановлено.");
            if(initial==0)continue;
            if(current<=initial)
                throw new Stop($"Предупреждение SMART · атрибут {id:X2} достиг порога производителя ({current} при пороге {initial}). Нагрузка отключена.");
            // Normalized points, not a percentage and not an estimate of life.
            if(smallest==null||current-initial<smallest.Value.Points)smallest=(id,current-initial);
            if(limit==0)missing.Add(id,initial);
        }
        if(!limits.Keys.All(seen.Contains))
            throw new Stop("Отсутствует обязательный атрибут SMART. Чтение остановлено.");
        return missing;
    }
}
