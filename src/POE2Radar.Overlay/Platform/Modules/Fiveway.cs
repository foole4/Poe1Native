using Vector2 = System.Numerics.Vector2;
using POE2Radar.Core.Game;

namespace POE2Radar.Overlay.Platform.Modules;

internal sealed class Fiveway : MapRun
{
    readonly bool testRun;
    string[] picked = [];
    bool mapMoveReady;
    Vector2 lastGrid;
    long movedAt;
    Vector2? liveObelisk;
    Vector2 leaveAim = new(1, 0);
    string waveAction = "иду в круг";
    int lastCheck = -1, lastObelisk = -1, programWaves, leaveMoves;
    long phaseAt, aimedAt, lootUntil, lootClickAt, hoverAt, portalAt;
    bool blinkArmed, wavesStarted, mechanicDone, hideoutClicked, portalAfk, sawRunningTimer, abandonMap, lootDone;
    long timerZeroAt, finishStandUntil;
    int lastTimerSeconds;
    long? lootClicked, lootAim;
    int lootRetries;
    readonly HashSet<long> skippedLoot = [];

    public Fiveway(PlatformOptions config, bool testRun = false) : base(config)
    {
        this.testRun = testRun;
        if (testRun) Status = "Тест 5way";
    }

    public override object? Report => new
    {
        kills = combat.Kills,
        living = combat.Living,
        target = combat.Target,
        combat = combat.Note,
        waves = programWaves,
        timer = lastTimer,
        obeliskX = liveObelisk?.X,
        obeliskY = liveObelisk?.Y,
        wave = waveAction
    };

    string? lastTimer;

