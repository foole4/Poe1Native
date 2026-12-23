using System.Runtime.InteropServices;
using POE2Radar.Core.Game;
using POE2Radar.Core.Pathfinding;
using PlatformInput = global::POE2Radar.Core.Platform.Input;
using XY = System.Numerics.Vector2;

namespace POE2Radar.Overlay;

internal sealed class FivewayCrystalTest : IDisposable
{
    const int StartVk = 0x75; // F6
    const float Close = 18f;
    const float KeepMargin = 8f;
    const float FallbackRadius = 60f;
    const float FallbackObelisk = 678.5f;

    [DllImport("user32.dll")] static extern nint GetForegroundWindow();

    readonly PlatformInput input = new();
    readonly List<CrystalRow> results = [];
    readonly List<LiveCrystal> live = [];
    readonly List<LiveCrystal> visit = [];
    readonly List<string> log = [];
    string logPath = "";
    bool startWasDown;
    int index;
    int hoverTries;
    long phaseAt, hoverAt, movedAt;
    XY lastGrid;
    string[] lastTexts = [];
    string phase = "";
    int openClicks, placeTries;
    bool placed, cocoonAimed;
    long stepAt, windowSeenAt;
    Poe1Live.CrystalWindow? lastWindow;
    float pendingDistance;
    Poe1Live.CrystalInspect? pending;
    public bool Running { get; private set; }
    public string Action { get; private set; } = "ожидание F6";
    public IReadOnlyList<CrystalRow> Results => results;
    public IReadOnlyList<LiveCrystal> Live => live;
    public string[] LastTexts => lastTexts;
    public int EmptyLeft { get; private set; }
    public int Inserted { get; private set; }
    public int CocoonsLeft { get; private set; } = -1;
    public string LogPath => logPath;
    public string[] LogLines => log.TakeLast(40).ToArray();

