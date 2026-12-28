using System;
using System.Collections.Generic;

namespace ClipStudio
{
    // A break is triggered by contact with a rounded tile. We record the real
    // impact times, then fit this particular run to the user's clip duration.
    internal sealed partial class Blocks : IScene
    {
        private const double Half = 190.5, Speed = 324, Dt = 1.0 / 240;
        private const double LastBreak = 9.44;
        private readonly int seed, side, initial, total, bonus;
        private readonly double pitch, radius, tileHalf, bevel, timeScale;
        private readonly Tile[] tiles;
        private readonly List<Tile> alive = new List<Tile>();
        private readonly List<Ball> balls = new List<Ball>();
        private readonly List<Impact> bursts = new List<Impact>();
        private readonly List<Impact> rails = new List<Impact>();
        private readonly Dice random;
        private readonly double hue, turn;
        public int Total { get { return total; } }
        public int Broken { get; private set; }
        public int Flying { get; private set; }

        private sealed class Tile
        {
            public double X, Y, Hit = double.PositiveInfinity;
            public int Colour, Index;
        }
        private struct Knot
        {
            public float X, Y;
            public int Colour;
            public Knot(double x, double y, int colour) { X = (float)x; Y = (float)y; Colour = colour; }
        }
        private sealed class Ball
        {
            public double X, Y, Dx, Dy;
            public int Colour, Start;
            public readonly List<Knot> Positions = new List<Knot>(720);
            public void Direct(double angle)
            {
                Dx = Speed * Math.Cos(angle);
                Dy = Speed * Math.Sin(angle);
            }
            public Knot At(double tick)
            {
                double position = MathEx.Clamp(tick - Start, 0, Positions.Count - 1);
                int i = (int)position;
                Knot a = Positions[i];
                if (i + 1 == Positions.Count) return a;
                Knot b = Positions[i + 1];
                double f = position - i;
                return new Knot(MathEx.Lerp(a.X, b.X, f), MathEx.Lerp(a.Y, b.Y, f),
                    a.Colour == b.Colour ? a.Colour : Ink.Blend(a.Colour, b.Colour, f));
            }
        }
        private struct Impact
        {
            public double Time, X, Y, Nx, Ny;
            public int Colour;
            public Tile Tile;
        }

        public Blocks(int variant, int width, int count)
        {
            if (width < 12 || width > 30 || count < 1 || count > 9)
                throw new ArgumentOutOfRangeException("width / count");
            seed = variant; side = width; initial = count;
            pitch = Half * 2 / side; tileHalf = pitch * .457; bevel = pitch * .069;
            radius = MathEx.Clamp(pitch * .247, 3.66, 5.25);
            tiles = new Tile[side * side];
            random = new Dice(seed, 0x7d3612eb);
            var style = new Dice(seed, 0x97229a2b);
            hue = seed == 739 ? 171 : style.Range(0, 360);
            turn = seed == 739 || style.Unit() < .5 ? 1 : -1;
            BuildMosaic(style);
            total = alive.Count;
            bonus = (int)MathEx.Clamp(total * .227, 41, 126);
            double angle = seed == 739 ? -.96 : random.Range(0, MathEx.Tau);
            for (int i = 0; i < initial; i++)
            {
                double a = angle + MathEx.Tau * i / initial;
                double r = initial == 1 ? 0 : 13 + initial * 1.75;
                Ball b = Spawn(r * Math.Cos(a), r * Math.Sin(a), a + random.Signed(.14),
                    Ink.Hsv(hue + 145 + i * 360.0 / initial, .85, 1), 0);
                b.Positions.Add(new Knot(b.X, b.Y, b.Colour));
            }
            int tick = 0;
            while (alive.Count > 0 && tick < 240 * 60) Step(++tick);
            if (alive.Count > 0) throw new InvalidOperationException("Не удалось завершить мозаику.");
            timeScale = tick * Dt / LastBreak;
            int end = (int)Math.Ceiling(10 * timeScale / Dt) + 1;
            while (tick < end) Step(++tick);
        }

        private void BuildMosaic(Dice style)
        {
            int pattern = seed == 739 ? 0 : style.Index(5);
            double twist = seed == 739 ? .95 : style.Range(.47, 1.42);
            double phase = style.Range(0, MathEx.Tau);
            for (int row = 0; row < side; ++row)
            for (int col = 0; col < side; ++col)
            {
                double x = -Half + (col + .5) * pitch, y = -Half + (row + .5) * pitch;
                double r = Math.Sqrt(x * x + y * y), a = Math.Atan2(y, x);
                double lobe = Math.Cos(4 * a + phase);
                double hole = pattern == 0 ? 66.5 : pattern == 1 ? 69 + 7 * lobe :
                    pattern == 2 ? 68 + 7 * Math.Cos(6 * a) : 69;
                if (r < hole) continue;
                double bias;
                switch (pattern)
                {
                    case 1: bias = .79 * x + .56 * y + 54 * Math.Sin(.024 * y + phase); break;
                    case 2: bias = r * 2.26 + lobe * 27; break;
                    case 3: bias = 2 * a / MathEx.Deg - twist * r * .93; break;
                    case 4: bias = 1.24 * x + 47 * Math.Cos(.023 * y + .009 * x + phase); break;
                    default: bias = a / MathEx.Deg + twist * (r - 110); break;
                }
                double tone = hue + turn * bias;
                int colour = Ink.Hsv(tone, .89, .985);
                var tile = new Tile { X = x, Y = y, Colour = colour, Index = alive.Count };
                tiles[row * side + col] = tile;
                alive.Add(tile);
            }
        }

