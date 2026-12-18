using System.Diagnostics;

// deskface            the watchdog: keeps the face running, one per sign-in
// deskface --face PID the face itself (started by the watchdog, which is PID)
// deskface --stop     ends both
// deskface --shots D  draws every scene to D as .png, without a panel
static class Program
{
    const string StopName = @"Local\deskface.stop", BeatName = @"Local\deskface.beat";

    static int Main(string[] args)
    {
        switch (args.FirstOrDefault())
        {
            case "--shots": Shots.Write(args[1]); return 0;
            case "--stop":
                if (EventWaitHandle.TryOpenExisting(StopName, out var running)) running.Set();
                return 0;
            case "--face": return RunFace(int.Parse(args[1]));
            default: return Watch();
        }
    }

    static int Watch()
    {
        using var only = new Mutex(true, @"Local\deskface.watchdog", out var first);
        if (!first) return 0;
        using var stop = new EventWaitHandle(false, EventResetMode.ManualReset, StopName);
        using var beat = new EventWaitHandle(false, EventResetMode.AutoReset, BeatName);
        var quickDeaths = 0;
        while (true)
        {
            var started = Stopwatch.StartNew();
            using var face = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, $"--face {Environment.ProcessId}") { UseShellExecute = false })!;
            Log.Write($"face started, pid {face.Id}");
            // Counts missed beats, not elapsed time, so waking from sleep does not look like a freeze.
            var missed = 0;
            while (!face.HasExited && missed < 4)
            {
                var signal = WaitHandle.WaitAny([stop, beat], 5000);
                if (signal == 0)
                {
                    face.WaitForExit(3000);
                    Kill(face);
                    Log.Write("stopped");
                    return 0;
                }
                missed = signal == 1 ? 0 : missed + 1;
            }
            Log.Write(face.HasExited ? $"face exited with {face.ExitCode}" : "face froze");
            Kill(face);
            quickDeaths = started.Elapsed.TotalSeconds < 30 ? quickDeaths + 1 : 0;
            if (stop.WaitOne(Math.Min(60, 1 << Math.Min(quickDeaths, 6)) * 1000)) return 0;
        }
    }

    static void Kill(Process p) { try { p.Kill(true); } catch (InvalidOperationException) { } }

    static int RunFace(int watchdog)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write($"crash: {e.ExceptionObject}");
        using var stop = EventWaitHandle.OpenExisting(StopName);
        using var beat = EventWaitHandle.OpenExisting(BeatName);
        using var parent = Process.GetProcessById(watchdog);
        using var sessions = new Sessions();
        new Panel(sessions, () =>
        {
            beat.Set();
            return !stop.WaitOne(0) && !parent.HasExited;
        }).Run();
        return 0;
    }
}

static class Log
{
    public static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "deskface");

    public static void Write(string line)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            var file = new FileInfo(Path.Combine(Folder, "deskface.log"));
            if (file.Exists && file.Length > 1_000_000) file.MoveTo(file.FullName + ".old", true);
            File.AppendAllText(Path.Combine(Folder, "deskface.log"), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {line}{Environment.NewLine}");
        }
        catch (IOException) { } // the other process is writing
    }
}
