/// One thing to draw: a filled box, or text set from X on the baseline Y and cut with an ellipsis after W, if W is set.
readonly record struct Op(float X, float Y, float W, float H, uint Colour, string? Text = null, Font? Font = null);

/// A screenful. Ops are the still picture; Glints are the rules that a light travels along, for a chat at work.
sealed class Frame
{
    public uint Ground = Face.Black;
    public readonly List<Op> Ops = [];
    public readonly List<(float Y, double Lag)> Glints = [];
    public double Fade = 0.3; // seconds to melt into this picture from the last one
    public bool Hurry;        // changing with every frame, for now

    public int Key()
    {
        var hash = new HashCode();
        hash.Add(Ground);
        foreach (var o in Ops) hash.Add(o);
        return hash.ToHashCode();
    }
}

/// What the panel says, all of it in type. The usual screen lists the chats: those at work large and bright, those
/// that are over small and grey. A chat that needs you turns the top of the list orange, and takes the whole
/// screen when it happens, as does one that fails or finishes after real work.
sealed class Face(int machines)
{
    public const uint Black = 0xFF100F0D;
    const uint Ink = 0xFFF1ECE2, Ink2 = 0xFFB9B3A7, Ink3 = 0xFF8B867C, Ink4 = 0xFF57534C, Rule = 0xFF2C2A26;
    const uint Signal = 0xFFFF5A1F, Dark = 0xFF160A04, Dark2 = 0xD9160A04, Dark3 = 0xA6160A04; // the darks sit on the signal
    const float L = 48, R = 912, Floor = 614, Line = 54;
    const float Near = 40; // two rules closer than this, with nothing between them, are one too many

    /// Began: when it started working. News: when something worth the whole screen happened. Seen: last time it was there.
    record struct Chapter(Mood Mood, double Began, double News, double Seen);
    readonly Dictionary<string, Chapter> chapters = [];
    Frame f = null!;

    public Frame Draw(List<Session> sessions, List<string> down, double now)
    {
        f = new Frame();
        // Kept a little while, for a chat that drops out for a moment between working and done. Forgotten before the
        // chats are followed, so that what happened while nobody looked (the panel unplugged) is not news.
        foreach (var (id, chapter) in chapters) if (now - chapter.Seen > 15) chapters.Remove(id);
        foreach (var x in sessions) Follow(x, now);

        if (sessions.Count == 0) Idle(down);
        else if (Interruption(sessions, now) is { } news) Moment(news, now);
        else if (sessions is [{ Mood: Mood.Working } only] && down.Count == 0) Alone(only, now);
        else List(sessions, down, now);
        return f;
    }

    /// Only what is seen to happen is news: a chat that is already over when it turns up was just opened.
    void Follow(Session x, double now)
    {
        const double Old = -1000, LongEnough = 60; // a turn shorter than this was answered while you watched
        static bool Running(Mood m) => m is Mood.Working or Mood.Needs;
        if (chapters.TryGetValue(x.Id, out var was) && was.Mood == x.Mood) { chapters[x.Id] = was with { Seen = now }; return; }
        var ran = was.Seen > 0 && Running(was.Mood);
        var news = x.Mood switch
        {
            Mood.Needs => was.Seen > 0 || x.Age < 30,
            Mood.Failed => ran,
            Mood.Done => ran && now - was.Began >= LongEnough,
            _ => false,
        };
        chapters[x.Id] = new(x.Mood, ran ? was.Began : now - x.Age, news ? now : now + Old, now);
    }

    /// The chat that gets the whole screen now, if any.
    Session? Interruption(List<Session> sessions, double now)
    {
        bool Due(Session x)
        {
            var s = now - chapters[x.Id].News;
            return x.Mood switch
            {
                Mood.Needs => s < 20 || s % 30 < 10, // keeps coming back until it is answered
                Mood.Failed => s < 10,
                Mood.Done => s < 7,
                _ => false,
            };
        }
        return sessions.Where(Due).OrderBy(x => x.Mood).ThenByDescending(x => chapters[x.Id].News).FirstOrDefault();
    }

