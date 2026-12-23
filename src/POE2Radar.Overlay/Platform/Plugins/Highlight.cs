using POE2Radar.Core.Game;

namespace POE2Radar.Overlay.Platform.Plugins;

/// <summary>
/// Passive overlay plugin. Item data comes from the core panel snapshot.
/// </summary>
internal static class Highlight
{
    public static bool GoodItem(Poe1Live.PanelItem? item)
    {
        if (item?.Properties?.Affixes is not { Length: > 0 } affixes) return false;
        int explicitCount = 0, strong = 0;
        foreach (var affix in affixes)
        {
            if (affix.Vector != Poe1Offsets.ItemMods.Explicit) continue;
            explicitCount++;
            if (Strong(affix.Id)) strong++;
        }
        return strong >= 2 || explicitCount >= 5 && strong >= 1;
    }

    static bool Strong(string id) =>
        id.Contains("Life", StringComparison.OrdinalIgnoreCase) ||
        id.Contains("Resist", StringComparison.OrdinalIgnoreCase) ||
        id.Contains("Attribute", StringComparison.OrdinalIgnoreCase) ||
        id.Contains("EnergyShield", StringComparison.OrdinalIgnoreCase) ||
        id.Contains("Movement", StringComparison.OrdinalIgnoreCase) ||
        id.Contains("SpellDamage", StringComparison.OrdinalIgnoreCase) ||
        id.Contains("AttackSpeed", StringComparison.OrdinalIgnoreCase) ||
        id.Contains("Critical", StringComparison.OrdinalIgnoreCase) ||
        id.Contains("Mana", StringComparison.OrdinalIgnoreCase);
}
