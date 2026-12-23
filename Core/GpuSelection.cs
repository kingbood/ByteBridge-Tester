namespace ByteBridge;
public static partial class GpuSelection {
    // A Windows LUID may change on reboot. Reject ambiguous stable keys in Pinned.
    public static string Key(Card c)=>c.PhysicalKey??Wire.Hash(Wire.Json(new{c.Vendor,c.Name,c.Bus,c.Driver,c.Bytes,c.Shared}));
    public static Card Pinned(Card[] cards,string key) {
        var matches=cards.Where(c=>Key(c)==key).ToArray();
        if(matches.Length!=1)throw new Stop("Не удалось связать GPU с предварительной проверкой. Выберите видеокарту заново.");
        return matches[0];
    }
    // Older Intel drivers may omit CL_DEVICE_HOST_UNIFIED_MEMORY.
    public static bool Integrated(Card c) => c.Shared || c.WindowsIntegrated ||
        (c.Vendor==0x8086 && (c.Name.Contains("HD Graphics",StringComparison.OrdinalIgnoreCase)
            || c.Name.Contains("Iris Plus",StringComparison.OrdinalIgnoreCase)));
    public static Card? Preferred(Card[] cards) {
        if(cards.Length==1) return cards[0];
        var candidates=cards.Where(c=>!Integrated(c)).ToArray();
        if(candidates.Length!=1) return null;
        var card=candidates[0];
        // Never guess between discrete cards or an unidentified integrated GPU.
        return card.Vendor==0x10de ||
            (card.Vendor==0x1002 && card.Name.Contains("Radeon RX",StringComparison.OrdinalIgnoreCase))
            ? card : null;
    }
}