    // ---- the whole screen for one chat ----
    void Moment(Session x, double now)
    {
        var chapter = chapters[x.Id];
        var s = now - chapter.News;
        switch (x.Mood)
        {
            case Mood.Needs:
                // Two swells of light as it arrives, for the corner of your eye.
                var swell = s is > 0.4 and < 1.6 ? Math.Pow(Math.Sin((s - 0.4) / 0.6 * Math.PI), 2) : 0;
                f.Hurry = s is > 0.3 and < 1.7;
                if (f.Hurry) f.Fade = 0;
                Hero(x, Mix(Signal, 0xFFFFD2B4, swell * 0.85), 700, Dark, x.Reason ?? "needs you", "", Dark, Dark, Dark, Dark2, Dark3, "waiting " + Lasted(x.Age, true));
                break;
            case Mood.Failed:
                Hero(x, Black, 700, Ink, x.Reason ?? "failed", "", Signal, Signal, Ink4, Ink2, Ink3, "failed " + Ago(x.Age));
                break;
            default:
                Hero(x, Black, 300, Ink, "done", "", Ink3, Ink3, Ink4, Ink2, Ink3, "took " + Lasted(Math.Max(0, now - x.Age - chapter.Began)));
                break;
        }
    }

    /// The only chat there is, at work.
    void Alone(Session x, double now)
    {
        var (count, unit) = Span(now - chapters[x.Id].Began);
        Hero(x, Black, 700, Ink, count, unit, Ink, Ink3, Ink4, Ink2, Ink3, "working");
        f.Glints.Add((486, 0));
    }

    void Hero(Session x, uint ground, int weight, uint who, string what, string unit, uint whatColour, uint unitColour, uint rule, uint title, uint meta, string state)
    {
        const float Big = 140, Hang = 0.07f * Big;
        f.Ground = ground;
        Name(x.Project, weight, Big, who, L - Hang, 133, R - L + Hang);
        var light = Fit(what + unit, 300, Big, R - L + Hang);
        var end = L - Hang + Put(what, light, whatColour, L - Hang, 269, R - L + Hang);
        Put(unit, light, unitColour, end, 269);

        f.Ops.Add(new(L, 486, R - L, 2, rule));
        var small = Type.Get(300, 44);
        var right = PutRight(state, small, meta, 596);
        Put(x.Name, Type.Get(400, 44), title, L - 2, 542, R - L + 2);
        Put(Where(x, "this PC"), small, meta, L - 2, 596, right - 40 - L);
    }

    // ---- the list ----
    void List(List<Session> sessions, List<string> down, double now)
    {
        var asks = sessions.Where(x => x.Mood == Mood.Needs).OrderByDescending(x => chapters[x.Id].News).ToList();
        // Longest at work first, so a row keeps its place while the others come and go.
        var live = asks.Skip(1).Concat(sessions.Where(x => x.Mood == Mood.Working).OrderBy(x => chapters[x.Id].Began)).ToList();
        var past = sessions.Where(x => x.Mood is Mood.Failed or Mood.Done).OrderBy(x => x.Mood).ThenBy(x => x.Age).ToList();
        float top = 20;
        if (asks.Count > 0) { Band(asks[0]); top = 318; }

        if (live.Count == 0) { Rest(past, down, top, now); return; }

        // The fewer there are, the larger: one alone leads the screen, two are large, a crowd gets one line each.
        var lead = live.Count == 1 && top == 20;
        var large = live.Count <= 2 && top == 20;
        float height = large ? 170 : 124, y = top;
        var twoLines = lead || top + live.Count * (height + 2) - 2 + (past.Count > 0 || down.Count > 0 ? Line : 0) <= Floor;
        var spare = Math.Min(2, past.Count + (down.Count > 0 ? 1 : 0)); // lines kept free under a crowd
        if (!twoLines && live.Count > (int)((Floor - top) / Line) - spare) spare = Math.Max(spare, 1); // one to count the rest on
        var shown = twoLines ? live.Count : Math.Clamp((int)((Floor - top) / Line) - spare, 1, live.Count);
        var end = lead ? 362 : top + shown * (twoLines ? height + 2 : Line);

        // What is over, and anything else to say, in single lines up from the bottom.
        var room = (int)((Floor - end + 2) / Line);
        var foot = down.Count > 0 || shown < live.Count || past.Count > room;
        var fit = Math.Clamp(room - (foot ? 1 : 0), 0, past.Count);
        var column = Column((twoLines ? [] : live.Take(shown)).Concat(past.Take(fit)));

        for (var i = 0; i < shown; i++)
        {
            if (lead) y = Lead(live[i], now);
            else if (twoLines) y = Two(live[i], y, large, now);
            else
            {
                One(live[i], y, column, now);
                y += Line - 2;
            }
            if (live[i].Mood == Mood.Working) f.Glints.Add((y, i * 1.2)); // one after another down the list
            Ruled(y, Rule);
            y += 2;
        }
        // What is over takes two lines each as well, if all of it fits that way.
        if (twoLines && past.Count > 0 && end + past.Count * 126 - 2 + (foot ? Line : 0) <= Floor)
        {
            var from = Floor - (past.Count * 126 - 2) - (foot ? Line : 0);
            if (from - y >= Near) Ruled(from - 2, Ink4);
            for (var i = 0; i < past.Count; i++)
            {
                if (i > 0) { Ruled(from, Rule); from += 2; }
                from = Two(past[i], from, false, now);
            }
            if (foot) Foot(from, Rule, down, "");
            return;
        }
        if (room < 1) return;
        var at = Floor - (fit + (foot ? 1 : 0)) * Line;
        var joined = at - y < Near; // the rule under the last row above already does the work
        for (var i = 0; i < fit; i++)
        {
            if (i > 0 || !joined) Ruled(at, i == 0 ? Ink4 : Rule);
            One(past[i], at + 2, column, now);
            at += Line;
        }
        if (!foot) return;
        var more = string.Join(", ", new[] { shown < live.Count ? $"+{live.Count - shown} more at work" : "", past.Count > fit ? $"+{past.Count - fit} earlier" : "" }.Where(part => part != ""));
        Foot(at, fit > 0 ? Rule : joined ? 0 : Ink4, down, more);
    }