    public void Tick(nint hwnd, int originX, int originY, int width, int height,
        Poe1Live liveReader, Poe1Live.Frame? frame, Poe1Live.FivewayWatchSample sample,
        Poe1Live.ScreenLabel[] labels, Poe1Live.PanelSnapshot? panels, float moveScale, long now)
    {
        bool startDown = PlatformInput.Down(StartVk);
        if (startDown && !startWasDown) Toggle();
        startWasDown = startDown;
        RefreshLive(frame);

        if (!Running) return;
        if (PlatformInput.Down(27) || hwnd == 0 || GetForegroundWindow() != hwnd)
        {
            Stop(PlatformInput.Down(27) ? "стоп · Esc" : "стоп · нет фокуса игры");
            return;
        }
        if (frame == null)
        {
            HoldStill();
            Action = "нет кадра";
            return;
        }
        if (visit.Count == 0)
        {
            HoldStill();
            Action = frame.Code.Contains("LegionLeague", StringComparison.OrdinalIgnoreCase) ||
                sample.Found ? "кристаллы ещё не видны" : "нужна карта Domain of Timeless Conflict";
            if (now - phaseAt > 8000) Stop("кристаллы не найдены");
            return;
        }

        try
        {
            input.ClearAbort();
            input.Begin(hwnd, originX, originY, width, height, now);
            var player = frame.Grid;
            bool guard = sample.Found ||
                sample.Zone.Contains("Legion", StringComparison.OrdinalIgnoreCase) ||
                sample.Zone.Contains("Timeless", StringComparison.OrdinalIgnoreCase);
            var obelisk = ObeliskPoint(sample);
            float radius = ZoneRadius(sample);
            float keep = radius + KeepMargin;
            if (guard && (sample.Inside || XY.Distance(player, obelisk) <= radius))
            {
                Action = "ухожу от обелиска";
                Steer(player, AwayPoint(player, obelisk, keep + 10) - player, width, height, moveScale);
                return;
            }

            if (index >= visit.Count)
            {
                HoldStill();
                FinishRun(panels);
                return;
            }

            var target = visit[index];
            var crystal = new XY(target.X, target.Y);
            float distance = XY.Distance(player, crystal);
            if (distance > Close)
            {
                Action = "иду к кристаллу " + (index + 1) + " · " + target.X.ToString("0.0") + " / " + target.Y.ToString("0.0");
                var aim = guard ? SafeAim(player, crystal, obelisk, keep) : crystal;
                Steer(player, aim - player, width, height, moveScale);
                RecoverIfStuck(player, aim, now, width, height, moveScale);
                return;
            }

            HoldStill();
            if (phase is "open" or "place" or "insert" or "close" or "recheck")
            {
                InsertStep(liveReader, frame, labels, panels, player, crystal, width, height, moveScale, now);
                return;
            }
            if (hoverAt == 0)
            {
                hoverAt = now;
                hoverTries = 0;
                Action = "смотрю кристалл " + (index + 1);
            }
            HoverCrystal(player, crystal, width, height, moveScale, hoverTries);
            if (now - hoverAt < 280) return;

            lastTexts = liveReader.ReadCrystalHoverTexts(labels, target.Id);
            var entity = frame.Objects.FirstOrDefault(o => o.Id == target.Id) ??
                frame.Objects.FirstOrDefault(o =>
                    o.Path.Contains("LegionCocoonCrystal", StringComparison.OrdinalIgnoreCase) &&
                    o.Grid is XY g && XY.Distance(g, crystal) < 2);
            if (entity == null)
            {
                hoverTries++;
                hoverAt = now;
                if (hoverTries < 8) return;
                results.Add(CrystalRow.Missing(index + 1, target));
                NextCrystal(now);
                return;
            }

            var inspect = liveReader.InspectCrystal(entity, lastTexts);
            bool useful = inspect.Free != null || inspect.HoverTexts.Length > 0 || inspect.ItemPath != null;
            if (!useful && hoverTries < 8)
            {
                hoverTries++;
                hoverAt = now;
                Action = "навожу на кристалл " + (index + 1);
                return;
            }
            if (inspect.Free == true)
            {
                pending = inspect;
                pendingDistance = distance;
                phase = "open";
                openClicks = 0;
                placeTries = 0;
                placed = false;
                cocoonAimed = false;
                windowSeenAt = 0;
                lastWindow = null;
                phaseAt = now;
                stepAt = now;
                Action = "открываю свободный кристалл " + (index + 1);
                return;
            }
            results.Add(CrystalRow.From(index + 1, inspect, distance, false, inspect.Note));
            NextCrystal(now);
        }
        catch (Exception)
        {
            HoldStill();
        }
    }

    public void Toggle()
    {
        if (Running) Stop("стоп · F6");
        else Start();
    }

    public void Start()
    {
        Running = true;
        results.Clear();
        visit.Clear();
        index = 0;
        hoverTries = 0;
        hoverAt = 0;
        lastTexts = [];
        phase = "";
        pending = null;
        openClicks = 0;
        placeTries = 0;
        placed = false;
        cocoonAimed = false;
        windowSeenAt = 0;
        lastWindow = null;
        EmptyLeft = 0;
        Inserted = 0;
        CocoonsLeft = -1;
        log.Clear();
        Directory.CreateDirectory("tmp");
        logPath = System.IO.Path.GetFullPath($"tmp/fiveway-crystals-{DateTime.Now:yyyyMMdd-HHmmss}.log");
        phaseAt = Environment.TickCount64;
        movedAt = phaseAt;
        Action = "ищу кристаллы";
        Note("старт проверки кристаллов");
    }

    public void Stop(string reason)
    {
        if (!Running) { Release(); Action = reason; return; }
        Running = false;
        Release();
        Action = reason;
    }

    void NextCrystal(long now)
    {
        index++;
        hoverAt = 0;
        hoverTries = 0;
        phase = "";
        pending = null;
        openClicks = 0;
        placeTries = 0;
        placed = false;
        cocoonAimed = false;
        windowSeenAt = 0;
        lastWindow = null;
        phaseAt = now;
        EmptyLeft = results.Count(r => r.Free == true);
        Inserted = results.Count(r => r.Inserted);
        Action = index >= visit.Count ? "кристаллы проверены" : "иду к следующему кристаллу";
    }

