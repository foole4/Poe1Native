using System.Text.RegularExpressions;
using Ui = POE2Radar.Core.Game.Poe1Offsets.Ui;

namespace POE2Radar.Core.Game;

public sealed partial class Poe1Live
{
    public const string CocoonCrystalPath = "Metadata/Terrain/Leagues/Legion/Objects/LegionCocoonCrystal";

    public sealed record CrystalInspect(
        string Path, float X, float Y, string[] Components, FivewayState[] States,
        bool? Free, string? ItemPath, string? ItemName, int? ItemIlvl,
        int? Level, int? MaxLevel, int? Experience, int? MaxExperience,
        string[] HoverTexts, string[] Hints, string Note);

    public CrystalInspect InspectCrystal(Dot crystal, string[] hoverTexts)
    {
        float x = crystal.Grid?.X ?? 0, y = crystal.Grid?.Y ?? 0;
        var texts = hoverTexts.Where(t => !string.IsNullOrWhiteSpace(t)).Distinct(StringComparer.Ordinal).ToArray();
        if (crystal.Address == 0)
            return new(crystal.Path, x, y, [], [], null, null, null, null, null, null, null, null, texts, [], "Адрес кристалла пустой");

        var components = ComponentNames(crystal.Address);
        var states = ReadMachineStates(crystal.Address);
        var hints = new List<string>();
        nint item = FindCrystalItem(crystal.Address, hints);
        string? itemPath = null, itemName = null;
        int? itemIlvl = null, level = null, maxLevel = null, experience = null, maxExperience = null;
        if (item != 0)
        {
            itemPath = Metadata(item);
            itemName = ItemName(item, itemPath);
            itemIlvl = ReadProperties(item, itemPath)?.Level;
            hints.Add("предмет " + itemPath);
            ReadCocoonProgress(item, hints, ref level, ref maxLevel, ref experience, ref maxExperience);
        }

        bool? free = null;
        ParseCrystalTexts(texts, ref free, ref itemName, ref level, ref maxLevel, ref experience, ref maxExperience);
        if (item != 0) free = false;
        if (free == true)
        {
            itemPath = null;
            itemName = null;
            itemIlvl = null;
            level = maxLevel = experience = maxExperience = null;
            hints.RemoveAll(h => h.Contains("не найден", StringComparison.Ordinal));
        }

        string note = free == true ? "свободен" :
            free == false && level != null && experience != null ? "занят · уровень и опыт прочитаны" :
            free == false ? "занят · уровень или опыт ещё не разобраны" :
            "состояние не подтверждено";
        return new(crystal.Path, x, y, components, states, free, itemPath, itemName, itemIlvl,
            level, maxLevel, experience, maxExperience, texts, hints.ToArray(), note);
    }

    public string[] ReadCrystalHoverTexts(ScreenLabel[] labels, long crystalId)
    {
        var texts = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        void Add(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            text = text.Trim();
            if (text.Length is < 1 or > 200 || !seen.Add(text)) return;
            texts.Add(text);
        }

        foreach (var label in labels)
        {
            if (crystalId != 0 && label.Entity != 0 && label.Entity != crystalId) continue;
            if (crystalId == 0 &&
                !label.Path.Contains("LegionCocoonCrystal", StringComparison.OrdinalIgnoreCase))
                continue;
            Add(label.Text);
            if (label.Element != 0) CollectUiTexts((nint)label.Element, Add);
        }

        var state = LabelState;
        EnsureUiLayout(state);
        if (state == 0) return texts.ToArray();
        var hover = Ptr(state + Ui.Hover);
        if (hover != 0)
        {
            CollectUiTexts(hover, Add);
            var parent = Ptr(hover + Ui.Parent);
            if (parent != 0) CollectUiTexts(parent, Add);
        }
        if (groundTree is { } tree)
        {
            var raised = ChildrenOf(tree.Hovered, tree.Vector, tree.Stride, 64) ?? [];
            foreach (var child in raised)
                if (AddressOk(child)) CollectUiTexts(child, Add);
        }
        return texts.ToArray();
    }

    nint FindCrystalItem(nint crystal, List<string> hints)
    {
        foreach (var (name, component) in CrystalComponents(crystal))
        {
            var found = ScanItemPointer(component, 0x200);
            if (found == 0) continue;
            hints.Add(name + " держит предмет");
            return found;
        }
        hints.Add("предмет в компонентах кристалла не найден");
        return 0;
    }

