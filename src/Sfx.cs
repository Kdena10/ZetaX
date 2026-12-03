using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

// Short, soft sounds generated in memory (sine waves with an envelope), no external files.
static class Sfx
{
    [DllImport("winmm.dll")] static extern bool PlaySound(IntPtr sound, IntPtr hmod, uint flags);
    const uint SND_ASYNC = 0x1, SND_NODEFAULT = 0x2, SND_MEMORY = 0x4;
    const int Rate = 44100;

    public static readonly IntPtr Hover = Pin(Make(0.045, t => 0.045 * Env(t, 0.0015, 0.007) * (Sin(2600, t) + 0.25 * Sin(5200, t))));
    public static readonly IntPtr Click = Pin(Make(0.07, t => 0.11 * Env(t, 0.001, 0.012) * (Sin(1500, t) + 0.3 * Sin(3000, t))));
    public static readonly IntPtr Detent = Pin(Make(0.03, t => 0.03 * Env(t, 0.001, 0.004) * Sin(3300, t)));
    public static readonly IntPtr On = Pin(Make(0.36, t => Note(t, 660, 0, 0.14) + Note(t, 990, 0.075, 0.13)));
    public static readonly IntPtr Off = Pin(Make(0.36, t => Note(t, 880, 0, 0.12) + Note(t, 587, 0.075, 0.11)));

    public static bool Enabled = true;

    public static void Play(IntPtr sound)
    {
        if (!Enabled) return;
        PlaySound(sound, IntPtr.Zero, SND_MEMORY | SND_ASYNC | SND_NODEFAULT);
    }

    // For threads that can't wait (e.g. the mouse hook).
    public static void PlayLater(IntPtr sound)
    {
        ThreadPool.QueueUserWorkItem(_ => Play(sound));
    }

    static double Sin(double f, double t) { return Math.Sin(2 * Math.PI * f * t); }

    static double Env(double t, double attack, double tau)
    {
        if (t < 0) return 0;
        double a = t < attack ? t / attack : 1;
        return a * Math.Exp(-Math.Max(0, t - attack) / tau);
    }

    static double Note(double t, double f, double start, double amp)
    {
        double u = t - start;
        if (u < 0) return 0;
        return amp * Env(u, 0.004, 0.085) * (Sin(f, u) + 0.18 * Sin(f * 2, u));
    }

    static byte[] Make(double seconds, Func<double, double> sample)
    {
        int n = (int)(Rate * seconds);
        using (var ms = new MemoryStream())
        using (var w = new BinaryWriter(ms))
        {
            w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + n * 2);
            w.Write(Encoding.ASCII.GetBytes("WAVEfmt ")); w.Write(16);
            w.Write((short)1); w.Write((short)1); w.Write(Rate); w.Write(Rate * 2); w.Write((short)2); w.Write((short)16);
            w.Write(Encoding.ASCII.GetBytes("data")); w.Write(n * 2);
            for (int i = 0; i < n; i++)
            {
                double t = (double)i / Rate;
                double fade = Math.Min(1, (seconds - t) / 0.006);   // no click at the end
                double v = Math.Max(-1, Math.Min(1, sample(t) * fade));
                w.Write((short)(v * 32767));
            }
            w.Flush();
            return ms.ToArray();
        }
    }

    // The sound plays asynchronously straight from memory, so the buffer stays pinned forever.
    static IntPtr Pin(byte[] data)
    {
        return GCHandle.Alloc(data, GCHandleType.Pinned).AddrOfPinnedObject();
    }
}
