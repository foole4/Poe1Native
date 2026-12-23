using System.Runtime.InteropServices;
using POE2Radar.Core.Game;
using POE2Radar.Core.Pathfinding;
using PlatformInput = global::POE2Radar.Core.Platform.Input;
using XY = System.Numerics.Vector2;

namespace POE2Radar.Overlay;

internal sealed class FivewayWaveTest : IDisposable
{
    const int StartVk = 0x77; // F8
    const int MarkVk = 0x76;  // F7
    const int BlinkVk = 0x52; // R
    const float FallbackRadius = 60f;
    const float CenterClearance = 10f;
    const float EdgeClearance = 5f;
    const float StandBand = 20f;
    const float CursorOutMin = 5f;
    const float CursorOutMax = 15f;
    const int LeaveBlinkLimit = 2;

    [DllImport("user32.dll")] static extern nint GetForegroundWindow();

    readonly PlatformInput input = new();
    readonly List<TestEvent> events = [];
    bool startWasDown, markWasDown, blinkArmed;
    int lastCheck = -1, lastObelisk = -1, leaveBlinks;
    long phaseAt, lastBlinkAt, aimedAt;
    XY leaveAim = new(1, 0);
    public bool Running { get; private set; }
    public string Action { get; private set; } = "ожидание F8";
    public int ProgramWaves { get; private set; }
    public int UserWaves { get; private set; }
    public IReadOnlyList<TestEvent> Events => events;

    public void Tick(nint hwnd, int originX, int originY, int width, int height,
        Poe1Live.Frame? frame, Poe1Live.FivewayWatchSample sample, float moveScale, long now)
    {
        bool startDown = PlatformInput.Down(StartVk);
        bool markDown = PlatformInput.Down(MarkVk);
        if (startDown && !startWasDown) Toggle();
        if (markDown && !markWasDown) Mark(sample);
        startWasDown = startDown;
        markWasDown = markDown;

        NoteWave(sample);
        if (!Running) return;
        if (PlatformInput.Down(27) || hwnd == 0 || GetForegroundWindow() != hwnd)
        {
            Stop(PlatformInput.Down(27) ? "стоп · Esc" : "стоп · нет фокуса игры");
            return;
        }
        if (frame == null || !sample.Found || sample.ObeliskX is not float ox || sample.ObeliskY is not float oy)
        {
            try
            {
                input.ClearAbort();
                input.Begin(hwnd, originX, originY, width, height, now);
                HoldStill();
            }
            catch (Exception) { }
            return;
        }

        try
        {
            input.ClearAbort();
            input.Begin(hwnd, originX, originY, width, height, now);
            var player = frame.Grid;
            var obelisk = new XY(ox, oy);
            float radius = ZoneRadius(sample);
            float stand = radius - EdgeClearance;
            float standMin = Math.Max(CenterClearance, stand - StandBand);
            float distance = XY.Distance(player, obelisk);
            bool outside = distance > radius;
            bool inStand = distance >= standMin && distance <= stand;
            bool tooClose = !outside && distance < standMin;
            if (Action is not ("иду в круг" or "ожидание старта" or "держу кольцо" or "блинк из круга" or "блинк в круг"))
                SetAction(outside ? "иду в круг" : inStand ? "ожидание старта" : "держу кольцо");

            if (tooClose)
            {
                HoldStill();
                SetAction("держу кольцо");
                Steer(player, RingPoint(player, obelisk, stand) - player, width, height, moveScale);
                return;
            }

            if (Action is "иду в круг" or "ожидание старта" or "держу кольцо")
            {
                if (sample.Check == 0 && !outside)
                {
                    BeginLeave(player, obelisk);
                    BlinkToward(player, OutsidePoint(obelisk, radius), width, height, moveScale, now);
                    return;
                }
                if (outside || distance > stand)
                {
                    SetAction("иду в круг");
                    Steer(player, RingPoint(player, obelisk, stand) - player, width, height, moveScale);
                    return;
                }
                HoldStill();
                SetAction("ожидание старта");
                return;
            }

            HoldStill();
            if (Action == "блинк из круга")
            {
                if (outside && (sample.Check != 0 || now - phaseAt > 1200))
                {
                    SetAction("блинк в круг");
                    BlinkToward(player, NearSidePoint(obelisk, stand), width, height, moveScale, now);
                    return;
                }
                if (!outside && leaveBlinks >= LeaveBlinkLimit)
                {
                    Steer(player, OutsidePoint(obelisk, radius) - player, width, height, moveScale);
                    return;
                }
                BlinkToward(player, OutsidePoint(obelisk, radius), width, height, moveScale, now);
                return;
            }

            if (inStand)
            {
                SetAction("ожидание старта");
                return;
            }
            SetAction("блинк в круг");
            BlinkToward(player, NearSidePoint(obelisk, stand), width, height, moveScale, now);
        }
        catch (Exception)
        {
            HoldStill();
        }
    }

    public void Toggle()
    {
        if (Running) Stop("стоп · F8");
        else Start();
    }

    public void MarkFromSite(Poe1Live.FivewayWatchSample sample) => Mark(sample);

    public void Start()
    {
        Running = true;
        ProgramWaves = 0;
        UserWaves = 0;
        events.Clear();
        lastCheck = -1;
        lastObelisk = -1;
        lastBlinkAt = 0;
        blinkArmed = false;
        leaveBlinks = 0;
        SetAction("иду в круг");
        events.Add(new(DateTimeOffset.Now, "test-start", Action, ProgramWaves, UserWaves, -1, -1, false, null));
    }

