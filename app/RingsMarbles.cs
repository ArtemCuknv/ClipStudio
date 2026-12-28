using System;
using System.Threading;

namespace ClipStudio
{
    // Positions, velocities, and rotor geometry are in world units. The renderer never
    // steers the simulation, so previews and high-resolution exports agree.
    internal sealed partial class Marbles : IScene
    {
        private const double Rim = 189.5, Arm = 51.8, Blade = 5.85;
        // Fixed physical time, independent of the output frame rate.
        internal const int StepsPerSecond = 180, FinalMinimum = 1200;
        private const double Dt = 1.0 / StepsPerSecond;
        private const double Period = 1.205, Close = .20, Omega = Math.PI / (2 * Period);
        private const double TrapAt = .205, FlashAt = .605, ReleaseAt = .710;
        private const double GrowTime = .113, Boundary = 199.1;
        private const double OpenAt = Close + 7 * Period + ReleaseAt + .055;
        private const int GridSize = 64;
        private const double Cell = 17;
        private readonly int[] grid = new int[GridSize * GridSize];
        private readonly int[] next = new int[1600];
        private readonly Ball[] balls = new Ball[1600];
        private readonly int[] flashHues = new int[2];
        private readonly object simulationLock = new object();
        private readonly Rotor[] rotors = new Rotor[4];
        private readonly Dice dice;
        private int n, tick, cycle = -1, emitted, batchPairs;
        private int serial;
        private bool trapped, released, free;
        private double phase, time, radius = 7.93, expansion, density;
        // Lower bounds on the population after each squeeze, including a one-ball start.
        private readonly int[] targets = { 18, 58, 138, 269, 460, 704, 950, FinalMinimum };
        // The negative and positive sides of the active axis have complementary colours.
        private readonly int[,] batches = {
            { 6, 0 }, { 10, 4 }, { 13, 8 }, { 11, 2 },
            { 5, 15 }, { 9, 3 }, { 12, 7 }, { 1, 10 }
        };
        private readonly double shift;
        private readonly bool flip;
        public int Count { get { return n; } }
        public bool IsOpen { get { return free; } }

        private struct Ball
        {
            public double X, Y, Vx, Vy, R, Birth;
            public double SmoothX, SmoothY;
            public int Colour, Id;
            public bool Held;
            public double Axial, Transverse;
        }
        private struct Rotor
        {
            public double Ux, Uy, Sign, Speed;
        }

        public Marbles(int seed, int initial)
        {
            if (initial < 1 || initial > 180) throw new ArgumentOutOfRangeException("initial");
            dice = new Dice(seed, 0xed3a624c);
            var style = new Dice(seed, 0x4abf9963);
            shift = seed == 739 ? 0 : style.Signed(180);
            flip = seed != 739 && style.Unit() < .5;
            for (int i = 0; i < targets.Length; ++i)
            {
                double weight = MathEx.Saturate((6 - i) / 3.0);
                double variation = seed == 739 ? 0 : style.Unit() * Math.Min(targets[i] * .18, 38);
                targets[i] += (int)Math.Round((initial - 1) * weight + variation);
            }
            UpdateRotors();
            SeedBalls(initial);
            SavePose();
        }

        private void UpdateRotors()
        {
            RotorsAt(rotors, time);
        }
        private static void RotorsAt(Rotor[] rotors, double at)
        {
            double a = Omega * (at - Close);
            double x = Math.Cos(a), y = Math.Sin(a);
            // Four semicircles pivot about their shared endpoint in counter-rotating pairs.
            rotors[0] = new Rotor { Ux = x, Uy = y, Sign = -1, Speed = Omega };
            rotors[1] = new Rotor { Ux = -x, Uy = -y, Sign = -1, Speed = Omega };
            rotors[2] = new Rotor { Ux = x, Uy = -y, Sign = 1, Speed = -Omega };
            rotors[3] = new Rotor { Ux = -x, Uy = y, Sign = 1, Speed = -Omega };
        }

