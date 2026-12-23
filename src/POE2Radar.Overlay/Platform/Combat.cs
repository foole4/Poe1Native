using Vector2 = System.Numerics.Vector2;
using POE2Radar.Core.Game;
using POE2Radar.Core.Pathfinding;

namespace POE2Radar.Overlay.Platform;

internal sealed class Combat
{
    public const int MoveVk = 81;
    static readonly Dictionary<string, int> Keys = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Q"] = 81, ["W"] = 87, ["E"] = 69, ["R"] = 82, ["T"] = 84,
        ["1"] = 0x31, ["2"] = 0x32, ["3"] = 0x33, ["4"] = 0x34, ["5"] = 0x35
    };

    readonly HashSet<long> seenAlive = [];
    readonly HashSet<long> countedDead = [];
    readonly HashSet<int> held = [];
    readonly Dictionary<int, long> tappedAt = [];
    long targetId, hoverAt, blinkAt;
    Vector2 lastGrid;
    long movedAt;
    CombatProfile? active;

    public int Kills { get; private set; }
    public int Living { get; private set; }
    public string Target { get; private set; } = "";
    public string Note { get; private set; } = "";

    public static int HuntRadius(CombatProfile o) => Math.Clamp(o.HuntRadius <= 0 ? 65 : o.HuntRadius, 10, 400);
    public static int AimRadius(CombatProfile o) => Math.Clamp(o.AimRadius <= 0 ? HuntRadius(o) : o.AimRadius, 8, 400);

    public static CombatKey[] Bindings(CombatProfile o)
    {
        var keys = o.Keys is { Length: > 0 } list ? list : CombatKey.Defaults();
        return CombatKey.Normalize(keys);
    }

    public static CombatFlask[] FlaskBindings(CombatProfile o)
    {
        var flasks = o.Flasks is { Length: > 0 } list ? list : CombatFlask.Defaults();
        return CombatFlask.Normalize(flasks);
    }

    public void Reset(bool keepKills = false)
    {
        seenAlive.Clear();
        countedDead.Clear();
        held.Clear();
        tappedAt.Clear();
        targetId = hoverAt = blinkAt = movedAt = 0;
        active = null;
        if (!keepKills) Kills = 0;
        Living = 0;
        Target = Note = "";
    }

    public void Observe(Context c)
    {
        var living = LivingMonsters(c).ToArray();
        Living = living.Length;
        var alive = living.Select(m => m.Id).ToHashSet();
        foreach (var id in seenAlive)
        {
            if (alive.Contains(id) || !countedDead.Add(id)) continue;
            Kills++;
        }
        seenAlive.Clear();
        foreach (var id in alive) seenAlive.Add(id);
        if (targetId != 0 && !alive.Contains(targetId))
        {
            targetId = 0;
            Target = "";
            hoverAt = 0;
        }
    }

    public void Release(Context c)
    {
        ReleaseHolds(c);
        hoverAt = 0;
        Note = "";
    }

    void ReleaseHolds(Context c)
    {
        foreach (int vk in held.ToArray())
        {
            c.Input.Key(vk, false);
            held.Remove(vk);
        }
    }

    public static bool HasBlink(CombatProfile profile) =>
        Bindings(profile).Any(k => k.Role == "blink");

    public bool TryBlink(Context c, Vector2? toward, CombatProfile profile)
    {
        var blink = Bindings(profile).FirstOrDefault(k => k.Role == "blink");
        if (blink == null || !profile.Enabled) return false;
        if (c.Now - blinkAt < TapWait(blink, 800)) return false;
        ReleaseHolds(c);
        if (toward is { } dest && dest.LengthSquared() > 1 && TryGridScreen(c, c.Game.Grid + Vector2.Normalize(dest) * 18, out float x, out float y))
            c.Input.Move(x, y);
        Tap(c, KeyVk(blink.Key));
        blinkAt = c.Now;
        Note = "Blink · " + blink.Key;
        return true;
    }

    public bool TryBlinkTo(Context c, Vector2 target, CombatProfile profile)
    {
        var blink = Bindings(profile).FirstOrDefault(k => k.Role == "blink");
        if (blink == null) return false;
        if (c.Now - blinkAt < TapWait(blink, 450)) return false;
        ReleaseHolds(c);
        AimGrid(c, target);
        Tap(c, KeyVk(blink.Key));
        blinkAt = c.Now;
        Note = "Blink · " + blink.Key;
        return true;
    }

    public bool TryFightInPlace(Context c, CombatProfile options)
    {
        active = options;
        Observe(c);
        if (!options.Enabled)
        {
            Release(c);
            return false;
        }
        if (InventoryOpen(c))
        {
            c.Input.Key(MoveVk, false);
            Release(c);
            Note = "Бой · открыт инвентарь";
            return false;
        }

        KeepAuras(c, options);
        float aim = AimRadius(options);
        var nearby = LivingMonsters(c)
            .Where(m => m.Grid is { } grid && Vector2.Distance(c.Game.Grid, grid) <= aim)
            .ToArray();
        if (nearby.Length == 0)
        {
            Release(c);
            targetId = 0;
            Target = "";
            return false;
        }

        var locked = nearby.FirstOrDefault(m => m.Id == targetId);
        var choice = locked.Dot != null ? locked : Pick(c, nearby);
        if (choice.Dot == null || choice.Grid is not { } pos)
        {
            Release(c);
            return false;
        }
        targetId = choice.Id;
        Target = Label(choice);
        if (!TryGridScreen(c, pos, out float sx, out float sy))
        {
            UseSkills(c, options, LivingMonsters(c).ToArray(), choice, requireHover: false);
            Note = "Бой · цель вне экрана · " + Target;
            return true;
        }

        if (!HoverOn(c, sx, sy))
        {
            hoverAt = 0;
            UseSkills(c, options, LivingMonsters(c).ToArray(), choice, requireHover: false);
            Note = "Бой · наведение · " + Target;
            return true;
        }
        if (hoverAt == 0) hoverAt = c.Now;
        UseSkills(c, options, LivingMonsters(c).ToArray(), choice, requireHover: c.Now - hoverAt >= 80);
        Note = "Бой · " + Target + " · " + nearby.Length;
        return true;
    }

    public bool PulseSkills(Context c, CombatProfile options)
    {
        active = options;
        Observe(c);
        if (!options.Enabled || InventoryOpen(c))
        {
            ReleaseHolds(c);
            return false;
        }

        KeepAuras(c, options);
        float aim = AimRadius(options);
        var nearby = LivingMonsters(c)
            .Where(m => m.Grid is { } grid && Vector2.Distance(c.Game.Grid, grid) <= aim)
            .ToArray();
        if (nearby.Length == 0)
        {
            ReleaseHolds(c);
            return false;
        }

        var locked = nearby.FirstOrDefault(m => m.Id == targetId);
        var choice = locked.Dot != null ? locked : Pick(c, nearby);
        if (choice.Dot == null)
        {
            ReleaseHolds(c);
            return false;
        }
        targetId = choice.Id;
        Target = Label(choice);
        UseSkills(c, options, LivingMonsters(c).ToArray(), choice, requireHover: false);
        Note = "Бой · " + Target + " · " + nearby.Length;
        return true;
    }

    public static void AimAt(Context c, Vector2 grid) => AimGrid(c, grid);

    static void AimGrid(Context c, Vector2 grid)
    {
        var center = new Vector2(c.Panels.Width / 2f, c.Panels.Height / 2f);
        float scale = c.Settings.MoveScale * c.Panels.Height / 1080f;
        var matrix = MapProjection.PanelTransform(Vector2.Zero, Vector2.Zero, scale);
        var point = center + Vector2.TransformNormal(grid - c.Game.Grid, matrix);
        point.X = Math.Clamp(point.X, 8, c.Panels.Width - 9);
        point.Y = Math.Clamp(point.Y, 8, c.Panels.Height - 9);
        c.Input.Move(point.X, point.Y);
    }

    public bool TryFight(Context c, Approach approach, CombatProfile options)
    {
        active = options;
        Observe(c);
        if (!options.Enabled)
        {
            Release(c);
            return false;
        }
        if (InventoryOpen(c))
        {
            c.Input.Key(MoveVk, false);
            Release(c);
            Note = "Бой · открыт инвентарь";
            return false;
        }

        KeepAuras(c, options);

        float hunt = HuntRadius(options);
        float aim = AimRadius(options);
        var nearby = LivingMonsters(c)
            .Where(m => m.Grid is { } grid && Vector2.Distance(c.Game.Grid, grid) <= hunt)
            .ToArray();
        if (nearby.Length == 0)
        {
            Release(c);
            targetId = 0;
            Target = "";
            return false;
        }

        var locked = nearby.FirstOrDefault(m => m.Id == targetId);
        var choice = locked.Dot != null ? locked : Pick(c, nearby);
        if (choice.Dot == null || choice.Grid is not { } pos)
        {
            Release(c);
            return false;
        }
        targetId = choice.Id;
        Target = Label(choice);
        float distance = Vector2.Distance(c.Game.Grid, pos);
        bool onScreen = TryGridScreen(c, pos, out float sx, out float sy);

        if (distance > aim || !onScreen)
        {
            hoverAt = 0;
            if (!approach.RunTo(c, pos, Math.Min(aim, 12)))
            {
                PulseSkills(c, options);
                Note = "Бой · подход · " + Target;
                Recover(c, pos);
                return true;
            }
            onScreen = TryGridScreen(c, pos, out sx, out sy);
            if (!onScreen)
            {
                PulseSkills(c, options);
                Note = "Бой · цель вне экрана · " + Target;
                return true;
            }
        }

        if (!HoverOn(c, sx, sy))
        {
            hoverAt = 0;
            UseSkills(c, options, LivingMonsters(c).ToArray(), choice, requireHover: false);
            Note = "Бой · наведение · " + Target;
            return true;
        }
        if (hoverAt == 0) hoverAt = c.Now;
        UseSkills(c, options, LivingMonsters(c).ToArray(), choice, requireHover: c.Now - hoverAt >= 80);
        Note = "Бой · " + Target + " · " + nearby.Length;
        return true;
    }

    void UseSkills(Context c, CombatProfile options, Monster[] nearby, Monster target, bool requireHover)
    {
        var keys = Bindings(options);
        foreach (var key in keys)
        {
            if (key.Role is "move" or "none" or "blink") continue;
            int vk = KeyVk(key.Key);
            if (vk == 0) continue;
            var matched = nearby.Where(m => InSkillRange(c, m, key) && RarityOk(m, key)).ToArray();
            if (key.Role == "aura") continue;
            if (matched.Length == 0)
            {
                if (key.Role == "dps" && key.Hold) Hold(c, vk, false);
                continue;
            }
            var aim = key.Role == "mark"
                ? matched.OrderBy(m => Rank(m.Rarity)).ThenBy(m => Distance(c, m)).First()
                : target;
            if (requireHover)
            {
                if (aim.Grid is not { } grid || !TryGridScreen(c, grid, out float ax, out float ay) ||
                    !HoverOn(c, ax, ay))
                    continue;
            }
            if (key.Role == "dps" && key.Hold)
            {
                Hold(c, vk, true);
                continue;
            }
            int wait = TapWait(key, key.Role == "mark" ? 550 : 320);
            if (tappedAt.TryGetValue(vk, out var last) && c.Now - last < wait) continue;
            Hold(c, vk, false);
            Tap(c, vk);
        }
    }

    static bool HoverOn(Context c, float x, float y)
    {
        c.Input.Move(x, y);
        return c.Input.Cursor(out float cx, out float cy) &&
            Math.Abs(cx - x) <= 12 && Math.Abs(cy - y) <= 12;
    }

    static int TapWait(CombatKey key, int fallback) =>
        key.IntervalEnabled
            ? Math.Clamp(key.IntervalMs <= 0 ? fallback : key.IntervalMs, 50, 10000)
            : fallback;

    public void KeepAuras(Context c, CombatProfile profile)
    {
        UseFlasks(c, profile);
        if (!profile.Enabled || InventoryOpen(c)) return;
        foreach (var key in Bindings(profile))
        {
            if (key.Role != "aura" || string.IsNullOrWhiteSpace(key.Buff)) continue;
            int vk = KeyVk(key.Key);
            if (vk == 0) continue;
            if (AuraActive(c, key)) continue;
            if (tappedAt.TryGetValue(vk, out var last) && c.Now - last < TapWait(key, 2500)) continue;
            Tap(c, vk);
            Note = BuffsReady(c)
                ? "Аура · нет баффа " + key.Buff + " · " + key.Key
                : "Аура · баффы не подтверждены · " + key.Key;
        }
    }

    void UseFlasks(Context c, CombatProfile profile)
    {
        if (!profile.Enabled || InventoryOpen(c)) return;
        var vitals = c.Panels.Vitals;
        foreach (var flask in FlaskBindings(profile))
        {
            if (flask.Role is not ("life" or "mana" or "utility" or "utilityNear" or "utilityClear" or "interval")) continue;
            int vk = KeyVk(flask.Key);
            if (vk == 0) continue;
            if (!FlaskHasCharge(c, flask.Key)) continue;
            int wait = flask.Role is "life" or "mana" ? 900
                : flask.Role is "interval" ? FlaskInterval(flask)
                : 2500;
            if (tappedAt.TryGetValue(vk, out var last) && c.Now - last < wait) continue;
            float radius = FlaskRadius(flask, profile);
            bool monsters = LivingMonsters(c).Any(m => m.Grid is { } grid &&
                Vector2.Distance(c.Game.Grid, grid) <= radius);
            bool needBuff = !string.IsNullOrWhiteSpace(flask.Buff);
            bool missing = !needBuff || BuffsReady(c) &&
                !(c.Panels.Buffs ?? []).Any(b => Named(b.Name, flask.Buff));
            bool press = flask.Role switch
            {
                "life" => Below(vitals?.Life, flask.Percent),
                "mana" => Below(vitals?.Mana, flask.Percent),
                "utilityNear" => missing && monsters,
                "utilityClear" => missing && !monsters,
                "interval" => true,
                _ => missing && monsters
            };
            if (!press) continue;
            Tap(c, vk);
            Note = "Фласка " + flask.Key + " · " + flask.Role;
        }
    }

    static float FlaskRadius(CombatFlask flask, CombatProfile profile) =>
        Math.Clamp(flask.Radius <= 0 ? HuntRadius(profile) : flask.Radius, 8, 400);

    static int FlaskInterval(CombatFlask flask) =>
        Math.Clamp(flask.IntervalMs <= 0 ? 2500 : flask.IntervalMs, 200, 60000);

    static bool FlaskHasCharge(Context c, string key)
    {
        var flasks = c.Panels.Flasks;
        if (flasks == null || flasks.Length == 0) return true;
        if (!int.TryParse(key, out int slot)) return true;
        var item = flasks.FirstOrDefault(f => f.Slot == slot);
        if (item == null) return true;
        if (item.Charges is int charges && item.PerUse is int per && per > 0) return charges >= per;
        return true;
    }

    static bool Below(Poe1Live.Vital? vital, int percent) =>
        vital is { Max: > 0 } && vital.Current * 100 <= vital.Max * Math.Clamp(percent <= 0 ? 50 : percent, 1, 99);

    bool AuraActive(Context c, CombatKey key)
    {
        if (string.IsNullOrWhiteSpace(key.Buff) || !BuffsReady(c)) return false;
        return (c.Panels.Buffs ?? []).Any(b =>
            string.Equals(b.Name, key.Buff, StringComparison.OrdinalIgnoreCase) || Named(b.Name, key.Buff));
    }

    static bool BuffsReady(Context c) =>
        (c.Panels.PlayerStatus ?? "").Contains("Buffs +", StringComparison.Ordinal) &&
        !(c.Panels.PlayerStatus ?? "").Contains("неполный", StringComparison.Ordinal);

    void Recover(Context c, Vector2 dest)
    {
        if (Vector2.DistanceSquared(c.Game.Grid, lastGrid) > 0.4f)
        {
            lastGrid = c.Game.Grid;
            movedAt = c.Now;
            return;
        }
        if (movedAt == 0) movedAt = c.Now;
        if (c.Now - movedAt <= 900) return;
        if (active != null && TryBlink(c, dest - c.Game.Grid, active))
        {
            movedAt = c.Now;
            return;
        }
        movedAt = c.Now;
    }

    void Tap(Context c, int vk)
    {
        if (vk == 0 || vk == MoveVk) return;
        Hold(c, vk, false);
        c.Input.Tap(vk);
        tappedAt[vk] = c.Now;
    }

    void Hold(Context c, int vk, bool down)
    {
        if (vk == 0 || vk == MoveVk) return;
        if (down)
        {
            if (held.Add(vk)) c.Input.Key(vk, true);
        }
        else if (held.Remove(vk)) c.Input.Key(vk, false);
    }

    static Monster Pick(Context c, Monster[] nearby) =>
        nearby.OrderBy(m => Rank(m.Rarity)).ThenBy(m => Distance(c, m)).First();

    public static IEnumerable<Monster> LivingMonsters(Context c) =>
        c.Game.Objects.Where(IsHostile).Select(d => new Monster(d));

    public static bool IsHostile(Poe1Live.Dot d)
    {
        if (!d.Path.StartsWith("Metadata/Monsters/", StringComparison.OrdinalIgnoreCase)) return false;
        if (d.Grid == null || d.Hp == 0) return false;
        if (d.Rarity == null && d.Hp == null) return false;
        if (d.Path.Contains("NPC", StringComparison.OrdinalIgnoreCase)) return false;
        if (d.Path.Contains("PlayerSummoned", StringComparison.OrdinalIgnoreCase)) return false;
        if (d.Path.Contains("/Minion", StringComparison.OrdinalIgnoreCase)) return false;
        if (Named(d.DisplayName, "Strangely Familiar")) return false;
        return d.Id != 0;
    }

    static bool InSkillRange(Context c, Monster m, CombatKey key) =>
        m.Grid is { } grid && Vector2.Distance(c.Game.Grid, grid) <= Math.Clamp(key.Radius <= 0 ? 100 : key.Radius, 8, 400);

    static bool RarityOk(Monster m, CombatKey key) => Rank(m.Rarity) switch
    {
        0 => key.Unique,
        1 => key.Rare,
        2 => key.Magic,
        3 => key.Normal,
        _ => key.Normal || key.Magic || key.Rare || key.Unique
    };

    public static int Rank(string? rarity) => rarity switch
    {
        "Unique" => 0,
        "Rare" => 1,
        "Magic" => 2,
        "Normal" => 3,
        _ => 4
    };

    static float Distance(Context c, Monster m) =>
        m.Grid is { } grid ? Vector2.Distance(c.Game.Grid, grid) : float.MaxValue;

    static string Label(Monster m) =>
        (m.Rarity ?? "Unknown") + " · " + (m.Name.Length > 0 ? m.Name : "монстр") +
        (m.Hp is int hp && m.MaxHp is int max ? " · " + hp + "/" + max : "");

    static bool InventoryOpen(Context c) =>
        c.Panels.Nodes.Any(n => n.Panel == "Inventory" && n.Kind == "slot" && n.Slot == "Рюкзак" && n.IsVisible == true);

    static int KeyVk(string? key) =>
        !string.IsNullOrWhiteSpace(key) && Keys.TryGetValue(key.Trim(), out int vk) ? vk : 0;

    static bool Named(string? text, string name) =>
        !string.IsNullOrWhiteSpace(text) && text.Contains(name, StringComparison.OrdinalIgnoreCase);

    public static bool TryGridScreen(Context c, Vector2 grid, out float x, out float y)
    {
        x = y = 0;
        var center = new Vector2(c.Panels.Width / 2f, c.Panels.Height / 2f);
        float scale = c.Settings.MoveScale * c.Panels.Height / 1080f;
        var matrix = MapProjection.PanelTransform(Vector2.Zero, Vector2.Zero, scale);
        var point = center + Vector2.TransformNormal(grid - c.Game.Grid, matrix);
        x = point.X;
        y = point.Y;
        return x >= 2 && y >= 2 && x < c.Panels.Width - 2 && y < c.Panels.Height - 2;
    }

    internal readonly record struct Monster(Poe1Live.Dot? Dot)
    {
        public long Id => Dot?.Id ?? 0;
        public Vector2? Grid => Dot?.Grid;
        public string? Rarity => Dot?.Rarity;
        public int? Hp => Dot?.Hp;
        public int? MaxHp => Dot?.MaxHp;
        public string Name => Dot?.DisplayName ?? "";
    }
}

