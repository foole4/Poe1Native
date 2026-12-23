using Ui = POE2Radar.Core.Game.Poe1Offsets.Ui;
using XY = System.Numerics.Vector2;

namespace POE2Radar.Core.Game;

public sealed partial class Poe1Live
{
    public sealed record WavePlaque(int Wave, float X, float Y, float Width, float Height, bool Ready, string Name);

    // Ground captions drop "Wave 2/15" because '/' is rejected. The wave number lives
    // in the hover tooltip; the nameplate itself stays "Strangely Familiar Entity".
    public WavePlaque? ReadWavePlaque(int width, int height)
    {
        if (width <= 0 || height <= 0) return null;
        var state = LabelState;
        EnsureUiLayout(state);
        if (state == 0) return null;
        int stride = groundTree is { } tree ? tree.Stride : 8;
        int vector = groundTree is { } known ? known.Vector : Ui.Children;
        int parent = groundTree is { } links ? links.Parent : Ui.Parent;
        var roots = new HashSet<nint>();
        if (groundTree is { } ground)
        {
            foreach (var group in new[] { ground.Normal, ground.Hovered })
            {
                if (AddressOk(group)) roots.Add(group);
                var kids = ChildrenOf(group, ground.Vector, ground.Stride, 4096);
                if (kids == null) continue;
                foreach (var kid in kids)
                    if (AddressOk(kid)) roots.Add(kid);
            }
            var hovered = Ptr(ground.Container + Ui.HoveredLabel);
            if (AddressOk(hovered)) roots.Add(hovered);
        }
        var hover = Ptr(state + Ui.Hover);
        for (int i = 0; i < 8 && AddressOk(hover); i++)
        {
            roots.Add(hover);
            hover = Ptr(hover + parent);
        }

        int wave = 0;
        bool interact = false;
        string name = "";
        float nx = 0, ny = 0, nw = 0, nh = 0;
        float wx = 0, wy = 0, ww = 0, wh = 0;
        foreach (var root in roots)
            WalkWave(root, vector, stride, parent, width, height, 0, ref wave, ref interact, ref name, ref nx, ref ny, ref nw, ref nh, ref wx, ref wy, ref ww, ref wh);

        if (name.Length == 0 && wave == 0) return null;
        if (TextBox(nw, nh, width, height))
            return new(wave, nx, ny, nw, nh, wave > 0 && interact, "Strangely Familiar Entity");
        if (TextBox(ww, wh, width, height))
            return new(wave, wx, wy, ww, wh, wave > 0 && interact, "Wave " + wave + "/15");
        return new(wave, 0, 0, 0, 0, wave > 0 && interact, name.Length > 0 ? name : "Wave " + wave + "/15");
    }

    void WalkWave(nint node, int vector, int stride, int parent, int width, int height, int depth,
        ref int wave, ref bool interact, ref string name,
        ref float nx, ref float ny, ref float nw, ref float nh,
        ref float wx, ref float wy, ref float ww, ref float wh)
    {
        if (!AddressOk(node) || depth > 8) return;
        foreach (var text in WaveCaptions(node))
        {
            if (TryWaveNumber(text, out int found))
            {
                wave = found;
                if (WaveBox(node, width, height, out var tx, out var ty, out var tw, out var th) &&
                    TextBox(tw, th, width, height) && (ww == 0 || tw * th < ww * wh))
                {
                    wx = tx; wy = ty; ww = tw; wh = th;
                }
            }
            if (text.Contains("Interact to start the next wave", StringComparison.OrdinalIgnoreCase))
                interact = true;
            if (text.Contains("Strangely Familiar Entity", StringComparison.OrdinalIgnoreCase))
            {
                name = "Strangely Familiar Entity";
                if (WaveBox(node, width, height, out var bx, out var by, out var bw, out var bh) &&
                    TextBox(bw, bh, width, height) && (nw == 0 || bw * bh < nw * nh))
                {
                    nx = bx; ny = by; nw = bw; nh = bh;
                }
            }
        }
        var kids = ChildrenOf(node, vector, stride, 64);
        if (kids == null) return;
        foreach (var kid in kids)
            if (AddressOk(kid))
                WalkWave(kid, vector, stride, parent, width, height, depth + 1,
                    ref wave, ref interact, ref name, ref nx, ref ny, ref nw, ref nh, ref wx, ref wy, ref ww, ref wh);
    }

    // Dump 1920x1080: nameplate 227x22, Wave 1/15 86x22. Header 531x65 and hover 470x459 are not click targets.
    static bool TextBox(float w, float h, int width, int height) =>
        w >= 8 && h >= 6 && w < width * 0.25f && h < height * 0.04f;

