namespace POE2Radar.Core.Game;

public sealed partial class Poe1Live
{
    public readonly record struct AreaOffsets(int Tree,int Dimensions,int Grid);
    public Poe1Live NewProbe() => new(read,moduleBase);
    public AreaOffsets Detected => new(treeOffset,dimensionsOffset,gridOffset);
    public AreaOffsets Preferred
    {
        get => preferred.Tree != 0 || preferred.Dimensions != 0 || preferred.Grid != 0
            ? preferred : new(Poe1Offsets.Tree, Poe1Offsets.Dimensions, Poe1Offsets.Grid);
        set => preferred = value;
    }
    AreaOffsets preferred;

    public void Forget()
    {
        zone = default;
        identity = default;
        generation++;
        entityPaths.Clear();
        entityIds.Clear();
        ResetLabels();
        tiles = [];
        rawTiles = [];
        packedTerrain = [];
        rooms = [];
        tileStatus = "";
        tileRetry = 0;
        map = null;
        objects = [];
        treeOffset = gridOffset = 0;
        nextObjects = nextSearch = 0;
        Status = "Оффсеты обновлены";
    }

    public int DiscoverSlot(uint moduleSize)
    {
        if (ChainReady()) return Poe1Offsets.Slot;
        int found = 0, hits = 0;
        const int chunk = 1 << 20;
        var image = new byte[chunk];
        int limit = (int)Math.Min(moduleSize, 0x8000000);
        for (int baseRva = 0x1000; baseRva + 8 <= limit; baseRva += chunk)
        {
            int want = Math.Min(chunk, limit - baseRva);
            int n = read(moduleBase + baseRva, image.AsSpan(0, want));
            for (int i = 0; i + 8 <= n; i += 8)
            {
                nint slot = (nint)BitConverter.ToInt64(image, i);
                if (slot < 0x10000 || slot >= 0x7FFFFFFFFFFF) continue;
                int rva = baseRva + i;
                int previous = Poe1Offsets.Slot;
                Poe1Offsets.Slot = rva;
                bool ok = ChainReady();
                Poe1Offsets.Slot = previous;
                if (!ok) continue;
                hits++;
                found = rva;
                if (hits > 1) return 0;
            }
        }
        return hits == 1 ? found : 0;
    }

    bool ChainReady()
    {
        var area = ReadArea();
        var player = Ptr(area + Character);
        var code = Text(Ptr(Ptr(area + Info)), 64);
        return area != 0 && code.Length is >= 3 and < 64 &&
            Metadata(player).StartsWith("Metadata/Characters/", StringComparison.Ordinal);
    }

    // A profile is only an ordering hint. Every candidate passes the live reader's checks.
    static IEnumerable<int> Candidates(int start,int end,int preferred)
    {
        bool valid=preferred>=start && preferred<=end && (preferred-start)%8==0;
        if(valid) yield return preferred;
        for(int i=start;i<=end;i+=8)
            if(i!=preferred) yield return i;
    }
}