public sealed record CombatProfile
{
    public bool Enabled { get; init; } = true;
    public int HuntRadius { get; init; } = 65;
    public int AimRadius { get; init; } = 65;
    public CombatKey[] Keys { get; init; } = CombatKey.Defaults();
    public CombatFlask[] Flasks { get; init; } = CombatFlask.Defaults();
    public bool Valid() =>
        (HuntRadius == 0 || HuntRadius is >= 10 and <= 400) &&
        (AimRadius == 0 || AimRadius is >= 8 and <= 400) &&
        (Keys == null || Keys is { Length: <= 5 } && Keys.All(k => k != null && k.Valid())) &&
        (Flasks == null || Flasks is { Length: <= 5 } && Flasks.All(f => f != null && f.Valid()));
}

public sealed record CombatFlask
{
    public string Key { get; init; } = "";
    public string Role { get; init; } = "none";
    public int Percent { get; init; } = 50;
    public string Buff { get; init; } = "";
    public int Radius { get; init; } = 65;
    public int IntervalMs { get; init; } = 2500;
    public bool Valid() =>
        Key is "1" or "2" or "3" or "4" or "5" &&
        Role is "none" or "life" or "mana" or "utility" or "utilityNear" or "utilityClear" or "interval" &&
        (Percent == 0 || Percent is >= 1 and <= 99) &&
        (Radius == 0 || Radius is >= 8 and <= 400) &&
        (IntervalMs == 0 || IntervalMs is >= 200 and <= 60000) &&
        Buff is { Length: <= 64 };

