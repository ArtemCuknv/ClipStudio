using System;

namespace ClipStudio
{
    // Geometry is in the same 400-unit square as the two original scenes.
    internal static unsafe class ArcadeArt
    {
        public static void Backdrop(Canvas c, int upper, int lower, int glow, int seed)
        {
            for (int j = 0; j < c.Height; j++)
            {
                double y = (j + .5 - c.Y0) / c.Scale;
                int row = Ink.Blend(upper, lower, .5 + y / 400);
                int* p = c.Pixels + j * c.Width;
                for (int i = 0; i < c.Width; i++)
                {
                    double x = (i + .5 - c.X0) / c.Scale;
                    double f = Math.Max(0, 1 - (x * x + .7 * MathEx.Sq(y + 24)) / 84500);
                    p[i] = Ink.Blend(row, glow, f * f);
                }
            }
            var rnd = new Dice(seed, 0x184ece55);
            for (int i = 0; i < 390; ++i)
                c.Spot(rnd.Signed(199), rnd.Signed(199), rnd.Range(.12, .65),
                    0xb9c8ff, rnd.Range(.03, .27), false);
        }

        // Screen blending makes overlapping pools of light brighten each other.
        public static void Glow(Canvas c, double x, double y, double radius, int rgb, double opacity)
        {
            if (opacity < .004 || radius < .05) return;
            x = x * c.Scale + c.X0 - .5;
            y = y * c.Scale + c.Y0 - .5;
            double r = radius * c.Scale, inv = 1 / (r * r);
            double strength = 256 * MathEx.Saturate(opacity);
            // Only scan the chord with a non-zero eight-bit contribution.
            double outer = r * r * (1 - 1 / Math.Pow(strength, 1.0 / 3));
            int t = Math.Max(0, (int)(y - r)), bottom = Math.Min(c.Height - 1, (int)(y + r));
            int red = rgb >> 16 & 255, green = rgb >> 8 & 255, blue = rgb & 255;
            for (int j = t; j <= bottom; ++j)
            {
                int* p = c.Pixels + j * c.Width;
                double dy = MathEx.Sq(j - y);
                if (dy >= outer) continue;
                double extent = Math.Sqrt(outer - dy);
                int l = Math.Max(0, (int)Math.Ceiling(x - extent)), right = Math.Min(c.Width - 1, (int)(x + extent));
                double amount = 1 - dy * inv;
                for (int i = l; i <= right; ++i)
                {
                    double f = amount - (i - x) * (i - x) * inv;
                    int a = (int)(strength * f * f * f);
                    int col = p[i], cr = col >> 16 & 255, cg = col >> 8 & 255, cb = col & 255;
                    p[i] = col + (((255 - cr) * red * a >> 16) << 16) +
                        (((255 - cg) * green * a >> 16) << 8) + ((255 - cb) * blue * a >> 16);
                }
            }
        }

        // Integrate the bright centre and diffuse light of a tapered trail in
        // a single pass. Each straight section ends exactly at a reflected path.
        public static void Trail(Canvas c, double x1, double y1, double x2, double y2,
            double begin, double end, double radius, int colour, double opacity)
        {
            double dx = (x2 - x1) * c.Scale, dy = (y2 - y1) * c.Scale;
            double length = Math.Sqrt(dx * dx + dy * dy);
            if (length < .12) return;
            double x = x1 * c.Scale + c.X0 - .5, y = y1 * c.Scale + c.Y0 - .5;
            double nx = dx / length, ny = dy / length;
            double r = radius * c.Scale, limit = r * (.38 + 1.54 * end);
            double slope = (end - begin) / length;
            int top = Math.Max(0, (int)(y + Math.Min(0, dy) - limit));
            int bottom = Math.Min(c.Height - 1, (int)(y + Math.Max(0, dy) + limit));
            int left = Math.Max(0, (int)(x + Math.Min(0, dx) - limit));
            int right = Math.Min(c.Width - 1, (int)(x + Math.Max(0, dx) + limit));
            for (int j = top; j <= bottom; ++j)
            {
                double v = j - y;
                int l = left, h = right;
                if (Math.Abs(ny) > .2)
                {
                    double centre = x + v * nx / ny;
                    double span = limit / Math.Abs(ny);
                    l = Math.Max(l, (int)(centre - span)); h = Math.Min(h, (int)(centre + span));
                }
                double along = (l - x) * nx + v * ny, across = v * nx - (l - x) * ny;
                int* p = c.Pixels + j * c.Width;
                for (int i = l; i <= h; ++i, along += nx, across -= ny)
                {
                    if (along < 0 || along >= length) continue;
                    double f = begin + slope * along;
                    double d = Math.Abs(across);
                    double soft = r * (.38 + 1.54 * f);
                    if (d >= soft) continue;
                    double core = MathEx.Saturate(r * (.04 + .68 * f) + .5 - d);
                    double glow = 1 - d / soft;
                    double power = f * (.89 * core + (1 - core) * .83 * f * glow * glow);
                    p[i] = Ink.Mix(p[i], colour, (int)(256 * opacity * power));
                }
            }
        }

