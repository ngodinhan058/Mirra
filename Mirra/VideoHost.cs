using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Input;

namespace Mirra;

// The WPF layout owns a native child. SDL draws directly into its own
// child of that surface, without copying decoded frames through WPF.
public sealed class VideoHost : HwndHost
{
    const string Marker = "Mirra.VideoHost";
    const int ReadyMessage = 0x8000 + 41, FullscreenMessage = 0x8000 + 42, QuitMessage = 0x8000 + 46;
    public event Action? Ready;
    public event Action? Fullscreen;
    public event Action? QuitRequested;
    public int ProcessId { get; set; }

    protected override HandleRef BuildWindowCore(HandleRef parent)
    {
        const int child = 0x40000000, visible = 0x10000000, clipChildren = 0x02000000;
        var hwnd = CreateWindowEx(0, "STATIC", "", child | visible | clipChildren | 4,
            0, 0, 1, 1, parent.Handle, 0, 0, 0);
        if (hwnd == 0) throw new Win32Exception();
        if (!SetProp(hwnd, Marker, 1))
        {
            DestroyWindow(hwnd);
            throw new Win32Exception();
        }
        return new HandleRef(this, hwnd);
    }
    protected override void DestroyWindowCore(HandleRef handle)
    {
        RemoveProp(handle.Handle, Marker);
        DestroyWindow(handle.Handle);
    }
    internal nint Child
    {
        get
        {
            if (ProcessId == 0 || Handle == 0) return 0;
            var hwnd = GetWindow(Handle, 5); // GW_CHILD
            GetWindowThreadProcessId(hwnd, out var id);
            return id == ProcessId ? hwnd : 0;
        }
    }
    void Fit(nint child)
    {
        if (child != 0) PostMessage(child, 0x8000 + 44, 0, 0);
    }
    internal void FitVideo()
    {
        if (IsVisible) Fit(Child);
    }
    internal void FocusVideo()
    {
        var child = Child;
        if (child != 0 && IsVisible) PostMessage(child, 0x8000 + 45, 0, 0);
    }
    internal bool RequestStop()
    {
        var child = Child;
        return child != 0 && PostMessage(child, 0x0010, 0, 0); // WM_CLOSE
    }
    internal bool ForwardKey(Key key, bool down, bool repeat)
    {
        var child = Child;
        int vk = KeyInterop.VirtualKeyFromKey(key);
        if (child == 0 || vk == 0) return false;
        int scan = MapVirtualKeyW(vk,4); // MAPVK_VK_TO_VSC_EX
        if (scan == 0) return false;
        int data = 1 | ((scan & 255) << 16);
        if ((scan >> 8) == 0xe0) data |= 1 << 24;
        if (repeat || !down) data |= 1 << 30;
        if (!down) data |= 1 << 31;
        // WM_KEYDOWN normally reports generic VK_MENU, VK_SHIFT and VK_CONTROL.
        vk = key switch {
            Key.LeftAlt or Key.RightAlt => 0x12,
            Key.LeftShift or Key.RightShift => 0x10,
            Key.LeftCtrl or Key.RightCtrl => 0x11,
            _ => vk
        };
        return PostMessage(child,down ? 0x100 : 0x101,vk,data);
    }
    [StructLayout(LayoutKind.Sequential)]
    struct ClientPoint { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)]
    struct ClientRect { public int Left, Top, Right, Bottom; }
    [DllImport("user32")] static extern bool ScreenToClient(nint hwnd, ref ClientPoint point);
    [DllImport("user32")] static extern bool GetClientRect(nint hwnd, out ClientRect rect);

    internal int? PlacementAt(System.Windows.Point screen)
    {
        var child = Child;
        var p = new ClientPoint { X = (int)Math.Round(screen.X), Y = (int)Math.Round(screen.Y) };
        if (!IsVisible || child == 0 || !ScreenToClient(child, ref p) || !GetClientRect(child,out var rect)
            || p.X < 0 || p.Y < 0 || p.X >= rect.Right || p.Y >= rect.Bottom) return null;
        return (p.Y << 16) | p.X;
    }
    internal bool SendGameCommand(GameCommand command, int value)
    {
        var child = Child;
        return child != 0 && PostMessage(child, 0x8000 + 43, (int) command, value);
    }
    protected override nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == 5 || (msg == 0x18 && wParam != 0)) Fit(Child); // WM_SIZE / WM_SHOWWINDOW
        if (msg is ReadyMessage or FullscreenMessage or QuitMessage && wParam != 0 && wParam == Child)
        {
            handled = true;
            // Let the native message complete before modifying WPF layout.
            Dispatcher.InvokeAsync(() => {
                if (Child != wParam) return;
                if (msg == ReadyMessage) { Fit(wParam); Ready?.Invoke(); }
                else if (msg == QuitMessage) QuitRequested?.Invoke();
                else Fullscreen?.Invoke();
            });
            return 0;
        }
        return base.WndProc(hwnd,msg,wParam,lParam,ref handled);
    }

    [DllImport("user32", CharSet=CharSet.Unicode, SetLastError=true)]
    static extern nint CreateWindowEx(int ex, string cls, string name, int style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param);
    [DllImport("user32", CharSet=CharSet.Unicode, SetLastError=true)] static extern bool SetProp(nint window, string name, nint value);
    [DllImport("user32", CharSet=CharSet.Unicode)] static extern nint RemoveProp(nint window, string name);
    [DllImport("user32")] static extern bool DestroyWindow(nint window);
    [DllImport("user32")] static extern int MapVirtualKeyW(int code,int type);
    [DllImport("user32")] static extern nint GetWindow(nint window, uint relation);
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(nint window, out int id);
    [DllImport("user32", CharSet=CharSet.Unicode)] static extern bool PostMessage(nint window, int msg, nint wParam, nint lParam);
}