    public static CombatFlask[] Defaults() =>
    [
        new() { Key = "1", Role = "life", Percent = 50 },
        new() { Key = "2", Role = "mana", Percent = 40 },
        new() { Key = "3", Role = "utilityNear", Radius = 65 },
        new() { Key = "4", Role = "none" },
        new() { Key = "5", Role = "none" }
    ];

    public static CombatFlask[] Normalize(CombatFlask[] flasks)
    {
        var map = Defaults().ToDictionary(f => f.Key, StringComparer.OrdinalIgnoreCase);
        foreach (var flask in flasks)
        {
            if (flask?.Key is not ("1" or "2" or "3" or "4" or "5")) continue;
            map[flask.Key] = flask with
            {
                Key = flask.Key,
                Role = flask.Role is "utility" ? "utilityNear" :
                    flask.Role is "life" or "mana" or "utilityNear" or "utilityClear" or "interval" or "none" ? flask.Role : "none",
                Radius = flask.Radius is >= 8 and <= 400 ? flask.Radius : 65,
                IntervalMs = flask.IntervalMs is >= 200 and <= 60000 ? flask.IntervalMs : 2500
            };
        }
        return new[] { "1", "2", "3", "4", "5" }.Select(k => map[k]).ToArray();
    }
}

public sealed record CombatKey
{
    public string Key { get; init; } = "";
    public string Role { get; init; } = "none";
    public int Radius { get; init; } = 100;
    public bool Normal { get; init; } = true;
    public bool Magic { get; init; } = true;
    public bool Rare { get; init; } = true;
    public bool Unique { get; init; } = true;
    public bool Hold { get; init; }
    public bool IntervalEnabled { get; init; }
    public int IntervalMs { get; init; }
    public string Buff { get; init; } = "";

