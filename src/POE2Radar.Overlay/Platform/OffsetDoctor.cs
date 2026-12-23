using System.Text.Json;
using POE2Radar.Core;
using POE2Radar.Core.Game;
namespace POE2Radar.Overlay.Platform;

internal static class OffsetDoctor
{
    static string Root
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "run-platform.bat")))
                dir = dir.Parent;
            return Path.Combine(dir?.FullName ?? Environment.CurrentDirectory, "tools", "OffsetDoctor");
        }
    }
    static string BinProfile(string build)=>Path.Combine(Root,"profiles",build+".bin");
    static string JsonProfile(string build)=>Path.Combine(Root,"profiles",build+".json");
    static string LocalProfile(string build)=>Poe1Paths.OffsetFile(build);

    public static string? LoadedPath { get; private set; }
    public static DateTime LoadedWriteTime { get; private set; }

    public static void Load(Poe1Live reader,string build)
    {
        foreach (var path in new[]{LocalProfile(build), JsonProfile(build)})
        {
            if (!Poe1Offsets.TryLoad(path, path)) continue;
            LoadedPath = path;
            LoadedWriteTime = File.GetLastWriteTimeUtc(path);
            if (Poe1Offsets.Tree != 0 || Poe1Offsets.Dimensions != 0 || Poe1Offsets.Grid != 0)
                reader.Preferred = new(Poe1Offsets.Tree, Poe1Offsets.Dimensions, Poe1Offsets.Grid);
            return;
        }
        if(!File.Exists(BinProfile(build))) return;
        try
        {
            using var stream=new BinaryReader(File.OpenRead(BinProfile(build)));
            if(stream.ReadInt32()==1) reader.Preferred=new(stream.ReadInt32(),stream.ReadInt32(),stream.ReadInt32());
            LoadedPath = BinProfile(build);
            LoadedWriteTime = File.GetLastWriteTimeUtc(LoadedPath);
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) { Console.WriteLine("Profile: "+ex.Message); }
    }

    public static bool ReloadIfChanged(Poe1Live reader, string build)
    {
        string? path = File.Exists(LocalProfile(build)) ? LocalProfile(build)
            : File.Exists(JsonProfile(build)) ? JsonProfile(build) : null;
        if (path == null) return false;
        var written = File.GetLastWriteTimeUtc(path);
        if (LoadedPath == path && written <= LoadedWriteTime) return false;
        Load(reader, build);
        reader.Forget();
        return true;
    }

    public static void Failure(string reason)
    {
        var dir=Directory.CreateDirectory(Path.Combine(Root,"log"));
        File.WriteAllText(Path.Combine(dir.FullName,$"failure-{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}.json"),
            JsonSerializer.Serialize(new { installed=false, error=reason, instruction="Запустите один Steam-клиент, войдите в локацию и проверьте доступ к процессу." }));
    }

    public static int Run(Poe1Live reader,string build,int width,int height, uint moduleSize = 0)
    {
        var folder=Directory.CreateDirectory(Path.Combine(Root,"log"));
        string file=Path.Combine(folder.FullName,$"offsets-{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}.json");
        var checks=new List<object>();
        bool installed=false;
        string? error=null;
        var before=reader.Preferred;
        int samples=0;
        try
        {
            if (reader.Sample(Environment.TickCount64) == null && moduleSize > 0)
            {
                int slot = reader.DiscoverSlot(moduleSize);
                checks.Add(new { name="Module.Game.Scan", slot=slot==0?"unresolved":$"0x{slot:X}",
                    instruction=slot==0?"Не найдена единственная цепочка Game → Area. Сверьте Slot в DevTree.":"" });
                if (slot != 0) Poe1Offsets.Slot = slot;
            }
            var until=Environment.TickCount64+15000;
            Poe1Live.Frame? frame=null;
            Poe1Live.AreaOffsets previous=default;
            string? previousZone=null;
            Poe1Live? last=null;
            while(Environment.TickCount64<until && samples<3)
            {
                var probe=reader.NewProbe();
                last=probe;
                frame=probe.Sample(Environment.TickCount64);
                if(frame is { Map:not null, TreeOffset:>0, GridOffset:>0 } && frame.Objects.Count>0)
                {
                    string zone=$"{frame.Code}/{frame.InstanceId}/{frame.AreaHash}/{frame.Map.Width}/{frame.Map.Height}";
                    samples=previous==probe.Detected && previousZone==zone ? samples+1 : 1;
                    previous=probe.Detected;
                    previousZone=zone;
                }
                else samples=0;
                checks.Add(new { attempt=checks.Count+1,probe.Status,probe.Diagnostics,probe.Detected,
                    area=frame?.Code,objects=frame?.Objects.Count,frame?.InstanceId,frame?.AreaHash,
                    x=frame?.Grid.X,y=frame?.Grid.Y, consecutive=samples });
                if(samples<3) Thread.Sleep(450);
            }
            void Field(string name,int offset,bool ok,string help) =>
                checks.Add(new {name,offset=$"0x{offset:X}",status=ok?"observed":"unresolved",instruction=ok?"":help});
            const string enter="Войдите в открытую область, стойте на месте. Если повтор не помог, проверьте цепочку State → Area в DevTree.";
            Field("Module.Game",Poe1Offsets.Slot,frame!=null,enter);
            Field("Area.Player",Poe1Offsets.Character,frame!=null,enter);
            Field("Area.Entities",previous.Tree,samples>=3,enter);
            Field("Area.Dimensions",previous.Dimensions,samples>=3,enter);
            Field("Area.Grid",previous.Grid,samples>=3,enter);
            checks.Add(new {name="Identity",status=frame?.InstanceId!=null?"observed":"unresolved",
                instruction="При отсутствии ID сравните два Deep в разных экземплярах одной зоны."});
            Field("Game.Current",Poe1Offsets.Current,frame!=null,enter);
            Field("State.Area",Poe1Offsets.Area,frame!=null,enter);
            Field("Area.Info",Poe1Offsets.Info,frame!=null,enter);
            Field("Player.Component0.World",Poe1Offsets.Fields.RenderWorld,frame!=null,enter);
            Field("Player.Component10.World",Poe1Offsets.Fields.PlayerWorld,frame!=null,enter);
            Field("Life.Vitals",Poe1Offsets.Fields.LifeVitals,frame!=null,
                "Встаньте в зоне с персонажем. Сверьте Life.recordSearch в DevTree Player dump.");
            Field("Buffs.Vector",Poe1Offsets.Fields.BuffVector,frame!=null,
                "Включите ауры и фласки, затем повторите. Сверьте вектор Buffs в Player dump.");
            Field("Buff.Definition",Poe1Offsets.Fields.BuffDefinition,frame!=null,
                "Имена баффов читаются через Buff.Definition и Buff.Name.");
            Field("Buff.Name",Poe1Offsets.Fields.BuffName,true,"");
            Field("Buff.MaxTime",Poe1Offsets.Fields.BuffMaxTime,frame!=null,"");
            Field("Buff.Timer",Poe1Offsets.Fields.BuffTimer,frame!=null,"");
            Field("Buff.Count",Poe1Offsets.Fields.BuffCount,frame!=null,"");
            if(last!=null && frame!=null && width>0 && height>0)
            {
                var ui=last.ReadPanels(width,height,0,false);
                var labels=last.ReadLabels(Environment.TickCount64,width,height);
                checks.Add(new {name="UI",ui.Status,ui.FlagOffset,ui.FlagCandidates,ui.Failed,ui.Limited,
                    ui.PlayerStatus,skills=ui.Skills.Length,buffs=ui.Buffs.Length,labels=labels.Length,last.LabelStatus});
                bool buffsOk=ui.Buffs.Length>=2 && !(ui.PlayerStatus??"").Contains("неполный",StringComparison.Ordinal);
                checks.Add(new {name="Player.Buffs",offset=$"0x{Poe1Offsets.Fields.BuffVector:X}",
                    definition=$"0x{Poe1Offsets.Fields.BuffDefinition:X}",buffName=$"0x{Poe1Offsets.Fields.BuffName:X}",
                    status=buffsOk?"observed":"unresolved",count=ui.Buffs.Length,ui.PlayerStatus,
                    instruction=buffsOk?"":"Включите ауры, чтобы на персонаже было несколько баффов, и повторите."});
                checks.Add(new {name="Player.Vitals",offset=$"0x{Poe1Offsets.Fields.LifeVitals:X}",
                    status=ui.Vitals?.Life!=null?"observed":"unresolved",
                    life=ui.Vitals?.Life,mana=ui.Vitals?.Mana,shield=ui.Vitals?.Shield,ui.Vitals?.Status,
                    instruction=ui.Vitals?.Life!=null?"":"Проверьте компонент Life и запись здоровья."});
                bool flasksOk=ui.Flasks is { Length: >0 };
                checks.Add(new {name="Player.Flasks",stateData=$"0x{Poe1Offsets.Fields.StateData:X}",
                    server=$"0x{Poe1Offsets.Fields.IngameServerData:X}",inventories=$"0x{Poe1Offsets.Fields.ServerInventories:X}",
                    items=$"0x{Poe1Offsets.Fields.InventoryItems:X}",charges=$"0x{Poe1Offsets.Fields.FlaskCharges:X}",
                    status=flasksOk?"observed":"unresolved",count=ui.Flasks?.Length??0,ui.FlaskStatus,
                    instruction=flasksOk?"":"Наденьте фласки на пояс и повторите. Нужен серверный инвентарь Flask1."});
                Field("State.InGameUi",Poe1Offsets.Ui.InGameUi,ui.Nodes.Length>0,"Сверьте корень интерфейса через FullDump.");
                Field("Ui.Text",Poe1Offsets.Ui.Text,ui.Nodes.Length>0,"Сверьте текст элемента UI. Сейчас живые подписи читаются с Ui.Text.");
                Field("Ui.Flags",Poe1Offsets.Ui.Flags,ui.Nodes.Length>0,"Сверьте флаги видимости элемента.");
                var watch=last.ReadFivewayWatch(frame,width,height,false);
                bool fivewayZone=frame.Name.Contains("Timeless",StringComparison.OrdinalIgnoreCase) ||
                    frame.Name.Contains("Legion",StringComparison.OrdinalIgnoreCase);
                checks.Add(new {name="Fiveway.Timer",panelIndex=Poe1Offsets.Fiveway.PanelIndex,
                    timerPath=Poe1Offsets.Fiveway.TimerPath,idlePath=Poe1Offsets.Fiveway.IdlePath,
                    text=$"0x{Poe1Offsets.Ui.Text:X}",timer=watch.Timer,
                    status=!fivewayZone?"notChecked":watch.Timer!=null?"observed":"unresolved",
                    instruction=fivewayZone && watch.Timer==null
                        ?"В Domain of Timeless Conflict таймер не прочитан. Обновите Fiveway.PanelIndex, Fiveway.TimerPath и Ui.Text."
                        :""});
                Field("Ui.Ground",Poe1Offsets.Ui.Ground,labels.Length>0,"Покажите надписи у предмета, повторите проверку.");
                foreach(var (name,offset) in new (string,int)[]{
                    ("Inventory",Poe1Offsets.Ui.Inventory),("Stash",Poe1Offsets.Ui.Stash),
                    ("Guild Stash",Poe1Offsets.Ui.GuildStash),("Skills",Poe1Offsets.Ui.SkillBar),
                    ("NPC",Poe1Offsets.Ui.NpcDialog),("Rewards",Poe1Offsets.Ui.Rewards),
                    ("League",Poe1Offsets.Ui.League),("Waypoint",Poe1Offsets.Ui.World),
                    ("Atlas",Poe1Offsets.Ui.Atlas)})
                {
                    var root=ui.Nodes.FirstOrDefault(n=>n.Kind=="panel" && n.Panel==name);
                    checks.Add(new {name,offset=$"0x{offset:X}",status=root==null?"unresolved":root.IsVisible==true?"visible":"notConfirmed",
                        items=ui.Nodes.Count(n=>n.Panel==name && n.Item!=null),
                        instruction=root?.IsVisible==true?"":"Откройте "+name+" и повторите. При расхождении сохраните VisibleDump."});
                }
                int mods = ui.Nodes.Count(n=>n.Item?.Properties?.Affixes.Length>0);
                checks.Add(new {name="Mods", status=mods>0?"observed":"notChecked", items=mods,
                    instruction=mods>0?"":"Откройте рюкзак с предметами и повторите."});
            }
            else checks.Add(new {name="UI",status="unavailable",instruction="Восстановите окно игры и войдите в зону."});
            if(samples==3)
            {
                Poe1Offsets.Tree = previous.Tree;
                Poe1Offsets.Dimensions = previous.Dimensions;
                Poe1Offsets.Grid = previous.Grid;
                var profile = Poe1Offsets.Capture(build);
                Poe1Offsets.Save(JsonProfile(build), profile);
                Poe1Offsets.Save(LocalProfile(build), profile);
                string target=BinProfile(build);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                string tmp=target+"."+Guid.NewGuid()+".tmp";
                using(var writer=new BinaryWriter(File.Create(tmp)))
                {
                    writer.Write(1); writer.Write(previous.Tree); writer.Write(previous.Dimensions); writer.Write(previous.Grid);
                }
                if(File.Exists(target)) File.Replace(tmp,target,target+".bak");
                else File.Move(tmp,target);
                installed=true;
                LoadedPath = LocalProfile(build);
                LoadedWriteTime = File.GetLastWriteTimeUtc(LoadedPath);
            }
        }
        catch(Exception ex) { error=ex.ToString(); }
        File.WriteAllText(file,JsonSerializer.Serialize(new {build,before,installed,error,offsets=Poe1Offsets.Capture(build),checks},new JsonSerializerOptions {WriteIndented=true}));
        Console.WriteLine($"Профиль оффсетов обновлён: {installed} | {file}");
        foreach(var check in checks)
        {
            var row=JsonSerializer.SerializeToElement(check);
            if(row.TryGetProperty("instruction",out var message) && !string.IsNullOrEmpty(message.GetString()))
                Console.WriteLine($"{row.GetProperty("name")} · {message.GetString()}");
        }
        if(!installed) Console.WriteLine(error??"Войдите в локацию и повторите проверку. См. instruction в отчёте.");
        return installed?0:1;
    }
}