    // Nested nameplate/tooltip positions are local. Screen box is the parent chain
    // in PoE1 UI space, then scaled like panels: height / 1600.
    bool WaveBox(nint node, int width, int height, out float x, out float y, out float w, out float h)
    {
        x = y = w = h = 0;
        if (!AddressOk(node) || width <= 0 || height <= 0) return false;
        int parentOff = groundTree is { } tree ? tree.Parent : Ui.Parent;
        int posOff = positionField >= 0 ? positionField : Ui.Position;
        int sizeOff = sizeField >= 0 ? sizeField : Ui.Size;
        float scale = unit > 0 ? unit : height / Ui.ReferenceHeight;
        if (scale <= 0 || posOff < 0 || sizeOff < 0) return false;
        var size = Value<XY>(node + sizeOff);
        if (!(size.X >= 4 && size.Y >= 4) || !float.IsFinite(size.X) || !float.IsFinite(size.Y)) return false;
        XY pos = default;
        nint current = node;
        nint uiRoot = 0;
        var state = LabelState;
        if (state != 0) uiRoot = Ptr(state + Ui.InGameUi);
        nint ground = groundTree is { } known ? known.Container : 0;
        for (int depth = 0; depth < 20 && AddressOk(current); depth++)
        {
            var local = Value<XY>(current + posOff);
            if (!float.IsFinite(local.X) || !float.IsFinite(local.Y)) return false;
            pos += local;
            var next = Ptr(current + parentOff);
            if (next == 0 || next == current || next == uiRoot || next == ground) break;
            current = next;
        }
        x = pos.X * scale;
        y = pos.Y * scale;
        w = size.X * scale;
        h = size.Y * scale;
        return w >= 6 && h >= 5 && float.IsFinite(x) && float.IsFinite(y) &&
            x + w > 0 && y + h > 0 && x < width && y < height;
    }

    IEnumerable<string> WaveCaptions(nint address)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (int offset in Ui.TextCandidates)
        {
            var text = WaveTextAt(address, offset);
            if (text != null && seen.Add(text)) yield return text;
        }
        var buffer = new byte[0x700];
        if (read(address, buffer) != buffer.Length) yield break;
        for (int off = 0x100; off + 32 <= buffer.Length; off += 8)
        {
            var text = WaveTextFrom(buffer, off);
            if (text != null && seen.Add(text)) yield return text;
        }
    }

    string? WaveTextAt(nint address, int offset)
    {
        var field = address + offset;
        long length = Value<long>(field + 16), capacity = Value<long>(field + 24);
        if (length is < 2 or > 160 || capacity < length || capacity > 4096) return null;
        var text = Text(capacity < 8 ? field : Ptr(field), (int)length).Trim();
        return text.Length == length && WaveCaption(text) ? text : null;
    }

    string? WaveTextFrom(byte[] buffer, int offset)
    {
        long length = BitConverter.ToInt64(buffer, offset + 16), capacity = BitConverter.ToInt64(buffer, offset + 24);
        if (length is < 2 or > 160 || capacity < length || capacity > 4096) return null;
        if (capacity < 8) return null;
        nint pointer = (nint)BitConverter.ToInt64(buffer, offset);
        if (pointer < 0x10000 || (long)pointer >= 0x800000000000 || (pointer & 1) != 0) return null;
        var text = Text(pointer, (int)length).Trim();
        return text.Length == length && WaveCaption(text) ? text : null;
    }

    static bool WaveCaption(string text) =>
        text.Length >= 2 && text.Any(char.IsLetter) && !text.Contains('�') &&
        !text.Contains("Metadata/") && !text.Any(c => char.IsControl(c) && c != '\n' && c != '\r');

    static bool TryWaveNumber(string text, out int wave)
    {
        wave = 0;
        int at = text.IndexOf("Wave", StringComparison.OrdinalIgnoreCase);
        if (at < 0) at = text.IndexOf("Wawe", StringComparison.OrdinalIgnoreCase);
        if (at < 0) return false;
        int i = at + 4;
        while (i < text.Length && text[i] == ' ') i++;
        int start = i;
        while (i < text.Length && char.IsDigit(text[i])) i++;
        if (i == start || i >= text.Length || text[i] != '/') return false;
        if (!int.TryParse(text[start..i], out wave) || wave is < 1 or > 15) return false;
        i++;
        while (i < text.Length && text[i] == ' ') i++;
        return i + 1 < text.Length && text[i] == '1' && text[i + 1] == '5';
    }
}
