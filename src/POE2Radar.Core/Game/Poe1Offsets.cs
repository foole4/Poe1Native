using System.Text.Json;
using System.Text.Json.Serialization;

namespace POE2Radar.Core.Game;

/// <summary>
/// Runtime offset table for PoE1 Steam x64. Readers, plugins and modules use these values.
/// Doctor writes a profile; the next load replaces the table as a whole.
/// </summary>
public static class Poe1Offsets
{
    public static int Slot = 0x46421C0, Current = 0x10, Area = 0x218, Info = 0xC0, Character = 0x980;
    public static int Tree, Dimensions, Grid;

    public static class Fields
    {
        public static int EntityDetails = 8, EntityComponents = 0x10, EntityComponentsEnd = 0x18;
        public static int ComponentTable = 0x28, ComponentOwner = 8;
        public static int RenderWorld = 0x2B8, PlayerWorld = 0x120, PlayerRenderIndex = 10;
        public static int LifeVitals = 0x150, Rarity = 0x144;
        public static int WorldItemInner = 0x28, WorldItemInnerAlt = 0x20;
        public static int BaseRow = 0x10, RenderItemPath = 0x28, StackCount = 0x18, Quality = 0x18;
        public static int SocketsStart = 0x48, ItemAlt = 0x380;
        public static int NameDefault = 0x30;
        // Buff / aura list. Vector 0x160 matched the live component. Definition rows are often 2- or 4-byte aligned.
        public static int BuffVector = 0x160, BuffDefinition = 0x8, BuffName = 0;
        public static int BuffMaxTime = 0x18, BuffTimer = 0x1C, BuffCount = 0x42;
        public static int VitalMax = 0x2C, VitalCurrent = 0x30, VitalBacklink = 0x8;
        // Server flask belt. Zero means the reader searches and fills the field after a confirmed read.
        public static int StateData, IngameServerData, IngameLocalPlayer, ServerBacklink, ServerInventories;
        public static int InventoryItems, InventoryItemCount, InventorySlotItem, FlaskCharges, FlaskPerUse, FlaskMax;
    }

    public static class ItemMods
    {
        public static int Implicit = 0xC0, Explicit = 0xD8, Enchanted = 0xF0;
        public static int Stride = 0x38, Definition = 0x28;
        // Live Mods: Identified is an int 0/1 immediately before ItemRarity.
        public static int Identified = 0xB0, Rarity = 0xB4, ItemLevel = 0x2B8;
    }

    public static class Ui
    {
        public static int InGameUi = 0x290, AlternateUi = 0xBE8, Hover = 0x840;
        public static int Ground = 0x728, HoveredLabel = 0x500;
        public static int Children = 0xC0, Parent = 0x1E0;
        public static int Position = 0x144, Size = 0x268;
        public static int Inventory = 0x668, InventoryAlias = 0x578, Stash = 0x670, GuildStash = 0x678;
        public static int NpcDialog = 0x820, Rewards = 0x830, SkillBar = 0x4C0;
        public static int Purchase = 0x840, Atlas = 0x6A0, World = 0x6D8, Options = 0xBA0, League = 0xE00;
        public static int Item = 0x450;
        public static int GroundChildIndex = 6;
        public static int AtlasIndex = 30;
        public static int GroupCount = 2;
        public static int GroupStride = 72, LabelStride = 32, EntityId = 28;
        public static int VisibleBit = 0x800, ActiveBit = 0x2000;
        public static int Flags = 0x1E8, Text = 0x360;
        public static float ReferenceHeight = 1600;
        public const string WorldItem = "Metadata/MiscellaneousObjects/WorldItem";
        // Child-index paths inside a stash panel. Named dropdown rows now sit on 4/1;
        // 4/2 remains as the previous list path.
        public const string StashPages = "2/0/0/1/1";
        public const string StashTabs = "2/0/0/1/4/1";
        public const string StashTabsAlt = "2/0/0/1/4/2";
        public const string MapBody = "/0";
        public const string MapTierRow0 = "/0/0";
        public const string MapTierRow1 = "/0/1";
        public const string MapUnique = "/0/2/0/0";
        public const string MapPages = "/0/3/0";
        public const string MapGrid = "/0/4/1";
        public const string MapGridAlt = "/0/4/8";
        // Map Device insertion window. Confirmed after a correct Atlas node click.
        // Host index under Atlas can move; readers also search by size and caption.
        public const string MapDeviceDialog = "0";
        public const string MapDeviceSlotArea = "0";
        public const string MapDeviceSlot = "0/1";
        public const string MapDeviceName = "1";
        public const string MapDeviceNameText = "1/0/0";
        public const string MapDeviceItem = "2";
        public const string MapDeviceActivate = "3";
        public const string MapDeviceActivateText = "3/0";
        public const string MapDeviceActivateOverlay = "3/1";
        internal static readonly int[] TextCandidates = [0x2F8, 0x358, 0x308, 0x388];
    }