        public static void Ring(Canvas c, double x, double y, double radius, double weight, int rgb, double opacity)
        {
            if (opacity < .004 || radius <= 0) return;
            x = x * c.Scale + c.X0 - .5; y = y * c.Scale + c.Y0 - .5;
            double r = radius * c.Scale, half = Math.Max(.5, weight * c.Scale * .5);
            double outer = r + half + .5, inner = Math.Max(0, r - half - .5);
            double amplitude = 256 * MathEx.Saturate(opacity) * Math.Min(1, weight * c.Scale);
            int left = Math.Max(0, (int)(x - outer)), top = Math.Max(0, (int)(y - outer));
            int right = Math.Min(c.Width - 1, (int)(x + outer)), bottom = Math.Min(c.Height - 1, (int)(y + outer));
            for (int j = top; j <= bottom; j++)
            {
                double dy = MathEx.Sq(j - y);
                int* p = c.Pixels + j * c.Width;
                for (int i = left; i <= right; i++)
                {
                    double d = (i - x) * (i - x) + dy;
                    if (d >= outer * outer || d < inner * inner) continue;
                    double f = Math.Min(1, half + .5 - Math.Abs(Math.Sqrt(d) - r));
                    p[i] = Ink.Mix(p[i], rgb, (int)(amplitude * f));
                }
            }
        }

        public static void Beam(Canvas c, double x, double y, double x2, double y2,
            double width, int rgb, double opacity)
        {
            if (opacity <= .003 || width <= 0) return;
            double dx = (x2 - x) * c.Scale, dy = (y2 - y) * c.Scale;
            x = c.X0 + x * c.Scale - .5; y = c.Y0 + y * c.Scale - .5;
            double inv = 1 / Math.Max(.000001, dx * dx + dy * dy);
            double r = Math.Max(.5, width * c.Scale * .5);
            double limit = r + .5, outer = limit * limit;
            double alpha = 256 * MathEx.Saturate(opacity) * Math.Min(1, width * c.Scale);
            int left = Math.Max(0, (int)(x + Math.Min(dx, 0) - limit));
            int right = Math.Min(c.Width - 1, (int)(x + Math.Max(dx, 0) + limit));
            int top = Math.Max(0, (int)(y + Math.Min(dy, 0) - limit));
            int bottom = Math.Min(c.Height - 1, (int)(y + Math.Max(dy, 0) + limit));
            for (int j = top; j <= bottom; j++)
            {
                double v = j - y;
                int* p = c.Pixels + c.Width * j;
                for (int i = left; i <= right; i++)
                {
                    double u = i - x;
                    double k = MathEx.Saturate((u * dx + v * dy) * inv);
                    double d = MathEx.Sq(u - k * dx) + MathEx.Sq(v - k * dy);
                    if (d >= outer) continue;
                    p[i] = Ink.Mix(p[i], rgb, (int)(alpha * Math.Min(1, limit - Math.Sqrt(d))));
                }
            }
        }