        private void SeedBalls(int initial)
        {
            // The lone marble starts inside the right jaw and has room for a full bounce.
            if (initial == 1)
            {
                var first = new Ball { X = 54, Y = -13, Vx = dice.Signed(58), Vy = 205,
                    R = radius, Birth = -1, Colour = 8, Id = ++serial };
                first.SmoothX = first.X; first.SmoothY = first.Y;
                balls[n++] = first;
                return;
            }
            for (int attempt = 0; n < initial && attempt < 30000; attempt++)
            {
                double a = dice.Unit() * MathEx.Tau;
                double r = Math.Sqrt(dice.Unit()) * (Rim - radius - 1);
                double x = Math.Cos(a) * r, y = Math.Sin(a) * r;
                int colour;
                if (n < 12)
                {
                    x = (n % 2 == 0 ? 1 : -1) * dice.Range(22, 82);
                    y = dice.Signed(39);
                    colour = n % 2 == 0 ? 8 : 14;
                }
                else if (n < 36)
                {
                    y = (n % 2 == 0 ? 1 : -1) * dice.Range(117, 180);
                    x = dice.Signed(82);
                    colour = y < 0 ? 12 : 3;
                    if (x * x + y * y > MathEx.Sq(Rim - radius - 1)) continue;
                }
                else if (dice.Unit() < .57)
                    colour = Math.Abs(x) > Math.Abs(y) ? (x > 0 ? 8 : 5) : (y > 0 ? 3 : 12);
                else colour = dice.Index(16);
                Ball b = new Ball { X = x, Y = y, Colour = colour, R = radius, Birth = -1 };
                CollideArms(ref b);
                if (b.X != x || b.Y != y) continue;
                bool ok = true;
                for (int j = 0; j < n; ++j)
                    if (MathEx.Sq(x - balls[j].X) + MathEx.Sq(y - balls[j].Y) < 17.3 * 17.3)
                    { ok = false; break; }
                if (!ok) continue;
                double speed = dice.Range(109, 260);
                a = dice.Unit() * MathEx.Tau;
                b.Vx = speed * Math.Cos(a); b.Vy = speed * Math.Sin(a);
                b.SmoothX = x; b.SmoothY = y; b.Id = ++serial;
                balls[n++] = b;
            }
            if (n != initial) throw new InvalidOperationException("Не удалось разместить начальные шарики.");
        }

        private static void Wall(ref Ball b, double nx, double ny, double depth, double omega, double bounce)
        {
            b.X += nx * depth; b.Y += ny * depth;
            double v = (b.Vx + omega * b.Y) * nx + (b.Vy - omega * b.X) * ny;
            if (v < 0)
            {
                double j = v * (1 + bounce);
                b.Vx -= j * nx; b.Vy -= j * ny;
            }
        }

        private void CollideArms(ref Ball b)
        {
            double rr = b.X * b.X + b.Y * b.Y;
            if (rr > 119 * 119) return;
            double pin = b.R + 9.5;
            if (rr < pin * pin)
            {
                double d = Math.Sqrt(rr);
                if (d < .0001) { b.X = pin; b.Y = 0; }
                else Wall(ref b, b.X / d, b.Y / d, pin - d, 0, .69);
            }
            double space = b.R + Blade;
            double outer = (Arm + space) * (Arm + space);
            double inner = (Arm - space) * (Arm - space);
            for (int j = 0; j < rotors.Length; j++)
            {
                Rotor arm = rotors[j];
                double dx = b.X - arm.Ux * Arm, dy = b.Y - arm.Uy * Arm;
                bool onArc = (arm.Ux * dy - arm.Uy * dx) * arm.Sign >= 0;
                if (!onArc)
                {
                    if (dx * arm.Ux + dy * arm.Uy <= 0) continue;
                    // The free end of the blade has a circular cap.
                    dx -= arm.Ux * Arm; dy -= arm.Uy * Arm;
                }
                double sq = dx * dx + dy * dy;
                if (onArc ? sq > outer || sq < inner : sq >= space * space) continue;
                double d = Math.Sqrt(sq);
                if (d < .00001) continue;
                double signed = onArc ? d - Arm : d;
                double m = signed >= 0 ? 1 / d : -1 / d;
                Wall(ref b, dx * m, dy * m, space - Math.Abs(signed), arm.Speed, .74);
            }
        }

