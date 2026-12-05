using System;
using System.Collections.Concurrent;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        // preview mode: ZetaX.exe --snapshot file.png  (renders an image, no hook)
        if (args.Length == 2 && args[0] == "--snapshot")
        {
            // three panels: off (Hold), on in Standard with block-hit, collapsed
            var w = new SystemWindow();   // loads the config (including the scale)
            int pw = (int)Math.Round(SystemWindow.W * SystemWindow.S);
            int ph = (int)Math.Round(SystemWindow.H * SystemWindow.S);
            int phc = (int)Math.Round(SystemWindow.HC * SystemWindow.S);
            using (var bmp = new Bitmap(pw * 3 + 40, ph))
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.FromArgb(40, 44, 52));
                w.Collapsed = false; Engine.Armed = false; Engine.BlockHit = false; Engine.Standard = false;
                w.SnapAnimations(); w.PaintAll(g, pw, ph);
                g.TranslateTransform(pw + 20, 0);
                Engine.Armed = true; Engine.BlockHit = true; Engine.Standard = true;
                w.SnapAnimations(); w.PaintAll(g, pw, ph);
                g.TranslateTransform(pw + 20, 0);
                w.Collapsed = true;
                w.PaintAll(g, pw, phc);
                bmp.Save(args[1]);
            }
            return;
        }

        // builds the icon: ZetaX.exe --make-icon file.ico
        if (args.Length == 2 && args[0] == "--make-icon")
        {
            MakeIcon(args[1]);
            return;
        }

        if (!Engine.Start())
        {
            MessageBox.Show("Could not install the mouse hook.", "ZetaX");
            return;
        }
        try { Application.Run(new SystemWindow()); }
        finally { Engine.Stop(); }
    }

    // Multi-size ICO (PNG inside): rounded black square + ZX logo.
    static void MakeIcon(string path)
    {
        int[] sizes = { 16, 24, 32, 48, 64, 128, 256 };
        var pngs = new byte[sizes.Length][];
        for (int i = 0; i < sizes.Length; i++)
        {
            int s = sizes[i];
            using (var bmp = new Bitmap(s, s, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.Transparent);
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    using (var bg = Gfx.Round(new RectangleF(0, 0, s, s), s * 0.22f))
                    using (var b = new SolidBrush(Color.FromArgb(255, 6, 6, 8)))
                        g.FillPath(b, bg);
                    float h = s <= 24 ? s * 0.50f : s * 0.42f;   // the logo fills more of the smaller sizes
                    float lw = Gfx.LogoWidth(h);
                    if (lw > s * 0.86f) { h *= s * 0.86f / lw; lw = Gfx.LogoWidth(h); }
                    Gfx.Logo(g, (s - lw) / 2, (s - h) / 2, h);
                }
                using (var ms = new MemoryStream())
                {
                    bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
                    pngs[i] = ms.ToArray();
                }
            }
        }
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
        using (var fs = new FileStream(path, FileMode.Create))
        using (var w = new BinaryWriter(fs))
        {
            w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                byte d = (byte)(sizes[i] >= 256 ? 0 : sizes[i]);
                w.Write(d); w.Write(d); w.Write((byte)0); w.Write((byte)0);
                w.Write((short)1); w.Write((short)32);
                w.Write(pngs[i].Length); w.Write(offset);
                offset += pngs[i].Length;
            }
            foreach (var p in pngs) w.Write(p);
        }
    }
}
