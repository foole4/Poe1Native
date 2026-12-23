using Ui = POE2Radar.Core.Game.Poe1Offsets.Ui;

namespace POE2Radar.Core.Game;

public sealed partial class Poe1Live
{
    public sealed record MapStashView(
        bool Ready, PanelNode? Click, string Reason, string? Tab, string? PageRoot, string? Section,
        PanelNode[] Tiers, PanelNode[] Pages, PanelNode[] Maps, int Columns, int Rows,
        PanelNode[] Uniques);

    public static bool IsMapItem(PanelItem? item) =>
        item?.Path.Contains("/Maps/", StringComparison.OrdinalIgnoreCase) == true;

    public static bool ReadyMap(PanelItem? item) =>
        IsMapItem(item) && item?.Properties?.Identified == true;

    public static string? MapPageRoot(PanelSnapshot snapshot, string panel)
    {
        var nodes = snapshot.Nodes.Where(n => n.Panel == panel).ToArray();
        foreach (var page in nodes.Where(n => n.Kind == "page" && n.IsVisible == true &&
                     n.Path.StartsWith(Ui.StashPages + "/", StringComparison.Ordinal) &&
                     n.Path.Count(c => c == '/') == 5))
        {
            if (MapTabBody(nodes, page.Path))
                return page.Path;
        }
        return null;
    }

    // Regular stash items also sit under page/0/0, so path presence alone
    // is not enough to treat the open tab as the map stash.
    static bool MapTabBody(PanelNode[] nodes, string page)
    {
        if (!nodes.Any(n => n.Path == page + Ui.MapBody)) return false;
        var tiers = nodes.Where(n =>
            n.Width >= 18 && n.Height >= 18 && Math.Abs(n.Width - n.Height) <= Math.Max(6, n.Width * 0.25f) &&
            (n.Path.StartsWith(page + Ui.MapTierRow0 + "/", StringComparison.Ordinal) ||
             n.Path.StartsWith(page + Ui.MapTierRow1 + "/", StringComparison.Ordinal)) &&
            n.Path.Count(c => c == '/') == page.Count(c => c == '/') + 3).ToArray();
        if (tiers.Length >= 8 && SimilarCells(tiers)) return true;
        var uniques = nodes.Where(n =>
            n.Width >= 18 && n.Height >= 18 && Math.Abs(n.Width - n.Height) <= Math.Max(6, n.Width * 0.25f) &&
            n.Path.StartsWith(page + Ui.MapUnique + "/", StringComparison.Ordinal) &&
            n.Path.Count(c => c == '/') == page.Count(c => c == '/') + 5).ToArray();
        if (uniques.Length >= 4 && SimilarCells(uniques)) return true;
        return nodes.Any(n => n.Kind == "item" && IsMapItem(n.Item) &&
            n.Path.StartsWith(page + "/", StringComparison.Ordinal));
    }

    static bool SimilarCells(PanelNode[] cells)
    {
        var widths = cells.Select(n => n.Width).OrderBy(v => v).ToArray();
        float mid = widths[widths.Length / 2];
        return mid >= 18 && cells.Count(n => Math.Abs(n.Width - mid) <= mid * 0.25f) >= Math.Min(8, cells.Length);
    }

    public static MapStashView MapStash(PanelSnapshot snapshot, string panel, string tab, string section)
    {
        var nodes = snapshot.Nodes.Where(n => n.Panel == panel).ToArray();
        if (!nodes.Any(n => n.IsVisible == true))
            return Empty("Сундук закрыт");
        if (string.IsNullOrWhiteSpace(tab))
            return Empty("Укажите название вкладки карт");

        // Unique map stash is a top-level tab, not a folder. Its inner tier
        // pages are classified as nested stash pages, so Storage must not run
        // after the map body is already visible.
        string? root = MapPageRoot(snapshot, panel);
        if (root == null)
        {
            var opened = Storage(snapshot, panel, "", tab.Trim());
            if (!opened.Ready)
            {
                if (opened.Button != null) return new(false, opened.Button, opened.Reason, tab, null, null, [], [], [], 0, 0, []);
                var named = nodes.Where(n => n.IsVisible == true && n.Width > 0 && n.Height > 0 &&
                    string.Equals(n.Text?.Trim(), tab.Trim(), StringComparison.OrdinalIgnoreCase)).ToArray();
                if (named.Length == 1)
                    return new(false, named[0], "Открываю вкладку карт · " + tab, tab, null, null, [], [], [], 0, 0, []);
                root = MapPageRoot(snapshot, panel);
                if (root == null) return Empty(opened.Reason);
            }
            else
            {
                root = MapPageRoot(snapshot, panel);
                if (root == null)
                    return new(false, null, "Вкладка открыта, но страница карт не распознана", tab, null, null, [], [], [], 0, 0, []);
            }
        }

        var visible = nodes.Where(n => n.IsVisible == true && n.Width > 0 && n.Height > 0).ToArray();
        var sized = nodes.Where(n => n.Width > 0 && n.Height > 0).ToArray();
        var tiers = sized.Where(n =>
            (n.Path.StartsWith(root + Ui.MapTierRow0 + "/", StringComparison.Ordinal) ||
             n.Path.StartsWith(root + Ui.MapTierRow1 + "/", StringComparison.Ordinal)) &&
            n.Path.Count(c => c == '/') == root.Count(c => c == '/') + 3).ToArray();
        var uniques = sized.Where(n =>
            n.Path.StartsWith(root + Ui.MapUnique + "/", StringComparison.Ordinal) &&
            n.Path.Count(c => c == '/') == root.Count(c => c == '/') + 5).ToArray();
        var pages = PageButtons(visible, root);
        var maps = visible.Where(n => n.Kind == "item" && IsMapItem(n.Item) &&
            n.Width < 80 && n.Height < 80 &&
            (n.Path.StartsWith(root + Ui.MapGrid + "/", StringComparison.Ordinal) ||
             n.Path.StartsWith(root + Ui.MapGridAlt + "/", StringComparison.Ordinal))).ToArray();
        if (maps.Length == 0)
            maps = visible.Where(n => n.Kind == "item" && IsMapItem(n.Item) && n.Width < 80 && n.Height < 80).ToArray();

        PanelNode? click = null;
        string reason = "Вкладка карт открыта";
        string? active = string.IsNullOrWhiteSpace(section) ? null : section.Trim();
        if (active != null)
        {
            var hit = FindSection(tiers, uniques, active);
            if (hit == null)
                return new(false, null, "Тир не виден · " + active, tab, root, active, tiers, pages, maps,
                    GridOf(maps).Columns, GridOf(maps).Rows, uniques);
            click = hit;
            reason = "Выбор тира · " + active;
        }

        var grid = GridOf(maps);
        bool ready = click == null && maps.Length > 0;
        if (!ready && click == null)
            reason = maps.Length == 0 ? "На текущей сетке нет карт" : reason;
        return new(ready, click, reason, tab, root, active, tiers, pages, maps, grid.Columns, grid.Rows, uniques);

        static MapStashView Empty(string reason) => new(false, null, reason, null, null, null, [], [], [], 0, 0, []);
        static (int Columns, int Rows) GridOf(PanelNode[] maps)
        {
            var sample = maps.FirstOrDefault(n => n.GridColumns is > 0 && n.GridRows is > 0);
            return sample == null ? (0, 0) : (sample.GridColumns!.Value, sample.GridRows!.Value);
        }
    }

