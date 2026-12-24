using System.Diagnostics;
using System.Runtime.InteropServices;

namespace TinyHands.Tests;

/// The real mouse, keyboard and screen, for the end-to-end tests.
internal static class Desktop
{
    // ---- mouse and keyboard, through SendInput: Windows treats it like the real thing, so the hooks see it ----

    public static void MoveTo(Point p)
    {
        var all = SystemInformation.VirtualScreen;
        // SendInput measures the whole desktop as 65536 units each way; aim at the middle of the pixel.
        static int Units(int offset, int size) => (int)((offset * 65536L + 32768) / size);
        Mouse(MOVE | ABSOLUTE | WHOLE_DESKTOP, Units(p.X - all.X, all.Width), Units(p.Y - all.Y, all.Height));
        Eventually(() => Cursor.Position == p, $"the mouse is at {p}");
    }

    public static void Press() => Mouse(LEFT_DOWN);
    public static void Release() => Mouse(LEFT_UP);
    public static void PressRight() => Mouse(RIGHT_DOWN);
    public static void ReleaseRight() => Mouse(RIGHT_UP);
    public static void Scroll(int notches) => Mouse(WHEEL, data: notches * 120);

    public static void Click(Point p)
    {
        MoveTo(p);
        Press();
        Release();
    }

    public static void RightClick(Point p)
    {
        MoveTo(p);
        PressRight();
        ReleaseRight();
    }

    public static void KeyDown(Keys key)
    {
        Key(key, up: false);
        Eventually(() => IsDown(key), $"{key} is down");
    }

    public static void KeyUp(Keys key) => Key(key, up: true);

    public static void Tap(params Keys[] chord)
    {
        foreach (var key in chord) Key(key, up: false);
        foreach (var key in chord.Reverse()) Key(key, up: true);
    }

    /// Lets go of everything a failed test may have left held down.
    public static void ReleaseAll()
    {
        if (IsDown(Keys.LButton)) Release();
        if (IsDown(Keys.RButton)) ReleaseRight();
        foreach (var key in new[] { Keys.ControlKey, Keys.Menu, Keys.ShiftKey })
        {
            if (IsDown(key)) KeyUp(key);
        }
    }

    private static bool IsDown(Keys key) => (GetAsyncKeyState((int)key) & 0x8000) != 0;

    // ---- the screen ----

    public static Bitmap Capture(Rectangle area)
    {
        var picture = new Bitmap(area.Width, area.Height);
        using var g = Graphics.FromImage(picture);
        g.CopyFromScreen(area.Location, Point.Empty, area.Size);
        return picture;
    }

    /// Whether a window of one colour is in plain sight. Never on a hidden desktop, where nothing can be captured.
    public static bool IsOnScreen(Form window)
    {
        try { return Unlike(window.BackColor, window.Bounds) == 0; }
        catch (System.ComponentModel.Win32Exception) { return false; }
    }

    public static Color PixelAt(Point p)
    {
        using var one = Capture(new Rectangle(p, new Size(1, 1)));
        return one.GetPixel(0, 0);
    }

    public static bool IsClose(Color a, Color b) =>
        Math.Abs(a.R - b.R) <= 12 && Math.Abs(a.G - b.G) <= 12 && Math.Abs(a.B - b.B) <= 12;

    /// How many pixels in an area of the screen are not this colour.
    public static int Unlike(Color color, Rectangle area)
    {
        using var picture = Capture(area);
        return Unlike(color, picture, new Rectangle(Point.Empty, area.Size));
    }

    /// How many pixels in part of a picture are clearly another colour.
    public static int Unlike(Color color, Bitmap picture, Rectangle area)
    {
        int count = 0;
        for (int y = area.Top; y < area.Bottom; y++)
        {
            for (int x = area.Left; x < area.Right; x++)
            {
                if (!IsClose(picture.GetPixel(x, y), color)) count++;
            }
        }
        return count;
    }

    /// What a video call that shares only this window shows, or close to it: the window as Windows composes it, wherever it is.
    public static Bitmap PictureOf(Form window)
    {
        var picture = new Bitmap(window.Width, window.Height);
        using var g = Graphics.FromImage(picture);
        var dc = g.GetHdc();
        PrintWindow(window.Handle, dc, PW_RENDERFULLCONTENT);
        g.ReleaseHdc(dc);
        return picture;
    }

