using System;

namespace ClipStudio
{
    internal sealed partial class Blocks
    {
        private int boardSize, cleared;
        private byte[] empty, mosaic, surface;
        private static readonly double[] cornerX = { -1, 0, 1, 1, 1, 0, -1, -1, -1 };
        private static readonly double[] cornerY = { -1, -1, -1, 0, 1, 1, 1, 0, -1 };

        private void PrepareBoard(Canvas c)
        {
            if (mosaic != null && boardSize == c.Width) return;
            boardSize = c.Width;
            ArcadeArt.Backdrop(c, 0x08091a, 0x090719, 0x141331, seed);
            for (int j = 0; j < 4; j++)
            {
                double x1 = Half * cornerX[2 * j], y1 = Half * cornerY[2 * j];
                double x2 = Half * cornerX[2 * j + 2], y2 = Half * cornerY[2 * j + 2];
                double dx = (x1 + x2) / (2 * Half), dy = (y1 + y2) / (2 * Half);
                ArcadeArt.Beam(c, x1 + dx * 2.2, y1 + dy * 2.2, x2 + dx * 2.2, y2 + dy * 2.2, 4.5, 0x302d55, .81);
                for (int i = 0; i < side; i++)
                {
                    double f = (i + .5) / side;
                    double x = MathEx.Lerp(x1, x2, f), y = MathEx.Lerp(y1, y2, f);
                    int rgb = Ink.Hsv(hue + turn * Math.Atan2(y, x) / MathEx.Deg, .65, .95);
                    ArcadeArt.Beam(c, x + dx * 2.25 + dy * pitch * .47, y + dy * 2.25 + dx * pitch * .47,
                        x + dx * 2.25 - dy * pitch * .47, y + dy * 2.25 - dx * pitch * .47, 1.53, rgb, .81);
                }
                c.Spot(x1 * 1.012, y1 * 1.012, 2.15, 0xdcd8ff, .87, false);
                ArcadeArt.Glow(c, x1, y1, 15, 0x9086ff, .4);
            }
            empty = (byte[])c.Bytes.Clone();
            foreach (Tile tile in tiles)
                if (tile != null) DrawTile(c, tile);
            mosaic = (byte[])c.Bytes.Clone();
            surface = (byte[])mosaic.Clone();
            cleared = 0;
        }

        // A rounded bevel reflects the key light from the upper left. The faint
        // diagonal on the front and a coloured return at the bottom suggest depth.
        private unsafe void DrawTile(Canvas c, Tile tile)
        {
            double x = c.X0 + tile.X * c.Scale - .5, y = c.Y0 + tile.Y * c.Scale - .5;
            double size = tileHalf * c.Scale, corner = bevel * c.Scale, core = size - corner;
            int left = (int)(x - size - 1), right = (int)(x + size + 1);
            int top = (int)(y - size - 1), bottom = (int)(y + size + 1);
            int bright = Ink.Blend(tile.Colour, 0xffffff, .68);
            for (int j = top; j <= bottom; ++j)
            {
                int* p = c.Pixels + j * c.Width;
                double vy = j - y, v = vy / size;
                for (int i = left; i <= right; ++i)
                {
                    double vx = i - x, u = vx / size;
                    double ex = Math.Abs(vx) - core, ey = Math.Abs(vy) - core;
                    double edge = corner - (ex > 0 && ey > 0 ? Math.Sqrt(ex * ex + ey * ey) : Math.Max(ex, ey));
                    if (edge < -.5) continue;
                    double f = edge / size;
                    double key = MathEx.Saturate((.27 - f) * 9.5);
                    double sideLight = Math.Abs(v) > Math.Abs(u) ? -v : -.68 * u;
                    double value = .86 - .072 * u - .085 * v + .12 * (1 - f) + key * (.34 * sideLight - .14);
                    double stripe = MathEx.Saturate((-.22 - .28 * u - v) * 20);
                    double caustic = Math.Max(0, 1 - 4.9 * Math.Abs(v - .61 + .15 * u));
                    double sheen = .113 * stripe * (1 - key) + .21 * key * Math.Max(0, sideLight) +
                        .125 * caustic * (1 - Math.Abs(u)) + .27 * Math.Max(0, 1 - Math.Abs(edge - .48) * 1.28);
                    sheen += .38 * Math.Max(0, 1 - 3.8 * (Math.Abs(u + .64) + Math.Abs(v + .73)));
                    int col = Ink.Blend(Ink.Tint(tile.Colour, value), bright, sheen);
                    p[i] = edge < .5 ? Ink.Blend(p[i], col, edge + .5) : col;
                }
            }
        }

