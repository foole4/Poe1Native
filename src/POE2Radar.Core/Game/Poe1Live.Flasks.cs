namespace POE2Radar.Core.Game;

public sealed partial class Poe1Live
{
    public sealed record PlayerFlask(int Slot, string Name, string Path, int? Charges, int? PerUse, int? Max);

    PlayerFlask[] PlayerFlasks(nint player, out string status)
    {
        status = "фласки не подтверждены";
        var data = FindIngameData(player);
        if (data == 0)
        {
            status = "фласки · IngameData не найден";
            return [];
        }
        var server = FindServerData(data);
        if (server == 0)
        {
            status = "фласки · ServerData не найден";
            return [];
        }
        var inventory = FindFlaskInventory(server);
        if (inventory == 0)
        {
            status = "фласки · пояс не найден";
            return [];
        }
        var items = ReadFlaskItems(inventory);
        if (items.Length == 0)
        {
            status = "фласки · предметы не прочитаны";
            return [];
        }
        status = "фласки " + items.Length + "/5";
        return items;
    }

    nint FindIngameData(nint player)
    {
        var state = LabelState;
        if (state == 0 || player == 0) return 0;
        if (Poe1Offsets.Fields.StateData > 0 && Poe1Offsets.Fields.IngameLocalPlayer > 0)
        {
            var saved = Ptr(state + Poe1Offsets.Fields.StateData);
            if (Ptr(saved + Poe1Offsets.Fields.IngameLocalPlayer) == player && FindServerData(saved) != 0) return saved;
        }
        for (int off = 0x8; off <= 0x400; off += 8)
        {
            var data = Ptr(state + off);
            if (!AddressOk(data) || data == state || data == zone.Area) continue;
            for (int playerOff = 0x20; playerOff <= 0x200; playerOff += 8)
            {
                if (Ptr(data + playerOff) != player) continue;
                if (FindServerData(data) == 0) continue;
                Poe1Offsets.Fields.StateData = off;
                Poe1Offsets.Fields.IngameLocalPlayer = playerOff;
                return data;
            }
        }
        return 0;
    }

    nint FindServerData(nint data)
    {
        if (Poe1Offsets.Fields.IngameServerData > 0 && Poe1Offsets.Fields.ServerBacklink > 0)
        {
            var saved = Ptr(data + Poe1Offsets.Fields.IngameServerData);
            if (Ptr(saved + Poe1Offsets.Fields.ServerBacklink) == data) return saved;
        }
        for (int off = 0x8; off <= 0x200; off += 8)
        {
            var server = Ptr(data + off);
            if (!AddressOk(server) || server == data) continue;
            for (int back = 0; back <= 0x20; back += 8)
            {
                if (Ptr(server + back) != data) continue;
                Poe1Offsets.Fields.IngameServerData = off;
                Poe1Offsets.Fields.ServerBacklink = back;
                return server;
            }
        }
        return 0;
    }

    nint FindFlaskInventory(nint server)
    {
        int start = Poe1Offsets.Fields.ServerInventories > 0 ? Poe1Offsets.Fields.ServerInventories : 0x120;
        int end = Poe1Offsets.Fields.ServerInventories > 0 ? Poe1Offsets.Fields.ServerInventories : 0x1C0;
        for (int off = start; off <= end; off += 8)
        {
            foreach (int stride in new[] { 8, 16 })
            {
                var rows = ChildrenOf(server, off, stride, 128);
                if (rows == null || rows.Length == 0) continue;
                foreach (var row in rows)
                {
                    var inventory = FlaskInventoryFrom(row);
                    if (inventory == 0) inventory = FlaskInventoryFrom(Ptr(row));
                    if (inventory == 0) continue;
                    Poe1Offsets.Fields.ServerInventories = off;
                    return inventory;
                }
            }
            if (Poe1Offsets.Fields.ServerInventories > 0) break;
        }
        if (Poe1Offsets.Fields.ServerInventories > 0)
        {
            Poe1Offsets.Fields.ServerInventories = 0;
            return FindFlaskInventory(server);
        }
        return 0;
    }

    nint FlaskInventoryFrom(nint holder)
    {
        if (!AddressOk(holder)) return 0;
        if (LooksLikeFlaskInventory(holder)) return holder;
        for (int off = 0; off <= 0x40; off += 8)
        {
            var inventory = Ptr(holder + off);
            if (LooksLikeFlaskInventory(inventory)) return inventory;
        }
        return 0;
    }

