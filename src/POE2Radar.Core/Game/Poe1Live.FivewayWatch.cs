using System.Text;
using Ui = POE2Radar.Core.Game.Poe1Offsets.Ui;
using XY = System.Numerics.Vector2;

namespace POE2Radar.Core.Game;

public sealed partial class Poe1Live
{
    public sealed record FivewayState(string Name, long Value);
    public sealed record FivewayWatchSample(
        DateTimeOffset Time, string Zone, float PlayerX, float PlayerY,
        bool Found, float? ObeliskX, float? ObeliskY, float? Distance,
        int Check, int ObeliskState, FivewayState[] States, FivewayState[] EffectStates,
        int Effects, string? Timer, int TimerSeconds,
        int Monsters, int Living, int Endless, string Note, string[] Components,
        string MachineHex, string ZoneHex, string[] MachineHints,
        bool Inside, float? Radius, string Phase);

    long nextFivewayWatch;
    long nextFivewayPanelSearch;
    nint fivewayTimer, fivewayIdle;
    FivewayWatchSample? lastFivewayWatch;

    public FivewayWatchSample ReadFivewayWatch(Frame? frame, int width, int height, bool diagnostics = true)
    {
        var now = Environment.TickCount64;
        if (lastFivewayWatch != null && now < nextFivewayWatch) return lastFivewayWatch;
        nextFivewayWatch = now + 100;
        var time = DateTimeOffset.UtcNow;
        if (frame == null)
            return lastFivewayWatch = new(time, "", 0, 0, false, null, null, null, -1, -1, [], [], 0, null, -1, 0, 0, 0, Status, [], "", "", [], false, null, "нет кадра");

        var initiator = frame.Objects.FirstOrDefault(o =>
            o.Path.Contains("LegionEndlessInitiator", StringComparison.OrdinalIgnoreCase));
        var effects = frame.Objects.Where(o =>
            o.Path.Contains("SleepableServerEffect", StringComparison.OrdinalIgnoreCase)).ToArray();
        var monsters = frame.Objects.Where(o =>
            o.Path.StartsWith("Metadata/Monsters/", StringComparison.OrdinalIgnoreCase)).ToArray();
        int living = monsters.Count(o => o.Hp != 0);
        int endless = monsters.Count(o => o.Path.Contains("Endless", StringComparison.OrdinalIgnoreCase));

        FivewayState[] states = [];
        FivewayState[] effectStates = [];
        string[] components = [];
        int check = -1, obelisk = -1;
        string note = "Обелиск не найден";
        if (initiator != null)
        {
            components = ComponentNames(initiator.Address);
            states = ReadMachineStates(initiator.Address);
            check = StateValue(states, "checking_control_zone");
            obelisk = StateValue(states, "obelisk_state");
            note = initiator.Address == 0 ? "Обелиск найден, адрес пустой" :
                states.Length == 0 ? "Обелиск найден, состояния не прочитаны" : "Обелиск найден";
        }
        string machineHex = "", zoneHex = "";
        string[] machineHints = [];
        if (diagnostics && initiator != null)
        {
            var machine = NamedComponent(initiator.Address, "StateMachine\0"u8);
            var zone = NamedComponent(initiator.Address, "ControlZone\0"u8);
            machineHex = HexDump(machine, 0x200);
            zoneHex = HexDump(zone, 0x100);
            machineHints = FindNamedStates(machine)
                .Concat(VectorDump(machine, 0x160))
                .Concat(DumpDefinition(machine))
                .Concat(ZoneHints(zone))
                .ToArray();
        }
        foreach (var effect in effects)
        {
            var extra = ReadMachineStates(effect.Address);
            if (extra.Length == 0) continue;
            effectStates = extra;
            if (check < 0) check = StateValue(extra, "checking_control_zone");
            if (obelisk < 0) obelisk = StateValue(extra, "obelisk_state");
        }

        float? ox = initiator?.Grid?.X, oy = initiator?.Grid?.Y;
        float? distance = ox is float x && oy is float y
            ? XY.Distance(frame.Grid, new XY(x, y)) : null;
        float? radius = ReadZoneRadius(initiator?.Address ?? 0);
        bool inside = distance is float d && d <= (radius is float r && r > 2 ? r : 60f);
        var timer = ReadMissionClock();
        int seconds = ParseClock(timer);
        string phase = initiator == null ? "обелиск не найден" :
            obelisk < 0 ? "состояния не прочитаны" :
            obelisk == 0 ? "ожидание запуска" :
            obelisk == 1 ? "запуск волны" : "волна идёт";
        if (!string.IsNullOrEmpty(timer)) phase += " · таймер " + timer;
        return lastFivewayWatch = new(time, frame.Name, frame.Grid.X, frame.Grid.Y,
            initiator != null, ox, oy, distance, check, obelisk, states, effectStates,
            effects.Length, timer, seconds, monsters.Length, living, endless, note, components,
            machineHex, zoneHex, machineHints, inside, radius, phase);
    }

