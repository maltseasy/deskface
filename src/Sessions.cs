using System.Diagnostics;
using System.Text;
using System.Text.Json;

enum Mood { Needs, Failed, Done, Working } // most urgent first
record Session(string Id, string Project, Mood Mood, string? Reason);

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
    static readonly TimeSpan Fresh = TimeSpan.FromMinutes(10); // how long a finished turn is shown

    record Raw(string Id, string Cwd, string? Status, string? WaitingFor, double Since, string? Outcome)
    {
        public bool Idle => Status is not ("busy" or "waiting");
        public bool Recent => Millis() - Since < Fresh.TotalMilliseconds;
        public string Turn => Id + Since;
    }

    readonly Dictionary<string, List<Raw>> byHost = [];
    readonly HashSet<string> down = [], dismissed = [];
    readonly List<Process> links = [];
    readonly string home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude");
    volatile bool closing;

    public Sessions()
    {
        Start(() => { while (!closing) { Set("", ReadLocal()); Thread.Sleep(500); } });
        foreach (var host in Hosts()) Start(() => Follow(host));
    }
    static void Start(Action work) => new Thread(() => work()) { IsBackground = true }.Start();

    /// What to show, most urgent first, and how many hosts are out of reach.
    public (List<Session> Sessions, int Down) Now()
    {
        lock (byHost)
            return (byHost.SelectMany(h => h.Value).Select(Judge).OfType<Session>().OrderBy(s => s.Mood).ThenBy(s => s.Id).ToList(), down.Count);
    }

    /// "Got it": turns that have finished or failed by now are not shown again.
    public void Dismiss()
    {
        lock (byHost)
            foreach (var r in byHost.SelectMany(h => h.Value).Where(r => r.Idle)) dismissed.Add(r.Turn);
    }

    Session? Judge(Raw r)
    {
        var project = r.Cwd.TrimEnd('/', '\\').Split('/', '\\')[^1];
        if (r.Status == "busy") return new(r.Id, project, Mood.Working, null);
        if (r.Status == "waiting")
            return new(r.Id, project, Mood.Needs, r.WaitingFor switch
            {
                "permission prompt" or "sandbox request" => "permission?",
                "input needed" => "question?",
                _ => "needs you",
            });
        if (!r.Recent || dismissed.Contains(r.Turn)) return null;
        return r.Outcome switch
        {
            "ok" => new(r.Id, project, Mood.Done, null),
            "failed" => new(r.Id, project, Mood.Failed, "API error"),
            _ => null, // interrupted by hand, or nothing asked yet
        };
    }

    static double Millis() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    void Set(string host, List<Raw> found) { lock (byHost) byHost[host] = found; }

    static Raw Parse(JsonElement s, string id, double since) =>
        new(s.GetProperty(id).GetString()!, s.GetProperty("cwd").GetString()!, Text(s, "status"), Text(s, "waitingFor"), since, Text(s, "outcome"));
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
                found.Add(raw.Idle && raw.Recent ? raw with { Outcome = Outcome(raw.Id) } : raw);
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

    static string ReadShared(string path, int tail)
    {
        using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        f.Seek(Math.Max(0, f.Length - tail), SeekOrigin.Begin);
        using var reader = new StreamReader(f, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    /// How the last turn ended. Mirrors outcome() in watch.py.
    string Outcome(string id)
    {
        var path = Directory.GetDirectories(Path.Combine(home, "projects")).Select(d => Path.Combine(d, id + ".jsonl")).FirstOrDefault(File.Exists);
        if (path is null) return "none";
        foreach (var line in Enumerable.Reverse(ReadShared(path, 262_144).Split('\n')))
        {
            try
            {
                using var doc = JsonDocument.Parse(line);
                var e = doc.RootElement;
                var type = Text(e, "type");
                if (True(e, "isSidechain") || type is not ("user" or "assistant")) continue;
                if (True(e, "isApiErrorMessage")) return "failed";
                return type == "user" && line.Contains("[Request interrupted by user") ? "interrupted" : "ok";
            }
            catch (JsonException) { }
        }
        return "none";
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
            Set(host, doc.RootElement.GetProperty("sessions").EnumerateArray().Select(s => Parse(s, "id", Number(s, "since") + skew.Value)).ToList());
        }
    }

    public void Dispose()
    {
        closing = true;
        lock (links) foreach (var p in links) try { p.Kill(); } catch (InvalidOperationException) { }
    }
}