    bool LooksLikeFlaskInventory(nint inventory)
    {
        if (!AddressOk(inventory)) return false;
        return ReadFlaskItems(inventory).Length > 0;
    }

    PlayerFlask[] ReadFlaskItems(nint inventory)
    {
        var found = new List<PlayerFlask>();
        int itemsOff = Poe1Offsets.Fields.InventoryItems > 0 ? Poe1Offsets.Fields.InventoryItems : 0x28;
        int countOff = Poe1Offsets.Fields.InventoryItemCount > 0 ? Poe1Offsets.Fields.InventoryItemCount : 0x30;
        int count = Value<int>(inventory + countOff);
        var rows = ChildrenOf(inventory, itemsOff, 8, 32) ?? ChildrenOf(inventory, itemsOff, 16, 32);
        if (rows == null || rows.Length == 0)
        {
            for (int off = 0x10; off <= 0x50 && found.Count == 0; off += 8)
            {
                rows = ChildrenOf(inventory, off, 8, 32) ?? ChildrenOf(inventory, off, 16, 32);
                if (rows == null) continue;
                CollectFlasks(rows, found);
                if (found.Count > 0)
                {
                    Poe1Offsets.Fields.InventoryItems = off;
                    Poe1Offsets.Fields.InventoryItemCount = countOff;
                }
            }
            return found.ToArray();
        }
        CollectFlasks(rows, found);
        if (found.Count > 0)
        {
            Poe1Offsets.Fields.InventoryItems = itemsOff;
            if (count is > 0 and <= 16) Poe1Offsets.Fields.InventoryItemCount = countOff;
        }
        return found.ToArray();
    }

    void CollectFlasks(nint[] rows, List<PlayerFlask> found)
    {
        int slot = 0;
        foreach (var row in rows)
        {
            var item = FlaskEntity(row);
            if (item == 0) continue;
            var path = Metadata(item);
            if (!path.StartsWith("Metadata/Items/Flasks/", StringComparison.OrdinalIgnoreCase)) continue;
            slot++;
            var charges = ReadFlaskCharges(item);
            found.Add(new(slot, path.Split('/').Last(), path, charges.Charges, charges.PerUse, charges.Max));
            if (found.Count >= 5) return;
        }
    }

    nint FlaskEntity(nint row)
    {
        if (!AddressOk(row)) return 0;
        if (Metadata(row).StartsWith("Metadata/Items/", StringComparison.Ordinal)) return row;
        int saved = Poe1Offsets.Fields.InventorySlotItem;
        if (saved > 0)
        {
            var item = Ptr(row + saved);
            if (Metadata(item).StartsWith("Metadata/Items/", StringComparison.Ordinal)) return item;
        }
        for (int off = 0; off <= 0x28; off += 8)
        {
            var item = Ptr(row + off);
            if (!Metadata(item).StartsWith("Metadata/Items/", StringComparison.Ordinal)) continue;
            Poe1Offsets.Fields.InventorySlotItem = off;
            return item;
        }
        return 0;
    }

    (int? Charges, int? PerUse, int? Max) ReadFlaskCharges(nint item)
    {
        var charges = Owned(item, "Charges\0"u8);
        if (charges == 0) return default;
        if (Poe1Offsets.Fields.FlaskMax > 0 && Poe1Offsets.Fields.FlaskPerUse > 0 && Poe1Offsets.Fields.FlaskCharges > 0)
        {
            int num = Value<int>(charges + Poe1Offsets.Fields.FlaskCharges);
            int per = Value<int>(charges + Poe1Offsets.Fields.FlaskPerUse);
            int max = Value<int>(charges + Poe1Offsets.Fields.FlaskMax);
            if (ValidCharges(num, per, max)) return (num, per, max);
        }
        for (int off = 0x10; off <= 0x40; off += 4)
        {
            int num = Value<int>(charges + off), per = Value<int>(charges + off + 4), max = Value<int>(charges + off + 8);
            if (!ValidCharges(num, per, max)) continue;
            Poe1Offsets.Fields.FlaskCharges = off;
            Poe1Offsets.Fields.FlaskPerUse = off + 4;
            Poe1Offsets.Fields.FlaskMax = off + 8;
            return (num, per, max);
        }
        return default;
    }

    static bool ValidCharges(int num, int per, int max) =>
        per is > 0 and <= 200 && max >= per && max <= 300 && num >= 0 && num <= max;
}
