using System.ComponentModel;
using System.Runtime.InteropServices;

namespace EasyMoveResize;

internal sealed class WindowGestures : IDisposable
{
    private const Keys AltMaskKey = (Keys)0xE8;

    private readonly NativeMethods.HookProcedure keyboardCallback;
    private readonly NativeMethods.HookProcedure mouseCallback;
    private readonly System.Windows.Forms.Timer updateTimer = new() { Interval = 15 };
    private nint keyboardHook;
    private nint mouseHook;
    private bool hotkeyDown;
    private bool shortcutUsed;
    private bool menuMasked;
    private bool leftWinPending;
    private bool rightWinPending;
    private bool leftWinUsed;
    private bool rightWinUsed;
    private long suppressStartUntil;
    private Point previousPoint;
    private Gesture? gesture;
    private Gesture? finishingGesture;

    public WindowGestures(GestureHotkey hotkey)
    {
        Hotkey = hotkey;
        keyboardCallback = OnKeyboard;
        mouseCallback = OnMouse;
        nint module = NativeMethods.GetModuleHandle(null);
        keyboardHook = NativeMethods.SetWindowsHookEx(13, keyboardCallback, module, 0);
        if (keyboardHook == 0)
        {
            var error = new Win32Exception(Marshal.GetLastPInvokeError(), "Could not install the keyboard hook.");
            Dispose();
            throw error;
        }

        mouseHook = NativeMethods.SetWindowsHookEx(14, mouseCallback, module, 0);
        if (mouseHook == 0)
        {
            var error = new Win32Exception(Marshal.GetLastPInvokeError(), "Could not install the mouse hook.");
            Dispose();
            throw error;
        }

        updateTimer.Tick += (_, _) => ApplyUpdates();
    }

    public GestureHotkey Hotkey { get; private set; }
    public int StartMenuDelaySeconds { get; set; } = 2;

    private bool Suspended { get; set; }
    private bool SuppressStart => gesture is not null || finishingGesture is not null ||
        Environment.TickCount64 < suppressStartUntil;

    public void Suspend()
    {
        Suspended = true;
        hotkeyDown = false;
        FinishGesture();
    }

    public void Resume(GestureHotkey hotkey)
    {
        Hotkey = hotkey;
        Suspended = false;
    }

    private nint OnKeyboard(int code, nint message, nint data)
    {
        if (code >= 0 && (nuint)Marshal.ReadIntPtr(data, 16) != NativeMethods.ReplayedInput)
        {
            var key = (Keys)Marshal.ReadInt32(data);
            bool pressed = message is 0x0100 or 0x0104;
            Keys logicalKey = LogicalKey(key);
            if (!Suspended)
                TrackKeyboard(key, logicalKey, pressed);

            if (logicalKey == Keys.LWin && HandleWinKey(key, pressed))
                return 1;
            if (logicalKey != Keys.LWin && pressed && (leftWinPending || rightWinPending) &&
                (Suspended || !Hotkey.Contains(Keys.LWin) ||
                    (!Hotkey.Contains(logicalKey) && logicalKey != Hotkey.ResizeKey)) &&
                ReplayWinShortcut(key, data))
                return 1;
        }
        return NativeMethods.CallNextHookEx(0, code, message, data);
    }

    private bool HandleWinKey(Keys key, bool pressed)
    {
        ref bool pending = ref (key == Keys.LWin ? ref leftWinPending : ref rightWinPending);
        ref bool used = ref (key == Keys.LWin ? ref leftWinUsed : ref rightWinUsed);
        if (pressed)
        {
            if (!pending && !IsDownPhysical(key) &&
                (SuppressStart || (!Suspended && Hotkey.Contains(Keys.LWin))))
            {
                pending = true;
                used = SuppressStart;
            }
            return pending;
        }

        if (!pending)
            return false;
        pending = false;
        if (!used && !SuppressStart)
            NativeMethods.SendKeyTap(key, 1);
        used = false;
        return true;
    }