    nint ScanItemPointer(nint owner, int bytes)
    {
        if (owner == 0) return 0;
        var data = new byte[bytes];
        if (read(owner, data) != data.Length) return 0;
        for (int off = 0x08; off + 8 <= data.Length; off += 8)
        {
            var ptr = (nint)BitConverter.ToInt64(data, off);
            if (!AddressOk(ptr) || ptr == owner) continue;
            var path = Metadata(ptr);
            if (path.StartsWith("Metadata/Items/", StringComparison.OrdinalIgnoreCase) &&
                !path.Any(char.IsControl) && !path.Contains('�'))
                return ptr;
            foreach (int inner in new[] { Poe1Offsets.Fields.WorldItemInner, Poe1Offsets.Fields.WorldItemInnerAlt })
            {
                var item = Ptr(ptr + inner);
                if (!AddressOk(item) || item == ptr) continue;
                path = Metadata(item);
                if (path.StartsWith("Metadata/Items/", StringComparison.OrdinalIgnoreCase) &&
                    !path.Any(char.IsControl) && !path.Contains('�'))
                    return item;
            }
        }
        return 0;
    }

    void ReadCocoonProgress(nint item, List<string> hints,
        ref int? level, ref int? maxLevel, ref int? experience, ref int? maxExperience)
    {
        foreach (var (name, component) in CrystalComponents(item))
        {
            hints.Add("предмет · " + name);
            if (!name.Contains("Incubat", StringComparison.OrdinalIgnoreCase) &&
                !name.Contains("Charge", StringComparison.OrdinalIgnoreCase) &&
                name is not ("Mods" or "Base" or "LocalStats"))
                continue;
            var data = new byte[0x80];
            if (read(component, data) != data.Length) continue;
            var values = new List<int>();
            for (int off = 0x08; off + 4 <= data.Length; off += 4)
            {
                int value = BitConverter.ToInt32(data, off);
                if (value is >= 0 and <= 10_000_000) values.Add(value);
            }
            if (values.Count == 0) continue;
            hints.Add(name + " · " + string.Join(",", values.Take(12)));
            if (level == null)
            {
                for (int i = 0; i + 1 < values.Count; i++)
                {
                    if (values[i] is >= 0 and <= 3 && values[i + 1] is 3)
                    {
                        level = values[i];
                        maxLevel = 3;
                        break;
                    }
                }
            }
        }
    }

    List<(string Name, nint Address)> CrystalComponents(nint entity)
    {
        var result = new List<(string, nint)>();
        if (entity == 0) return result;
        var table = Ptr(Ptr(entity + Poe1Offsets.Fields.EntityDetails) + Poe1Offsets.Fields.ComponentTable) + Poe1Offsets.Fields.ComponentTable;
        var first = Ptr(table);
        long size = Ptr(table + 8) - first;
        if (first == 0 || size is <= 0 or > 4096 || size % 16 != 0) return result;
        var rows = new byte[(int)size];
        if (read(first, rows) != rows.Length) return result;
        Span<byte> name = stackalloc byte[64];
        for (int i = 0; i < rows.Length; i += 16)
        {
            var p = (nint)BitConverter.ToInt64(rows[i..]);
            int index = BitConverter.ToInt32(rows[(i + 8)..]);
            if (p < 0x10000 || p >= 0x7FFFFFFFFFFF || read(p, name) != name.Length) continue;
            int end = name.IndexOf((byte)0);
            if (end <= 0) continue;
            var component = Component(entity, index);
            if (component != 0) result.Add((System.Text.Encoding.ASCII.GetString(name[..end]), component));
        }
        return result;
    }

    void CollectUiTexts(nint root, Action<string?> add)
    {
        var seen = new HashSet<nint>();
        var queue = new Queue<(nint Address, int Depth)>();
        queue.Enqueue((root, 0));
        while (queue.TryDequeue(out var work))
        {
            if (seen.Count >= 240 || !seen.Add(work.Address) || work.Depth > 8) continue;
            add(CrystalUiText(work.Address));
            if (work.Depth >= 8) continue;
            var kids = UiKids(work.Address, 64);
            if (kids == null) continue;
            foreach (var kid in kids)
                if (AddressOk(kid)) queue.Enqueue((kid, work.Depth + 1));
        }
    }

    string? CrystalUiText(nint element)
    {
        foreach (int offset in UiTextOffsets())
        {
            var field = element + offset;
            long length = Value<long>(field + 16), capacity = Value<long>(field + 24);
            if (length is < 1 or > 200 || capacity < length || capacity > 4096) continue;
            var text = Text(capacity < 8 ? field : Ptr(field), (int)length);
            if (text.Length == length && (text.Any(char.IsLetter) || text.Any(char.IsDigit)) &&
                !text.Contains('�') && !text.Contains("Metadata/") &&
                !text.Any(c => char.IsControl(c) && c != '\n' && c != '\r'))
                return text.Trim();
        }
        return LabelText(element);
    }