        private void Confine(ref Ball b)
        {
            double sq = b.X * b.X + b.Y * b.Y;
            double limit = Rim - b.R - .58;
            if (!free && sq > limit * limit)
            {
                double d = Math.Sqrt(sq);
                Wall(ref b, -b.X / d, -b.Y / d, d - limit, 0, .95);
            }
            else CollideArms(ref b);
            if (free)
            {
                // Once the circular rim opens, the square frame catches the burst.
                double edge = Boundary - b.R;
                if (b.X > edge) Wall(ref b, -1, 0, b.X - edge, 0, .48);
                if (b.X < -edge) Wall(ref b, 1, 0, -edge - b.X, 0, .48);
                if (b.Y > edge) Wall(ref b, 0, -1, b.Y - edge, 0, .48);
                if (b.Y < -edge) Wall(ref b, 0, 1, -edge - b.Y, 0, .48);
            }
        }

        // Equal-mass circle impulses. Each particle visits only its nine neighbouring
        // grid cells, even when the last burst pushes the population over a thousand.
        private void SolveContacts(double restitution)
        {
            Array.Clear(grid, 0, grid.Length);
            for (int i = 0; i < n; i++)
            {
                if (balls[i].Held) continue;
                Ball b = balls[i];
                int col = (int)(b.X / Cell + GridSize * .5);
                int row = (int)(b.Y / Cell + GridSize * .5);
                if (col < 1 || col >= GridSize - 1 || row < 1 || row >= GridSize - 1) continue;
                int cell = col + GridSize * row;
                for (int offset = -GridSize; offset <= GridSize; offset += GridSize)
                for (int k = cell + offset - 1; k <= cell + offset + 1; k++)
                for (int j = grid[k] - 1; j >= 0; j = next[j])
                {
                    double dx = b.X - balls[j].X, dy = b.Y - balls[j].Y;
                    double sq = dx * dx + dy * dy;
                    double diameter = b.R + balls[j].R;
                    if (sq >= diameter * diameter) continue;
                    if (sq < 1e-8) { dx = .001; dy = 0; sq = 1e-6; }
                    double d = Math.Sqrt(sq);
                    dx /= d; dy /= d;
                    double correction = .425 * (diameter - d);
                    b.X += correction * dx; b.Y += correction * dy;
                    balls[j].X -= correction * dx; balls[j].Y -= correction * dy;
                    double velocity = (b.Vx - balls[j].Vx) * dx + (b.Vy - balls[j].Vy) * dy;
                    if (velocity >= 0) continue;
                    double kick = .5 * (1 + restitution) * velocity;
                    b.Vx -= kick * dx; b.Vy -= kick * dy;
                    balls[j].Vx += kick * dx; balls[j].Vy += kick * dy;
                }
                Confine(ref b);
                balls[i] = b;
                next[i] = grid[cell] - 1; grid[cell] = i + 1;
            }
        }

