namespace ByteBridge;
public static class GpuSelection {
    // Older Intel drivers may omit CL_DEVICE_HOST_UNIFIED_MEMORY.
    public static bool Integrated(Card c) => c.Shared ||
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
