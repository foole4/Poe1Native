using System.Diagnostics;
using System.Net;
using System.Runtime.InteropServices;
using System.Text.Json;
using POE2Radar.Core;
using POE2Radar.Core.Game;
using POE2Radar.Overlay.Platform;
using POE2Radar.Overlay.Web;
using CoreInput = POE2Radar.Core.Platform.Input;

namespace POE2Radar.Overlay;

internal static class FivewayAnalyzer
{
    const int Port = 7778;
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    [DllImport("user32.dll")]
    static extern bool GetClientRect(nint window, out ClientBounds rect);
    [DllImport("user32.dll")]
    static extern bool ClientToScreen(nint window, ref ScreenPoint point);

    [StructLayout(LayoutKind.Sequential)]
    struct ClientBounds { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    struct ScreenPoint { public int X, Y; }

    public static int Run(string[] args)
    {
        if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess)
        {
            Console.Error.WriteLine("Windows x64 required.");
            return 1;
        }
        Directory.CreateDirectory("tmp");
        try
        {
            Poe1Paths.Prepare();
            int requested = 0, index = Array.IndexOf(args, "--pid");
            if (index >= 0 && (index + 1 >= args.Length || !int.TryParse(args[index + 1], out requested) || requested <= 0))
                throw new ArgumentException("Usage: run-fiveway-analyzer.bat --pid 1234");
            var ids = new List<int>();
            foreach (var candidate in Process.GetProcessesByName("PathOfExileSteam"))
            using (candidate)
            {
                if (requested != 0 && requested != candidate.Id) continue;
                Console.WriteLine($"PID {candidate.Id} [{candidate.MainWindowTitle}]");
                if (candidate.MainWindowTitle.Trim().Equals("Path of Exile", StringComparison.OrdinalIgnoreCase))
                    ids.Add(candidate.Id);
            }
            if (ids.Count != 1)
            {
                Console.WriteLine(ids.Count == 0 ? "Open Path of Exile (Steam) and enter a zone first."
                    : "Multiple clients. Use run-fiveway-analyzer.bat --pid <number>.");
                return 1;
            }

            using var client = Process.GetProcessById(ids[0]);
            using var game = ProcessHandle.AttachToProcess(client.Id, "PathOfExileSteam");
            Console.WriteLine($"PID {client.Id} started {client.StartTime:O} module 0x{game.MainModuleBase:X} size 0x{game.MainModuleSize:X}");
            if (game.MainModuleSize < Poe1Live.Slot + 8) throw new InvalidOperationException("Unsupported Steam build.");
            var live = new Poe1Live(new MemoryReader(game).TryReadBytes, game.MainModuleBase);
            using (var exe = File.OpenRead(client.MainModule!.FileName))
            {
                string build = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(exe));
                OffsetDoctor.Load(live, build);
                if (live.Sample(Environment.TickCount64) == null)
                {
                    int slot = live.DiscoverSlot(game.MainModuleSize);
                    if (slot != 0)
                    {
                        Poe1Offsets.Slot = slot;
                        live.Forget();
                        Console.WriteLine($"Slot rediscovered: 0x{slot:X}");
                    }
                }
                Console.WriteLine($"Offsets: {Poe1Offsets.Source} · slot 0x{Poe1Offsets.Slot:X}");
            }

            using var site = new AnalyzerSite();
            using var waveTest = new FivewayWaveTest();
            using var crystalTest = new FivewayCrystalTest();
            site.Bind(waveTest, crystalTest);
            site.Start();
            string home = site.Url + "5way_analizer";
            float moveScale = 10;
            try
            {
                var settings = JsonSerializer.Deserialize<Poe1Settings>(File.ReadAllText(Poe1Paths.SettingsFile), Json);
                if (settings != null) moveScale = settings.MoveScale;
            }
            catch (Exception) { }
            Console.WriteLine($"5way_analizer: {home}");
            Console.WriteLine("F8: старт/стоп блинка · F7: волна глазами · F6: проверка кристаллов · Esc: стоп");
            if (!args.Contains("--no-browser"))
            {
                try { Process.Start(new ProcessStartInfo(home) { UseShellExecute = true }); }
                catch (Exception e) { Console.WriteLine(e.Message); }
            }