    private bool ReplayWinShortcut(Keys key, nint data)
    {
        uint sent = NativeMethods.ReplayWinShortcut(leftWinPending, rightWinPending, key, data);
        uint modifierCount = (leftWinPending ? 1u : 0u) + (rightWinPending ? 1u : 0u);
        if (sent > 0 && leftWinPending)
        {
            leftWinPending = false;
            leftWinUsed = false;
        }
        if (sent >= modifierCount)
        {
            rightWinPending = false;
            rightWinUsed = false;
        }
        return sent > modifierCount;
    }

    private static Keys LogicalKey(Keys key) => key switch
    {
        Keys.RWin => Keys.LWin,
        Keys.LControlKey or Keys.RControlKey => Keys.ControlKey,
        Keys.LMenu or Keys.RMenu => Keys.Menu,
        Keys.LShiftKey or Keys.RShiftKey => Keys.ShiftKey,
        _ => key
    };

    private void TrackKeyboard(Keys key, Keys logicalKey, bool pressed)
    {
        bool down = IsHotkeyDown(key, pressed);
        if (!down)
        {
            hotkeyDown = false;
            FinishGesture();
        }
        else if (!hotkeyDown && pressed && Hotkey.Contains(logicalKey))
        {
            hotkeyDown = true;
            shortcutUsed = OtherModifierIsDown(Keys.LWin, key, pressed) ||
                OtherModifierIsDown(Keys.ControlKey, key, pressed) ||
                OtherModifierIsDown(Keys.Menu, key, pressed);
            menuMasked = false;
            NativeMethods.GetCursorPos(out previousPoint);
        }
        else if (hotkeyDown && pressed && !Hotkey.Contains(logicalKey) && logicalKey != Hotkey.ResizeKey)
        {
            shortcutUsed = true;
            FinishGesture();
        }
    }

    private bool OtherModifierIsDown(Keys modifier, Keys key, bool pressed) =>
        !Hotkey.Contains(modifier) && modifier != Hotkey.ResizeKey && IsDown(modifier, key, pressed);

    private bool IsHotkeyDown(Keys eventKey = Keys.None, bool pressed = false) =>
        IsDown(Hotkey.First, eventKey, pressed) &&
        (Hotkey.Second == Keys.None || IsDown(Hotkey.Second, eventKey, pressed));

    // The hook runs before Windows updates the asynchronous state of the current key.
    private bool IsDown(Keys key, Keys eventKey = Keys.None, bool pressed = false)
    {
        bool PhysicalKeyDown(Keys physical) => physical == eventKey
            ? pressed : physical switch
            {
                Keys.LWin when leftWinPending => true,
                Keys.RWin when rightWinPending => true,
                _ => IsDownPhysical(physical)
            };

        return key switch
        {
            Keys.LWin => PhysicalKeyDown(Keys.LWin) || PhysicalKeyDown(Keys.RWin),
            Keys.ControlKey => PhysicalKeyDown(Keys.LControlKey) || PhysicalKeyDown(Keys.RControlKey),
            Keys.Menu => PhysicalKeyDown(Keys.LMenu) || PhysicalKeyDown(Keys.RMenu),
            Keys.ShiftKey => PhysicalKeyDown(Keys.LShiftKey) || PhysicalKeyDown(Keys.RShiftKey),
            _ => PhysicalKeyDown(key)
        };
    }

    private nint OnMouse(int code, nint message, nint data)
    {
        if (code >= 0 && message == 0x0200 && hotkeyDown && !shortcutUsed)
        {
            var point = Marshal.PtrToStructure<Point>(data);
            if (!IsHotkeyDown())
            {
                hotkeyDown = false;
                FinishGesture();
            }
            else if (point != previousPoint &&
                (!Hotkey.Contains(Keys.LWin) || leftWinPending || rightWinPending))
            {
                TrackMovement(point, IsDown(Hotkey.ResizeKey));
                previousPoint = point;
            }
        }
        return NativeMethods.CallNextHookEx(0, code, message, data);
    }