    string HexDump(nint address, int length)
    {
        if (address == 0 || length <= 0) return "";
        var data = new byte[length];
        int n = read(address, data);
        return n <= 0 ? "" : Convert.ToHexString(data, 0, n);
    }

    string[] PointerHints(nint machine)
    {
        if (machine == 0) return [];
        var hints = new List<string>();
        var data = new byte[0x200];
        if (read(machine, data) != data.Length) return [];
        for (int off = 0; off + 8 <= data.Length; off += 8)
        {
            var ptr = (nint)BitConverter.ToInt64(data, off);
            var name = StateName(ptr);
            if (name != null) hints.Add($"+{off:X}={name}");
            else if (AddressOk(ptr))
            {
                var nested = StateName(Ptr(ptr));
                if (nested != null) hints.Add($"+{off:X}->+0={nested}");
                nested = StateName(Ptr(ptr + 8));
                if (nested != null) hints.Add($"+{off:X}->+8={nested}");
            }
        }
        return hints.Take(24).ToArray();
    }

    string[] ScanStateNames(nint address, int length)
    {
        if (address == 0) return [];
        var data = new byte[length];
        if (read(address, data) != data.Length) return [];
        var hints = new List<string>();
        for (int off = 0; off + 8 <= data.Length; off += 8)
        {
            var ptr = (nint)BitConverter.ToInt64(data, off);
            var name = StateName(ptr);
            if (name != null) hints.Add($"scan+{off:X}={name}");
            if (!AddressOk(ptr)) continue;
            var nested = new byte[0x80];
            if (read(ptr, nested) != nested.Length) continue;
            for (int inner = 0; inner + 8 <= nested.Length; inner += 8)
            {
                name = StateName((nint)BitConverter.ToInt64(nested, inner));
                if (name != null) hints.Add($"scan+{off:X}+{inner:X}={name}");
            }
        }
        return hints.Take(32).ToArray();
    }

    string[] FindNamedStates(nint machine)
    {
        if (machine == 0) return [];
        var hints = new List<string>();
        var seen = new HashSet<nint>();
        var queue = new Queue<(nint Address, int Depth, string Path)>();
        queue.Enqueue((machine, 0, "sm"));
        while (queue.TryDequeue(out var work) && seen.Count < 160)
        {
            if (!seen.Add(work.Address)) continue;
            var self = StateName(work.Address);
            if (self != null) hints.Add(work.Path + "=" + self);
            var data = new byte[work.Depth == 0 ? 0x200 : 0x80];
            int n = read(work.Address, data);
            if (n < 8) continue;
            if (work.Depth >= 4) continue;
            for (int off = 0; off + 8 <= n; off += 8)
            {
                var ptr = (nint)BitConverter.ToInt64(data, off);
                if (AddressOk(ptr)) queue.Enqueue((ptr, work.Depth + 1, work.Path + $"+{off:X}"));
            }
        }
        var names = hints.Where(h => h.Contains('=')).Take(30).ToList();
        var namePtr = Ptr(Ptr(machine + 0x158) + 0x10);
        if (namePtr != 0)
        {
            var first = ReadStdStringAt(namePtr);
            var second = ReadStdStringAt(namePtr + 0xC0);
            if (first != null) names.Add("name0=" + first);
            if (second != null) names.Add("name1=" + second);
        }
        return names.ToArray();
    }