    public static class Fiveway
    {
        public static int PanelIndex = 26;
        public static string TimerPath = "4/0/3/0/0";
        public static string IdlePath = "0/0";
    }

    public static int Generation { get; private set; }
    public static string Source { get; private set; } = "встроенные";
    public static string? Build { get; private set; }

    static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static Poe1OffsetProfile Capture(string? build = null) => new()
    {
        Format = 2,
        Build = build ?? Build,
        Slot = Slot, Current = Current, Area = Area, Info = Info, Character = Character,
        Tree = Tree, Dimensions = Dimensions, Grid = Grid,
        Fields = new()
        {
            EntityDetails = Fields.EntityDetails, EntityComponents = Fields.EntityComponents,
            EntityComponentsEnd = Fields.EntityComponentsEnd, ComponentTable = Fields.ComponentTable,
            ComponentOwner = Fields.ComponentOwner, RenderWorld = Fields.RenderWorld,
            PlayerWorld = Fields.PlayerWorld, PlayerRenderIndex = Fields.PlayerRenderIndex,
            LifeVitals = Fields.LifeVitals, Rarity = Fields.Rarity,
            WorldItemInner = Fields.WorldItemInner, WorldItemInnerAlt = Fields.WorldItemInnerAlt,
            BaseRow = Fields.BaseRow, RenderItemPath = Fields.RenderItemPath,
            StackCount = Fields.StackCount, Quality = Fields.Quality,
            SocketsStart = Fields.SocketsStart, ItemAlt = Fields.ItemAlt, NameDefault = Fields.NameDefault,
            BuffVector = Fields.BuffVector, BuffDefinition = Fields.BuffDefinition, BuffName = Fields.BuffName,
            BuffMaxTime = Fields.BuffMaxTime, BuffTimer = Fields.BuffTimer, BuffCount = Fields.BuffCount,
            VitalMax = Fields.VitalMax, VitalCurrent = Fields.VitalCurrent, VitalBacklink = Fields.VitalBacklink,
            StateData = Fields.StateData, IngameServerData = Fields.IngameServerData,
            IngameLocalPlayer = Fields.IngameLocalPlayer, ServerBacklink = Fields.ServerBacklink,
            ServerInventories = Fields.ServerInventories, InventoryItems = Fields.InventoryItems,
            InventoryItemCount = Fields.InventoryItemCount, InventorySlotItem = Fields.InventorySlotItem,
            FlaskCharges = Fields.FlaskCharges, FlaskPerUse = Fields.FlaskPerUse, FlaskMax = Fields.FlaskMax
        },
        ItemMods = new()
        {
            Implicit = ItemMods.Implicit, Explicit = ItemMods.Explicit, Enchanted = ItemMods.Enchanted,
            Stride = ItemMods.Stride, Definition = ItemMods.Definition,
            Identified = ItemMods.Identified, Rarity = ItemMods.Rarity, ItemLevel = ItemMods.ItemLevel
        },
        Ui = new()
        {
            InGameUi = Ui.InGameUi, AlternateUi = Ui.AlternateUi, Hover = Ui.Hover,
            Ground = Ui.Ground, HoveredLabel = Ui.HoveredLabel, Children = Ui.Children, Parent = Ui.Parent,
            Position = Ui.Position, Size = Ui.Size, Inventory = Ui.Inventory, InventoryAlias = Ui.InventoryAlias,
            Stash = Ui.Stash, GuildStash = Ui.GuildStash, NpcDialog = Ui.NpcDialog, Rewards = Ui.Rewards,
            SkillBar = Ui.SkillBar, Purchase = Ui.Purchase, Atlas = Ui.Atlas, World = Ui.World,
            Options = Ui.Options, League = Ui.League, Item = Ui.Item, GroundChildIndex = Ui.GroundChildIndex,
            AtlasIndex = Ui.AtlasIndex, GroupCount = Ui.GroupCount, GroupStride = Ui.GroupStride, LabelStride = Ui.LabelStride,
            EntityId = Ui.EntityId, VisibleBit = Ui.VisibleBit, ActiveBit = Ui.ActiveBit, ReferenceHeight = Ui.ReferenceHeight,
            Flags = Ui.Flags, Text = Ui.Text
        },
        Fiveway = new()
        {
            PanelIndex = Fiveway.PanelIndex, TimerPath = Fiveway.TimerPath, IdlePath = Fiveway.IdlePath
        }
    };

