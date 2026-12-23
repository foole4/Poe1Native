namespace POE2Radar.Overlay.Platform;

internal enum UnitKind { Plugin, Module }

internal sealed record Unit(
    string Id,
    string Title,
    UnitKind Kind,
    int Hotkey,
    bool Ready,
    string Note,
    Func<PlatformOptions, bool> Enabled,
    Func<PlatformOptions, IJob>? Create);

internal static class Registry
{
    public static readonly Unit[] Units =
    [
        new("inventory", "Очистка инвентаря", UnitKind.Plugin, 0x74, true,
            "Переносит незащищённые предметы из рюкзака в указанную вкладку.",
            p => p.Inventory, p => new Plugins.InventoryHelper(p)),
        new("highlight", "Подсветка сильных модификаций", UnitKind.Plugin, 0, true,
            "Рисует рамки по снимку панелей ядра. Отдельный запуск не нужен.",
            p => p.Highlight, null),
        new("revive", "Воскрешение", UnitKind.Plugin, 0, true,
            "В свободном режиме нажимает «resurrect at checkpoint», когда персонаж умер.",
            p => p.Revive, _ => new Plugins.ReviveHelper()),
        new("mapper", "Mapper", UnitKind.Module, 0, true,
            "Исследует зону и подбирает видимый лут.",
            p => p.Mode == "mapper", p => new Modules.Map(p)),
        new("mapRun", "Запуск карты", UnitKind.Module, 0x75, true,
            "Очищает рюкзак, берёт предметы, открывает Map Device, входит в портал, воскрешает после смерти и повторяет вход, пока есть попытки и порталы. В игре F6.",
            p => p.Mode == "mapRun", p => new Modules.MapRun(p)),
        Future("act", "Act", "Полное прохождение актов будет отдельным модулем."),
        new("simulacrum", "Simulacrum", UnitKind.Module, 0x75, true,
            "Свой запуск карты: очистка, предметы, Map Device, порталы по имени созданной карты, волны, лут и выход. В игре F6 — полная цепочка, F5 — тест выбранных шагов.",
            p => p.Mode == "simulacrum", p => new Modules.Simulacrum(p)),
        new("fiveway", "5way", UnitKind.Module, 0x75, true,
            "Свой запуск Domain of Timeless Conflict: очистка, 1–5 предметов, Map Device, порталы и точки карты. В игре F6 — полная цепочка, F5 — тест выбранных шагов.",
            p => p.Mode == "fiveway", p => new Modules.Fiveway(p)),
        Future("bossRush", "BossRush", "Полное прохождение боссов будет отдельным модулем.")
    ];

    static Unit Future(string id, string title, string note) =>
        new(id, title, UnitKind.Module, 0, false, note, p => p.Mode == id,
            _ => new Modules.NotReady(title, "модуль ещё не создан"));

    public static Unit? Find(string id) => Units.FirstOrDefault(u => u.Id == id);

    public static bool KnownMode(string? mode) =>
        mode == "free" || Units.Any(u => u.Kind == UnitKind.Module && u.Id == mode);

    public static object[] Describe(PlatformOptions options) =>
        Units.Select(u => new
        {
            u.Id, u.Title, kind = u.Kind.ToString().ToLowerInvariant(),
            hotkey = u.Hotkey == 0x74 ? "F5" : u.Hotkey == 0x75 ? "F6" : "",
            u.Ready, u.Note, enabled = u.Enabled(options)
        }).ToArray();
}