    public static PanelNode? FindTier(PanelNode[] tiers, string section) =>
        FindSection(tiers, [], section);

    public static PanelNode? FindSection(PanelNode[] tiers, PanelNode[] uniques, string section)
    {
        var ordered = tiers.OrderBy(n => n.Y).ThenBy(n => n.X).ToArray();
        var unique = uniques.OrderBy(n => n.Y).ThenBy(n => n.X).ToArray();
        string key = section.Trim();
        if (key.StartsWith("Тир ", StringComparison.OrdinalIgnoreCase)) key = key[4..].Trim();
        else if (key.StartsWith("Tier", StringComparison.OrdinalIgnoreCase))
            key = key[4..].Trim().TrimStart(':').Trim();
        if (key.StartsWith("u", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(key[1..], out int uniqueIndex) && uniqueIndex >= 1 && uniqueIndex <= unique.Length)
            return unique[uniqueIndex - 1];
        if (int.TryParse(key, out int tier) && tier >= 1 && tier <= ordered.Length)
            return ordered[tier - 1];
        return ordered.Concat(unique).FirstOrDefault(n =>
            string.Equals(n.Text?.Trim(), section.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    public static string SectionLabel(PanelNode cell, int index, bool unique)
    {
        string? text = cell.Text?.Trim();
        if (!string.IsNullOrWhiteSpace(text) && !text.All(char.IsDigit)) return text;
        return unique ? "Уникальные " + index : "Тир " + index;
    }

    public static int? MapSectionCount(PanelSnapshot snapshot, PanelNode cell)
    {
        var child = snapshot.Nodes.FirstOrDefault(n => n.Panel == cell.Panel && n.Path == cell.Path + "/0");
        return int.TryParse(child?.Text?.Trim(), out int count) ? count : null;
    }

    public static PanelNode? MapUniqueToggle(PanelSnapshot snapshot, string panel)
    {
        string? root = MapPageRoot(snapshot, panel);
        if (root == null) return null;
        return snapshot.Nodes.FirstOrDefault(n => n.Panel == panel && n.IsVisible == true &&
            n.Width is >= 16 and <= 36 && n.Height is >= 20 and <= 40 &&
            (n.Path == root + "/0/5/0" || n.Path == root + "/0/5/1"));
    }

    public static PanelNode? MapPageButton(PanelSnapshot snapshot, string panel, int page)
    {
        if (page is < 1 or > 6) return null;
        string? root = MapPageRoot(snapshot, panel);
        if (root == null) return null;
        var nodes = snapshot.Nodes.Where(n => n.Panel == panel && n.IsVisible == true && n.Width > 0 && n.Height > 0).ToArray();
        var buttons = PageButtons(nodes, root);
        var named = buttons.FirstOrDefault(n => PageNumber(nodes, n) == page);
        if (named != null) return named;
        var ordered = buttons.OrderBy(n => n.X).ToArray();
        return page <= ordered.Length ? ordered[page - 1] : null;
    }

    static PanelNode[] PageButtons(PanelNode[] nodes, string root) =>
        nodes.Where(n => n.IsVisible == true && n.Width > n.Height && n.Width is >= 36 and <= 90 &&
            n.Height is >= 16 and <= 42 &&
            n.Path.StartsWith(root + Ui.MapPages + "/", StringComparison.Ordinal) &&
            n.Path.Count(c => c == '/') == root.Count(c => c == '/') + 4).ToArray();

    static int? PageNumber(PanelNode[] nodes, PanelNode button)
    {
        var label = nodes.FirstOrDefault(n => n.Path == button.Path + "/0/1")?.Text?.Trim()
            ?? nodes.Where(n => n.Path.StartsWith(button.Path + "/", StringComparison.Ordinal))
                .Select(n => n.Text?.Trim()).FirstOrDefault(t => t is { Length: > 0 and <= 2 } && t.All(char.IsDigit));
        return int.TryParse(label, out int page) && page is >= 1 and <= 6 ? page : null;
    }
}
