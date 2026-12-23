using Vector2 = System.Numerics.Vector2;
using POE2Radar.Core.Game;

namespace POE2Radar.Overlay.Platform.Modules;

internal class MapRun(PlatformOptions config) : IJob
{
    public string Status { get; protected set; } = "Запуск карты";
    public virtual object? Report => new { kills = combat.Kills, living = combat.Living, target = combat.Target, combat = combat.Note };
    protected readonly Approach approach = new();
    protected readonly Combat combat = new();
    readonly HashSet<int> seenPages = [];
    readonly HashSet<string> seenTiers = [];
    readonly HashSet<string> scannedCleanFolders = [];
    readonly HashSet<string> scannedLaunchFolders = [];
    readonly HashSet<string> scannedExtraFolders = [];
    readonly HashSet<string> scannedExtraSubtabs = [];
    long since, next, pageWait, movedAt, hoverSince, portalRetryAt, activatedAt, atlasCloseAt, cleanClickAt;
    string? pendingMap, pendingDump, cleanPressed;
    bool stashOpened, stashClosed, deviceOpened, nodeClicked, insertTried, activated, pagePrimed, pageSettled, uniqueToggled;
    bool portalClicked, atlasSettled, atlasZoomed, atlasDrag, cleaned, cleanOpened;
    protected bool onMap, reentry, leftMap;
    int page = 1, portalClicks, atlasStable, zoomTries, zoomStill, dumpCount, dumpMissing;
    protected int attemptsUsed;
    long lockedPortalElement, lockedPortalEntity;
    readonly ReviveClick reviveClick = new();
    bool reviveBusy;
    long hideoutReturnAt;
    DateTimeOffset stamp, atlasOpenTime;
    float nodeX, nodeY, lastNodeSize, dragToX, dragToY;
    string dragName = "";
    Vector2 lastGrid;
    uint startGeneration;
    string startCode = "";

    protected PlatformOptions Config => config;
    protected virtual RunProfile Run() => config.ActiveRun();
    protected virtual string DeviceNode => config.AtlasNode;

