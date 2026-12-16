/// 240x160 one-bit pixels, each 4x4 on the panel.
sealed class Canvas
{
    public const int W = 240, H = 160;
    const int Corner = 9;
    const uint Paper = 0xFFEEEFE4, Ink = 0xFF14140F;
    readonly bool[] bits = new bool[W * H];

    public void Clear() => Array.Clear(bits);

    /// Writes colours to pixels and says whether anything changed.
    public bool CopyTo(uint[] pixels, bool dark)
    {
        var changed = false;
        for (var i = 0; i < bits.Length; i++)
        {
            var colour = bits[i] != dark || Outside(i % W, i / W) ? Ink : Paper;
            changed |= pixels[i] != colour;
            pixels[i] = colour;
        }
        return changed;
    }

    // The rounded corners of an old Mac's screen.
    static bool Outside(int x, int y)
    {
        double dx = Corner - Math.Min(x, W - 1 - x) - 0.5, dy = Corner - Math.Min(y, H - 1 - y) - 0.5;
        return dx > 0 && dy > 0 && dx * dx + dy * dy > Corner * Corner;
    }

    public void Dot(int x, int y, bool on = true) { if (x is >= 0 and < W && y is >= 0 and < H) bits[y * W + x] = on; }

    public void Rect(double left, double top, int w, int h, bool on = true)
    {
        int x = (int)Math.Round(left), y = (int)Math.Round(top);
        for (var j = 0; j < h; j++) for (var i = 0; i < w; i++) Dot(x + i, y + j, on);
    }

    /// A filled box with rounded corners.
    public void Round(double left, double top, int w, int h, double r, bool on = true)
    {
        int x = (int)Math.Round(left), y = (int)Math.Round(top);
        r = Math.Min(r, Math.Min(w, h) / 2.0);
        for (var j = 0; j < h; j++)
            for (var i = 0; i < w; i++)
            {
                double dx = r - Math.Min(i, w - 1 - i) - 0.5, dy = r - Math.Min(j, h - 1 - j) - 0.5;
                if (dx <= 0 || dy <= 0 || dx * dx + dy * dy <= r * r) Dot(x + i, y + j, on);
            }
    }

    public void Disc(double x, double y, double r, bool on = true)
    {
        for (var j = (int)(y - r - 1); j <= y + r + 1; j++)
            for (var i = (int)(x - r - 1); i <= x + r + 1; i++)
                if ((i + .5 - x) * (i + .5 - x) + (j + .5 - y) * (j + .5 - y) <= r * r) Dot(i, j, on);
    }

    /// A curve from a to c, pulled towards b, with a round pen.
    public void Curve(double ax, double ay, double bx, double by, double cx, double cy, double pen)
    {
        for (var i = 0; i <= 60; i++)
        {
            double t = i / 60.0, u = 1 - t;
            Disc(u * u * ax + 2 * u * t * bx + t * t * cx, u * u * ay + 2 * u * t * by + t * t * cy, pen / 2);
        }
    }
    public void Line(double ax, double ay, double bx, double by, double pen) => Curve(ax, ay, (ax + bx) / 2, (ay + by) / 2, bx, by, pen);

    /// '#' is drawn, 'o' is cleared, '.' is see-through.
    public void Sprite(string[] rows, int x, int y, bool cutout = false)
    {
        for (var j = 0; j < rows.Length; j++)
            for (var i = 0; i < rows[j].Length; i++)
                if (rows[j][i] != '.') Dot(x + i, y + j, rows[j][i] == '#' && !cutout);
    }

    // ---- text, 14 pixels tall plus 2 for descenders ----
    public static int Width(string s) => s.Sum(c => Art.Glyph(c)[0].Length + 2) - 2;

    public static string Shorten(string s, int room)
    {
        if (Width(s) <= room) return s;
        while (s.Length > 0 && Width(s + "...") > room) s = s[..^1];
        return s + "...";
    }

    public void Text(string s, int x, int y, bool on = true)
    {
        foreach (var c in s)
        {
            var rows = Art.Glyph(c);
            Sprite(rows, x, y, cutout: !on);
            x += rows[0].Length + 2;
        }
    }
}
