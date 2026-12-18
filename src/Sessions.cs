using System.Diagnostics;
using System.Text;
using System.Text.Json;

enum Mood { Needs, Failed, Done, Working } // most urgent first
/// Name is the chat's title. Age is the seconds since its state last changed. Host is empty for this machine.
record Session(string Id, string Project, Mood Mood, string? Reason, string Name, double Age, string Host = "", bool Background = false);

/// Every live Claude Code session here and on the hosts in hosts.txt, from the status files Claude Code keeps in
/// ~/.claude/sessions. The files are undocumented (`claude agents --json` is the documented view of the same
/// fields, too slow to poll), so an unknown status reads as "nothing to say".
sealed class Sessions : IDisposable
{
    /// One name from ~/.ssh/config a line; no file means this machine only. Read at start.
    static string[] Hosts()
    {
        var path = Path.Combine(Log.Folder, "hosts.txt");
        return File.Exists(path) ? File.ReadAllLines(path).Select(l => l.Trim()).Where(l => l != "" && l[0] is not ('#' or '-')).Distinct().ToArray() : [];
    }
    static readonly TimeSpan Fresh = TimeSpan.FromHours(2); // how long a finished turn stays in the list

    /// Since is on this machine's clock; Skew is what was added to the other machine's to get there.
    record Raw(string Id, string Cwd, string? Name, string? Kind, string? Status, string? WaitingFor, double Since, string? Outcome, double Skew = 0)
    {
        public bool Idle => Status is not ("busy" or "waiting") || WaitingFor == "dialog open"; // that is the user busy in a menu
        public bool Recent => Millis() - Since < Fresh.TotalMilliseconds;
        public string Turn => Id + Math.Round(Since - Skew); // in the machine's own time: the skew is measured anew on every connection
    }

    readonly Dictionary<string, List<Raw>> byHost = [];
    readonly HashSet<string> down = [], dismissed = [];
    readonly List<Process> links = [];
    readonly string home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude");
    volatile bool closing;

    /// This one and the hosts.
    public readonly int Machines;

    public Sessions()
    {
        var hosts = Hosts();
        Machines = hosts.Length + 1;
        Start(() => { while (!closing) { Set("", ReadLocal()); Thread.Sleep(500); } });
        foreach (var host in hosts) Start(() => Follow(host));
    }
    static void Start(Action work) => new Thread(() => work()) { IsBackground = true }.Start();

    /// What to show, most urgent first, and the hosts that are out of reach.
    public (List<Session> Sessions, List<string> Down) Now()
    {
        lock (byHost)
            return (byHost.SelectMany(h => h.Value.Select(r => Judge(h.Key, r))).OfType<Session>()
                // A chat open in two terminals is one chat, and the terminal that runs the turn speaks for it.
                .GroupBy(s => s.Id).Select(g => g.MinBy(s => s.Mood switch { Mood.Needs => 0, Mood.Working => 1, _ => 2 + (int)s.Mood })!).OrderBy(s => s.Mood).ThenBy(s => s.Mood == Mood.Working ? 0 : s.Age).ThenBy(s => s.Id).ToList(), down.Order().ToList());
    }

    /// "Got it": turns that have finished or failed by now are not shown again.
    public void Dismiss()
    {
        lock (byHost)
            foreach (var r in byHost.SelectMany(h => h.Value).Where(r => r.Idle)) dismissed.Add(r.Turn);
    }

    Session? Judge(string host, Raw r)
    {
        var project = r.Cwd.TrimEnd('/', '\\').Split('/', '\\')[^1];
        var name = new string((r.Name ?? "").Select(c => char.IsControl(c) ? ' ' : c).ToArray()).Trim();
        Session Is(Mood mood, string? reason = null) => new(r.Id, project, mood, reason, name, Math.Max(0, (Millis() - r.Since) / 1000), host, r.Kind == "bg");
        if (r.Status == "busy") return Is(Mood.Working);
        if (!r.Idle)
            return Is(Mood.Needs, r.WaitingFor switch
            {
                "permission prompt" or "sandbox request" => "permission?",
                "input needed" => "question?",
                _ => "needs you",
            });
        if (!r.Recent || dismissed.Contains(r.Turn)) return null;
        return r.Outcome switch
        {
            "ok" => Is(Mood.Done),
            "failed" => Is(Mood.Failed, "API error"),
            _ => null, // interrupted by hand, or nothing asked yet
        };
    }

    static double Millis() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    void Set(string host, List<Raw> found) { lock (byHost) byHost[host] = found; }

