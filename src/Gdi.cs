using System.Runtime.InteropServices;

/// One cut of the typeface at one size. Rise is how far its baseline sits below the top of its cell.
sealed class Font(nint handle, float size, float rise)
{
    public readonly nint Handle = handle;
    public readonly float Size = size, Rise = rise;
}

/// The typeface: Bahnschrift, which ships with Windows, in its named weights and widths.
static unsafe class Type
{
    static readonly Dictionary<(int, float, int), Font> fonts = [];
    static readonly Dictionary<(Font, string), float> widths = [];
    static nint measuring;
    internal static nint Plain, Cut; // how a string is set: as it comes, or cut off with an ellipsis

    public static void Start()
    {
        if (measuring != 0) return;
        Gdi.Check(Gdi.GdiplusStartup(out _, new Gdi.StartupInput { Version = 1 }, 0));
        Gdi.Check(Gdi.GdipCreateBitmapFromScan0(1, 1, 0, Gdi.Format, null, out var one));
        Gdi.Check(Gdi.GdipGetImageGraphicsContext(one, out measuring));
        Gdi.GdipSetTextRenderingHint(measuring, 4);
        Gdi.Check(Gdi.GdipStringFormatGetGenericTypographic(out var generic));
        // 0x800 counts trailing spaces, 0x1000 keeps to one line, 0x4000 does not clip. 0x400 would turn off the fallback
        // to other fonts that titles in other scripts need.
        Gdi.GdipCloneStringFormat(generic, out Plain);
        Gdi.GdipSetStringFormatFlags(Plain, 0x800 | 0x1000 | 0x4000);
        Gdi.GdipCloneStringFormat(generic, out Cut);
        Gdi.GdipSetStringFormatFlags(Cut, 0x1000);
        Gdi.GdipSetStringFormatTrimming(Cut, 3);
    }

    /// weight: 300, 400, 600 or 700. width: 0 normal, 1 semi-condensed, 2 condensed.
    public static Font Get(int weight, float size, int width = 0)
    {
        if (fonts.TryGetValue((weight, size, width), out var font)) return font;
        Start();
        var name = "Bahnschrift" + weight switch { 300 => " Light", 600 => " SemiBold", _ => "" } + width switch { 1 => " SemiCondensed", 2 => " Condensed", _ => "" };
        if (name.Length > 31) name = name[..31]; // Windows keeps no more of a family's name
        var style = weight == 700 ? 1 : 0;
        if (Gdi.GdipCreateFontFamilyFromName(name, 0, out var family) != 0
            && Gdi.GdipCreateFontFamilyFromName(weight switch { 300 => "Segoe UI Light", 600 => "Segoe UI Semibold", _ => "Segoe UI" }, 0, out family) != 0)
            Gdi.Check(Gdi.GdipGetGenericFontFamilySansSerif(out family));
        Gdi.GdipGetCellAscent(family, style, out var ascent);
        Gdi.GdipGetEmHeight(family, style, out var em);
        Gdi.Check(Gdi.GdipCreateFont(family, size, style, 2, out var handle));
        return fonts[(weight, size, width)] = new Font(handle, size, size * ascent / Math.Max((ushort)1, em));
    }

    public static float Width(string s, Font f)
    {
        if (widths.TryGetValue((f, s), out var known)) return known;
        if (widths.Count > 4000) widths.Clear();
        Gdi.GdipMeasureString(measuring, s, s.Length, f.Handle, new Gdi.RectF { W = 100_000, H = 1000 }, Plain, out var box, out _, out _);
        return widths[(f, s)] = box.W;
    }
}

/// The picture: 960 x 640 units whatever the panel's real size, drawn by GDI+ straight into pixels that Windows can show.
sealed unsafe class Surface : IDisposable
{
    public const int W = 960, H = 640;
    public readonly int Width, Height;
    public readonly float Scale, Left, Top; // where a unit lands in pixels
    public readonly uint* Pixels;
    readonly nint bitmap, g;

    public Surface(int width, int height)
    {
        Type.Start();
        (Width, Height) = (width, height);
        Pixels = (uint*)NativeMemory.AllocZeroed((nuint)(width * height), 4);
        Gdi.Check(Gdi.GdipCreateBitmapFromScan0(width, height, width * 4, Gdi.Format, Pixels, out bitmap));
        Gdi.Check(Gdi.GdipGetImageGraphicsContext(bitmap, out g));
        Gdi.GdipSetSmoothingMode(g, 4);
        Gdi.GdipSetTextRenderingHint(g, 4); // smooth and unhinted: right for type this large
        Gdi.GdipSetPixelOffsetMode(g, 4);
        Scale = Math.Min(width / (float)W, height / (float)H);
        (Left, Top) = ((width - W * Scale) / 2, (height - H * Scale) / 2);
        Gdi.GdipTranslateWorldTransform(g, Left, Top, 0);
        Gdi.GdipScaleWorldTransform(g, Scale, Scale, 0);
    }

