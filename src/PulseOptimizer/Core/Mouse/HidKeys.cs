namespace Pulse.Core.Mouse;

/// <summary>
/// Windows key codes to and from USB HID keyboard usages, for button binds stored on the mouse (a Logitech onboard
/// profile stores a key as a HID usage plus a modifier byte; media keys as consumer usages).
/// </summary>
public static class HidKeys
{
    static readonly Dictionary<int, int> VkToUsage = Build();
    static readonly Dictionary<int, int> UsageToVk = VkToUsage.GroupBy(p => p.Value).ToDictionary(g => g.Key, g => g.First().Key);

    static Dictionary<int, int> Build()
    {
        var d = new Dictionary<int, int>();
        for (int i = 0; i < 26; i++) d[0x41 + i] = 0x04 + i;              // A–Z
        for (int i = 1; i <= 9; i++) d[0x30 + i] = 0x1D + i;              // 1–9
        d[0x30] = 0x27;                                                    // 0
        foreach (var (vk, u) in new[]
        {
            (0x0D, 0x28), (0x1B, 0x29), (0x08, 0x2A), (0x09, 0x2B), (0x20, 0x2C), (0xBD, 0x2D), (0xBB, 0x2E), (0xDB, 0x2F),
            (0xDD, 0x30), (0xDC, 0x31), (0xBA, 0x33), (0xDE, 0x34), (0xC0, 0x35), (0xBC, 0x36), (0xBE, 0x37), (0xBF, 0x38),
            (0x14, 0x39), (0x2C, 0x46), (0x91, 0x47), (0x13, 0x48), (0x2D, 0x49), (0x24, 0x4A), (0x21, 0x4B), (0x2E, 0x4C),
            (0x23, 0x4D), (0x22, 0x4E), (0x27, 0x4F), (0x25, 0x50), (0x28, 0x51), (0x26, 0x52), (0x60, 0x62),
        }) d[vk] = u;
        for (int i = 0; i < 12; i++) d[0x70 + i] = 0x3A + i;              // F1–F12
        for (int i = 0; i < 12; i++) d[0x7C + i] = 0x68 + i;              // F13–F24
        for (int i = 1; i <= 9; i++) d[0x60 + i] = 0x58 + i;              // Num 1–9
        return d;
    }

    /// <summary>The HID modifier bit for a modifier key (Ctrl 1, Shift 2, Alt 4, Win 8; right-hand ones ×16), or 0.</summary>
    public static int ModifierBit(int vk) => vk switch
    {
        0x11 or 0xA2 => 0x01, 0x10 or 0xA0 => 0x02, 0x12 or 0xA4 => 0x04, 0x5B => 0x08,
        0xA3 => 0x10, 0xA1 => 0x20, 0xA5 => 0x40, 0x5C => 0x80, _ => 0,
    };

    /// <summary>A shortcut (modifier keys and at most one other key) as (HID usage, modifier byte); null when it can't be stored.</summary>
    public static (int Usage, int Modifiers)? FromVks(IEnumerable<int> vks)
    {
        int mods = 0, usage = 0;
        foreach (var vk in vks)
        {
            if (ModifierBit(vk) is var bit and > 0) { mods |= bit; continue; }
            if (usage != 0 || !VkToUsage.TryGetValue(vk, out usage)) return null;
        }
        return usage == 0 && mods == 0 ? null : (usage, mods);
    }

    /// <summary>The Windows keys for a stored (usage, modifiers), modifiers first.</summary>
    public static List<int> ToVks(int usage, int modifiers)
    {
        var list = new List<int>();
        foreach (var (bit, vk) in new[] { (0x01, 0x11), (0x02, 0x10), (0x04, 0x12), (0x08, 0x5B), (0x10, 0xA3), (0x20, 0xA1), (0x40, 0xA5), (0x80, 0x5C) })
            if ((modifiers & bit) != 0) list.Add(vk);
        if (usage != 0 && UsageToVk.TryGetValue(usage, out var k)) list.Add(k);
        return list;
    }

    /// <summary>Media keys: Windows key code → HID consumer usage.</summary>
    public static readonly IReadOnlyDictionary<int, int> Consumer = new Dictionary<int, int>
    {
        [0xB3] = 0xCD, [0xB0] = 0xB5, [0xB1] = 0xB6, [0xB2] = 0xB7, [0xAD] = 0xE2, [0xAF] = 0xE9, [0xAE] = 0xEA,
    };
}