    public bool Valid() =>
        Key is "Q" or "W" or "E" or "R" or "T" &&
        Role is "move" or "none" or "blink" or "mark" or "dps" or "aura" &&
        (Key != "Q" || Role is "move" or "none") &&
        (Radius == 0 || Radius is >= 8 and <= 400) &&
        (IntervalMs == 0 || IntervalMs is >= 50 and <= 10000) &&
        Buff is { Length: <= 64 };

    public static CombatKey[] Defaults() =>
    [
        new() { Key = "Q", Role = "move", Radius = 0 },
        new() { Key = "W", Role = "dps", Radius = 100, Hold = true },
        new() { Key = "E", Role = "mark", Radius = 50, Normal = false, Magic = false, Rare = false, Unique = true },
        new() { Key = "R", Role = "aura", Radius = 100 },
        new() { Key = "T", Role = "blink", Radius = 0 }
    ];

    public static CombatKey[] Normalize(CombatKey[] keys)
    {
        var map = Defaults().ToDictionary(k => k.Key, StringComparer.OrdinalIgnoreCase);
        foreach (var key in keys)
        {
            if (key?.Key is not ("Q" or "W" or "E" or "R" or "T")) continue;
            map[key.Key] = key.Key == "Q"
                ? key with { Key = "Q", Role = "move" }
                : key with { Key = key.Key, Role = key.Role is "blink" or "mark" or "dps" or "aura" or "none" ? key.Role : "none" };
        }
        return new[] { "Q", "W", "E", "R", "T" }.Select(k => map[k]).ToArray();
    }
}