    static readonly Regex PoeTag = new(@"<[^>{}]*>\{([^{}]*)\}", RegexOptions.Compiled);
    static readonly Regex PoeLink = new(@"\[([^\[\]|]*)\|([^\[\]]+)\]", RegexOptions.Compiled);
    static readonly Regex PoeCount = new(@"(\d{1,3}(?:[ \u00A0]\d{3})+|\d+)\s*/\s*(\d{1,3}(?:[ \u00A0]\d{3})+|\d+)", RegexOptions.Compiled);

    static string PlainPoe(string text)
    {
        string plain = PoeTag.Replace(text, "$1");
        plain = PoeLink.Replace(plain, "$2");
        return plain.Replace('\u00A0', ' ').Trim();
    }

    static bool IsInsertPrompt(string plain) =>
        plain.Contains("insert an Enshroud", StringComparison.OrdinalIgnoreCase) ||
        plain.Contains("Interact to insert", StringComparison.OrdinalIgnoreCase) ||
        plain.Contains("Вставьте", StringComparison.OrdinalIgnoreCase);

    static int? PoeNumber(string raw)
    {
        string digits = raw.Replace(" ", "", StringComparison.Ordinal).Replace("\u00A0", "", StringComparison.Ordinal);
        return int.TryParse(digits, out int value) && value >= 0 ? value : null;
    }

    static void ParseCrystalTexts(string[] texts, ref bool? free, ref string? itemName,
        ref int? level, ref int? maxLevel, ref int? experience, ref int? maxExperience)
    {
        bool insert = false, occupied = false;
        string? armour = null, unique = null;
        foreach (var text in texts)
        {
            string plain = PlainPoe(text);
            if (IsInsertPrompt(plain)) insert = true;
            if (armour == null && plain.StartsWith("Enshrouded ", StringComparison.OrdinalIgnoreCase) &&
                !plain.Contains("items can", StringComparison.OrdinalIgnoreCase) && plain.Length <= 80)
                armour = plain;
            var uniqueAt = plain.IndexOf("Original Unique:", StringComparison.OrdinalIgnoreCase);
            if (unique == null && uniqueAt >= 0)
            {
                string name = plain[(uniqueAt + "Original Unique:".Length)..].Trim();
                if (name.Length is > 0 and <= 80) unique = name;
            }

            var match = PoeCount.Match(plain);
            if (!match.Success) continue;
            int? current = PoeNumber(match.Groups[1].Value);
            int? max = PoeNumber(match.Groups[2].Value);
            if (current == null || max is null or <= 0 || current > max) continue;
            if (plain.Contains("Variant Rarity", StringComparison.OrdinalIgnoreCase) ||
                plain.Contains("Редкость варианта", StringComparison.OrdinalIgnoreCase))
            {
                level = current;
                maxLevel = max;
                occupied = true;
            }
            else if (plain.Contains("Variants Tested", StringComparison.OrdinalIgnoreCase) ||
                     plain.Contains("Experience", StringComparison.OrdinalIgnoreCase) ||
                     plain.Contains("Опыт", StringComparison.OrdinalIgnoreCase))
            {
                experience = current;
                maxExperience = max;
                occupied = true;
            }
        }

        if (armour != null || unique != null) occupied = true;
        if (occupied)
        {
            free = false;
            itemName = armour == null ? unique : unique == null ? armour : armour + " · " + unique;
            return;
        }
        if (insert) free = true;
    }

    public sealed record CrystalWindow(
        bool Open, PanelNode? Window, PanelNode? Slot, PanelNode? Insert, PanelNode? Close,
        PanelNode? Item, bool InsertReady, string Detail = "");

    public static CrystalWindow ReadCrystalWindow(PanelSnapshot panels)
    {
        var league = panels.Nodes.Where(n => n.Panel == "League").ToArray();
        var shown = league.Where(n => n.IsVisible != false).ToArray();
        var window = shown.FirstOrDefault(n => n.Path.Length == 0 || n.Kind == "panel")
            ?? shown.FirstOrDefault(n => n.Width >= 160 && n.Height >= 200);
        var insert = shown.FirstOrDefault(n => n.Path == "3") ?? shown.FirstOrDefault(ButtonLike);
        var close = shown.FirstOrDefault(n => n.Path == "2") ?? shown.FirstOrDefault(CloseLike);
        var slot = shown.FirstOrDefault(n => n.Path == "4") ?? shown.FirstOrDefault(SlotLike);
        var label = shown.FirstOrDefault(n => n.Path == "3/0" || IsCrystalInsertText(n.Text));
        var item = panels.Nodes.FirstOrDefault(n =>
            n.Panel == "League" && n.IsVisible != false && n.Item != null &&
            (n.Path == "4" || n.Path.StartsWith("4/", StringComparison.Ordinal)));
        bool open = insert != null && insert.IsVisible != false &&
            (label != null || close != null && slot != null || window != null);
        bool ready = insert?.IsActive == true || item != null;
        string detail = "панели league " + league.Length + " · видимых " + shown.Length +
            " · insert " + (label?.Text ?? "нет") +
            " · active " + (insert?.IsActive == true ? "да" : "нет") +
            " · close " + (close == null ? "нет" : "да") +
            " · окно " + (open ? "да" : "нет");
        return new(open, window, slot, insert, close, item, ready, detail);
    }

