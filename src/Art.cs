/// Pixel art: '#' is drawn, 'o' is cleared, '.' is see-through. Toasters and letters are kept at half size and
/// doubled with their corners rounded off.
static class Art
{
    public static readonly string[] Toaster = Double([
        "....##############....",
        "..##oooooooooooooo##..",
        ".#ooo##########oooo#..",
        ".#oooooooooooooooooo#.",
        ".####################.",
        ".#oooooooooooooo#ooo#.",
        ".#oooooooooooooo#ooo#.",
        ".#oooooooooooooo#o####",
        ".#oooooooooooooo#o####",
        ".#oooooooooooooo#ooo#.",
        ".#oooooooooooooo#ooo#.",
        ".#oooooooooooooo#ooo#.",
        "..##################..",
        "...###..........###...",
    ]);
    public static readonly string[] Toast = Double([
        "...########...",
        "..##########..",
        ".############.",
        ".##oooooooo##.",
        "..#oooooooo#..",
        "..#oooooooo#..",
        "..#oooooooo#..",
        "..#oooooooo#..",
        "..##########..",
        "...########...",
    ]);
    /// Up, level and down, with where the top row sits against the body.
    public static readonly (int Dy, string[] Rows)[] Wings =
    [
        (-16, Double([
            "..........###.",
            ".......######.",
            ".....########.",
            "...#########..",
            "..##########..",
            ".##########...",
            ".#########....",
            ".########.....",
            ".#######......",
            ".######.......",
            ".#####........",
            "..###.........",
        ])),
        (2, Double([
            "..............",
            ".....########.",
            "..############",
            ".#############",
            ".############.",
            ".##########...",
            "..######......",
        ])),
        (10, Double([
            "..###.........",
            ".######.......",
            ".########.....",
            ".#########....",
            "..#########...",
            "...#########..",
            ".....#######..",
            ".......#####..",
            ".........###..",
        ])),
    ];

    /// One small Mac per session. Its screen is 7x5, at 3,3.
    public static readonly string[] Mac = [
        ".###########.",
        "#ooooooooooo#",
        "#o#########o#",
        "#o#ooooooo#o#",
        "#o#ooooooo#o#",
        "#o#ooooooo#o#",
        "#o#ooooooo#o#",
        "#o#ooooooo#o#",
        "#o#########o#",
        "#ooooooooooo#",
        "#oooooo####o#",
        "#ooooooooooo#",
        ".###########.",
        ".#ooooooooo#.",
        ".###########.",
    ];
    public static readonly string[] Happy = [".......", ".#...#.", ".......", ".#...#.", "..###.."];
    public static readonly string[] Sad = [".#...#.", "..#.#..", "...#...", "..#.#..", ".#...#."];
    public static readonly string[] Alert = ["###o###", "###o###", "###o###", "#######", "###o###"];
    public static readonly string[] Bomb = [
        "..........##....",
        ".........#..#...",
        "........#....#..",
        "......###.......",
        "......###.......",
        "....#######.....",
        "...#########....",
        "..###oo######...",
        "..##oo#######...",
        ".###o#########..",
        ".#############..",
        ".#############..",
        "..###########...",
        "..###########...",
        "...#########....",
        "....#######.....",
    ];

    /// Twice the size: a corner is filled when the two pixels beside it agree (Scale2x).
    static string[] Double(string[] a)
    {
        char At(int x, int y) => y < 0 || y >= a.Length || x < 0 || x >= a[0].Length ? '.' : a[y][x];
        var big = new string[a.Length * 2];
        for (var y = 0; y < a.Length; y++)
        {
            string top = "", bottom = "";
            for (var x = 0; x < a[0].Length; x++)
            {
                char p = At(x, y), up = At(x, y - 1), left = At(x - 1, y), right = At(x + 1, y), down = At(x, y + 1);
                var flat = up == down || left == right;
                top += $"{(!flat && left == up ? left : p)}{(!flat && up == right ? right : p)}";
                bottom += $"{(!flat && left == down ? left : p)}{(!flat && down == right ? right : p)}";
            }
            (big[y * 2], big[y * 2 + 1]) = (top, bottom);
        }
        return big;
    }

    /// The common public 5x7 column font, ASCII 32-126: five bytes a glyph, low bit at the top.
    const string FontHex =
        "0000000000 00005f0000 0007000700 147f147f14 242a7f2a12 2313086462 3649562050 0008070300 " +
        "001c224100 0041221c00 2a1c7f1c2a 08083e0808 0080703000 0808080808 0000606000 2010080402 " +
        "3e5149453e 00427f4000 7249494946 2141494d33 1814127f10 2745454539 3c4a494931 4121110907 " +
        "3649494936 464949291e 0000140000 0040340000 0008142241 1414141414 0041221408 0201590906 " +
        "3e415d594e 7c1211127c 7f49494936 3e41414122 7f4141413e 7f49494941 7f09090901 3e41415173 " +
        "7f0808087f 00417f4100 2040413f01 7f08142241 7f40404040 7f021c027f 7f0408107f 3e4141413e " +
        "7f09090906 3e4151215e 7f09192946 2649494932 03017f0103 3f4040403f 1f2040201f 3f4038403f " +
        "6314081463 0304780403 6159494d43 007f414141 0204081020 004141417f 0402010204 4040404040 " +
        "0003070800 2054547840 7f28444438 3844444428 384444287f 3854545418 00087e0902 18a4a49c78 " +
        "7f08040478 00447d4000 2040403d00 7f10284400 00417f4000 7c04780478 7c08040478 3844444438 " +
        "fc18242418 18242418fc 7c08040408 4854545424 04043f4424 3c4040207c 1c2040201c 3c4030403c " +
        "4428102844 4c9090907c 4464544c44 0008364100 0000770000 0041360800 0201020402";

    /// Made bold and proportional, like a Mac menu. m, w, M and W would fill in, so they are drawn wide.
    static readonly string[][] Glyphs = FontHex.Split(' ').Select((hex, i) => Draw((char)(32 + i) switch
    {
        'm' => (byte[])[0x7c, 0x7c, 0x04, 0x7c, 0x78, 0x04, 0x7c, 0x78],
        'w' => [0x3c, 0x7c, 0x40, 0x3c, 0x7c, 0x40, 0x7c, 0x3c],
        'M' => [0x7f, 0x7f, 0x06, 0x0c, 0x06, 0x7f, 0x7f],
        'W' => [0x3f, 0x7f, 0x60, 0x38, 0x60, 0x7f, 0x3f],
        _ => Bold(Convert.FromHexString(hex).AsSpan().Trim((byte)0)),
    })).ToArray();

    static string[] Draw(byte[] columns) =>
        Double(Enumerable.Range(0, 8).Select(b => string.Concat(columns.Select(c => (c >> b & 1) != 0 ? '#' : '.'))).ToArray());

    static byte[] Bold(ReadOnlySpan<byte> thin)
    {
        if (thin.IsEmpty) return [0, 0, 0];
        var wide = new byte[thin.Length + 1];
        for (var x = 0; x < thin.Length; x++) { wide[x] |= thin[x]; wide[x + 1] |= thin[x]; }
        return wide;
    }

    public static string[] Glyph(char c) => Glyphs[(c is >= ' ' and <= '~' ? c : '?') - ' '];
}
