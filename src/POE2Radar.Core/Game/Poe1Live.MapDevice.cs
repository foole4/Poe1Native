using Ui = POE2Radar.Core.Game.Poe1Offsets.Ui;

namespace POE2Radar.Core.Game;

public sealed partial class Poe1Live
{
    public sealed record MapDeviceView(
        bool AtlasOpen, PanelNode? Window, PanelNode? Slot, PanelNode? Activate, PanelNode? Overlay,
        PanelNode? MapItem, string? NodeName, bool MapPlaced, bool ActivateReady);

    public static MapDeviceView MapDevice(PanelSnapshot snapshot, string atlasNode)
    {
        var atlas = snapshot.Nodes.Where(n => n.Panel == "Atlas").ToArray();
        bool open = atlas.Any(n => n.Kind == "panel" && n.IsVisible == true);
        if (!open) return new(false, null, null, null, null, null, null, false, false);

        float k = snapshot.Height / 1080f;
        var visible = atlas.Where(n => n.IsVisible != false).ToArray();
        var label = visible.FirstOrDefault(n => IsActivateText(n.Text) && !OnCanvas(n.Path));
        var activate = ButtonOf(atlas, label, k) ?? FindActivate(visible, atlas, k);
        var window = WindowOf(atlas, activate, k);
        if (window != null && activate == null)
            activate = Child(atlas, window.Path, Ui.MapDeviceActivate) ?? FindActivate(visible, atlas, k, window);
        if (activate != null && window == null)
            window = Parent(atlas, activate) ?? WindowOf(atlas, activate, k) ?? FindWindow(visible, k);
        // Size-only 358×298 matches are not the insertion dialog. Require Activate.
        if (activate == null || window == null)
            return new(true, null, null, null, null, null, null, false, false);

        var overlay = activate == null ? null :
            Child(atlas, activate.Path, "1") ??
            (window == null ? null : Child(atlas, window.Path, Ui.MapDeviceActivateOverlay));
        var slot = window == null ? null :
            FindSlot(visible, window, k) ?? Child(atlas, window.Path, Ui.MapDeviceSlot);
        var item = window == null ? null :
            atlas.FirstOrDefault(n => Under(n.Path, window.Path) && n.IsVisible != false && n.Item != null);
        string? name = window == null ? null : NodeName(visible, window, atlasNode);
        bool overlayGrey = overlay != null && overlay.IsVisible == true;
        bool overlayHidden = overlay != null && overlay.IsVisible == false;
        bool placed = item != null || activate?.IsActive == true || overlayHidden;
        bool ready = activate != null && activate.IsVisible != false && !overlayGrey &&
            (placed || overlayHidden || activate.IsActive == true || item != null);
        return new(true, window, slot, activate, overlay, item, name, placed, ready);
    }

    static bool OnCanvas(string path) => path == "0" || path.StartsWith("0/", StringComparison.Ordinal);

    static bool Under(string path, string root) =>
        path == root || path.StartsWith(root + "/", StringComparison.Ordinal);

