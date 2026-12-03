using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;

static class Gfx
{
    // Monochrome palette (East Asian app minimalism): black, soft white and neutral grays.
    // Color only in tiny spots: the red X of the name and the status dot (purple on, red clicking).
    public static readonly Color Accent = Color.FromArgb(150, 100, 255);   // status dot "on"
    public static readonly Color Bright = Color.FromArgb(232, 232, 236);   // values and active controls
    public static readonly Color White = Color.FromArgb(242, 242, 245);    // name at the top
    public static readonly Color Dim = Color.FromArgb(138, 138, 146);      // labels
    public static readonly Color Faint = Color.FromArgb(78, 78, 86);       // dimmed details
    public static readonly Color Rule = Color.FromArgb(36, 36, 42);        // tracks and borders
    public static readonly Color Hot = Color.FromArgb(255, 16, 53);        // status dot "clicking"
    public static readonly Color Red = Color.FromArgb(255, 16, 53);        // logo red
    public static readonly Color Bg = Color.FromArgb(0, 0, 0);             // vantablack

    // Windows' own fonts: clean and always available.
    public static readonly FontFamily Family = Pick("Segoe UI");
    public static readonly FontFamily Light = Pick("Segoe UI Light", "Segoe UI");
    public static readonly FontFamily Semi = Pick("Segoe UI Semibold", "Segoe UI");
    // Numbers: Bahnschrift has squared (DIN-style) digits and ships with Windows 10/11.
    public static readonly FontFamily Num = Pick("Bahnschrift Light", "Bahnschrift", "Segoe UI Light");
    public static readonly FontFamily NumMed = Pick("Bahnschrift", "Segoe UI");

    static FontFamily Pick(params string[] names)
    {
        foreach (var n in names)
            try { return new FontFamily(n); } catch (ArgumentException) { }
        return FontFamily.GenericSansSerif;
    }

    public static void Glow(Graphics g, string s, float size, FontStyle st, RectangleF r, Color c, int glow, StringAlignment align, FontFamily fam = null)
    {
        using (var path = new GraphicsPath())
        using (var sf = new StringFormat { Alignment = align, LineAlignment = StringAlignment.Center })
        {
            path.AddString(s, fam ?? Family, (int)st, size, r, sf);
            for (int w = glow; w > 0; w -= 2)
                using (var pen = new Pen(Color.FromArgb(Math.Min(255, 10 + (glow - w) * 3), c), w) { LineJoin = LineJoin.Round })
                    g.DrawPath(pen, path);
            using (var b = new SolidBrush(c)) g.FillPath(b, path);
        }
    }

    // ---------- ZX logo (vector, traced from the 1254x1254 artwork: sharp corners, white) ----------
    static readonly PointF[] ZPts = {
        new PointF(197, 425), new PointF(593, 425), new PointF(593, 515), new PointF(367, 782), new PointF(593, 782),
        new PointF(593, 887), new PointF(191, 887), new PointF(191, 803), new PointF(217, 770), new PointF(434, 520), new PointF(197, 520) };
    static readonly PointF[] XPts = {
        new PointF(601, 397), new PointF(743, 397), new PointF(837, 544), new PointF(929, 397), new PointF(1070, 397), new PointF(917, 633),
        new PointF(1072, 887), new PointF(931, 887), new PointF(834, 728), new PointF(738, 887), new PointF(599, 887), new PointF(754, 633) };
    const float LX = 191, LY = 397, LW = 881, LH = 490;

    public static float LogoWidth(float height) { return height * LW / LH; }

    // Draws the logo with its top-left corner at (x, y) and the given height.
    public static void Logo(Graphics g, float x, float y, float height) { Logo(g, x, y, height, White); }

    public static void Logo(Graphics g, float x, float y, float height, Color c)
    {
        float k = height / LH;
        LogoShape(g, ZPts, c, x, y, k);
        LogoShape(g, XPts, c, x, y, k);
    }

    static void LogoShape(Graphics g, PointF[] src, Color c, float x, float y, float k)
    {
        var pts = new PointF[src.Length];
        for (int i = 0; i < src.Length; i++) pts[i] = new PointF(x + (src[i].X - LX) * k, y + (src[i].Y - LY) * k);
        using (var b = new SolidBrush(c)) g.FillPolygon(b, pts);
    }

