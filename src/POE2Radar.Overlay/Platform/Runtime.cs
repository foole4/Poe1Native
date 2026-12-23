using PlatformInput = global::POE2Radar.Core.Platform.Input;
using POE2Radar.Core.Game;
using POE2Radar.Overlay.Web;
using POE2Radar.Core.Pathfinding;

namespace POE2Radar.Overlay.Platform;

public sealed record GridPoint
{
    public float X { get; init; }
    public float Y { get; init; }
    public bool Valid() => float.IsFinite(X) && float.IsFinite(Y) && Math.Abs(X) <= 20000 && Math.Abs(Y) <= 20000;
}

public sealed record SimulacrumMapLayout
{
    public string Name { get; init; } = "";
    public GridPoint? Npc { get; init; }
    public GridPoint? Loot { get; init; }
    public GridPoint[] Explore { get; init; } = [];
    public bool Valid() =>
        Name is { Length: > 0 and <= 64 } &&
        (Npc == null || Npc.Valid()) &&
        (Loot == null || Loot.Valid()) &&
        (Explore == null || Explore is { Length: <= 32 } && Explore.All(p => p.Valid()));
}

public sealed record RunProfile
{
    public string Stash { get; init; } = "Guild Stash";
    public string Source { get; init; } = "maps";
    public string Folder { get; init; } = "";
    public string Tab { get; init; } = "";
    public string Section { get; init; } = "";
    public string[] Items { get; init; } = [];
    public string ExtraStash { get; init; } = "";
    public string ExtraFolder { get; init; } = "";
    public string ExtraTab { get; init; } = "";
    public string ExtraItem { get; init; } = "";
    public string[] TakeOrder { get; init; } = [];
    public bool Valid() =>
        Stash is ("Stash" or "Guild Stash") &&
        Source is ("maps" or "tab") &&
        Folder is { Length: <= 64 } && Tab is { Length: <= 64 } && Section is { Length: <= 64 } &&
        ExtraStash is { Length: <= 64 } && ExtraFolder is { Length: <= 64 } &&
        ExtraTab is { Length: <= 64 } && ExtraItem is { Length: <= 80 } &&
        (ExtraStash.Length == 0 || ExtraStash is ("Stash" or "Guild Stash")) &&
        (string.IsNullOrWhiteSpace(ExtraItem) || !string.IsNullOrWhiteSpace(ExtraTab) || !string.IsNullOrWhiteSpace(ExtraFolder)) &&
        (Items == null || Items is { Length: <= 16 } && Items.All(n => n is { Length: > 0 and <= 80 })) &&
        (TakeOrder == null || TakeOrder is { Length: <= 17 } && TakeOrder.All(n => n is { Length: > 0 and <= 80 }));
}

public sealed record FivewayWaveSettings
{
    public GridPoint Obelisk { get; init; } = new() { X = 678.5f, Y = 678.5f };
    public string Method { get; init; } = "blink";
    public float Radius { get; init; } = 60;
    public float EdgeClearance { get; init; } = 5;
    public float StandBand { get; init; } = 20;
    public float CenterClearance { get; init; } = 10;
    public float LeaveDistance { get; init; } = 10;
    public int LeaveBlinkLimit { get; init; } = 2;
    public GridPoint? Portal { get; init; }
    public int LootWait { get; init; } = 8;
    public int LootPickupMs { get; init; } = 300;
    public bool Valid() =>
        (Obelisk == null || Obelisk.Valid()) &&
        (Portal == null || Portal.Valid()) &&
        (string.IsNullOrWhiteSpace(Method) || Method is "walk" or "blink") &&
        (Radius == 0 || Radius is >= 40 and <= 90) &&
        (EdgeClearance == 0 || EdgeClearance is >= 1 and <= 20) &&
        (StandBand == 0 || StandBand is >= 5 and <= 40) &&
        (CenterClearance == 0 || CenterClearance is >= 2 and <= 30) &&
        (LeaveDistance == 0 || LeaveDistance is >= 3 and <= 25) &&
        (LeaveBlinkLimit == 0 || LeaveBlinkLimit is >= 1 and <= 6) &&
        (LootWait == 0 || LootWait is >= 1 and <= 120) &&
        (LootPickupMs == 0 || LootPickupMs is >= 100 and <= 3000);
}