    string LaunchStash() => string.IsNullOrWhiteSpace(Run().Stash) ? config.MapStash : Run().Stash;
    string LaunchTab() => string.IsNullOrWhiteSpace(Run().Tab) ? config.MapTab : Run().Tab;
    string LaunchFolder() => Run().Folder?.Trim() ?? "";
    string LaunchSection() => Run().Section?.Trim() ?? "";
    bool LaunchMaps() => Run().Source != "tab";
    string ExtraItemName() => Run().ExtraItem?.Trim() ?? "";
    string ExtraStashName() => Run().ExtraStash is "Stash" or "Guild Stash" ? Run().ExtraStash : LaunchStash();
    string ExtraFolderName() => Run().ExtraFolder?.Trim() ?? "";
    string ExtraTabName() => Run().ExtraTab?.Trim() ?? "";
    bool HasExtra() => ExtraItemName().Length > 0 && (ExtraTabName().Length > 0 || ExtraFolderName().Length > 0);
    bool IsExtra(string name) => HasExtra() &&
        (Named(name, ExtraItemName()) || Named(ExtraItemName(), name));
    protected virtual string CleanStashName() => config.CleanStash is "Stash" or "Guild Stash" ? config.CleanStash : config.Stash;
    protected virtual string CleanFolderName() => !string.IsNullOrWhiteSpace(config.CleanTab) ? config.CleanFolder.Trim() : config.Folder.Trim();
    protected virtual string CleanTabName() => !string.IsNullOrWhiteSpace(config.CleanTab) ? config.CleanTab.Trim() : config.Tab.Trim();
    protected virtual string[] MapRunKeep() =>
        (config.MapRunKeepItems is { Length: > 0 } keep ? keep : config.KeepItems ?? [])
            .Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()).ToArray();

    protected virtual string[] Wanted()
    {
        var names = (Run().Items ?? []).Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()).ToArray();
        if (names.Length == 0)
        {
            names = (config.MapNames ?? []).Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()).ToArray();
            if (names.Length == 0 && !string.IsNullOrWhiteSpace(config.MapName)) names = [config.MapName.Trim()];
        }
        return names;
    }

    string[] Needed(string[] wanted)
    {
        var names = HasExtra() ? wanted.Concat([ExtraItemName()]).ToArray() : wanted;
        var known = names.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var ordered = (Run().TakeOrder ?? [])
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Select(n => n.Trim())
            .Where(n => known.Any(k => string.Equals(k, n, StringComparison.OrdinalIgnoreCase)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (HasExtra() && !ordered.Any(n => string.Equals(n, ExtraItemName(), StringComparison.OrdinalIgnoreCase)))
            ordered.Insert(0, ExtraItemName());
        foreach (var name in known)
            if (!ordered.Any(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)))
                ordered.Add(name);
        return ordered.ToArray();
    }

    string[] KeepNames(string[] wanted) =>
        MapRunKeep().Concat(Needed(wanted)).Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    static bool KeepMatch(Poe1Live.PanelItem? item, string[] names) =>
        item != null && names.Any(n =>
            !string.IsNullOrWhiteSpace(n) &&
            (item.Name.Contains(n.Trim(), StringComparison.OrdinalIgnoreCase) ||
             item.Path.Contains(n.Trim(), StringComparison.OrdinalIgnoreCase)));

    static string KeepKey(Poe1Live.PanelItem item) => (item.Path ?? "") + "\n" + (item.Name ?? "");

    static Poe1Live.PanelNode? KeepCell(Poe1Live.PanelNode[] items, string key) =>
        items.Where(n => n.Item != null && KeepKey(n.Item) == key)
            .OrderBy(n => n.Row ?? 99).ThenBy(n => n.Column ?? 99).FirstOrDefault();

    static bool DumpItem(Poe1Live.PanelNode item, Poe1Live.PanelNode[] items, string[] keep)
    {
        if (Poe1Live.Protected(item, []) || item.Item == null) return false;
        if (!KeepMatch(item.Item, keep)) return true;
        var cell = KeepCell(items, KeepKey(item.Item));
        return cell == null || cell.Column != item.Column || cell.Row != item.Row;
    }

    static bool RightListTab(Poe1Live.PanelNode n, string prefix) =>
        n.Path.StartsWith(prefix, StringComparison.Ordinal) &&
        n.Path.Count(c => c == '/') == 6;

    static string[] RightTabNames(Poe1Live.PanelSnapshot panels, string stash)
    {
        var nodes = panels.Nodes.Where(n => n.Panel == stash).ToArray();
        var prefix = Poe1Live.SideListPrefix(nodes);
        return nodes.Where(n => RightListTab(n, prefix))
            .Select(n => Poe1Live.TabCaption(nodes, n))
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(name => name!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    static Poe1Live.PanelNode? RightListButton(Poe1Live.PanelSnapshot panels, string stash, string name)
    {
        var nodes = panels.Nodes.Where(n => n.Panel == stash).ToArray();
        var prefix = Poe1Live.SideListPrefix(nodes);
        return nodes.Where(n => n.Width > 0 && n.Height > 0 && n.IsVisible == true &&
                n.Path.StartsWith(prefix, StringComparison.Ordinal) &&
                string.Equals(Poe1Live.TabCaption(nodes, n), name.Trim(), StringComparison.OrdinalIgnoreCase) &&
                n.X + n.Width > 2 && n.Y + n.Height > 2 &&
                n.X < panels.Width - 2 && n.Y < panels.Height - 2)
            .OrderBy(n => n.Path.Count(c => c == '/'))
            .ThenBy(n => n.Width * n.Height)
            .FirstOrDefault();
    }

    static Poe1Live.PanelNode[] VisibleSubtabs(Poe1Live.PanelSnapshot panels, string stash) =>
        panels.Nodes.Where(n => n.Panel == stash && n.Kind == "subtab" && n.IsVisible == true &&
                n.Width > 0 && n.Height > 0 &&
                n.X + n.Width > 2 && n.Y + n.Height > 2 &&
                n.X < panels.Width - 2 && n.Y < panels.Height - 2)
            .OrderBy(n => n.X).ThenBy(n => n.Y).ToArray();

    static Poe1Live.PanelNode? FolderTabButton(Poe1Live.PanelSnapshot panels, string stash, string name)
    {
        var nodes = panels.Nodes.Where(n => n.Panel == stash).ToArray();
        return nodes.Where(n => n.Kind == "subtab" && n.Width > 0 && n.Height > 0 &&
                string.Equals(Poe1Live.TabCaption(nodes, n), name.Trim(), StringComparison.OrdinalIgnoreCase) &&
                n.IsVisible == true &&
                n.X + n.Width > 2 && n.Y + n.Height > 2 &&
                n.X < panels.Width - 2 && n.Y < panels.Height - 2)
            .OrderBy(n => n.Path.Count(c => c == '/'))
            .ThenBy(n => n.Width * n.Height)
            .FirstOrDefault();
    }

    static bool FolderOpen(Poe1Live.StorageTarget target) =>
        target.Reason == "Укажите папку" || target.Reason == "Нет подвкладок";

    Poe1Live.StorageTarget OpenStashTab(Context c, string stash, string folder, string tab, HashSet<string> scanned)
    {
        folder = folder.Trim();
        tab = tab.Trim();

        if (folder.Length > 0)
        {
            var stored = Poe1Live.Storage(c.Panels, stash, folder, tab);
            if (stored.Ready || stored.Button != null) return stored;
            var folderState = Poe1Live.Storage(c.Panels, stash, "", folder);
            if (!folderState.Ready && !FolderOpen(folderState))
            {
                if (folderState.Button != null) return folderState;
                if (RightListButton(c.Panels, stash, folder) is { } folderButton)
                    return new(false, folderButton, "Правый список · открываю папку " + folder);
                return folderState.Reason.Length > 0 ? folderState : stored;
            }
            if (FolderTabButton(c.Panels, stash, tab) is { } nestedButton)
                return new(false, nestedButton, "Вкладки папки · выбор " + tab);
            return stored.Reason.Length > 0 ? stored : new(false, null, "Вкладка не найдена · " + tab);
        }

        var direct = Poe1Live.Storage(c.Panels, stash, "", tab);
        if (direct.Ready || direct.Button != null) return direct;
        if (direct.Reason.Contains("ожидание одной активной страницы", StringComparison.Ordinal))
            return direct;
        if (direct.Reason == "Укажите папку")
            return direct;
        if (RightListButton(c.Panels, stash, tab) is { } named)
            return new(false, named, "Правый список · выбор " + tab);

        foreach (var name in RightTabNames(c.Panels, stash))
        {
            if (scanned.Contains(name) || string.Equals(name, tab, StringComparison.OrdinalIgnoreCase)) continue;
            var open = Poe1Live.Storage(c.Panels, stash, "", name);
            if (!open.Ready && !FolderOpen(open))
            {
                if (open.Button != null) return open;
                if (RightListButton(c.Panels, stash, name) is { } folderClick)
                    return new(false, folderClick, "Правый список · ищу " + tab + " · папка " + name);
                scanned.Add(name);
                continue;
            }
            if (open.Ready)
            {
                scanned.Add(name);
                continue;
            }
            if (FolderTabButton(c.Panels, stash, tab) is { } inner)
                return new(false, inner, "Вкладки папки · выбор " + tab);
            var nested = Poe1Live.Storage(c.Panels, stash, name, tab);
            if (nested.Ready || nested.Button != null) return nested;
            scanned.Add(name);
        }
        var seen = string.Join(", ", RightTabNames(c.Panels, stash).Take(8));
        return new(false, null, (direct.Reason.Length > 0 ? direct.Reason : "Вкладка не найдена · " + tab) +
            (seen.Length > 0 ? " · справа: " + seen : ""));
    }

    protected static bool Named(string? text, string name) =>
        !string.IsNullOrWhiteSpace(text) && text.Contains(name, StringComparison.OrdinalIgnoreCase);

    static bool Inside(Poe1Live.PanelNode n, Poe1Live.PanelSnapshot s) =>
        n.Width > 0 && n.Height > 0 && n.X >= 0 && n.Y >= 0 && n.X + n.Width <= s.Width && n.Y + n.Height <= s.Height;

    protected static bool IsHideout(Poe1Live.Frame game) =>
        game.Code.Contains("Hideout", StringComparison.OrdinalIgnoreCase) ||
        Named(game.Name, "Hideout") || Named(game.Name, "Undercity") || Named(game.Name, "Убежище");

    protected virtual int MaxAttempts()
    {
        int value = Math.Max(config.Attempts, config.PortalWait);
        return Math.Clamp(value <= 0 ? 1 : value, 1, 6);
    }

    protected virtual bool TrackPortalLabels() => config.TrackPortals;
    protected virtual int NeedPortals() => !TrackPortalLabels() ? 1 : MaxAttempts();

    protected Poe1Live.ScreenLabel[] AllLabels(Context c) => c.Labels.Concat(c.OffscreenLabels).ToArray();

    protected virtual bool PortalCaption(Poe1Live.ScreenLabel label) =>
        !label.Loot && !Named(label.Text, "Map Device") && !Named(label.Text, "Устройство") &&
        (Named(label.Text, DeviceNode) ||
         Named(DeviceNode, "Simulacrum") && Named(label.Text, "Lunacy's Watch"));

    protected Poe1Live.ScreenLabel[] MapPortals(Context c) =>
        AllLabels(c).Where(PortalCaption)
        .GroupBy(l => l.Element != 0 ? l.Element : l.Entity != 0 ? l.Entity : (long)(l.Text?.GetHashCode() ?? 0))
        .Select(g => g.OrderBy(l => Named(l.Text, DeviceNode) ? 0 : 1)
            .ThenBy(l => l.Width * l.Height).First()).ToArray();

    protected virtual void RememberPortal(string? name) { }

    protected virtual CombatProfile MapCombat() => Config.MapRunCombat ?? new();

    protected virtual bool HandleMap(Context c)
    {
        if (combat.TryFight(c, approach, MapCombat()))
        {
            Status = combat.Note + " · " + (c.Game.Name.Length > 0 ? c.Game.Name : DeviceNode);
            return false;
        }
        combat.KeepAuras(c, MapCombat());
        Status = "На карте · " + (c.Game.Name.Length > 0 ? c.Game.Name : DeviceNode) +
            " · попытка " + attemptsUsed + "/" + MaxAttempts();
        return false;
    }

    protected virtual void ResetRunState() { }
    protected virtual bool BeforeLaunch(Context c) => true;
    protected virtual string HideoutReturnNote() => "";
    protected virtual string AttemptsEndedReason() => "Попытки закончились · запускаю карту заново";

    static Poe1Live.PanelNode[] BagItems(Poe1Live.PanelNode[] visible) =>
        visible.Where(n => n.Panel == "Inventory" && n.Slot == "Рюкзак" && n.Item != null).ToArray();

    static bool WantedReady(Poe1Live.PanelNode n, string[] wanted) =>
        n.Item != null && (!Poe1Live.IsMapItem(n.Item) || Poe1Live.ReadyMap(n.Item)) &&
        wanted.Any(w => Named(n.Item?.Name, w) || Named(n.Item?.Path, w));

    static bool HasAllWanted(Poe1Live.PanelNode[] visible, string[] wanted) =>
        wanted.All(name => BagItems(visible).Any(n => WantedReady(n, [name])));

    string[] MissingWanted(Poe1Live.PanelNode[] visible, string[] wanted) =>
        wanted.Where(name => !BagItems(visible).Any(n => WantedReady(n, [name]))).ToArray();

    protected void Pause(Context c) => next = c.Now + Random.Shared.Next(300, 901);

    bool ClickNode(Context c, Poe1Live.PanelNode node, bool ctrl = false)
    {
        if (!Inside(node, c.Panels) || node.IsVisible != true) return false;
        c.Input.Click(node.X + node.Width / 2, node.Y + node.Height / 2, ctrl);
        Pause(c);
        return true;
    }

    bool ClickCenter(Context c, Poe1Live.PanelNode node, bool ctrl = false)
    {
        if (node.IsVisible == false || node.Width <= 0 || node.Height <= 0) return false;
        float x = node.X + node.Width / 2, y = node.Y + node.Height / 2;
        if (x < 2 || y < 2 || x >= c.Panels.Width - 2 || y >= c.Panels.Height - 2) return false;
        c.Input.Click(x, y, ctrl);
        Pause(c);
        return true;
    }

    public bool Step(Context c)
    {
        if (since == 0) since = c.Now;
        if (c.Now < next) return false;
        if (startCode.Length == 0)
        {
            startCode = c.Game.Code;
            startGeneration = c.Game.Generation;
        }
        if (reviveClick.Try(c, text => Status = text))
        {
            reviveBusy = true;
            return false;
        }
        if (reviveBusy)
        {
            reviveBusy = false;
            OnRevivedOnMap();
        }
        ApplyLaunchSkips();
        if (!BeforeLaunch(c)) return false;
        if (TestMode && !DoClean && !DoItems && !DoDevice && !DoPortals && !DoMap)
        {
            Status = "Тест · не выбран ни один шаг";
            return false;
        }
        if (!IsHideout(c.Game))
        {
            if (!activated && !onMap && !(TestMode && DoMap))
            {
                Status = "Запуск карты выполняется в убежище";
                return false;
            }
            if (!onMap)
            {
                onMap = true;
                reentry = false;
                attemptsUsed++;
                portalClicked = false;
                hideoutReturnAt = 0;
                lockedPortalElement = lockedPortalEntity = 0;
                c.Input.Key(81, false);
            }
            return RunOnMap(c);
        }
        if (onMap)
        {
            onMap = false;
            portalClicked = false;
            hoverSince = 0;
            hideoutReturnAt = c.Now;
            since = c.Now;
            if (leftMap)
            {
                leftMap = false;
                RestartMap("Карта завершена · запускаю снова");
                return false;
            }
            reentry = true;
            lockedPortalElement = lockedPortalEntity = 0;
            hoverSince = 0;
            Status = "Вернулись в убежище · проверяю попытки и порталы";
            return false;
        }
        if (reentry)
            return ContinueAfterDeath(c);
        var wanted = Wanted();
        if (DoItems && wanted.Length == 0) { Status = "Укажите хотя бы один предмет для запуска"; return false; }
        if (DoDevice && string.IsNullOrWhiteSpace(DeviceNode)) { Status = "Укажите узел Map Device"; return false; }
        if (DoClean && string.IsNullOrWhiteSpace(CleanTabName())) { Status = "Укажите вкладку для очистки инвентаря"; return false; }
        if (DoItems && string.IsNullOrWhiteSpace(LaunchTab())) { Status = "Укажите вкладку, откуда брать предметы запуска"; return false; }
        if (DoItems && ExtraItemName().Length > 0 && ExtraTabName().Length == 0 && ExtraFolderName().Length == 0)
        { Status = "Укажите вкладку или папку дополнительного предмета"; return false; }
        if (!DoClean && !DoItems && !DoDevice && !DoPortals)
        {
            Status = "Тест · выбранные шаги запуска выключены";
            return false;
        }

        var visible = c.Panels.Nodes.Where(n => n.IsVisible == true).ToArray();
        bool atlas = visible.Any(n => n.Kind == "panel" && n.Panel == "Atlas");
        bool inventory = visible.Any(n => n.Panel == "Inventory" && n.Kind == "slot" && n.Slot == "Рюкзак");
        var needed = Needed(wanted);

        if (!DoClean)
            cleaned = true;
        if (!DoItems)
            stashClosed = true;
        if (!cleaned)
            return CleanInventory(c, visible, wanted);

        var missing = MissingWanted(visible, needed);
        string? nextItem = needed.FirstOrDefault(name => missing.Contains(name, StringComparer.OrdinalIgnoreCase));
        bool extraTurn = nextItem != null && IsExtra(nextItem);
        string takeStash = extraTurn ? ExtraStashName() : LaunchStash();
        bool stash = visible.Any(n => n.Panel == takeStash);
        bool launchStashOpen = visible.Any(n => n.Panel == LaunchStash());
        if (!stashClosed)
        {
            if (KeepExistingMap(c, visible, launchStashOpen || stash, needed)) return false;
            if (extraTurn) return TakeExtra(c, visible, stash);
            return TakeMap(c, visible, visible.Any(n => n.Panel == LaunchStash()), wanted);
        }
        if ((DoClean || DoItems) && (launchStashOpen || visible.Any(n => n.Panel == ExtraStashName() || n.Panel == CleanStashName())))
        {
            Status = "Ожидание закрытия сундука";
            if (c.Now - since > 1200)
            {
                c.Input.Tap(27);
                Pause(c);
                since = c.Now;
            }
            return false;
        }
        if (!deviceOpened)
            return OpenDevice(c, atlas);
        if (!activated)
            return UseDevice(c, visible, atlas, inventory, wanted);
        if (!DoPortals)
        {
            Status = "Тест · вход в портал выключен";
            return false;
        }
        return EnterPortal(c);
    }

    bool CleanInventory(Context c, Poe1Live.PanelNode[] visible, string[] wanted)
    {
        string cleanStash = CleanStashName();
        bool stash = visible.Any(n => n.Panel == cleanStash);
        if (visible.Any(n => n.Kind == "panel" && n.Panel != cleanStash && n.Panel is not ("Inventory" or "Skills")))
        {
            Status = "Закройте другие окна";
            if (c.Now - since > 1200) { c.Input.Tap(27); Pause(c); since = c.Now; }
            return false;
        }
        if (!stash)
        {
            if (cleanOpened)
            {
                cleanOpened = false;
                pendingDump = null;
                Status = "Сундук закрылся · открываю снова для очистки";
                Pause(c);
            }
            return ApproachLabel(c, cleanStash, cleanStash == "Stash" ? "/Stash" : "/GuildStash");
        }
        c.Input.Key(81, false);
        if (!cleanOpened) { cleanOpened = true; since = c.Now; }
        if (stamp == c.Panels.Time) return false;
        stamp = c.Panels.Time;

        var target = OpenStashTab(c, cleanStash, CleanFolderName(), CleanTabName(), scannedCleanFolders);
        if (!target.Ready)
        {
            Status = "Очистка · " + target.Reason;
            if (target.Button is { } button && (button.Path != cleanPressed || c.Now - cleanClickAt > 900))
            {
                if (!ClickCenter(c, button)) { Status = "Кнопка вкладки очистки вне окна"; Pause(c); return false; }
                cleanPressed = button.Path;
                cleanClickAt = c.Now;
                since = c.Now;
            }
            return false;
        }
        if (!visible.Any(n => n.Panel == "Inventory" && n.Kind == "slot" && n.Slot == "Рюкзак"))
        { Status = "Не найден рюкзак"; return false; }
        if (!c.Panels.BackpackRead) { Status = "Ожидание полного снимка рюкзака"; return false; }

        var items = BagItems(visible);
        static string Id(Poe1Live.PanelNode item) => $"{item.Column}/{item.Row}/{item.Item?.Path}";
        if (pendingDump != null)
        {
            if (items.Any(n => Id(n) == pendingDump))
            {
                Status = "Очистка · ожидание переноса";
                return false;
            }
            if (++dumpMissing < 2) return false;
            dumpMissing = 0;
            dumpCount++;
            pendingDump = null;
            since = c.Now;
        }

        var keep = KeepNames(wanted);
        var dump = items.FirstOrDefault(n => DumpItem(n, items, keep));
        if (dump != null)
        {
            Status = "Очистка · выкладываю · " + dump.Item!.Name;
            if (!ClickNode(c, dump, true)) { Status = "Предмет вне окна · повтор очистки"; Pause(c); return false; }
            pendingDump = Id(dump);
            since = c.Now;
            return false;
        }
        if (items.Any(n => Poe1Live.Protected(n, [])))
        {
            Status = "Очистка · неполный снимок рюкзака";
            return false;
        }

        cleaned = true;
        pendingDump = null;
        stashOpened = false;
        pendingMap = null;
        seenTiers.Clear();
        ResetPages();
        Status = "Рюкзак очищен · убрано " + dumpCount;
        string firstStash = HasExtra() && Needed(wanted).FirstOrDefault() is { } first && IsExtra(first)
            ? ExtraStashName() : LaunchStash();
        if (firstStash != CleanStashName())
        {
            c.Input.Tap(27);
            Pause(c);
            since = c.Now;
        }
        return false;
    }

    bool KeepExistingMap(Context c, Poe1Live.PanelNode[] visible, bool stash, string[] wanted)
    {
        if (!c.Panels.BackpackRead) return false;
        if (!HasAllWanted(visible, wanted)) return false;
        pendingMap = null;
        if (stash)
        {
            Status = "Нужные предметы уже в рюкзаке · закрываю сундук";
            c.Input.Tap(27);
            Pause(c);
            stashClosed = true;
            since = c.Now;
            return true;
        }
        stashClosed = true;
        Status = "Нужные предметы уже в рюкзаке · иду к Map Device";
        return true;
    }

    bool TakeMap(Context c, Poe1Live.PanelNode[] visible, bool stash, string[] wanted)
    {
        if (visible.Any(n => n.Kind == "panel" && n.Panel != LaunchStash() && n.Panel is not ("Inventory" or "Skills")))
        {
            Status = "Закройте другие окна";
            return false;
        }
        if (!stash)
        {
            if (stashOpened)
            {
                stashOpened = false;
                pendingMap = null;
                seenTiers.Clear();
                ResetPages();
                Status = "Сундук закрылся · открываю снова";
                Pause(c);
            }
            return ApproachLabel(c, LaunchStash(), LaunchStash() == "Stash" ? "/Stash" : "/GuildStash");
        }
        c.Input.Key(81, false);
        if (!stashOpened) { stashOpened = true; since = c.Now; pageWait = c.Now; }
        if (stamp == c.Panels.Time) return false;
        stamp = c.Panels.Time;

        if (!inventoryReady(c, visible)) { Status = "Не найден рюкзак"; return false; }
        if (KeepExistingMap(c, visible, true, Needed(wanted))) return false;

        if (pendingMap != null)
        {
            if (HasAllWanted(visible, Needed(wanted)) || BagItems(visible).Any(n => WantedReady(n, [pendingMap])))
            {
                pendingMap = null;
                if (HasAllWanted(visible, Needed(wanted)))
                {
                    Status = "Нужные предметы в рюкзаке · закрываю сундук";
                    c.Input.Tap(27);
                    Pause(c);
                    stashClosed = true;
                    since = c.Now;
                    return false;
                }
                Status = "Взял · ищу остальные предметы запуска";
                Pause(c);
                return false;
            }
            if (c.Now - since > 1800)
            {
                pendingMap = null;
                Status = "Предмет не взялся · повтор";
                Pause(c);
                return false;
            }
            Status = "Ожидание предмета в рюкзаке · " + pendingMap;
            return false;
        }

        if (!LaunchMaps())
            return TakeFromTab(c, visible, wanted);

        var view = Poe1Live.MapStash(c.Panels, LaunchStash(), LaunchTab(), "");
        Status = view.Reason;
        if (view.Click is { } button)
        {
            if (!ClickNode(c, button)) { Status = "Кнопка вкладки вне окна · " + view.Reason; Pause(c); return false; }
            since = c.Now;
            pageWait = c.Now;
            pageSettled = false;
            return false;
        }
        if (view.PageRoot == null)
        {
            if (c.Now - since > 1500) { Status = "Вкладка карт не открылась · повтор"; Pause(c); since = c.Now; }
            return false;
        }
        string sectionName = LaunchSection();
        if (!string.IsNullOrWhiteSpace(sectionName) && seenTiers.Count == 0)
        {
            var section = Poe1Live.FindSection(view.Tiers, view.Uniques, sectionName);
            if (section == null)
            {
                if (!uniqueToggled && view.Uniques.Length > 12 &&
                    Poe1Live.MapUniqueToggle(c.Panels, LaunchStash()) is { } toggle)
                {
                    if (!ClickNode(c, toggle)) { Status = "Кнопка уникальных карт вне окна"; Pause(c); return false; }
                    uniqueToggled = true;
                    since = c.Now;
                    Status = "Сворачиваю уникальные карты";
                    return false;
                }
                Status = "Ожидание тира · " + sectionName;
                if (c.Now - since > 2000) { uniqueToggled = false; Pause(c); since = c.Now; }
                return false;
            }
            if (!ClickNode(c, section)) { Status = "Тир вне окна · " + sectionName; Pause(c); return false; }
            seenTiers.Add(section.Path);
            ResetPages();
            since = c.Now;
            pageWait = c.Now;
            Status = "Тир · " + sectionName;
            return false;
        }
        if (view.Tiers.Length > 0 && seenTiers.Count == 0)
            seenTiers.Add(view.Tiers.OrderBy(n => n.Y).ThenBy(n => n.X).First().Path);

        if (!pagePrimed)
        {
            var first = Poe1Live.MapPageButton(c.Panels, LaunchStash(), 1);
            pagePrimed = true;
            pageSettled = false;
            pageWait = c.Now;
            if (first != null)
            {
                if (!ClickNode(c, first)) { Status = "Страница 1 вне окна"; pagePrimed = false; Pause(c); return false; }
                page = 1;
                seenPages.Clear();
                Status = "Страница карт · 1";
                since = c.Now;
                return false;
            }
        }

        if (!pageSettled)
        {
            if (view.Maps.Length == 0 && c.Now - pageWait < 2200)
            {
                Status = "Ожидание карт · страница " + page;
                return false;
            }
            pageSettled = true;
        }

        var missing = MissingWanted(visible, wanted);
        var match = view.Maps.FirstOrDefault(n => WantedReady(n, missing));
        if (match != null)
        {
            pendingMap = missing.FirstOrDefault(name => WantedReady(match, [name])) ?? match.Item?.Name ?? match.Item?.Path;
            Status = "Беру предмет · " + pendingMap;
            if (!ClickNode(c, match, true)) { pendingMap = null; Status = "Предмет вне окна · повтор"; Pause(c); return false; }
            since = c.Now;
            return false;
        }

        seenPages.Add(page);
        for (int nextPage = 1; nextPage <= 6; nextPage++)
        {
            if (seenPages.Contains(nextPage)) continue;
            var buttonPage = Poe1Live.MapPageButton(c.Panels, LaunchStash(), nextPage);
            if (buttonPage == null) continue;
            if (!ClickNode(c, buttonPage)) { Status = "Страница вне окна · " + nextPage; Pause(c); return false; }
            page = nextPage;
            pageSettled = false;
            pageWait = c.Now;
            Status = "Страница карт · " + nextPage;
            since = c.Now;
            return false;
        }
        if (string.IsNullOrWhiteSpace(LaunchSection()))
        {
            var nextSection = NextSection(c, view);
            if (nextSection != null)
            {
                if (!ClickNode(c, nextSection)) { Status = "Ячейка тира вне окна"; Pause(c); return false; }
                seenTiers.Add(nextSection.Path);
                ResetPages();
                pageWait = c.Now;
                Status = "Следующий тир · " + (nextSection.Text ?? nextSection.Path);
                since = c.Now;
                return false;
            }
        }
        Status = "Нужный предмет не найден · повторный обход";
        seenTiers.Clear();
        ResetPages();
        uniqueToggled = false;
        Pause(c);
        since = c.Now;
        return false;

        static bool inventoryReady(Context c, Poe1Live.PanelNode[] visible) =>
            visible.Any(n => n.Panel == "Inventory" && n.Kind == "slot" && n.Slot == "Рюкзак") && c.Panels.BackpackRead;
    }

    bool TakeFromTab(Context c, Poe1Live.PanelNode[] visible, string[] wanted)
    {
        var target = OpenStashTab(c, LaunchStash(), LaunchFolder(), LaunchTab(), scannedLaunchFolders);
        if (!target.Ready)
        {
            Status = target.Reason;
            if (target.Button is { } button)
            {
                if (!ClickCenter(c, button)) { Status = "Кнопка вкладки вне окна · " + target.Reason; Pause(c); return false; }
                since = c.Now;
            }
            return false;
        }
        var missing = MissingWanted(visible, wanted);
        var match = visible.FirstOrDefault(n => n.Panel == LaunchStash() && n.Item != null && WantedReady(n, missing));
        if (match == null)
        {
            Status = "На вкладке нет нужного предмета · " + string.Join(", ", missing);
            if (c.Now - since > 2000) { Pause(c); since = c.Now; }
            return false;
        }
        pendingMap = missing.FirstOrDefault(name => WantedReady(match, [name])) ?? match.Item?.Name ?? match.Item?.Path;
        Status = "Беру предмет · " + pendingMap;
        if (!ClickNode(c, match, true)) { pendingMap = null; Status = "Предмет вне окна · повтор"; Pause(c); return false; }
        since = c.Now;
        return false;
    }

    bool TakeExtra(Context c, Poe1Live.PanelNode[] visible, bool stash)
    {
        string extraStash = ExtraStashName();
        if (visible.Any(n => n.Kind == "panel" && n.Panel != extraStash && n.Panel is not ("Inventory" or "Skills")))
        {
            Status = "Закройте другие окна";
            if (c.Now - since > 1200) { c.Input.Tap(27); Pause(c); since = c.Now; }
            return false;
        }
        if (!stash)
        {
            if (stashOpened)
            {
                stashOpened = false;
                pendingMap = null;
                Status = "Сундук закрылся · открываю снова для дополнительного предмета";
                Pause(c);
            }
            return ApproachLabel(c, extraStash, extraStash == "Stash" ? "/Stash" : "/GuildStash");
        }
        c.Input.Key(81, false);
        if (!stashOpened) { stashOpened = true; since = c.Now; }
        if (stamp == c.Panels.Time) return false;
        stamp = c.Panels.Time;
        if (!visible.Any(n => n.Panel == "Inventory" && n.Kind == "slot" && n.Slot == "Рюкзак") || !c.Panels.BackpackRead)
        {
            Status = "Не найден рюкзак";
            return false;
        }
        if (pendingMap != null)
        {
            if (BagItems(visible).Any(n => WantedReady(n, [ExtraItemName()])))
            {
                pendingMap = null;
                Status = "Взял дополнительный предмет · " + ExtraItemName();
                Pause(c);
                since = c.Now;
                return false;
            }
            if (c.Now - since > 1800)
            {
                pendingMap = null;
                Status = "Дополнительный предмет не взялся · повтор";
                Pause(c);
                return false;
            }
            Status = "Ожидание предмета в рюкзаке · " + ExtraItemName();
            return false;
        }
        string extraFolder = ExtraFolderName();
        string extraTab = ExtraTabName();
        if (extraFolder.Length == 0)
        {
            var named = Poe1Live.Storage(c.Panels, extraStash, "", extraTab);
            if (named.Reason == "Укажите папку")
                extraFolder = extraTab;
            else if (!named.Ready)
            {
                var opened = OpenStashTab(c, extraStash, "", extraTab, scannedExtraFolders);
                if (!opened.Ready)
                {
                    Status = opened.Reason;
                    if (opened.Button is { } openButton)
                    {
                        if (!ClickCenter(c, openButton)) { Status = "Кнопка вкладки вне окна · " + opened.Reason; Pause(c); return false; }
                        since = c.Now;
                    }
                    return false;
                }
            }
        }
        if (extraFolder.Length > 0)
        {
            var folderState = Poe1Live.Storage(c.Panels, extraStash, "", extraFolder);
            if (!folderState.Ready && folderState.Reason != "Укажите папку")
            {
                Status = folderState.Reason;
                if (folderState.Button is { } folderButton)
                {
                    if (!ClickCenter(c, folderButton)) { Status = "Кнопка папки вне окна · " + folderState.Reason; Pause(c); return false; }
                    since = c.Now;
                }
                else if (RightListButton(c.Panels, extraStash, extraFolder) is { } namedFolder)
                {
                    if (!ClickCenter(c, namedFolder)) { Status = "Папка вне окна · " + extraFolder; Pause(c); return false; }
                    since = c.Now;
                }
                return false;
            }
            if (extraTab.Length > 0 && !string.Equals(extraTab, extraFolder, StringComparison.OrdinalIgnoreCase))
            {
                var nested = OpenStashTab(c, extraStash, extraFolder, extraTab, scannedExtraFolders);
                if (!nested.Ready)
                {
                    Status = nested.Reason;
                    if (nested.Button is { } nestedButton)
                    {
                        if (!ClickCenter(c, nestedButton)) { Status = "Кнопка вкладки вне окна · " + nested.Reason; Pause(c); return false; }
                        since = c.Now;
                    }
                    return false;
                }
            }
        }
        var match = visible.FirstOrDefault(n => n.Panel == extraStash && n.Item != null && WantedReady(n, [ExtraItemName()]));
        if (match == null)
        {
            var nextSub = VisibleSubtabs(c.Panels, extraStash)
                .FirstOrDefault(n => !scannedExtraSubtabs.Contains(n.Path) && n.IsActive != true);
            if (nextSub == null)
                nextSub = VisibleSubtabs(c.Panels, extraStash).FirstOrDefault(n => !scannedExtraSubtabs.Contains(n.Path));
            if (nextSub != null)
            {
                scannedExtraSubtabs.Add(nextSub.Path);
                Status = "Ищу " + ExtraItemName() + " · вкладка папки " + (nextSub.Text ?? nextSub.Path);
                if (!ClickCenter(c, nextSub)) { Status = "Вкладка папки вне окна"; Pause(c); return false; }
                since = c.Now;
                return false;
            }
            Status = "На вкладке нет дополнительного предмета · " + ExtraItemName();
            if (c.Now - since > 2000) { Pause(c); since = c.Now; }
            return false;
        }
        pendingMap = ExtraItemName();
        Status = "Беру дополнительный предмет · " + ExtraItemName();
        if (!ClickNode(c, match, true)) { pendingMap = null; Status = "Предмет вне окна · повтор"; Pause(c); return false; }
        since = c.Now;
        return false;
    }

    void ResetPages()
    {
        seenPages.Clear();
        scannedExtraFolders.Clear();
        scannedExtraSubtabs.Clear();
        page = 1;
        pagePrimed = false;
        pageSettled = false;
    }

    Poe1Live.PanelNode? NextSection(Context c, Poe1Live.MapStashView view)
    {
        foreach (var cell in view.Tiers.Concat(view.Uniques).OrderBy(n => n.Y).ThenBy(n => n.X))
        {
            if (seenTiers.Contains(cell.Path)) continue;
            if (Poe1Live.MapSectionCount(c.Panels, cell) == 0) { seenTiers.Add(cell.Path); continue; }
            return cell;
        }
        return null;
    }

    bool OpenDevice(Context c, bool atlas)
    {
        if (atlas)
        {
            deviceOpened = true;
            ResetAtlas();
            atlasOpenTime = c.Panels.Time;
            since = c.Now;
            AtlasCatalog.Remember(c.Panels);
            Status = "Map Device открыт · обновляю координаты узлов";
            return false;
        }
        return ApproachLabel(c, "Map Device", "MappingDevice");
    }

    bool UseDevice(Context c, Poe1Live.PanelNode[] visible, bool atlas, bool inventory, string[] wanted)
    {
        c.Input.Key(81, false);
        if (!atlas)
        {
            ReleaseAtlas(c);
            deviceOpened = false;
            nodeClicked = false;
            insertTried = false;
            ResetAtlas();
            Status = "Map Device закрылся · открываю снова";
            Pause(c);
            return false;
        }
        AtlasCatalog.Remember(c.Panels);
        if (atlasDrag)
        {
            PanAtlas(c, null);
            return false;
        }
        if (stamp == c.Panels.Time) return false;
        stamp = c.Panels.Time;

        var device = Poe1Live.MapDevice(c.Panels, DeviceNode);
        bool insertWindow = device.Window != null && device.Activate != null;
        bool namedWindow = insertWindow && Named(device.NodeName, DeviceNode);
        if (!namedWindow)
        {
            if (nodeClicked && !insertWindow && c.Now - since < 1600)
            {
                Status = "Ожидание окна Map Device";
                return false;
            }
            if (insertWindow && string.IsNullOrWhiteSpace(device.NodeName) && c.Now - since < 1200)
            {
                Status = "Ожидание имени узла";
                return false;
            }
            if (insertWindow && !string.IsNullOrWhiteSpace(device.NodeName))
                Status = "В окне другой узел · " + device.NodeName;
            nodeClicked = false;
            insertTried = false;
            if (!SeekNode(c)) return false;
            return false;
        }

        bool bagReady = inventory && c.Panels.BackpackRead &&
            BagItems(visible).Any(n => WantedReady(n, wanted));
        if (!DoItems && !bagReady && device.Activate != null && ReadyToActivate(device, false))
        {
            Status = "Activate · " + (device.NodeName ?? DeviceNode);
            if (!ClickCenter(c, device.Activate))
            {
                Status = "Activate вне окна · повтор";
                Pause(c);
                return false;
            }
            activated = true;
            activatedAt = c.Now;
            since = c.Now;
            return false;
        }
        if (!bagReady && device.Activate != null && ReadyToActivate(device, false))
        {
            Status = "Activate · " + (device.NodeName ?? DeviceNode);
            if (!ClickCenter(c, device.Activate))
            {
                Status = "Activate вне окна · повтор";
                Pause(c);
                return false;
            }
            activated = true;
            activatedAt = c.Now;
            since = c.Now;
            return false;
        }

        if (!namedWindow)
        {
            Status = "Ожидание окна Map Device";
            return false;
        }
        if (!inventory) { Status = "Ожидание рюкзака у Map Device"; return false; }
        if (!c.Panels.BackpackRead) { Status = "Ожидание полного снимка рюкзака"; return false; }
        var bag = BagItems(visible);
        var map = bag.FirstOrDefault(n => WantedReady(n, wanted));
        if (!DoItems && map == null)
        {
            if (device.Activate != null && (ReadyToActivate(device, false) || device.MapPlaced || insertTried))
            {
                Status = "Activate · " + (device.NodeName ?? DeviceNode);
                if (!ClickCenter(c, device.Activate)) { Pause(c); return false; }
                activated = true;
                activatedAt = c.Now;
                since = c.Now;
                return false;
            }
            Status = "Тест · Map Device · жду Activate";
            return false;
        }
        if (map != null)
        {
            Status = "Кладём в устройство · " + map.Item!.Name;
            if (!ClickNode(c, map, true)) { Pause(c); return false; }
            insertTried = true;
            since = c.Now;
            return false;
        }

        if (insertTried && device.Activate != null && device.Overlay?.IsVisible != true)
        {
            Status = "Ожидание красной Activate";
            if (c.Now - since > 700)
            {
                Status = "Activate · " + (device.NodeName ?? DeviceNode);
                if (!ClickCenter(c, device.Activate)) { Pause(c); return false; }
                activated = true;
                activatedAt = c.Now;
                since = c.Now;
            }
            return false;
        }

        Status = insertTried
            ? "Предмет не в слоте · жду возврата"
            : device.Activate == null ? "Окно Map Device · нет кнопки Activate" : "Ожидание предмета для Map Device";
        if (c.Now - since > 2500)
        {
            insertTried = false;
            Pause(c);
            since = c.Now;
        }
        return false;
    }

    void ResetAtlas()
    {
        atlasSettled = false;
        atlasZoomed = false;
        atlasDrag = false;
        atlasStable = 0;
        zoomTries = 0;
        zoomStill = 0;
        lastNodeSize = 0;
    }

    void ReleaseAtlas(Context c)
    {
        if (!atlasDrag) return;
        try { c.Input.Button(0, false); } catch (InvalidOperationException) { }
        atlasDrag = false;
    }

    static float CenterX(Poe1Live.PanelNode n) => n.X + n.Width / 2;
    static float CenterY(Poe1Live.PanelNode n) => n.Y + n.Height / 2;

    Poe1Live.PanelNode? FindAtlasNode(Context c) =>
        c.Panels.Nodes.Where(n => n.Panel == "Atlas" && n.Width >= 8 && n.Height >= 8 &&
                n.IsVisible != false && (Named(n.Text, DeviceNode) || Named(n.MapId, DeviceNode) ||
                    Named(Poe1Live.AtlasDisplayName(n), DeviceNode) ||
                    Named(Poe1Live.AtlasKnownName(n.MapId), DeviceNode)))
            .OrderBy(n => n.Kind == "map" ? 0 : 1)
            .ThenBy(n =>
            {
                float dx = CenterX(n) - c.Panels.Width / 2f, dy = CenterY(n) - c.Panels.Height / 2f;
                return dx * dx + dy * dy;
            }).FirstOrDefault();

    protected virtual int ClickWidth() => Math.Clamp(config.AtlasClickWidth <= 0
        ? (config.AtlasClickRadius > 0 ? config.AtlasClickRadius * 2 : 1500)
        : config.AtlasClickWidth, 200, 1900);

    protected virtual int ClickHeight() => Math.Clamp(config.AtlasClickHeight <= 0
        ? (config.AtlasClickRadius > 0 ? Math.Min(config.AtlasClickRadius * 2, 780) : 780)
        : config.AtlasClickHeight, 200, 1000);

    protected virtual bool TestMode => false;
    protected virtual bool DoClean => true;
    protected virtual bool DoItems => true;
    protected virtual bool DoDevice => true;
    protected virtual bool DoPortals => true;
    protected virtual bool DoMap => true;

    void ApplyLaunchSkips()
    {
        if (!DoClean) cleaned = true;
        if (!DoItems) stashClosed = true;
        if (!DoDevice)
        {
            deviceOpened = true;
            activated = true;
        }
    }

    bool RunOnMap(Context c)
    {
        if (!DoMap)
        {
            Status = "Тест · поведение на карте выключено";
            return false;
        }
        return HandleMap(c);
    }

    bool ReadyClick(Poe1Live.PanelNode node, Poe1Live.PanelSnapshot panels)
    {
        if (!Inside(node, panels) || node.IsVisible != true) return false;
        float cx = CenterX(node), cy = CenterY(node);
        float halfW = ClickWidth() / 2f, halfH = ClickHeight() / 2f;
        return Math.Abs(cx - panels.Width / 2f) <= halfW &&
            Math.Abs(cy - panels.Height / 2f) <= halfH;
    }

    float AtlasNodeSize(Context c)
    {
        var sizes = c.Panels.Nodes.Where(n => n.Panel == "Atlas" && n.Kind == "map" && n.Width >= 8)
            .Select(n => n.Width).OrderBy(w => w).ToArray();
        return sizes.Length == 0 ? 0 : sizes[sizes.Length / 2];
    }

    bool SeekNode(Context c)
    {
        ReleaseAtlas(c);
        if (c.Panels.Time <= atlasOpenTime)
        {
            Status = "Обновление координат узлов";
            return false;
        }
        if (!atlasZoomed)
        {
            float size = AtlasNodeSize(c);
            if (zoomTries > 0 && size > 0 && lastNodeSize > 0 && size <= lastNodeSize * 1.02f) zoomStill++;
            else zoomStill = 0;
            lastNodeSize = size > 0 ? size : lastNodeSize;
            if (zoomTries >= 14 || zoomStill >= 2)
            {
                atlasZoomed = true;
                atlasSettled = false;
                atlasStable = 0;
                atlasOpenTime = c.Panels.Time;
                Status = "Атлас приближен · ищу узел";
                return false;
            }
            float zx = c.Panels.Width / 2f, zy = c.Panels.Height / 2f;
            c.Input.Move(zx, zy);
            c.Input.Wheel(4);
            zoomTries++;
            atlasOpenTime = c.Panels.Time;
            Pause(c);
            Status = "Приближение атласа · " + zoomTries;
            return false;
        }

        var node = FindAtlasNode(c);
        if (node == null)
        {
            int named = c.Panels.Nodes.Count(n => n.Panel == "Atlas" && Poe1Live.AtlasDisplayName(n) != null);
            int maps = c.Panels.Nodes.Count(n => n.Panel == "Atlas" && n.Kind == "map");
            Status = "Узел не найден · " + DeviceNode + " · подписано " + named + "/" + maps;
            return false;
        }
        if (!atlasSettled)
        {
            float cx = CenterX(node), cy = CenterY(node);
            if (atlasStable == 0 || Math.Abs(cx - nodeX) > 3 || Math.Abs(cy - nodeY) > 3)
            {
                nodeX = cx;
                nodeY = cy;
                atlasStable++;
                atlasOpenTime = c.Panels.Time;
                if (atlasStable < 2)
                {
                    Status = "Обновление координат узлов · " + (node.Text ?? node.MapId);
                    return false;
                }
            }
            atlasSettled = true;
        }
        if (!ReadyClick(node, c.Panels))
            return PanAtlas(c, node);

        Status = "Узел · " + (node.Text ?? node.MapId);
        if (!ClickNode(c, node)) { Pause(c); return false; }
        nodeClicked = true;
        insertTried = false;
        atlasSettled = false;
        atlasStable = 0;
        since = c.Now;
        return true;
    }

    bool PanAtlas(Context c, Poe1Live.PanelNode? node)
    {
        if (!atlasDrag)
        {
            if (node == null) return false;
            float sx = c.Panels.Width / 2f, sy = c.Panels.Height / 2f;
            float dx = sx - CenterX(node), dy = sy - CenterY(node);
            float len = MathF.Sqrt(dx * dx + dy * dy);
            if (len < 1) { Pause(c); return false; }
            float step = Math.Min(280, len);
            dx = dx / len * step;
            dy = dy / len * step;
            if (!FindAtlasGrab(c, dx, dy, out float startX, out float startY))
            {
                Status = "Двигаю атлас · " + (node.Text ?? node.MapId ?? DeviceNode) + " · нет пустого фона";
                Pause(c);
                return false;
            }
            float destX = Math.Clamp(startX + dx, 8, c.Panels.Width - 9);
            float destY = Math.Clamp(startY + dy, 8, c.Panels.Height - 9);
            float mx = destX - startX, my = destY - startY;
            float moved = MathF.Sqrt(mx * mx + my * my);
            if (moved > 300)
            {
                destX = startX + mx / moved * 300;
                destY = startY + my / moved * 300;
            }
            c.Input.Move(startX, startY);
            c.Input.Button(0, true);
            atlasDrag = true;
            dragToX = destX;
            dragToY = destY;
            dragName = node.Text ?? node.MapId ?? DeviceNode;
            Status = "Двигаю атлас · " + dragName;
            return false;
        }
        if (!c.Input.Cursor(out float cx, out float cy))
        {
            ReleaseAtlas(c);
            Pause(c);
            return false;
        }
        float remainX = dragToX - cx, remainY = dragToY - cy;
        if (Math.Abs(remainX) > 2 || Math.Abs(remainY) > 2)
        {
            float dist = MathF.Sqrt(remainX * remainX + remainY * remainY);
            float hop = Math.Min(36, dist);
            float nx = Math.Clamp(cx + remainX / dist * hop, 8, c.Panels.Width - 9);
            float ny = Math.Clamp(cy + remainY / dist * hop, 8, c.Panels.Height - 9);
            c.Input.Slide(nx, ny, 8);
            Status = "Двигаю атлас · " + dragName;
            return false;
        }
        c.Input.Button(0, false);
        atlasDrag = false;
        atlasSettled = false;
        atlasStable = 0;
        atlasOpenTime = c.Panels.Time;
        Pause(c);
        Status = "Двигаю атлас · " + dragName + " · жду координаты";
        return false;
    }

    static bool AtlasCanvas(Poe1Live.PanelNode n) =>
        n.Panel == "Atlas" && (n.Path == "0" || n.Kind == "panel");

    static bool FullScreen(Poe1Live.PanelNode n, Poe1Live.PanelSnapshot s) =>
        n.Width >= s.Width * 0.72f && n.Height >= s.Height * 0.72f;

    static bool Hits(Poe1Live.PanelNode n, float x, float y, float pad) =>
        x >= n.X - pad && x <= n.X + n.Width + pad &&
        y >= n.Y - pad && y <= n.Y + n.Height + pad;

    bool EmptyAtlas(Context c, float x, float y, float pad)
    {
        foreach (var n in c.Panels.Nodes)
        {
            if (n.IsVisible == false || n.Width < 3 || n.Height < 3) continue;
            if (AtlasCanvas(n) || FullScreen(n, c.Panels)) continue;
            if (n.X + n.Width < 0 || n.Y + n.Height < 0 || n.X > c.Panels.Width || n.Y > c.Panels.Height)
                continue;
            if (Hits(n, x, y, pad)) return false;
        }
        return true;
    }

    bool FindAtlasGrab(Context c, float dx, float dy, out float startX, out float startY)
    {
        float width = c.Panels.Width, height = c.Panels.Height;
        float cx = width / 2f, cy = height / 2f;
        float minX = 70, maxX = width - 70, minY = 110, maxY = height - 170;
        var inventory = c.Panels.Nodes.FirstOrDefault(n =>
            n.Panel == "Inventory" && n.Kind == "panel" && n.IsVisible == true && n.Width > 40);
        if (inventory != null) maxX = Math.Min(maxX, inventory.X - 18);
        startX = cx;
        startY = cy;
        if (maxX - minX < 24 || maxY - minY < 24) return false;

        float best = float.MaxValue;
        bool found = false;
        for (float pad = 16; pad >= 4; pad -= 6)
        {
            for (float y = minY; y <= maxY; y += 14)
            for (float x = minX; x <= maxX; x += 14)
            {
                if (!EmptyAtlas(c, x, y, pad)) continue;
                float destX = x + dx, destY = y + dy;
                float penalty = destX < 8 || destX > width - 9 || destY < 8 || destY > height - 9 ? 420 : 0;
                float score = (x - cx) * (x - cx) + (y - cy) * (y - cy) + penalty * penalty;
                if (score >= best) continue;
                best = score;
                startX = x;
                startY = y;
                found = true;
            }
            if (found) return true;
        }
        return false;
    }

    bool ReadyToActivate(Poe1Live.MapDeviceView device, bool bagReady)
    {
        if (device.Activate == null || device.Overlay?.IsVisible == true) return false;
        if (device.Overlay?.IsVisible == false || device.MapItem != null || device.ActivateReady) return true;
        if (bagReady) return false;
        return insertTried || device.Activate.IsActive == true || device.MapPlaced;
    }

    bool AtlasOpen(Context c) =>
        c.Panels.Nodes.Any(n => n.Panel == "Atlas" && n.Kind == "panel" && n.IsVisible == true);

    bool CloseAtlas(Context c)
    {
        c.Input.Key(81, false);
        if (!AtlasOpen(c))
        {
            atlasCloseAt = 0;
            return false;
        }
        Status = "Закрываю Map Device · Esc";
        if (atlasCloseAt != 0 && c.Now < atlasCloseAt) return true;
        c.Input.Tap(27);
        atlasCloseAt = c.Now + 1000;
        Pause(c);
        return true;
    }

    protected virtual bool CanReenter(int portals) =>
        attemptsUsed < MaxAttempts() && portals > 0;

    protected virtual void OnDeathReenter() { }
    protected virtual void OnRevivedOnMap() { }

    protected virtual bool ContinueAfterDeath(Context c)
    {
        if (CloseAtlas(c)) return false;
        if (hideoutReturnAt != 0 && c.Now - hideoutReturnAt < 1200)
        {
            Status = "Вернулись в убежище · проверяю попытки и порталы";
            return false;
        }
        var portals = MapPortals(c);
        int left = Math.Max(0, MaxAttempts() - attemptsUsed);
        Status = "После смерти · попытки " + attemptsUsed + "/" + MaxAttempts() +
            " · порталы " + portals.Length + HideoutReturnNote();
        if (CanReenter(portals.Length))
        {
            OnDeathReenter();
            return EnterPortal(c);
        }
        if (portals.Length == 0 && c.Now - hideoutReturnAt < 4000)
        {
            Status = "Ищу оставшиеся порталы · попыток ещё " + left;
            return false;
        }
        RestartMap(portals.Length == 0
            ? "Порталов нет · запускаю карту заново"
            : AttemptsEndedReason());
        return false;
    }

    protected void RestartMap(string reason)
    {
        cleaned = false;
        cleanOpened = false;
        stashOpened = false;
        stashClosed = false;
        deviceOpened = false;
        nodeClicked = false;
        insertTried = false;
        activated = false;
        portalClicked = false;
        reentry = false;
        onMap = false;
        leftMap = false;
        attemptsUsed = 0;
        reviveBusy = false;
        lockedPortalElement = lockedPortalEntity = 0;
        pendingMap = null;
        pendingDump = null;
        hideoutReturnAt = 0;
        activatedAt = 0;
        ResetPages();
        ResetAtlas();
        ResetRunState();
        ApplyLaunchSkips();
        Status = reason;
    }

    bool EnterPortal(Context c)
    {
        c.Input.Key(81, false);
        if (!IsHideout(c.Game))
        {
            return RunOnMap(c);
        }

        if (CloseAtlas(c)) return false;

        var portals = MapPortals(c);
        int need = reentry ? 1 : NeedPortals();
        if (portalClicked)
        {
            Status = "Ожидание перехода · " + DeviceNode;
            if (c.Now < portalRetryAt) return false;
            portalClicked = false;
            hoverSince = 0;
            Status = "Переход не начался · повтор клика по надписи";
            Pause(c);
            since = c.Now;
            return false;
        }

        if (!reentry && activatedAt != 0 && c.Now - activatedAt < 3000)
        {
            Status = "Ожидание новых порталов · " + DeviceNode;
            return false;
        }

        if (portals.Length == 0)
        {
            var texts = AllLabels(c).Select(l => l.Text).Where(t => !string.IsNullOrWhiteSpace(t))
                .Distinct(StringComparer.OrdinalIgnoreCase).Take(8);
            Status = "Поиск надписи · " + DeviceNode + " · надписи: " + string.Join(", ", texts);
            return false;
        }
        if (portals.Length < need)
        {
            Status = "Порталы · " + DeviceNode + " · " + portals.Length + "/" + need;
            if (!reentry && c.Now - activatedAt < 8000) return false;
            Status = "Порталов меньше настройки · кликаю появившиеся · " + portals.Length;
        }

        var visible = portals.Where(l => TryLabelCenter(l, c.Panels, out _, out _)).ToArray();
        if (visible.Length == 0)
        {
            Status = "Ожидание надписи портала · " + DeviceNode;
            return false;
        }
        var locked = visible.FirstOrDefault(l =>
            (lockedPortalElement != 0 && l.Element == lockedPortalElement) ||
            (lockedPortalEntity != 0 && l.Entity == lockedPortalEntity));
        if (lockedPortalElement != 0 || lockedPortalEntity != 0)
        {
            var stillThere = portals.Any(l =>
                (lockedPortalElement != 0 && l.Element == lockedPortalElement) ||
                (lockedPortalEntity != 0 && l.Entity == lockedPortalEntity));
            if (stillThere && locked == null)
            {
                Status = "Наведение · надпись · " + DeviceNode;
                return false;
            }
            if (!stillThere)
                lockedPortalElement = lockedPortalEntity = 0;
        }
        var choice = locked ?? visible
            .OrderBy(l =>
            {
                TryLabelCenter(l, c.Panels, out float cx, out float cy);
                float dx = cx - c.Panels.Width / 2f, dy = cy - c.Panels.Height / 2f;
                return dx * dx + dy * dy;
            })
            .ThenBy(l => l.Element)
            .First();
        lockedPortalElement = choice.Element;
        lockedPortalEntity = choice.Entity;
        if (!TryLabelCenter(choice, c.Panels, out float x, out float y))
        {
            Status = "Ожидание надписи портала · " + DeviceNode;
            return false;
        }
        c.Input.Key(81, false);
        c.Input.Move(x, y);
        if (hoverSince == 0) hoverSince = c.Now;
        Status = "Наведение · надпись · " + (choice.Text ?? DeviceNode);
        if (c.Now - hoverSince < 250) return false;
        c.Input.Click(x, y);
        hoverSince = 0;
        portalClicked = true;
        portalClicks++;
        since = c.Now;
        portalRetryAt = c.Now + Random.Shared.Next(5000, 10001);
        RememberPortal(choice.Text);
        Pause(c);
        Status = "Клик · надпись · " + (choice.Text ?? DeviceNode) +
            " · попытка " + (attemptsUsed + 1) + "/" + MaxAttempts();
        return false;
    }

    bool ApproachLabel(Context c, string title, string pathPart)
    {
        Status = "Ожидание " + title;
        bool Match(string path) => path.Contains(pathPart.TrimStart('/'), StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith(pathPart, StringComparison.OrdinalIgnoreCase);
        var label = c.Labels.FirstOrDefault(l => !l.Loot && Match(l.Path)) ??
            c.Labels.FirstOrDefault(l => !l.Loot && (
                string.Equals(l.Text?.Trim(), title, StringComparison.OrdinalIgnoreCase) ||
                title == "Map Device" && (Named(l.Text, "Map Device") || Named(l.Text, "Устройство"))));
        var target = c.Game.Objects.Where(d => d.Grid.HasValue &&
                (label != null ? d.MatchesEntity(label.Entity) : Match(d.Path)))
            .OrderBy(d => Vector2.DistanceSquared(c.Game.Grid, d.Grid.GetValueOrDefault())).FirstOrDefault();
        if (target?.Grid is not { } pos)
        {
            c.Input.Key(81, false);
            Status = "Нет координат · " + title;
            Pause(c);
            return false;
        }

        Status = "Подход · " + title;
        // Click as soon as the label is in LookAhead. The object grid sits
        // inside the stash/device collision, so a 4-cell stop never fires
        // and Steer keeps the cursor glued to the movement point.
        if (!approach.InRange(c, pos, label != null) || label == null)
        {
            hoverSince = 0;
            if (Vector2.DistanceSquared(c.Game.Grid, lastGrid) > 0.4f)
            {
                lastGrid = c.Game.Grid;
                movedAt = c.Now;
            }
            else if (movedAt == 0) movedAt = c.Now;
            if (c.Now - movedAt > 1200)
            {
                c.Recover();
                movedAt = c.Now;
                Status = "Повтор движения · зажимаю Q";
            }
            return false;
        }

        c.Input.Key(81, false);
        float x = Math.Clamp(label.X + label.Width / 2, 2, c.Panels.Width - 3);
        float y = Math.Clamp(label.Y + label.Height / 2, 2, c.Panels.Height - 3);
        if (!c.Hover(label))
        {
            c.Input.Move(x, y);
            if (hoverSince == 0) hoverSince = c.Now;
            Status = "Наведение · " + title;
            if (c.Now - hoverSince < 400) return false;
        }
        c.Input.Click(x, y);
        hoverSince = 0;
        since = c.Now;
        Pause(c);
        Status = "Клик · " + title;
        return false;
    }

    protected static bool TryLabelCenter(Poe1Live.ScreenLabel label, Poe1Live.PanelSnapshot panels, out float x, out float y)
    {
        x = y = 0;
        if (label.Width <= 0 || label.Height <= 0) return false;
        float left = Math.Max(label.X, 2);
        float top = Math.Max(label.Y, 2);
        float right = Math.Min(label.X + label.Width, panels.Width - 3);
        float bottom = Math.Min(label.Y + label.Height, panels.Height - 3);
        if (right - left < 6 || bottom - top < 6) return false;
        float cx = label.X + label.Width / 2, cy = label.Y + label.Height / 2;
        x = cx >= left && cx <= right ? cx : (left + right) / 2;
        y = cy >= top && cy <= bottom ? cy : (top + bottom) / 2;
        return x >= 2 && y >= 2 && x < panels.Width - 2 && y < panels.Height - 2;
    }
}