    /// The one chat at work, with others to list under it. Returns where it ends.
    float Lead(Session x, double now)
    {
        const float Big = 140, Hang = 0.07f * Big;
        Font light = Type.Get(300, Big), text = Type.Get(300, 44);
        var (count, unit) = Span(now - chapters[x.Id].Began);
        Name(x.Project, 700, Big, Ink, L - Hang, 133, R - L + Hang);
        Put(unit, light, Ink3, L - Hang + Put(count, light, Ink, L - Hang, 269), 269);
        var where = Where(x, "");
        var right = where == "" ? R + 40 : PutRight(where, text, Ink3, 335);
        Put(x.Name, text, Ink2, L - 2, 335, right - 40 - L);
        return 360;
    }

    /// Nothing at work: what is over gets the room, and stays grey.
    void Rest(List<Session> past, List<string> down, float top, double now)
    {
        var large = past.Count <= 2 && top == 20;
        float height = large ? 170 : 124, y = top;
        // Rows from the top as far as they go, then a line for whatever is left to say.
        var shown = Math.Min(past.Count, (int)((Floor - top + 2) / (height + 2)));
        var foot = down.Count > 0 || shown < past.Count;
        if (foot) shown = Math.Min(shown, (int)((Floor - Line - top + 2) / (height + 2)));
        for (var i = 0; i < shown; i++)
        {
            if (i > 0) { Ruled(y, Rule); y += 2; }
            y = Two(past[i], y, large, now);
        }
        if (foot) Foot(Floor - Line, Rule, down, shown < past.Count ? $"+{past.Count - shown} earlier" : "");
    }

    /// The chat that needs you, across the top of the list.
    void Band(Session x)
    {
        const float Big = 104, Hang = 0.065f * Big;
        f.Ops.Add(new(0, 0, Surface.W, 300, Signal));
        var light = Type.Get(300, Big);
        var (count, unit) = Wait(x.Age);
        var time = Time(count, unit, light, Dark, Dark3, 99);
        Name(x.Project, 700, Big, Dark, L - Hang, 99, time - 40 - L + Hang);
        var what = x.Reason ?? "needs you";
        Put(what, Fit(what, 300, Big, R - L + Hang), Dark, L - Hang, 201, R - L + Hang);
        var where = Where(x, "");
        var right = where == "" ? R + 40 : PutRight(where, Type.Get(300, 44), Dark3, 265);
        Put(x.Name, Type.Get(400, 44), Dark2, L - 2, 265, right - 40 - L);
    }

