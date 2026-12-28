using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading;

namespace ClipStudio
{
    internal sealed partial class Marbles
    {
        private readonly double[] hues = { 345, 3, 23, 49, 64, 94, 116, 144, 176, 190, 214, 242, 270, 297, 323, 335 };
        private readonly int[] colours = new int[16];
        private readonly Stamp[] atlas = new Stamp[16];
        private readonly Rotor[] displayArms = new Rotor[4];
        private byte[] background;
        private int bgWidth, bgHeight;
        public int DisplayCount { get; private set; }

        // Store positions instead of whole images. A loop or a backwards seek can
        // reuse the same physics, and any fractional time has two neighbouring poses.
        private struct Pose
        {
            public float X, Y, R;
            public ushort Id;
            public byte Colour;
        }
        private readonly Pose[][] history = new Pose[StepsPerSecond * 10 + 1][];
        private readonly byte[,] light = new byte[StepsPerSecond * 10 + 1, 2];
        private void SavePose()
        {
            var frame = new Pose[n];
            for (int i = 0; i < n; i++)
            {
                Ball b = balls[i];
                frame[i] = new Pose { X = (float)b.SmoothX, Y = (float)b.SmoothY,
                    R = (float)b.R, Id = (ushort)b.Id, Colour = (byte)b.Colour };
            }
            light[tick, 0] = (byte)flashHues[0];
            light[tick, 1] = (byte)flashHues[1];
            Volatile.Write(ref history[tick], frame);
        }

        private void Prepare(Canvas c)
        {
            if (background != null && bgWidth == c.Width && bgHeight == c.Height) return;
            bgWidth = c.Width; bgHeight = c.Height;
            using (var g = c.Vector())
            using (var path = new GraphicsPath())
            {
                g.Clear(Color.FromArgb(7, 4, 15));
                path.AddEllipse(-278, -278, 556, 556);
                using (var glow = new PathGradientBrush(path))
                {
                    glow.CenterColor = Color.FromArgb(18, 12, 31);
                    glow.SurroundColors = new Color[] { Color.FromArgb(7, 4, 15) };
                    g.FillPath(glow, path);
                }
            }
            background = (byte[])c.Bytes.Clone();
            for (int i = 0; i < hues.Length; i++)
            {
                colours[i] = Ink.Hsv(hues[i] + shift, .885, .998);
                if (atlas[i] == null) atlas[i] = Sphere(colours[i]);
            }
        }

        // Shade a sphere from its normals. A broad key light, a small specular highlight
        // and a coloured internal reflection keep the balls legible in a dense cluster.
        private const int TexRadius = 72;
        private struct Shade { public float Level; public int Rim, Glint; }
        private static readonly Shade[] normals = BuildNormals();
        private static Shade[] BuildNormals()
        {
            int width = 2 * TexRadius + 1;
            var result = new Shade[width * width];
            for (int y = -TexRadius; y <= TexRadius; y++)
            for (int x = -TexRadius; x <= TexRadius; x++)
            {
                double u = (double)x / TexRadius, v = (double)y / TexRadius;
                double rr = u * u + v * v;
                double z = Math.Sqrt(Math.Max(0, 1 - rr));
                double key = Math.Max(0, -.49 * u - .78 * v + .39 * z);
                double fresnel = Math.Pow(1 - z, 1.35);
                double bounce = Math.Exp(-MathEx.Sq((rr - .66) / .25)) * Math.Max(0, v + .3 * u);
                double gloss = Math.Exp(-MathEx.Sq((u + .337) / .188) - MathEx.Sq((v + .472) / .154));
                double window = Math.Exp(-MathEx.Sq((v + .62) / .195) - MathEx.Sq((u + .06) / .65));
                result[(y + TexRadius) * width + x + TexRadius] = new Shade {
                    Level = (float)(.675 + .35 * key + .35 * bounce + .16 * fresnel),
                    Rim = (int)(256 * (.32 * fresnel + .19 * window + .1 * bounce)),
                    Glint = (int)(256 * Math.Min(1, gloss * 1.3))
                };
            }
            return result;
        }
        private static Stamp Sphere(int colour)
        {
            var result = new Stamp(2 * TexRadius + 1, 2 * TexRadius + 1);
            for (int i = 0; i < normals.Length; i++)
            {
                var s = normals[i];
                int col = Ink.Mix(Ink.Tint(colour, s.Level), 0xe7fbff, s.Rim);
                result.Data[i] = Ink.Mix(col, 0xffffff, s.Glint);
            }
            return result;
        }
        // Shade from a common texture, but compute edge coverage from the true
        // floating-point position and radius. No half-pixel snapping or size steps.
        private unsafe void DrawBall(Canvas c, double x, double y, double radius, int colour)
        {
            double r = radius * c.Scale;
            if (r < .15) return;
            x = x * c.Scale + c.X0 - .5;
            y = y * c.Scale + c.Y0 - .5;
            int x0 = Math.Max(0, (int)Math.Ceiling(x - r - .5));
            int x1 = Math.Min(c.Width - 1, (int)(x + r + .5));
            int y0 = Math.Max(0, (int)Math.Ceiling(y - r - .5));
            int y1 = Math.Min(c.Height - 1, (int)(y + r + .5));
            double outer = (r + .5) * (r + .5), inner = r < .5 ? -1 : (r - .5) * (r - .5);
            double inv = 128.0 / Math.Max(.5, r);
            double coord = (TexRadius + .499) / (r + .5);
            int stride = 2 * TexRadius + 1;
            int[] tex = atlas[colour].Data;
            for (int j = y0; j <= y1; j++)
            {
                int row = (int)(TexRadius + .5 + (j - y) * coord) * stride;
                double dy2 = MathEx.Sq(j - y);
                int* p = c.Pixels + j * c.Width;
                for (int i = x0; i <= x1; i++)
                {
                    double d = (i - x) * (i - x) + dy2;
                    if (d >= outer) continue;
                    int col = tex[row + (int)(TexRadius + .5 + (i - x) * coord)];
                    p[i] = d <= inner ? col : Ink.Mix(p[i], col, (int)((outer - d) * inv));
                }
            }
        }
        private static void Stroke(Graphics g, Rotor arm, double width, int rgb, int alpha, float dy)
        {
            using (var pen = new Pen(Color.FromArgb(alpha, Color.FromArgb(rgb)), (float)width))
            {
                pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round;
                float angle = (float)(Math.Atan2(arm.Uy, arm.Ux) / MathEx.Deg);
                g.DrawArc(pen, (float)((arm.Ux - 1) * Arm), (float)((arm.Uy - 1) * Arm) + dy,
                    (float)(Arm * 2), (float)(Arm * 2), angle, (float)(180 * arm.Sign));
            }
        }
        private void DrawMechanism(Canvas c, double t)
        {
            RotorsAt(displayArms, t);
            using (Graphics g = c.Vector())
            {
                double fade = MathEx.Ease((t - OpenAt + .015) / .145);
                float ring = (float)(Rim + 9 * fade);
                if (fade < 1)
                using (var rim = new Pen(Color.FromArgb((int)(255 * (1 - fade)), 249, 246, 255), 2.15f))
                    g.DrawEllipse(rim, -ring, -ring, ring * 2, ring * 2);
                foreach (var arm in displayArms) Stroke(g, arm, 13.2, 0x070416, 115, .95f);
                foreach (var arm in displayArms)
                {
                    Stroke(g, arm, 11.7, 0x777481, 255, 0);
                    Stroke(g, arm, 10.4, 0xbebac8, 255, -.35f);
                    Stroke(g, arm, 9.0, 0x93909f, 255, .11f);
                    Stroke(g, arm, 6.7, 0xa39faf, 255, .25f);
                }
            }
            c.Spot(0, 0, 10.8, 0x65626f, 1, false);
            c.Spot(0, -.25, 9.7, 0xdbd9e3, 1, false);
            c.Spot(0, 0, 6.8, 0xadaab6, 1, false);
            c.Spot(0, 0, 3.65, 0x4c485c, 1, false);
            c.Spot(0, 0, 2.7, 0x272339, 1, false);
            for (int i = 0; i < 6; i++)
            {
                double a = i * Math.PI / 3 + t * Omega;
                c.Spot(Math.Cos(a) * 6.75, Math.Sin(a) * 6.75, .94, 0x686475, 1, false);
            }
        }

