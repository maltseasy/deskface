/// What the face is doing. Each number glides to its new value, so one expression melts into the next.
record struct Pose(double EyeW, double EyeH, double LookX, double LookY, double Brow, double Smile, double MouthW, double Open, double Y)
{
    public static Pose Glide(Pose a, Pose b, double k)
    {
        double To(double x, double y) => x + (y - x) * k;
        return new(To(a.EyeW, b.EyeW), To(a.EyeH, b.EyeH), To(a.LookX, b.LookX), To(a.LookY, b.LookY), To(a.Brow, b.Brow),
            To(a.Smile, b.Smile), To(a.MouthW, b.MouthW), To(a.Open, b.Open), To(a.Y, b.Y));
    }
}

/// Draws the most urgent mood as a Mac window: the project in the title bar, the face, and a line about it below.
sealed class Face
{
    const double ToastersAfter = 20; // seconds asleep
    const double Turn = 4;           // seconds each, when several sessions share the top mood
    const int Bar = 24, Floor = 137, Icon = 22;

    enum Eyes { Open, Glad, Shut, Crossed }

    Canvas c = null!;
    Mood? mood;
    HashSet<string> known = [];
    int first;
    double since = -1, last; // since: when the mood began or another session joined it
    Pose? pose;

    /// Returns true for a dark screen.
    public bool Draw(Canvas canvas, List<Session> sessions, int down, double now)
    {
        c = canvas;
        c.Clear();
        Mood? top = sessions.Count > 0 ? sessions.Min(x => x.Mood) : null;
        var group = sessions.Where(x => x.Mood == top).ToList();
        var joined = group.FindIndex(x => !known.Contains(x.Id));
        if (since < 0 || top != mood || joined >= 0) { since = now; first = Math.Max(0, joined); } // the newcomer is shown first
        mood = top;
        known = group.Select(x => x.Id).ToHashSet();
        var s = now - since;
        var step = Math.Clamp(now - last, 0, 0.2);
        last = now;

        if (group.Count == 0)
        {
            var dark = Asleep(s, step);
            Macs(sessions, null, down, 0, now);
            return dark;
        }
        var session = group[(first + (int)(s / Turn)) % group.Count];
        switch (top)
        {
            case Mood.Needs: Needs(s, step); break;
            case Mood.Failed: Failed(s, step); break;
            case Mood.Done: Done(s, step); break;
            default: Working(s, step); break;
        }
        Title(session.Project);
        var text = session.Mood switch { Mood.Needs => session.Reason ?? "needs you", Mood.Failed => session.Reason ?? "failed", Mood.Done => "all done", _ => "working" };
        var room = Canvas.W - 9 - 24 - Canvas.Width(text) - (session.Mood is Mood.Working or Mood.Failed ? Icon : 0);
        Caption(session.Mood, text, s, Macs(sessions, session, down, room, now));
        // A question flashes on arrival, then twice every ten seconds. Rests dark.
        return top == Mood.Needs && (s < 3 ? (int)(s * 4) % 2 == 0 : !(s % 10 < 0.8 && (int)(s * 5) % 2 == 1));
    }

    // ---- the window ----
    void Title(string project)
    {
        c.Rect(0, 0, Canvas.W, Bar, false);
        for (var y = 5; y <= 20; y += 3) c.Rect(7, y, Canvas.W - 14, 1);
        c.Rect(0, Bar, Canvas.W, 2);
        var name = Canvas.Shorten(project, Canvas.W - 44);
        var w = Canvas.Width(name);
        var left = (Canvas.W - w) / 2;
        c.Rect(left - 7, 2, w + 14, Bar - 3, false);
        c.Text(name, left, 5);
    }