public sealed record PlatformOptions
{
    public string Mode { get; init; } = "free";
    public bool Inventory { get; init; }
    public bool Map { get; init; }
    public bool Highlight { get; init; }
    public bool Revive { get; init; }
    public bool MapRun { get; init; }
    public string Stash { get; init; } = "Stash";
    public string Folder { get; init; } = "";
    public string Tab { get; init; } = "";
    public string MapStash { get; init; } = "Stash";
    public string MapTab { get; init; } = "";
    public string MapSection { get; init; } = "";
    public int MapPage { get; init; } = 1;
    public string MapName { get; init; } = "";
    public string[] MapNames { get; init; } = [];
    public string RunKind { get; init; } = "map";
    public string[] KeepItems { get; init; } = [];
    public string CleanStash { get; init; } = "";
    public string CleanFolder { get; init; } = "";
    public string CleanTab { get; init; } = "";
    public string[] MapRunKeepItems { get; init; } = [];
    public RunProfile MapProfile { get; init; } = new();
    public RunProfile SimulacrumProfile { get; init; } = new() { Source = "tab" };
    public RunProfile FivewayProfile { get; init; } = new() { Source = "tab" };
    public RunProfile BossRushProfile { get; init; } = new();
    public string AtlasNode { get; init; } = "";
    public bool TrackPortals { get; init; } = true;
    public int PortalWait { get; init; } = 1;
    public int Attempts { get; init; } = 1;
    public int AtlasClickRadius { get; init; } = 520;
    public int AtlasClickWidth { get; init; } = 1500;
    public int AtlasClickHeight { get; init; } = 780;
    public bool DrawAtlasRadius { get; init; }
    public string[] SimulacrumPortals { get; init; } =
    [
        "The Syndrome Encampment",
        "The Bridge Encampment",
        "The Bridge Enraptured",
        "Oriath Delusion",
        "Lunacy's Watch",
        "Hysteriagate"
    ];
    public GridPoint? SimulacrumNpc { get; init; }
    public GridPoint? SimulacrumLoot { get; init; }
    public GridPoint[] SimulacrumExplore { get; init; } = [];
    public SimulacrumMapLayout[] SimulacrumLayouts { get; init; } = [];
    public int SimulacrumLootWait { get; init; } = 8;
    public int SimulacrumLootPickupMs { get; init; } = 300;
    public bool SimulacrumFourteenWaves { get; init; }
    public string SimulacrumCleanStash { get; init; } = "Guild Stash";
    public string SimulacrumCleanFolder { get; init; } = "";
    public string SimulacrumCleanTab { get; init; } = "";
    public string[] SimulacrumKeepItems { get; init; } = [];
    public bool SimulacrumTrackPortals { get; init; } = true;
    public int SimulacrumAttempts { get; init; } = 3;
    public int SimulacrumAtlasClickWidth { get; init; } = 1500;
    public int SimulacrumAtlasClickHeight { get; init; } = 780;
    public bool SimulacrumDrawAtlasRadius { get; init; }
    public string FivewayCleanStash { get; init; } = "Guild Stash";
    public string FivewayCleanFolder { get; init; } = "";
    public string FivewayCleanTab { get; init; } = "";
    public string[] FivewayKeepItems { get; init; } = [];
    public int FivewayTakeCount { get; init; } = 5;
    public bool FivewayTrackPortals { get; init; } = true;
    public int FivewayAttempts { get; init; } = 3;
    public int FivewayAtlasClickWidth { get; init; } = 1500;
    public int FivewayAtlasClickHeight { get; init; } = 780;
    public bool FivewayDrawAtlasRadius { get; init; }
    public GridPoint? FivewaySummon { get; init; }
    public GridPoint?[] FivewayCrystals { get; init; } = [];
    public GridPoint? FivewayLoot { get; init; }
    public GridPoint? FivewayPortal { get; init; }
    public FivewayWaveSettings FivewayWave { get; init; } = new();
    public bool FivewayTest { get; init; }
    public bool FivewayTestClean { get; init; } = true;
    public bool FivewayTestItems { get; init; } = true;
    public bool FivewayTestDevice { get; init; } = true;
    public bool FivewayTestPortals { get; init; } = true;
    public bool FivewayTestMap { get; init; } = true;
    public CombatProfile MapperCombat { get; init; } = new();
    public CombatProfile MapRunCombat { get; init; } = new();
    public CombatProfile SimulacrumCombat { get; init; } = new();
    public CombatProfile FivewayCombat { get; init; } = new();
    public CombatProfile BossRushCombat { get; init; } = new();
    public bool SimulacrumTest { get; init; }
    public bool SimulacrumTestClean { get; init; } = true;
    public bool SimulacrumTestItems { get; init; } = true;
    public bool SimulacrumTestDevice { get; init; } = true;
    public bool SimulacrumTestPortals { get; init; } = true;
    public bool SimulacrumTestMap { get; init; } = true;
    public int[] Locked { get; init; } = [];
    public RunProfile ActiveRun() => RunKind switch
    {
        "simulacrum" => SimulacrumProfile ?? new() { Source = "tab" },
        "fiveway" => FivewayProfile ?? new() { Source = "tab" },
        "bossRush" => BossRushProfile ?? new(),
        _ => MapProfile ?? new()
    };
    public bool Valid() => Registry.KnownMode(Mode) &&
        Stash is ("Stash" or "Guild Stash") && MapStash is ("Stash" or "Guild Stash") &&
        Folder is { Length: <= 64 } && Tab is { Length: <= 64 } &&
        CleanStash is { Length: <= 64 } && CleanFolder is { Length: <= 64 } && CleanTab is { Length: <= 64 } &&
        (CleanStash.Length == 0 || CleanStash is ("Stash" or "Guild Stash")) &&
        MapTab is { Length: <= 64 } && MapSection is { Length: <= 64 } && MapName is { Length: <= 64 } &&
        AtlasNode is { Length: <= 64 } &&
        RunKind is ("map" or "simulacrum" or "fiveway" or "bossRush") &&
        (MapNames == null || MapNames is { Length: <= 32 } && MapNames.All(n => n is { Length: <= 64 })) &&
        (KeepItems == null || KeepItems is { Length: <= 32 } && KeepItems.All(n => n is { Length: > 0 and <= 80 })) &&
        (MapRunKeepItems == null || MapRunKeepItems is { Length: <= 32 } && MapRunKeepItems.All(n => n is { Length: > 0 and <= 80 })) &&
        MapProfile?.Valid() != false && SimulacrumProfile?.Valid() != false &&
        FivewayProfile?.Valid() != false && BossRushProfile?.Valid() != false &&
        MapPage is >= 1 and <= 6 && PortalWait is >= 0 and <= 6 && Attempts is >= 1 and <= 6 &&
        AtlasClickRadius is >= 0 and <= 900 &&
        AtlasClickWidth is >= 200 and <= 1900 &&
        AtlasClickHeight is >= 200 and <= 1000 &&
        (SimulacrumPortals == null || SimulacrumPortals is { Length: <= 16 } &&
            SimulacrumPortals.All(n => n is { Length: > 0 and <= 64 })) &&
        (SimulacrumNpc == null || SimulacrumNpc.Valid()) &&
        (SimulacrumLoot == null || SimulacrumLoot.Valid()) &&
        (SimulacrumExplore == null || SimulacrumExplore is { Length: <= 32 } && SimulacrumExplore.All(p => p.Valid())) &&
        (SimulacrumLayouts == null || SimulacrumLayouts is { Length: <= 16 } && SimulacrumLayouts.All(m => m.Valid())) &&
        SimulacrumLootWait is >= 1 and <= 120 &&
        (SimulacrumLootPickupMs == 0 || SimulacrumLootPickupMs is >= 100 and <= 3000) &&
        SimulacrumCleanStash is { Length: <= 64 } && SimulacrumCleanFolder is { Length: <= 64 } && SimulacrumCleanTab is { Length: <= 64 } &&
        (SimulacrumCleanStash.Length == 0 || SimulacrumCleanStash is ("Stash" or "Guild Stash")) &&
        (SimulacrumKeepItems == null || SimulacrumKeepItems is { Length: <= 32 } && SimulacrumKeepItems.All(n => n is { Length: > 0 and <= 80 })) &&
        SimulacrumAttempts is >= 1 and <= 6 &&
        SimulacrumAtlasClickWidth is >= 200 and <= 1900 &&
        SimulacrumAtlasClickHeight is >= 200 and <= 1000 &&
        FivewayCleanStash is { Length: <= 64 } && FivewayCleanFolder is { Length: <= 64 } && FivewayCleanTab is { Length: <= 64 } &&
        (FivewayCleanStash.Length == 0 || FivewayCleanStash is ("Stash" or "Guild Stash")) &&
        (FivewayKeepItems == null || FivewayKeepItems is { Length: <= 32 } && FivewayKeepItems.All(n => n is { Length: > 0 and <= 80 })) &&
        FivewayTakeCount is >= 1 and <= 5 &&
        FivewayAttempts is >= 1 and <= 6 &&
        FivewayAtlasClickWidth is >= 200 and <= 1900 &&
        FivewayAtlasClickHeight is >= 200 and <= 1000 &&
        (FivewaySummon == null || FivewaySummon.Valid()) &&
        (FivewayCrystals == null || FivewayCrystals is { Length: <= 4 } && FivewayCrystals.All(p => p == null || p.Valid())) &&
        (FivewayLoot == null || FivewayLoot.Valid()) &&
        (FivewayPortal == null || FivewayPortal.Valid()) &&
        FivewayWave?.Valid() != false &&
        MapperCombat?.Valid() != false && MapRunCombat?.Valid() != false &&
        SimulacrumCombat?.Valid() != false && FivewayCombat?.Valid() != false &&
        BossRushCombat?.Valid() != false &&
        (!Inventory || !string.IsNullOrWhiteSpace(Tab)) &&
        Locked is { Length: <= 60 } && Locked.All(i => i >= 0 && i < 60);
}

