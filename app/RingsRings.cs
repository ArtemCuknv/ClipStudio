using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace ClipStudio
{
    internal sealed class Rings : IScene
    {
        private const double Step = 1.0 / 240, Speed = 373, Radius = 100;
        private const double Contact = Radius - 4.7, Pitch = 1.68, Rate = 96;
        private const double TrailRadius = 7.5;
        private const double Deg = MathEx.Deg;
        private readonly int total;
        private readonly double rotation, hueOffset, spin, handed, deflection;
        private readonly Dice physics, dust;
        private readonly Layer[] layers;
        private int tick, broken;
        private double x, y, vx, vy, zoom, progress;
        private bool streaming, timingOnly;
        private double finishTime = -1, flightTime;
        private readonly List<Wave> waves = new List<Wave>();
        private readonly List<Spark> sparks = new List<Spark>();
        private readonly PointF[] trail = new PointF[40];
        private RingField field;
        private Digits digits;

        private struct Layer
        {
            public double Direction, Half, Hue;
        }
        internal struct Wave
        {
            public double Time, R, Direction, Half;
        }
        private struct Spark
        {
            public double X, Y, Dx, Dy, Time, Life, Size;
            public int Rgb;
        }
        public int Remaining { get { return total - broken; } }
        public double HeadX { get { return x; } }
        public double HeadY { get { return y; } }

        public Rings(int seed, int start, Rings previous = null)
        {
            if (previous != null) { field = previous.field; digits = previous.digits; }
            total = start;
            bool original = seed == 739;
            var style = new Dice(seed, 0x7f4a7c15);
            physics = new Dice(seed, 0x85ebca6b);
            dust = new Dice(seed, 0xe9a417ef);
            handed = original || style.Unit() < .5 ? 1 : -1;
            rotation = original ? 0 : style.Signed(Math.PI);
            hueOffset = original ? 0 : style.Signed(180);
            spin = (original ? 34 : style.Range(30, 43)) * Deg;
            deflection = (original ? 1.82 : style.Range(1.6, 4.2)) * Deg;
            double a = rotation + handed * (-84.5 * Deg);
            vx = Math.Cos(a) * Speed; vy = Math.Sin(a) * Speed;
            x = Math.Cos(a - handed * .12) * 25;
            y = Math.Sin(a - handed * .12) * 25;
            for (int i = 0; i < trail.Length; ++i) trail[i] = new PointF((float)x, (float)y);

            var rng = new Dice(seed, 0x694e6f4a);
            layers = new Layer[total];
            // A run of similarly oriented openings creates a long cascade.
            // The following, steeper spiral forces a rebound and a new approach.
            int scale = original ? 100 : rng.Index(39) + 77;
            double factor = 100.0 / scale;
            for (int i = 0; i < total; ++i)
            {
                double k = i * factor, angle, half;
                if (k < 13) { angle = 54 + k * 1.35; half = 114; }
                else if (k < 125) { angle = 84 - k * .19; half = 86; }
                else if (k < 172) {
                    angle = 154 + (k - 127) * 1.06;
                    half = k < 127 ? 112 : k < 129 ? 143 : 131 - (k - 127) * .59;
                }
                else if (k < 213) { angle = 197 + (k - 172) * .98; half = k < 174 ? 134 : 116; }
                else if (k < 333) { angle = -19 - (k - 213) * .21; half = 83; }
                else if (k < 380) { angle = -39 + (k - 333) * .6; half = 97; }
                else if (k < 444) { angle = -12 - (k - 380) * .29; half = 94; }
                else if (k < 500) { angle = 44 + (k - 444) * .82; half = 133 - (k - 444) * .25; }
                else
                {
                    int run = (int)((k - 500) / 78);
                    angle = 211 + run * 137.5 - ((k - 500) % 78) * .3;
                    half = 90 + 15 * Math.Sin(run * 5.2);
                }
                layers[i] = new Layer {
                    Direction = rotation + handed * (angle + rng.Signed(5)) * Deg,
                    Half = (half + rng.Signed(5.5)) * Deg,
                    Hue = 184 + hueOffset + 1.45 * i - 11 * Math.Sin(i * .027) + 4 * Math.Cos(i * .027)
                };
            }
        }

        private double Angle(int i, double t) { return layers[i].Direction + handed * spin * t; }
        private double Half(int i, double t) { return layers[i].Half + .07 * Math.Sin(t * 1.3 + i * .028); }

        private void Burst(double t, double dir, double half)
        {
            double r = Radius + zoom;
            // Consecutive flashes belong to the same moving wave, even when the tips
            // of adjacent rings vary. Ease the glow without changing the collision gap.
            if (waves.Count > 0)
            {
                Wave previous = waves[waves.Count - 1];
                double diff = MathEx.Wrap(previous.Direction - dir);
                if (t - previous.Time < .03 && Math.Abs(diff) < .35 && Math.Abs(previous.Half - half) < .27)
                {
                    dir += .63 * diff;
                    half = MathEx.Lerp(half, previous.Half, .63);
                }
            }
            waves.Add(new Wave { R = r, Direction = dir, Half = half, Time = t });
            int count = (int)(half * 31);
            for (int j = 0; j < count; ++j)
            {
                double a = dir + dust.Signed(half);
                double nx = Math.Cos(a), ny = Math.Sin(a);
                double u = dust.Range(-171, 32), v = dust.Signed(52);
                sparks.Add(new Spark {
                    X = r * nx, Y = r * ny, Dx = u * nx - v * ny, Dy = u * ny + v * nx,
                    Time = t, Life = dust.Range(.085, .34), Size = dust.Range(.27, 1.05),
                    Rgb = Ink.Hsv(dust.Range(178, 341), dust.Range(.02, .38), 1)
                });
            }
            for (int j = 0; j < 6; j++)
                sparks.Add(new Spark { X = x * 1.05, Y = y * 1.05,
                    Dx = x * .49 + dust.Signed(86), Dy = y * .49 + dust.Signed(86),
                    Time = t, Life = dust.Range(.04, .17), Size = dust.Range(.35, 1.1), Rgb = 0xe5faff });
        }

        private void StepOnce()
        {
            double t = ++tick * Step;
            double lastZoom = zoom;
            zoom += ((streaming ? 18.5 : 0) - zoom) * (streaming ? .089 : .07);
            if (streaming)
            {
                double q = (Contact + zoom) / Math.Sqrt(x * x + y * y);
                x *= q; y *= q;
                progress += Step * Rate + (zoom - lastZoom) / Pitch;
            }
            else { x += vx * Step; y += vy * Step; }

            double r = Math.Sqrt(x * x + y * y);
            bool approaching = x * vx + y * vy > 0;
            if (!streaming && approaching && r >= Contact + zoom) progress = 1;
            while (broken < total && progress >= 1)
            {
                double a = Math.Atan2(y, x), dir = Angle(broken, t), half = Half(broken, t);
                if (Math.Abs(MathEx.Wrap(a - dir)) > half + .042)
                {
                    if (!timingOnly) Burst(t, dir, half);
                    ++broken;
                    progress -= 1;
                    streaming = broken < total;
                    vx = Math.Cos(a) * Speed; vy = Math.Sin(a) * Speed;
                    if (!streaming)
                    {
                        // The last opening sends the ball radially out of the square.
                        // Let the tail clear the same edge before ending the flash.
                        finishTime = t;
                        double distance = Canvas.HalfSide + TrailRadius - Math.Max(Math.Abs(x), Math.Abs(y));
                        flightTime = distance / Math.Max(Math.Abs(vx), Math.Abs(vy)) + (trail.Length - 1) * Step;
                    }
                }
                else
                {
                    // Specular reflection with a small tangential impulse from the spinning rim.
                    double nx = x / r, ny = y / r, dot = vx * nx + vy * ny;
                    double reflection = Math.Atan2(vy - 2 * dot * ny, vx - 2 * dot * nx);
                    double inward = a + Math.PI;
                    double skew = MathEx.Wrap(reflection - inward);
                    double aim = inward + .32 * skew - handed * (deflection + physics.Signed(.013));
                    vx = Math.Cos(aim) * Speed; vy = Math.Sin(aim) * Speed;
                    x = nx * (Contact + zoom - .1); y = ny * (Contact + zoom - .1);
                    streaming = false;
                    progress = 0;
                }
            }
            trail[tick % trail.Length] = new PointF((float)x, (float)y);
            while (waves.Count > 0 && t - waves[0].Time > .38) waves.RemoveAt(0);
            if (!timingOnly && (tick & 15) == 0) sparks.RemoveAll(p => t - p.Time > p.Life);
        }

        // Use the same collisions as playback, without spawning particles or drawing.
        public static double RunningTime(int seed, int start)
        {
            var test = new Rings(seed, start) { timingOnly = true };
            while (test.Remaining > 0) test.StepOnce();
            return test.finishTime + test.flightTime;
        }

        public void Advance(double time)
        {
            int target = (int)Math.Floor(time / Step + 1e-8);
            while (tick < target) StepOnce();
        }

        public void Draw(Canvas c, double time)
        {
            DrawMotion(c, time, 0);
            DrawCounter(c, Remaining);
        }

        public void DrawCounter(Canvas c, int value) { digits.Draw(c, value); }

        public void DrawMotion(Canvas c, double t, double frameSeconds)
        {
            Advance(t);
            double elapsed = Math.Max(0, t - tick * Step);
            double part = elapsed / Step;
            if (field == null || !field.Fits(c))
            {
                field = new RingField(c);
                digits = new Digits(c.Scale);
            }
            // Sample between physics ticks. Exact sub-frame travel matters for long
            // clips and for rates which do not divide the physics frequency.
            double deltaZoom = ((streaming ? 18.5 : 0) - zoom) * (streaming ? .089 : .07);
            double zoomAt = zoom + deltaZoom * part;
            double offset = streaming ? Radius + zoom + Pitch * (1 - progress - Rate * elapsed) : Radius + zoomAt;
            double hx = x + vx * elapsed, hy = y + vy * elapsed;
            if (streaming)
            {
                double ratio = MathEx.Lerp(1, (Contact + zoom + deltaZoom) / Math.Sqrt(x * x + y * y), part);
                hx = x * ratio; hy = y * ratio;
            }
            double travel = frameSeconds * (streaming ? Rate : Math.Abs(deltaZoom) / (Pitch * Step));
            field.Begin(travel);
            for (int i = broken; i < total; i++)
            {
                double rad = offset + (i - broken) * Pitch;
                if (rad > field.MaxRadius + Pitch) break;
                double hue = layers[i].Hue + 19 * t;
                field.Arc(rad, Pitch, Angle(i, t), Half(i, t), hue);
            }
            foreach (var w in waves) field.Flash(w.R, w.Direction, w.Half, t - w.Time);
            field.Paint(c);

            foreach (Spark p in sparks)
            {
                double age = t - p.Time;
                if (age >= p.Life) continue;
                double f = 1 - age / p.Life;
                c.Spot(p.X + p.Dx * age, p.Y + p.Dy * age, p.Size * (.65 + f * .45),
                    p.Rgb, MathEx.Ease(age / .012) * MathEx.Ease(f), false);
            }
            double headHue = hueOffset + 62 + 201 * t;
            int tint = Ink.Hsv(headHue, .92, 1);
            for (int j = trail.Length - 1; j > 0; j--)
            {
                int idx = (tick - j + trail.Length) % trail.Length;
                PointF p = trail[idx], q = trail[(idx + 1) % trail.Length];
                double f = 1 - j / (double)trail.Length;
                c.Spot(MathEx.Lerp(p.X, q.X, part), MathEx.Lerp(p.Y, q.Y, part), 1.8 + f * (TrailRadius - 1.8),
                    Ink.Hsv(headHue - 1.1 * j, .97, .92), f * f * .37, true);
            }
            c.Spot(hx, hy, 19, tint, .28, true);
            c.Spot(hx, hy, 10.5, tint, .83, true);
            c.Spot(hx, hy, 4.85, Ink.Blend(tint, 0xffffff, .16), 1, false);
            c.Spot(hx - .5, hy - .5, 5, 0xffffff, .69, true);
            if (finishTime >= 0)
            {
                double f = MathEx.Saturate((t - finishTime) / flightTime);
                c.Spot(0, 0, 52 + 133 * f, tint, .28 * Math.Sin(Math.PI * f), true);
                for (int j = 0; j < 380; j++)
                {
                    double a = j * 2.39996323;
                    double d = 72 + 33 * Math.Sin(17 * a) + (63 + 147 * Math.Abs(Math.Cos(41 * a))) * f;
                    c.Spot(d * Math.Cos(a), d * Math.Sin(a), 1 + .6 * Math.Sin(a * 31),
                        Ink.Hsv(headHue + j * 1.1, .53, 1), MathEx.Ease(f / .07) * (1 - f * f), false);
                }
            }
        }
    }

    // A pixel's radius and bearing never change. Cache them once, then shade concentric
    // bands with one lookup per pixel. This avoids hundreds of tessellated paths per frame.
    internal sealed unsafe class RingField
    {
        private readonly int width, height;
        private readonly double resolution;
        private readonly int[] map, background;
        private readonly Band[] rows;
        private readonly double[] profile;
        private double contrast;
        public readonly double MaxRadius;
        private struct Band
        {
            public int Colour, Direction, Half, Light, FlashDir, FlashHalf, Alpha, Edge;
        }
        public bool Fits(Canvas c) { return width == c.Width && height == c.Height; }
        public RingField(Canvas c)
        {
            width = c.Width; height = c.Height; resolution = c.Scale * 8;
            MaxRadius = Math.Sqrt(c.X0 * c.X0 + c.Y0 * c.Y0) / c.Scale;
            int length = (int)Math.Ceiling(MaxRadius * resolution) + 2;
            rows = new Band[length]; background = new int[length];
            for (int q = 0; q < length; q++)
            {
                double r = q / resolution;
                double baseGlow = Math.Exp(-.5 * MathEx.Sq(r / 163));
                background[q] = Ink.Blend(0x070610, 0x120f24, baseGlow);
            }
            map = new int[width * height];
            for (int y = 0; y < height; ++y)
            {
                double dy = y + .5 - c.Y0;
                for (int x = 0; x < width; ++x)
                {
                    double dx = x + .5 - c.X0;
                    int angle = Phase(Math.Atan2(dy, dx));
                    int r = (int)(Math.Sqrt(dx * dx + dy * dy) * 8 + .5);
                    map[y * width + x] = (r << 16) | (angle & 65535);
                }
            }
            profile = new double[1025];
            double modulation = .36 * MathEx.Ease((c.Scale * 1.68 - 1) / 2.65);
            for (int i = 0; i < profile.Length; i++)
                profile[i] = -modulation * Math.Cos(MathEx.Tau * i / 1024);
        }
        private static int Phase(double radians) { return (int)(radians * (65536 / MathEx.Tau)); }
        public void Begin(double pitchTravel)
        {
            Array.Clear(rows, 0, rows.Length);
            // A band travelling more than half its pitch per frame can appear to
            // reverse. Suppress only the repeating high-frequency line detail.
            contrast = 1 - .86 * MathEx.Ease((pitchTravel - .28) / .86);
        }
        public void Arc(double r, double pitch, double angle, double half, double hue)
        {
            double from = (r - pitch * .5) * resolution;
            double size = pitch * resolution;
            int end = Math.Min(rows.Length, (int)Math.Ceiling(from + size));
            int dir = Phase(angle), span = Phase(half);
            double fade = .446 + .065 * MathEx.Ease((r - 105) / 130);
            int baseCol = Ink.Hsv(hue, .65, fade);
            for (int q = Math.Max(0, (int)Math.Ceiling(from)); q < end; q++)
            {
                int idx = (int)((q - from) / size * 1024);
                int col = Ink.Tint(baseCol, 1 + contrast * profile[Math.Min(1024, idx)]);
                rows[q].Colour = Ink.Blend(background[q], col, .93);
                rows[q].Direction = dir;
                rows[q].Half = span;
                rows[q].Edge = Math.Max(1, 54000 / q);
            }
        }
        public void Flash(double r, double angle, double half, double age)
        {
            double life = age / .38;
            double centre = (r + age * 88) * resolution;
            double spread = (.93 + age * 18) * resolution;
            int start = Math.Max(0, (int)(centre - spread * 2.5));
            int end = Math.Min(rows.Length, (int)(centre + spread * 2.5 + 1));
            int colour = Ink.Blend(0xfffcff, 0xff81d7, MathEx.Ease(life * 1.32));
            int dir = Phase(angle), span = Phase(half);
            for (int q = start; q < end; ++q)
            {
                double d = (q - centre) / spread;
                int power = (int)(255 * (1 - MathEx.Ease(life * 1.27)) * Math.Exp(-.5 * d * d));
                if (power <= rows[q].Alpha) continue;
                rows[q].Alpha = power;
                rows[q].Light = colour;
                rows[q].FlashDir = dir;
                rows[q].FlashHalf = span;
            }
        }
        public void Paint(Canvas c)
        {
            fixed (int* m = map, bg = background)
            fixed (Band* table = rows)
            {
                int* p = c.Pixels;
                for (int n = 0; n < map.Length; n++)
                {
                    int packed = m[n];
                    int q = (int)((uint)packed >> 16);
                    Band* b = table + q;
                    int d = (short)(packed - b->Direction);
                    int inside = b->Half - (d < 0 ? -d : d);
                    int col = bg[q];
                    if (inside > -b->Edge)
                    {
                        col = inside >= b->Edge ? b->Colour :
                            Ink.Mix(col, b->Colour, 128 + 128 * inside / b->Edge);
                    }
                    if (b->Alpha > 0)
                    {
                        d = (short)(packed - b->FlashDir);
                        if (d < b->FlashHalf && d > -b->FlashHalf)
                            col = Ink.Mix(col, b->Light, b->Alpha);
                    }
                    p[n] = col;
                }
            }
        }
    }

    internal sealed class Digits
    {
        private readonly Stamp[] glyphs = new Stamp[10];
        private readonly double advance;
        public Digits(double scale)
        {
            advance = scale * 28;
            int size = (int)Math.Ceiling(56 * scale);
            using (var face = new FontFamily("Segoe UI"))
            using (var bmp = new Bitmap(size, size))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                for (int i = 0; i < 10; i++)
                using (var path = new GraphicsPath())
                {
                    g.Clear(Color.Transparent);
                    path.AddString(i.ToString(), face, (int)FontStyle.Bold, (float)(48 * scale),
                        PointF.Empty, StringFormat.GenericTypographic);
                    RectangleF b = path.GetBounds();
                    using (var move = new Matrix())
                    {
                        move.Translate((size - b.Width) * .5f - b.Left, (size - b.Height) * .5f - b.Top);
                        path.Transform(move);
                    }
                    using (var shadow = new Pen(Color.FromArgb(110, 11, 8, 24), (float)(2 * scale)))
                    using (var white = new SolidBrush(Color.FromArgb(248, 246, 255)))
                    {
                        g.DrawPath(shadow, path); g.FillPath(white, path);
                    }
                    var stamp = new Stamp(size, size);
                    for (int y = 0; y < size; y++)
                        for (int x = 0; x < size; x++) stamp.Data[y * size + x] = bmp.GetPixel(x, y).ToArgb();
                    glyphs[i] = stamp;
                }
            }
        }
        public void Draw(Canvas c, int value)
        {
            string s = value.ToString();
            double start = c.X0 - advance * (s.Length - 1) * .5;
            for (int i = 0; i < s.Length; ++i)
            {
                var stamp = glyphs[s[i] - '0'];
                c.Blit(stamp, (int)Math.Round(start + i * advance - stamp.Width * .5), (c.Height - stamp.Height) / 2);
            }
        }
    }
}