    public static bool Apply(Poe1OffsetProfile profile, string source)
    {
        if (profile.Format is not (1 or 2) || profile.Slot < 0x1000) return false;
        Slot = profile.Slot; Current = profile.Current; Area = profile.Area;
        Info = profile.Info; Character = profile.Character;
        Tree = profile.Tree; Dimensions = profile.Dimensions; Grid = profile.Grid;
        if (profile.Fields is { } f)
        {
            Fields.EntityDetails = f.EntityDetails; Fields.EntityComponents = f.EntityComponents;
            Fields.EntityComponentsEnd = f.EntityComponentsEnd; Fields.ComponentTable = f.ComponentTable;
            Fields.ComponentOwner = f.ComponentOwner; Fields.RenderWorld = f.RenderWorld;
            Fields.PlayerWorld = f.PlayerWorld; Fields.PlayerRenderIndex = f.PlayerRenderIndex;
            Fields.LifeVitals = f.LifeVitals; Fields.Rarity = f.Rarity;
            Fields.WorldItemInner = f.WorldItemInner; Fields.WorldItemInnerAlt = f.WorldItemInnerAlt;
            Fields.BaseRow = f.BaseRow; Fields.RenderItemPath = f.RenderItemPath;
            Fields.StackCount = f.StackCount; Fields.Quality = f.Quality;
            Fields.SocketsStart = f.SocketsStart; Fields.ItemAlt = f.ItemAlt; Fields.NameDefault = f.NameDefault;
            if (f.BuffVector > 0) Fields.BuffVector = f.BuffVector;
            if (f.BuffDefinition > 0) Fields.BuffDefinition = f.BuffDefinition;
            if (f.BuffName > 0) Fields.BuffName = f.BuffName;
            if (f.BuffMaxTime > 0) Fields.BuffMaxTime = f.BuffMaxTime;
            if (f.BuffTimer > 0) Fields.BuffTimer = f.BuffTimer;
            if (f.BuffCount > 0) Fields.BuffCount = f.BuffCount;
            if (f.VitalMax > 0) Fields.VitalMax = f.VitalMax;
            if (f.VitalCurrent > 0) Fields.VitalCurrent = f.VitalCurrent;
            if (f.VitalBacklink > 0) Fields.VitalBacklink = f.VitalBacklink;
            if (f.StateData > 0) Fields.StateData = f.StateData;
            if (f.IngameServerData > 0) Fields.IngameServerData = f.IngameServerData;
            if (f.IngameLocalPlayer > 0) Fields.IngameLocalPlayer = f.IngameLocalPlayer;
            if (f.ServerBacklink > 0) Fields.ServerBacklink = f.ServerBacklink;
            if (f.ServerInventories > 0) Fields.ServerInventories = f.ServerInventories;
            if (f.InventoryItems > 0) Fields.InventoryItems = f.InventoryItems;
            if (f.InventoryItemCount > 0) Fields.InventoryItemCount = f.InventoryItemCount;
            if (f.InventorySlotItem > 0) Fields.InventorySlotItem = f.InventorySlotItem;
            if (f.FlaskCharges > 0) Fields.FlaskCharges = f.FlaskCharges;
            if (f.FlaskPerUse > 0) Fields.FlaskPerUse = f.FlaskPerUse;
            if (f.FlaskMax > 0) Fields.FlaskMax = f.FlaskMax;
        }
        if (profile.ItemMods is { } m)
        {
            ItemMods.Implicit = m.Implicit; ItemMods.Explicit = m.Explicit; ItemMods.Enchanted = m.Enchanted;
            ItemMods.Stride = m.Stride; ItemMods.Definition = m.Definition;
            if (m.Identified > 0) ItemMods.Identified = m.Identified;
            if (m.Rarity > 0) ItemMods.Rarity = m.Rarity;
            if (m.ItemLevel > 0) ItemMods.ItemLevel = m.ItemLevel;
        }
        if (profile.Ui is { } u)
        {
            Ui.InGameUi = u.InGameUi; Ui.AlternateUi = u.AlternateUi; Ui.Hover = u.Hover;
            Ui.Ground = u.Ground; Ui.HoveredLabel = u.HoveredLabel; Ui.Children = u.Children; Ui.Parent = u.Parent;
            Ui.Position = u.Position; Ui.Size = u.Size; Ui.Inventory = u.Inventory; Ui.InventoryAlias = u.InventoryAlias;
            Ui.Stash = u.Stash; Ui.GuildStash = u.GuildStash; Ui.NpcDialog = u.NpcDialog; Ui.Rewards = u.Rewards;
            Ui.SkillBar = u.SkillBar; Ui.Purchase = u.Purchase; Ui.Atlas = u.Atlas; Ui.World = u.World;
            Ui.Options = u.Options; Ui.League = u.League; Ui.Item = u.Item;
            Ui.GroundChildIndex = u.GroundChildIndex; Ui.AtlasIndex = u.AtlasIndex > 0 ? u.AtlasIndex : Ui.AtlasIndex;
            Ui.GroupCount = u.GroupCount;
            Ui.GroupStride = u.GroupStride; Ui.LabelStride = u.LabelStride; Ui.EntityId = u.EntityId;
            Ui.VisibleBit = u.VisibleBit; if (u.ActiveBit > 0) Ui.ActiveBit = u.ActiveBit;
            Ui.ReferenceHeight = u.ReferenceHeight;
            if (u.Flags > 0) Ui.Flags = u.Flags;
            if (u.Text > 0) Ui.Text = u.Text;
        }
        if (profile.Fiveway is { } w)
        {
            if (w.PanelIndex >= 0) Fiveway.PanelIndex = w.PanelIndex;
            if (!string.IsNullOrWhiteSpace(w.TimerPath)) Fiveway.TimerPath = w.TimerPath;
            if (!string.IsNullOrWhiteSpace(w.IdlePath)) Fiveway.IdlePath = w.IdlePath;
        }
        Build = profile.Build;
        Source = source;
        Generation++;
        return true;
    }