    public void Draw(List<Op> ops, uint ground)
    {
        Gdi.GdipGraphicsClear(g, ground);
        foreach (var o in ops)
        {
            if (Gdi.GdipCreateSolidFill(o.Colour, out var brush) != 0) continue;
            if (o.Text is null) Gdi.GdipFillRectangle(g, brush, o.X, o.Y, o.W, o.H);
            else
            {
                var cut = o.W > 0 && Type.Width(o.Text, o.Font!) > o.W;
                var box = new Gdi.RectF { X = o.X, Y = o.Y - o.Font!.Rise, W = cut ? o.W : 0, H = cut ? o.Font.Size * 1.4f : 0 };
                Gdi.GdipDrawString(g, o.Text, o.Text.Length, o.Font.Handle, box, cut ? Type.Cut : Type.Plain, brush);
            }
            Gdi.GdipDeleteBrush(brush);
        }
    }

    public void Dispose()
    {
        Gdi.GdipDeleteGraphics(g);
        Gdi.GdipDisposeImage(bitmap);
        NativeMemory.Free(Pixels);
    }
}

/// What is on the glass: the still picture, which melts into the next one when it changes, and the glints over it.
sealed unsafe class Stage : IDisposable
{
    const double Every = 4.8, Sweep = 1.6; // seconds from one glint to the next on a rule, and how long it takes to cross
    public readonly int Width, Height;
    public uint* Shown => shown;
    readonly Surface layer;
    readonly uint* shown, from;
    readonly long bytes;
    readonly List<(int Y, int Rows)> changed = [], lit = [];
    List<(float Y, double Lag)> glints = [];
    int key;
    bool fresh = true, melting;
    double began, length;
    uint mix; // how far the melt had got when it was last drawn

    public Stage(int width, int height)
    {
        (Width, Height, bytes) = (width, height, (long)width * height * 4);
        layer = new Surface(width, height);
        shown = (uint*)NativeMemory.AllocZeroed((nuint)bytes);
        from = (uint*)NativeMemory.AllocZeroed((nuint)bytes);
    }

    /// Takes the frame, if there is a new one, and moves on to now. Returns the bands of rows that changed.
    public List<(int Y, int Rows)> Step(Frame? frame, double now)
    {
        changed.Clear();
        if (frame is not null)
        {
            glints = frame.Glints;
            var next = frame.Key();
            if (fresh || next != key)
            {
                // The glints go on moving, so they are not part of the picture this one melts from.
                if (melting) Blend(mix);
                else foreach (var (y, rows) in lit) Buffer.MemoryCopy(layer.Pixels + (long)y * Width, shown + (long)y * Width, (long)rows * Width * 4, (long)rows * Width * 4);
                lit.Clear();
                Buffer.MemoryCopy(shown, from, bytes, bytes);
                layer.Draw(frame.Ops, frame.Ground);
                (key, began, length, melting) = (next, now, fresh ? 0 : frame.Fade, true);
                fresh = false;
            }
        }
        if (fresh) return changed;
        if (melting)
        {
            var t = length <= 0 ? 1 : Math.Clamp((now - began) / length, 0, 1);
            if (t >= 1)
            {
                Buffer.MemoryCopy(layer.Pixels, shown, bytes, bytes);
                melting = false;
            }
            else Blend(mix = (uint)(t * t * (3 - 2 * t) * 256));
            lit.Clear();
            Glint(now);
            changed.Clear();
            changed.Add((0, Height));
            return changed;
        }
        foreach (var (y, rows) in lit)
        {
            Buffer.MemoryCopy(layer.Pixels + (long)y * Width, shown + (long)y * Width, (long)rows * Width * 4, (long)rows * Width * 4);
            changed.Add((y, rows));
        }
        lit.Clear();
        Glint(now);
        return changed;
    }

    void Blend(uint k)
    {
        uint* a = from, b = layer.Pixels;
        var keep = 256 - k;
        for (long i = 0, n = (long)Width * Height; i < n; i++)
            shown[i] = 0xFF000000 | ((a[i] & 0xFF00FF) * keep + (b[i] & 0xFF00FF) * k) >> 8 & 0xFF00FF | ((a[i] & 0x00FF00) * keep + (b[i] & 0x00FF00) * k) >> 8 & 0x00FF00;
    }

