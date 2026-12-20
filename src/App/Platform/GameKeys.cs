using System.Runtime.InteropServices;
using System.Text;

namespace ArnoA2.App;

/// <summary>
/// Presses one key in the game, for the gear-set switch, only while the game window is in front.
/// On Linux it goes through XTest to the focused X11/XWayland window; on Windows through
/// SendInput, by scan code as games read it.
/// </summary>
public static class GameKeys
{
    // Name, X11 keysym, Windows virtual key, and whether Windows marks it as an extended key.
    static readonly (string Name, uint Keysym, ushort Vk, bool Extended)[] Keys =
    {
        ("Home", 0xFF50, 0x24, true), ("End", 0xFF57, 0x23, true), ("Page Up", 0xFF55, 0x21, true), ("Page Down", 0xFF56, 0x22, true),
        ("Insert", 0xFF63, 0x2D, true), ("Delete", 0xFFFF, 0x2E, true),
        ("F1", 0xFFBE, 0x70, false), ("F2", 0xFFBF, 0x71, false), ("F3", 0xFFC0, 0x72, false), ("F4", 0xFFC1, 0x73, false),
        ("F5", 0xFFC2, 0x74, false), ("F6", 0xFFC3, 0x75, false), ("F7", 0xFFC4, 0x76, false), ("F8", 0xFFC5, 0x77, false),
        ("F9", 0xFFC6, 0x78, false), ("F10", 0xFFC7, 0x79, false), ("F11", 0xFFC8, 0x7A, false), ("F12", 0xFFC9, 0x7B, false)
    };

    public static IEnumerable<string> Names => Keys.Select(k => k.Name);

    public static bool Available => OperatingSystem.IsWindows() || X11.Display() != IntPtr.Zero;

    /// <summary>Presses and releases the key when the game is in front; false when it isn't or
    /// the key isn't known.</summary>
    public static bool Press(string name)
    {
        if (Keys.FirstOrDefault(k => k.Name == name) is not { Name: not null } key)
            return false;
        try
        {
            return OperatingSystem.IsWindows() ? Win.Press(key.Vk, key.Extended) : X11.Press(key.Keysym);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    static bool IsGame(string? title) => title?.StartsWith("AION2", StringComparison.Ordinal) == true;

    static class X11
    {
        const string Lib = "libX11.so.6", Test = "libXtst.so.6";
        [DllImport(Lib)] static extern IntPtr XOpenDisplay(IntPtr name);
        [DllImport(Lib)] static extern IntPtr XDefaultRootWindow(IntPtr display);
        [DllImport(Lib)] static extern IntPtr XInternAtom(IntPtr display, string name, bool onlyIfExists);
        [DllImport(Lib)] static extern int XGetWindowProperty(IntPtr display, IntPtr window, IntPtr property, long offset, long length, bool delete, IntPtr type, out IntPtr actualType, out int format, out ulong items, out ulong after, out IntPtr data);
        [DllImport(Lib)] static extern int XFree(IntPtr data);
        [DllImport(Lib)] static extern byte XKeysymToKeycode(IntPtr display, UIntPtr keysym);
        [DllImport(Lib)] static extern int XFlush(IntPtr display);
        [DllImport(Test)] static extern int XTestFakeKeyEvent(IntPtr display, uint keycode, bool press, ulong delay);

        static IntPtr display;

        public static IntPtr Display()
        {
            if (display == IntPtr.Zero)
            {
                try
                {
                    display = XOpenDisplay(IntPtr.Zero);
                }
                catch (DllNotFoundException)
                {
                }
            }

            return display;
        }

        public static bool Press(uint keysym)
        {
            var d = Display();
            if (d == IntPtr.Zero || !GameInFront(d))
                return false;
            byte code = XKeysymToKeycode(d, (UIntPtr)keysym);
            if (code == 0)
                return false;
            XTestFakeKeyEvent(d, code, true, 0);
            XTestFakeKeyEvent(d, code, false, 30);
            XFlush(d);
            return true;
        }

        static bool GameInFront(IntPtr d)
        {
            var root = XDefaultRootWindow(d);
            if (XGetWindowProperty(d, root, XInternAtom(d, "_NET_ACTIVE_WINDOW", false), 0, 1, false, IntPtr.Zero, out _, out _, out ulong count, out _, out var data) != 0 || data == IntPtr.Zero)
                return false;
            var active = count > 0 ? Marshal.ReadIntPtr(data) : IntPtr.Zero;
            XFree(data);
            if (active == IntPtr.Zero)
                return false;
            if (XGetWindowProperty(d, active, XInternAtom(d, "_NET_WM_NAME", false), 0, 256, false, XInternAtom(d, "UTF8_STRING", false), out _, out _, out ulong length, out _, out var text) != 0 || text == IntPtr.Zero)
                return false;
            string title = Marshal.PtrToStringUTF8(text, (int)length);
            XFree(text);
            return IsGame(title);
        }
    }

    static class Win
    {
        // INPUT on 64-bit Windows: the type, then a union sized for MOUSEINPUT at offset 8.
        [StructLayout(LayoutKind.Explicit, Size = 40)]
        struct KeyInput
        {
            [FieldOffset(0)] public uint Type;
            [FieldOffset(8)] public ushort Vk;
            [FieldOffset(10)] public ushort Scan;
            [FieldOffset(12)] public uint Flags;
            [FieldOffset(16)] public uint Time;
            [FieldOffset(24)] public IntPtr Extra;
        }

        const uint Keyboard = 1, ExtendedKey = 0x1, KeyUp = 0x2, ScanCode = 0x8;
        [DllImport("user32")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetWindowTextW(IntPtr window, StringBuilder text, int length);
        [DllImport("user32")] static extern uint MapVirtualKeyW(uint code, uint type);
        [DllImport("user32")] static extern uint SendInput(uint count, KeyInput[] inputs, int size);

        public static bool Press(ushort vk, bool extended)
        {
            var title = new StringBuilder(256);
            GetWindowTextW(GetForegroundWindow(), title, title.Capacity);
            if (!IsGame(title.ToString()))
                return false;
            ushort scan = (ushort)MapVirtualKeyW(vk, 0);
            uint flags = ScanCode | (extended ? ExtendedKey : 0);
            var inputs = new[]
            {
                new KeyInput { Type = Keyboard, Scan = scan, Flags = flags },
                new KeyInput { Type = Keyboard, Scan = scan, Flags = flags | KeyUp }
            };
            return SendInput(2, inputs, Marshal.SizeOf<KeyInput>()) == 2;
        }
    }
}
