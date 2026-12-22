namespace ByteBridge;

// ATA thresholds come from a different SMART page than current values.
// Keep only nonzero metadata from this device's own discovery. Never carry
// forward health, temperature, current values or any prior sample.
public sealed class AtaThresholds {
    readonly Dictionary<byte,byte> limits=new();
    public int Count=>limits.Count;
    public AtaThresholds(IEnumerable<(byte Id,byte Limit)> rows){
        foreach(var (id,limit) in rows)
            if(id!=0&&limit!=0&&!limits.TryAdd(id,limit))
                throw new Stop("Дублируются идентификаторы порогов SMART. Чтение отменено.");
    }
    public Dictionary<byte,byte> Missing(IEnumerable<(byte Id,byte Limit,byte Current)> rows){
        var missing=new Dictionary<byte,byte>();
        var seen=new HashSet<byte>();
        foreach(var (id,limit,current) in rows){
            if(!limits.TryGetValue(id,out var initial))continue;
            if(!seen.Add(id)||limit!=0&&limit!=initial)
                throw new Stop("Изменились пороги SMART накопителя. Чтение остановлено.");
            if(current<initial)
                throw new Stop($"Предупреждение SMART · атрибут {id:X2} ниже порога производителя. Нагрузка отключена.");
            if(limit==0)missing.Add(id,initial);
        }
        if(seen.Count!=limits.Count)
            throw new Stop("Отсутствует обязательный атрибут SMART. Чтение остановлено.");
        return missing;
    }
}
