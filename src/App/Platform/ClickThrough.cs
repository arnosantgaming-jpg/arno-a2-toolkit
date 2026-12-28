using System.Runtime.InteropServices;
using Avalonia.Controls;

namespace ArnoA2.App;

/// <summary>
/// Lets clicks go through a window to whatever is under it (the game), or catches them again.
/// On Linux the window's X11 input shape is emptied; on Windows it's marked transparent to the
/// mouse. Nothing changes where neither works (a Wayland-only window).
/// </summary>
public static class ClickThrough
{
    const string X11 = "libX11.so.6", Xext = "libXext.so.6";
    const int ShapeInput = 2, ShapeSet = 0;
    [DllImport(X11)] static extern IntPtr XOpenDisplay(IntPtr name);
    [DllImport(X11)] static extern int XFlush(IntPtr display);
    [DllImport(Xext)] static extern void XShapeCombineRectangles(IntPtr display, IntPtr window, int kind, int x, int y, IntPtr rectangles, int count, int operation, int ordering);
    [DllImport(Xext)] static extern void XShapeCombineMask(IntPtr display, IntPtr window, int kind, int x, int y, IntPtr mask, int operation);

    const int ExStyle = -20, Transparent = 0x20, Layered = 0x80000;
    [DllImport("user32", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLong(IntPtr window, int index);
    [DllImport("user32", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr SetWindowLong(IntPtr window, int index, IntPtr value);

    static IntPtr display;
    static bool broken;

    /// <summary>Sets whether clicks pass through <paramref name="window"/>; false when it can't be done.</summary>
    public static bool Set(Window window, bool through)
    {
        if (broken || window.TryGetPlatformHandle() is not { Handle: var handle } || handle == IntPtr.Zero)
            return false;
        try
        {
            if (OperatingSystem.IsWindows())
            {
                long style = GetWindowLong(handle, ExStyle).ToInt64();
                style = through ? style | Transparent | Layered : style & ~Transparent;
                SetWindowLong(handle, ExStyle, new IntPtr(style));
                return true;
            }

            if (display == IntPtr.Zero)
                display = XOpenDisplay(IntPtr.Zero);
            if (display == IntPtr.Zero)
                return false;
            // An empty input shape takes no clicks; no shape at all is the whole window again.
            if (through)
                XShapeCombineRectangles(display, handle, ShapeInput, 0, 0, IntPtr.Zero, 0, ShapeSet, 0);
            else
                XShapeCombineMask(display, handle, ShapeInput, 0, 0, IntPtr.Zero, ShapeSet);
            XFlush(display);
            return true;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            broken = true;
            return false;
        }
    }
}