internal sealed record Context(Poe1Live.Frame Game, Poe1Live.PanelSnapshot Panels, Poe1Live.ScreenLabel[] Labels,
    Poe1Live.ScreenLabel[] OffscreenLabels, Func<Poe1Live.ScreenLabel, bool> Hover, Action Recover,
    PlatformInput Input, Poe1Settings Settings, Poe1Live Live, long Now);
internal interface IJob
{
    string Status { get; }
    object? Report => null;
    bool Step(Context context);
}

internal sealed class Runtime : IDisposable
{
    readonly Queue<(int Key, IJob Job)> queue = new();
    public bool Busy => queue.Count != 0;
    readonly PlatformInput input = new();
    readonly HashSet<int> pressed = [];
    readonly ReviveClick revive = new();
    uint zone;
    PlatformOptions? options;
    long started, resumeAfter;
    int command;
    bool pendingStart, pendingTest;
    public string Status { get; private set; } = "Ожидание";
    public object? Report { get; private set; }
    static readonly Unit[] PluginBindings = Registry.Units.Where(u => u.Kind == UnitKind.Plugin && u.Hotkey != 0 && u.Create != null).ToArray();

    public void Request(int value) => Interlocked.Exchange(ref command, value);

    void Stop(string message)
    {
        input.Reset(); resumeAfter = 0; pendingStart = false; pendingTest = false; queue.Clear(); Status = message; Report = null;
    }