    void FinishRun(Poe1Live.PanelSnapshot? panels)
    {
        EmptyLeft = results.Count(r => r.Free == true);
        Inserted = results.Count(r => r.Inserted);
        bool bag = panels?.Nodes.Any(n => n.Panel == "Inventory" && n.Kind == "panel" && n.IsVisible == true) == true;
        CocoonsLeft = bag ? CountCocoons(panels!) : -1;
        string extra = CocoonsLeft >= 0 ? " · коконов в инвентаре " + CocoonsLeft : "";
        Stop("готово · кристаллов " + results.Count + " · вставлено " + Inserted + " · пустых " + EmptyLeft + extra);
    }

    void InsertStep(Poe1Live liveReader, Poe1Live.Frame frame, Poe1Live.ScreenLabel[] labels,
        Poe1Live.PanelSnapshot? panels, XY player, XY crystal, int width, int height, float moveScale, long now)
    {
        var window = ReadWindow(liveReader, panels, width, height, now);
        if (phase == "open")
        {
            if (window.Open)
            {
                phase = "place";
                stepAt = now;
                Action = "окно кристалла открыто";
                Note("окно открыто · " + window.Detail);
                return;
            }
            if (openClicks == 0)
            {
                ClickCrystal(player, crystal, width, height, moveScale);
                openClicks = 1;
                stepAt = now;
                Action = "клик по свободному кристаллу " + (index + 1);
                Note(Action + " · " + window.Detail);
                return;
            }
            if (now - stepAt < 900) return;
            if (openClicks >= 3 || now - phaseAt > 8000)
            {
                Note("окно не открылось · " + window.Detail);
                FinishCrystal(false, "свободен · окно не открылось · " + window.Detail);
                return;
            }
            ClickCrystal(player, crystal, width, height, moveScale);
            openClicks++;
            stepAt = now;
            Action = "повторный клик по кристаллу " + (index + 1);
            Note(Action + " · " + window.Detail);
            return;
        }

        if (phase == "place")
        {
            if (!window.Open)
            {
                if (now - windowSeenAt < 1500) return;
                Note("окно пропало на шаге вставки · " + window.Detail);
                phase = "open";
                stepAt = now;
                return;
            }
            bool cocoonStillThere = panels != null && panels.Nodes.Any(n =>
                n.Panel == "Inventory" && n.IsVisible != false && Poe1Live.IsCocoonItem(n.Item));
            if (window.InsertReady || placed && panels?.BackpackRead == true && !cocoonStillThere)
            {
                placed = true;
                phase = "insert";
                stepAt = now;
                Action = "Insert активна";
                Note(Action + " · " + window.Detail);
                return;
            }
            if (panels == null) return;
            bool inventory = panels.Nodes.Any(n => n.Panel == "Inventory" && n.Kind == "panel" && n.IsVisible == true);
            if (!inventory)
            {
                if (now - stepAt < 400) return;
                input.Tap(0x49);
                stepAt = now;
                Action = "открываю инвентарь";
                return;
            }
            if (!panels.BackpackRead)
            {
                Action = "жду снимок инвентаря";
                return;
            }
            var cocoon = panels.Nodes.FirstOrDefault(n =>
                n.Panel == "Inventory" && n.IsVisible != false && Poe1Live.IsCocoonItem(n.Item));
            if (cocoon == null)
            {
                phase = "close";
                stepAt = now;
                Action = "кокона в инвентаре нет";
                Note(Action + " · предметов рюкзака " + panels.Nodes.Count(n => n.Panel == "Inventory" && n.Item != null));
                return;
            }
            if (now - stepAt < 250) return;
            if (placeTries >= 3 || now - phaseAt > 10000)
            {
                phase = "close";
                stepAt = now;
                Action = "кокон не перенёсся";
                Note(Action);
                return;
            }
            float cx = cocoon.X + cocoon.Width / 2, cy = cocoon.Y + cocoon.Height / 2;
            if (!cocoonAimed)
            {
                input.Move(cx, cy);
                cocoonAimed = true;
                stepAt = now;
                Action = "навожу на кокон";
                Note(Action + " · " + cx.ToString("0") + " / " + cy.ToString("0") + " · " + cocoon.Item?.Path);
                return;
            }
            input.Click(cx, cy, true);
            placeTries++;
            placed = true;
            cocoonAimed = false;
            stepAt = now;
            Action = "Ctrl+клик · " + (cocoon.Item?.Name ?? "кокон");
            Note(Action + " · " + cocoon.Item?.Path);
            return;
        }

        if (phase == "insert")
        {
            if (!window.Open || window.Insert is not { } button)
            {
                if (now - windowSeenAt < 1500) return;
                if (now - stepAt > 2500) FinishCrystal(false, "окно закрылось до Insert");
                return;
            }
            if (!window.InsertReady && now - stepAt < 2000) return;
            if (!window.InsertReady)
            {
                phase = "place";
                stepAt = now;
                Note("Insert ещё не активна · " + window.Detail);
                return;
            }
            if (now - stepAt < 200) return;
            input.Click(button.X + button.Width / 2, button.Y + button.Height / 2);
            phase = "close";
            stepAt = now;
            Action = "Insert";
            Note("клик Insert · " + window.Detail);
            return;
        }

        if (phase == "close")
        {
            if (window.Open && window.Close is { } close && now - stepAt >= 250)
            {
                input.Click(close.X + close.Width / 2, close.Y + close.Height / 2);
                stepAt = now;
                Action = "закрываю окно кристалла";
                Note(Action + " · " + close.X.ToString("0") + " / " + close.Y.ToString("0"));
                return;
            }
            if (window.Open && now - stepAt < 2000) return;
            phase = "recheck";
            hoverAt = 0;
            hoverTries = 0;
            stepAt = now;
            Action = "проверяю кристалл после вставки";
            return;
        }

        if (hoverAt == 0)
        {
            hoverAt = now;
            hoverTries = 0;
        }
        HoverCrystal(player, crystal, width, height, moveScale, hoverTries);
        if (now - hoverAt < 280) return;
        lastTexts = liveReader.ReadCrystalHoverTexts(labels, visit[index].Id);
        var entity = frame.Objects.FirstOrDefault(o => o.Id == visit[index].Id);
        var inspect = entity == null ? pending : liveReader.InspectCrystal(entity, lastTexts);
        bool inserted = inspect?.Free == false;
        if (!inserted && hoverTries < 6)
        {
            hoverTries++;
            hoverAt = now;
            return;
        }
        if (inserted && inspect != null)
        {
            string note = inspect.Level != null && inspect.Experience != null
                ? "занят · кокон вставлен · уровень и опыт прочитаны"
                : "занят · кокон вставлен";
            results.Add(CrystalRow.From(index + 1, inspect, pendingDistance, true, note));
            NextCrystal(now);
            Note(note);
            return;
        }
        FinishCrystal(false, "свободен · кокон не вставлен");
        Note(results[^1].Note);
    }