            using var stop = new CancellationTokenSource();
            ConsoleCancelEventHandler cancel = (_, e) => { e.Cancel = true; stop.Cancel(); };
            Console.CancelKeyPress += cancel;
            bool wasTest = false;
            try
            {
                while (!stop.IsCancellationRequested && !client.HasExited)
                {
                    client.Refresh();
                    var hwnd = client.MainWindowHandle;
                    int width = 0, height = 0, originX = 0, originY = 0;
                    if (hwnd != 0 && GetClientRect(hwnd, out var bounds))
                    {
                        width = bounds.Right;
                        height = bounds.Bottom;
                        var origin = new ScreenPoint();
                        if (ClientToScreen(hwnd, ref origin))
                        {
                            originX = origin.X;
                            originY = origin.Y;
                        }
                    }
                    var now = Environment.TickCount64;
                    var frame = live.Sample(now);
                    var sample = live.ReadFivewayWatch(frame, width, height, diagnostics: false);
                    if (CoreInput.Down(0x75) && !crystalTest.Running && waveTest.Running)
                        waveTest.Stop("стоп · кристаллы");
                    if (CoreInput.Down(0x77) && !waveTest.Running && crystalTest.Running)
                        crystalTest.Stop("стоп · волны");
                    var labels = crystalTest.Running ? live.ReadLabels(now, width, height) : [];
                    var panels = crystalTest.Running ? live.ReadPanels(width, height, 0, false) : null;
                    crystalTest.Tick(hwnd, originX, originY, width, height, live, frame, sample, labels, panels, moveScale, now);
                    if (!crystalTest.Running)
                        waveTest.Tick(hwnd, originX, originY, width, height, frame, sample, moveScale, now);
                    if (waveTest.Running && !site.Recording) site.Begin();
                    if (!waveTest.Running && wasTest) site.Finish();
                    wasTest = waveTest.Running;
                    site.Publish(sample);
                    Thread.Sleep(waveTest.Running || crystalTest.Running || site.Recording ? 20 : 150);
                }
            }
            finally
            {
                Console.CancelKeyPress -= cancel;
                waveTest.Stop("стоп");
                crystalTest.Stop("стоп");
                site.StopIfRecording();
            }
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
    }

    sealed class AnalyzerSite : IDisposable
    {
        readonly HttpListener listener = new();
        readonly string origin = $"http://localhost:{Port}";
        readonly object gate = new();
        readonly List<LogSample> samples = [];
        readonly List<LogChange> changes = [];
        Poe1Live.FivewayWatchSample? last;
        FivewayWaveTest? waveTest;
        FivewayCrystalTest? crystalTest;
        DateTimeOffset started;
        public volatile bool Recording;
        public string Path { get; private set; } = "";
        public string Url => origin + "/";
        public Poe1Live.FivewayWatchSample? Sample => last;
        public int SampleCount { get { lock (gate) return samples.Count; } }
        public int ChangeCount { get { lock (gate) return changes.Count; } }

        public AnalyzerSite()
        {
            listener.Prefixes.Add(Url);
        }

        public void Bind(FivewayWaveTest test, FivewayCrystalTest crystals)
        {
            waveTest = test;
            crystalTest = crystals;
        }

        public void Start()
        {
            listener.Start();
            new Thread(Loop) { IsBackground = true, Name = "PoE1.FivewayAnalyzer" }.Start();
        }

        public void Publish(Poe1Live.FivewayWatchSample sample)
        {
            last = sample;
            if (!Recording) return;
            lock (gate)
            {
                var row = LogSample.From(sample);
                if (samples.Count > 0) NoteChanges(samples[^1], row);
                samples.Add(row);
            }
        }

        public void Begin()
        {
            lock (gate)
            {
                samples.Clear();
                changes.Clear();
                started = DateTimeOffset.Now;
                Path = "";
                Recording = true;
            }
        }

        public string Finish()
        {
            lock (gate)
            {
                if (!Recording && Path.Length > 0) return Path;
                Recording = false;
                Directory.CreateDirectory("tmp");
                Path = System.IO.Path.GetFullPath($"tmp/fiveway-analizer-{DateTime.Now:yyyyMMdd-HHmmss}.json");
                var log = new
                {
                    started,
                    stopped = DateTimeOffset.Now,
                    programWaves = waveTest?.ProgramWaves ?? 0,
                    userWaves = waveTest?.UserWaves ?? 0,
                    events = waveTest?.Events.ToArray() ?? [],
                    samples,
                    changes
                };
                File.WriteAllText(Path, JsonSerializer.Serialize(log, Json));
                return Path;
            }
        }

        public void StopIfRecording()
        {
            if (Recording) Finish();
        }

        void NoteChanges(LogSample previous, LogSample next)
        {
            void Mark(string field, string from, string to)
            {
                if (from == to) return;
                changes.Add(new(next.Time, field, from, to));
            }
            Mark("zone", previous.Zone, next.Zone);
            Mark("found", previous.Found.ToString(), next.Found.ToString());
            Mark("inside", previous.Inside.ToString(), next.Inside.ToString());
            Mark("check", previous.Check.ToString(), next.Check.ToString());
            Mark("obeliskState", previous.ObeliskState.ToString(), next.ObeliskState.ToString());
            Mark("timer", previous.Timer ?? "", next.Timer ?? "");
            Mark("living", previous.Living.ToString(), next.Living.ToString());
            Mark("endless", previous.Endless.ToString(), next.Endless.ToString());
            Mark("effects", previous.Effects.ToString(), next.Effects.ToString());
            Mark("phase", previous.Phase, next.Phase);
            Mark("states", previous.StatesText, next.StatesText);
            if (previous.Distance is float a && next.Distance is float b && Math.Abs(a - b) >= 1f)
                Mark("distance", a.ToString("0.0"), b.ToString("0.0"));
        }