    private void TrackMovement(Point point, bool resize)
    {
        if (gesture is null)
        {
            // A single mouse event can cross into a foreground window. Select from
            // where that movement began so the window under the hotkey still wins.
            nint window = FindWindow(previousPoint);
            if (window == 0)
                window = FindWindow(point);
            if (window == 0 || !NativeMethods.GetWindowRect(window, out var bounds))
                return;

            bool canResize = (NativeMethods.GetWindowLong(window, -16) & 0x00040000) != 0;
            if (resize && !canResize)
                return;

            finishingGesture?.StopCheckingFocus();
            gesture = new Gesture(window, bounds, previousPoint, canResize, resize);
        }

        gesture.Track(previousPoint, point, resize);
        leftWinUsed |= leftWinPending;
        rightWinUsed |= rightWinPending;
        if (!menuMasked && IsDown(Keys.Menu))
            menuMasked = NativeMethods.SendKeyTap(AltMaskKey, 0);
        updateTimer.Start();
    }

    private static bool IsDownPhysical(Keys key) => NativeMethods.GetAsyncKeyState((int)key) < 0;

    private static nint FindWindow(Point point)
    {
        nint window = RootWindow(NativeMethods.WindowFromPoint(point));
        if (window == 0 || window == NativeMethods.GetDesktopWindow() ||
            WindowClass(window) is "Progman" or "WorkerW")
            window = RootWindow(NativeMethods.GetForegroundWindow());

        if (window == 0 || window == NativeMethods.GetDesktopWindow() ||
            !NativeMethods.IsWindowVisible(window) || NativeMethods.IsIconic(window))
            return 0;

        return WindowClass(window) is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd"
            ? 0 : window;
    }

    private static nint RootWindow(nint window) => window == 0 ? 0 : NativeMethods.GetAncestor(window, 2);

    private static unsafe string WindowClass(nint window)
    {
        Span<char> name = stackalloc char[256];
        fixed (char* buffer = name)
        {
            int length = NativeMethods.GetClassName(window, buffer, name.Length);
            return new string(name[..length]);
        }
    }

    private void FinishGesture()
    {
        if (gesture is null)
            return;

        finishingGesture = gesture;
        gesture = null;
        suppressStartUntil = Environment.TickCount64 + StartMenuDelaySeconds * 1000L;
    }

    private void ApplyUpdates()
    {
        if (finishingGesture is not null && !finishingGesture.Apply())
        {
            finishingGesture = null;
            suppressStartUntil = Environment.TickCount64 + StartMenuDelaySeconds * 1000L;
        }
        bool gesturePending = gesture?.Apply() == true;
        if (finishingGesture is null && !gesturePending)
            updateTimer.Stop();
    }

    public void Dispose()
    {
        updateTimer.Dispose();
        if (mouseHook != 0)
            NativeMethods.UnhookWindowsHookEx(mouseHook);
        if (keyboardHook != 0)
            NativeMethods.UnhookWindowsHookEx(keyboardHook);
    }

    private sealed class Gesture
    {
        private readonly nint window;
        private readonly bool canResize;
        private bool waitingForRestore;
        private long restoreDeadline;
        private bool dirty;
        private bool resize;
        private bool raised;
        private bool skipFocus;
        private bool unlockAttempted;
        private long focusDeadline;
        private long nextFocusAttempt;
        private Point anchor;
        private Point cursor;
        private NativeMethods.Rect bounds;
        private NativeMethods.Rect desired;
        private Size appliedSize;
        private Size minimumSize;

        public Gesture(nint window, NativeMethods.Rect bounds, Point anchor, bool canResize, bool resize)
        {
            this.window = window;
            this.canResize = canResize;
            this.resize = resize;
            this.anchor = cursor = anchor;
            this.bounds = desired = bounds;
            appliedSize = new Size(bounds.Width, bounds.Height);
            waitingForRestore = NativeMethods.IsZoomed(window);
        }