        private void DrawFlashes(Canvas c, double at, int frame)
        {
            int k = (int)Math.Floor((at - Close) / Period);
            double age = at - Close - k * Period - FlashAt;
            if (k < 0 || k >= targets.Length || age < 0 || age > .38) return;
            bool vertical = (k & 1) != 0;
            double f = MathEx.Ease(age / (ReleaseAt - FlashAt));
            var dust = new Dice(778 + k, 0xafc3814e);
            for (int side = -1; side <= 1; side += 2)
            {
                double cx = vertical ? 0 : side * 35, cy = vertical ? side * 35 : 0;
                int colour = colours[light[frame, side == 1 ? 1 : 0]];
                double r = 6 + 21 * f;
                double opacity = MathEx.Ease(age / .065) * (1 - MathEx.Ease((age - .087) / .099));
                c.Spot(cx, cy, r * 1.61, colour, opacity * .67, true);
                c.Spot(cx, cy, r, 0xffffff, opacity * .91, false);
                c.Spot(cx, cy, r * .8, colour, opacity * .82, true);
                if (age < .069) continue;
                double t = age - .069;
                for (int j = 0; j < 165; j++)
                {
                    double a = dust.Unit() * MathEx.Tau;
                    double d = dust.Range(8, 16) + dust.Range(35, 213) * t;
                    double x = cx + d * Math.Cos(a), y = cy + d * Math.Sin(a);
                    c.Spot(x, y, dust.Range(.33, 1.18), colour, MathEx.Ease(t / .051) * (1 - t / .30), false);
                }
            }
        }

        public void Draw(Canvas c, double t)
        {
            Advance(t);
            Prepare(c);
            Buffer.BlockCopy(background, 0, c.Bytes, 0, background.Length);
            double precise = MathEx.Clamp(t, 0, 10) * StepsPerSecond;
            int end = (int)Math.Ceiling(precise - 1e-8);
            int start = Math.Max(0, end - 1);
            double f = MathEx.Saturate(precise - start);
            Pose[] current = history[end], previous = history[start];
            DisplayCount = current.Length;
            double glow = history[0].Length < 6 ? .32 * (1 - MathEx.Ease((t - .77) / .16)) : 0;
            int p = 0;
            for (int i = 0; i < current.Length; i++)
            {
                Pose b = current[i];
                while (p < previous.Length && previous[p].Id < b.Id) ++p;
                bool exists = p < previous.Length && previous[p].Id == b.Id;
                Pose a = exists ? previous[p] : b;
                double x = MathEx.Lerp(a.X, b.X, f), y = MathEx.Lerp(a.Y, b.Y, f);
                double r = MathEx.Lerp(exists ? a.R : 0, b.R, f);
                if (glow > 0) c.Spot(x, y, r * 2.7, colours[b.Colour], glow, true);
                DrawBall(c, x, y, r * .997, b.Colour);
            }
            DrawMechanism(c, t);
            DrawFlashes(c, t, end);
        }
    }
}
