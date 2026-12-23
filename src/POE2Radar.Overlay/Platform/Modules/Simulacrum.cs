using System.Text.RegularExpressions;
using Vector2 = System.Numerics.Vector2;
using POE2Radar.Core.Game;
using POE2Radar.Core.Pathfinding;

namespace POE2Radar.Overlay.Platform.Modules;

internal sealed class Simulacrum : MapRun
{
    readonly bool testRun;

    public Simulacrum(PlatformOptions config, bool testRun = false) : base(config)
    {
        this.testRun = testRun;
        if (testRun) Status = "Тест Simulacrum";
    }

    static readonly Regex WaveText = new(@"Wa(?:ve|we)\s*(\d+)\s*/\s*15", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly string[] DefaultPortals =
    [
        "The Syndrome Encampment",
        "The Bridge Encampment",
        "The Bridge Enraptured",
        "Oriath Delusion",
        "Lunacy's Watch",
        "Hysteriagate"
    ];

    enum Phase { Npc, Start, Explore, Loot, Plaque, Finish, Leave }

    string mapName = "";
    string mapInstance = "";
    Phase phase = Phase.Npc;
    int expectedWave = 1;
    int startedWave;
    int exploreIndex;
    long lootUntil, plaqueClickAt, portalAt, hoverAt, movedAt, lootClickAt;
    long? lootClicked, lootAim;
    int lootRetries, stuckSkips;
    readonly HashSet<long> skippedLoot = [];
    Vector2 lastGrid;
    bool plaqueClicked, portalPressed, hideoutClicked, mapMoveReady, mapCounted, finishLoot;
    int wavesCompleted, totalWaves, mapsStarted, mapsCompleted;

    protected override RunProfile Run() => Config.SimulacrumProfile ?? new() { Source = "tab" };
    protected override string DeviceNode => "Simulacrum";
    protected override CombatProfile MapCombat() => Config.SimulacrumCombat ?? new();
    protected override string CleanStashName() =>
        Config.SimulacrumCleanStash is "Stash" or "Guild Stash" ? Config.SimulacrumCleanStash : "Guild Stash";
    protected override string CleanFolderName() => Config.SimulacrumCleanFolder?.Trim() ?? "";
    protected override string CleanTabName() => Config.SimulacrumCleanTab?.Trim() ?? "";
    protected override string[] MapRunKeep() =>
        (Config.SimulacrumKeepItems ?? []).Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()).ToArray();
    protected override string[] Wanted() =>
        (Run().Items ?? []).Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()).ToArray();
    protected override int MaxAttempts() => Math.Clamp(Config.SimulacrumAttempts <= 0 ? 1 : Config.SimulacrumAttempts, 1, 6);
    protected override bool TrackPortalLabels() => Config.SimulacrumTrackPortals;
    protected override int ClickWidth() => Math.Clamp(Config.SimulacrumAtlasClickWidth, 200, 1900);
    protected override int ClickHeight() => Math.Clamp(Config.SimulacrumAtlasClickHeight, 200, 1000);
    protected override bool TestMode => testRun;
    protected override bool DoClean => !testRun || Config.SimulacrumTestClean;
    protected override bool DoItems => !testRun || Config.SimulacrumTestItems;
    protected override bool DoDevice => !testRun || Config.SimulacrumTestDevice;
    protected override bool DoPortals => !testRun || Config.SimulacrumTestPortals;
    protected override bool DoMap => !testRun || Config.SimulacrumTestMap;

    string[] PortalNames()
    {
        var names = (Config.SimulacrumPortals ?? [])
            .Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        return names.Length > 0 ? names : DefaultPortals;
    }

    bool KnownPortal(string? text) =>
        !string.IsNullOrWhiteSpace(text) && PortalNames().Any(n => Named(text, n) || Named(n, text));

    protected override bool PortalCaption(Poe1Live.ScreenLabel label)
    {
        if (label.Loot || Named(label.Text, "Map Device") || Named(label.Text, "Устройство")) return false;
        if (mapName.Length > 0) return Named(label.Text, mapName) || Named(mapName, label.Text ?? "");
        return KnownPortal(label.Text);
    }

    protected override void RememberPortal(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        mapName = name.Trim();
    }

    protected override void ResetRunState()
    {
        if (mapCounted && startedWave > 0) mapsCompleted++;
        mapName = "";
        mapInstance = "";
        ResetMapState();
    }

    void ResetMapState()
    {
        phase = Phase.Npc;
        expectedWave = 1;
        startedWave = 0;
        finishLoot = false;
        exploreIndex = 0;
        lootUntil = plaqueClickAt = portalAt = hoverAt = movedAt = lootClickAt = 0;
        lootClicked = lootAim = null;
        lootRetries = stuckSkips = 0;
        skippedLoot.Clear();
        plaqueClicked = portalPressed = hideoutClicked = mapMoveReady = mapCounted = false;
        totalWaves += wavesCompleted;
        wavesCompleted = 0;
        combat.Reset(true);
    }

    SimulacrumMapLayout? Layout()
    {
        var layouts = Config.SimulacrumLayouts ?? [];
        if (mapName.Length == 0) return null;
        return layouts.FirstOrDefault(m =>
            !string.IsNullOrWhiteSpace(m.Name) &&
            (Named(m.Name, mapName) || Named(mapName, m.Name) ||
             string.Equals(m.Name.Trim(), mapName, StringComparison.OrdinalIgnoreCase)));
    }

    GridPoint? Npc() => Layout()?.Npc is { } p && p.Valid() ? p : null;
    GridPoint? LootSpot() => Layout()?.Loot is { } p && p.Valid() ? p : null;
    GridPoint[] Explore() => (Layout()?.Explore ?? []).Where(p => p.Valid()).ToArray();
    int LootWaitMs() => Math.Clamp(Config.SimulacrumLootWait <= 0 ? 8 : Config.SimulacrumLootWait, 1, 120) * 1000;
    int LootPickupMs() => Math.Clamp(Config.SimulacrumLootPickupMs <= 0 ? 300 : Config.SimulacrumLootPickupMs, 100, 3000);

    static string MapInstance(Poe1Live.Frame game) =>
        game.InstanceId is int id && id != 0 ? "id:" + id :
        game.AreaHash is uint hash && hash != 0 ? "hash:" + hash : "";

    bool AltarReady(Context c) =>
        AllLabels(c).Any(l => !l.Loot && Named(l.Text, "Altar of Lies"));

    protected override string HideoutReturnNote() =>
        " · продолжаю волну " + startedWave + "/15" +
        (mapInstance.Length > 0 ? " · карта " + mapInstance : "");

    protected override bool HandleMap(Context c)
    {
        if (mapName.Length == 0 && KnownPortal(c.Game.Name)) mapName = c.Game.Name.Trim();
        if (mapName.Length == 0)
        {
            Status = "Не определено имя карты · жду название зоны";
            return false;
        }
        var instance = MapInstance(c.Game);
        if (instance.Length > 0)
        {
            if (mapInstance.Length == 0) mapInstance = instance;
            else if (!string.Equals(mapInstance, instance, StringComparison.Ordinal))
            {
                ResetMapState();
                mapInstance = instance;
                Status = "Новая карта · " + instance + " · начинаю с волны 1";
                return false;
            }
        }
        if (!mapCounted)
        {
            mapCounted = true;
            mapsStarted++;
        }
        if (Npc() == null || LootSpot() == null || Explore().Length == 0)
        {
            Status = "Укажите координаты для карты · " + mapName;
            return false;
        }

        if (!mapMoveReady)
        {
            c.Input.Key(81, false);
            mapMoveReady = true;
        }

        if (phase == Phase.Leave) return LeaveMap(c);

        if (!Config.SimulacrumFourteenWaves && AltarReady(c) && phase != Phase.Loot)
        {
            combat.Release(c);
            finishLoot = true;
            wavesCompleted = Math.Max(wavesCompleted, 15);
            phase = Phase.Loot;
            lootUntil = 0;
            Status = "Altar of Lies · волна 15 пройдена · собираю лут";
            return false;
        }

        var plaque = FindPlaque(c);
        if (plaque?.Wave > 0 && startedWave == 0 && phase is Phase.Npc or Phase.Start)
            expectedWave = plaque.Wave;
        combat.Observe(c);
        if (phase is Phase.Explore or Phase.Finish)
            combat.KeepAuras(c, MapCombat());
        if (startedWave > 0 && startedWave < 15 && plaque != null && phase == Phase.Explore)
        {
            combat.Release(c);
            wavesCompleted = Math.Max(wavesCompleted, startedWave);
            phase = Phase.Loot;
        }

        return phase switch
        {
            Phase.Npc => GoNpc(c),
            Phase.Start => StartWave(c),
            Phase.Explore => ExploreMap(c),
            Phase.Loot => CollectLoot(c),
            Phase.Plaque => GoPlaque(c),
            Phase.Finish => FinishStub(c),
            _ => LeaveMap(c)
        };
    }

    bool GoNpc(Context c)
    {
        var npc = Npc()!;
        if (!approach.RunTo(c, new Vector2(npc.X, npc.Y), 8))
        {
            Status = "Бегу к НПС запуска волны · " + npc.X.ToString("0") + " / " + npc.Y.ToString("0");
            RecoverIfStuck(c, new Vector2(npc.X, npc.Y));
            return false;
        }
        phase = Phase.Start;
        Status = "Ищу табличку Wave " + expectedWave + "/15";
        return false;
    }

    bool StartWave(Context c)
    {
        var plaque = FindPlaque(c);
        if (plaqueClicked)
        {
            if (plaque != null && c.Now - plaqueClickAt < 2500)
            {
                Status = "Жду исчезновения таблички Wave " + expectedWave + "/15";
                return false;
            }
            if (plaque != null)
            {
                plaqueClicked = false;
                Status = "Табличка Wave " + expectedWave + "/15 осталась · повтор клика";
                return ClickPlaque(c, plaque);
            }
            plaqueClicked = false;
            startedWave = expectedWave;
            if (startedWave >= 15)
            {
                phase = Config.SimulacrumFourteenWaves ? Phase.Leave : Phase.Finish;
                Status = Config.SimulacrumFourteenWaves
                    ? "Волна 15/15 запущена · выхожу с карты"
                    : "Волна 15/15 запущена · жду признак прохождения";
                return false;
            }
            expectedWave = startedWave + 1;
            phase = Phase.Explore;
            Status = "Волна " + startedWave + "/15 запущена · исследую карту" + StatsTail();
            return false;
        }
        if (plaque == null)
        {
            Status = "Ищу табличку Strangely Familiar Entity · Wave " + expectedWave + "/15";
            var npc = Npc()!;
            if (!approach.RunTo(c, new Vector2(npc.X, npc.Y), 8)) RecoverIfStuck(c, new Vector2(npc.X, npc.Y));
            combat.PulseSkills(c, Config.SimulacrumCombat ?? new());
            return false;
        }
        return ClickPlaque(c, plaque);
    }

    bool ExploreMap(Context c)
    {
        if (combat.TryFight(c, approach, Config.SimulacrumCombat ?? new()))
        {
            Status = combat.Note + " · волна " + startedWave + "/15" + StatsTail();
            return false;
        }
        var points = Explore();
        var point = points[exploreIndex % points.Length];
        var dest = new Vector2(point.X, point.Y);
        if (approach.RunTo(c, dest, 8) ||
            (Vector2.Distance(c.Game.Grid, dest) <= 18 && stuckSkips >= 2))
        {
            exploreIndex = (exploreIndex + 1) % points.Length;
            stuckSkips = 0;
            Status = "Исследование · точка " + (exploreIndex + 1) + "/" + points.Length + StatsTail();
            return false;
        }
        combat.PulseSkills(c, Config.SimulacrumCombat ?? new());
        Status = "Исследование · жду Wave " + expectedWave + "/15 · точка " + ((exploreIndex % points.Length) + 1) + "/" + points.Length + StatsTail();
        if (RecoverIfStuck(c, dest) && ++stuckSkips >= 3)
        {
            exploreIndex = (exploreIndex + 1) % points.Length;
            stuckSkips = 0;
            Status = "Исследование · пропускаю точку · жду Wave " + expectedWave + "/15" + StatsTail();
        }
        return false;
    }

    bool CollectLoot(Context c)
    {
        combat.Release(c);
        var loot = LootSpot()!;
        var spot = new Vector2(loot.X, loot.Y);
        const float radius = 20;
        if (Vector2.Distance(c.Game.Grid, spot) > radius)
        {
            if (!approach.RunTo(c, spot, radius))
            {
                Status = "Бегу к луту · Wave " + expectedWave + "/15 · " +
                    loot.X.ToString("0") + " / " + loot.Y.ToString("0");
                RecoverIfStuck(c, spot);
                return false;
            }
        }

        if (lootUntil == 0) lootUntil = c.Now + LootWaitMs();
        if (PickLoot(c, radius)) return false;

        bool waiting = c.Now < lootUntil;
        bool nearby = VisibleLoot(c).Length > 0;
        if (waiting || nearby)
        {
            c.Input.Key(81, false);
            Status = waiting
                ? "Жду лут · " + Math.Max(0, (lootUntil - c.Now + 999) / 1000) + " с"
                : "Подбираю оставшийся лут";
            return false;
        }

        lootUntil = 0;
        if (finishLoot)
        {
            phase = Phase.Leave;
            Status = "Лут собран · выхожу с карты";
            return false;
        }
        phase = Phase.Plaque;
        Status = "Лут собран · бегу к табличке Wave " + expectedWave + "/15";
        return false;
    }

    bool GoPlaque(Context c)
    {
        combat.Release(c);
        if (VisibleLoot(c).Length > 0)
        {
            phase = Phase.Loot;
            lootUntil = 0;
            Status = "Остался видимый лут · подбираю перед волной";
            return CollectLoot(c);
        }
        if (plaqueClicked) return StartWave(c);
        var plaque = FindPlaque(c);
        if (plaque == null)
        {
            Status = "Табличка Wave " + expectedWave + "/15 пропала · ищу снова";
            var npc = Npc()!;
            approach.RunTo(c, new Vector2(npc.X, npc.Y), 8);
            RecoverIfStuck(c, new Vector2(npc.X, npc.Y));
            return false;
        }
        return ClickPlaque(c, plaque);
    }

    bool FinishStub(Context c)
    {
        if (AltarReady(c))
        {
            finishLoot = true;
            wavesCompleted = Math.Max(wavesCompleted, 15);
            phase = Phase.Loot;
            lootUntil = 0;
            Status = "Altar of Lies · волна 15 пройдена · собираю лут";
            return false;
        }
        if (combat.TryFight(c, approach, Config.SimulacrumCombat ?? new()))
        {
            Status = combat.Note + " · волна 15/15" + StatsTail();
            return false;
        }
        var points = Explore();
        var point = points[exploreIndex % points.Length];
        var dest = new Vector2(point.X, point.Y);
        if (approach.RunTo(c, dest, 8) ||
            (Vector2.Distance(c.Game.Grid, dest) <= 18 && stuckSkips >= 2))
        {
            exploreIndex = (exploreIndex + 1) % points.Length;
            stuckSkips = 0;
        }
        Status = "Волна 15/15 · жду Altar of Lies" + StatsTail();
        RecoverIfStuck(c, dest);
        return false;
    }

    bool LeaveMap(Context c)
    {
        combat.Release(c);
        if (VisibleLoot(c).Length > 0)
        {
            finishLoot = true;
            phase = Phase.Loot;
            lootUntil = 0;
            Status = "Перед выходом остался видимый лут · подбираю";
            return CollectLoot(c);
        }
        wavesCompleted = Math.Max(wavesCompleted, startedWave);
        c.Input.Key(81, false);
        var hideout = AllLabels(c).Where(l => !l.Loot && (Named(l.Text, "Undercity Hideout") || Named(l.Text, "Hideout")))
            .OrderBy(l => l.Width * l.Height).ToArray();
        var visible = hideout.FirstOrDefault(l => TryLabelCenter(l, c.Panels, out _, out _));
        if (visible != null && TryLabelCenter(visible, c.Panels, out float x, out float y))
        {
            c.Input.Move(x, y);
            if (hoverAt == 0) hoverAt = c.Now;
            Status = "Наведение · портал убежища";
            if (c.Now - hoverAt < 250) return false;
            c.Input.Click(x, y);
            hoverAt = 0;
            hideoutClicked = true;
            leftMap = true;
            portalAt = c.Now;
            Pause(c);
            Status = "Клик · Undercity Hideout";
            return false;
        }
        if (hideoutClicked && c.Now - portalAt < 4000)
        {
            Status = "Ожидание перехода в убежище";
            return false;
        }
        hideoutClicked = false;
        if (!portalPressed || c.Now - portalAt > 2500)
        {
            c.Input.Tap(0x38);
            portalPressed = true;
            portalAt = c.Now;
            Pause(c);
            Status = "Ставлю портал · клавиша 8";
            return false;
        }
        Status = "Ищу портал Undercity Hideout";
        return false;
    }

    bool ClickPlaque(Context c, Plaque plaque)
    {
        if (plaque.Grid is { } grid && !approach.InRange(c, grid, plaque.Label != null, 10))
        {
            Status = "Подход к табличке Wave " + expectedWave + "/15";
            RecoverIfStuck(c, grid);
            return false;
        }
        if (plaque.Grid == null)
        {
            var npc = Npc()!;
            if (!approach.RunTo(c, new Vector2(npc.X, npc.Y), 8))
            {
                Status = "Бегу к табличке Wave " + expectedWave + "/15";
                RecoverIfStuck(c, new Vector2(npc.X, npc.Y));
                return false;
            }
        }

        float x = 0, y = 0;
        string target = "";
        if (!TryPlaqueClick(c, plaque, out x, out y, out target))
        {
            var aimGrid = plaque.Grid ?? (Npc() is { } npc ? new Vector2(npc.X, npc.Y) : c.Game.Grid);
            if (!TryGridScreen(c, aimGrid, -48, out x, out y) && !TryGridScreen(c, aimGrid, out x, out y))
            {
                Status = "Табличка Wave " + expectedWave + "/15 · ищу текст на экране";
                return false;
            }
            c.Input.Key(81, false);
            c.Input.Move(x, y);
            if (hoverAt == 0) hoverAt = c.Now;
            Status = "Наведение · ищу Strangely Familiar Entity / Wave " + expectedWave + "/15";
            if (c.Now - hoverAt < 350) return false;
            var revealed = c.Live.ReadWavePlaque(c.Panels.Width, c.Panels.Height);
            if (!TryPlaqueClick(c, plaque with { Ui = revealed ?? plaque.Ui }, out x, out y, out target))
            {
                Status = "Жду текст Strangely Familiar Entity или Wave " + expectedWave + "/15";
                return false;
            }
        }

        c.Input.Key(81, false);
        c.Input.Move(x, y);
        if (hoverAt == 0) hoverAt = c.Now;
        Status = "Наведение · " + target;
        if (c.Now - hoverAt < 250) return false;

        var seen = c.Live.ReadWavePlaque(c.Panels.Width, c.Panels.Height);
        if (seen is { Wave: > 0 })
        {
            if (startedWave > 0 && seen.Wave != startedWave + 1 && seen.Wave != expectedWave)
            {
                Status = "Табличка Wave " + seen.Wave + "/15 · жду Wave " + expectedWave + "/15";
                return false;
            }
            expectedWave = seen.Wave;
        }
        if (!TryPlaqueClick(c, plaque with { Ui = seen ?? plaque.Ui }, out x, out y, out target))
        {
            Status = "Жду текст Strangely Familiar Entity или Wave " + expectedWave + "/15";
            return false;
        }

        c.Input.Move(x, y);
        c.Input.Click(x, y);
        hoverAt = 0;
        plaqueClicked = true;
        plaqueClickAt = c.Now;
        phase = Phase.Start;
        Pause(c);
        Status = "Клик · " + target + " · " + (int)x + "," + (int)y;
        return false;
    }

    static bool PlaqueTextBox(float w, float h, int width, int height) =>
        w >= 8 && h >= 6 && w < width * 0.25f && h < height * 0.04f;

    static bool TryPlaqueClick(Context c, Plaque plaque, out float x, out float y, out string target)
    {
        x = y = 0;
        target = "";
        if (plaque.Ui is { } ui && PlaqueTextBox(ui.Width, ui.Height, c.Panels.Width, c.Panels.Height) &&
            ui.Name.Contains("Strangely Familiar Entity", StringComparison.OrdinalIgnoreCase))
        {
            x = ui.X + ui.Width / 2;
            y = ui.Y + ui.Height / 2;
            if (x >= 2 && y >= 2 && x < c.Panels.Width - 2 && y < c.Panels.Height - 2)
            {
                target = "Strangely Familiar Entity";
                return true;
            }
        }
        if (plaque.Label is { } label && Named(label.Text, "Strangely Familiar Entity") &&
            PlaqueTextBox(label.Width, label.Height, c.Panels.Width, c.Panels.Height) &&
            TryLabelCenter(label, c.Panels, out x, out y))
        {
            target = "Strangely Familiar Entity";
            return true;
        }
        if (plaque.Ui is { } waveUi && PlaqueTextBox(waveUi.Width, waveUi.Height, c.Panels.Width, c.Panels.Height) &&
            (waveUi.Name.Contains("Wave", StringComparison.OrdinalIgnoreCase) ||
             waveUi.Name.Contains("Wawe", StringComparison.OrdinalIgnoreCase)))
        {
            x = waveUi.X + waveUi.Width / 2;
            y = waveUi.Y + waveUi.Height / 2;
            if (x >= 2 && y >= 2 && x < c.Panels.Width - 2 && y < c.Panels.Height - 2)
            {
                target = waveUi.Name;
                return true;
            }
        }
        if (plaque.Label is { } waveLabel && WaveText.IsMatch(waveLabel.Text ?? "") &&
            PlaqueTextBox(waveLabel.Width, waveLabel.Height, c.Panels.Width, c.Panels.Height) &&
            TryLabelCenter(waveLabel, c.Panels, out x, out y))
        {
            target = waveLabel.Text ?? "Wave";
            return true;
        }
        return false;
    }

    Plaque? FindPlaque(Context c)
    {
        bool NamedPlaque(string? text) =>
            Named(text, "Strangely Familiar Entity") ||
            Named(text, "Familiar Entity") ||
            Named(text, "Interact to start the next wave") ||
            WaveText.IsMatch(text ?? "");

        var ui = c.Live.ReadWavePlaque(c.Panels.Width, c.Panels.Height);
        var label = AllLabels(c).Where(l => !l.Loot && NamedPlaque(l.Text))
            .OrderBy(l => TryLabelCenter(l, c.Panels, out _, out _) ? 0 : 1)
            .ThenBy(l => Named(l.Text, "Strangely Familiar Entity") ? 0 : 1)
            .ThenBy(l => l.Width * l.Height).FirstOrDefault();
        if (label == null && ui == null) return null;
        Vector2? grid = null;
        if (label is { Entity: not 0 })
            grid = c.Game.Objects.FirstOrDefault(d => d.MatchesEntity(label.Entity))?.Grid;
        if (grid == null)
        {
            var npc = Npc();
            if (npc != null)
                grid = c.Game.Objects.Where(d => d.Grid.HasValue)
                    .OrderBy(d => Vector2.DistanceSquared(d.Grid.GetValueOrDefault(), new Vector2(npc.X, npc.Y)))
                    .FirstOrDefault(d => Vector2.Distance(d.Grid.GetValueOrDefault(), new Vector2(npc.X, npc.Y)) <= 18)
                    ?.Grid;
        }
        return new(label, ui, grid, ui?.Wave ?? 0);
    }

    bool PickLoot(Context c, float radius)
    {
        var candidates = VisibleLoot(c);
        if (lootClicked is long id)
        {
            if (candidates.Any(l => l.Entity == id))
            {
                if (c.Now - lootClickAt < 1800) return true;
                if (++lootRetries >= 3)
                {
                    skippedLoot.Add(id);
                    lootClicked = null;
                    lootRetries = 0;
                    lootAim = null;
                    hoverAt = 0;
                }
            }
            else
            {
                lootClicked = null;
                lootRetries = 0;
            }
        }
        var ranked = candidates
            .Where(l => !skippedLoot.Contains(l.Entity))
            .Select(l => (Label: l, Grid: c.Game.Objects.FirstOrDefault(d => d.MatchesEntity(l.Entity))?.Grid))
            .OrderBy(t => t.Grid is { } grid ? Vector2.DistanceSquared(c.Game.Grid, grid) : float.MaxValue).ToArray();
        var locked = lootAim is long aim ? ranked.FirstOrDefault(t => t.Label.Entity == aim) : default;
        var choice = locked.Label != null ? locked : ranked.FirstOrDefault();
        if (choice.Label is not { } loot)
        {
            if (candidates.Length > 0 && skippedLoot.Count > 0)
            {
                skippedLoot.Clear();
                lootAim = null;
                hoverAt = 0;
                return true;
            }
            lootAim = null;
            hoverAt = 0;
            return false;
        }
        if (lootAim != loot.Entity)
        {
            lootAim = loot.Entity;
            hoverAt = 0;
        }
        if (choice.Grid is { } position && Vector2.Distance(c.Game.Grid, position) > radius)
        {
            if (!approach.RunTo(c, position, radius))
            {
                Status = "Подход к луту · " + (loot.Text ?? loot.Path);
                RecoverIfStuck(c, position);
                return true;
            }
        }
        if (!TryLabelCenter(loot, c.Panels, out float x, out float y)) return false;
        c.Input.Key(81, false);
        c.Input.Move(x, y);
        if (hoverAt == 0) hoverAt = c.Now;
        Status = "Наведение · лут · " + (loot.Text ?? loot.Path);
        if (c.Now - hoverAt < LootPickupMs()) return true;
        c.Input.Click(x, y);
        hoverAt = 0;
        lootAim = null;
        lootClicked = loot.Entity;
        lootClickAt = c.Now;
        Status = "Клик · лут · " + (loot.Text ?? loot.Path);
        return true;
    }

    Poe1Live.ScreenLabel[] VisibleLoot(Context c) =>
        c.Labels.Where(l => l.Loot && l.Entity != 0 && TryLabelCenter(l, c.Panels, out _, out _)).ToArray();

    bool RecoverIfStuck(Context c, Vector2? toward = null)
    {
        if (Vector2.DistanceSquared(c.Game.Grid, lastGrid) > 0.4f)
        {
            lastGrid = c.Game.Grid;
            movedAt = c.Now;
            return false;
        }
        if (movedAt == 0) movedAt = c.Now;
        if (c.Now - movedAt <= 900) return false;
        if (combat.TryBlink(c, toward is { } blinkTo ? blinkTo - c.Game.Grid : null, Config.SimulacrumCombat ?? new()))
        {
            movedAt = c.Now;
            Status = combat.Note + " · застрял";
            return true;
        }
        approach.Unstick(c, toward is { } dest ? dest - c.Game.Grid : null);
        movedAt = c.Now;
        Status = "Стоим на месте · обхожу препятствие";
        return true;
    }

    string StatsTail() =>
        " · убито " + combat.Kills + " · живых " + combat.Living +
        " · волн " + wavesCompleted + "/15 · всего волн " + (totalWaves + wavesCompleted);

    public override object? Report => new
    {
        map = mapName,
        instance = mapInstance,
        phase = phase.ToString(),
        wave = startedWave,
        expectedWave,
        wavesCompleted,
        totalWaves = totalWaves + wavesCompleted,
        mapsStarted,
        mapsCompleted,
        kills = combat.Kills,
        living = combat.Living,
        target = combat.Target,
        combat = combat.Note
    };

    static bool TryGridScreen(Context c, Vector2 grid, out float x, out float y) =>
        TryGridScreen(c, grid, 0, out x, out y);

    static bool TryGridScreen(Context c, Vector2 grid, float lift, out float x, out float y)
    {
        x = y = 0;
        var center = new Vector2(c.Panels.Width / 2f, c.Panels.Height / 2f);
        float scale = c.Settings.MoveScale * c.Panels.Height / 1080f;
        var matrix = MapProjection.PanelTransform(Vector2.Zero, Vector2.Zero, scale);
        var point = center + Vector2.TransformNormal(grid - c.Game.Grid, matrix);
        x = point.X;
        y = point.Y + lift;
        return x >= 2 && y >= 2 && x < c.Panels.Width - 2 && y < c.Panels.Height - 2;
    }

    sealed record Plaque(Poe1Live.ScreenLabel? Label, Poe1Live.WavePlaque? Ui, Vector2? Grid, int Wave);
}