    public void Stop(string reason)
    {
        if (!Running) { Release(); return; }
        Running = false;
        Release();
        Action = reason;
        events.Add(new(DateTimeOffset.Now, "test-stop", reason, ProgramWaves, UserWaves, lastCheck, lastObelisk, false, null));
    }

    void Mark(Poe1Live.FivewayWatchSample sample)
    {
        UserWaves++;
        events.Add(new(DateTimeOffset.Now, "user-wave", Action, ProgramWaves, UserWaves,
            sample.Check, sample.ObeliskState, sample.Inside, sample.Distance));
    }

    void NoteWave(Poe1Live.FivewayWatchSample sample)
    {
        if (!Running)
        {
            if (sample.Check >= 0) lastCheck = sample.Check;
            if (sample.ObeliskState >= 0) lastObelisk = sample.ObeliskState;
            return;
        }
        bool started = lastCheck == 1 && sample.Check == 0 && (sample.Inside || sample.Distance is <= 60);
        if (!started && lastObelisk == 0 && sample.ObeliskState >= 2 && sample.Check == 0)
            started = true;
        if (started)
        {
            ProgramWaves++;
            events.Add(new(DateTimeOffset.Now, "program-wave", Action, ProgramWaves, UserWaves,
                sample.Check, sample.ObeliskState, sample.Inside, sample.Distance));
        }
        if (sample.Check >= 0) lastCheck = sample.Check;
        if (sample.ObeliskState >= 0) lastObelisk = sample.ObeliskState;
    }

    static float ZoneRadius(Poe1Live.FivewayWatchSample sample) =>
        sample.Radius is float radius && radius is >= 50f and <= 70f ? radius : FallbackRadius;

    void BeginLeave(XY player, XY obelisk)
    {
        leaveAim = player - obelisk;
        if (leaveAim.LengthSquared() < 1) leaveAim = new(1, 0);
        blinkArmed = false;
        leaveBlinks = 0;
        HoldStill();
        SetAction("блинк из круга");
    }

    XY NearSidePoint(XY obelisk, float distance)
    {
        var dir = leaveAim.LengthSquared() < 1 ? new XY(1, 0) : leaveAim;
        return obelisk + XY.Normalize(dir) * distance;
    }

    XY RingPoint(XY player, XY obelisk, float distance)
    {
        var away = player - obelisk;
        if (away.LengthSquared() < 1) away = leaveAim;
        if (away.LengthSquared() < 1) away = new(1, 0);
        return obelisk + XY.Normalize(away) * distance;
    }

    XY OutsidePoint(XY obelisk, float radius)
    {
        float cursor = radius + (CursorOutMin + CursorOutMax) / 2f;
        cursor = Math.Clamp(cursor, radius + CursorOutMin, radius + CursorOutMax);
        return NearSidePoint(obelisk, cursor);
    }

    void SetAction(string action)
    {
        if (Action == action) return;
        Action = action;
        phaseAt = Environment.TickCount64;
        blinkArmed = false;
        events.Add(new(DateTimeOffset.Now, "action", action, ProgramWaves, UserWaves, lastCheck, lastObelisk, false, null));
    }

    void Steer(XY player, XY aim, int width, int height, float moveScale)
    {
        Aim(player, player + aim, width, height, moveScale, walk: true);
        input.Key(81, true);
    }

    void BlinkToward(XY player, XY target, int width, int height, float moveScale, long now)
    {
        HoldStill();
        Aim(player, target, width, height, moveScale, walk: false);
        if (!blinkArmed)
        {
            blinkArmed = true;
            aimedAt = now;
            return;
        }
        if (now - aimedAt < 60) return;
        if (lastBlinkAt != 0 && now - lastBlinkAt < 450) return;
        input.Tap(BlinkVk);
        lastBlinkAt = now;
        blinkArmed = false;
        if (Action == "блинк из круга") leaveBlinks++;
        events.Add(new(DateTimeOffset.Now, "blink", Action, ProgramWaves, UserWaves, lastCheck, lastObelisk, false, null));
    }

    void Aim(XY player, XY target, int width, int height, float moveScale, bool walk)
    {
        var aim = target - player;
        if (aim.LengthSquared() < 1) aim = new(0, -1);
        var center = new XY(width / 2f, height / 2f);
        var matrix = MapProjection.PanelTransform(XY.Zero, XY.Zero, moveScale * height / 1080f);
        var pixel = XY.TransformNormal(aim, matrix);
        XY point;
        if (walk)
        {
            float clamp = Math.Max(1, Math.Max(Math.Abs(pixel.X) / (center.X * .8f), Math.Abs(pixel.Y) / (center.Y * .64f)));
            point = center + pixel / clamp;
            var offset = point - center;
            if (offset.Length() < 90)
            {
                if (offset.LengthSquared() < 1) offset = new(0, -1);
                point = center + XY.Normalize(offset) * 90;
            }
        }
        else point = center + pixel;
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

    internal readonly record struct TestEvent(
        DateTimeOffset Time, string Kind, string Action, int ProgramWaves, int UserWaves,
        int Check, int ObeliskState, bool Inside, float? Distance);
}