    Poe1Live.CrystalWindow ReadWindow(Poe1Live liveReader, Poe1Live.PanelSnapshot? panels, int width, int height, long now)
    {
        var liveWindow = liveReader.ReadCrystalWindowLive(width, height);
        var panelWindow = panels == null ? liveWindow : Poe1Live.ReadCrystalWindow(panels);
        var window = panelWindow.Open ? panelWindow : liveWindow;
        if (window.Open)
        {
            windowSeenAt = now;
            lastWindow = window;
            return window;
        }
        if (lastWindow is { Open: true } && now - windowSeenAt < 1500)
            return lastWindow;
        return window with { Detail = liveWindow.Detail + " · " + panelWindow.Detail };
    }

    void Note(string line)
    {
        string row = DateTime.Now.ToString("HH:mm:ss.fff") + " " + line;
        log.Add(row);
        if (logPath.Length == 0) return;
        try { File.AppendAllText(logPath, row + Environment.NewLine); } catch (Exception) { }
    }

    void FinishCrystal(bool inserted, string note)
    {
        if (pending != null)
            results.Add(CrystalRow.From(index + 1, pending, pendingDistance, inserted, note));
        else
            results.Add(CrystalRow.Missing(index + 1, visit[index]) with { Note = note, Inserted = inserted });
        NextCrystal(Environment.TickCount64);
    }