    /// A small Mac for each session when there are several, and a dotted one for each machine out of reach. Returns their left edge.
    int Macs(List<Session> sessions, Session? current, int down, int room, double now)
    {
        var lift = sessions.Count < 2 ? 0 : 20; // the dotted ones move up when the row is taken
        var x = Canvas.W - 9;
        for (var i = 0; i < down; i++)
        {
            x -= 16;
            for (var j = 0; j < Art.Mac.Length; j++)
                for (var k = 0; k < Art.Mac[j].Length; k++)
                    if (Art.Mac[j][k] == '#' && (j + k) % 2 == 0 && !(j is > 1 and < 9 && k is > 1 and < 11)) c.Dot(x + k, Floor + 1 - lift + j);
        }
        if (sessions.Count < 2) return x;
        x = Canvas.W - 9;
        string More(int n) => n < sessions.Count ? "+" + Math.Min(99, sessions.Count - n) : "";
        int fit = Math.Min(6, sessions.Count);
        while (fit > 1 && fit * 16 + (fit < sessions.Count ? Canvas.Width(More(fit)) + 5 : 0) > room) fit--;
        foreach (var session in sessions.Take(fit).Reverse())
        {
            x -= 16;
            var y = Floor + (session == current ? -1 : 1); // the one being shown stands up
            c.Sprite(Art.Mac, x, y);
            if (session.Mood == Mood.Working)
            {
                var typed = (int)(now * 7 + x) % 16; // three lines of text, then again
                for (var n = 0; n < typed; n++) if (n % 5 < 5 - n / 5 % 2) c.Dot(x + 4 + n % 5, y + 3 + n / 5 * 2);
            }
            else c.Sprite(session.Mood switch { Mood.Needs => Art.Alert, Mood.Failed => Art.Sad, _ => Art.Happy }, x + 3, y + 3);
        }
        if (fit < sessions.Count)
        {
            x -= Canvas.Width(More(fit)) + 5;
            c.Text(More(fit), x, Floor);
        }
        return x;
    }

    void Caption(Mood mood, string text, double s, int macs)
    {
        var icon = mood is Mood.Working or Mood.Failed ? Icon : 0;
        var w = Canvas.Width(text) + icon;
        var left = macs > Canvas.W - 10 ? (Canvas.W - w) / 2 : Math.Max(14, Math.Min((Canvas.W - w) / 2, (macs - w) / 2));
        if (mood == Mood.Needs)
        {
            // Spoken: a balloon with its tail towards the mouth.
            c.Round(left - 8, Floor - 4, w + 16, 23, 7);
            for (var i = 0; i < 7; i++) c.Rect(Math.Min(112, left + w - 12) + i / 2, Floor - 5 - i, 9 - i, 1);
            c.Text(text, left, Floor, false);
            return;
        }
        c.Text(text, left + icon, Floor);
        if (mood == Mood.Failed)
        {
            c.Sprite(Art.Bomb, left - 1, Floor - 2);
            if (s % 0.4 < 0.2) foreach (var (a, b) in new[] { (13, 2), (15, 0), (16, 3), (12, 4) }) c.Dot(left - 1 + a, Floor - 2 + b);
        }
        if (mood == Mood.Working) Ball(left + 8, Floor + 7, s);
    }

    /// The old black and white beach ball.
    void Ball(int x, int y, double s)
    {
        c.Disc(x, y, 8);
        for (var j = -8; j < 8; j++)
            for (var i = -8; i < 8; i++)
            {
                double a = i + .5, b = j + .5;
                if (a * a + b * b < 43 && (int)Math.Floor((Math.Atan2(b, a) - s * 2.4) / (Math.PI / 2)) % 2 == 0) c.Dot(x + i, y + j, false);
            }
    }

    // ---- the face ----
    void Show(Pose target, double step, Eyes left, Eyes right, double speed = 14)
    {
        var p = pose is { } from ? Pose.Glide(from, target, 1 - Math.Exp(-step * speed)) : target;
        pose = p;
        Eye(80, left, p);
        Eye(160, right, p);
        double nx = 122 + p.LookX * 0.35, ny = 43 + p.Y + p.LookY * 0.35;
        c.Line(nx, ny, nx, ny + 37, 6);
        c.Line(nx, ny + 37, nx - 8, ny + 37, 6);
        double mx = 120 + p.LookX * 0.2, my = 101 + p.Y;
        if (p.Open > 0.25)
        {
            int w = (int)(p.MouthW * 2 + 4), h = (int)(22 * p.Open);
            c.Round(mx - w / 2, my - h / 2, w, h, 12);
            if (h > 11) c.Round(mx - w / 2 + 5, my - h / 2 + 5, w - 10, h - 10, 8, false);
        }
        else c.Curve(mx - p.MouthW, my - p.Smile * 7, mx, my + p.Smile * 13, mx + p.MouthW, my - p.Smile * 7, 6);
    }