    protected override RunProfile Run() => Config.FivewayProfile ?? new() { Source = "tab" };
    protected override string DeviceNode => "Domain of Timeless Conflict";
    protected override CombatProfile MapCombat() => Config.FivewayCombat ?? new();
    protected override string CleanStashName() =>
        Config.FivewayCleanStash is "Stash" or "Guild Stash" ? Config.FivewayCleanStash : "Guild Stash";
    protected override string CleanFolderName() => Config.FivewayCleanFolder?.Trim() ?? "";
    protected override string CleanTabName() => Config.FivewayCleanTab?.Trim() ?? "";
    protected override string[] MapRunKeep() =>
        (Config.FivewayKeepItems ?? []).Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()).ToArray();
    protected override int MaxAttempts() => Math.Clamp(Config.FivewayAttempts <= 0 ? 1 : Config.FivewayAttempts, 1, 6);
    protected override bool CanReenter(int portals)
    {
        if (abandonMap || portals <= 0) return false;
        int nextRemaining = MaxAttempts() - attemptsUsed;
        if (nextRemaining <= 0) return false;
        if (lastTimerSeconds > 0 && nextRemaining * 60 < lastTimerSeconds) return false;
        return true;
    }
    protected override void OnDeathReenter() => BeginPortalAfk();
    protected override void OnRevivedOnMap() => BeginPortalAfk();
    protected override string HideoutReturnNote() =>
        abandonMap || lastTimerSeconds > 0 && (MaxAttempts() - attemptsUsed) * 60 < lastTimerSeconds
            ? " · карта не успеет пройтись"
            : "";
    protected override string AttemptsEndedReason() =>
        abandonMap || lastTimerSeconds > 0 && (MaxAttempts() - attemptsUsed) * 60 < lastTimerSeconds
            ? "Карта не успеет пройтись · запускаю заново"
            : "Попытки закончились · запускаю карту заново";
    protected override bool TrackPortalLabels() => Config.FivewayTrackPortals;
    protected override int ClickWidth() => Math.Clamp(Config.FivewayAtlasClickWidth, 200, 1900);
    protected override int ClickHeight() => Math.Clamp(Config.FivewayAtlasClickHeight, 200, 1000);
    protected override bool TestMode => testRun;
    protected override bool DoClean => !testRun || Config.FivewayTestClean;
    protected override bool DoItems => !testRun || Config.FivewayTestItems;
    protected override bool DoDevice => !testRun || Config.FivewayTestDevice;
    protected override bool DoPortals => !testRun || Config.FivewayTestPortals;
    protected override bool DoMap => !testRun || Config.FivewayTestMap;

    string[] Types() =>
        (Run().Items ?? []).Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(5).ToArray();

    int TakeCount()
    {
        int count = Config.FivewayTakeCount <= 0 ? 5 : Config.FivewayTakeCount;
        return Math.Clamp(count, 1, 5);
    }

    protected override string[] Wanted() => picked.Length > 0 ? picked : Types();

    protected override bool BeforeLaunch(Context c)
    {
        if (!DoItems || picked.Length > 0) return true;
        var types = Types();
        int need = TakeCount();
        if (types.Length == 0)
        {
            Status = "Укажите предметы для запуска 5way";
            return false;
        }
        if (types.Length < need)
        {
            Status = "Нужно указать не меньше предметов, чем число взятия · " + need;
            return false;
        }

        var visible = c.Panels.Nodes.Where(n => n.IsVisible == true).ToArray();
        var bag = visible.Where(n => n.Panel == "Inventory" && n.Slot == "Рюкзак" && n.Item != null).ToArray();
        var stash = visible.Where(n => n.Panel == LaunchStashName() && n.Item != null).ToArray();
        bool Has(Poe1Live.PanelNode[] nodes, string name) =>
            nodes.Any(n => Named(n.Item?.Name, name) || Named(n.Item?.Path, name));

        var inBag = types.Where(name => Has(bag, name)).ToArray();
        if (inBag.Length >= need)
        {
            picked = Shuffle(inBag).Take(need).ToArray();
            return true;
        }

        var missing = types.Where(name => !inBag.Contains(name, StringComparer.OrdinalIgnoreCase)).ToArray();
        var available = stash.Length == 0 ? missing : missing.Where(name => Has(stash, name)).ToArray();
        if (inBag.Length + available.Length < need)
        {
            if (stash.Length == 0) return true;
            Status = "Недостаточно доступных предметов 5way · нужно " + need;
            return false;
        }
        picked = inBag.Concat(Shuffle(available).Take(need - inBag.Length)).ToArray();
        return true;
    }

    string LaunchStashName() => string.IsNullOrWhiteSpace(Run().Stash) ? "Guild Stash" : Run().Stash;

    static string[] Shuffle(string[] names)
    {
        var list = names.ToArray();
        for (int i = list.Length - 1; i > 0; i--)
        {
            int j = Random.Shared.Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
        return list;
    }

    protected override bool PortalCaption(Poe1Live.ScreenLabel label) =>
        !label.Loot && !Named(label.Text, "Map Device") && !Named(label.Text, "Устройство") &&
        Named(label.Text, DeviceNode);

    protected override void ResetRunState()
    {
        picked = [];
        mapMoveReady = false;
        movedAt = 0;
        liveObelisk = null;
        leaveAim = new(1, 0);
        waveAction = "иду в круг";
        lastCheck = lastObelisk = -1;
        programWaves = leaveMoves = 0;
        phaseAt = aimedAt = lootUntil = lootClickAt = hoverAt = portalAt = 0;
        blinkArmed = wavesStarted = mechanicDone = hideoutClicked = portalAfk = sawRunningTimer = abandonMap = lootDone = false;
        timerZeroAt = finishStandUntil = 0;
        lastTimerSeconds = 0;
        lootClicked = lootAim = null;
        lootRetries = 0;
        skippedLoot.Clear();
        lastTimer = null;
        combat.Reset(true);
    }

    FivewayWaveSettings Wave()
    {
        var wave = Config.FivewayWave ?? new();
        return wave with
        {
            Method = wave.Method == "walk" ? "walk" : "blink",
            Radius = wave.Radius is >= 40 and <= 90 ? wave.Radius : 60,
            EdgeClearance = wave.EdgeClearance is >= 1 and <= 20 ? wave.EdgeClearance : 5,
            StandBand = wave.StandBand is >= 5 and <= 40 ? wave.StandBand : 20,
            CenterClearance = wave.CenterClearance is >= 2 and <= 30 ? wave.CenterClearance : 10,
            LeaveDistance = wave.LeaveDistance is >= 3 and <= 25 ? wave.LeaveDistance : 10,
            LeaveBlinkLimit = wave.LeaveBlinkLimit is >= 1 and <= 6 ? wave.LeaveBlinkLimit : 2,
            LootWait = wave.LootWait is >= 1 and <= 120 ? wave.LootWait : 8,
            LootPickupMs = wave.LootPickupMs is >= 100 and <= 3000 ? wave.LootPickupMs : 300
        };
    }
    bool UseBlink() => Wave().Method == "blink";

    Vector2 BaseObelisk()
    {
        if (Wave().Obelisk is { } point && point.Valid() && (Math.Abs(point.X) > 1 || Math.Abs(point.Y) > 1))
            return new Vector2(point.X, point.Y);
        if (Config.FivewaySummon is { } summon && summon.Valid())
            return new Vector2(summon.X, summon.Y);
        return new Vector2(678.5f, 678.5f);
    }

    Vector2 Obelisk() => liveObelisk ?? BaseObelisk();

    protected override bool HandleMap(Context c)
    {
        if (!Named(c.Game.Name, DeviceNode) && !Named(DeviceNode, c.Game.Name))
        {
            Status = "На карте · жду Domain of Timeless Conflict";
            return false;
        }
        if (!portalAfk && !mechanicDone && UseBlink() && !Combat.HasBlink(MapCombat()))
        {
            Status = "Для блинка назначьте способность Blink в боевой системе 5way";
            return false;
        }
        if (!mapMoveReady)
        {
            c.Input.Key(81, false);
            mapMoveReady = true;
        }

        var sample = c.Live.ReadFivewayWatch(c.Game, c.Panels.Width, c.Panels.Height, diagnostics: false);
        lastTimer = sample.Timer;
        if (sample.TimerSeconds > 0) lastTimerSeconds = sample.TimerSeconds;
        if (sample.Found && sample.ObeliskX is float ox && sample.ObeliskY is float oy)
            liveObelisk = new Vector2(ox, oy);

        NoteWave(sample);
        NoteTimer(c, sample);

        var player = c.Game.Grid;
        var obelisk = Obelisk();
        float radius = ZoneRadius(sample);
        float stand = Math.Max(Wave().CenterClearance + 1, radius - Wave().EdgeClearance);
        float standMin = Math.Max(Wave().CenterClearance, stand - Wave().StandBand);
        float distance = Vector2.Distance(player, obelisk);
        bool outside = distance > radius;
        bool inStand = distance >= standMin && distance <= stand;
        bool tooClose = !outside && distance < standMin;

        if (mechanicDone)
        {
            portalAfk = false;
            return WaitThenFinish(c, obelisk);
        }

        if (portalAfk)
            return AfkAtPortal(c, sample);

        if (tooClose)
        {
            SetAction("держу кольцо", c.Now);
            MoveToward(c, RingPoint(player, obelisk, stand), stand);
            SkillsWhileMoving(c);
            Status = WaveStatus(sample, distance, liveObelisk != null);
            RecoverIfStuck(c, RingPoint(player, obelisk, stand));
            return false;
        }

        if (waveAction is "иду в круг" or "ожидание старта" or "держу кольцо")
        {
            if (sample.Check == 0 && !outside)
            {
                BeginLeave(player, obelisk, c.Now);
                LeaveCircle(c, player, obelisk, radius);
                SkillsWhileMoving(c);
                Status = WaveStatus(sample, distance, liveObelisk != null);
                return false;
            }
            if (wavesStarted && sample.Check != 0 && !outside)
            {
                Hold(c);
                SetAction("ожидание старта", c.Now);
                if (combat.TryFightInPlace(c, MapCombat()))
                    Status = combat.Note + " · " + WaveStatus(sample, distance, liveObelisk != null);
                else
                {
                    combat.KeepAuras(c, MapCombat());
                    Status = WaveStatus(sample, distance, liveObelisk != null);
                }
                return false;
            }
            if (outside || distance > stand)
            {
                SetAction("иду в круг", c.Now);
                MoveToward(c, RingPoint(player, obelisk, stand), stand);
                SkillsWhileMoving(c);
                Status = WaveStatus(sample, distance, liveObelisk != null);
                RecoverIfStuck(c, RingPoint(player, obelisk, stand));
                return false;
            }

            Hold(c);
            SetAction("ожидание старта", c.Now);
            if (combat.TryFightInPlace(c, MapCombat()))
                Status = combat.Note + " · " + WaveStatus(sample, distance, liveObelisk != null);
            else
            {
                combat.KeepAuras(c, MapCombat());
                Status = WaveStatus(sample, distance, liveObelisk != null);
            }
            return false;
        }

        Hold(c);
        if (waveAction == "выход из круга")
        {
            if (outside && (sample.Check != 0 || c.Now - phaseAt > 1200))
            {
                SetAction("возврат в круг", c.Now);
                ReturnCircle(c, player, obelisk, stand);
                SkillsWhileMoving(c);
                Status = WaveStatus(sample, distance, liveObelisk != null);
                return false;
            }
            if (!outside && leaveMoves >= Wave().LeaveBlinkLimit)
            {
                Approach.Steer(c, OutsidePoint(obelisk, radius) - player);
                SkillsWhileMoving(c);
                Status = WaveStatus(sample, distance, liveObelisk != null);
                return false;
            }
            LeaveCircle(c, player, obelisk, radius);
            SkillsWhileMoving(c);
            Status = WaveStatus(sample, distance, liveObelisk != null);
            return false;
        }

        if (inStand)
        {
            SetAction("ожидание старта", c.Now);
            Status = WaveStatus(sample, distance, liveObelisk != null);
            return false;
        }
        SetAction("возврат в круг", c.Now);
        ReturnCircle(c, player, obelisk, stand);
        SkillsWhileMoving(c);
        Status = WaveStatus(sample, distance, liveObelisk != null);
        return false;
    }

    void BeginPortalAfk()
    {
        portalAfk = true;
        sawRunningTimer = false;
        timerZeroAt = 0;
        waveAction = "афк у портала";
    }

    int RemainingAttempts() => Math.Max(1, MaxAttempts() - attemptsUsed + 1);

    void NoteTimer(Context c, Poe1Live.FivewayWatchSample sample)
    {
        if (sample.TimerSeconds > 0)
        {
            sawRunningTimer = true;
            timerZeroAt = 0;
            return;
        }
        if (sample.Timer != "00:00" && sample.TimerSeconds != 0) return;
        if (timerZeroAt == 0) timerZeroAt = c.Now;
        int wait = sawRunningTimer ? 400 : 2500;
        if (wavesStarted && sample.ObeliskState >= 5 && c.Now - timerZeroAt >= wait)
        {
            mechanicDone = true;
            if (finishStandUntil == 0) finishStandUntil = c.Now + 5000;
        }
    }

    bool WaitThenFinish(Context c, Vector2 obelisk)
    {
        c.Input.Key(81, false);
        combat.Release(c);
        if (finishStandUntil == 0) finishStandUntil = c.Now + 5000;
        if (c.Now < finishStandUntil)
        {
            Status = "Таймер 00:00 · стою 5 с · жду исчезновения монстров";
            return false;
        }
        return FinishMap(c, obelisk);
    }

    bool AfkAtPortal(Context c, Poe1Live.FivewayWatchSample sample)
    {
        c.Input.Key(81, false);
        combat.Release(c);
        SetAction("афк у портала", c.Now);

        if (mechanicDone)
            return WaitThenFinish(c, Obelisk());

        if (sample.TimerSeconds <= 0)
        {
            Status = "После смерти · стою у портала · жду таймер";
            return false;
        }

        int remaining = RemainingAttempts();
        int immortal = remaining * 60;
        string timer = string.IsNullOrEmpty(sample.Timer) ? "—" : sample.Timer;
        if (immortal < sample.TimerSeconds)
        {
            abandonMap = true;
            Status = "После смерти · бессмертия " + immortal + " с меньше таймера " + timer +
                " · стою до смерти · затем новая карта";
            return false;
        }
        if (remaining <= 3 && sample.TimerSeconds <= 160)
        {
            Status = "После смерти · стою афк у портала · попыток " + remaining + " · таймер " + timer;
            return false;
        }

        portalAfk = false;
        waveAction = "иду в круг";
        Status = "После смерти · попыток " + remaining + " · таймер " + timer + " · иду к обелиску";
        return false;
    }

    void SkillsWhileMoving(Context c) => combat.PulseSkills(c, MapCombat());

    void NoteWave(Poe1Live.FivewayWatchSample sample)
    {
        bool started = lastCheck == 1 && sample.Check == 0 && (sample.Inside || sample.Distance is <= 60);
        if (!started && lastObelisk == 0 && sample.ObeliskState >= 2 && sample.Check == 0)
            started = true;
        if (started)
        {
            programWaves++;
            wavesStarted = true;
        }
        if (sample.ObeliskState >= 2) wavesStarted = true;
        if (sample.Check >= 0) lastCheck = sample.Check;
        if (sample.ObeliskState >= 0) lastObelisk = sample.ObeliskState;
    }

    float ZoneRadius(Poe1Live.FivewayWatchSample sample) =>
        sample.Radius is float radius && radius is >= 50f and <= 70f ? radius : Wave().Radius;

    void BeginLeave(Vector2 player, Vector2 obelisk, long now)
    {
        leaveAim = player - obelisk;
        if (leaveAim.LengthSquared() < 1) leaveAim = new(1, 0);
        blinkArmed = false;
        leaveMoves = 0;
        SetAction("выход из круга", now);
    }

    void LeaveCircle(Context c, Vector2 player, Vector2 obelisk, float radius)
    {
        var dest = OutsidePoint(obelisk, radius);
        if (UseBlink()) BlinkToward(c, dest);
        else Approach.Steer(c, dest - player);
    }

    void ReturnCircle(Context c, Vector2 player, Vector2 obelisk, float stand)
    {
        var dest = NearSidePoint(obelisk, stand);
        if (UseBlink()) BlinkToward(c, dest);
        else Approach.Steer(c, dest - player);
    }

    void MoveToward(Context c, Vector2 dest, float close)
    {
        if (approach.RunTo(c, dest, Math.Max(4, close * 0.15f))) return;
        RecoverIfStuck(c, dest);
    }

    void BlinkToward(Context c, Vector2 target)
    {
        Hold(c);
        Combat.AimAt(c, target);
        if (!blinkArmed)
        {
            blinkArmed = true;
            aimedAt = c.Now;
            return;
        }
        if (c.Now - aimedAt < 60) return;
        if (!combat.TryBlinkTo(c, target, MapCombat())) return;
        blinkArmed = false;
        if (waveAction == "выход из круга") leaveMoves++;
    }

    Vector2 NearSidePoint(Vector2 obelisk, float distance)
    {
        var dir = leaveAim.LengthSquared() < 1 ? new Vector2(1, 0) : leaveAim;
        return obelisk + Vector2.Normalize(dir) * distance;
    }

    Vector2 RingPoint(Vector2 player, Vector2 obelisk, float distance)
    {
        var away = player - obelisk;
        if (away.LengthSquared() < 1) away = leaveAim;
        if (away.LengthSquared() < 1) away = new(1, 0);
        return obelisk + Vector2.Normalize(away) * distance;
    }

    Vector2 OutsidePoint(Vector2 obelisk, float radius) =>
        NearSidePoint(obelisk, radius + Wave().LeaveDistance);

    void SetAction(string action, long now)
    {
        if (waveAction == action) return;
        waveAction = action;
        phaseAt = now;
        blinkArmed = false;
    }

    string WaveStatus(Poe1Live.FivewayWatchSample sample, float distance, bool live)
    {
        string source = live ? "обелиск" : "база";
        string timer = string.IsNullOrEmpty(sample.Timer) ? "—" : sample.Timer;
        return waveAction + " · " + source + " · " + distance.ToString("0.0") +
            " · таймер " + timer + " · волн " + programWaves;
    }

    static void Hold(Context c) => c.Input.Key(81, false);

    bool FinishMap(Context c, Vector2 obelisk)
    {
        combat.Release(c);
        if (PortalPoint() == null)
        {
            Status = "Укажите координаты портала 5way";
            return false;
        }
        if (!lootDone)
            return CollectLoot(c, obelisk);
        if (PickLoot(c, 20))
            return false;
        return GoPortal(c, obelisk);
    }

    bool CollectLoot(Context c, Vector2 obelisk)
    {
        SetAction("лут", c.Now);
        const float radius = 20;
        if (PickLoot(c, radius)) return false;
        if (Vector2.Distance(c.Game.Grid, obelisk) > radius)
        {
            if (!approach.RunTo(c, obelisk, radius))
            {
                Status = "Бегу к обелиску за лутом";
                RecoverIfStuck(c, obelisk);
                return false;
            }
        }

        if (lootUntil == 0) lootUntil = c.Now + Wave().LootWait * 1000L;

        if (c.Now < lootUntil)
        {
            Hold(c);
            Status = "Жду лут · " + Math.Max(0, (lootUntil - c.Now + 999) / 1000) + " с";
            return false;
        }

        lootUntil = 0;
        lootDone = true;
        SetAction("портал", c.Now);
        Status = "Лут собран · иду к порталу";
        return false;
    }

    bool GoPortal(Context c, Vector2 obelisk)
    {
        if (PickLoot(c, 20))
        {
            lootDone = false;
            SetAction("лут", c.Now);
            Status = "Рядом остался лут · подбираю перед порталом";
            return false;
        }
        var portal = PortalPoint()!;
        var dest = new Vector2(portal.X, portal.Y);
        if (hideoutClicked && c.Now - portalAt < 4000)
        {
            Hold(c);
            Status = "Ожидание перехода в убежище";
            return false;
        }
        hideoutClicked = false;
        if (!approach.RunTo(c, dest, 10))
        {
            Status = "Бегу к порталу · " + portal.X.ToString("0") + " / " + portal.Y.ToString("0");
            RecoverIfStuck(c, dest);
            return false;
        }
        Hold(c);
        var hideout = AllLabels(c).Where(l => !l.Loot && Named(l.Text, "Undercity Hideout"))
            .OrderBy(l => l.Width * l.Height).ToArray();
        var visible = hideout.FirstOrDefault(l => TryLabelCenter(l, c.Panels, out _, out _));
        if (visible != null && TryLabelCenter(visible, c.Panels, out float x, out float y))
        {
            c.Input.Move(x, y);
            if (hoverAt == 0) hoverAt = c.Now;
            Status = "Наведение · Undercity Hideout";
            if (c.Now - hoverAt < 250) return false;
            c.Input.Click(x, y);
            hoverAt = 0;
            hideoutClicked = true;
            leftMap = true;
            portalAt = c.Now;
            Status = "Клик · Undercity Hideout";
            return false;
        }
        Status = "Ищу портал Undercity Hideout";
        return false;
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
            .Select(l => (Label: l, Grid: LootGrid(c, l)))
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
        if (choice.Grid is not { } position)
            return false;
        if (Vector2.Distance(c.Game.Grid, position) > radius)
        {
            if (!approach.RunTo(c, position, radius))
            {
                Status = "Подход к луту · " + (loot.Text ?? loot.Path);
                RecoverIfStuck(c, position);
                return true;
            }
        }
        if (Vector2.Distance(c.Game.Grid, position) > radius)
            return true;
        if (!TryLabelCenter(loot, c.Panels, out float x, out float y)) return false;
        Hold(c);
        c.Input.Move(x, y);
        if (hoverAt == 0) hoverAt = c.Now;
        Status = "Наведение · лут · " + (loot.Text ?? loot.Path);
        if (c.Now - hoverAt < Wave().LootPickupMs) return true;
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

    static Vector2? LootGrid(Context c, Poe1Live.ScreenLabel label) =>
        c.Game.Objects.FirstOrDefault(d => d.MatchesEntity(label.Entity))?.Grid;

    GridPoint? PortalPoint() =>
        Wave().Portal is { } point && point.Valid() ? point :
        Config.FivewayPortal is { } saved && saved.Valid() ? saved : null;

    void RecoverIfStuck(Context c, Vector2 dest)
    {
        if (Vector2.DistanceSquared(c.Game.Grid, lastGrid) > 0.4f)
        {
            lastGrid = c.Game.Grid;
            movedAt = c.Now;
            return;
        }
        if (movedAt == 0) movedAt = c.Now;
        if (c.Now - movedAt <= 900) return;
        if (combat.TryBlink(c, dest - c.Game.Grid, MapCombat()))
        {
            movedAt = c.Now;
            Status = combat.Note + " · застрял";
            return;
        }
        approach.Unstick(c, dest - c.Game.Grid);
        movedAt = c.Now;
        Status = "Стоим на месте · обхожу препятствие";
    }
}
