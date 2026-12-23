using POE2Radar.Core.Game;

namespace POE2Radar.Overlay.Platform;

internal sealed class ReviveClick
{
    long seenAt, next;
    bool aimed;
    int clicks;

    public bool Try(Context c, Action<string> status)
    {
        var button = c.Live.ReadRevive(c.Panels.Width, c.Panels.Height, c.Panels.FlagOffset ?? 0) ?? c.Panels.Revive;
        if (button == null)
        {
            seenAt = 0;
            aimed = false;
            clicks = 0;
            return false;
        }
        float x = button.X + button.Width / 2, y = button.Y + button.Height / 2;
        if (x < 2 || y < 2 || x >= c.Panels.Width - 2 || y >= c.Panels.Height - 2)
        {
            status("Кнопка воскрешения вне окна");
            return true;
        }
        if (seenAt == 0)
        {
            seenAt = c.Now;
            aimed = false;
            clicks = 0;
            status("Воскрешение · жду кнопку");
            return true;
        }
        if (c.Now - seenAt < 450)
        {
            status("Воскрешение · жду кнопку");
            return true;
        }
        if (c.Now < next)
        {
            status(clicks == 0
                ? "Воскрешение · " + button.Text
                : "Воскрешение · жду результат · попытка " + clicks);
            return true;
        }
        if (!aimed)
        {
            c.Input.Move(x, y);
            aimed = true;
            next = c.Now + 180;
            status(clicks == 0
                ? "Воскрешение · навожу · " + button.Text
                : "Воскрешение · повтор " + (clicks + 1) + " · навожу · " + button.Text);
            return true;
        }
        clicks++;
        status(clicks == 1
            ? "Воскрешение · " + button.Text
            : "Воскрешение · повтор " + clicks + " · " + button.Text);
        c.Input.Click(x, y);
        aimed = false;
        next = c.Now + 700;
        return true;
    }
}
