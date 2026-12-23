using System.Runtime.InteropServices;

namespace POE2Radar.Research;

// Click-through overlay highlights the hovered UI box. RMB is swallowed and
// remembered as client coordinates. Memory is never read on this thread.
internal sealed class Poe1ClickInspector : IDisposable
{
    const int WhMouseLl = 14, WmRDown = 0x204, WmRUp = 0x205;
    const int GwlExstyle = -20, WsExTransparent = 0x20, WsExLayered = 0x80000;
    const int WsExNoActivate = 0x8000000, WsExToolWindow = 0x80;
    const uint SwpNoActivate = 0x10, SwpShowWindow = 0x40;
    static readonly nint HwndTopmost = -1;

    delegate nint Hook(int code, nint message, nint data);
    [StructLayout(LayoutKind.Sequential)] struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll", SetLastError = true)] static extern nint SetWindowsHookExW(int type, Hook callback, nint module, uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(nint handle);
    [DllImport("user32.dll")] static extern nint CallNextHookEx(nint handle, int code, nint message, nint data);
    [DllImport("user32.dll")] static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool ScreenToClient(nint hwnd, ref Point point);
    [DllImport("user32.dll")] static extern bool ClientToScreen(nint hwnd, ref Point point);
    [DllImport("user32.dll")] static extern bool GetClientRect(nint hwnd, out Rect rect);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] static extern int GetWindowLong(nint hwnd, int index);
    [DllImport("user32.dll")] static extern int SetWindowLong(nint hwnd, int index, int value);
    [DllImport("user32.dll")] static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int cx, int cy, uint flags);

    internal sealed record Click(int Seq, int X, int Y, int Width, int Height, DateTimeOffset Utc);
    internal sealed record Hover(float X, float Y, float Width, float Height, string Address);

    readonly Thread thread;
    readonly nint window;
    readonly object gate = new();
    readonly ManualResetEventSlim ready = new(false);
    long deadline;
    bool down;
    int sequence;
    Click? pending;
    Click? last;
    object? snapshot;
    Hover? hover;
    volatile string fault = "";
    volatile bool installed;
    Form? form;
    ApplicationContext? context;
    Hook? callback;
    bool Armed => Environment.TickCount64 < Interlocked.Read(ref deadline);
    internal bool IsArmed => Armed;

    internal Poe1ClickInspector(nint hwnd)
    {
        window = hwnd;
        thread = new Thread(Pump) { IsBackground = true, Name = "PoE1 DevTree inspector" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Wait(4000);
    }

    internal object State(string? command, int after)
    {
        if (command is "on" or "off")
        {
            fault = "";
            Interlocked.Exchange(ref deadline, command == "on" ? Environment.TickCount64 + 60000 : 0);
        }
        lock (gate)
            return new { armed = Armed, installed, fault, last, hover, snapshot = last?.Seq > after ? snapshot : null };
    }

    internal void SetHover(Hover? next)
    {
        lock (gate) hover = next;
        var ui = form;
        if (ui is { IsHandleCreated: true })
            try { ui.BeginInvoke(ui.Invalidate); } catch (InvalidOperationException) { }
    }

    internal void CapturePending(Func<object> capture)
    {
        Click? point;
        lock (gate) { point = pending; pending = null; }
        if (point == null) return;
        object? data = null;
        try { data = capture(); }
        catch (Exception ex) { fault = ex.Message; }
        lock (gate) { last = point; snapshot = data; }
    }

    nint Mouse(int code, nint message, nint data)
    {
        if (code >= 0 && (message == WmRDown || message == WmRUp) && (Marshal.ReadInt32(data, 12) & 1) == 0)
        {
            if (message == WmRUp && down) { down = false; return 1; }
            if (message == WmRDown && Armed && window != 0 && GetForegroundWindow() == window)
            {
                var p = Marshal.PtrToStructure<Point>(data);
                if (ScreenToClient(window, ref p) && GetClientRect(window, out var r) &&
                    p.X >= 0 && p.Y >= 0 && p.X < r.Right && p.Y < r.Bottom)
                {
                    lock (gate) pending = new Click(++sequence, p.X, p.Y, r.Right, r.Bottom, DateTimeOffset.UtcNow);
                    down = true;
                    return 1;
                }
            }
        }
        return CallNextHookEx(0, code, message, data);
    }

    void Pump()
    {
        context = new ApplicationContext();
        form = new OverlayForm(() => { lock (gate) return hover; });
        form.CreateControl();
        Style(form);
        callback = Mouse;
        nint hook = 0;
        var timer = new System.Windows.Forms.Timer { Interval = 40 };
        timer.Tick += (_, _) =>
        {
            if (Armed && GetAsyncKeyState(0x1B) < 0) Interlocked.Exchange(ref deadline, 0);
            if (Armed && hook == 0 && callback != null)
            {
                hook = SetWindowsHookExW(WhMouseLl, callback, 0, 0);
                installed = hook != 0;
                if (!installed)
                {
                    fault = "Не удалось включить инспектор, Win32 " + Marshal.GetLastWin32Error();
                    Interlocked.Exchange(ref deadline, 0);
                }
            }
            if (hook != 0 && !Armed && !down)
            {
                UnhookWindowsHookEx(hook);
                installed = false;
                hook = 0;
                SetHover(null);
            }
            Track(form, Armed);
        };
        timer.Start();
        ready.Set();
        Application.Run(context);
        timer.Stop();
        timer.Dispose();
        if (hook != 0) UnhookWindowsHookEx(hook);
        form.Dispose();
    }

    void Track(Form ui, bool armed)
    {
        if (!armed || window == 0 || GetForegroundWindow() != window || !GetClientRect(window, out var client) ||
            client.Right < 50 || client.Bottom < 50)
        {
            if (ui.Visible) ui.Hide();
            return;
        }
        var origin = new Point();
        if (!ClientToScreen(window, ref origin)) return;
        if (!ui.Visible)
        {
            Style(ui);
            ui.Show();
        }
        SetWindowPos(ui.Handle, HwndTopmost, origin.X, origin.Y, client.Right, client.Bottom, SwpNoActivate | SwpShowWindow);
    }

    static void Style(Form ui)
    {
        var style = GetWindowLong(ui.Handle, GwlExstyle);
        SetWindowLong(ui.Handle, GwlExstyle, style | WsExTransparent | WsExLayered | WsExNoActivate | WsExToolWindow);
    }

    public void Dispose()
    {
        Interlocked.Exchange(ref deadline, 0);
        try
        {
            if (form is { IsHandleCreated: true }) form.BeginInvoke(() => context?.ExitThread());
        }
        catch (InvalidOperationException) { }
        thread.Join(1500);
        ready.Dispose();
    }

    sealed class OverlayForm : Form
    {
        readonly Func<Hover?> read;
        public OverlayForm(Func<Hover?> read)
        {
            this.read = read;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.Magenta;
            TransparencyKey = Color.Magenta;
            MinimumSize = new Size(1, 1);
            DoubleBuffered = true;
        }
        protected override bool ShowWithoutActivation => true;
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Color.Magenta);
            if (read() is not { } box || box.Width < 2 || box.Height < 2) return;
            using var pen = new Pen(Color.FromArgb(255, 80, 220, 255), 2);
            e.Graphics.DrawRectangle(pen, box.X, box.Y, box.Width, box.Height);
        }
    }
}