    /// A soft light that runs along a rule from left to right, then waits.
    void Glint(double now)
    {
        var rows = Math.Max(2, (int)Math.Round(4 * layer.Scale));
        foreach (var (at, lag) in glints)
        {
            var p = (now + lag) % Every / Sweep;
            var top = (int)Math.Round(layer.Top + (at + 1) * layer.Scale) - rows / 2;
            if (p >= 1 || top < 0 || top + rows > Height) continue;
            double left = layer.Left + 48 * layer.Scale, right = layer.Left + 912 * layer.Scale, half = 150 * layer.Scale;
            var centre = left + (right - left) * (p * p * (3 - 2 * p) * 1.3 - 0.15);
            var gain = Math.Min(1, Math.Min(p, 1 - p) * 8);
            for (var x = (int)Math.Max(left, centre - half); x < Math.Min(right, centre + half); x++)
            {
                var near = 1 - Math.Abs(x - centre) / half;
                var light = near * near * (3 - 2 * near) * gain;
                for (var row = 0; row < rows; row++)
                {
                    var k = (uint)(light * (row == 0 || row == rows - 1 ? 0.35 : 1) * 256);
                    var pixel = shown + (long)(top + row) * Width + x;
                    *pixel = 0xFF000000 | ((*pixel & 0xFF00FF) * (256 - k) + 0xF100E2 * k) >> 8 & 0xFF00FF | ((*pixel & 0x00FF00) * (256 - k) + 0x00EC00 * k) >> 8 & 0x00FF00;
                }
            }
            lit.Add((top, rows));
            changed.Add((top, rows));
        }
    }

    public void Save(string path)
    {
        Gdi.Check(Gdi.GdipCreateBitmapFromScan0(Width, Height, Width * 4, 0x22009, shown, out var picture)); // 32 bits, no alpha
        var png = new Guid("557CF406-1A04-11D3-9A73-0000F81EF32E");
        Gdi.Check(Gdi.GdipSaveImageToFile(picture, path, png, 0));
        Gdi.GdipDisposeImage(picture);
    }

    public void Dispose()
    {
        layer.Dispose();
        NativeMemory.Free(shown);
        NativeMemory.Free(from);
    }
}

static unsafe class Gdi
{
    public const int Format = 0xE200B; // 32 bits a pixel, alpha already multiplied in: what a window takes as it is
#pragma warning disable CS0649 // filled in by Windows, or meant to stay zero
    public struct StartupInput { public uint Version; public nint Callback; public int NoThread, NoCodecs; }
#pragma warning restore CS0649
    public struct RectF { public float X, Y, W, H; }

    public static void Check(int status) { if (status != 0) throw new InvalidOperationException($"GDI+ status {status}"); }

    const string G = "gdiplus";
    [DllImport(G)] public static extern int GdiplusStartup(out nint token, in StartupInput input, nint output);
    [DllImport(G)] public static extern int GdipCreateBitmapFromScan0(int w, int h, int stride, int format, void* scan0, out nint bitmap);
    [DllImport(G)] public static extern int GdipGetImageGraphicsContext(nint image, out nint graphics);
    [DllImport(G)] public static extern int GdipDeleteGraphics(nint graphics);
    [DllImport(G)] public static extern int GdipDisposeImage(nint image);
    [DllImport(G, CharSet = CharSet.Unicode)] public static extern int GdipSaveImageToFile(nint image, string path, in Guid encoder, nint options);
    [DllImport(G)] public static extern int GdipSetSmoothingMode(nint g, int mode);
    [DllImport(G)] public static extern int GdipSetTextRenderingHint(nint g, int hint);
    [DllImport(G)] public static extern int GdipSetPixelOffsetMode(nint g, int mode);
    [DllImport(G)] public static extern int GdipTranslateWorldTransform(nint g, float dx, float dy, int order);
    [DllImport(G)] public static extern int GdipScaleWorldTransform(nint g, float sx, float sy, int order);
    [DllImport(G)] public static extern int GdipGraphicsClear(nint g, uint argb);
    [DllImport(G)] public static extern int GdipCreateSolidFill(uint argb, out nint brush);
    [DllImport(G)] public static extern int GdipDeleteBrush(nint brush);
    [DllImport(G)] public static extern int GdipFillRectangle(nint g, nint brush, float x, float y, float w, float h);
    [DllImport(G, CharSet = CharSet.Unicode)] public static extern int GdipCreateFontFamilyFromName(string name, nint collection, out nint family);
    [DllImport(G)] public static extern int GdipGetGenericFontFamilySansSerif(out nint family);
    [DllImport(G)] public static extern int GdipGetCellAscent(nint family, int style, out ushort value);
    [DllImport(G)] public static extern int GdipGetEmHeight(nint family, int style, out ushort value);
    [DllImport(G)] public static extern int GdipCreateFont(nint family, float size, int style, int unit, out nint font);
    [DllImport(G)] public static extern int GdipStringFormatGetGenericTypographic(out nint format);
    [DllImport(G)] public static extern int GdipCloneStringFormat(nint format, out nint clone);
    [DllImport(G)] public static extern int GdipSetStringFormatFlags(nint format, int flags);
    [DllImport(G)] public static extern int GdipSetStringFormatTrimming(nint format, int trimming);
    [DllImport(G, CharSet = CharSet.Unicode)] public static extern int GdipDrawString(nint g, string s, int length, nint font, in RectF box, nint format, nint brush);
    [DllImport(G, CharSet = CharSet.Unicode)] public static extern int GdipMeasureString(nint g, string s, int length, nint font, in RectF box, nint format, out RectF size, out int characters, out int lines);
}