        // Balls fully inside the two closing lenses are transferred to local coordinates.
        // This lets the jaws compress them below one diameter without exploding the solver.
        private void Catch()
        {
            double a = phase * Omega;
            bool vertical = (cycle & 1) != 0;
            double cx = Arm * Math.Cos(a), cy = Arm * Math.Sin(a);
            int[,] histogram = new int[2, 16];
            for (int i = 0; i < n; i++)
            {
                Ball b = balls[i];
                double u = vertical ? b.Y : b.X, v = vertical ? b.X : b.Y;
                if (MathEx.Sq(Math.Abs(u) - cx) + MathEx.Sq(Math.Abs(v) + cy) >= MathEx.Sq(Arm - 2)) continue;
                balls[i].Held = true;
                balls[i].Axial = u / cx;
                balls[i].Transverse = v / (Arm - cy - Blade);
                histogram[u > 0 ? 1 : 0, b.Colour]++;
            }
            for (int side = 0; side < 2; side++)
            {
                flashHues[side] = batches[cycle, side];
                for (int i = 0; i < 16; ++i)
                    if (histogram[side, i] > histogram[side, flashHues[side]]) flashHues[side] = i;
            }
            trapped = true;
        }
        private void Squeeze(ref Ball b, double span, double height, double carry)
        {
            bool vertical = (cycle & 1) != 0;
            double u = b.Axial * span, v = b.Transverse * height;
            b.X = (vertical ? v : u) + b.Vx * carry;
            b.Y = (vertical ? u : v) + b.Vy * carry;
            b.R = radius * (1 - MathEx.Ease((phase - FlashAt) / (ReleaseAt - FlashAt)));
        }
        private void Release()
        {
            // Preserve draw order. Recycling a slot by swapping the last ball in front
            // caused flashes when a new set was caught in a tightly packed scene.
            int keep = 0;
            for (int i = 0; i < n; ++i)
                if (!balls[i].Held) balls[keep++] = balls[i];
            n = keep;
            // The quota is based on the actual survivors. Even an empty pair of jaws
            // cannot interrupt the growth, and the final wave always reaches its floor.
            batchPairs = Math.Max(0, (targets[cycle] - n + 1) / 2);
            released = true;
        }
        private void Emit(int side)
        {
            // Stagger the stream across the opening so newborns do not occupy one point.
            double lane = (emitted * .61803398875 + .5 + side * .06) % 1;
            double v = (lane * 2 - 1) * (22 + cycle * 2.45) + dice.Signed(1.7);
            double u = side * (104 + dice.Range(-4, 5) + .028 * v * v);
            double speed = side * dice.Range(185, 348);
            double tangent = v * 2.25 + dice.Signed(61);
            bool vertical = (cycle & 1) != 0;
            int colour = batches[cycle, ((side == 1) ^ flip) ? 1 : 0];
            double x = vertical ? v : u, y = vertical ? u : v;
            balls[n++] = new Ball { Id = ++serial, Birth = time,
                X = x, Y = y, SmoothX = x, SmoothY = y,
                Vx = vertical ? tangent : speed, Vy = vertical ? speed : tangent, Colour = colour
            };
        }
        private void Events()
        {
            int k = (int)Math.Floor((time - Close) / Period);
            if (k < 0 || k >= targets.Length) return;
            if (k != cycle)
            {
                cycle = k; emitted = 0; released = trapped = false;
            }
            phase = time - Close - k * Period;
            if (!trapped && phase >= TrapAt) Catch();
            if (phase < ReleaseAt) return;
            if (!released) Release();
            double span = .245 + .016 * cycle;
            double u = MathEx.Saturate((phase - ReleaseAt) / span);
            int goal = (int)Math.Ceiling(batchPairs * (.35 * u + .65 * MathEx.Ease(u)));
            while (emitted < goal) { Emit(-1); Emit(1); emitted++; }
            free = time >= OpenAt;
        }