    public void Tick(nint hwnd, bool active, Poe1Live.Frame? frame, Poe1Live.PanelSnapshot? panels,
        Poe1Live.ScreenLabel[] labels, Poe1Live live, Poe1Exploration explorer, Poe1Settings settings,
        int x, int y, int width, int height, long now)
    {
        lock (input)
        try
        {
            var config = settings.Platform;
            int requested = Interlocked.Exchange(ref command, 0);
            if (requested == 1) pendingStart = true;
            if (requested == 3) pendingTest = true;
            if (requested == 2) return;
            bool Edge(int key)
            {
                if (PlatformInput.Down(key)) return pressed.Add(key);
                pressed.Remove(key); return false;
            }
            bool free = config.Mode == "free";
            var requests = free ? PluginBindings.Where(b => Edge(b.Hotkey)).ToArray() : [];
            bool moduleHotkey = !free && Edge(0x75);
            bool testHotkey = config.Mode is "simulacrum" or "fiveway" && Edge(0x74);
            if (moduleHotkey)
            {
                if (queue.Count > 0 || pendingStart || pendingTest) { Stop("Стоп · F6"); return; }
                pendingStart = true;
            }
            if (testHotkey)
            {
                if (queue.Count > 0 || pendingStart || pendingTest) { Stop("Стоп · F5"); return; }
                pendingTest = true;
            }
            bool mapping = queue.TryPeek(out var running) && running.Job is Modules.Map;
            if (!active)
            {
                if (queue.Count > 0 || pendingStart || pendingTest)
                {
                    input.Release();
                    input.ClearAbort();
                    Status = queue.Count > 0 ? "Пауза · окно игры неактивно" : "Ожидание активного окна игры";
                }
                else if (free) Status = "Свободный режим · плагины по горячим клавишам";
                return;
            }
            if (input.Aborted) input.ClearAbort();
            if (queue.Count > 0 && frame != null) zone = frame.Generation;
            if (queue.Count == 0 && options != null) options = config;
            if (queue.Any(j => requests.Any(b => b.Hotkey == j.Key))) { Stop("Отменено"); return; }
            if (mapping && PlatformInput.Down(2)) resumeAfter = now + 400;
            if (mapping && now < resumeAfter)
            {
                input.Release();
                Status = "Mapper · пауза по ПКМ";
                return;
            }
            long age = Environment.TickCount64 - now;
            if (frame == null || age >= 500)
            {
                if (queue.TryPeek(out var job))
                {
                    input.Release();
                    Status = frame == null ? "Нет кадра игры" : $"Задержка кадра · {age} мс";
                }
                else if (free) Status = "Свободный режим · плагины по горячим клавишам";
                return;
            }
            if (queue.Count == 0) { zone = frame.Generation; options = config; started = now; }
            if (pendingStart)
            {
                pendingStart = false;
                pendingTest = false;
                if (free)
                    Status = "Свободный режим · плагины по горячим клавишам";
                else if (Registry.Find(config.Mode) is not { Kind: UnitKind.Module } module)
                    Status = "Неизвестный модуль";
                else if (!module.Ready || module.Create == null)
                    Status = module.Title + " · " + module.Note;
                else
                {
                    queue.Clear();
                    queue.Enqueue((0, module.Create(config)));
                    Status = module.Title;
                }
            }
            if (pendingTest)
            {
                pendingTest = false;
                if (free)
                    Status = "Свободный режим · тест доступен вне свободного режима";
                else if (config.Mode == "fiveway")
                {
                    if (!config.FivewayTest)
                        Status = "Включите тест на вкладке 5way";
                    else if (!config.FivewayTestClean && !config.FivewayTestItems &&
                        !config.FivewayTestDevice && !config.FivewayTestPortals && !config.FivewayTestMap)
                        Status = "Тест · не выбран ни один шаг";
                    else
                    {
                        queue.Clear();
                        queue.Enqueue((0, new Modules.Fiveway(config, true)));
                        Status = "Тест 5way";
                    }
                }
                else if (config.Mode == "simulacrum")
                {
                    if (!config.SimulacrumTest)
                        Status = "Включите тест на вкладке Simulacrum";
                    else if (!config.SimulacrumTestClean && !config.SimulacrumTestItems &&
                        !config.SimulacrumTestDevice && !config.SimulacrumTestPortals && !config.SimulacrumTestMap)
                        Status = "Тест · не выбран ни один шаг";
                    else
                    {
                        queue.Clear();
                        queue.Enqueue((0, new Modules.Simulacrum(config, true)));
                        Status = "Тест Simulacrum";
                    }
                }
                else
                    Status = "Тест F5 доступен только для Simulacrum и 5way";
            }
            foreach (var binding in requests)
            {
                if (binding.Enabled(config)) queue.Enqueue((binding.Hotkey, binding.Create!(config)));
                else Status = "Сначала включите плагин на вкладке «Плагины»";
            }
            if (!queue.TryPeek(out var current))
            {
                if (config.Revive && panels is { FlagOffset: not null } &&
                    (DateTimeOffset.UtcNow - panels.Time).TotalMilliseconds <= 850)
                {
                    input.Begin(hwnd, x, y, width, height, now);
                    if (revive.Try(new(frame, panels, labels, live.OffscreenLabels, live.IsCurrentHover, explorer.Recover, input, settings, live, now),
                        text => Status = text))
                        return;
                    if (Status.StartsWith("Воскрешение", StringComparison.Ordinal))
                        Status = free ? "Свободный режим · плагины по горячим клавишам" : "Ожидание";
                }
                if (free && Status is "Ожидание" or "") Status = "Свободный режим · плагины по горячим клавишам";
                return;
            }
            if (panels == null || panels.FlagOffset == null || panels.Nodes.Length == 0 || (DateTimeOffset.UtcNow - panels.Time).TotalMilliseconds > 850)
            {
                input.Release(); Status = "Ожидание панелей";
                return;
            }
            started = now;
            input.Begin(hwnd, x, y, width, height, now);
            bool done = current.Job.Step(new(frame, panels, labels, live.OffscreenLabels, live.IsCurrentHover, explorer.Recover, input, settings, live, now));
            Status = current.Job.Status + (queue.Count > 1 ? " · в очереди " + (queue.Count - 1) : "");
            Report = current.Job.Report;
            if (done) { input.Release(); queue.Dequeue(); started = now; Report = current.Job.Report; }
        }
        catch (Exception e)
        {
            if (queue.TryPeek(out var job) && job.Job is Modules.MapRun)
            {
                input.Release();
                input.ClearAbort();
                Status = e.Message;
            }
            else Stop(e.Message);
        }
    }
    public void Dispose() => input.Dispose();
}
