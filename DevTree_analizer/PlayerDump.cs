using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ExileCore.PoEMemory;
using ExileCore.PoEMemory.Components;
using ExileCore.PoEMemory.MemoryObjects;
using ExileCore.Shared.Enums;

namespace DevTree;

public partial class DevPlugin
{
    private object CapturePlayer()
    {
        var started = DateTimeOffset.UtcNow;
        var state = GameController.IngameState;
        var ui = state?.IngameUi;
        var player = GameController.Player;
        if (ui == null || ui.Address == 0 || player == null || player.Address == 0)
            throw new InvalidOperationException("Load a character first.");
        var server = state.Data.ServerData;
        bool hidden = Settings.HideAddresses;
        var errors = new List<string>();
        var ids = new Dictionary<long,string>();
        string Id(long address)
        {
            if (address == 0) return null;
            if (!hidden) return $"0x{address:X}";
            if (!ids.TryGetValue(address, out var key)) ids[address] = key = "ref-" + (ids.Count + 1);
            return key;
        }
        object Safe(string key, Func<object> read)
        {
            try { return read(); }
            catch (Exception ex)
            {
                if (errors.Count < 80) errors.Add(key + ": " + ex.GetType().Name);
                return null;
            }
        }
        object Scalars(object obj, int limit = 80)
        {
            if (obj == null) return null;
            var row = new Dictionary<string,object>();
            if (obj is RemoteMemoryObject remote) row["address"] = Id(remote.Address);
            row["type"] = obj.GetType().FullName;
            int n = 0;
            foreach (var prop in obj.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public))
            {
                if (n >= limit) break;
                if (!prop.CanRead || prop.GetIndexParameters().Length != 0) continue;
                var t = Nullable.GetUnderlyingType(prop.PropertyType) ?? prop.PropertyType;
                if (t != typeof(string) && !t.IsPrimitive && !t.IsEnum) continue;
                row[prop.Name] = Safe(prop.Name, () => {
                    var value = prop.GetValue(obj);
                    if (value is float f && !float.IsFinite(f) || value is double d && !double.IsFinite(d)) return null;
                    return value is Enum ? value.ToString() : value;
                });
                n++;
            }
            return row;
        }
        object Component(string name)
        {
            return Safe(name, () => {
                var type = typeof(Buffs).Assembly.GetType("ExileCore.PoEMemory.Components." + name)
                    ?? AppDomain.CurrentDomain.GetAssemblies()
                        .Select(a => a.GetType("ExileCore.PoEMemory.Components." + name))
                        .FirstOrDefault(t => t != null);
                if (type == null) return null;
                var method = typeof(Entity).GetMethods(BindingFlags.Instance | BindingFlags.Public)
                    .FirstOrDefault(m => m.Name == "GetComponent" && m.IsGenericMethodDefinition && m.GetParameters().Length == 0);
                if (method == null) return null;
                return Scalars(method.MakeGenericMethod(type).Invoke(player, null));
            });
        }
        object ComponentObject(Entity entity, string name)
        {
            var type = typeof(Buffs).Assembly.GetType("ExileCore.PoEMemory.Components." + name)
                ?? AppDomain.CurrentDomain.GetAssemblies()
                    .Select(a => a.GetType("ExileCore.PoEMemory.Components." + name))
                    .FirstOrDefault(t => t != null);
            if (type == null) return null;
            var method = typeof(Entity).GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .FirstOrDefault(m => m.Name == "GetComponent" && m.IsGenericMethodDefinition && m.GetParameters().Length == 0);
            return method?.MakeGenericMethod(type).Invoke(entity, null);
        }
        object FlaskItem(Entity e)
        {
            if (e == null || e.Address == 0) return null;
            return new {
                address = Id(e.Address), path = e.Path,
                name = Safe("Base", () => e.GetComponent<Base>()?.Name),
                charges = Safe("Charges", () => Scalars(ComponentObject(e, "Charges"))),
                mods = Safe("Mods", () => Scalars(e.GetComponent<Mods>(), 24))
            };
        }
        var life = Safe("Life", () => ComponentObject(player, "Life"));
        var buffs = Safe("Buffs", () => player.GetComponent<Buffs>());
        var actor = Safe("Actor", () => player.GetComponent<Actor>());
        var flaskGrid = Safe("FlaskGrid", () => ui.InventoryPanel?[InventoryIndex.Flask]);
        var result = new {
            schema = "poe1-player/1", started, hidden,
            player = Id(player.Address), path = player.Path,
            grid = Safe("Grid", () => new { x = player.GridPosNum.X, y = player.GridPosNum.Y }),
            entity = Scalars(player, 60),
            components = Safe("Components", () => {
                object source = player.GetType().GetProperty("Components")?.GetValue(player)
                    ?? player.GetType().GetProperty("CacheComp")?.GetValue(player);
                if (source is IDictionary dict)
                    return dict.Keys.Cast<object>().Select(k => k?.ToString()).Where(s => s != null).OrderBy(s => s).ToArray();
                if (source is IEnumerable list)
                    return list.Cast<object>().Select(item => item?.GetType().Name).Where(s => s != null).ToArray();
                return null;
            }),
            life = Scalars(life),
            buffsComponent = Scalars(buffs),
            buffs = Safe("BuffsList", () => {
                var list = player.GetComponent<Buffs>()?.BuffsList;
                return list == null ? null : list.Take(256).Select(b => Scalars(b, 40)).ToArray();
            }),
            actor = Scalars(actor),
            skills = Safe("ActorSkills", () => {
                var list = player.GetComponent<Actor>()?.ActorSkills;
                return list == null ? null : list.Take(256).Select(s => Scalars(s, 30)).ToArray();
            }),
            known = new {
                life = Component("Life"),
                buffs = Component("Buffs"),
                actor = Component("Actor"),
                stats = Component("Stats"),
                player = Component("Player"),
                positioned = Component("Positioned"),
                render = Component("Render"),
                pathfinding = Component("Pathfinding"),
                magic = Component("ObjectMagicProperties")
            },
            flasks = Safe("Flasks", () => {
                var inv = ui.InventoryPanel?[InventoryIndex.Flask];
                if (inv == null) return null;
                return new {
                    grid = Scalars(inv, 20),
                    items = inv.VisibleInventoryItems?.Take(16).Select(c => new {
                        cell = Scalars(c, 16),
                        item = FlaskItem(c.Item)
                    }).ToArray()
                };
            }),
            flaskInventories = Safe("FlaskInventories", () => server.PlayerInventories?
                .Where(h => h?.Inventory != null &&
                    (h.Inventory.InventSlot.ToString().IndexOf("Flask", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     h.Inventory.InventType.ToString().IndexOf("Flask", StringComparison.OrdinalIgnoreCase) >= 0))
                .Take(8)
                .Select(h => new {
                    holder = Scalars(h, 12),
                    inventory = Scalars(h.Inventory, 16),
                    items = h.Inventory.Items?.Take(16).Select(FlaskItem).ToArray()
                }).ToArray()),
            flaskUi = Safe("FlaskUi", () => {
                var rows = new List<object>();
                foreach (var prop in ui.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public))
                {
                    if (prop.Name.IndexOf("Flask", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    if (!typeof(Element).IsAssignableFrom(prop.PropertyType)) continue;
                    var el = prop.GetValue(ui) as Element;
                    if (el == null || el.Address == 0) continue;
                    rows.Add(new {
                        name = prop.Name, address = Id(el.Address), visible = el.IsVisible,
                        children = el.Children?.Take(16).Select((child, i) => new {
                            index = i, address = Id(child.Address), visible = child.IsVisible,
                            text = child.TextNoTags, childCount = child.ChildCount
                        }).ToArray()
                    });
                }
                return rows;
            }),
            flaskGridPresent = flaskGrid != null,
            errors, finished = DateTimeOffset.UtcNow
        };
        if (GameController.Player?.Address != player.Address)
            throw new InvalidOperationException("Character changed during capture.");
        return result;
    }
}