    void Eye(int at, Eyes kind, Pose p)
    {
        double x = at + p.LookX, y = 54 + p.Y + p.LookY;
        switch (kind)
        {
            case Eyes.Glad: c.Curve(x - 11, y + 5, x, y - 14, x + 11, y + 5, 6); return;
            case Eyes.Shut: c.Curve(x - 11, y - 2, x, y + 11, x + 11, y - 2, 5); return;
            case Eyes.Crossed: c.Line(x - 9, y - 9, x + 9, y + 9, 6); c.Line(x - 9, y + 9, x + 9, y - 9, 6); return;
        }
        int w = (int)Math.Round(p.EyeW), h = Math.Max(4, (int)Math.Round(p.EyeH));
        c.Round(x - w / 2.0, y - h / 2.0, w, h, w > 10 ? 6 : 3);
        if (w > 10 && h > 14) c.Round(x + w / 2.0 - 7, y - h / 2.0 + 4, 4, 6, 2, false); // a glint
        if (p.Brow > 0.2)
        {
            var side = at < 120 ? -1 : 1;
            var top = y - 16 - p.Brow * 4;
            c.Curve(x - 10, top + (side < 0 ? 3 : 0), x, top - 4, x + 10, top + (side > 0 ? 3 : 0), 4);
        }
    }

    // Closed for a moment every few seconds, with the odd double blink.
    static bool Blinking(double t) => t % 4.3 < 0.12 || (t % 12.9 > 8.6 && t % 4.3 is > 0.3 and < 0.42);

    // ---- moods ----
    void Working(double s, double step)
    {
        // Reads line by line down a page; now and then looks up at you.
        double t = s % 21, line = t % 2.6;
        var up = t > 18.2;
        var x = up ? 0 : line < 2.2 ? Math.Floor(line / 2.2 * 6) * 4 - 10 : -10;
        var y = up ? 0 : 1 + (int)(t / 2.6) % 4 * 2;
        var blink = s > 1 && Blinking(s);
        Show(new(8, blink ? 4 : up ? 22 : 18, x, y, up ? 0.6 : 0, up ? 0.7 : 0.12, up ? 24 : 17, 0, 0), step, Eyes.Open, Eyes.Open, blink ? 40 : 16);
        if (t is > 8 and < 12.5) // tongue out: concentrating
        {
            var wag = (int)Math.Round(Math.Sin(s * 5));
            c.Round(121 + x * 0.2 + wag, 100, 16, 18, 8);
            c.Round(124 + x * 0.2 + wag, 100, 10, 15, 5, false);
            c.Rect(128 + x * 0.2 + wag, 103, 2, 6);
            c.Line(104 + x * 0.2, 101, 138 + x * 0.2, 101, 6);
        }
    }

    void Needs(double s, double step)
    {
        var hop = s % 5 < 0.8 ? Math.Abs(Math.Sin(s % 5 / 0.4 * Math.PI)) * 6 : 0;
        var glance = s % 7 is > 4 and < 5 ? -5 : s % 7 is > 5 and < 5.8 ? 5 : 0;
        Show(new(14, s > 1 && Blinking(s) ? 4 : 25, glance, 1, 1, 0, 11, 1, -hop + 2), step, Eyes.Open, Eyes.Open, 24);
    }