    /// A chat on two lines: project and time, then title and machine. Returns where it ends.
    float Two(Session x, float top, bool large, double now)
    {
        float big = large ? 78 : 58, small = large ? 44 : 34;
        var (first, second) = large ? (top + 14 + 4, top + 100 + 3) : (top + 9 + 2, top + 71 + 3);
        Font light = Type.Get(300, big), text = Type.Get(300, small);
        var running = x.Mood is Mood.Working or Mood.Needs;
        float y = first + light.Rise, time;
        if (running)
        {
            var (count, unit) = x.Mood == Mood.Needs ? Wait(x.Age) : Span(now - chapters[x.Id].Began);
            time = Time(count, unit, light, Ink, Ink3, y);
        }
        else time = PutRight(Ago(x.Age), light, Ink3, y);
        var (weight, colour) = running ? (700, Ink) : x.Mood == Mood.Failed ? (600, Ink) : (400, Ink2);
        Name(x.Project, weight, big, colour, L - 0.065f * big, y, time - 40 - L);

        y = second + text.Rise;
        var where = Where(x, "");
        var right = where == "" ? R + 40 : PutRight(where, text, Ink3, y);
        var reason = x.Mood is Mood.Needs or Mood.Failed ? x.Reason ?? "" : "";
        Run(L - 0.05f * small, y, right - 40 - L, (reason, Type.Get(400, small), Signal), (reason != "" && x.Name != "" ? "  " + x.Name : x.Name, text, running ? Ink2 : Ink3));
        return top + (large ? 170 : 124);
    }

    /// A chat on one line: project, what there is to say about it, time. The line is 52 high from top.
    void One(Session x, float top, float column, double now)
    {
        Font name = Type.Get(300, 44), text = Type.Get(300, 34), strong = Type.Get(400, 34);
        var y = top + 4 + name.Rise;
        var running = x.Mood is Mood.Working or Mood.Needs;
        float time;
        if (running)
        {
            var (count, unit) = x.Mood == Mood.Needs ? Wait(x.Age) : Span(now - chapters[x.Id].Began);
            time = Time(count, unit, name, Ink, Ink3, y);
        }
        else time = PutRight(Ago(x.Age), name, x.Mood == Mood.Failed ? Ink2 : Ink3, y);
        var (weight, colour) = running || x.Mood == Mood.Failed ? (600, Ink) : (400, Ink3);
        var own = Math.Min(Type.Width(x.Project, Fit(x.Project, weight, 44, Long)), Long);
        if (own > column + 2) column = own;
        Name(x.Project, weight, 44, colour, L - 2, y, column + 2);

        var reason = x.Mood is Mood.Needs or Mood.Failed ? x.Reason ?? "" : "";
        var where = x.Background ? "background" : "";
        if (x.Host != "") where += (where == "" ? "on " : " on ") + x.Host;
        var grey = running ? Ink2 : Ink3;
        var said = reason != "" || where != "";
        Run(L + column + 26, y, time - 26 - (L + column + 26), (reason, strong, Signal), (reason != "" && where != "" ? " " + where : where, strong, grey),
            (said && x.Name != "" ? " \u00b7 " + x.Name : x.Name, text, grey));
    }

    /// How wide the project names of some one-line rows run, so that what follows lines up.
    /// A name longer than Usual takes its own room and leaves the others where they are.
    const float Usual = 270, Long = 430;
    static float Column(IEnumerable<Session> rows) =>
        Math.Max(200, rows.Select(x => Type.Width(x.Project, Fit(x.Project, x.Mood == Mood.Done ? 400 : 600, 44, Usual))).Where(w => w <= Usual).DefaultIfEmpty(0).Max());

    /// The last line: machines that are out of reach, and what did not fit.
    void Foot(float top, uint rule, List<string> down, string more)
    {
        if (rule != 0) Ruled(top, rule);
        Font text = Type.Get(300, 34), strong = Type.Get(400, 34);
        var y = top + 2 + 8 + text.Rise;
        var right = more == "" ? R + 26 : PutRight(more, text, Ink3, y);
        if (down.Count > 0) Run(L - 1.5f, y, right - 26 - L, (string.Join(", ", down), strong, Ink2), (" out of reach", text, Ink3));
    }

    void Idle(List<string> down)
    {
        Font text = Type.Get(300, 34), strong = Type.Get(400, 34);
        const float y = 597;
        Put("No chats", text, Ink3, L - 1.5f, y);
        if (down.Count == 0)
        {
            if (machines > 1) PutRight($"{machines} machines in reach", text, Ink3, y);
            return;
        }
        var names = string.Join(", ", down);
        var left = PutRight(" out of reach", text, Ink3, y);
        var start = L - 1.5f + Type.Width("No chats", text) + 26;
        Put(names, strong, Ink2, Math.Max(start, left - Type.Width(names, strong)), y, left - start);
    }

