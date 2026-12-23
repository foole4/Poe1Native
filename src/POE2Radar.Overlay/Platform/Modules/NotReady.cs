namespace POE2Radar.Overlay.Platform.Modules;

internal sealed class NotReady(string title, string reason) : IJob
{
    public string Status { get; } = title + " · " + reason;
    public bool Step(Context context) => true;
}