    void Done(double s, double step)
    {
        var bounce = s < 2.4 ? Math.Abs(Math.Sin(s / 0.4 * Math.PI)) * 7 * (1 - s / 2.4) : 0;
        var t = s % 7;
        var glad = s < 2.4 || t > 5.4;
        var wink = !glad && t is > 3 and < 3.9;
        Show(new(8, Blinking(s) ? 4 : 22, 0, 0, 0, 1, 33, 0, -bounce), step, glad ? Eyes.Glad : Eyes.Open, glad || wink ? Eyes.Glad : Eyes.Open, 20);
        Confetti(s);
        (int X, int Y)[] sparkles = [(30, 46), (208, 42), (42, 104), (200, 100), (20, 76), (222, 72)];
        if (s > 3)
            for (var i = 0; i < sparkles.Length; i++)
            {
                var r = (int)(Math.Sin((s * 0.35 + i * 0.37) % 1 * Math.PI * 2) * 7);
                if (r > 0) Star(sparkles[i].X, sparkles[i].Y, r);
            }
    }

    void Star(int x, int y, int r)
    {
        for (var i = -r; i <= r; i++)
        {
            var w = (r - Math.Abs(i)) / 3; // four points, pinched at the waist
            c.Rect(x + i, y - w, 1, w * 2 + 1);
            c.Rect(x - w, y + i, w * 2 + 1, 1);
        }
    }

    void Confetti(double s)
    {
        if (s > 4) return;
        for (var i = 0; i < 56; i++)
        {
            double R(int n) => Math.Abs(Math.Sin(i * 12.9898 + n * 78.233) * 43758.5453) % 1;
            var side = i % 2 == 0 ? 1 : -1;
            var x = (side > 0 ? 0 : Canvas.W) + side * (10 + R(1) * 70) * (1 - Math.Exp(-s * 1.6)) * 1.25;
            var y = 130 - (110 + R(2) * 110) * s + 95 * s * s;
            if (y < Bar + 4 || y > Floor - 8 || (x is > 58 and < 178 && y is > 26 and < 116)) continue; // not over the face
            var flip = (int)(s * 9 + i) % 3;
            c.Rect(x, y, flip == 0 ? 2 : 5, flip == 1 ? 2 : 5);
            if (i % 3 == 0 && flip == 2) c.Rect(x + 1, y + 1, 3, 3, false);
        }
    }

    void Failed(double s, double step)
    {
        var shake = s < 0.6 ? Math.Sin(s * 45) * 5 * (1 - s / 0.6) : 0;
        Show(new(8, 22, shake, 0, 0, -0.75, 27, 0, Math.Sin(s * 1.5) + 1), step, Eyes.Crossed, Eyes.Crossed, 30);
        var t = s % 3.2; // a tear swells, then falls
        double size = Math.Min(1, t / 0.9) * 4, y = 74 + (t > 0.9 ? (t - 0.9) * (t - 0.9) * 55 : 0);
        if (size < 1.5 || y > Floor - 12) return;
        c.Disc(178, y, size);
        for (var i = 0; i < size * 2; i++) c.Rect(178 - (size * 2 - i) / 3, y - size * 0.6 - i, (int)Math.Max(1, (size * 2 - i) * 2 / 3), 1);
        if (size > 3) c.Rect(176, y, 1, 2, false);
    }

    bool Asleep(double s, double step)
    {
        if (s > ToastersAfter) { pose = null; return Toasters(s - ToastersAfter); }
        var breath = Math.Sin(s * 1.6);
        Show(new(8, 4, 0, 0, 0, 0, 5, 0.5 + breath * 0.12, 14 + breath * 1.5), step, Eyes.Shut, Eyes.Shut, 6);
        // A moon, and stars that come and go.
        c.Disc(32, 32, 14);
        c.Disc(38, 28, 12, false);
        (int X, int Y)[] stars = [(66, 20), (20, 74), (104, 12), (46, 128), (212, 96), (164, 132), (142, 22), (14, 112)];
        for (var i = 0; i < stars.Length; i++) Star(stars[i].X, stars[i].Y, Math.Sin(s * 1.1 + i * 2.1) > 0.3 ? 3 : 1);
        for (var i = 0; i < 3; i++)
        {
            var p = (s / 5 + i / 3.0) % 1;
            var size = 6 + (int)(p * 10);
            double x = 180 + p * 36 + Math.Sin(p * 9) * 4, y = 50 - p * 44;
            c.Rect(x, y, size, 2);
            c.Rect(x, y + size - 2, size, 2);
            c.Line(x + size - 1.5, y + 1.5, x + 1.5, y + size - 1.5, 2.6);
        }
        return true;
    }