    void ClickCrystal(XY player, XY crystal, int width, int height, float moveScale)
    {
        var aim = crystal - player;
        if (aim.LengthSquared() < 1) aim = new(0, -1);
        var center = new XY(width / 2f, height / 2f);
        var matrix = MapProjection.PanelTransform(XY.Zero, XY.Zero, moveScale * height / 1080f);
        var point = center + XY.TransformNormal(aim, matrix);
        point.X = Math.Clamp(point.X, 8, width - 9);
        point.Y = Math.Clamp(point.Y, 8, height - 9);
        input.Click(point.X, point.Y);
    }

    static int CountCocoons(Poe1Live.PanelSnapshot panels) =>
        panels.Nodes.Count(n => n.Panel == "Inventory" && n.IsVisible != false && Poe1Live.IsCocoonItem(n.Item));

    void RefreshLive(Poe1Live.Frame? frame)
    {
        live.Clear();
        if (frame == null)
        {
            if (!Running) visit.Clear();
            return;
        }
        var found = new List<LiveCrystal>();
        foreach (var obj in frame.Objects)
        {
            if (!obj.Path.Contains("LegionCocoonCrystal", StringComparison.OrdinalIgnoreCase) || obj.Grid is not XY grid)
                continue;
            found.Add(new(obj.Id, grid.X, grid.Y, obj.Path));
        }
        found.Sort((a, b) => a.X == b.X ? a.Y.CompareTo(b.Y) : a.X.CompareTo(b.X));
        live.AddRange(found);
        if (!Running)
        {
            visit.Clear();
            return;
        }
        if (visit.Count == 0)
        {
            var player = frame.Grid;
            visit.AddRange(found.OrderBy(c => XY.Distance(player, new XY(c.X, c.Y))));
            return;
        }
        foreach (var crystal in found)
            if (!visit.Exists(v => v.Id == crystal.Id)) visit.Add(crystal);
    }

    static XY ObeliskPoint(Poe1Live.FivewayWatchSample sample) =>
        sample.ObeliskX is float x && sample.ObeliskY is float y ? new(x, y) : new(FallbackObelisk, FallbackObelisk);

    static float ZoneRadius(Poe1Live.FivewayWatchSample sample) =>
        sample.Radius is float radius && radius is >= 50f and <= 70f ? radius : FallbackRadius;

    static XY AwayPoint(XY player, XY obelisk, float distance)
    {
        var away = player - obelisk;
        if (away.LengthSquared() < 1) away = new(1, 0);
        return obelisk + XY.Normalize(away) * distance;
    }

    static XY SafeAim(XY player, XY dest, XY obelisk, float keep)
    {
        float playerDist = XY.Distance(player, obelisk);
        if (playerDist < keep + 2) return AwayPoint(player, obelisk, keep + 10);
        if (!Hits(player, dest, obelisk, keep)) return dest;
        if (playerDist <= keep + 14)
        {
            var from = XY.Normalize(player - obelisk);
            var to = dest - obelisk;
            if (to.LengthSquared() < 1) to = from;
            to = XY.Normalize(to);
            float cross = from.X * to.Y - from.Y * to.X;
            float ang = MathF.Atan2(cross, from.X * to.X + from.Y * to.Y);
            float step = Math.Clamp(ang, -0.45f, 0.45f);
            float c = MathF.Cos(step), s = MathF.Sin(step);
            var rotated = new XY(from.X * c - from.Y * s, from.X * s + from.Y * c);
            return obelisk + rotated * (keep + 10);
        }
        return AwayPoint(player, obelisk, keep + 10);
    }

    static bool Hits(XY a, XY b, XY center, float radius)
    {
        var d = b - a;
        var f = a - center;
        float A = XY.Dot(d, d);
        if (A < 0.001f) return XY.Distance(a, center) < radius;
        float B = 2 * XY.Dot(f, d);
        float C = XY.Dot(f, f) - radius * radius;
        float disc = B * B - 4 * A * C;
        if (disc < 0) return false;
        disc = MathF.Sqrt(disc);
        float t1 = (-B - disc) / (2 * A), t2 = (-B + disc) / (2 * A);
        return t1 is >= 0 and <= 1 || t2 is >= 0 and <= 1 || t1 < 0 && t2 > 1;
    }

