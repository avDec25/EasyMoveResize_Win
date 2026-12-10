using System.Runtime.InteropServices;

namespace EasyMoveResize;

internal static class NativeMethods
{
    internal const uint ReplayedInput = 0x454D5253;

    internal delegate nint HookProcedure(int code, nint message, nint data);

    [StructLayout(LayoutKind.Sequential)]
    internal readonly struct Rect(int left, int top, int right, int bottom)
    {
        public readonly int Left = left;
        public readonly int Top = top;
        public readonly int Right = right;
        public readonly int Bottom = bottom;
        public int Width => Right - Left;
        public int Height => Bottom - Top;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type;
        public InputData Data;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputData
    {
        [FieldOffset(0)] public KeyboardInput Keyboard;
        [FieldOffset(0)] private MouseInput mouse;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public ushort VirtualKey;
        public ushort ScanCode;
        public uint Flags;
        public uint Time;
        public nuint ExtraInfo;
    }

    // The native INPUT union must be large enough for MOUSEINPUT.
    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int X;
        public int Y;
        public uint Data;
        public uint Flags;
        public uint Time;
        public nuint ExtraInfo;
    }

    internal static unsafe bool SendKeyTap(Keys key, uint flags)
    {
        Input* inputs = stackalloc Input[2];
        inputs[0] = CreateKeyInput(key, flags);
        inputs[1] = inputs[0];
        inputs[1].Data.Keyboard.Flags |= 2;
        return SendInput(2, inputs, sizeof(Input)) == 2;
    }

    internal static unsafe uint ReplayWinShortcut(bool leftWin, bool rightWin, Keys key, nint hookData)
    {
        Input* inputs = stackalloc Input[3];
        uint count = 0;
        if (leftWin)
            inputs[count++] = CreateKeyInput(Keys.LWin, 1);
        if (rightWin)
            inputs[count++] = CreateKeyInput(Keys.RWin, 1);
        var input = CreateKeyInput(key, (uint)Marshal.ReadInt32(hookData, 8) & 1);
        input.Data.Keyboard.ScanCode = (ushort)Marshal.ReadInt32(hookData, 4);
        inputs[count++] = input;
        return SendInput(count, inputs, sizeof(Input));
    }

    private static Input CreateKeyInput(Keys key, uint flags) => new()
    {
        Type = 1,
        Data = new() { Keyboard = new() { VirtualKey = (ushort)key, Flags = flags, ExtraInfo = ReplayedInput } }
    };

    internal static void FocusWindow(nint window, bool retry = false)
    {
        if (GetForegroundWindow() == window || IsHungAppWindow(window))
            return;

        if (retry || !SetForegroundWindow(window))
            SwitchToThisWindow(window, true);
    }

    internal static unsafe void ReleaseForegroundLock()
    {
        // Windows allows foreground changes after Alt input. Avoid altering a
        // modifier the user already holds and mask Alt's usual menu activation.
        if (GetAsyncKeyState((int)Keys.Menu) < 0 || GetAsyncKeyState((int)Keys.ControlKey) < 0 ||
            GetAsyncKeyState((int)Keys.LWin) < 0 || GetAsyncKeyState((int)Keys.RWin) < 0)
            return;

        Input* inputs = stackalloc Input[4];
        inputs[0] = CreateKeyInput(Keys.LMenu, 0);
        inputs[1] = CreateKeyInput((Keys)0xE8, 0);
        inputs[2] = CreateKeyInput((Keys)0xE8, 2);
        inputs[3] = CreateKeyInput(Keys.LMenu, 2);
        uint sent = SendInput(4, inputs, sizeof(Input));
        if (sent is > 0 and < 4)
            SendInput(4 - sent, inputs + sent, sizeof(Input));
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    internal static extern nint GetModuleHandle(string? name);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    internal static extern nint SetWindowsHookEx(int type, HookProcedure callback, nint module, uint thread);

    [DllImport("user32.dll")]
    internal static extern nint CallNextHookEx(nint hook, int code, nint message, nint data);

    [DllImport("user32.dll")]
    internal static extern bool UnhookWindowsHookEx(nint hook);

    [DllImport("user32.dll")]
    internal static extern bool DestroyIcon(nint icon);

    [DllImport("user32.dll")]
    internal static extern bool GetCursorPos(out Point point);

    [DllImport("user32.dll")]
    internal static extern short GetAsyncKeyState(int key);

    [DllImport("user32.dll")]
    internal static extern nint WindowFromPoint(Point point);

    [DllImport("user32.dll")]
    internal static extern nint GetAncestor(nint window, uint flags);

    [DllImport("user32.dll")]
    internal static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(nint window);

    [DllImport("user32.dll")]
    private static extern bool IsHungAppWindow(nint window);

    [DllImport("user32.dll")]
    private static extern void SwitchToThisWindow(nint window, bool altTab);

    [DllImport("user32.dll")]
    internal static extern nint GetDesktopWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    internal static extern unsafe int GetClassName(nint window, char* name, int length);

    [DllImport("user32.dll")]
    internal static extern bool IsWindowVisible(nint window);

    [DllImport("user32.dll")]
    internal static extern bool IsIconic(nint window);

    [DllImport("user32.dll")]
    internal static extern bool IsZoomed(nint window);

    [DllImport("user32.dll")]
    internal static extern bool ShowWindowAsync(nint window, int command);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    internal static extern int GetWindowLong(nint window, int index);

    [DllImport("user32.dll")]
    internal static extern bool GetWindowRect(nint window, out Rect rect);

    [DllImport("user32.dll")]
    internal static extern uint GetDpiForWindow(nint window);

    [DllImport("user32.dll")]
    internal static extern int GetSystemMetricsForDpi(int index, uint dpi);

    [DllImport("user32.dll")]
    internal static extern bool SetWindowPos(nint window, nint after, int x, int y,
        int width, int height, uint flags);

    [DllImport("user32.dll")]
    private static extern unsafe uint SendInput(uint count, Input* inputs, int size);
}