        void Loop()
        {
            while (listener.IsListening)
            {
                HttpListenerContext ctx;
                try { ctx = listener.GetContext(); }
                catch (Exception e) when (e is HttpListenerException or ObjectDisposedException) { break; }
                try { Handle(ctx); }
                catch (JsonException) { ApiServer.TryWrite(ctx, 400, "{}"); }
                catch (Exception e)
                {
                    Console.Error.WriteLine(e.Message);
                    ApiServer.TryWrite(ctx, 500, "{}");
                }
            }
        }

        void Handle(HttpListenerContext ctx)
        {
            var req = ctx.Request;
            string? path = req.Url?.AbsolutePath;
            if (req.RemoteEndPoint == null || !IPAddress.IsLoopback(req.RemoteEndPoint.Address) ||
                !string.Equals("http://" + req.UserHostName, origin, StringComparison.OrdinalIgnoreCase))
            {
                ApiServer.Write(ctx, 403, "{}");
                return;
            }
            if (req.HttpMethod == "POST" && path == "/api/fiveway-analizer")
            {
                if (req.Headers["Origin"] != origin || req.ContentType?.Split(';')[0] != "application/json" ||
                    req.ContentLength64 < 1 || req.ContentLength64 > 4096)
                {
                    ApiServer.Write(ctx, 403, "{}");
                    return;
                }
                var command = JsonSerializer.Deserialize<AnalyzerCommand>(req.InputStream, Json) ?? throw new JsonException();
                if (command.Action == "start") Begin();
                else if (command.Action == "stop") Finish();
                else if (command.Action == "test-start")
                {
                    crystalTest?.Stop("стоп · волны");
                    waveTest?.Start();
                }
                else if (command.Action == "test-stop") waveTest?.Stop("стоп · сайт");
                else if (command.Action == "user-wave" && last != null) waveTest?.MarkFromSite(last);
                else if (command.Action == "crystal-start")
                {
                    waveTest?.Stop("стоп · кристаллы");
                    crystalTest?.Start();
                }
                else if (command.Action == "crystal-stop") crystalTest?.Stop("стоп · сайт");
                else { ApiServer.Write(ctx, 400, "{}"); return; }
                Send(ctx);
                return;
            }
            if (req.HttpMethod != "GET") { ApiServer.Write(ctx, 405, "{}"); return; }
            if (path is "/" or "/5way_analizer")
            {
                using var stream = typeof(FivewayAnalyzer).Assembly.GetManifestResourceStream("FivewayAnalyzer.html");
                if (stream == null) { ApiServer.Write(ctx, 500, "{}"); return; }
                using var reader = new StreamReader(stream);
                ApiServer.WriteHtml(ctx, reader.ReadToEnd());
                return;
            }
            if (path == "/api/fiveway-analizer") { Send(ctx); return; }
            ApiServer.Write(ctx, 404, "{}");
        }

        void Send(HttpListenerContext ctx) =>
            ApiServer.Write(ctx, 200, JsonSerializer.Serialize(new
            {
                recording = Recording,
                path = Path,
                samples = SampleCount,
                changes = ChangeCount,
                sample = last,
                testRunning = waveTest?.Running ?? false,
                action = waveTest?.Action ?? "",
                programWaves = waveTest?.ProgramWaves ?? 0,
                userWaves = waveTest?.UserWaves ?? 0,
                crystalRunning = crystalTest?.Running ?? false,
                crystalAction = crystalTest?.Action ?? "",
                crystals = crystalTest?.Live.ToArray() ?? [],
                crystalResults = crystalTest?.Results.ToArray() ?? [],
                crystalTexts = crystalTest?.LastTexts ?? [],
                crystalEmpty = crystalTest?.EmptyLeft ?? 0,
                crystalInserted = crystalTest?.Inserted ?? 0,
                crystalCocoons = crystalTest?.CocoonsLeft ?? -1,
                crystalLog = crystalTest?.LogPath ?? "",
                crystalLogLines = crystalTest?.LogLines ?? []
            }, Json));

        public void Dispose() => listener.Close();
    }

    sealed record AnalyzerCommand(string Action);
    sealed record LogChange(DateTimeOffset Time, string Field, string From, string To);
    sealed record LogSample(
        DateTimeOffset Time, string Zone, float PlayerX, float PlayerY,
        bool Found, float? ObeliskX, float? ObeliskY, float? Distance, bool Inside,
        int Check, int ObeliskState, string StatesText, Poe1Live.FivewayState[] States,
        string? Timer, int TimerSeconds, int Monsters, int Living, int Endless, int Effects,
        string Phase, string Note)
    {
        public static LogSample From(Poe1Live.FivewayWatchSample sample) => new(
            sample.Time, sample.Zone, sample.PlayerX, sample.PlayerY,
            sample.Found, sample.ObeliskX, sample.ObeliskY, sample.Distance, sample.Inside,
            sample.Check, sample.ObeliskState,
            string.Join(" · ", sample.States.Select(s => s.Name + "=" + s.Value)),
            sample.States, sample.Timer, sample.TimerSeconds,
            sample.Monsters, sample.Living, sample.Endless, sample.Effects,
            sample.Phase, sample.Note);
    }
}