    // Font and width cache: nothing is recreated every frame.
    static readonly System.Collections.Generic.Dictionary<string, Font> fonts = new System.Collections.Generic.Dictionary<string, Font>();
    static readonly System.Collections.Generic.Dictionary<string, float[]> widthsCache = new System.Collections.Generic.Dictionary<string, float[]>();
    static readonly StringFormat typo = MakeTypo();

    static StringFormat MakeTypo()
    {
        var sf = (StringFormat)StringFormat.GenericTypographic.Clone();
        sf.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces;
        return sf;
    }

    public static Font F(FontFamily fam, float pt, FontStyle st)
    {
        string k = fam.Name + "|" + pt + "|" + (int)st;
        Font f;
        if (!fonts.TryGetValue(k, out f)) { f = new Font(fam, pt, st); fonts[k] = f; }
        return f;
    }

    public static Color Mix(Color a, Color b, float t)
    {
        t = Math.Max(0, Math.Min(1, t));
        return Color.FromArgb((int)(a.A + (b.A - a.A) * t), (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
    }

    public static void Text(Graphics g, string s, float pt, Color c, RectangleF r, StringAlignment align, FontStyle st = FontStyle.Regular, FontFamily fam = null)
    {
        var f = F(fam ?? Family, pt, st);
        using (var b = new SolidBrush(c))
        using (var sf = (StringFormat)StringFormat.GenericTypographic.Clone())   // no extra padding: lines up exactly with the margin
        {
            sf.Alignment = align;
            sf.LineAlignment = StringAlignment.Center;
            sf.FormatFlags |= StringFormatFlags.NoWrap;
            g.DrawString(s, f, b, r, sf);
        }
    }

    // Text with letter spacing (tracking), aligned inside r.
    public static void Tracked(Graphics g, string s, float pt, Color c, RectangleF r, StringAlignment align, float tracking, FontStyle st = FontStyle.Regular, FontFamily fam = null)
    {
        var f = F(fam ?? Family, pt, st);
        var sf = typo;
        using (var b = new SolidBrush(c))
        {
            string key = f.Name + "|" + pt + "|" + (int)st + "|" + s;
            float[] widths;
            if (!widthsCache.TryGetValue(key, out widths))
            {
                widths = new float[s.Length];
                for (int i = 0; i < s.Length; i++) widths[i] = g.MeasureString(s[i].ToString(), f, PointF.Empty, sf).Width;
                widthsCache[key] = widths;
            }
            float total = 0;
            for (int i = 0; i < s.Length; i++) total += widths[i] + (i < s.Length - 1 ? tracking : 0);
            float x = align == StringAlignment.Near ? r.X : align == StringAlignment.Far ? r.Right - total : r.X + (r.Width - total) / 2;
            float y = r.Y + (r.Height - f.GetHeight(g)) / 2;
            for (int i = 0; i < s.Length; i++)
            {
                g.DrawString(s[i].ToString(), f, b, x, y, sf);
                x += widths[i] + tracking;
            }
        }
    }

    public static GraphicsPath Round(RectangleF r, float rad)
    {
        var p = new GraphicsPath();
        float d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public static void Line(Graphics g, float x1, float x2, float y, Color c, int alpha)
    {
        using (var br = new LinearGradientBrush(new PointF(x1, y), new PointF(x2, y), Color.Transparent, Color.Transparent))
        {
            br.InterpolationColors = new ColorBlend
            {
                Colors = new[] { Color.FromArgb(0, c), Color.FromArgb(alpha, c), Color.FromArgb(alpha, c), Color.FromArgb(0, c) },
                Positions = new[] { 0f, 0.15f, 0.85f, 1f }
            };
            using (var p = new Pen(br, 1)) g.DrawLine(p, x1, y, x2, y);
        }
    }

    // Pure black background with an almost invisible 1px border (slightly brighter while active).
    public static void Background(Graphics g, int w, int h, Color accent, float glow)
    {
        using (var b = new SolidBrush(Bg)) g.FillRectangle(b, 0, 0, w, h);
        Color border = glow > 0.35f ? Color.FromArgb(60, accent) : Rule;
        using (var p = new Pen(border)) g.DrawRectangle(p, 0, 0, w - 1, h - 1);
    }
}
