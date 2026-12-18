using System.Runtime.InteropServices;

/// The window that owns the Hagibis panel. It finds the panel by its hardware id and once a second checks
/// that it still covers it, which takes care of unplugging, sleep, resolution and layout changes alike.
sealed unsafe class Panel(Sessions sessions, Func<bool> keepGoing)
{
    const string HardwareId = "DRS2555";

    static Panel? self;
    static readonly long started = System.Diagnostics.Stopwatch.GetTimestamp();
    readonly Face face = new(sessions.Machines);
    Stage? stage;
    nint window;
    RECT place;
    bool present, dirty, hurry;
    int tick;

    public void Run()
    {
        self = this;
        SetProcessDpiAwarenessContext(-4); // real pixels on every monitor
        fixed (char* name = "deskface")
        {
            var cls = new WNDCLASS { proc = &Proc, instance = GetModuleHandleW(null), name = name, cursor = LoadCursorW(0, 32512) };
            if (RegisterClassW(&cls) == 0) throw new InvalidOperationException("RegisterClass failed");
            // Topmost, never focused, absent from the taskbar and Alt+Tab.
            window = CreateWindowExW(0x08000088, name, name, 0x80000000, 0, 0, 1, 1, 0, 0, cls.instance, 0);
        }
        if (window == 0) throw new InvalidOperationException("CreateWindow failed");
        SetTimer(window, 1, 33, 0);
        while (GetMessageW(out var m, 0, 0, 0) > 0) DispatchMessageW(m);
    }

    void Tick()
    {
        if (tick++ % 30 == 0)
        {
            if (!keepGoing()) { PostQuitMessage(0); return; }
            Settle();
        }
        if (!present || place.Width <= 0 || place.Height <= 0) return;
        if (stage is null || stage.Width != place.Width || stage.Height != place.Height)
        {
            stage?.Dispose();
            stage = new Stage(place.Width, place.Height);
            (dirty, hurry) = (true, true);
        }
        // A fine clock, for the glints to move evenly. The list itself is read ten times a second.
        var now = 1000 + System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalSeconds;
        Frame? frame = null;
        if (hurry || tick % 3 == 0)
        {
            var (list, down) = sessions.Now();
            frame = face.Draw(list, down, now);
            hurry = frame.Hurry;
        }
        var changed = stage.Step(frame, now);
        if (dirty) { dirty = false; Paint(0, stage.Height); }
        else foreach (var (y, rows) in changed) Paint(y, rows);
    }

    void Settle()
    {
        var found = Find(out var where);
        if (found != present || !where.Equals(place)) Log.Write(found ? $"panel found, {where.Width}x{where.Height}" : "panel gone, waiting for it");
        present = found;
        place = where;
        if (!found) { ShowWindow(window, 0); return; }
        GetWindowRect(window, out var mine);
        if (!mine.Equals(where) || !IsWindowVisible(window)) dirty = true;
        // Re-asserted every time: another topmost window, such as a taskbar, may have come over it.
        SetWindowPos(window, -1, where.Left, where.Top, where.Width, where.Height, 0x0010 | 0x0040 | 0x0200);
        // A window that opens on the panel would be lost behind the face. Not while something is being dragged.
        if ((GetAsyncKeyState(1) & 0x8000) == 0) EnumWindows(&Evict, 0);
    }

    static bool Find(out RECT where)
    {
        where = default;
        var adapter = new DISPLAY_DEVICE { size = sizeof(DISPLAY_DEVICE) };
        for (uint i = 0; EnumDisplayDevicesW(null, i, &adapter, 0) != 0; i++)
        {
            if ((adapter.flags & 1) == 0) continue; // not part of the desktop
            var monitor = new DISPLAY_DEVICE { size = sizeof(DISPLAY_DEVICE) };
            for (uint j = 0; EnumDisplayDevicesW((char*)adapter.name, j, &monitor, 0) != 0; j++)
            {
                if (!new string((char*)monitor.id).Contains(HardwareId)) continue;
                var mode = new DEVMODE { size = (ushort)sizeof(DEVMODE) };
                if (EnumDisplaySettingsW((char*)adapter.name, -1, &mode) == 0) continue;
                where = new RECT { Left = mode.x, Top = mode.y, Right = mode.x + (int)mode.width, Bottom = mode.y + (int)mode.height };
                return true;
            }
        }
        return false;
    }

    /// Moves other programs' windows off the panel, to the main screen.
    [UnmanagedCallersOnly]
    static int Evict(nint other, nint _)
    {
        var p = self!;
        if (other == p.window || IsWindowVisible(other) == false || IsIconic(other) || GetWindowTextLengthW(other) == 0) return 1;
        if (GetWindow(other, 4) != 0 || (GetWindowLongW(other, -20) & 0x88) != 0) return 1; // owned, tool or topmost
        if (DwmGetWindowAttribute(other, 14, out var cloaked, 4) == 0 && cloaked != 0) return 1;
        GetWindowRect(other, out var r);
        int x = (r.Left + r.Right) / 2, y = (r.Top + r.Bottom) / 2;
        if (x < p.place.Left || x >= p.place.Right || y < p.place.Top || y >= p.place.Bottom) return 1;
        var name = stackalloc char[64];
        if (new string(name, 0, GetClassNameW(other, name, 64)) is "Progman" or "WorkerW" or "Shell_SecondaryTrayWnd") return 1;
        SetWindowPos(other, 0, 80, 80, 0, 0, 0x0001 | 0x0004 | 0x0010 | 0x4000);
        return 1;
    }