    // ---- setting type ----
    /// The widest cut of the face that fits the room; the narrowest if none does.
    static Font Fit(string s, int weight, float size, float room)
    {
        for (var width = 0; width < 2; width++)
            if (Type.Width(s, Type.Get(weight, size, width)) <= room) return Type.Get(weight, size, width);
        return Type.Get(weight, size, 2);
    }

    void Name(string s, int weight, float size, uint colour, float x, float y, float room) => Put(s, Fit(s, weight, size, room), colour, x, y, room);

    /// Returns how much room it took.
    float Put(string s, Font font, uint colour, float x, float y, float room = 0)
    {
        if (s.Length == 0) return 0;
        var width = Type.Width(s, font);
        var cut = room > 0 && width > room;
        f.Ops.Add(new(x, y, cut ? room : 0, 0, colour, s, font));
        return cut ? room : width;
    }

    /// Set against the right margin, a little into it so that the ink meets the rules. Returns its left edge.
    float PutRight(string s, Font font, uint colour, float y)
    {
        var x = R + 0.05f * font.Size - Type.Width(s, font);
        Put(s, font, colour, x, y);
        return x;
    }

    /// A count and its unit against the right margin, the unit quieter. Returns the left edge.
    float Time(string count, string unit, Font font, uint colour, uint quiet, float y)
    {
        var x = R + 0.05f * font.Size - Type.Width(count + unit, font);
        Put(unit, font, quiet, x + Put(count, font, colour, x, y), y);
        return x;
    }

    /// Pieces set one after another. When the room runs out the piece it happens in is cut and the rest dropped.
    void Run(float x, float y, float room, params (string Text, Font Font, uint Colour)[] pieces)
    {
        foreach (var (text, font, colour) in pieces)
        {
            if (text.Length == 0) continue;
            if (room < font.Size * 2) return; // too little to say anything in
            var took = Put(text, font, colour, x, y, room);
            if (took >= room) return;
            x += took;
            room -= took;
        }
    }

    void Ruled(float y, uint colour) => f.Ops.Add(new(L, y, R - L, 2, colour));

    static string Where(Session x, string here)
    {
        var where = x.Host == "" ? here : x.Host;
        return x.Background ? where == "" ? "background" : where + " \u00b7 background" : where;
    }

    static (string Count, string Unit) Span(double seconds) =>
        seconds < 60 ? ("<1", " min") : seconds < 3600 ? (((int)(seconds / 60)).ToString(), " min") : ($"{(int)(seconds / 3600)}:{(int)(seconds / 60) % 60:00}", " h");
    static string Lasted(double seconds, bool exact = false)
    {
        var (count, unit) = exact ? Wait(seconds) : Span(seconds);
        return count + unit;
    }
    /// To the second at first: someone is being kept waiting.
    static (string Count, string Unit) Wait(double seconds) => seconds < 60 ? (((int)seconds).ToString(), " s") : Span(seconds);
    static string Ago(double seconds) => seconds < 60 ? "just now" : seconds < 6000 ? $"{(int)(seconds / 60)} min ago" : $"{(int)(seconds / 3600)} h ago";

    static uint Mix(uint a, uint b, double k)
    {
        uint Part(int shift) => (uint)Math.Round((a >> shift & 255) + ((b >> shift & 255) - (double)(a >> shift & 255)) * k) << shift;
        return 0xFF000000 | Part(16) | Part(8) | Part(0);
    }
}