    public static bool TryLoad(string path, string source)
    {
        try
        {
            if (!File.Exists(path)) return false;
            var profile = JsonSerializer.Deserialize<Poe1OffsetProfile>(File.ReadAllText(path), Json);
            return profile != null && Apply(profile, source);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return false;
        }
    }

    public static void Save(string path, Poe1OffsetProfile profile)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(profile, Json));
        if (File.Exists(path)) File.Replace(tmp, path, path + ".bak");
        else File.Move(tmp, path);
    }
}

public sealed class Poe1OffsetProfile
{
    public int Format { get; set; } = 2;
    public string? Build { get; set; }
    public int Slot { get; set; }
    public int Current { get; set; }
    public int Area { get; set; }
    public int Info { get; set; }
    public int Character { get; set; }
    public int Tree { get; set; }
    public int Dimensions { get; set; }
    public int Grid { get; set; }
    public Poe1FieldOffsets? Fields { get; set; }
    public Poe1ModOffsets? ItemMods { get; set; }
    public Poe1UiOffsets? Ui { get; set; }
    public Poe1FivewayOffsets? Fiveway { get; set; }
}

public sealed class Poe1FieldOffsets
{
    public int EntityDetails { get; set; }
    public int EntityComponents { get; set; }
    public int EntityComponentsEnd { get; set; }
    public int ComponentTable { get; set; }
    public int ComponentOwner { get; set; }
    public int RenderWorld { get; set; }
    public int PlayerWorld { get; set; }
    public int PlayerRenderIndex { get; set; }
    public int LifeVitals { get; set; }
    public int Rarity { get; set; }
    public int WorldItemInner { get; set; }
    public int WorldItemInnerAlt { get; set; }
    public int BaseRow { get; set; }
    public int RenderItemPath { get; set; }
    public int StackCount { get; set; }
    public int Quality { get; set; }
    public int SocketsStart { get; set; }
    public int ItemAlt { get; set; }
    public int NameDefault { get; set; }
    public int BuffVector { get; set; }
    public int BuffDefinition { get; set; }
    public int BuffName { get; set; }
    public int BuffMaxTime { get; set; }
    public int BuffTimer { get; set; }
    public int BuffCount { get; set; }
    public int VitalMax { get; set; }
    public int VitalCurrent { get; set; }
    public int VitalBacklink { get; set; }
    public int StateData { get; set; }
    public int IngameServerData { get; set; }
    public int IngameLocalPlayer { get; set; }
    public int ServerBacklink { get; set; }
    public int ServerInventories { get; set; }
    public int InventoryItems { get; set; }
    public int InventoryItemCount { get; set; }
    public int InventorySlotItem { get; set; }
    public int FlaskCharges { get; set; }
    public int FlaskPerUse { get; set; }
    public int FlaskMax { get; set; }
}