    static bool IsActivateText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        var value = text.Trim();
        return value.Equals("activate", StringComparison.OrdinalIgnoreCase) ||
            value.Equals("активировать", StringComparison.OrdinalIgnoreCase) ||
            value.Contains("Activate", StringComparison.OrdinalIgnoreCase) ||
            value.Contains("Активировать", StringComparison.OrdinalIgnoreCase);
    }

    static bool Near(float value, float expected, float k, float slack = 0.32f) =>
        value >= expected * k * (1 - slack) && value <= expected * k * (1 + slack);

    static bool DialogSize(PanelNode n, float k) =>
        Near(n.Width, 358.4f, k) && Near(n.Height, 298.4f, k) ||
        Near(n.Width, 319.3f, k, 0.28f) && Near(n.Height, 353.7f, k, 0.28f);

    static bool ButtonSize(PanelNode n, float k) =>
        Near(n.Width, 94.5f, k) && Near(n.Height, 39.8f, k, 0.4f);

    static PanelNode? Child(PanelNode[] nodes, string root, string tail) =>
        nodes.FirstOrDefault(n => n.Path == root + "/" + tail);

    static string? ParentPath(string path)
    {
        int slash = path.LastIndexOf('/');
        return slash < 0 ? null : path[..slash];
    }

    static PanelNode? Parent(PanelNode[] nodes, PanelNode node)
    {
        var path = ParentPath(node.Path);
        return path == null ? null : nodes.FirstOrDefault(n => n.Path == path);
    }

    static PanelNode? ButtonOf(PanelNode[] nodes, PanelNode? label, float k)
    {
        if (label == null) return null;
        var button = Parent(nodes, label);
        if (button != null && ButtonSize(button, k)) return button;
        return ButtonSize(label, k) ? label : button ?? label;
    }

    static PanelNode? FindActivate(PanelNode[] visible, PanelNode[] atlas, float k, PanelNode? window = null)
    {
        var byText = visible.Where(n => !OnCanvas(n.Path) && n.Width > 0 && n.Height > 0 &&
                (window == null || Under(n.Path, window.Path)) && ButtonSize(n, k) &&
                (IsActivateText(n.Text) || visible.Any(c => c.Path.StartsWith(n.Path + "/", StringComparison.Ordinal) &&
                    IsActivateText(c.Text))))
            .OrderBy(n => n.Width * n.Height).FirstOrDefault();
        if (byText != null) return byText;
        return visible.Where(n => !OnCanvas(n.Path) && ButtonSize(n, k) &&
                (window == null || Under(n.Path, window.Path)) &&
                Parent(atlas, n) is { } parent && DialogSize(parent, k))
            .OrderBy(n => n.Width * n.Height).FirstOrDefault();
    }

    static PanelNode? WindowOf(PanelNode[] nodes, PanelNode? activate, float k)
    {
        for (var path = activate?.Path; path != null; path = ParentPath(path))
        {
            var node = nodes.FirstOrDefault(n => n.Path == path);
            if (node != null && DialogSize(node, k)) return node;
        }
        return activate == null ? null : Parent(nodes, activate);
    }

    static PanelNode? FindWindow(PanelNode[] nodes, float k) =>
        nodes.Where(n => !OnCanvas(n.Path) && DialogSize(n, k))
            .OrderBy(n => n.Path.Count(c => c == '/')).FirstOrDefault();

    static PanelNode? FindSlot(PanelNode[] nodes, PanelNode window, float k) =>
        nodes.Where(n => Under(n.Path, window.Path) && Near(n.Width, 110f, k) && Near(n.Height, 104.6f, k, 0.4f))
            .OrderBy(n => n.Path.Count(c => c == '/')).FirstOrDefault();

    static string? NodeName(PanelNode[] nodes, PanelNode window, string atlasNode)
    {
        var named = Child(nodes, window.Path, Ui.MapDeviceNameText)?.Text?.Trim();
        if (!string.IsNullOrWhiteSpace(named)) return named;
        var underName = nodes.Where(n => Under(n.Path, window.Path + "/" + Ui.MapDeviceName) &&
            n.Text is { Length: > 1 and <= 64 }).Select(n => n.Text!.Trim()).FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(underName)) return underName;
        if (string.IsNullOrWhiteSpace(atlasNode)) return null;
        return nodes.Where(n => Under(n.Path, window.Path) && n.Text != null &&
                n.Text.Contains(atlasNode, StringComparison.OrdinalIgnoreCase))
            .Select(n => n.Text!.Trim()).FirstOrDefault()
            ?? nodes.Where(n => !OnCanvas(n.Path) && n.Text != null &&
                n.Text.Contains(atlasNode, StringComparison.OrdinalIgnoreCase))
            .Select(n => n.Text!.Trim()).FirstOrDefault();
    }
}