    string[] DumpDefinition(nint machine)
    {
        var definition = Ptr(machine + 0x158);
        if (definition == 0) return ["def=0"];
        var hints = new List<string> { "def " + HexDump(definition, 0x40) };
        var table = Ptr(definition + 0x10);
        if (table != 0)
        {
            var first = ReadStdStringAt(table);
            var second = ReadStdStringAt(table + 0xC0);
            if (first != null) hints.Add("table0=" + first);
            if (second != null) hints.Add("tableC0=" + second);
        }
        return hints.ToArray();
    }

    string[] ZoneHints(nint zone)
    {
        if (zone == 0) return ["zone=0"];
        var data = new byte[0x100];
        int n = read(zone, data);
        if (n < 16) return ["zone unreadable"];
        var hints = new List<string>();
        for (int off = 0; off + 4 <= n; off += 4)
        {
            float value = BitConverter.ToSingle(data, off);
            if (float.IsFinite(value) && value is > 2 and < 400)
                hints.Add($"zone+{off:X}={value:0.##}");
        }
        return hints.Take(16).ToArray();
    }

    float? ReadZoneRadius(nint entity)
    {
        if (entity == 0) return null;
        var zone = NamedComponent(entity, "ControlZone\0"u8);
        if (zone == 0) return null;
        var data = new byte[0x100];
        int n = read(zone, data);
        float? best = null;
        for (int off = 0; off + 4 <= n; off += 4)
        {
            float value = BitConverter.ToSingle(data, off);
            if (!float.IsFinite(value) || value is < 20 or > 120) continue;
            if (best == null || Math.Abs(value - 60) < Math.Abs(best.Value - 60)) best = value;
        }
        return best;
    }

    string[] WideDump(nint address, int length)
    {
        if (address == 0) return ["def=0"];
        var data = new byte[length];
        int n = read(address, data);
        if (n <= 0) return ["def unreadable"];
        var hints = new List<string> { Convert.ToHexString(data, 0, n) };
        for (int i = 0; i + 8 <= n; i += 8)
        {
            var ptr = (nint)BitConverter.ToInt64(data, i);
            var name = StateName(ptr);
            if (name != null) hints.Add($"def+{i:X}={name}");
        }
        return hints.ToArray();
    }

    string[] VectorDump(nint machine, int offset)
    {
        if (machine == 0) return [];
        var first = Ptr(machine + offset);
        var last = Ptr(machine + offset + 8);
        long bytes = last - first;
        if (first == 0 || bytes is <= 0 or > 512) return [$"vec+{offset:X} empty {bytes}"];
        var data = new byte[(int)bytes];
        if (read(first, data) != data.Length) return [$"vec+{offset:X} unreadable"];
        return [$"vec+{offset:X} {Convert.ToHexString(data)}"];
    }

    string[] NestedDump(nint machine, int offset)
    {
        if (machine == 0) return [];
        var ptr = Ptr(machine + offset);
        if (ptr == 0) return [$"+{offset:X}=0"];
        var data = new byte[0x80];
        int n = read(ptr, data);
        if (n <= 0) return [$"+{offset:X} unreadable"];
        var hints = new List<string> { $"+{offset:X} {Convert.ToHexString(data, 0, n)}" };
        for (int i = 0; i + 8 <= n; i += 8)
        {
            var name = StateName((nint)BitConverter.ToInt64(data, i)) ?? StateName(Ptr((nint)BitConverter.ToInt64(data, i)));
            if (name != null) hints.Add($"+{offset:X}+{i:X}={name}");
        }
        return hints.ToArray();
    }

