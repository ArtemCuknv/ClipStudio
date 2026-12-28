using System;

namespace ClipStudio
{
    internal sealed partial class Plinko
    {
        private byte[] board;
        private int boardSize;
        private void PrepareBoard(Canvas c)
        {
            if (board != null && boardSize == c.Width) return;
            boardSize = c.Width;
            ArcadeArt.Backdrop(c, 0x0c0922, 0x060918, 0x1d1b40, seed);
            for (int i = 0; i < Bins; ++i)
            {
                double x = BinX(i);
                int rgb = colours[i];
                ArcadeArt.Glow(c, x, -178, 51, rgb, .15);
                ArcadeArt.Glow(c, x, 178, 57, rgb, .18);
                ArcadeArt.Beam(c, x - 9, -193, x + 9, -193, 2.32, rgb, .87);
                ArcadeArt.Beam(c, x - 7, -193.6, x + 7, -193.6, .54, 0xffffff, .44);
                c.Spot(x, -177, 10.1, 0x050419, .88, false);
                ArcadeArt.Ring(c, x, -178, 8.6, 1.8, 0x5e5774, .94);
                ArcadeArt.Ring(c, x, -178, 7.5, 1.25, rgb, 1);
                c.Spot(x, -178, 6.7, 0x070b1a, 1, false);
                ArcadeArt.Glow(c, x, -178, 10, rgb, .49);
                c.Spot(x - 3.3, -184.5, 1.05, 0xffffff, .85, false);
            }
            for (int side = -1; side <= 1; side += 2)
            {
                double x = 191 * side;
                int hue = colours[side < 0 ? 0 : Bins - 1];
                ArcadeArt.Beam(c, x, -182, x, 184, 3.75, 0x322c53, 1);
                ArcadeArt.Beam(c, x, -180, x, 181, 1.18, hue, .62);
                for (int i = 0; i < rows; ++i)
                    ArcadeArt.Beam(c, x, PegY(i) - 2, x, PegY(i) + 2, 1.45, 0xffffff, .68);
            }
            for (int r = 0; r < rows; ++r)
            for (int i = StartColumn(r); i <= 20; i += 2)
            {
                double x = PegX(i), y = PegY(r);
                int hue = Ink.Hsv(colourStart + i * .5 * colourStep, .65, .95);
                ArcadeArt.Glow(c, x, y, 13, hue, .13);
                c.Spot(x, y + 1.6, 4.68, 0x02041a, .86, false);
                c.Spot(x, y, 4.04, 0x090d20, 1, false);
                c.Spot(x, y, PinRadius, 0x696b92, 1, false);
                c.Spot(x, y - .48, 2.98, 0xc3caea, 1, false);
                c.Spot(x, y, 2.57, Ink.Blend(0x474563, hue, .31), 1, false);
                c.Spot(x - .76, y - 1.03, 1.48, 0xe9f9ff, .86, true);
                ArcadeArt.Ring(c, x, y, 4.52, .45, hue, .48);
            }
            for (int j = 0; j < Bins; ++j) Tube(c, j);
            board = (byte[])c.Bytes.Clone();
        }

        private unsafe void Tube(Canvas c, int i)
        {
            double x = BinX(i);
            int colour = colours[i];
            double wall = Pitch * .5 - 1.37;
            int left = (int)Math.Ceiling(c.X0 + (x - wall) * c.Scale - .5);
            int right = (int)(c.X0 + (x + wall) * c.Scale - .5);
            int top = (int)(c.Y0 + Mouth * c.Scale), last = (int)(c.Y0 + (Floor + 1.7) * c.Scale);
            for (int j = top; j <= last; j++)
            {
                double v = (double)(j - top) / (last - top);
                int* p = c.Pixels + j * c.Width;
                for (int k = left; k <= right; k++)
                {
                    double u = ((k + .5 - c.X0) / c.Scale - x) / wall;
                    double f = .047 + .14 * v * v + .185 * u * u * u * u;
                    p[k] = Ink.Blend(0x08091b, colour, f);
                }
            }
            int lit = Ink.Blend(colour, 0xffffff, .4);
            for (int side = -1; side <= 1; side += 2)
            {
                double edge = x + side * wall;
                ArcadeArt.Beam(c, edge, Mouth, edge, Floor + 1, 1.25, colour, .63);
                ArcadeArt.Beam(c, edge - side * .97, Mouth + .5, edge - side * .97, Floor, .48, lit, .52);
                ArcadeArt.Beam(c, edge, Mouth, edge, Mouth + 5.2, 1.65, lit, .94);
                for (int tick = 1; tick <= 9; tick += 2)
                {
                    double y = Floor - tick * Spacing;
                    ArcadeArt.Beam(c, edge, y, edge - side * 2.6, y, .58, lit, .42);
                }
            }
            ArcadeArt.Beam(c, x - wall, Floor + 1, x + wall, Floor + 1, 2.54, colour, .84);
            ArcadeArt.Beam(c, x - wall + .4, Floor, x + wall - .4, Floor, 1.24, lit, 1);
            ArcadeArt.Beam(c, x - 8.5, 192, x + 8.5, 192, 2.1, colour, .86);
            ArcadeArt.Glow(c, x, Floor + 2, 23, colour, .42);
        }

