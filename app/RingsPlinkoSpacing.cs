using System;
using System.Collections.Generic;

namespace ClipStudio
{
    internal sealed partial class Plinko
    {
        private const int Samples = 120;
        private struct Nudge { public float X, Y; }
        private struct Point
        {
            public double X, Y, Dx, Dy, Weight;
        }
        private struct Pair { public int A, B; }
        private struct Stop { public int Index; public double X, Y; }

        private static void Position(Drop d, double t, out double x, out double y)
        {
            Ballistic(d, t, out x, out y);
            double frame = t * Samples - d.First;
            int k = (int)frame;
            if (frame < 0 || k + 1 >= d.Shifts.Length) return;
            Nudge a = d.Shifts[k], b = d.Shifts[k + 1];
            x += MathEx.Lerp(a.X, b.X, frame - k);
            y += MathEx.Lerp(a.Y, b.Y, frame - k);
        }

        // Work in space and time before playback. The unperturbed arcs remain
        // analytic; only a small, smoothly varying contact correction is stored.
        private void SeparateDrops()
        {
            int length = 0;
            int[] first = new int[drops.Length];
            for (int i = 0; i < drops.Length; i++)
            {
                Drop d = drops[i];
                d.First = (int)Math.Floor(d.Path[0].Time * Samples) - 2;
                d.Shifts = new Nudge[(int)Math.Ceiling(d.Land * Samples) + 3 - d.First];
                first[i] = length;
                length += d.Shifts.Length;
            }
            var p = new Point[length];
            var pairs = new List<Pair>();
            var stops = new List<Stop>();
            int[] grid = new int[24 * 24], next = new int[length];
            for (int frame = -16; frame <= Samples * 10; frame++)
            {
                Array.Clear(grid, 0, grid.Length);
                double t = (double)frame / Samples;
                for (int i = 0; i < drops.Length; i++)
                {
                    Drop d = drops[i];
                    int k = frame - d.First;
                    if (k < 1 || k + 1 >= d.Shifts.Length) continue;
                    int at = first[i] + k;
                    double x, y;
                    Ballistic(d, t, out x, out y);
                    double w = MathEx.Ease((t - d.Path[0].Time) / .068) * MathEx.Ease((d.Land - t) / .072);
                    p[at] = new Point { X = x, Y = y, Weight = w };
                    if (w == 0) continue;
                    int cell = (int)(12 + x / 19) + 24 * (int)(12 + y / 19);
                    for (int step = -24; step <= 24; step += 24)
                    for (int c = cell + step - 1; c <= cell + step + 1; ++c)
                    for (int j = grid[c]; j != 0; j = next[j])
                    {
                        if (MathEx.Sq(x - p[j].X) + MathEx.Sq(y - p[j].Y) < 17 * 17)
                            pairs.Add(new Pair { A = at, B = j });
                    }
                    next[at] = grid[cell]; grid[cell] = at;
                    int row = (int)Math.Floor((y - Top) / stepY);
                    for (int r = Math.Max(0, row); r <= Math.Min(rows - 1, row + 1); r++)
                    {
                        int start = StartColumn(r);
                        int col = start + 2 * (int)Math.Round((x - PegX(start)) / Pitch);
                        if (col < 0 || col > 20) continue;
                        double cx = PegX(col), cy = PegY(r);
                        if (MathEx.Sq(x - cx) + MathEx.Sq(y - cy) < 15 * 15)
                            stops.Add(new Stop { Index = at, X = cx, Y = cy });
                    }
                }
            }

            // At a head-on crossing, move along the perpendicular to the relative
            // velocity. That keeps the two paths on consistent sides of each other.
            double diameter = 2 * Radius + .08;
            foreach (Pair ab in pairs)
            {
                int i = ab.A, j = ab.B;
                double x = p[i].X - p[j].X, y = p[i].Y - p[j].Y;
                if (x * x + y * y > diameter * diameter) continue;
                double vx = (p[i + 1].X - p[i - 1].X) - (p[j + 1].X - p[j - 1].X);
                double vy = (p[i + 1].Y - p[i - 1].Y) - (p[j + 1].Y - p[j - 1].Y);
                double lengthV = Math.Sqrt(vx * vx + vy * vy);
                if (lengthV < .16) continue;
                double nx = -vy / lengthV, ny = vx / lengthV;
                double normal = nx * x + ny * y;
                double along = ny * x - nx * y;
                double gap = Math.Sqrt(Math.Max(0, diameter * diameter - along * along)) - Math.Abs(normal);
                double amount = (normal < 0 ? -1 : 1) * gap / Math.Max(.3, p[i].Weight + p[j].Weight);
                p[i].Dx += amount * nx * p[i].Weight; p[i].Dy += amount * ny * p[i].Weight;
                p[j].Dx -= amount * nx * p[j].Weight; p[j].Dy -= amount * ny * p[j].Weight;
            }

            double separation = Radius + PinRadius;
            for (int pass = 0; pass < 9; pass++)
            {
                // A short symmetric filter spreads the contact across the approach
                // and departure. This also prevents jumps during slow playback.
                for (int i = 0; i < drops.Length; ++i)
                {
                    int end = first[i] + drops[i].Shifts.Length - 2;
                    double prevX = 0, prevY = 0, prev2X = 0, prev2Y = 0;
                    for (int k = first[i] + 2; k < end; k++)
                    {
                        double u = p[k].Dx, v = p[k].Dy;
                        p[k].Dx = .36 * u + .23 * (prevX + p[k + 1].Dx) + .08 * (prev2X + p[k + 2].Dx);
                        p[k].Dy = .36 * v + .23 * (prevY + p[k + 1].Dy) + .08 * (prev2Y + p[k + 2].Dy);
                        prev2X = prevX; prev2Y = prevY; prevX = u; prevY = v;
                    }
                }
                foreach (Pair pair in pairs)
                {
                    int i = pair.A, j = pair.B;
                    double x = p[i].X + p[i].Dx - p[j].X - p[j].Dx;
                    double y = p[i].Y + p[i].Dy - p[j].Y - p[j].Dy;
                    double sq = x * x + y * y;
                    if (sq >= diameter * diameter || sq < 1e-10) continue;
                    double impulse = (diameter / Math.Sqrt(sq) - 1) / Math.Max(.6, p[i].Weight + p[j].Weight);
                    p[i].Dx += x * impulse * p[i].Weight; p[i].Dy += y * impulse * p[i].Weight;
                    p[j].Dx -= x * impulse * p[j].Weight; p[j].Dy -= y * impulse * p[j].Weight;
                }
                foreach (Stop s in stops)
                {
                    int i = s.Index;
                    double x = p[i].X + p[i].Dx - s.X, y = p[i].Y + p[i].Dy - s.Y;
                    double sq = x * x + y * y;
                    if (sq >= separation * separation || sq < 1e-10) continue;
                    double impulse = separation / Math.Sqrt(sq) - 1;
                    p[i].Dx += impulse * x; p[i].Dy += impulse * y;
                }
            }
            for (int i = 0; i < drops.Length; i++)
            {
                Drop d = drops[i];
                for (int j = 1; j + 1 < d.Shifts.Length; j++)
                {
                    int k = first[i] + j;
                    Point q = p[k];
                    double ax = p[k - 1].Dx + p[k + 1].Dx - 2 * q.Dx;
                    double ay = p[k - 1].Dy + p[k + 1].Dy - 2 * q.Dy;
                    if (ax * ax + ay * ay > .25)
                    {
                        q.Dx += .22 * ax;
                        q.Dy += .22 * ay;
                    }
                    double fade = MathEx.Ease(q.Weight * 2);
                    if (q.Y + q.Dy >= Mouth - Radius)
                    {
                        double lane = BinX(d.Bin);
                        q.Dx = MathEx.Clamp(q.X + q.Dx, lane - 10.1, lane + 10.1) - q.X;
                    }
                    d.Shifts[j] = new Nudge { X = (float)(q.Dx * fade), Y = (float)(q.Dy * fade) };
                }
            }
        }
    }
}
