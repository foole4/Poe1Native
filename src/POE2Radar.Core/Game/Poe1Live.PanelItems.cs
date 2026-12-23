using System.Text;

namespace POE2Radar.Core.Game;

public sealed partial class Poe1Live
{
    public sealed record PanelGem(int Socket, string Name, string Path, int? Level, uint? Experience);
    public sealed record PanelItem(string Name, string Path, string? Icon, int? Stack, PanelGem? Gem,
        PanelGem[] Gems, string Source, int? Quality=null, ItemProperties? Properties=null);
    public sealed record PlayerEffect(string Name, int? Charges, float? Seconds);
    public sealed record PlayerSkill(int Id, string? Name, int? Uses);

    nint Owned(nint entity, ReadOnlySpan<byte> name)
    {
        var component = NamedComponent(entity,name);
        return component != 0 && Ptr(component+Poe1Offsets.Fields.ComponentOwner)==entity ? component : 0;
    }

    string ItemName(nint item,string path)
    {
        var component = Owned(item,"Base\0"u8);
        var row = component==0 ? 0 : Ptr(component+Poe1Offsets.Fields.BaseRow);
        string? expected = ReferenceName(path);
        return (row==0 ? null : BaseName(row,expected)) ?? expected ?? Path.GetFileName(path);
    }

    PanelGem? ReadPanelGem(nint item,string path,int socket)
    {
        if (!path.StartsWith("Metadata/Items/Gems/",StringComparison.OrdinalIgnoreCase)) return null;
        var gem = Owned(item,"SkillGem\0"u8);
        var name = ItemName(item,path);
        // Accept a level only beside consistent cumulative experience bounds.
        if (gem!=0)
        {
            Span<byte> data = stackalloc byte[0x48];
            if (read(gem,data)==data.Length)
                foreach (int off in new[]{0x2C,0x1C,0x24,0x34})
                {
                    int level = BitConverter.ToInt32(data[off..]);
                    uint xp = BitConverter.ToUInt32(data[(off-4)..]);
                    uint prev = BitConverter.ToUInt32(data[(off+4)..]);
                    uint next = BitConverter.ToUInt32(data[(off+8)..]);
                    if (level is >=1 and <=50 && prev<=xp && (next>prev && xp<=next || next==0 && prev>0))
                        return new(socket,name,path,level,xp);
                }
        }
        return new(socket,name,path,null,null);
    }

    PanelItem? ReadPanelItem(nint node,byte[] data)
    {
        foreach (int offset in PanelItemFields)
        {
            var item=(nint)BitConverter.ToInt64(data,offset);
            if (!AddressOk(item) || item==node) continue;
            var path=Metadata(item);
            if (!path.StartsWith("Metadata/Items/",StringComparison.OrdinalIgnoreCase) || path.Any(char.IsControl)) continue;
            var render=Owned(item,"RenderItem\0"u8);
            string? icon=render==0 ? null : Text(Ptr(render+Poe1Offsets.Fields.RenderItemPath),256).Replace('\\','/');
            if (icon?.StartsWith("Art/2DItems/",StringComparison.OrdinalIgnoreCase)!=true) icon=null;
            var stack=Owned(item,"Stack\0"u8);
            int quantity=stack==0 ? 0 : Value<int>(stack+Poe1Offsets.Fields.StackCount);
            var sockets=Owned(item,"Sockets\0"u8);
            var gems=new List<PanelGem>();
            if (sockets!=0)
            {
                // Six contiguous slots, including empty sockets. Do not compact indices.
                for (int i=0;i<6;i++)
                {
                    var child=Ptr(sockets+Poe1Offsets.Fields.SocketsStart+8*i);
                    if (!AddressOk(child)) continue;
                    var gem=ReadPanelGem(child,Metadata(child),i);
                    if (gem!=null && Ptr(sockets+Poe1Offsets.Fields.SocketsStart+8*i)==child) gems.Add(gem);
                }
            }
            int? quality=null;
            var qualityComponent=Owned(item,"Quality\0"u8);
            if (qualityComponent!=0)
            {
                var q=Value<int>(qualityComponent+Poe1Offsets.Fields.Quality);
                if (q is >0 and <=100) quality=q;
            }
            var standalone=ReadPanelGem(item,path,-1);
            string name=standalone?.Name ?? ItemName(item,path);
            var properties=ReadProperties(item,path);
            if (Ptr(node+offset)!=item || Metadata(item)!=path) return null;
            return new(name,path,icon,quantity is >0 and <=1000000 ? quantity : null,
                standalone,gems.ToArray(),$"+0x{offset:X}",quality,properties);
        }
        return null;
    }
    static int[] PanelItemFields => [Poe1Offsets.Ui.Item, Poe1Offsets.Fields.ItemAlt];

