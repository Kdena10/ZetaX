using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

class SystemWindow : Form
{
    [DllImport("user32.dll")] static extern bool ReleaseCapture();
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool PeekMessage(out NativeMsg m, IntPtr h, uint min, uint max, uint remove);
    [DllImport("user32.dll")] static extern uint MsgWaitForMultipleObjects(uint count, IntPtr[] handles, bool waitAll, uint ms, uint mask);
    [DllImport("dwmapi.dll")] static extern int DwmFlush();
    [StructLayout(LayoutKind.Sequential)]
    struct NativeMsg { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int x, y; }
    const uint QS_ALLINPUT = 0x04FF;

    public const int W = 300, H = 400, HC = 132;   // width / expanded height / collapsed height
    const int SMIN = 1, SMAX = 100;
    const int DMIN = 0, DMAX = 1000;
    public static int LiveCps;
    public static float S = 0.72f;   // scale of the whole UI (config "scale", in %)
    static int Px(float v) { return (int)Math.Round(v * S); }

    readonly Overlay overlay = new Overlay();
    public bool ShowOverlay = true;
    public bool Collapsed;
    float shown, curH = H;
    int dragHandle;   // 0 none, 1 min, 2 max, 3 delay
    string hoverId = "";
    readonly string cfgPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ZetaX.cfg");
    readonly string oldCfgPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "AutoClicker.cfg");   // old name

    // ---------- animation ----------
    readonly Stopwatch clock = Stopwatch.StartNew();
    double lastT, lastHoverSound, lastDetent;
    bool needFrame = true, overlayDirty = true;
    int lastSig;
    static readonly string[] Ids = { "close", "min", "power", "overlay", "right", "block", "bind", "fold", "h1", "h2", "delay", "mode" };
    readonly Dictionary<string, float> hov = new Dictionary<string, float>();   // 0..1 smooth hover
    readonly Dictionary<string, float> prs = new Dictionary<string, float>();   // 1 -> 0 after a click
    readonly Dictionary<string, float> chk = new Dictionary<string, float>();   // 0..1 checked boxes

    // ---------- layout ----------
    // Grid: 22 margin and 11/17 gaps in design units (= 16 / 8 / 12 px at the default 72% scale).
    const float PAD = 22, COL2 = W / 2f + 6;
    static readonly RectangleF RClose = new RectangleF(W - PAD - 14, 14, 20, 20);
    static readonly RectangleF RMin = new RectangleF(RClose.X - 24, 14, 20, 20);
    static readonly RectangleF RFold = new RectangleF(RMin.X - 24, 14, 20, 20);   // collapse / expand
    static readonly RectangleF RPower = new RectangleF(PAD, 56, 54, 54);
    static readonly RectangleF RMode = new RectangleF(W - PAD - 150, 132, 150, 26);   // Hold | Standard
    static readonly RectangleF RSlider = new RectangleF(PAD, 202, W - PAD * 2, 16);
    static readonly RectangleF RDelay = new RectangleF(PAD, 258, W - PAD * 2, 16);
    static readonly RectangleF ROverlay = new RectangleF(PAD, 292, COL2 - PAD - 8, 24), RRight = new RectangleF(COL2, 292, W - PAD - COL2, 24);
    static readonly RectangleF RBlock = new RectangleF(PAD, 320, COL2 - PAD - 8, 24);
    static readonly RectangleF RBind = new RectangleF(W - PAD - 104, 354, 104, 26);

    public SystemWindow()
    {
        Text = "ZetaX";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterScreen;
        KeyPreview = true;
        BackColor = Gfx.Bg;
        DoubleBuffered = true;
        TopMost = true;
        Opacity = 0.96;   // just slightly translucent
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }   // ZX taskbar icon
        LoadCfg();
        curH = Collapsed ? HC : H;
        ClientSize = new Size(Px(W), Px(curH));
        overlay.ApplyScale(S);
        foreach (var id in Ids) { hov[id] = 0; prs[id] = 0; }
        chk["overlay"] = ShowOverlay ? 1 : 0;
        chk["right"] = Engine.RightEnabled ? 1 : 0;
        chk["block"] = Engine.BlockHit ? 1 : 0;
        chk["mode"] = Engine.Standard ? 1 : 0;
        Application.Idle += OnIdle;
    }

    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.ClassStyle |= 0x20000; return cp; }
    }

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Engine.OwnHandle = Handle; }
    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (ShowOverlay) overlay.Show();
        if (!Engine.RegisterConfiguredHotkey())
        {
            string saved = FormatHotkey();
            Engine.SetMouseToggle(3);
            MessageBox.Show("The hotkey " + saved + " is already in use by another app.\n" +
                "Toggle was reset to Mouse 3 (wheel click). You can pick another one in TOGGLE.",
                "Hotkey unavailable", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        Application.Idle -= OnIdle;
        SaveCfg();
        Engine.Stop();
        base.OnFormClosing(e);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x0312 && m.WParam.ToInt32() == 0x5C71)
        {
            Engine.Toggle();
            return;
        }
        base.WndProc(ref m);
    }

    // ---------- config ----------
    void LoadCfg()
    {
        try
        {
            string path = File.Exists(cfgPath) ? cfgPath : oldCfgPath;   // reuse the old version's config
            if (!File.Exists(path)) return;
            int x = int.MinValue, y = int.MinValue;
            foreach (var line in File.ReadAllLines(path))
            {
                var p = line.Split('=');
                int v; if (p.Length != 2 || !int.TryParse(p[1].Trim(), out v)) continue;
                switch (p[0].Trim())
                {
                    case "cpsmin": Engine.CpsMin = Clamp(v, SMIN, SMAX); break;
                    case "cpsmax": Engine.CpsMax = Clamp(v, SMIN, SMAX); break;
                    case "delay": Engine.HoldDelay = Clamp(v, 0, 1000); break;
                    case "toggle": Engine.ToggleBtn = Clamp(v, 3, 5); break;
                    case "hotkeymodifiers": Engine.HotkeyModifiers = Clamp(v, 0, 7); break;
                    case "hotkeykey": Engine.HotkeyKey = Clamp(v, 0, 255); break;
                    case "right": Engine.RightEnabled = v != 0; break;
                    case "blockhit": Engine.BlockHit = v != 0; break;
                    case "mode": Engine.Standard = v != 0; break;
                    case "collapsed": Collapsed = v != 0; break;
                    case "overlay": ShowOverlay = v != 0; break;
                    case "sound": Sfx.Enabled = v != 0; break;
                    case "scale": S = Clamp(v, 50, 150) / 100f; break;
                    case "x": x = v; break;
                    case "y": y = v; break;
                }
            }
            if (Engine.CpsMax < Engine.CpsMin) Engine.CpsMax = Engine.CpsMin;
            if (Engine.HotkeyKey != 0) Engine.ToggleBtn = 0;
            if (x != int.MinValue && Screen.FromPoint(new Point(x + 20, y + 20)).WorkingArea.Contains(x + 20, y + 20))
            {
                StartPosition = FormStartPosition.Manual;
                Location = new Point(x, y);
            }
        }
        catch { }
    }

    void SaveCfg()
    {
        try
        {
            File.WriteAllLines(cfgPath, new[] {
                "cpsmin=" + Engine.CpsMin, "cpsmax=" + Engine.CpsMax, "delay=" + Engine.HoldDelay,
                "toggle=" + Engine.ToggleBtn, "hotkeymodifiers=" + Engine.HotkeyModifiers, "hotkeykey=" + Engine.HotkeyKey,
                "right=" + (Engine.RightEnabled ? 1 : 0), "blockhit=" + (Engine.BlockHit ? 1 : 0), "mode=" + (Engine.Standard ? 1 : 0),
                "overlay=" + (ShowOverlay ? 1 : 0), "collapsed=" + (Collapsed ? 1 : 0), "sound=" + (Sfx.Enabled ? 1 : 0),
                "scale=" + (int)Math.Round(S * 100),
                "x=" + Location.X, "y=" + Location.Y });
        }
        catch { }
    }

    static int Clamp(int v, int lo, int hi) { return Math.Max(lo, Math.Min(hi, v)); }

    // ---------- frame loop ----------
    // While something animates, draw one frame per monitor refresh (60/144/240/360 Hz).
    // When idle, sleep until a message arrives or 30 ms pass, using almost no CPU.
    static bool AppIdle() { NativeMsg m; return !PeekMessage(out m, IntPtr.Zero, 0, 0, 0); }

    void OnIdle(object sender, EventArgs e)
    {
        while (AppIdle() && !IsDisposed)
        {
            double t = clock.Elapsed.TotalSeconds;
            float dt = (float)Math.Min(0.05, t - lastT);
            lastT = t;
            bool animating = Step(dt);

            if (WindowState != FormWindowState.Minimized && (animating || needFrame))
            {
                needFrame = false;
                Invalidate();
                Update();
                if (overlayDirty && overlay.Visible) { overlay.Invalidate(); overlay.Update(); }
                overlayDirty = false;
                if (DwmFlush() != 0) Thread.Sleep(1);   // sync with the monitor
            }
            else
            {
                if (overlayDirty && overlay.Visible) { overlay.Invalidate(); overlay.Update(); }
                overlayDirty = false;
                MsgWaitForMultipleObjects(0, null, false, 30, QS_ALLINPUT);
            }
        }
    }

    static bool Approach(Dictionary<string, float> d, string id, float target, float k)
    {
        float v = d[id];
        if (v == target) return false;
        v += (target - v) * k;
        if (Math.Abs(target - v) < 0.003f) v = target;
        d[id] = v;
        return true;
    }

    bool Dragging(string id)
    {
        return (dragHandle == 1 && id == "h1") || (dragHandle == 2 && id == "h2") || (dragHandle == 3 && id == "delay");
    }

    bool Step(float dt)
    {
        bool anim = false;

        double now = Engine.Ms(), old;
        while (Engine.Recent.TryPeek(out old) && now - old > 1000) Engine.Recent.TryDequeue(out old);
        LiveCps = Engine.Recent.Count;
        if (Math.Abs(LiveCps - shown) > 0.02f) { shown += (LiveCps - shown) * (1f - (float)Math.Exp(-dt * 14)); anim = true; }
        else shown = LiveCps;

        if (Engine.ToggledFlag) { Engine.ToggledFlag = false; SaveCfg(); }
        if (Engine.PendingBind != 0)
        {
            Engine.SetMouseToggle(Engine.PendingBind);
            Engine.PendingBind = 0;
            SaveCfg();
            Sfx.Play(Sfx.Click);
        }

        // expand/collapse
        float target = Collapsed ? HC : H;
        if (curH != target)
        {
            curH += (target - curH) * (1f - (float)Math.Exp(-dt * 16));
            if (Math.Abs(target - curH) < 0.5f) curH = target;
            ClientSize = new Size(Px(W), Px(curH));
            anim = true;
        }

        // hover, click and checkboxes
        float kh = 1f - (float)Math.Exp(-dt * 22), kp = 1f - (float)Math.Exp(-dt * 9);
        foreach (var id in Ids)
        {
            anim |= Approach(hov, id, hoverId == id || Dragging(id) ? 1f : 0f, kh);
            anim |= Approach(prs, id, 0f, kp);
        }
        anim |= Approach(chk, "overlay", ShowOverlay ? 1 : 0, kh);
        anim |= Approach(chk, "right", Engine.RightEnabled ? 1 : 0, kh);
        anim |= Approach(chk, "block", Engine.BlockHit ? 1 : 0, kh);
        anim |= Approach(chk, "mode", Engine.Standard ? 1 : 0, kh);
        if (Engine.Binding) anim = true;   // pulsing border

        // did any state change? redraw one frame (and the overlay)
        int sig = (Engine.Armed ? 1 : 0) | (Engine.ClickingL ? 2 : 0) | (Engine.ClickingR ? 4 : 0) | (Engine.HeldR ? 8 : 0)
            | (Engine.RightEnabled ? 16 : 0) | (Engine.BlockHit ? 32 : 0) | (Engine.Standard ? 64 : 0);
        sig = sig * 397 ^ LiveCps;
        sig = sig * 397 ^ Engine.CpsMin;
        sig = sig * 397 ^ Engine.CpsMax;
        sig = sig * 397 ^ Engine.HoldDelay;
        sig = sig * 397 ^ Engine.ToggleBtn;
        sig = sig * 397 ^ Engine.HotkeyKey;
        if (sig != lastSig) { lastSig = sig; needFrame = true; overlayDirty = true; }

        return anim;
    }

    // Skips animations straight to their final state (used by the --snapshot preview).
    public void SnapAnimations()
    {
        chk["overlay"] = ShowOverlay ? 1 : 0;
        chk["right"] = Engine.RightEnabled ? 1 : 0;
        chk["block"] = Engine.BlockHit ? 1 : 0;
        chk["mode"] = Engine.Standard ? 1 : 0;
        shown = LiveCps;
    }

    float Hv(string id) { return hov[id]; }
    float Pr(string id) { return prs[id]; }

    // ---------- drawing ----------
    protected override void OnPaint(PaintEventArgs e) { PaintAll(e.Graphics, ClientSize.Width, ClientSize.Height); }

    // Background and border in real pixels (crisp); content drawn at design size and scaled down.
    public void PaintAll(Graphics g, int pxW, int pxH)
    {
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.SetClip(new Rectangle(0, 0, pxW, pxH), CombineMode.Intersect);   // when collapsing, nothing spills past the border
        Gfx.Background(g, pxW, pxH, Gfx.Bright, Engine.Armed ? 1f : 0f);
        g.ScaleTransform(S, S);
        Render(g);
        g.Restore(state);
    }

    void Render(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        bool on = Engine.Armed, hot = Engine.ClickingL || Engine.ClickingR;

        // top: logo on the left; collapse, minimize and close on the right
        DrawLogo(g, PAD, RClose.Y + RClose.Height / 2);
        HeaderIcons(g);

        // power: thin border, crisp icon; bright when on
        float hp = Hv("power"), pp = Pr("power");
        float sc = 1f - 0.05f * pp;
        var pr = new RectangleF(RPower.X + RPower.Width * (1 - sc) / 2, RPower.Y + RPower.Height * (1 - sc) / 2, RPower.Width * sc, RPower.Height * sc);
        using (var path = Gfx.Round(pr, 8))
        {
            if (hp > 0) using (var b = new SolidBrush(Color.FromArgb((int)(16 * hp), 255, 255, 255))) g.FillPath(b, path);
            Color border = on ? Color.FromArgb((int)(90 + 80 * hp), Gfx.Bright) : Gfx.Mix(Gfx.Rule, Gfx.Faint, hp);
            using (var p = new Pen(border, 1f)) g.DrawPath(p, path);
        }
        Color ic = on ? Gfx.Bright : Gfx.Mix(Gfx.Faint, Gfx.Dim, 0.5f + 0.5f * hp);
        float cx = pr.X + pr.Width / 2, cy = pr.Y + pr.Height / 2 + 1.5f, ir = 10.5f * sc;
        using (var p = new Pen(ic, 2.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            g.DrawArc(p, cx - ir, cy - ir, ir * 2, ir * 2, 300, 300);
            g.DrawLine(p, cx, cy - ir - 2.5f, cx, cy - 2);
        }

        // counter: big 00, "CPS" on its baseline, smaller status right below
        float nx = RPower.Right + 16;
        RectangleF nb = PathText(g, ((int)Math.Round(shown)).ToString("00"), Gfx.Num, 46, on ? Gfx.Bright : Gfx.Mix(Gfx.Faint, Gfx.Dim, 0.4f), nx, RPower.Y + 2, false);
        PathText(g, "CPS", Gfx.Semi, 13, Gfx.Dim, nb.Right + 5, nb.Bottom, true);
        bool bh = Engine.ClickingL && Engine.BlockHit && Engine.HeldR;
        string st = bh ? "Block-hit" : hot ? "Clicking" : on ? "Active" : "Inactive";
        float stY = RPower.Bottom - 10;
        using (var b = new SolidBrush(hot ? Gfx.Hot : on ? Gfx.Accent : Gfx.Faint)) g.FillEllipse(b, nx + 1, stY - 3, 6, 6);
        Gfx.Text(g, st, 10.5f, on ? Gfx.Bright : Gfx.Dim, new RectangleF(nx + 13, stY - 10, 160, 20), StringAlignment.Near);

        // mode: Hold (clicks while you hold left) | Standard (clicks on its own until you toggle again)
        float hm = Hv("mode"), mt = chk["mode"];
        Gfx.Text(g, "Mode", 11.5f, Gfx.Mix(Gfx.Dim, Gfx.Bright, hm * 0.6f), new RectangleF(PAD, RMode.Y, 110, RMode.Height), StringAlignment.Near);
        using (var path = Gfx.Round(RMode, 6))
        using (var p = new Pen(Gfx.Mix(Gfx.Rule, Gfx.Faint, hm), 1f)) g.DrawPath(p, path);
        float half = RMode.Width / 2;
        var sel = new RectangleF(RMode.X + 3 + mt * half, RMode.Y + 3, half - 6, RMode.Height - 6);   // slides between the two halves
        using (var path = Gfx.Round(sel, 4))
        using (var b = new SolidBrush(Color.FromArgb(28, 255, 255, 255))) g.FillPath(b, path);
        Gfx.Text(g, "Hold", 11f, Gfx.Mix(Gfx.Bright, Gfx.Dim, mt), new RectangleF(RMode.X, RMode.Y, half, RMode.Height), StringAlignment.Center);
        Gfx.Text(g, "Standard", 11f, Gfx.Mix(Gfx.Dim, Gfx.Bright, mt), new RectangleF(RMode.X + half, RMode.Y, half, RMode.Height), StringAlignment.Center);

        // cps range
        Row(g, "CPS range", Engine.CpsMin + " – " + Engine.CpsMax, RSlider.Y - 24, Math.Max(Hv("h1"), Hv("h2")));
        float sy = RSlider.Y + RSlider.Height / 2, x1 = XOf(Engine.CpsMin), x2 = XOf(Engine.CpsMax);
        Track(g, RSlider, x1, x2);
        Knob(g, x1, sy, Hv("h1"), Pr("h1"));
        Knob(g, x2, sy, Hv("h2"), Pr("h2"));

        // hold delay
        Row(g, "Hold delay", Engine.HoldDelay + " ms", RDelay.Y - 24, Hv("delay"));
        float dy = RDelay.Y + RDelay.Height / 2, dx = DelayXOf(Engine.HoldDelay);
        Track(g, RDelay, RDelay.X, dx);
        Knob(g, dx, dy, Hv("delay"), Pr("delay"));
        if (mt > 0)   // Standard mode doesn't use the hold delay: fade it out
            using (var b = new SolidBrush(Color.FromArgb((int)(175 * mt), Gfx.Bg)))
                g.FillRectangle(b, PAD - 8, RDelay.Y - 26, W - PAD * 2 + 16, RDelay.Height + 30);

        // options
        DrawCheck(g, ROverlay, "Overlay", "overlay");
        DrawCheck(g, RRight, "Right click", "right");
        DrawCheck(g, RBlock, "Block-hit", "block");

        // hotkey: "Toggle" on the left, key on the right, same line
        float hb = Hv("bind"), pb = Pr("bind");
        Gfx.Text(g, "Toggle", 11.5f, Gfx.Mix(Gfx.Dim, Gfx.Bright, hb * 0.6f), new RectangleF(PAD, RBind.Y, 110, RBind.Height), StringAlignment.Near);
        var rb = RectangleF.Inflate(RBind, -2 * pb, -1.5f * pb);
        using (var path = Gfx.Round(rb, 6))
        {
            bool b = Engine.Binding;
            float pulse = (float)((Math.Sin(clock.Elapsed.TotalSeconds * 6) + 1) / 2);
            float fill = b ? 1 : hb;
            if (fill > 0) using (var br = new SolidBrush(Color.FromArgb((int)(16 * fill), 255, 255, 255))) g.FillPath(br, path);
            Color border = b ? Color.FromArgb((int)(80 + 140 * pulse), Gfx.Bright) : Gfx.Mix(Gfx.Rule, Gfx.Faint, hb);
            using (var p = new Pen(border, 1f)) g.DrawPath(p, path);
        }
        string bindText = Engine.Binding ? "Press a key…" :
            Engine.HotkeyKey != 0 ? FormatHotkey() : "Mouse " + Engine.ToggleBtn;
        Gfx.Text(g, bindText, 11.5f, Engine.Binding ? Gfx.Dim : Gfx.Bright, rb, StringAlignment.Center);
    }

    // Collapse (arrow), minimize and close: thin strokes that brighten on hover.
    void HeaderIcons(Graphics g)
    {
        using (var p = new Pen(Gfx.Mix(Gfx.Faint, Gfx.Bright, Hv("fold")), 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
        {
            float fx = RFold.X + RFold.Width / 2, fy = RFold.Y + RFold.Height / 2;
            float d = Collapsed ? 2.5f : -2.5f;   // down = expand, up = collapse
            g.DrawLines(p, new[] { new PointF(fx - 5, fy - d), new PointF(fx, fy + d), new PointF(fx + 5, fy - d) });
        }
        using (var p = new Pen(Gfx.Mix(Gfx.Faint, Gfx.Bright, Hv("min")), 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            g.DrawLine(p, RMin.X + 5, RMin.Y + RMin.Height / 2, RMin.Right - 5, RMin.Y + RMin.Height / 2);
        using (var p = new Pen(Gfx.Mix(Gfx.Faint, Gfx.Bright, Hv("close")), 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            g.DrawLine(p, RClose.X + 5.5f, RClose.Y + 5.5f, RClose.Right - 5.5f, RClose.Bottom - 5.5f);
            g.DrawLine(p, RClose.Right - 5.5f, RClose.Y + 5.5f, RClose.X + 5.5f, RClose.Bottom - 5.5f);
        }
    }

    // Text as a vector path at an exact position. bottom=false: (x, y) is the top of the glyphs; bottom=true: y is the baseline.
    static RectangleF PathText(Graphics g, string s, FontFamily fam, float em, Color c, float x, float y, bool bottom)
    {
        using (var path = new GraphicsPath())
        {
            path.AddString(s, fam, (int)FontStyle.Regular, em, PointF.Empty, StringFormat.GenericTypographic);
            var raw = path.GetBounds();
            using (var m = new Matrix()) { m.Translate(x - raw.X, (bottom ? y - raw.Height : y) - raw.Y); path.Transform(m); }
            using (var b = new SolidBrush(c)) g.FillPath(b, path);
            return path.GetBounds();
        }
    }

    // White ZX logo + name: white "Zeta" and red "X" (same font and size, natural kerning),
    // all sitting on the same baseline.
    static void DrawLogo(Graphics g, float x, float cy)
    {
        const float h = 13;
        Gfx.Logo(g, x, cy - h / 2, h, Gfx.White);
        float tx = x + Gfx.LogoWidth(h) + 8;
        using (var name = new GraphicsPath())
        using (var zeta = new GraphicsPath())
        {
            name.AddString("ZetaX", Gfx.Semi, (int)FontStyle.Regular, 16, PointF.Empty, StringFormat.GenericTypographic);
            zeta.AddString("Zeta", Gfx.Semi, (int)FontStyle.Regular, 16, PointF.Empty, StringFormat.GenericTypographic);
            var r = name.GetBounds();
            using (var m = new Matrix())
            {
                m.Translate(tx - r.X, cy + h / 2 - r.Bottom);
                name.Transform(m);
                zeta.Transform(m);
            }
            r = name.GetBounds();
            float split = zeta.GetBounds().Right + 0.5f;   // where the "a" ends and the "X" begins
            var state = g.Save();
            g.SetClip(new RectangleF(r.X - 2, r.Y - 2, split - r.X + 2, r.Height + 4), CombineMode.Intersect);
            using (var b = new SolidBrush(Gfx.White)) g.FillPath(b, name);
            g.Restore(state);
            state = g.Save();
            g.SetClip(new RectangleF(split, r.Y - 2, r.Right - split + 2, r.Height + 4), CombineMode.Intersect);
            using (var b = new SolidBrush(Gfx.Red)) g.FillPath(b, name);
            g.Restore(state);
        }
    }

    // Gray label on the left, white value on the right, same line.
    static void Row(Graphics g, string label, string value, float y, float hover)
    {
        var r = new RectangleF(PAD, y, W - PAD * 2, 20);
        Gfx.Text(g, label, 11.5f, Gfx.Mix(Gfx.Dim, Gfx.Bright, hover * 0.6f), r, StringAlignment.Near);
        Gfx.Text(g, value, 12.5f, Gfx.Bright, r, StringAlignment.Far, FontStyle.Regular, Gfx.NumMed);
    }

    float XOf(int v) { return RSlider.X + RSlider.Width * (v - SMIN) / (float)(SMAX - SMIN); }
    float DelayXOf(int v) { return RDelay.X + RDelay.Width * (v - DMIN) / (float)(DMAX - DMIN); }

    string FormatHotkey()
    {
        string text = "";
        if ((Engine.HotkeyModifiers & 2) != 0) text += "Ctrl+";
        if ((Engine.HotkeyModifiers & 1) != 0) text += "Alt+";
        if ((Engine.HotkeyModifiers & 4) != 0) text += "Shift+";
        return text + new KeysConverter().ConvertToString((Keys)Engine.HotkeyKey);
    }

    static void Track(Graphics g, RectangleF r, float x1, float x2)
    {
        float y = r.Y + r.Height / 2;
        using (var p = new Pen(Gfx.Rule, 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawLine(p, r.X, y, r.Right, y);
        using (var p = new Pen(Gfx.Bright, 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawLine(p, x1, y, x2, y);
    }

    // Small solid knob, no glow; a black ring separates it from the track. Grows a little on hover.
    static void Knob(Graphics g, float x, float y, float hover, float press)
    {
        float r = 4.5f + 1.2f * hover + 0.8f * press, ring = r + 2;
        using (var b = new SolidBrush(Gfx.Bg)) g.FillEllipse(b, x - ring, y - ring, ring * 2, ring * 2);
        using (var b = new SolidBrush(Gfx.Bright)) g.FillEllipse(b, x - r, y - r, r * 2, r * 2);
    }

    const float CHECK_BOX = 14, CHECK_TEXT = CHECK_BOX + 8;   // standard box size and where the text starts

    void DrawCheck(Graphics g, RectangleF r, string label, string id)
    {
        float h = Hv(id), c = chk[id], p = Pr(id);
        float s = CHECK_BOX * (1 - 0.12f * p);
        float by = r.Y + (r.Height - CHECK_BOX) / 2;
        var box = new RectangleF(r.X + (CHECK_BOX - s) / 2, by + (CHECK_BOX - s) / 2, s, s);
        using (var path = Gfx.Round(box, 3.5f))
        {
            if (c < 1)
                using (var pen = new Pen(Gfx.Mix(Gfx.Faint, Gfx.Dim, h), 1.3f)) g.DrawPath(pen, path);
            if (c > 0)
            {
                using (var b = new SolidBrush(Color.FromArgb((int)(255 * c), Gfx.Bright))) g.FillPath(b, path);
                using (var pen = new Pen(Color.FromArgb((int)(255 * c), Gfx.Bg), 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                {
                    float k = s / 14f;
                    g.DrawLines(pen, new[] {
                        new PointF(box.X + 3.2f * k, box.Y + 7.4f * k), new PointF(box.X + 6f * k, box.Y + 10.2f * k), new PointF(box.X + 11f * k, box.Y + 4f * k) });
                }
            }
        }
        Gfx.Text(g, label, 11.5f, Gfx.Mix(Gfx.Dim, Gfx.Bright, Math.Max(h, c)), new RectangleF(r.X + CHECK_TEXT, r.Y, r.Width - CHECK_TEXT, r.Height), StringAlignment.Near);
    }

    // ---------- mouse ----------
    // Converts window pixels to design coordinates (before scaling).
    static Point D(Point p) { return new Point((int)Math.Round(p.X / S), (int)Math.Round(p.Y / S)); }

    string HitTest(Point p)
    {
        if (RClose.Contains(p)) return "close";
        if (RMin.Contains(p)) return "min";
        if (RFold.Contains(p)) return "fold";
        if (RPower.Contains(p)) return "power";
        if (Collapsed) return "";
        if (ROverlay.Contains(p)) return "overlay";
        if (RRight.Contains(p)) return "right";
        if (RBlock.Contains(p)) return "block";
        if (RBind.Contains(p)) return "bind";
        if (RMode.Contains(p)) return "mode";
        if (RectangleF.Inflate(RSlider, 8, 5).Contains(p))
            return Math.Abs(p.X - XOf(Engine.CpsMin)) <= Math.Abs(p.X - XOf(Engine.CpsMax)) && p.X <= XOf(Engine.CpsMax) ? "h1" : "h2";
        if (!Engine.Standard && RectangleF.Inflate(RDelay, 8, 5).Contains(p)) return "delay";
        return "";
    }

    // Very light tick when a slider value changes (rate-limited so it never turns into a buzz).
    void DetentTick()
    {
        double t = clock.Elapsed.TotalSeconds;
        if (t - lastDetent < 0.035) return;
        lastDetent = t;
        Sfx.Play(Sfx.Detent);
    }

    void SetHandle(int h, int x)
    {
        int v = Clamp(SMIN + (int)Math.Round((x - RSlider.X) / RSlider.Width * (SMAX - SMIN)), SMIN, SMAX);
        int before = h == 1 ? Engine.CpsMin : Engine.CpsMax;
        if (h == 1) Engine.CpsMin = Math.Min(v, Engine.CpsMax);
        else Engine.CpsMax = Math.Max(v, Engine.CpsMin);
        if ((h == 1 ? Engine.CpsMin : Engine.CpsMax) != before) DetentTick();
    }

    void SetDelay(int x)
    {
        int before = Engine.HoldDelay;
        Engine.HoldDelay = Clamp(DMIN + (int)Math.Round((x - RDelay.X) / RDelay.Width * (DMAX - DMIN)), DMIN, DMAX);
        if (Engine.HoldDelay / 10 != before / 10) DetentTick();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        var dp = D(e.Location);
        string id = HitTest(dp);
        if (id != "") prs[id] = 1f;
        switch (id)
        {
            case "close": Close(); return;
            case "min": Sfx.Play(Sfx.Click); WindowState = FormWindowState.Minimized; return;
            case "power": Engine.Toggle(); return;   // Toggle already plays the on/off sound
            case "overlay": ShowOverlay = !ShowOverlay; if (ShowOverlay) overlay.Show(); else overlay.Hide(); Sfx.Play(Sfx.Click); SaveCfg(); return;
            case "right": Engine.RightEnabled = !Engine.RightEnabled; Sfx.Play(Sfx.Click); SaveCfg(); return;
            case "block": Engine.BlockHit = !Engine.BlockHit; Sfx.Play(Sfx.Click); SaveCfg(); return;
            case "fold": Collapsed = !Collapsed; Engine.Binding = false; Sfx.Play(Sfx.Click); SaveCfg(); return;
            case "bind": Engine.Binding = !Engine.Binding; if (Engine.Binding) Focus(); Sfx.Play(Sfx.Click); return;
            case "mode":
                bool std = dp.X >= RMode.X + RMode.Width / 2;
                if (std != Engine.Standard) { Engine.SetStandard(std); Sfx.Play(Sfx.Click); SaveCfg(); }
                return;
            case "h1": dragHandle = 1; Sfx.Play(Sfx.Click); SetHandle(1, dp.X); Capture = true; return;
            case "h2": dragHandle = 2; Sfx.Play(Sfx.Click); SetHandle(2, dp.X); Capture = true; return;
            case "delay": dragHandle = 3; Sfx.Play(Sfx.Click); SetDelay(dp.X); Capture = true; return;
        }
        ReleaseCapture();
        SendMessage(Handle, 0xA1, (IntPtr)2, IntPtr.Zero);
        SaveCfg();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var dp = D(e.Location);
        if (dragHandle == 1 || dragHandle == 2) { SetHandle(dragHandle, dp.X); return; }
        if (dragHandle == 3) { SetDelay(dp.X); return; }
        string id = HitTest(dp);
        if (id != hoverId)
        {
            double t = clock.Elapsed.TotalSeconds;
            if (id != "" && t - lastHoverSound > 0.04) { Sfx.Play(Sfx.Hover); lastHoverSound = t; }
            hoverId = id;
            Cursor = id != "" ? Cursors.Hand : Cursors.Default;
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (dragHandle != 0) { dragHandle = 0; Capture = false; SaveCfg(); }
    }

    protected override void OnMouseLeave(EventArgs e) { if (dragHandle == 0) hoverId = ""; base.OnMouseLeave(e); }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        int d = Math.Sign(e.Delta);
        if (hoverId == "h1") Engine.CpsMin = Clamp(Engine.CpsMin + d, SMIN, Engine.CpsMax);
        else if (hoverId == "h2") Engine.CpsMax = Clamp(Engine.CpsMax + d, Engine.CpsMin, SMAX);
        else if (hoverId == "delay") Engine.HoldDelay = Clamp(Engine.HoldDelay + d * 10, DMIN, DMAX);
        else return;
        DetentTick();
        SaveCfg();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (Engine.Binding)
        {
            e.Handled = true;
            e.SuppressKeyPress = true;
            if (e.KeyCode == Keys.Escape)
            {
                Engine.Binding = false;
                return;
            }
            if (e.KeyCode == Keys.ControlKey || e.KeyCode == Keys.ShiftKey || e.KeyCode == Keys.Menu) return;

            int modifiers = (e.Control ? 2 : 0) | (e.Alt ? 1 : 0) | (e.Shift ? 4 : 0);
            if (modifiers == 0)
            {
                MessageBox.Show("Use Ctrl, Alt or Shift with the key to avoid accidental toggles.",
                    "Global hotkey", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (!Engine.SetHotkey(modifiers, (int)e.KeyCode))
                MessageBox.Show("That hotkey is not available. Try another combination.",
                    "Hotkey unavailable", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            else
            {
                Engine.Binding = false;
                Sfx.Play(Sfx.Click);
                SaveCfg();
            }
            return;
        }
        base.OnKeyDown(e);
    }
}