        private Ball Spawn(double x, double y, double direction, int colour, int tick)
        {
            var b = new Ball { X = x, Y = y, Colour = colour, Start = tick };
            b.Direct(direction);
            balls.Add(b);
            return b;
        }

        private void Wall(Ball b, double nx, double ny, int tick)
        {
            double dot = b.Dx * nx + b.Dy * ny;
            if (dot >= 0) return;
            b.Dx -= 2 * dot * nx; b.Dy -= 2 * dot * ny;
            rails.Add(new Impact { X = b.X - radius * nx, Y = b.Y - radius * ny,
                Time = tick * Dt, Nx = nx, Ny = ny, Colour = b.Colour });
            // The final few targets are picked up by rebounds off the illuminated
            // rail. Their bricks still have to be reached and hit by a moving orb.
            if (alive.Count == 0 || alive.Count > total * .135) return;
            bool focus = alive.Count <= 5 && tick * Dt - bursts[bursts.Count - 1].Time > .115;
            if (!focus && random.Unit() > .34) return;
            Tile target = alive[random.Index(alive.Count)];
            if (alive.Count < 6)
            {
                foreach (var t in alive)
                    if (MathEx.Sq(t.X - b.X) + MathEx.Sq(t.Y - b.Y) <
                        MathEx.Sq(target.X - b.X) + MathEx.Sq(target.Y - b.Y)) target = t;
            }
            double dx = target.X - b.X, dy = target.Y - b.Y;
            if ((focus && dx * dx + dy * dy < 170 * 170) || dx * nx + dy * ny > .16 * Math.Sqrt(dx * dx + dy * dy))
                b.Direct(Math.Atan2(dy, dx));
        }

        private void HitTile(Ball b, int tick)
        {
            int col = (int)((b.X + Half) / pitch), row = (int)((b.Y + Half) / pitch);
            Tile tile = null;
            double nx = 0, ny = 0, reach = radius + bevel;
            double best = reach * reach, core = tileHalf - bevel;
            for (int iy = Math.Max(0, row - 1); iy <= Math.Min(side - 1, row + 1); iy++)
            for (int ix = Math.Max(0, col - 1); ix <= Math.Min(side - 1, col + 1); ix++)
            {
                Tile other = tiles[iy * side + ix];
                if (other == null || other.Index < 0) continue;
                double dx = b.X - other.X, dy = b.Y - other.Y;
                dx -= MathEx.Clamp(dx, -core, core); dy -= MathEx.Clamp(dy, -core, core);
                double d = dx * dx + dy * dy;
                if (d >= best || d < 1e-10 || dx * b.Dx + dy * b.Dy >= 0) continue;
                best = d; tile = other; nx = dx; ny = dy;
            }
            if (tile == null) return;
            double distance = Math.Sqrt(best);
            nx /= distance; ny /= distance;
            b.X += nx * (reach - distance);
            b.Y += ny * (reach - distance);
            double dot = nx * b.Dx + ny * b.Dy;
            double angle = Math.Atan2(b.Dy - 2 * dot * ny, b.Dx - 2 * dot * nx);
            angle += random.Signed(.115);
            b.Direct(angle);
            tile.Hit = tick * Dt;
            Tile last = alive[alive.Count - 1];
            alive[tile.Index] = last; last.Index = tile.Index;
            alive.RemoveAt(alive.Count - 1); tile.Index = -1;
            b.Colour = tile.Colour;
            bursts.Add(new Impact { X = b.X - nx * radius, Y = b.Y - ny * radius,
                Nx = nx, Ny = ny, Time = tile.Hit, Colour = tile.Colour, Tile = tile });
            int target = initial + 1 + (int)((bonus - 1) * Math.Pow((double)(total - alive.Count - 1) / (total - 1), .88));
            if (balls.Count >= target) return;
            double normal = Math.Atan2(ny, nx);
            double delta = MathEx.Wrap(angle - normal);
            double off = delta > 0 ? -1 : 1;
            double fork = MathEx.Clamp(delta + off * random.Range(.68, 1.46), -1.32, 1.32);
            Spawn(b.X, b.Y, normal + fork, tile.Colour, tick);
        }

        private void Step(int tick)
        {
            int n = balls.Count;
            double bound = Half - radius;
            for (int i = 0; i < n; ++i)
            {
                Ball b = balls[i];
                b.X += b.Dx * Dt; b.Y += b.Dy * Dt;
                if (b.X > bound) { b.X = 2 * bound - b.X; Wall(b, -1, 0, tick); }
                else if (b.X < -bound) { b.X = -2 * bound - b.X; Wall(b, 1, 0, tick); }
                if (b.Y > bound) { b.Y = 2 * bound - b.Y; Wall(b, 0, -1, tick); }
                else if (b.Y < -bound) { b.Y = -2 * bound - b.Y; Wall(b, 0, 1, tick); }
                if (alive.Count > 0) HitTile(b, tick);
            }
            foreach (Ball b in balls) b.Positions.Add(new Knot(b.X, b.Y, b.Colour));
        }
    }
}