        private void RemoveTile(Canvas c, Tile tile)
        {
            int left = (int)Math.Floor(c.X0 + (tile.X - tileHalf) * c.Scale);
            int right = (int)Math.Ceiling(c.X0 + (tile.X + tileHalf) * c.Scale);
            int top = (int)Math.Floor(c.Y0 + (tile.Y - tileHalf) * c.Scale);
            int bottom = (int)Math.Ceiling(c.Y0 + (tile.Y + tileHalf) * c.Scale);
            int width = 4 * (right - left);
            for (int j = top; j < bottom; ++j)
            {
                int at = (j * c.Width + left) * 4;
                Buffer.BlockCopy(empty, at, surface, at, width);
            }
        }

        private void Shatter(Canvas c, Impact hit, int index, double t)
        {
            double age = t - hit.Time / timeScale;
            if (age < 0 || age > .44) return;
            int colour = hit.Colour;
            double decay = 1 - MathEx.Ease(age / .39);
            var noise = new Dice(seed ^ index, 0xe349d31c);
            double move = age * (1 - age * .44);
            double splitX = noise.Signed(.41), splitY = noise.Signed(.41);
            double size = tileHalf * (1 - MathEx.Ease(age / .368));
            for (int j = 0; j < 8; j++)
            {
                double x1 = cornerX[j], y1 = cornerY[j], x2 = cornerX[j + 1], y2 = cornerY[j + 1];
                double mx = (x1 + x2 + splitX) / 3, my = (y1 + y2 + splitY) / 3;
                double speed = noise.Range(76, 222), impulse = noise.Range(-44, 80);
                double x = hit.Tile.X + mx * tileHalf + move * (speed * mx + hit.Nx * impulse);
                double y = hit.Tile.Y + my * tileHalf + move * (speed * my + hit.Ny * impulse) + 115 * age * age;
                double angle = age * noise.Signed(18), roll = age * noise.Range(9, 37);
                double a = size * Math.Cos(angle), b = size * Math.Sin(angle), z = Math.Cos(roll);
                int crystal = Ink.Blend(Ink.Tint(colour, .8 + .23 * z),
                    0xf6fbff, noise.Range(.02, .22) + Math.Pow(Math.Sin(roll), 8) * .68);
                double px = x + a * (x1 - mx) - z * b * (y1 - my);
                double py = y + b * (x1 - mx) + z * a * (y1 - my);
                double qx = x + a * (x2 - mx) - z * b * (y2 - my);
                double qy = y + b * (x2 - mx) + z * a * (y2 - my);
                ArcadeArt.Triangle(c, px, py, qx, qy, x + a * (splitX - mx) - z * b * (splitY - my),
                    y + b * (splitX - mx) + z * a * (splitY - my), crystal, decay);
                ArcadeArt.Beam(c, px, py, qx, qy, .58, 0xfdf6ff, decay * .74);
                double f = MathEx.Ease(age / .036) * (1 - MathEx.Ease(age / .435));
                c.Spot(hit.X + (x - hit.X) * 1.47, hit.Y + (y - hit.Y) * 1.47,
                    noise.Range(.4, 1.45), Ink.Blend(colour, 0xffffff, .35), f, false);
            }
            double flare = 1 - MathEx.Ease(age / .17);
            ArcadeArt.Glow(c, hit.X, hit.Y, pitch * 1.48, colour, flare);
            c.Spot(hit.X, hit.Y, pitch * .61, 0xffffff, .87 * flare * flare, true);
            ArcadeArt.Ring(c, hit.X, hit.Y, radius + age * 128, .82, colour, .77 * flare);
        }