    static readonly (int X, int Y, int Speed)[] Flight = [(0, 0, 30), (180, 24, 30), (84, 112, 30), (270, 140, 30), (200, 16, 38), (300, 80, 24)];
    bool Toasters(double s)
    {
        for (var i = 0; i < Flight.Length; i++)
        {
            // Down and to the left, wrapping well outside the screen.
            var x = (int)Math.Round(Wrap(Flight[i].X - s * Flight[i].Speed, 352) - 56);
            var y = (int)Math.Round(Wrap(Flight[i].Y + s * Flight[i].Speed * 0.5, 224) - 44);
            if (i > 3) { c.Sprite(Art.Toast, x, y); continue; }
            c.Sprite(Art.Toaster, x, y);
            var (dy, wing) = Art.Wings[new[] { 0, 1, 2, 1 }[(int)(s * 7 + i) % 4]];
            // Cut a dark edge first so the wing reads against the body.
            foreach (var (ex, ey) in new[] { (-2, 0), (2, 0), (0, -2), (0, 2), (-1, -1), (1, 1), (-1, 1), (1, -1) }) c.Sprite(wing, x + 18 + ex, y + dy + ey, cutout: true);
            c.Sprite(wing, x + 18, y + dy);
        }
        return true;
    }
    static double Wrap(double v, double n) => (v % n + n) % n;
}

/// Every scene as a picture, to look at changes without waiting for a session to fail.
static class Shots
{
    public static void Write(string folder)
    {
        Directory.CreateDirectory(folder);
        static Session S(string project, Mood mood, string? reason = null) => new(project, project, mood, reason);
        List<Session> work = [S("moonbase", Mood.Working)], done = [S("teapot", Mood.Done), S("moonbase", Mood.Working)];
        List<Session> needs = [S("moonbase", Mood.Needs, "permission?"), S("teapot", Mood.Working)];
        (string, double, int, List<Session>)[] scenes =
        [
            ("working", 1.2, 0, work),
            ("working-tongue", 9.5, 0, work),
            ("working-up", 19.5, 0, [S("moonbase", Mood.Working), S("teapot", Mood.Working), S("deskface", Mood.Working)]),
            ("needs", 3.5, 0, needs),
            ("needs-flash", 0.3, 0, [S("moonbase", Mood.Needs, "question?")]),
            ("needs-full", 3.5, 2, [.. needs, S("a", Mood.Done), S("b", Mood.Failed), S("d", Mood.Working), S("e", Mood.Working), S("f", Mood.Working)]),
            ("done", 1, 0, done),
            ("done-long", 5, 0, [S("a-very-long-project-name", Mood.Done)]),
            ("failed", 1.6, 1, [S("paperclips", Mood.Failed, "API error")]),
            ("asleep", 3, 2, []),
            ("toasters", 27.1, 0, []),
        ];
        foreach (var (name, at, down, sessions) in scenes)
        {
            var canvas = new Canvas();
            var face = new Face();
            var pixels = new uint[Canvas.W * Canvas.H];
            var dark = false;
            for (var i = 0; i <= at * 30; i++) dark = face.Draw(canvas, sessions, down, 100 + i / 30.0);
            canvas.CopyTo(pixels, dark);
            using var f = new BinaryWriter(File.Create(Path.Combine(folder, name + ".bmp")));
            f.Write("BM"u8); f.Write(54 + pixels.Length * 4); f.Write(0); f.Write(54);
            f.Write(40); f.Write(Canvas.W); f.Write(-Canvas.H); f.Write((short)1); f.Write((short)32);
            for (var i = 0; i < 6; i++) f.Write(0);
            foreach (var p in pixels) f.Write(p);
        }
    }
}