public sealed class Poe1ModOffsets
{
    public int Implicit { get; set; }
    public int Explicit { get; set; }
    public int Enchanted { get; set; }
    public int Stride { get; set; }
    public int Definition { get; set; }
    public int Identified { get; set; }
    public int Rarity { get; set; }
    public int ItemLevel { get; set; }
}

public sealed class Poe1UiOffsets
{
    public int InGameUi { get; set; }
    public int AlternateUi { get; set; }
    public int Hover { get; set; }
    public int Ground { get; set; }
    public int HoveredLabel { get; set; }
    public int Children { get; set; }
    public int Parent { get; set; }
    public int Position { get; set; }
    public int Size { get; set; }
    public int Inventory { get; set; }
    public int InventoryAlias { get; set; }
    public int Stash { get; set; }
    public int GuildStash { get; set; }
    public int NpcDialog { get; set; }
    public int Rewards { get; set; }
    public int SkillBar { get; set; }
    public int Purchase { get; set; }
    public int Atlas { get; set; }
    public int World { get; set; }
    public int Options { get; set; }
    public int League { get; set; }
    public int Item { get; set; }
    public int GroundChildIndex { get; set; }
    public int AtlasIndex { get; set; }
    public int GroupCount { get; set; }
    public int GroupStride { get; set; }
    public int LabelStride { get; set; }
    public int EntityId { get; set; }
    public int VisibleBit { get; set; }
    public int ActiveBit { get; set; }
    public int Flags { get; set; }
    public int Text { get; set; }
    public float ReferenceHeight { get; set; }
}

public sealed class Poe1FivewayOffsets
{
    public int PanelIndex { get; set; } = -1;
    public string? TimerPath { get; set; }
    public string? IdlePath { get; set; }
}