    void HoverCrystal(XY player, XY crystal, int width, int height, float moveScale, int attempt)
    {
        var aim = crystal - player;
        if (aim.LengthSquared() < 1) aim = new(0, -1);
        var center = new XY(width / 2f, height / 2f);
        var matrix = MapProjection.PanelTransform(XY.Zero, XY.Zero, moveScale * height / 1080f);
        var pixel = XY.TransformNormal(aim, matrix);
        var point = center + pixel;
        if (attempt > 0)
        {
            point.X += ((attempt - 1) % 3 - 1) * 12;
            point.Y += ((attempt - 1) / 3 - 1) * 12;
        }
        point.X = Math.Clamp(point.X, 8, width - 9);
        point.Y = Math.Clamp(point.Y, 8, height - 9);
        input.Move(point.X, point.Y);
    }

    void RecoverIfStuck(XY player, XY dest, long now, int width, int height, float moveScale)
    {
        if (XY.Distance(player, lastGrid) >= 1.5f)
        {
            lastGrid = player;
            movedAt = now;
            return;
        }
        if (now - movedAt < 2500) return;
        var side = new XY(-(dest - player).Y, (dest - player).X);
        if (side.LengthSquared() < 1) side = new(1, 0);
        Steer(player, side, width, height, moveScale);
        movedAt = now;
    }

    void Steer(XY player, XY aim, int width, int height, float moveScale)
    {
        Aim(player, player + aim, width, height, moveScale);
        input.Key(81, true);
    }

    void Aim(XY player, XY target, int width, int height, float moveScale)
    {
        var aim = target - player;
        if (aim.LengthSquared() < 1) aim = new(0, -1);
        var center = new XY(width / 2f, height / 2f);
        var matrix = MapProjection.PanelTransform(XY.Zero, XY.Zero, moveScale * height / 1080f);
        var pixel = XY.TransformNormal(aim, matrix);
        float clamp = Math.Max(1, Math.Max(Math.Abs(pixel.X) / (center.X * .8f), Math.Abs(pixel.Y) / (center.Y * .64f)));
        var point = center + pixel / clamp;
        var offset = point - center;
        if (offset.Length() < 90)
        {
            if (offset.LengthSquared() < 1) offset = new(0, -1);
            point = center + XY.Normalize(offset) * 90;
        }
        point.X = Math.Clamp(point.X, 8, width - 9);
        point.Y = Math.Clamp(point.Y, 8, height - 9);
        input.Move(point.X, point.Y);
    }

    void HoldStill()
    {
        try { input.Key(81, false); } catch (Exception) { }
    }

    void Release()
    {
        try { input.Release(); } catch (Exception) { }
    }

    public void Dispose()
    {
        Stop("стоп");
        input.Dispose();
    }

    internal readonly record struct LiveCrystal(long Id, float X, float Y, string Path);
    internal sealed record CrystalRow(
        int Index, float X, float Y, float Distance, bool? Free, string? Item, string? ItemPath,
        int? Level, int? MaxLevel, int? Experience, int? MaxExperience,
        string[] Components, string[] HoverTexts, string[] Hints, string Note, bool Inserted = false)
    {
        public static CrystalRow From(int index, Poe1Live.CrystalInspect inspect, float distance,
            bool inserted, string note) => new(
            index, inspect.X, inspect.Y, distance, inspect.Free, inspect.ItemName, inspect.ItemPath,
            inspect.Level, inspect.MaxLevel, inspect.Experience, inspect.MaxExperience,
            inspect.Components, inspect.HoverTexts, inspect.Hints, note, inserted);

        public static CrystalRow Missing(int index, LiveCrystal crystal) => new(
            index, crystal.X, crystal.Y, 0, null, null, null, null, null, null, null, [], [], [],
            "объект кристалла пропал");
    }
}
