using ModFields = POE2Radar.Core.Game.Poe1Offsets.ItemMods;

namespace POE2Radar.Core.Game;

public sealed partial class Poe1Live
{
    public sealed record Affix(string Id,int[]? Values,int Vector);
    public sealed record WeaponStats(int Min,int Max,int AttackMs,int Critical);
    public sealed record ItemProperties(string? Title,string? Rarity,int? Level,int? Required,
        bool? Identified,Affix[] Affixes,string Status,WeaponStats? Weapon);

    static int[] ModVectors => [ModFields.Implicit, ModFields.Explicit, ModFields.Enchanted];
    static long ModLong(byte[] bytes,int offset)=>BitConverter.ToInt64(bytes,offset);

    int[]? Rolls(byte[] data,int off)
    {
        long start=ModLong(data,off),end=ModLong(data,off+8);
        if (start==0 && end==0) return [];
        if ((start&3)!=0 || start<65536 || end<start || end>=0x800000000000 || end-start>40 || (end-start)%4!=0) return null;
        var bytes=new byte[(int)(end-start)];
        if (bytes.Length>0 && read((nint)start,bytes)!=bytes.Length) return null;
        var values=new int[bytes.Length/4];
        Buffer.BlockCopy(bytes,0,values,0,bytes.Length);
        return values;
    }

    WeaponStats? ReadWeapon(nint item)
    {
        var weapon=Owned(item,"Weapon\0"u8);
        if (weapon==0) return null;
        var row=Ptr(weapon+0x28);
        Span<byte> stats=stackalloc byte[16];
        if (row==0 || read(row+0x14,stats)!=stats.Length) return null;
        int min=BitConverter.ToInt32(stats),max=BitConverter.ToInt32(stats[4..]),
            ms=BitConverter.ToInt32(stats[8..]),crit=BitConverter.ToInt32(stats[12..]);
        return min>=0 && max>=min && max<=100000 && ms is >=100 and <=10000 && crit is >=0 and <=10000
            ? new(min,max,ms,crit) : null;
    }

    // DAT rows can be packed. Only the UTF-16 string itself needs two-byte
    // alignment. The generic skill reader requires both pointers to be aligned.
    string? ModKey(nint row)
    {
        if (row<65536 || (long)row>=0x800000000000) return null;
        var ptr=Ptr(row);
        if (ptr==0 || (ptr&1)!=0) return null;
        string id=Text(ptr,192);
        return id.Length is >=2 and <192 && id.Any(char.IsAsciiLetter) &&
            id.All(c=>char.IsAsciiLetterOrDigit(c)||c is '_' or '-' or '.') ? id : null;
    }

    static int ModCount(byte[] data,int off)
    {
        long first=ModLong(data,off),end=ModLong(data,off+8);
        if (first<65536 || end<=first || end>=0x800000000000 || end-first>24*ModFields.Stride ||
            (end-first)%ModFields.Stride!=0) return 0;
        return (int)((end-first)/ModFields.Stride);
    }

    ItemProperties? ReadProperties(nint item,string path)
    {
        var weapon=path.StartsWith("Metadata/Items/Weapons/",StringComparison.Ordinal) ? ReadWeapon(item) : null;
        var mods=Owned(item,"Mods\0"u8);

        ItemProperties Missing(string reason)=>new(null,null,null,null,null,[],reason,weapon);
        if (mods==0) return Missing("Компонент Mods не найден");
        // Read the three observed groups only. Nearby vectors have unrelated
        // record types and must never supply a title, rarity or affix.
        int start=ModFields.Implicit;
        var bytes=new byte[ModFields.Enchanted-start+16];
        if (read(mods+start,bytes)!=bytes.Length) return Missing("Группы Mods не прочитаны");
        var affixes=new List<Affix>();
        int skipped=0;
        foreach (int offset in ModVectors)
        {
            int index=offset-start;
            long first=ModLong(bytes,index),end=ModLong(bytes,index+8);
            if (first==end) continue;
            int count=ModCount(bytes,index);
            if (count==0 || !AddressOk(first)) { skipped++; continue; }
            var records=new byte[count*ModFields.Stride];
            if (read((nint)first,records)!=records.Length) { skipped+=count; continue; }
            for (int i=0;i<records.Length;i+=ModFields.Stride)
            {
                string? key=ModKey((nint)ModLong(records,i+ModFields.Definition));
                if (key==null) { skipped++; continue; }
                affixes.Add(new(key,Rolls(records,i),offset));
            }
            if (Ptr(mods+offset)!=first || Ptr(mods+offset+8)!=end)
                return Missing("Предмет изменился при чтении");
        }
        if (Ptr(mods+8)!=item) return null;
        string status=skipped>0 ? $"Mods · пропущено {skipped}" :
            affixes.Count==0 ? "Три группы Mods пусты" : $"Mods · {affixes.Count}";
        bool? identified=null;
        string? rarity=null;
        int? level=null;
        ReadIdentity(mods, ref identified, ref rarity);
        Span<byte> levelBytes=stackalloc byte[4];
        if (read(mods+ModFields.ItemLevel,levelBytes)==levelBytes.Length)
        {
            int value=BitConverter.ToInt32(levelBytes);
            if (value is >=1 and <=100) level=value;
        }
        if (identified==false) status="Не опознано · "+status;
        return new(null,rarity,level,null,identified,affixes.ToArray(),status,weapon);
    }

    static string? RarityName(int rare) => rare switch
    {
        0=>"Normal", 1=>"Magic", 2=>"Rare", 3=>"Unique", _=>null
    };

    bool TryIdentity(nint mods,int offset,out bool? identified,out string? rarity)
    {
        identified=null;
        rarity=null;
        Span<byte> flags=stackalloc byte[8];
        if (offset<0 || read(mods+offset,flags)!=flags.Length) return false;
        int flag=BitConverter.ToInt32(flags), rare=BitConverter.ToInt32(flags[4..]);
        if (flag is not (0 or 1) || RarityName(rare)==null) return false;
        identified=flag==1;
        rarity=RarityName(rare);
        return true;
    }

    void ReadIdentity(nint mods,ref bool? identified,ref string? rarity)
    {
        if (TryIdentity(mods,ModFields.Identified,out identified,out rarity)) return;
        Span<byte> probe=stackalloc byte[0xC0];
        if (read(mods+0x40,probe)!=probe.Length) return;
        int best=-1, bestDist=int.MaxValue;
        bool? foundId=null;
        string? foundRarity=null;
        for (int off=0; off+8<=probe.Length; off+=4)
        {
            int flag=BitConverter.ToInt32(probe[off..]), rare=BitConverter.ToInt32(probe[(off+4)..]);
            if (flag is not (0 or 1) || RarityName(rare)==null) continue;
            int absolute=0x40+off, dist=Math.Abs(absolute-ModFields.Identified);
            if (dist>=bestDist) continue;
            best=absolute;
            bestDist=dist;
            foundId=flag==1;
            foundRarity=RarityName(rare);
        }
        if (best<0) return;
        ModFields.Identified=best;
        ModFields.Rarity=best+4;
        identified=foundId;
        rarity=foundRarity;
    }
}