        private void PinLights(Canvas c, double time)
        {
            int from = 0, to = contacts.Count;
            while (from < to)
            {
                int mid = (from + to) / 2;
                if (contacts[mid].Time < time - .215) from = mid + 1; else to = mid;
            }
            for (int i = from; i < contacts.Count; ++i)
            {
                Hit h = contacts[i];
                double age = time - h.Time;
                if (age < 0) break;
                double f = 1 - age / .215;
                double fade = f * f;
                ArcadeArt.Glow(c, h.X, h.Y, 13.6, h.Hue, .78 * fade);
                ArcadeArt.Ring(c, h.X, h.Y, 3.18, 1.65, h.Hue, Math.Min(1, fade * 2));
                c.Spot(h.X, h.Y, 1.92, 0xffffff, fade, false);
                ArcadeArt.Ring(c, h.X, h.Y, 4.2 + age * 47, .81, h.Hue, .94 * fade);
                if (age > .135) continue;
                for (int p = 0; p < 3; p++)
                {
                    double a = i * 2.39996323 + p * 2.095;
                    double d = 3.5 + age * (36 + 13 * p);
                    c.Spot(h.X + d * Math.Cos(a), h.Y + d * Math.Sin(a) + age * age * 161,
                        .73, h.Hue, 1 - age / .135, false);
                }
            }
        }

        public void Draw(Canvas c, double time)
        {
            PrepareBoard(c);
            Buffer.BlockCopy(board, 0, c.Bytes, 0, board.Length);
            PinLights(c, time);
            Landed = 0;
            for (int j = 0; j < Bins; j++) tops[j] = Floor;
            foreach (Drop d in drops)
            {
                double age = time - d.Path[0].Time;
                if (age <= 0) continue;
                int rgb = beads[d.Shade].Colour;
                if (age < .215)
                {
                    double power = (1 - age / .215) * MathEx.Ease(age / .047);
                    ArcadeArt.Glow(c, d.Path[0].X, -178, 17.4, rgb, power);
                    ArcadeArt.Ring(c, d.Path[0].X, -178, 8, 1.48, 0xf7fbff, power);
                    ArcadeArt.Beam(c, d.Path[0].X - 8, -193, d.Path[0].X + 8, -193, 1.15, 0xffffff, power);
                }
                double rest = time - d.Land;
                double x, y;
                Position(d, time, out x, out y);
                if (rest >= 0)
                {
                    Landed++;
                    tops[d.Bin] = Math.Min(tops[d.Bin], d.Y - Radius);
                    if (rest < .19) ArcadeArt.Glow(c, x, y, 14, rgb, .85 * (1 - rest / .19));
                }
                else
                {
                    for (int j = 4; j >= 1; --j)
                    {
                        double u, v;
                        Position(d, time - .012 * j, out u, out v);
                        c.Spot(u, v, Radius * (1 - .113 * j), rgb, (.39 - .078 * j) * MathEx.Ease(age / .05), true);
                    }
                    ArcadeArt.Glow(c, x, y, 10.5, rgb, .34);
                }
                double size = Radius * MathEx.Ease(age / .064);
                c.Spot(x, y + .55, size + .22, 0x05031a, .51, false);
                beads[d.Shade].Draw(c, x, y, size);
                if (rest >= 0 && rest < .103)
                    c.Spot(x, y, size, 0xffffff, .49 * MathEx.Sq(1 - rest / .103), true);
            }
            for (int i = 0; i < Bins; ++i)
            {
                double x = BinX(i), peak = tops[i], age = time - completed[i];
                ArcadeArt.Beam(c, x - 13.45, Mouth + 2.4, x - 13.45, Floor - 1.8, 1.42, 0xf2fbff, .17);
                ArcadeArt.Beam(c, x + 14.15, Mouth + .9, x + 14.15, Floor - 2, .8, 0xffffff, .24);
                if (age < 0 || peak == Floor) continue;
                double wave = MathEx.Ease(age / .105);
                ArcadeArt.Beam(c, x - 8.5, 192, x + 8.5, 192, 1.28, 0xfdfaff, wave);
                if (age < .41)
                {
                    double y = MathEx.Lerp(Floor, peak, MathEx.Ease(age / .41));
                    ArcadeArt.Glow(c, x, y, 23, colours[i], .62 * Math.Sin(Math.PI * age / .41));
                }
            }
            // A last wave runs back up the pins after the final row lands.
            if (time > 9.2)
            for (int r = 0; r < rows; ++r)
            for (int i = StartColumn(r); i <= 20; i += 2)
            {
                double x = PegX(i), y = PegY(r);
                double age = time - 9.28 - (Bottom - y) * .0032 - Math.Abs(x) * .00068;
                if (age < 0 || age > .53) continue;
                int tint = Ink.Hsv(colourStart + colourStep * .5 * i, .86, 1);
                double f = MathEx.Ease(age / .071) * MathEx.Ease((.53 - age) / .42);
                ArcadeArt.Glow(c, x, y, 16, tint, f);
                c.Spot(x, y, PinRadius, tint, f, false);
                c.Spot(x - .52, y - .84, 2.2, 0xffffff, .8 * f, true);
            }
        }
    }
}
