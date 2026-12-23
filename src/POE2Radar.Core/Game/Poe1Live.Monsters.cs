namespace POE2Radar.Core.Game;

public sealed partial class Poe1Live
{
    // PoE1 Life.Vital carries a backlink to Life. Validate it before treating zero
    // as death. A failed read or a changed layout must leave HP unknown.
    Dot Monster(nint entity, Dot dot)
    {
        var table = Ptr(Ptr(entity + Poe1Offsets.Fields.EntityDetails) + Poe1Offsets.Fields.ComponentTable) + Poe1Offsets.Fields.ComponentTable;
        var first = Ptr(table);
        long length = Ptr(table + 8) - first;
        if (first == 0 || length is <= 0 or > 4096 || length % 16 != 0) return dot;
        Span<byte> rows = stackalloc byte[(int)length];
        if (read(first, rows) != rows.Length) return dot;
        Span<byte> name = stackalloc byte[22];
        nint life = 0, magic = 0;
        for (int i = 0; i < rows.Length; i += 16)
        {
            var p = (nint)BitConverter.ToInt64(rows[i..]);
            if (p < 0x10000 || p >= 0x7FFFFFFFFFFF) continue;
            int n = read(p, name);
            int index = BitConverter.ToInt32(rows[(i+8)..]);
            if (n >= 5 && name.StartsWith("Life\0"u8)) life = Component(entity, index);
            if (n == name.Length && name.StartsWith("ObjectMagicProperties\0"u8)) magic = Component(entity, index);
            if (life != 0 && magic != 0) break;
        }
        if (magic != 0 && Ptr(magic + Poe1Offsets.Fields.ComponentOwner) == entity)
        {
            Span<byte> value = stackalloc byte[4];
            if (read(magic + Poe1Offsets.Fields.Rarity, value) == 4 && BitConverter.ToInt32(value) is >= 0 and <= 3)
                dot = dot with { Rarity = ((Poe2Live.Rarity)BitConverter.ToInt32(value)).ToString() };
        }
        if (life == 0 || Ptr(life + Poe1Offsets.Fields.ComponentOwner) != entity) return dot;
        Span<byte> data = stackalloc byte[0x120];
        int size = read(life + Poe1Offsets.Fields.LifeVitals, data);
        // First of the three consecutive vital records is health. Require the
        // second backlink at a known mana stride to reject arbitrary counters.
        for (int i = 0; i <= 0x80 && i + 0x60 <= size; i += 8)
        {
            if (BitConverter.ToInt64(data[(i+Poe1Offsets.Fields.VitalBacklink)..]) != life ||
                (BitConverter.ToInt64(data[(i+0x58)..]) != life &&
                 (i+0x68 > size || BitConverter.ToInt64(data[(i+0x60)..]) != life))) continue;
            int max = BitConverter.ToInt32(data[(i+Poe1Offsets.Fields.VitalMax)..]), hp = BitConverter.ToInt32(data[(i+Poe1Offsets.Fields.VitalCurrent)..]);
            if (max > 0 && hp >= 0 && hp <= max) return dot with { Hp = hp, MaxHp = max };
            break;
        }
        return dot;
    }

    public PlayerVitals ReadPlayerVitals(nint player)
    {
        var life = Owned(player,"Life\0"u8);
        if (life==0 || Ptr(life+Poe1Offsets.Fields.ComponentOwner)!=player)
            return new(null,null,null,"жизни не подтверждены");
        Span<byte> data = stackalloc byte[0x180];
        int size = read(life+Poe1Offsets.Fields.LifeVitals, data);
        var found=new List<Vital>();
        for (int i=0; i<=0xC0 && i+0x68<=size; i+=8)
        {
            if (BitConverter.ToInt64(data[(i+Poe1Offsets.Fields.VitalBacklink)..])!=life) continue;
            bool next=BitConverter.ToInt64(data[(i+0x58)..])==life ||
                (i+0x68<=size && BitConverter.ToInt64(data[(i+0x60)..])==life);
            if (!next) continue;
            int max=BitConverter.ToInt32(data[(i+Poe1Offsets.Fields.VitalMax)..]), current=BitConverter.ToInt32(data[(i+Poe1Offsets.Fields.VitalCurrent)..]);
            if (current<0 || max<0 || current>max || (max==0 && current!=0)) continue;
            if (found.Any(v=>v.Current==current && v.Max==max) && max>0) continue;
            found.Add(new(current,max));
            if (found.Count==3) break;
        }
        if (found.Count==0) return new(null,null,null,"жизни не подтверждены");
        return new(found[0], found.Count>1?found[1]:null, found.Count>2?found[2]:null,
            "жизни "+found.Count+"/3");
    }
}