    string[] ComponentNames(nint entity)
    {
        if (entity == 0) return [];
        var table = Ptr(Ptr(entity + Poe1Offsets.Fields.EntityDetails) + Poe1Offsets.Fields.ComponentTable) + Poe1Offsets.Fields.ComponentTable;
        var first = Ptr(table);
        long size = Ptr(table + 8) - first;
        if (first == 0 || size is <= 0 or > 4096 || size % 16 != 0) return [];
        var names = new List<string>();
        Span<byte> name = stackalloc byte[64];
        for (int i = 0; i < size; i += 16)
        {
            var p = Ptr(first + i);
            if (p == 0 || read(p, name) != name.Length) continue;
            int end = name.IndexOf((byte)0);
            if (end <= 0) continue;
            names.Add(Encoding.ASCII.GetString(name[..end]));
        }
        return names.ToArray();
    }

    static int StateValue(FivewayState[] states, string name) =>
        states.FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } hit
            ? (int)hit.Value : -1;

    FivewayState[] ReadMachineStates(nint entity)
    {
        if (entity == 0) return [];
        var machine = NamedComponent(entity, "StateMachine\0"u8);
        if (machine == 0) return [];
        var named = ReadNamedMachineStates(machine);
        if (named.Length > 0) return named;
        var found = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        var data = new byte[0x200];
        if (read(machine, data) != data.Length) return [];

        void Take(string? name, long value)
        {
            if (string.IsNullOrWhiteSpace(name) || value is < 0 or > 32) return;
            found[name] = value;
        }

        for (int off = 0x08; off + 16 <= data.Length; off += 8)
        {
            var ptr = (nint)BitConverter.ToInt64(data, off);
            Take(StateName(ptr), BitConverter.ToInt64(data, off + 8));
            Take(StateName(ptr), BitConverter.ToInt32(data, off + 8));
            if (!AddressOk(ptr)) continue;
            var nested = new byte[0x40];
            if (read(ptr, nested) != nested.Length) continue;
            for (int inner = 0; inner + 16 <= nested.Length; inner += 8)
            {
                var namePtr = (nint)BitConverter.ToInt64(nested, inner);
                Take(StateName(namePtr), BitConverter.ToInt64(nested, inner + 8));
                Take(StateName(namePtr), BitConverter.ToInt32(nested, inner + 8));
            }
        }

        for (int off = 0x08; off + 16 <= data.Length; off += 8)
        {
            var first = (nint)BitConverter.ToInt64(data, off);
            var last = (nint)BitConverter.ToInt64(data, off + 8);
            long bytes = last - first;
            if (!AddressOk(first) || bytes is < 8 or > 512) continue;
            foreach (int stride in new[] { 8, 16, 24, 32 })
            {
                if (bytes % stride != 0) continue;
                int count = (int)(bytes / stride);
                if (count is < 1 or > 32) continue;
                var rows = new byte[(int)bytes];
                if (read(first, rows) != rows.Length) continue;
                for (int i = 0; i < count; i++)
                {
                    int at = i * stride;
                    if (stride == 8)
                    {
                        var entry = (nint)BitConverter.ToInt64(rows, at);
                        if (!AddressOk(entry)) continue;
                        var body = new byte[0x30];
                        if (read(entry, body) != body.Length) continue;
                        for (int inner = 0; inner + 16 <= body.Length; inner += 8)
                            Take(StateName((nint)BitConverter.ToInt64(body, inner)), BitConverter.ToInt64(body, inner + 8));
                    }
                    else
                    {
                        Take(StateName((nint)BitConverter.ToInt64(rows, at)), BitConverter.ToInt64(rows, at + 8));
                        if (stride >= 16)
                            Take(StateName((nint)BitConverter.ToInt64(rows, at + 8)), BitConverter.ToInt64(rows, at));
                    }
                }
            }

            // ExileAPI хранит имена и значения двумя соседними векторами.
            if (off + 24 <= data.Length)
            {
                var values = (nint)BitConverter.ToInt64(data, off + 16);
                if (AddressOk(values) && bytes % 8 == 0)
                {
                    int count = (int)(bytes / 8);
                    if (count is >= 1 and <= 32)
                    {
                        var nameRows = new byte[(int)bytes];
                        var valueRows = new byte[count * 8];
                        if (read(first, nameRows) == nameRows.Length && read(values, valueRows) == valueRows.Length)
                        {
                            for (int i = 0; i < count; i++)
                            {
                                Take(StateName((nint)BitConverter.ToInt64(nameRows, i * 8)), BitConverter.ToInt64(valueRows, i * 8));
                                Take(StateName((nint)BitConverter.ToInt64(nameRows, i * 8)), BitConverter.ToInt32(valueRows, i * 4));
                            }
                        }
                    }
                }
            }
        }

        return found.Select(pair => new FivewayState(pair.Key, pair.Value))
            .OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    FivewayState[] ReadNamedMachineStates(nint machine)
    {
        var values = ReadStateValues(machine + 0x160);
        if (values.Length == 0) return [];
        var names = ReadStateNames(Ptr(machine + 0x158), values.Length);
        if (names.Length != values.Length) return [];
        return names.Select((name, i) => new FivewayState(name, values[i])).ToArray();
    }

    string[] ReadStateNames(nint definition, int count)
    {
        if (definition == 0 || count is < 1 or > 16) return [];
        var table = Ptr(definition + 0x10);
        if (table == 0) return [];
        foreach (int stride in new[] { 0xC0, 0x20, 0x18, 0x28, 0x30, 0x40, 0x48, 0x50, 0x60, 0x80, 0x90, 0xA0, 0xB0 })
        {
            var names = ReadStridedNames(table, stride, count);
            if (names.Length == count) return names;
        }
        var scanned = ScanTableNames(table, count);
        return scanned.Length == count ? scanned : [];
    }

    string[] ReadStridedNames(nint table, int stride, int count)
    {
        var names = new string[count];
        for (int i = 0; i < count; i++)
        {
            var name = ReadStdStringAt(table + i * stride) ?? StateName(Ptr(table + i * stride));
            if (name == null) return [];
            names[i] = name;
        }
        return names;
    }

    string[] ScanTableNames(nint table, int count)
    {
        var data = new byte[Math.Min(0x400, Math.Max(0x80, count * 0xC0 + 0x20))];
        int n = read(table, data);
        if (n < 0x20) return [];
        var names = new List<string>();
        for (int off = 0; off + 0x20 <= n && names.Count < count; off += 8)
        {
            var name = ReadStdString(data, off, n);
            if (name != null && !names.Contains(name, StringComparer.OrdinalIgnoreCase))
                names.Add(name);
        }
        return names.ToArray();
    }

    string? ReadStdStringAt(nint address)
    {
        var data = new byte[0x20];
        return read(address, data) == data.Length ? ReadStdString(data, 0, data.Length) : null;
    }

    string? ReadStdString(byte[] data, int offset, int length)
    {
        if (offset + 0x20 > length) return null;
        long size = BitConverter.ToInt64(data, offset + 0x10);
        long cap = BitConverter.ToInt64(data, offset + 0x18);
        if (size is < 3 or > 48 || cap < size || cap > 64) return null;
        if (cap <= 15)
        {
            var text = Encoding.ASCII.GetString(data, offset, (int)size).TrimEnd('\0');
            return LooksLikeState(text) ? text : null;
        }
        var ptr = (nint)BitConverter.ToInt64(data, offset);
        return StateName(ptr);
    }

    long[] ReadStateValues(nint vector)
    {
        var first = Ptr(vector);
        var last = Ptr(vector + 8);
        long bytes = last - first;
        if (first == 0 || bytes is < 8 or > 256 || bytes % 8 != 0) return [];
        var data = new byte[(int)bytes];
        if (read(first, data) != data.Length) return [];
        var values = new long[data.Length / 8];
        for (int i = 0; i < values.Length; i++)
            values[i] = BitConverter.ToInt64(data, i * 8);
        return values;
    }

    string? StateName(nint address)
    {
        if (!AddressOk(address)) return null;
        var wide = Text(address, 48).Trim();
        if (LooksLikeState(wide)) return wide;
        Span<byte> raw = stackalloc byte[48];
        int n = read(address, raw);
        if (n < 4) return null;
        int end = raw[..n].IndexOf((byte)0);
        if (end < 3) return null;
        var ascii = Encoding.ASCII.GetString(raw[..end]);
        return LooksLikeState(ascii) ? ascii : null;
    }

    static bool LooksLikeState(string text) =>
        text.Length is >= 3 and <= 48 &&
        text.All(c => char.IsAsciiLetterOrDigit(c) || c == '_') &&
        text.Any(char.IsLetter);

    string? ReadMissionClock()
    {
        var cached = ReadCachedFivewayClock();
        if (cached != null) return cached;
        var state = LabelState;
        EnsureUiLayout(state);
        var root = Ptr(state + Ui.InGameUi);
        if (root == 0 || state == 0) return null;
        var panels = UiKids(root, 512);
        if (panels == null) return null;
        if (Poe1Offsets.Fiveway.PanelIndex >= 0 && Poe1Offsets.Fiveway.PanelIndex < panels.Length)
        {
            var hintedClock = ReadFivewayPanelClock(panels[Poe1Offsets.Fiveway.PanelIndex], root);
            if (hintedClock != null) return hintedClock;
        }
        var now = Environment.TickCount64;
        if (now < nextFivewayPanelSearch) return null;
        nextFivewayPanelSearch = now + 2000;
        foreach (var panel in panels)
        {
            if (!AddressOk(panel) || !FivewayPanel(panel)) continue;
            var clock = ReadFivewayPanelClock(panel, root);
            if (clock != null) return clock;
        }
        return null;
    }

    string? ReadCachedFivewayClock()
    {
        if (fivewayTimer != 0)
        {
            var text = UiCaption(fivewayTimer);
            if (ParseClock(text) >= 0 || text == "--:--") return text;
        }
        if (fivewayIdle != 0)
        {
            var text = UiCaption(fivewayIdle);
            if (ParseClock(text) >= 0 || text == "--:--") return text;
        }
        fivewayTimer = 0;
        fivewayIdle = 0;
        return null;
    }

    bool FivewayPanel(nint panel)
    {
        foreach (var text in FivewayPanelTexts(panel))
        {
            if (text.Equals("Return to the Ring", StringComparison.OrdinalIgnoreCase) ||
                text.Equals("ready for next round", StringComparison.OrdinalIgnoreCase) ||
                text == "--:--")
                return true;
        }
        return false;
    }

    string? ReadFivewayPanelClock(nint panel, nint root)
    {
        if (!AddressOk(panel)) return null;
        var timed = FollowUiPath(panel, Poe1Offsets.Fiveway.TimerPath);
        if (timed != 0)
        {
            var text = UiCaption(timed);
            if ((ParseClock(text) >= 0 || text == "--:--") && (FivewayShown(timed, root) || FivewayPanel(panel)))
            {
                fivewayTimer = timed;
                return text;
            }
        }
        var idleNode = FollowUiPath(panel, Poe1Offsets.Fiveway.IdlePath);
        string? idle = null;
        if (idleNode != 0)
        {
            var text = UiCaption(idleNode);
            if (ParseClock(text) >= 0 && (FivewayShown(idleNode, root) || FivewayPanel(panel)))
            {
                fivewayIdle = idleNode;
                return text;
            }
            if (text == "--:--")
            {
                fivewayIdle = idleNode;
                idle = text;
            }
        }
        if (!FivewayPanel(panel) && idle == null) return null;
        foreach (var (address, text) in FivewayPanelCaptions(panel))
        {
            if (!FivewayShown(address, root)) continue;
            if (ParseClock(text) >= 0) return text;
            if (text == "--:--") idle = text;
        }
        return idle;
    }

    nint FollowUiPath(nint start, string? path)
    {
        if (start == 0 || string.IsNullOrWhiteSpace(path)) return 0;
        nint current = start;
        foreach (var part in path.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!int.TryParse(part, out int index) || index < 0) return 0;
            var kids = UiKids(current, 64);
            if (kids == null || index >= kids.Length || !AddressOk(kids[index])) return 0;
            current = kids[index];
        }
        return current;
    }

    IEnumerable<string> FivewayPanelTexts(nint panel)
    {
        foreach (var item in FivewayPanelCaptions(panel))
            yield return item.Text;
    }

    IEnumerable<(nint Address, string Text)> FivewayPanelCaptions(nint panel)
    {
        var queue = new Queue<(nint Address, int Depth)>();
        var seen = new HashSet<nint>();
        queue.Enqueue((panel, 0));
        while (queue.TryDequeue(out var work))
        {
            if (seen.Count >= 400 || !seen.Add(work.Address) || work.Depth > 8) continue;
            var text = UiCaption(work.Address);
            if (text.Length > 0) yield return (work.Address, text);
            if (work.Depth >= 8) continue;
            var kids = UiKids(work.Address, 64);
            if (kids == null) continue;
            foreach (var kid in kids)
                if (AddressOk(kid)) queue.Enqueue((kid, work.Depth + 1));
        }
    }

    nint[]? UiKids(nint parent, int limit)
    {
        var eight = ChildrenOf(parent, Ui.Children, 8, limit);
        if (eight != null) return eight;
        int stride = groundTree is { } tree ? tree.Stride : 16;
        return ChildrenOf(parent, Ui.Children, stride, limit)
            ?? ChildrenOf(parent, Ui.Children, stride == 8 ? 16 : 8, limit);
    }

    string UiCaption(nint address)
    {
        foreach (int textAt in UiTextOffsets())
        {
            long length = Value<long>(address + textAt + 16), capacity = Value<long>(address + textAt + 24);
            if (length is < 1 or > 80 || capacity < length || capacity > 1024) continue;
            var text = Text(capacity < 8 ? address + textAt : Ptr(address + textAt), (int)length).Trim();
            if (text.Length == length) return text;
        }
        return "";
    }

    static int[] UiTextOffsets()
    {
        if (Ui.Text <= 0) return Ui.TextCandidates;
        if (Ui.TextCandidates.Contains(Ui.Text)) return [Ui.Text, ..Ui.TextCandidates.Where(x => x != Ui.Text)];
        return [Ui.Text, ..Ui.TextCandidates];
    }

    bool FivewayShown(nint element, nint root)
    {
        nint current = element;
        int flagsAt = Ui.Flags > 0 ? Ui.Flags : Ui.Parent + 8;
        for (int depth = 0; depth < 16; depth++)
        {
            if ((Value<uint>(current + flagsAt) & Ui.VisibleBit) == 0) return false;
            var parent = Ptr(current + Ui.Parent);
            if (parent == 0 || parent == root) return true;
            if (!AddressOk(parent)) return false;
            current = parent;
        }
        return false;
    }

    static int ParseClock(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Contains(' ')) return -1;
        var parts = text.Split(':');
        return parts.Length == 2 && parts[1].Length == 2 &&
            int.TryParse(parts[0], out int min) && int.TryParse(parts[1], out int sec) &&
            min is >= 0 and <= 60 && sec is >= 0 and <= 59
            ? min * 60 + sec : -1;
    }
}