    /// Puts some rows of the picture on the glass.
    void Paint(int y, int rows)
    {
        var dc = GetDC(window);
        var info = new BITMAPINFOHEADER { size = 40, width = stage!.Width, height = -rows, planes = 1, bits = 32 };
        StretchDIBits(dc, 0, y, stage.Width, rows, 0, 0, stage.Width, rows, stage.Shown + (long)y * stage.Width, &info, 0, 0x00CC0020);
        ReleaseDC(window, dc);
    }

    void Click() => sessions.Dismiss();

    [UnmanagedCallersOnly]
    static nint Proc(nint hwnd, uint message, nint w, nint l)
    {
        switch (message)
        {
            case 0x0113: self!.Tick(); return 0;    // WM_TIMER
            case 0x000F: self!.dirty = true; break; // WM_PAINT
            case 0x007E: self!.tick = 0; return 0;  // WM_DISPLAYCHANGE: look now
            case 0x0021: return 3;                  // WM_MOUSEACTIVATE: never take focus
            case 0x0201: self!.Click(); return 0;   // WM_LBUTTONDOWN
            case 0x0010: return 0;                  // WM_CLOSE
        }
        return DefWindowProcW(hwnd, message, w, l);
    }

    // ---- Win32 ----
    struct RECT { public int Left, Top, Right, Bottom; public readonly int Width => Right - Left; public readonly int Height => Bottom - Top; }
    struct MSG { public nint hwnd; public uint message; public nint w, l; public uint time; public int x, y; }
    struct WNDCLASS { public uint style; public delegate* unmanaged<nint, uint, nint, nint, nint> proc; public int a, b; public nint instance, icon, cursor, brush; public char* menu, name; }
    struct BITMAPINFOHEADER { public int size, width, height; public ushort planes, bits; public int compression, image, xppm, yppm, used, important; }
    struct DISPLAY_DEVICE { public int size; public fixed ushort name[32], text[128]; public uint flags; public fixed ushort id[128], key[128]; }
    struct DEVMODE
    {
        public fixed ushort device[32]; public ushort spec, driver, size, extra; public uint fields;
        public int x, y; public uint orientation, fixedOutput; public short color, duplex, yres, tt, collate;
        public fixed ushort form[32]; public ushort logPixels; public uint bpp, width, height, flags, frequency;
        public uint i1, i2, i3, i4, i5, i6, i7, i8;
    }

    const string User = "user32", Gdi = "gdi32";
    [DllImport(User)] static extern int SetProcessDpiAwarenessContext(nint c);
    [DllImport("kernel32")] static extern nint GetModuleHandleW(char* n);
    [DllImport(User)] static extern nint LoadCursorW(nint i, nint n);
    [DllImport(User)] static extern ushort RegisterClassW(WNDCLASS* c);
    [DllImport(User)] static extern nint CreateWindowExW(uint ex, char* c, char* t, uint s, int x, int y, int w, int h, nint p, nint m, nint i, nint d);
    [DllImport(User)] static extern nint DefWindowProcW(nint h, uint m, nint w, nint l);
    [DllImport(User)] static extern nint SetTimer(nint h, nint id, uint ms, nint f);
    [DllImport(User)] static extern int GetMessageW(out MSG m, nint h, uint a, uint b);
    [DllImport(User)] static extern nint DispatchMessageW(in MSG m);
    [DllImport(User)] static extern void PostQuitMessage(int c);
    [DllImport(User)] static extern int ShowWindow(nint h, int c);
    [DllImport(User)] static extern bool IsWindowVisible(nint h);
    [DllImport(User)] static extern bool IsIconic(nint h);
    [DllImport(User)] static extern int GetWindowRect(nint h, out RECT r);
    [DllImport(User)] static extern int SetWindowPos(nint h, nint after, int x, int y, int w, int hh, uint f);
    [DllImport(User)] static extern int GetWindowTextLengthW(nint h);
    [DllImport(User)] static extern int GetWindowLongW(nint h, int i);
    [DllImport(User)] static extern nint GetWindow(nint h, uint c);
    [DllImport(User)] static extern int GetClassNameW(nint h, char* s, int n);
    [DllImport(User)] static extern short GetAsyncKeyState(int k);
    [DllImport(User)] static extern int EnumWindows(delegate* unmanaged<nint, nint, int> f, nint l);
    [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(nint h, int a, out int v, int n);
    [DllImport(User)] static extern int EnumDisplayDevicesW(char* d, uint i, DISPLAY_DEVICE* o, uint f);
    [DllImport(User)] static extern int EnumDisplaySettingsW(char* d, int m, DEVMODE* o);
    [DllImport(User)] static extern nint GetDC(nint h);
    [DllImport(User)] static extern int ReleaseDC(nint h, nint dc);
    [DllImport(Gdi)] static extern int StretchDIBits(nint dc, int x, int y, int w, int h, int sx, int sy, int sw, int sh, void* b, BITMAPINFOHEADER* i, uint u, uint op);
}
