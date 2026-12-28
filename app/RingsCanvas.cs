using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace ClipStudio
{
    // Both simulations use the same 400-unit square. Resolution only affects rasterisation.
    internal static class MathEx
    {
        public const double Tau = Math.PI * 2;
        public const double Deg = Math.PI / 180;
        public static double Clamp(double x, double lo, double hi) { return x < lo ? lo : x > hi ? hi : x; }
        public static double Saturate(double x) { return x <= 0 ? 0 : x >= 1 ? 1 : x; }
        public static double Ease(double x) { x = Saturate(x); return x * x * (3 - 2 * x); }
        public static double Lerp(double a, double b, double x) { return a + (b - a) * x; }
        public static double Sq(double x) { return x * x; }
        public static double Wrap(double angle)
        {
            return angle - Tau * Math.Floor((angle + Math.PI) / Tau);
        }
    }

    // Independent random streams keep physics invariant when the render size or FPS changes.
    internal sealed class Dice
    {
        private uint state;
        public Dice(int seed, uint stream)
        {
            state = (uint)seed ^ stream;
            if (state == 0) state = 0x7d74ef6a;
            for (int i = 0; i < 5; i++) Next();
        }
        private uint Next()
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            return state;
        }
        public double Unit() { return Next() * (1.0 / 4294967296.0); }
        public int Index(int n) { return (int)(Unit() * n); }
        public double Range(double a, double b) { return a + (b - a) * Unit(); }
        public double Signed(double width) { return Range(-width, width); }
    }

    internal static class Ink
    {
        private static int Byte(double v) { return v < 0 ? 0 : v > 255 ? 255 : (int)(v + .5); }

        public static int Rgb(double r, double g, double b) { return (Byte(r) << 16) | (Byte(g) << 8) | Byte(b); }
        public static int Tint(int c, double f)
        {
            return Rgb(((c >> 16) & 255) * f, ((c >> 8) & 255) * f, (c & 255) * f);
        }
        public static int Hsv(double hue, double saturation, double value)
        {
            double h = (hue / 360.0 - Math.Floor(hue / 360.0)) * 6;
            double v = value * 255;
            double m = v * (1 - saturation);
            double x = v - (v - m) * Math.Abs(h % 2 - 1);
            switch ((int)h)
            {
                case 0: return Rgb(v, x, m);
                case 1: return Rgb(x, v, m);
                case 2: return Rgb(m, v, x);
                case 3: return Rgb(m, x, v);
                case 4: return Rgb(x, m, v);
                default: return Rgb(v, m, x);
            }
        }
        public static int Blend(int a, int b, double f)
        {
            return Mix(a, b, (int)(MathEx.Saturate(f) * 256 + .5));
        }

        // Fixed-point source-over on packed RGB. Alpha (0..256) is supplied separately.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int Mix(int a, int b, int alpha)
        {
            unchecked
            {
                int i = 256 - alpha;
                int rb = (a & 0xff00ff) * i + (b & 0xff00ff) * alpha;
                int g = (a & 0xff00) * i + (b & 0xff00) * alpha;
                return ((rb >> 8) & 0xff00ff) | ((g >> 8) & 0xff00);
            }
        }
    }

    // FFmpeg reads this pinned BGRX buffer directly. GDI+ shares it for vector strokes.
    internal sealed unsafe class Canvas : IDisposable
    {
        public const double HalfSide = 200;
        public readonly int Width, Height;
        public readonly double Scale, X0, Y0;
        public readonly byte[] Bytes;
        public readonly Bitmap Image;
        public readonly int* Pixels;
        private GCHandle pin;

        public Canvas(int w, int h)
        {
            Width = w; Height = h;
            X0 = w * .5; Y0 = h * .5; Scale = Math.Min(w, h) / (2 * HalfSide);
            Bytes = new byte[checked(w * h * 4)];
            pin = GCHandle.Alloc(Bytes, GCHandleType.Pinned);
            Pixels = (int*)pin.AddrOfPinnedObject().ToPointer();
            Image = new Bitmap(w, h, w * 4, PixelFormat.Format32bppRgb, pin.AddrOfPinnedObject());
        }

        public Graphics Vector()
        {
            Graphics g = Graphics.FromImage(Image);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TranslateTransform((float)X0, (float)Y0);
            g.ScaleTransform((float)Scale, (float)Scale);
            return g;
        }
        public void Dispose()
        {
            Image.Dispose();
            if (pin.IsAllocated) pin.Free();
        }

        // Two falloffs are useful here. The soft one is also used for particle glows.
        public void Spot(double x, double y, double radius, int rgb, double opacity, bool soft)
        {
            if (opacity <= 0 || radius <= 0) return;
            x = X0 + x * Scale - .5;
            y = Y0 + y * Scale - .5;
            double r = radius * Scale;
            if (r < .65) { opacity *= r / .65; r = .65; }
            int l = Math.Max(0, (int)(x - r - 1));
            int t = Math.Max(0, (int)(y - r - 1));
            int right = Math.Min(Width - 1, (int)(x + r + 1));
            int bottom = Math.Min(Height - 1, (int)(y + r + 1));
            double outer = (r + .5) * (r + .5);
            double inv = 1.0 / outer;
            double k = MathEx.Saturate(opacity) * 256;
            for (int j = t; j <= bottom; j++)
            {
                double dy = (y - j) * (y - j);
                int* p = Pixels + j * Width;
                for (int i = l; i <= right; i++)
                {
                    double d = dy + (i - x) * (i - x);
                    if (d >= outer) continue;
                    double f = soft ? (1 - d * inv) : Math.Min(1, (outer - d) / (2 * r));
                    if (soft) f = f * f * f;
                    p[i] = Ink.Mix(p[i], rgb, (int)(f * k));
                }
            }
        }

        public void Blit(Stamp stamp, int left, int top)
        {
            int start = Math.Max(0, -left), end = Math.Min(stamp.Width, Width - left);
            int first = Math.Max(0, -top), last = Math.Min(stamp.Height, Height - top);
            if (end <= start || last <= first) return;
            fixed (int* source = stamp.Data)
            {
                for (int j = first; j < last; j++)
                {
                    int* dst = Pixels + (top + j) * Width + left;
                    int* src = source + j * stamp.Width;
                    for (int i = start; i < end; i++)
                    {
                        int value = src[i];
                        int a = (int)((uint)value >> 24);
                        if (a == 255) dst[i] = value & 0xffffff;
                        else if (a != 0) dst[i] = Ink.Mix(dst[i], value, a);
                    }
                }
            }
        }
    }

    internal sealed class Stamp
    {
        public readonly int Width, Height;
        public readonly int[] Data;
        public Stamp(int w, int h) { Width = w; Height = h; Data = new int[w * h]; }
        public void Put(int x, int y, int rgb, double alpha)
        {
            Data[y * Width + x] = ((int)(MathEx.Saturate(alpha) * 255 + .5) << 24) | rgb;
        }
    }

    internal interface IScene
    {
        // Time is in seconds of choreography. Clip maps it to the chosen MP4 duration.
        void Draw(Canvas canvas, double time);
    }
}