        private static bool InsideLens(Ball b, double cx, double cy)
        {
            return MathEx.Sq(Math.Abs(b.X) - cx) + MathEx.Sq(Math.Abs(b.Y) + cy) < MathEx.Sq(Arm - 2);
        }
        // After the rim opens, the two middle pockets continue closing. Match
        // their local ball sizes to the area between the two circular arcs.
        private void PocketRadii(double cx, double cy, out double left, out double right)
        {
            int l = 0, r = 0;
            for (int i = 0; i < n; i++)
                if (InsideLens(balls[i], cx, cy))
                {
                    if (balls[i].X < 0) ++l; else ++r;
                }
            double inner = Arm - Blade;
            double q = MathEx.Clamp(cy / inner, -1, 1);
            double area = 2 * inner * inner * (Math.Acos(q) - q * Math.Sqrt(1 - q * q));
            double capacity = area * .735 / Math.PI;
            left = Math.Min(radius, Math.Sqrt(capacity / Math.Max(1, l)));
            right = Math.Min(radius, Math.Sqrt(capacity / Math.Max(1, r)));
        }

        private void Simulate()
        {
            time = ++tick * Dt;
            UpdateRotors();
            Events();
            density = MathEx.Ease((n - 220) / 315.0);
            expansion = MathEx.Ease((time - OpenAt) / .32);
            double target = Math.Min(7.93, Math.Sqrt((27200 + 9450 * expansion) / Math.Max(1, n)));
            radius += (target - radius) * .075;
            double cx = Arm * rotors[0].Ux, cy = Arm * rotors[0].Uy;
            double left = radius, right = radius;
            if (free) PocketRadii(cx, cy, out left, out right);
            double drag = 1 - (free ? .0018 : .00032 + .0021 * density);
            double span = Arm * Math.Cos(phase * Omega);
            double height = Math.Max(0, Arm * (1 - Math.Sin(phase * Omega)) - Blade);
            double elapsed = Math.Max(0, phase - TrapAt);
            double carry = elapsed * Math.Exp(-elapsed * 24);
            double impulse = time > OpenAt && time < OpenAt + .22
                ? 11.6 * Math.Sin((time - OpenAt) * Math.PI / .22) : 0;
            for (int i = 0; i < n; i++)
            {
                Ball b = balls[i];
                if (b.Held)
                {
                    Squeeze(ref b, span, height, carry);
                    balls[i] = b;
                    continue;
                }
                if (free && time - b.Birth >= GrowTime)
                {
                    double size = InsideLens(b, cx, cy) ? (b.X < 0 ? left : right) : radius;
                    b.R += .24 * (size - b.R);
                }
                else b.R = radius * MathEx.Ease((time - b.Birth + Dt) / GrowTime);
                if (impulse > 0)
                {
                    double d = Math.Sqrt(b.X * b.X + b.Y * b.Y);
                    if (d > 92)
                    {
                        double j = impulse * MathEx.Ease((d - 92) / 38) / d;
                        b.Vx += b.X * j; b.Vy += b.Y * j;
                    }
                }
                b.X += b.Vx * Dt; b.Y += b.Vy * Dt;
                b.Vx *= drag; b.Vy *= drag;
                Confine(ref b);
                balls[i] = b;
            }
            double restitution = .981 - .27 * density;
            SolveContacts(restitution);
            SolveContacts(restitution);
            if (n > 315) SolveContacts(restitution);
            if (n > 490) SolveContacts(restitution);
            double follow = .78 - .40 * density;
            for (int i = 0; i < n; i++)
            {
                if (!balls[i].Held) Confine(ref balls[i]);
                balls[i].SmoothX += follow * (balls[i].X - balls[i].SmoothX);
                balls[i].SmoothY += follow * (balls[i].Y - balls[i].SmoothY);
            }
            SavePose();
        }
        public void Advance(double t)
        {
            int target = (int)Math.Ceiling(MathEx.Clamp(t, 0, 10) * StepsPerSecond - 1e-8);
            if (Volatile.Read(ref history[target]) != null) return;
            lock (simulationLock)
                while (tick < target) Simulate();
        }
        // The player can calculate future collisions on a second worker. Playback
        // only reads completed poses. A seek may take over at any interval boundary.
        internal void CacheMotion(CancellationToken token)
        {
            for (int i = 3; i < history.Length && !token.IsCancellationRequested; i += 3)
                Advance(i * Dt);
        }
    }
}