    public CrystalWindow ReadCrystalWindowLive(int width, int height)
    {
        var state = LabelState;
        EnsureUiLayout(state);
        var root = state == 0 ? 0 : Ptr(state + Ui.InGameUi);
        var league = root == 0 ? 0 : Ptr(root + Ui.League);
        if (league == 0 || Shown(league) != true)
            return new(false, null, null, null, null, null, false, "live league скрыт");
        BoxOf(league, width, height, out var wx, out var wy, out var ww, out var wh);
        var window = LiveNode("", wx, wy, ww, wh, null, Active(league));
        var kids = CrystalKids(league, 16);
        PanelNode? insert = LiveChild(kids, 3, width, height, "3");
        PanelNode? close = LiveChild(kids, 2, width, height, "2");
        PanelNode? slot = LiveChild(kids, 4, width, height, "4");
        string? insertText = null;
        if (kids.Length > 3 && AddressOk(kids[3]))
        {
            insertText = CrystalUiText(kids[3]);
            foreach (var child in CrystalKids(kids[3], 8))
                insertText ??= CrystalUiText(child);
        }
        if (insert != null && insertText != null) insert = insert with { Text = insertText };
        bool open = insert != null && close != null && slot != null;
        bool ready = insert?.IsActive == true;
        string detail = "live league детей " + kids.Length +
            " · insert " + (insertText ?? "нет") +
            " · active " + (ready ? "да" : "нет") +
            " · close " + (close == null ? "нет" : "да") +
            " · окно " + (open ? "да" : "нет");
        return new(open, window, slot, insert, close, null, ready, detail);
    }

    nint[] CrystalKids(nint parent, int limit)
    {
        int stride = groundTree is { } tree && tree.Stride is 8 or 16 ? tree.Stride : 8;
        return ChildrenOf(parent, Ui.Children, stride, limit)
            ?? ChildrenOf(parent, Ui.Children, stride == 8 ? 16 : 8, limit)
            ?? [];
    }

    PanelNode? LiveChild(nint[] kids, int index, int width, int height, string path)
    {
        if (index < 0 || index >= kids.Length || !AddressOk(kids[index])) return null;
        if (!BoxOf(kids[index], width, height, out var x, out var y, out var w, out var h)) return null;
        return LiveNode(path, x, y, w, h, CrystalUiText(kids[index]), Active(kids[index]));
    }

    static PanelNode LiveNode(string path, float x, float y, float w, float h, string? text, bool? active) =>
        new("League", path, "node", text, true, true, x, y, w, h, null, null, null, null, null, null, IsActive: active);

    bool? Shown(nint element)
    {
        int flagsAt = Ui.Flags > 0 ? Ui.Flags : Ui.Parent + 8;
        return (Value<uint>(element + flagsAt) & Ui.VisibleBit) != 0;
    }

    bool? Active(nint element)
    {
        int flagsAt = Ui.Flags > 0 ? Ui.Flags : Ui.Parent + 8;
        return (Value<uint>(element + flagsAt) & Ui.ActiveBit) != 0;
    }

    static bool ButtonLike(PanelNode n) =>
        n.Width is >= 64 and <= 180 && n.Height is >= 16 and <= 56 && n.Width > n.Height * 1.6f;

    static bool CloseLike(PanelNode n) =>
        n.Width is >= 14 and <= 42 && n.Height is >= 14 and <= 42 && Math.Abs(n.Width - n.Height) <= 8;

    static bool SlotLike(PanelNode n) =>
        n.Height >= 70 && n.Width >= 40 && n.Height > n.Width * 1.3f;

    public static bool IsCocoonItem(PanelItem? item) =>
        item != null && (
            item.Path.Contains("Cocooned", StringComparison.OrdinalIgnoreCase) ||
            item.Path.Contains("/Legion/Cocoon", StringComparison.OrdinalIgnoreCase) ||
            item.Name.Contains("Enshrouded", StringComparison.OrdinalIgnoreCase) ||
            item.Name.Contains("Cocoon", StringComparison.OrdinalIgnoreCase));

    static bool IsCrystalInsertText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        var value = text.Trim();
        return value.Equals("insert", StringComparison.OrdinalIgnoreCase) ||
            value.Equals("вставить", StringComparison.OrdinalIgnoreCase);
    }
}