    // Older component layouts are candidates only. Never publish an arbitrary
    // counter without a corresponding definition or a validated skill record.
    string Ascii(nint p,int chars)
    {
        if (p==0 || chars is <1 or >256) return "";
        Span<byte> bytes=stackalloc byte[chars];
        int n=read(p,bytes), end=0;
        while (end<n && bytes[end] is >=0x20 and <0x7f) end++;
        return end==0 ? "" : Encoding.ASCII.GetString(bytes[..end]);
    }

    static bool BuffId(string? s) =>
        s is { Length: >=3 and <96 } && s[0] is >= 'a' and <= 'z' &&
        s.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '_');

    static bool SkillId(string? s) =>
        s is { Length: >=3 and <96 } && s.Any(char.IsAsciiLetter) &&
        s.All(c=>char.IsAsciiLetterOrDigit(c)||c is '_' or '-' or '.' or '\'' or ' ');

    static bool StringOk(nint p) => p >= 0x10000 && (long)p < 0x7FFFFFFFFFFF && (p & 1) == 0;

    string? IdAt(nint p)
    {
        if (!StringOk(p)) return null;
        var wide=Text(p,96);
        if (SkillId(wide)) return wide;
        var ascii=Ascii(p,96);
        return SkillId(ascii) ? ascii : null;
    }

    string? BuffIdAt(nint p)
    {
        if (!StringOk(p)) return null;
        var wide=Text(p,96);
        return BuffId(wide) ? wide : null;
    }

    string? StdText(nint field)
    {
        if (field==0) return null;
        long length=Value<long>(field+16), capacity=Value<long>(field+24);
        if (length is <3 or >95 || capacity<length || capacity>4096) return null;
        nint p=capacity<8 ? field : Ptr(field);
        if (!StringOk(p) && capacity>=8) return null;
        var wide=Text(p,(int)length);
        if (wide.Length==length && SkillId(wide)) return wide;
        var ascii=Ascii(p,(int)length);
        return ascii.Length==length && SkillId(ascii) ? ascii : null;
    }

    string? BuffStdText(nint field)
    {
        if (field==0) return null;
        long length=Value<long>(field+16), capacity=Value<long>(field+24);
        if (length is <3 or >95 || capacity<length || capacity>4096) return null;
        nint p=capacity<8 ? field : Ptr(field);
        if (!StringOk(p) && capacity>=8) return null;
        var wide=Text(p,(int)length);
        return wide.Length==length && BuffId(wide) ? wide : null;
    }

    string? NameAt(nint p) => IdAt(p) ?? StdText(p) ?? IdAt(Ptr(p)) ?? StdText(Ptr(p));

    string? DefinitionId(nint row)
    {
        if (!AddressOk(row)) return null;
        return NameAt(Ptr(row)) ?? NameAt(row);
    }

    string? BuffName(nint buff)
    {
        var named=BuffName(buff, Poe1Offsets.Fields.BuffDefinition, Poe1Offsets.Fields.BuffName);
        if (named!=null) return named;
        if (Poe1Offsets.Fields.BuffName!=0)
        {
            named=BuffName(buff, Poe1Offsets.Fields.BuffDefinition, 0);
            if (named!=null) return named;
        }
        return Poe1Offsets.Fields.BuffName==0x12 ? null : BuffName(buff, Poe1Offsets.Fields.BuffDefinition, 0x12);
    }

    string? BuffName(nint buff, int defOff, int nameOff)
    {
        // BuffDefinition rows are packed dat entries. Their pointers are often
        // 2- or 4-byte aligned, so AddressOk would drop almost every real name.
        var def=Ptr(buff+defOff);
        if (def==0) return null;
        return BuffIdAt(Ptr(def+nameOff)) ?? BuffStdText(def+nameOff);
    }

    static bool BuffListConfirmed(PlayerEffect[] list, int rows)
    {
        if (rows is <=0 or >64 || list.Length<2 || list.Length*2<rows && list.Length<8) return false;
        int unique=list.Select(b=>b.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        int top=list.GroupBy(b=>b.Name,StringComparer.OrdinalIgnoreCase).Max(g=>g.Count());
        return unique>=2 && top<=Math.Max(3,list.Length/4) && (unique>=8 || unique*2>=list.Length);
    }

    PlayerEffect[] ReadBuffRows(nint[] rows, int defOff, int nameOff)
    {
        var result=new List<PlayerEffect>();
        foreach (var buff in rows)
        {
            if (!AddressOk(buff)) continue;
            var name=BuffName(buff,defOff,nameOff);
            if (name==null) continue;
            float max=Value<float>(buff+Poe1Offsets.Fields.BuffMaxTime), timer=Value<float>(buff+Poe1Offsets.Fields.BuffTimer);
            int count=Value<ushort>(buff+Poe1Offsets.Fields.BuffCount);
            result.Add(new(name,count is >0 and <=999 ? count : null,
                max is >0.01f and <86400 && timer>0 && timer<=max ? timer : null));
        }
        return result.ToArray();
    }

    (PlayerEffect[] List,int Def,int Name,int Unique) DiscoverBuffNames(nint[] rows)
    {
        PlayerEffect[] best=[];
        int bestDef=Poe1Offsets.Fields.BuffDefinition, bestName=Poe1Offsets.Fields.BuffName, bestUnique=-1, bestScore=-1;
        foreach (int defOff in new[]{0x8,0x0,0x10,0x18,0x20})
        foreach (int nameOff in new[]{0x0,0x12,0x8,0x10,0x18,0x20})
        {
            var list=ReadBuffRows(rows,defOff,nameOff);
            if (list.Length==0) continue;
            int unique=list.Select(b=>b.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            int marked=list.Count(b=>b.Name.Contains('_'));
            int score=unique*20 + marked*5 + list.Length;
            if (score<=bestScore) continue;
            best=list;
            bestDef=defOff;
            bestName=nameOff;
            bestUnique=unique;
            bestScore=score;
        }
        return (best,bestDef,bestName,bestUnique);
    }

    PlayerEffect[] PlayerBuffs(nint player,out string status)
    {
        status="Buffs не подтверждены";
        var buffs=Owned(player,"Buffs\0"u8);
        if (buffs==0)
        {
            status="Buffs · компонент не найден";
            return [];
        }
        PlayerEffect[] best=[];
        int bestOff=0, bestRows=0, bestScore=-1;
        string? nearest=null;
        foreach (int off in BuffVectorOffsets())
        {
            var rows=ChildrenOf(buffs,off,8,64);
            if (rows==null || rows.Length is 0 or >64 || !AddressOk(rows[0])) continue;
            var result=ReadBuffRows(rows,Poe1Offsets.Fields.BuffDefinition,Poe1Offsets.Fields.BuffName);
            if (!BuffListConfirmed(result,rows.Length))
            {
                var found=DiscoverBuffNames(rows);
                if (BuffListConfirmed(found.List,rows.Length))
                {
                    result=found.List;
                    Poe1Offsets.Fields.BuffDefinition=found.Def;
                    Poe1Offsets.Fields.BuffName=found.Name;
                }
            }
            if (result.Length==0)
            {
                nearest ??= $"+0x{off:X} · 0/{rows.Length}";
                continue;
            }
            nearest=$"+0x{off:X} · {result.Length}/{rows.Length}";
            if (!BuffListConfirmed(result,rows.Length)) continue;
            int unique=result.Select(b=>b.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            int score=unique*20 + result.Length + (off==Poe1Offsets.Fields.BuffVector || off is 0x2F0 or 0x160 ? 1 : 0);
            if (score<=bestScore) continue;
            best=result;
            bestOff=off;
            bestRows=rows.Length;
            bestScore=score;
        }
        if (best.Length>0)
        {
            Poe1Offsets.Fields.BuffVector=bestOff;
            status=$"Buffs +0x{bestOff:X} · {best.Length}/{bestRows}";
            return best;
        }
        status=nearest==null ? "Buffs не подтверждены" : "Buffs не подтверждены · " + nearest;
        return [];
    }

    static IEnumerable<int> BuffVectorOffsets()
    {
        int saved=Poe1Offsets.Fields.BuffVector;
        if (saved>0) yield return saved;
        if (saved!=0x160) yield return 0x160;
        if (saved!=0x2F0) yield return 0x2F0;
        for (int off=0x10;off<=0x300;off+=8)
            if (off!=saved && off is not (0x2F0 or 0x160)) yield return off;
    }

    PlayerSkill[] PlayerSkills(nint player,out string status)
    {
        status="ActorSkills не подтверждены";
        var actor=Owned(player,"Actor\0"u8);
        if (actor==0) return [];
        // Candidate vector of skill pointers. Match the GrantedEffectsPerLevel
        // row to a textual skill id before exposing a candidate.
        for (int off=0x300;off<=0xA00;off+=8)
        {
            var rows=ChildrenOf(actor,off,8,256);
            if (rows==null || rows.Length<2 || !AddressOk(rows[0])) continue;
            var result=new List<PlayerSkill>();
            foreach (var skill in rows)
            {
                if (!AddressOk(skill)) continue;
                int id=Value<ushort>(skill+0x10);
                var effects=Ptr(skill+0x18);
                if (id==0 || !AddressOk(effects)) continue;
                var name=DefinitionId(Ptr(effects)) ?? DefinitionId(effects);
                if (name==null) continue;
                int uses=Value<int>(skill+0x84);
                result.Add(new(id,name,uses is >0 and <100 ? uses : null));
            }
            if (result.Count>=2 && result.Count*2>=rows.Length)
            {
                status=$"ActorSkills +0x{off:X} · {result.Count}/{rows.Length}";
                return result.ToArray();
            }
        }
        return [];
    }
}