        private void DrawOrb(Canvas c, Ball ball, double tick, double r)
        {
            double age = (tick - ball.Start) * Dt;
            double f = ball.Start == 0 ? 1 : MathEx.Ease(age / .072);
            if (f < .003) return;
            Knot head = ball.At(tick);
            double span = Math.Min(tick - ball.Start, 28);
            Knot start = ball.At(tick - span), previous = start, before = start;
            double from = 0;
            for (int i = 1; i <= 14; ++i)
            {
                Knot node = ball.At(tick - span * (14 - i) / 14);
                if (i > 1 && (MathEx.Sq(node.X + before.X - 2 * previous.X) +
                              MathEx.Sq(node.Y + before.Y - 2 * previous.Y) > .027))
                {
                    double to = (i - 1) / 14.0;
                    ArcadeArt.Trail(c, start.X, start.Y, previous.X, previous.Y, from, to, r, start.Colour, f);
                    c.Spot(previous.X, previous.Y, r * (.07 + .65 * to), previous.Colour, f * to * .85, false);
                    start = previous; from = to;
                }
                before = previous; previous = node;
            }
            ArcadeArt.Trail(c, start.X, start.Y, head.X, head.Y, from, 1, r, head.Colour, f);
            double size = r * f;
            ArcadeArt.Glow(c, head.X, head.Y, size * 4.25, head.Colour, .8 * f);
            c.Spot(head.X, head.Y, size, head.Colour, 1, false);
            c.Spot(head.X, head.Y, size * .82, Ink.Blend(head.Colour, 0xffffff, .7), 1, false);
            c.Spot(head.X - size * .12, head.Y - size * .17, size * .6, 0xffffff, 1, true);
        }

        private void Finale(Canvas c, double age)
        {
            if (age <= 0) return;
            Impact last = bursts[total - 1];
            double a = Math.Atan2(-last.Y, -last.X);
            double energy = MathEx.Ease(age / .068) * MathEx.Ease((.61 - age) / .31);
            var stars = new Dice(seed, 0x810ab4de);
            for (int i = 0; i < 145; ++i)
            {
                double angle = a + stars.Signed(1.34);
                double d = stars.Range(112, 496) * age * (1 - .41 * age);
                double x = last.X + Math.Cos(angle) * d;
                double y = last.Y + Math.Sin(angle) * d + 59 * age * age;
                int col = Ink.Hsv(hue + 2.4 * i, .55, 1);
                double r = stars.Range(.3, 1.34);
                c.Spot(x, y, r, col, energy, false);
                if (i % 5 == 0) ArcadeArt.Glow(c, x, y, r * 5, col, .63 * energy);
            }
        }

        public void Draw(Canvas c, double time)
        {
            PrepareBoard(c);
            double at = MathEx.Clamp(time, 0, 10) * timeScale, tick = at / Dt;
            if (cleared > 0 && bursts[cleared - 1].Time > at)
            {
                Buffer.BlockCopy(mosaic, 0, surface, 0, mosaic.Length);
                cleared = 0;
            }
            while (cleared < total && bursts[cleared].Time <= at)
                RemoveTile(c, bursts[cleared++].Tile);
            Buffer.BlockCopy(surface, 0, c.Bytes, 0, surface.Length);
            Broken = cleared;
            for (int i = cleared - 1; i >= 0 && bursts[i].Time >= at - .44 * timeScale; --i)
                Shatter(c, bursts[i], i, time);
            Finale(c, time - LastBreak);
            for (int i = rails.Count - 1; i >= 0; --i)
            {
                Impact h = rails[i];
                if (at < h.Time) continue;
                double age = (at - h.Time) / timeScale;
                if (age > .225) break;
                double wave = MathEx.Sq(1 - age / .225);
                double dx = (8 + 43 * age) * h.Ny, dy = (8 + 43 * age) * h.Nx;
                ArcadeArt.Glow(c, h.X, h.Y, 24, h.Colour, .98 * wave);
                ArcadeArt.Beam(c, h.X - dx, h.Y - dy, h.X + dx, h.Y + dy, 2.33, h.Colour, wave);
                c.Spot(h.X, h.Y, 6, 0xffffff, wave, true);
            }
            Flying = 0;
            while (Flying < balls.Count && balls[Flying].Start <= tick) Flying++;
            double r = radius * (1.14 - .33 * MathEx.Ease((Flying - 4) / 80.0));
            for (int i = 0; i < Flying; i++) DrawOrb(c, balls[i], tick, r);
        }
    }
}
