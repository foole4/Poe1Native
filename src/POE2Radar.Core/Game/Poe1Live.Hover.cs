using Ui = POE2Radar.Core.Game.Poe1Offsets.Ui;
using XY = System.Numerics.Vector2;

namespace POE2Radar.Core.Game;

public sealed partial class Poe1Live
{
    public sealed record HoverHit(string Address, string Parent, float X, float Y, float Width, float Height, int Depth);

    // Deepest visible UI box under the cursor. Used only by DevTree highlight.
    public HoverHit? HoverUi(int width, int height, float x, float y)
    {
        if (width <= 0 || height <= 0) return null;
        var state = LabelState;
        EnsureUiLayout(state);
        var root = Ptr(state + Ui.InGameUi);
        if (state == 0 || root == 0) return null;
        var ground = Ptr(root + Ui.Ground);
        long span = ground == 0 ? 0 : Ptr(ground + Ui.Children + 8) - Ptr(ground + Ui.Children);
        int stride = span is 16 or 32 or 48 or 64 ? (int)span / 2 : 8;
        var hover = Ptr(state + Ui.Hover);
        if (hover != 0 && BoxOf(hover, width, height, out var hx, out var hy, out var hw, out var hh) &&
            Contains(hx, hy, hw, hh, x, y))
            return DeepHit(hover, width, height, x, y, stride, 0);

        HoverHit? best = null;
        Walk(root, width, height, x, y, stride, 0, ref best);
        return best;
    }

    HoverHit DeepHit(nint start, int width, int height, float x, float y, int stride, int depth)
    {
        var current = start;
        int budget = 800;
        for (int i = 0; i < 16 && budget > 0; i++)
        {
            var kids = ChildrenOf(current, Ui.Children, stride, 4096);
            if (kids == null) break;
            nint hit = 0;
            for (int k = kids.Length - 1; k >= 0 && budget > 0; k--)
            {
                budget--;
                if (!AddressOk(kids[k])) continue;
                if (BoxOf(kids[k], width, height, out var bx, out var by, out var bw, out var bh) &&
                    Contains(bx, by, bw, bh, x, y))
                { hit = kids[k]; break; }
            }
            if (hit == 0 || hit == current) break;
            current = hit;
            depth++;
        }
        BoxOf(current, width, height, out var px, out var py, out var pw, out var ph);
        return new(Hex(current), Hex(Ptr(current + Ui.Parent)), px, py, pw, ph, depth);
    }

    void Walk(nint parent, int width, int height, float x, float y, int stride, int depth, ref HoverHit? best)
    {
        if (depth > 22) return;
        var kids = ChildrenOf(parent, Ui.Children, stride, 4096);
        if (kids == null) return;
        foreach (var child in kids)
        {
            if (!AddressOk(child) || Ptr(child + Ui.Parent) != parent) continue;
            if (!BoxOf(child, width, height, out var bx, out var by, out var bw, out var bh)) continue;
            if (!Contains(bx, by, bw, bh, x, y)) continue;
            if (best == null || depth + 1 > best.Depth ||
                depth + 1 == best.Depth && bw * bh < best.Width * best.Height)
                best = new(Hex(child), Hex(parent), bx, by, bw, bh, depth + 1);
            Walk(child, width, height, x, y, stride, depth + 1, ref best);
        }
    }

    bool BoxOf(nint element, int width, int height, out float x, out float y, out float w, out float h)
    {
        x = y = w = h = 0;
        if (TryBox(element, width, height, 0xB8, out var pos, out var size, panels: true) ||
            TryBox(element, width, height, 0x148, out pos, out size, panels: true) ||
            TryBox(element, width, height, 0x140, out pos, out size, panels: true))
        {
            x = pos.X; y = pos.Y; w = size.X; h = size.Y;
            return w >= 2 && h >= 2;
        }
        return false;
    }

    static bool Contains(float x, float y, float w, float h, float px, float py) =>
        px >= x && py >= y && px < x + w && py < y + h;
}