    static Raw Parse(JsonElement s, string id, double since) =>
        new(s.GetProperty(id).GetString()!, s.GetProperty("cwd").GetString()!, Text(s, "name"), Text(s, "kind"), Text(s, "status"), Text(s, "waitingFor"), since, Text(s, "outcome"));
    static string? Text(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    static double Number(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;
    static bool True(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    // ---- this machine ----
    List<Raw> ReadLocal()
    {
        var found = new List<Raw>();
        var folder = Path.Combine(home, "sessions");
        if (!Directory.Exists(folder)) return found;
        foreach (var path in Directory.GetFiles(folder, "*.json"))
        {
            try
            {
                using var doc = JsonDocument.Parse(ReadShared(path, int.MaxValue));
                var s = doc.RootElement;
                if (!Alive(s.GetProperty("pid").GetInt32(), Number(s, "startedAt"))) continue;
                var raw = Parse(s, "sessionId", Number(s, "statusUpdatedAt"));
                if (raw.Idle && raw.Recent)
                {
                    // Opening a chat also makes it idle just now, so the time comes from its last turn.
                    var (how, at) = Outcome(raw.Id);
                    raw = raw with { Outcome = how, Since = at };
                }
                found.Add(raw);
            }
            catch (Exception e) when (e is IOException or JsonException or KeyNotFoundException or UnauthorizedAccessException) { } // mid-write: next time
        }
        return found;
    }

    static bool Alive(int pid, double startedAt)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            // A process younger than the session is someone else reusing the number.
            return new DateTimeOffset(p.StartTime).ToUnixTimeMilliseconds() < startedAt + 60_000;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return false; }
        catch (System.ComponentModel.Win32Exception) { return true; } // not ours to inspect, but there
    }

    static string ReadShared(string path, long tail)
    {
        using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        f.Seek(Math.Max(0, f.Length - tail), SeekOrigin.Begin);
        using var reader = new StreamReader(f, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    /// How the last turn ended and when. Mirrors outcome() in watch.py.
    (string, double) Outcome(string id)
    {
        var path = Directory.GetDirectories(Path.Combine(home, "projects")).Select(d => Path.Combine(d, id + ".jsonl")).FirstOrDefault(File.Exists);
        if (path is null) return ("none", 0);
        // One large record after the last reply can fill the usual tail, so look further back before giving up.
        foreach (var tail in new long[] { 262_144, 4_194_304 })
        foreach (var line in Enumerable.Reverse(ReadShared(path, tail).Split('\n')))
        {
            try
            {
                using var doc = JsonDocument.Parse(line);
                var e = doc.RootElement;
                var type = Text(e, "type");
                if (True(e, "isSidechain") || type is not ("user" or "assistant")) continue;
                if (True(e, "isMeta") || line.Contains("<command-name>") || line.Contains("<local-command-")) continue; // a slash command, not a turn
                var at = e.GetProperty("timestamp").GetDateTimeOffset().ToUnixTimeMilliseconds();
                if (True(e, "isApiErrorMessage")) return ("failed", at);
                return (type == "assistant" ? "ok" : line.Contains("[Request interrupted by user") ? "interrupted" : "none", at);
            }
            catch (JsonException) { }
        }
        return ("none", 0);
    }

    // ---- the others, over ssh ----
    void Follow(string host)
    {
        using var resource = typeof(Sessions).Assembly.GetManifestResourceStream("watch.py")!;
        var script = new StreamReader(resource).ReadToEnd().Replace("\r", "");
        var wait = 5;
        while (!closing)
        {
            var problem = "";
            try
            {
                using var ssh = Process.Start(new ProcessStartInfo("ssh",
                    $"-T -o BatchMode=yes -o ConnectTimeout=10 -o ServerAliveInterval=15 -o ServerAliveCountMax=2 {host} python3 -u -")
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true })!;
                lock (links) links.Add(ssh);
                try { Listen(host, ssh, script, ref wait, text => problem = text); }
                finally
                {
                    lock (links) links.Remove(ssh);
                    try { ssh.Kill(); } catch (InvalidOperationException) { }
                }
            }
            catch (Exception e) when (e is IOException or JsonException or KeyNotFoundException or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                problem = $"{e.Message} {problem}";
            }
            if (closing) return;
            bool news;
            lock (byHost) { byHost.Remove(host); news = down.Add(host); }
            if (news) Log.Write($"{host}: out of reach. {problem}");
            Thread.Sleep(wait * 1000);
            wait = Math.Min(wait * 2, 60);
        }
    }

    void Listen(string host, Process ssh, string script, ref int wait, Action<string> onProblem)
    {
        ssh.ErrorDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) onProblem(e.Data); };
        ssh.BeginErrorReadLine();
        ssh.StandardInput.Write(script);
        ssh.StandardInput.Close();
        // It reports every 10 s, so a long silence means the link is dead.
        using var silence = new Timer(_ => { try { ssh.Kill(); } catch (InvalidOperationException) { } }, null, 45_000, Timeout.Infinite);
        double? skew = null; // measured once, so that a turn keeps its time
        while (ssh.StandardOutput.ReadLine() is { } line)
        {
            silence.Change(45_000, Timeout.Infinite);
            using var doc = JsonDocument.Parse(line);
            if (skew is null)
            {
                skew = Millis() - Number(doc.RootElement, "now");
                wait = 5;
                lock (byHost) down.Remove(host);
                Log.Write($"{host}: connected");
            }
            Set(host, doc.RootElement.GetProperty("sessions").EnumerateArray().Select(s => Parse(s, "id", Number(s, "since") + skew.Value) with { Skew = skew.Value }).ToList());
        }
    }

    public void Dispose()
    {
        closing = true;
        lock (links) foreach (var p in links) try { p.Kill(); } catch (InvalidOperationException) { }
    }
}
