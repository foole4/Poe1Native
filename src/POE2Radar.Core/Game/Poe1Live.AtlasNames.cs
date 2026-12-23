namespace POE2Radar.Core.Game;

public sealed partial class Poe1Live
{
    static readonly Lazy<Dictionary<string,string>> AtlasNames=new(()=>
    {
        using var stream=typeof(Poe1Live).Assembly.GetManifestResourceStream("Poe1MapNames.json");
        return stream==null ? new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase) :
            new Dictionary<string,string>(
                System.Text.Json.JsonSerializer.Deserialize<Dictionary<string,string>>(stream) ?? new(),
                StringComparer.OrdinalIgnoreCase);
    });

    // Live AtlasNode.dat ids at +0x350. Regular maps reuse the WorldAreas id;
    // encounter nodes use their own AtlasNode id and keep the display name here.
    static readonly Dictionary<string,string> AtlasAlias=new(StringComparer.OrdinalIgnoreCase)
    {
        ["Simulacrum"]="Simulacrum",
        ["AnyAfflictionEndgameArea"]="Simulacrum",
        ["AfflictionTown4"]="Simulacrum",
        ["AfflictionTown6"]="Simulacrum",
        ["AfflictionTown7"]="Simulacrum",
        ["AfflictionTown8"]="Simulacrum",
        ["AfflictionTown10"]="Simulacrum",
        ["BlightedMap"]="Blighted Lands",
        ["BlightedMapArea"]="Blighted Lands",
        ["LegionDomain"]="Domain of Timeless Conflict",
        ["LegionLeague"]="Domain of Timeless Conflict",
        ["LegionLeague2"]="Domain of Timeless Conflict",
        ["LegionLeague3"]="Domain of Timeless Conflict",
        ["LegionLeague4"]="Domain of Timeless Conflict",
        ["LegionLeague5"]="Domain of Timeless Conflict",
        ["ShaperBoss"]="The Shaper's Realm",
        ["ElderBoss"]="Absence of Value and Meaning",
        ["MavenBoss"]="Absence of Mercy and Empathy",
        ["UberCortexBoss"]="The Unleashed Cortex",
        ["SirusBoss"]="Eye of the Storm",
        ["EaterOfWorldsBoss"]="Absence of Symmetry and Harmony",
        ["SearingExarchBoss"]="Absence of Patience and Wisdom",
        ["InfiniteHungerBoss"]="Seething Chyme",
        ["BlackStarBoss"]="Polaric Void",
        ["FearBoss"]="Moment of Trauma",
        ["BenevolenceBoss"]="Moment of Reverence",
        ["IgnoranceBoss"]="Moment of Loneliness",
        ["OshabiBoss"]="The Sacred Grove",
        ["CatarinaBoss"]="Mastermind's Lair",
        ["KingInTheMistsBoss"]="Crux of Nothingness",
        ["FaridunBoss"]="The Black Barya",
        ["AuguryBoss"]="Tenebria",
        ["UltimatumTrial"]="The Utzaal Arena",
        ["IncursionTemple"]="The Temple of Atzoatl",
        ["MercenaryArena"]="The Proving Grounds",
        ["BreachlordBoss"]="Breachlords",
        ["ReliquaryVault"]="Reliquary Vault",
        ["ValdoMap"]="Valdo's Oubliette",
        ["AbyssLeagueBoss3"]="The Lightless Hollow",
        ["CleansingFireWatchstoneSlotNode"]="Cleansing Fire Watchstone",
        ["TangledWatchstoneSlotNode"]="Tangled Watchstone",
        ["ElderWatchstoneSlotNode"]="Elder Watchstone",
        ["MavenWatchstoneSlotNode"]="Maven Watchstone"
    };

    uint atlasGeneration;

    public static string? AtlasKnownName(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        if (AtlasAlias.TryGetValue(id,out var alias)) return alias;
        return AtlasNames.Value.TryGetValue(id,out var name) ? name : null;
    }

    public static string? AtlasDisplayName(PanelNode node)
    {
        if (!string.IsNullOrWhiteSpace(node.Text)) return node.Text;
        if (node.MapId!=null) return AtlasKnownName(node.MapId) ?? node.MapId;
        return null;
    }

    public static string[] AtlasEncounterNames() =>
        AtlasAlias.Values.Concat(AtlasNames.Value.Where(x=>
                x.Key.StartsWith("MapWorlds",StringComparison.OrdinalIgnoreCase) ||
                x.Key.StartsWith("Synthesis_",StringComparison.OrdinalIgnoreCase) ||
                x.Key.StartsWith("Maven",StringComparison.OrdinalIgnoreCase) ||
                x.Key.StartsWith("AbyssLeague",StringComparison.OrdinalIgnoreCase) ||
                AtlasAlias.ContainsKey(x.Key))
            .Select(x=>AtlasKnownName(x.Key) ?? x.Value))
        .Where(n=>n is { Length: >1 and <=64 })
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .OrderBy(n=>n,StringComparer.OrdinalIgnoreCase)
        .ToArray();

    static bool AtlasIdOk(string id) =>
        id.Length is >=2 and <96 && id.All(c=>char.IsAsciiLetterOrDigit(c)||c=='_');

    static bool AtlasLabelOk(string label) =>
        label.Length is >=2 and <96 &&
        label.Any(c=>char.IsAsciiLetter(c)||c is >= 'А' and <= 'я') &&
        label.All(c=>char.IsLetterOrDigit(c)||char.IsWhiteSpace(c)||" ’'-.,():".Contains(c));

    (string Id,string? Name)? AtlasWorldArea(nint row)
    {
        if (row<65536 || (long)row>=0x800000000000) return null;
        var idPtr=Ptr(row);
        if (idPtr==0 || (idPtr&1)!=0) return null;
        var id=Text(idPtr,96);
        if (!AtlasIdOk(id)) return null;
        var label=Text(Ptr(row+8),96).Trim();
        if (!AtlasLabelOk(label) || label==id) label="";
        bool mapId=id.StartsWith("MapWorlds",StringComparison.Ordinal) && id.Length>9;
        bool known=AtlasKnownName(id)!=null;
        if (!mapId && !known && label.Length==0) return null;
        return (id,label.Length==0?null:label);
    }

    (string Id,string? Name,string Source)? AtlasNodeAt(nint addr)
    {
        var row=Ptr(addr+0x350);
        if (row==0) return null;
        var id=Text(Ptr(row),96);
        if (!AtlasIdOk(id) || Ptr(addr+0x350)!=row) return null;
        string? name=null;
        // Regular maps keep a WorldAreas row at AtlasNode+8, with the live
        // display name at WorldAreas+8. Encounter nodes leave that field empty
        // and only expose the AtlasNode id.
        if (AtlasWorldArea(Ptr(row+8)) is { } area)
            name=area.Name ?? AtlasKnownName(area.Id);
        name??=AtlasKnownName(id);
        return (id,name,"+0x350 · AtlasNode");
    }

    void ResolveAtlasNames(List<PanelNode> nodes,List<(int Index,nint Address)> entries)
    {
        if (entries.Count<2) return;
        atlasGeneration=generation;
        foreach (var (idx,addr) in entries)
        {
            if (AtlasNodeAt(addr) is not { } map) continue;
            nodes[idx]=nodes[idx] with {
                Text=map.Name,MapId=map.Id,MapSource=map.Source
            };
        }
    }
}