/// Every scene as a picture, to look at changes without waiting for a chat to fail.
static class Shots
{
    public static void Write(string folder)
    {
        Directory.CreateDirectory(folder);
        static Session S(string project, Mood mood, string name, double age, string? reason = null, string host = "", bool background = false) =>
            new(project + name, project, mood, reason, name, age, host, background);
        Session moonbase = S("moonbase", Mood.Working, "Airlock keeps beeping at night", 780), kite = S("kite", Mood.Working, "Tail length", 20, host: "mainframe");
        Session lighthouse = S("lighthouse", Mood.Working, "Rotate the lamp schedule", 130, host: "attic"), teapot = S("teapot", Mood.Done, "Spout angle calculator", 2460);
        Session paperclips = S("paperclips", Mood.Failed, "Count them all again", 300, "API error", "attic"), asks = S("moonbase", Mood.Needs, "Lunar rover parking", 45, "permission?");
        Session orchard = S("orchard", Mood.Done, "Prune the apple notes", 4000, host: "mainframe");
        Session longName = S("a-very-long-project-name", Mood.Done, "A title that goes on for rather longer than the panel is wide", 5400, background: true);
        Session[] crowd = [.. new[] { "harbour", "ferry", "compass", "lantern" }.Select((name, i) => S(name, Mood.Working, "Night crossing, part " + (i + 1), 3700 - i * 900, host: i % 2 == 0 ? "" : "attic"))];
        (string, double, int, List<Session>)[] scenes =
        [
            ("01-list", 0, 0, [moonbase, kite, paperclips, teapot]),
            ("02-needs", 25, 1, [asks, moonbase, teapot]),
            ("03-many", 0, 0, [moonbase, lighthouse, kite, paperclips, teapot, orchard, longName]),
            ("04-alone", 0, 0, [moonbase]),
            ("05-needs-moment", 3, 0, [asks, moonbase]),
            ("06-done-moment", 1, 0, [teapot with { Age = 1 }, moonbase]),
            ("07-failed-moment", 1, 0, [paperclips with { Age = 1 }]),
            ("08-idle", 0, 0, []),
            ("09-idle-down", 0, 4, []),
            ("10-rest", 0, 1, [paperclips, teapot]),
            ("11-rest-many", 0, 0, [paperclips, teapot, orchard, longName, S("kite", Mood.Done, "Tail length", 6500)]),
            ("12-crowd", 0, 1, [moonbase, lighthouse, kite, .. crowd, paperclips, teapot, orchard]),
            ("13-needs-two", 25, 0, [asks, S("teapot", Mood.Needs, "Which glaze", 200, "question?"), moonbase, lighthouse, teapot]),
            ("14-swell", 0.7, 0, [asks]),
            ("15-long", 3, 0, [S("a-very-long-project-name", Mood.Needs, "\u6771\u4eac\u306e\u5929\u6c17 and a title that goes on for rather longer than the panel is wide", 400, "permission?", "mainframe", true)]),
            ("16-opened", 0, 0, [teapot with { Age = 1 }, moonbase]), // never seen at work: not news
            ("17-untitled", 0, 0, [S("moonbase", Mood.Working, "", 5), S("teapot", Mood.Done, "", 70)]),
            ("18-lead-two", 0, 0, [moonbase, paperclips, orchard]),
            ("19-lead-lines", 0, 1, [moonbase, paperclips, teapot, orchard]),
            ("20-two-wide", 0, 0, [moonbase, kite, teapot, orchard]),
            ("21-three-wide", 0, 0, [moonbase, lighthouse, kite, teapot]),
            ("22-two-lines", 0, 1, [moonbase, kite, paperclips, teapot, orchard, longName]),
            ("23-band-two", 25, 1, [asks, moonbase, kite, paperclips, teapot]),
            ("24-twelve", 0, 0, [moonbase, lighthouse, kite, .. crowd, .. crowd.Select(x => x with { Id = x.Id + "b", Project = x.Project + "-two" }), S("anchor", Mood.Working, "Chain length", 50)]),
            ("25-both-over", 25, 0, [asks, moonbase, lighthouse, kite, .. crowd.Take(1), paperclips, teapot]),
            ("26-crowd-one-ended", 0, 0, [moonbase, lighthouse, kite, .. crowd.Take(2), paperclips]),
        ];
        foreach (var (name, at, down, sessions) in scenes)
        {
            var face = new Face(3);
            using var stage = new Stage(Surface.W, Surface.H);
            // News is only what is seen to happen, so the ones that end were at work a moment before.
            var away = new[] { "mainframe", "attic", "workshop-pi", "greenhouse" }.Take(down).ToList();
            if (!name.EndsWith("opened")) face.Draw(sessions.Select(x => x.Mood == Mood.Needs || x.Age < 30 && x.Mood is Mood.Done or Mood.Failed ? x with { Mood = Mood.Working, Age = 720 } : x).ToList(), away, 999.9);
            face.Draw(sessions, away, 1000);
            stage.Step(face.Draw(sessions, away, 1000 + at), 999.2); // a moment at which a glint is on its way
            stage.Save(Path.Combine(folder, name + ".png"));
        }
    }
}
