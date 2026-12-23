namespace POE2Radar.Overlay.Platform.Plugins;

internal sealed class ReviveHelper : IJob
{
    public string Status { get; private set; } = "Воскрешение";
    readonly ReviveClick revive = new();

    public bool Step(Context c)
    {
        if (revive.Try(c, text => Status = text)) return false;
        Status = "Воскрешение · ожидание кнопки";
        return false;
    }
}