        public void Track(Point previous, Point point, bool resizeMode)
        {
            if (resizeMode != resize)
            {
                bounds = desired;
                anchor = previous;
                resize = resizeMode;
            }
            cursor = point;
            dirty = true;
            if (!waitingForRestore)
                desired = CalculateBounds();
        }

        public bool Apply()
        {
            if (!dirty)
                return CheckFocus();

            if (waitingForRestore)
            {
                if (restoreDeadline == 0)
                {
                    restoreDeadline = Environment.TickCount64 + 500;
                    NativeMethods.ShowWindowAsync(window, 9);
                    return true;
                }
                if (NativeMethods.IsZoomed(window))
                {
                    dirty = Environment.TickCount64 < restoreDeadline;
                    return dirty;
                }

                if (!NativeMethods.GetWindowRect(window, out bounds))
                {
                    dirty = false;
                    return false;
                }
                appliedSize = new Size(bounds.Width, bounds.Height);
                desired = CalculateBounds();
                waitingForRestore = false;
            }

            dirty = false;
            const uint positionFlags = 0x0010 | 0x0200 | 0x4000; // Keep owner z-order and position asynchronously.
            const uint noZOrder = 0x0004;
            const uint noSize = 0x0001;
            nint top = 0; // HWND_TOP
            var size = new Size(desired.Width, desired.Height);
            if (!NativeMethods.SetWindowPos(window, top, desired.Left, desired.Top, size.Width, size.Height,
                positionFlags | (raised ? noZOrder : 0u) | (size == appliedSize ? noSize : 0u)))
                return false;

            appliedSize = size;
            long now = Environment.TickCount64;
            if (!skipFocus)
                focusDeadline = now + 240;
            if (!raised)
            {
                raised = true;
                if (!skipFocus)
                    NativeMethods.FocusWindow(window);
                nextFocusAttempt = now + 45;
            }
            return CheckFocus();
        }

        private bool CheckFocus()
        {
            if (focusDeadline == 0)
                return false;

            long now = Environment.TickCount64;
            if (now >= focusDeadline || !NativeMethods.IsWindowVisible(window))
            {
                focusDeadline = 0;
                return false;
            }

            if (now >= nextFocusAttempt && NativeMethods.GetForegroundWindow() != window)
            {
                const uint raiseOnly = 0x0001 | 0x0002 | 0x0010 | 0x0200 | 0x4000;
                NativeMethods.SetWindowPos(window, 0, 0, 0, 0, 0, raiseOnly);
                if (!unlockAttempted)
                {
                    unlockAttempted = true;
                    NativeMethods.ReleaseForegroundLock();
                }
                else
                {
                    NativeMethods.FocusWindow(window, retry: true);
                }
                nextFocusAttempt = now + 45;
            }
            return true;
        }

        public void StopCheckingFocus()
        {
            skipFocus = true;
            focusDeadline = 0;
        }

        private NativeMethods.Rect CalculateBounds()
        {
            int dx = cursor.X - anchor.X;
            int dy = cursor.Y - anchor.Y;
            if (!resize)
                return new(bounds.Left + dx, bounds.Top + dy, bounds.Right + dx, bounds.Bottom + dy);
            if (!canResize)
                return bounds;

            if (minimumSize.IsEmpty)
            {
                uint dpi = NativeMethods.GetDpiForWindow(window);
                minimumSize = new Size(
                    NativeMethods.GetSystemMetricsForDpi(34, dpi),
                    NativeMethods.GetSystemMetricsForDpi(35, dpi));
            }
            return new(bounds.Left, bounds.Top,
                bounds.Left + ResizeDimension(bounds.Width, dx, minimumSize.Width),
                bounds.Top + ResizeDimension(bounds.Height, dy, minimumSize.Height));
        }

        private static int ResizeDimension(int original, int delta, int minimum) =>
            Math.Max(Math.Min(original, Math.Max(1, minimum)), original + delta);
    }
}