    /// Whether the standard arrow draws anything. TinyHands hides the cursor by making it blank for every app.
    public static bool ArrowIsVisible() => IsVisible(LoadCursor(IntPtr.Zero, IDC_ARROW));

    /// Whether a cursor draws anything.
    public static bool IsVisible(IntPtr cursor)
    {
        using var picture = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(picture))
        {
            g.Clear(Color.Gray);
            var dc = g.GetHdc();
            DrawIconEx(dc, 0, 0, cursor, 0, 0, 0, IntPtr.Zero, DI_NORMAL);
            g.ReleaseHdc(dc);
        }
        for (int y = 0; y < 32; y++)
        {
            for (int x = 0; x < 32; x++)
            {
                if (!IsClose(picture.GetPixel(x, y), Color.Gray)) return true;
            }
        }
        return false;
    }

    /// Where a combo box's open list is on screen.
    public static Rectangle OpenListOf(ComboBox box)
    {
        var info = new COMBOBOXINFO { cbSize = Marshal.SizeOf<COMBOBOXINFO>() };
        if (!GetComboBoxInfo(box.Handle, ref info) || !GetWindowRect(info.hwndList, out var r)) return Rectangle.Empty;
        return Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
    }

    // ---- waiting ----

    /// Waits for something that takes a moment. Tests never sleep for a fixed time and hope.
    /// <param name="seen">Describes what there was instead, for the failure message.</param>
    public static void Eventually(Func<bool> condition, string what, int withinMs = 5000, Func<string>? seen = null)
    {
        var clock = Stopwatch.StartNew();
        while (!condition())
        {
            if (clock.ElapsedMilliseconds > withinMs) Assert.Fail($"After {withinMs / 1000.0} s, still not true: {what}. {seen?.Invoke()}");
            Thread.Sleep(10);
        }
    }

    // ---- Windows ----

    private const uint MOVE = 0x1, LEFT_DOWN = 0x2, LEFT_UP = 0x4, RIGHT_DOWN = 0x8, RIGHT_UP = 0x10, WHEEL = 0x800, WHOLE_DESKTOP = 0x4000, ABSOLUTE = 0x8000;
    private const uint KEY_UP = 0x2, DI_NORMAL = 0x3, PW_RENDERFULLCONTENT = 0x2;
    private const int IDC_ARROW = 32512;

    private static void Mouse(uint flags, int x = 0, int y = 0, int data = 0) =>
        Send(new INPUT { type = 0, u = new INPUTUNION { mi = new MOUSEINPUT { dx = x, dy = y, mouseData = data, dwFlags = flags } } });

    private static void Key(Keys key, bool up) =>
        Send(new INPUT { type = 1, u = new INPUTUNION { ki = new KEYBDINPUT { wVk = (ushort)key, dwFlags = up ? KEY_UP : 0 } } });

    private static void Send(INPUT input)
    {
        if (SendInput(1, [input], Marshal.SizeOf<INPUT>()) != 1)
            Assert.Fail($"Windows refused simulated input (error {Marshal.GetLastPInvokeError()}). Is the PC locked?");
    }

    [StructLayout(LayoutKind.Sequential)] private struct INPUT { public int type; public INPUTUNION u; }
    [StructLayout(LayoutKind.Explicit)] private struct INPUTUNION { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)] private struct MOUSEINPUT { public int dx, dy, mouseData; public uint dwFlags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] private struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct COMBOBOXINFO { public int cbSize; public RECT rcItem, rcButton; public int stateButton; public IntPtr hwndCombo, hwndItem, hwndList; }

    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, INPUT[] inputs, int size);
    [DllImport("user32.dll")] private static extern bool PrintWindow(IntPtr window, IntPtr dc, uint flags);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern IntPtr LoadCursor(IntPtr instance, int id);
    [DllImport("user32.dll")] private static extern bool DrawIconEx(IntPtr dc, int x, int y, IntPtr icon, int w, int h, uint step, IntPtr brush, uint flags);
    [DllImport("user32.dll")] private static extern bool GetComboBoxInfo(IntPtr combo, ref COMBOBOXINFO info);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out RECT rect);
}