        // Signed distance to the edges of a triangle gives subpixel coverage even
        // when a shard turns nearly edge-on.
        public static void Triangle(Canvas c, double x1, double y1, double x2, double y2,
            double x3, double y3, int rgb, double opacity)
        {
            if (opacity < .005) return;
            double s = c.Scale, ox = c.X0 - .5, oy = c.Y0 - .5;
            x1 = x1 * s + ox; x2 = x2 * s + ox; x3 = x3 * s + ox;
            y1 = y1 * s + oy; y2 = y2 * s + oy; y3 = y3 * s + oy;
            double ax = y1 - y2, ay = x2 - x1, bx = y2 - y3, by = x3 - x2, cx = y3 - y1, cy = x1 - x3;
            double cross = ax * (x3 - x1) + ay * (y3 - y1);
            if (Math.Abs(cross) < .04) return;
            double sign = cross < 0 ? -1 : 1;
            double a = sign / Math.Sqrt(ax * ax + ay * ay), b = sign / Math.Sqrt(bx * bx + by * by);
            double d = sign / Math.Sqrt(cx * cx + cy * cy);
            ax *= a; ay *= a; bx *= b; by *= b; cx *= d; cy *= d;
            int left = Math.Max(0, (int)(Math.Min(x1, Math.Min(x2, x3)) - .5));
            int right = Math.Min(c.Width - 1, (int)(Math.Max(x1, Math.Max(x2, x3)) + .5));
            int top = Math.Max(0, (int)(Math.Min(y1, Math.Min(y2, y3)) - .5));
            int bottom = Math.Min(c.Height - 1, (int)(Math.Max(y1, Math.Max(y2, y3)) + .5));
            double strength = 256 * MathEx.Saturate(opacity);
            for (int j = top; j <= bottom; ++j)
            {
                double fa = .5 + (j - y1) * ay + (left - x1) * ax;
                double fb = .5 + (j - y2) * by + (left - x2) * bx;
                double fc = .5 + (j - y3) * cy + (left - x3) * cx;
                int* p = c.Pixels + c.Width * j;
                for (int i = left; i <= right; ++i, fa += ax, fb += bx, fc += cx)
                {
                    double edge = Math.Min(fa, Math.Min(fb, fc));
                    if (edge > 0) p[i] = Ink.Mix(p[i], rgb, (int)(strength * Math.Min(1, edge)));
                }
            }
        }
    }

    // Precomputed glass sphere shaders. Highlights follow the world light even
    // while the centre and the radius move continuously between pixels.
    internal sealed class Bead
    {
        private const int R = 44, W = R * 2 + 1;
        private readonly int[] tex = new int[W * W];
        public readonly int Colour;
        public Bead(int rgb)
        {
            Colour = rgb;
            for (int j = -R; j <= R; ++j)
            for (int i = -R; i <= R; ++i)
            {
                double x = (double)i / R, y = (double)j / R;
                double z = Math.Sqrt(Math.Max(0, 1 - x * x - y * y));
                double bounce = Math.Exp(-MathEx.Sq((z - .52) / .17)) * Math.Max(0, .45 * x + y);
                double key = Math.Max(0, -.41 * x - .72 * y + .56 * z);
                double gloss = Math.Exp(-MathEx.Sq((x + .33) / .22) - MathEx.Sq((y + .48) / .155));
                double window = Math.Exp(-MathEx.Sq((x + .08) / .67) - MathEx.Sq((y + .59) / .22));
                int baseCol = Ink.Tint(rgb, .6 + .47 * key + .55 * bounce);
                int lit = Ink.Blend(baseCol, 0xe9fdff, .43 * MathEx.Sq(1 - z) + .25 * window + .16 * bounce);
                tex[(j + R) * W + i + R] = Ink.Blend(lit, 0xffffff, gloss * 1.65);
            }
        }
        public unsafe void Draw(Canvas c, double x, double y, double radius)
        {
            double r = radius * c.Scale;
            if (r < .15) return;
            x = x * c.Scale + c.X0 - .5; y = y * c.Scale + c.Y0 - .5;
            int l = Math.Max(0, (int)Math.Ceiling(x - r - .5)), t = Math.Max(0, (int)Math.Ceiling(y - r - .5));
            int right = Math.Min(c.Width - 1, (int)(x + r + .5)), bottom = Math.Min(c.Height - 1, (int)(y + r + .5));
            double outside = MathEx.Sq(r + .5), k = 128 / Math.Max(.5, r);
            double uv = (R + .499) / (r + .5);
            for (int j = t; j <= bottom; j++)
            {
                int row = (int)(R + .5 + (j - y) * uv) * W;
                int* p = c.Pixels + j * c.Width;
                double dy = MathEx.Sq(j - y);
                for (int i = l; i <= right; i++)
                {
                    double d = (i - x) * (i - x) + dy;
                    if (d >= outside) continue;
                    int col = tex[row + (int)(R + .5 + (i - x) * uv)];
                    p[i] = outside - d >= 2 * r ? col : Ink.Mix(p[i], col, (int)((outside - d) * k));
                }
            }
        }
    }
}
