using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

class Overlay : Form
{
    const int OW = 150, OH = 30;   // design size (before scaling)
    float s = 1f;

    public Overlay()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        Location = new Point(14, 14);
        ClientSize = new Size(OW, OH);
        DoubleBuffered = true;
        Opacity = 0.85;
    }

    public void ApplyScale(float scale)
    {
        s = scale;
        ClientSize = new Size((int)Math.Round(OW * s), (int)Math.Round(OH * s));
    }

    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.ExStyle |= 0x80000 | 0x20 | 0x80 | 0x08000000; return cp; }   // click-through
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        bool on = Engine.Armed, hot = Engine.ClickingL || Engine.ClickingR;
        Gfx.Background(g, Width, Height, Gfx.Bright, on ? 1f : 0f);
        g.ScaleTransform(s, s);
        using (var b = new SolidBrush(hot ? Gfx.Hot : on ? Gfx.Accent : Gfx.Faint)) g.FillEllipse(b, 12, 12, 7, 7);
        Gfx.Text(g, on ? "Active" : "Inactive", 11f, on ? Gfx.Bright : Gfx.Dim, new RectangleF(24, 0, 80, OH), StringAlignment.Near);
        Gfx.Text(g, SystemWindow.LiveCps + " CPS", 11.5f, Gfx.Bright, new RectangleF(70, 0, OW - 80, OH), StringAlignment.Far, FontStyle.Regular, Gfx.NumMed);
    }
}
