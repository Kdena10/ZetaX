using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

static class Engine
{
    const int WH_MOUSE_LL = 14;
    const int MOD_ALT = 0x0001, MOD_CONTROL = 0x0002, MOD_SHIFT = 0x0004, MOD_NOREPEAT = 0x4000;
    const int WM_LBUTTONDOWN = 0x0201, WM_LBUTTONUP = 0x0202, WM_RBUTTONDOWN = 0x0204, WM_RBUTTONUP = 0x0205;
    const int WM_MBUTTONDOWN = 0x0207, WM_MBUTTONUP = 0x0208, WM_XBUTTONDOWN = 0x020B, WM_XBUTTONUP = 0x020C;
    const int HOTKEY_ID = 0x5C71;
    const uint LLMHF_INJECTED = 0x01;
    const uint LEFTDOWN = 0x02, LEFTUP = 0x04, RIGHTDOWN = 0x08, RIGHTUP = 0x10;

    [StructLayout(LayoutKind.Sequential)] struct POINT { public int x, y; }
    [StructLayout(LayoutKind.Sequential)]
    struct MSLLHOOKSTRUCT { public POINT pt; public uint mouseData, flags, time; public IntPtr dwExtraInfo; }
    delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, HookProc fn, IntPtr hMod, uint threadId);
    [DllImport("user32.dll", SetLastError = true)] static extern bool UnhookWindowsHookEx(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int n, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern void mouse_event(uint flags, int dx, int dy, uint data, UIntPtr extra);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("kernel32.dll")] static extern IntPtr GetModuleHandle(string name);
    [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint ms);
    [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint ms);
    [DllImport("user32.dll", SetLastError = true)] static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll", SetLastError = true)] static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    [DllImport("user32.dll")] static extern int GetMessage(out MSG m, IntPtr hwnd, uint min, uint max);
    [DllImport("user32.dll")] static extern bool PostThreadMessage(uint threadId, uint msg, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [StructLayout(LayoutKind.Sequential)]
    struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public POINT pt; }

    public static volatile bool Armed, HeldL, HeldR, ClickingL, ClickingR, ToggledFlag, Binding, RightEnabled, BlockHit, Stopping;
    // Standard mode: left click fires on its own from the moment it's turned on until the toggle is pressed again.
    // Hold mode (default): it only clicks while you hold left click.
    public static volatile bool Standard;
    public static volatile int CpsMin = 14, CpsMax = 18, HoldDelay = 100, ToggleBtn = 3;
    public static volatile int HotkeyModifiers, HotkeyKey;
    public static volatile int PendingBind;   // mouse button picked in the hook; the window applies it
    public static IntPtr OwnHandle;
    public static readonly ConcurrentQueue<double> Recent = new ConcurrentQueue<double>();

    static IntPtr hook;
    static HookProc proc;
    static readonly AutoResetEvent pressL = new AutoResetEvent(false), pressR = new AutoResetEvent(false);
    static readonly Stopwatch sw = Stopwatch.StartNew();
    static Thread workerL, workerR, hookThread;
    static uint hookThreadId;
    static bool timerPeriodActive, hotkeyRegistered;

    public static double Ms() { return sw.Elapsed.TotalMilliseconds; }

    public static void Toggle()
    {
        Armed = !Armed;
        ToggledFlag = true;
        if (Armed && Standard) pressL.Set();   // start right away, no need to hold anything
        Sfx.PlayLater(Armed ? Sfx.On : Sfx.Off);
    }

    public static void SetStandard(bool on)
    {
        Standard = on;
        ToggledFlag = true;
        if (on && Armed) pressL.Set();
    }

    public static bool Start()
    {
        Stopping = false;

        // The hook runs on its own thread, so the UI can draw freely without ever delaying the mouse.
        var ready = new ManualResetEvent(false);
        hookThread = new Thread(() =>
        {
            hookThreadId = GetCurrentThreadId();
            proc = Hook;
            hook = SetWindowsHookEx(WH_MOUSE_LL, proc, GetModuleHandle(null), 0);
            ready.Set();
            if (hook == IntPtr.Zero) return;
            MSG msg;
            while (GetMessage(out msg, IntPtr.Zero, 0, 0) > 0) { }
            UnhookWindowsHookEx(hook);
            hook = IntPtr.Zero;
        }) { IsBackground = true, Priority = ThreadPriority.Highest, Name = "ZetaX hook" };
        hookThread.Start();
        ready.WaitOne();
        if (hook == IntPtr.Zero) return false;
        timerPeriodActive = timeBeginPeriod(1) == 0;
        workerL = new Thread(Worker) { IsBackground = true, Priority = ThreadPriority.AboveNormal };
        workerR = new Thread(Worker) { IsBackground = true, Priority = ThreadPriority.AboveNormal };
        workerL.Start(false);
        workerR.Start(true);
        return true;
    }

    public static void Stop()
    {
        Stopping = true;
        pressL.Set();
        pressR.Set();

        if (hookThread != null && hookThread.IsAlive)
        {
            PostThreadMessage(hookThreadId, 0x0012, IntPtr.Zero, IntPtr.Zero);   // WM_QUIT: the thread removes the hook and exits
            hookThread.Join(500);
        }
        ReleaseHotkey();

        if (workerL != null) workerL.Join(500);
        if (workerR != null) workerR.Join(500);

        if (timerPeriodActive)
        {
            timeEndPeriod(1);
            timerPeriodActive = false;
        }
    }

    public static bool RegisterConfiguredHotkey()
    {
        if (HotkeyKey == 0) return true;
        if (OwnHandle == IntPtr.Zero) return false;
        hotkeyRegistered = RegisterHotKey(OwnHandle, HOTKEY_ID,
            (uint)(HotkeyModifiers | MOD_NOREPEAT), (uint)HotkeyKey);
        return hotkeyRegistered;
    }

    public static bool SetHotkey(int modifiers, int key)
    {
        if (OwnHandle == IntPtr.Zero || key <= 0 || key > 255) return false;

        int oldModifiers = HotkeyModifiers, oldKey = HotkeyKey;
        bool hadHotkey = hotkeyRegistered;
        if (hadHotkey) ReleaseHotkey();

        if (!RegisterHotKey(OwnHandle, HOTKEY_ID, (uint)(modifiers | MOD_NOREPEAT), (uint)key))
        {
            if (hadHotkey)
                hotkeyRegistered = RegisterHotKey(OwnHandle, HOTKEY_ID,
                    (uint)(oldModifiers | MOD_NOREPEAT), (uint)oldKey);
            return false;
        }

        HotkeyModifiers = modifiers;
        HotkeyKey = key;
        ToggleBtn = 0;
        hotkeyRegistered = true;
        ToggledFlag = true;
        return true;
    }

    public static void SetMouseToggle(int button)
    {
        ReleaseHotkey();
        HotkeyModifiers = 0;
        HotkeyKey = 0;
        ToggleBtn = button;
        ToggledFlag = true;
    }

    static void ReleaseHotkey()
    {
        if (hotkeyRegistered && OwnHandle != IntPtr.Zero)
            UnregisterHotKey(OwnHandle, HOTKEY_ID);
        hotkeyRegistered = false;
    }

    static void Count() { Recent.Enqueue(Ms()); }

    static IntPtr Hook(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            var info = (MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(MSLLHOOKSTRUCT));
            if ((info.flags & LLMHF_INJECTED) == 0)
            {
                int m = wParam.ToInt32();
                bool xDown = m == WM_MBUTTONDOWN || m == WM_XBUTTONDOWN;
                bool xUp = m == WM_MBUTTONUP || m == WM_XBUTTONUP;
                if (xDown || xUp)
                {
                    int b = (m == WM_MBUTTONDOWN || m == WM_MBUTTONUP) ? 3 : (((info.mouseData >> 16) & 0xFFFF) == 1 ? 4 : 5);
                    if (Binding && xDown) { PendingBind = b; Binding = false; return (IntPtr)1; }
                    if (ToggleBtn != 0 && b == ToggleBtn) { if (xDown) Toggle(); return (IntPtr)1; }
                }
                else if (m == WM_LBUTTONDOWN) { HeldL = true; Count(); if (Armed) pressL.Set(); }
                else if (m == WM_LBUTTONUP) HeldL = false;
                else if (m == WM_RBUTTONDOWN) { HeldR = true; if (Armed && RightEnabled) { Count(); pressR.Set(); } }
                else if (m == WM_RBUTTONUP) HeldR = false;
            }
        }
        return CallNextHookEx(hook, nCode, wParam, lParam);
    }

    static void Worker(object arg)
    {
        bool right = (bool)arg;
        var ev = right ? pressR : pressL;
        uint dn = right ? RIGHTDOWN : LEFTDOWN, up = right ? RIGHTUP : LEFTUP;
        var rnd = new Random(Guid.NewGuid().GetHashCode());
        // physical: the real button is down. wanted: it should be clicking (held, or left in Standard mode).
        Func<bool> physical = right ? (Func<bool>)(() => HeldR) : () => HeldL;
        Func<bool> standard = () => !right && Standard;
        Func<bool> held = () => physical() || standard();
        // Right click doesn't auto-click on its own while block-hit is using it together with left.
        // Nothing ever clicks while the ZetaX window itself is focused.
        Func<bool> allowed = () => Armed && (!right || (RightEnabled && !(BlockHit && HeldL))) && GetForegroundWindow() != OwnHandle;

        while (!Stopping)
        {
            // In Standard mode, poll so it starts as soon as you switch from ZetaX to the game.
            bool woke = ev.WaitOne(standard() && Armed ? 30 : 100);
            if (Stopping) continue;
            if (!woke && !(standard() && Armed)) continue;
            if (!allowed() || !held()) continue;

            if (!standard())
            {
                double start = Ms();
                while (!Stopping && held() && allowed() && Ms() - start < HoldDelay) Thread.Sleep(1);
                if (Stopping || !allowed() || !held()) continue;
            }

            if (right) ClickingR = true; else ClickingL = true;
            bool down = false, rDown = false, rTouched = false;
            double next = Ms();
            try
            {
                while (!Stopping && held() && allowed())
                {
                    int lo = Math.Max(1, Math.Min(100, CpsMin));
                    int hi = Math.Max(lo, Math.Min(100, CpsMax));
                    double cps = lo + rnd.NextDouble() * (hi - lo);
                    double interval = 1000.0 / cps;
                    double split = 0.4 + rnd.NextDouble() * 0.2;
                    mouse_event(up, 0, 0, 0, UIntPtr.Zero);
                    down = false;

                    // Block-hit: while holding left + right, block (right) between every hit (left).
                    if (!right && BlockHit && HeldR)
                    {
                        mouse_event(RIGHTDOWN, 0, 0, 0, UIntPtr.Zero);
                        rDown = rTouched = true;
                    }
                    bool waited = WaitUntil(next + interval * split);
                    if (rDown)
                    {
                        mouse_event(RIGHTUP, 0, 0, 0, UIntPtr.Zero);
                        rDown = false;
                    }
                    if (!waited || !held() || !allowed()) break;
                    mouse_event(dn, 0, 0, 0, UIntPtr.Zero);
                    Count();
                    down = true;
                    next += interval;
                    if (Ms() - next > 50) next = Ms();
                    if (!WaitUntil(next)) break;
                }
            }
            finally
            {
                if (!Stopping && physical())
                {
                    // Stopped (turned off / focus) with the finger still on the button: restore the "pressed" state.
                    if (!down) mouse_event(dn, 0, 0, 0, UIntPtr.Zero);
                    // If it was released right at that moment, make sure it doesn't get stuck.
                    if (!physical()) mouse_event(up, 0, 0, 0, UIntPtr.Zero);
                }
                else if (down) mouse_event(up, 0, 0, 0, UIntPtr.Zero);

                // After block-hit: if right is still held, restore the block.
                if (rTouched && !Stopping && HeldR)
                {
                    mouse_event(RIGHTDOWN, 0, 0, 0, UIntPtr.Zero);
                    if (!HeldR) mouse_event(RIGHTUP, 0, 0, 0, UIntPtr.Zero);
                }
                if (right) ClickingR = false; else ClickingL = false;
            }
        }
    }

    static bool WaitUntil(double target)
    {
        while (!Stopping)
        {
            double remaining = target - Ms();
            if (remaining <= 0) return true;
            if (remaining > 1.0) Thread.Sleep(1);
            else Thread.SpinWait(10);
        }
        return false;
    }
}
