using System;
using System.Collections.Generic;

namespace ClipStudio
{
    // One immutable track per drop. A contact is shared by the incoming and
    // outgoing parabolas, the pin light and the sparks at that pin.
    internal sealed partial class Plinko : IScene
    {
        private const int Bins = 11;
        private const double Pitch = 33.2, Top = -142, Bottom = 46, Mouth = 71, Floor = 183.5;
        private const double Radius = 4.76, PinRadius = 3.48, Gravity = 2140, Spacing = 9.67;
        private readonly int seed, rows;
        private readonly double stepY, colourStart, colourStep;
        private readonly Dice random;
        private readonly Drop[] drops;
        private readonly Bead[] beads = new Bead[Bins * 3];
        private readonly int[] colours = new int[Bins];
        private readonly double[] tops = new double[Bins];
        private readonly double[] completed = new double[Bins];
        private readonly List<Hit> contacts = new List<Hit>();
        public int Landed { get; private set; }
        public int Total { get { return drops.Length; } }

        private struct Node
        {
            public double X, Y, Time;
            public Node(double x, double y, double t) { X = x; Y = y; Time = t; }
        }
        private sealed class Drop
        {
            public int Bin, Shade;
            public Node[] Path;
            public double Land, X, Y;
            public int First;
            public Nudge[] Shifts;
        }
        private struct Hit
        {
            public double X, Y, Time;
            public int Hue;
        }
        private static double BinX(int i) { return (i - 5) * Pitch; }
        private static double PegX(int i) { return (i - 10) * Pitch * .5; }
        private double PegY(int r) { return Top + r * stepY; }
        private int StartColumn(int row) { return (rows - row) & 1; }

        public Plinko(int variant, int pins, int total)
        {
            if (pins < 7 || pins > 12 || total < 33 || total > 330)
                throw new ArgumentOutOfRangeException("pins / total");
            rows = pins; seed = variant; stepY = (Bottom - Top) / (rows - 1);
            random = new Dice(seed, 0x7d2c93b1);
            var style = new Dice(seed, 0x875c468b);
            colourStart = seed == 739 ? 184 : style.Range(0, 360);
            colourStep = seed == 739 ? 30.5 : style.Range(27.5, 33) * (style.Unit() < .5 ? 1 : -1);
            for (int i = 0; i < Bins; ++i)
            {
                double hue = colourStart + i * colourStep;
                colours[i] = Ink.Hsv(hue, .86, 1);
                for (int k = 0; k < 3; k++)
                    beads[3 * i + k] = new Bead(Ink.Hsv(hue + (k - 1) * 5, .92 - .045 * k, 1));
            }
            drops = new Drop[total];
            Plan();
            SeparateDrops();
        }

        private static double FlightTime(double height, double rise)
        {
            return Math.Sqrt(2 * rise / Gravity) + Math.Sqrt(2 * (height + rise) / Gravity);
        }

        private void Plan()
        {
            var bookings = new List<double>[rows, Bins * 2 - 1];
            for (int r = 0; r < rows; ++r)
                for (int i = StartColumn(r); i <= 20; i += 2)
                    bookings[r, i] = new List<double>();
            int[] order = { 5, 4, 6, 3, 7, 2, 8, 1, 9, 0, 10 };
            double unroll = random.Range(.68, .77);
            double beat = random.Range(1.7, 3.8), phase = random.Range(-2, 2);
            double span = 9.64 - .145 - (rows - 1) * FlightTime(stepY, 3.4) - FlightTime(32, 3.7);
            var cost = new double[rows, 21];
            var prior = new int[rows, 21];
            var arrival = new double[rows];
            var route = new int[rows + 1];
            var lastOut = new double[Bins];
            for (int j = 0; j < Bins; j++) lastOut[j] = -1;
            for (int i = 0; i < drops.Length; ++i)
            {
                if (i != 0 && i % Bins == 0)
                    for (int j = Bins - 1; j > 0; --j)
                    {
                        int k = random.Index(j + 1), a = order[k];
                        order[k] = order[j]; order[j] = a;
                    }
                int bin = order[i % Bins];
                double q = (double)i / (drops.Length - 1);
                double launch = i == 0 ? -.089 : .054 + (span - .054) * Math.Pow(q, unroll);
                double target = i < 7 ? 10 : 10 + Math.Sin(launch * beat + phase) * 9.1;
                arrival[0] = launch + random.Range(.131, .154);
                for (int r = 1; r < rows; r++)
                    arrival[r] = arrival[r - 1] + FlightTime(stepY, random.Range(2.42, 4.4));

                // Pick a route through alternate rows. Prefer a pin whose previous
                // drop has cleared, so two neighbours do not cross at the same time.
                for (int r = 0; r < rows; ++r)
                for (int col = StartColumn(r); col <= 20; col += 2)
                {
                    double price = random.Range(0, .85);
                    foreach (double hit in bookings[r, col])
                    {
                        double gap = Math.Abs(arrival[r] - hit);
                        if (gap < .125) price += 16 * MathEx.Sq(1 - gap / .125);
                    }
                    if (r == 0)
                    {
                        price += MathEx.Sq(col - target) * (i < 5 ? .68 : .026);
                        if (launch - lastOut[col / 2] < .11) price += 10;
                    }
                    else
                    {
                        int from = col == 0 || (col < 20 && cost[r - 1, col + 1] < cost[r - 1, col - 1])
                            ? col + 1 : col - 1;
                        prior[r, col] = from; price += cost[r - 1, from];
                    }
                    cost[r, col] = price;
                }
                int stop = 2 * bin;
                route[rows] = stop;
                route[rows - 1] = stop == 0 || (stop < 20 && cost[rows - 1, stop + 1] < cost[rows - 1, stop - 1])
                    ? stop + 1 : stop - 1;
                for (int r = rows - 1; r > 0; --r) route[r - 1] = prior[r, route[r]];
                int source = route[0] / 2;
                if ((route[0] & 1) != 0 && lastOut[source + 1] < lastOut[source]) ++source;
                if (i == 0) source = 5;
                lastOut[source] = launch;
                var drop = new Drop { Bin = bin, Shade = bin * 3 + random.Index(3), Path = new Node[rows + 2] };
                drops[i] = drop;
                drop.Path[0] = new Node(BinX(source), -174.3, launch);
                for (int r = 0; r < rows; r++)
                {
                    double x = PegX(route[r]), y = PegY(r);
                    double offset = (route[r + 1] - route[r]) * random.Range(2.25, 4.05);
                    double contactY = y - Math.Sqrt(MathEx.Sq(PinRadius + Radius) - offset * offset);
                    drop.Path[r + 1] = new Node(x + offset, contactY, arrival[r]);
                    bookings[r, route[r]].Add(arrival[r]);
                    contacts.Add(new Hit { X = x, Y = y, Time = arrival[r], Hue = colours[bin] });
                }
                drop.Path[rows + 1] = new Node(BinX(bin), Mouth, arrival[rows - 1] + FlightTime(32, 3.7));
            }

            // Fill the three channels in each tube by arrival time. The bottom
            // layer receives the next one only after it has landed.
            Array.Sort(drops, (a, b) => a.Path[rows + 1].Time.CompareTo(b.Path[rows + 1].Time));
            var levels = new int[Bins, 3];
            var last = new double[Bins, 3];
            double end = 0;
            foreach (Drop drop in drops)
            {
                int bin = drop.Bin, lane = 0;
                Node entry = drop.Path[rows + 1];
                double best = double.MaxValue;
                for (int j = 0; j < 3; ++j)
                {
                    double score = levels[bin, j] * 2 + random.Unit() +
                        Math.Abs(entry.X + (j - 1) * Spacing - drop.Path[rows].X) / Pitch;
                    if (score < best) { lane = j; best = score; }
                }
                int layer = levels[bin, lane]++;
                drop.X = entry.X + (lane - 1) * Spacing;
                drop.Y = Floor - Radius - Spacing * layer;
                entry.X = MathEx.Lerp(entry.X, drop.X, .64);
                drop.Path[rows + 1] = entry;
                double speed = 305;
                double fall = (Math.Sqrt(speed * speed + 2 * Gravity * (drop.Y - Mouth)) - speed) / Gravity;
                drop.Land = Math.Max(last[bin, lane] + .073, entry.Time + fall);
                last[bin, lane] = drop.Land;
                end = Math.Max(end, drop.Land);
            }
            double scale = 9.84 / end;
            for (int i = 0; i < contacts.Count; ++i)
            {
                var h = contacts[i]; h.Time *= scale; contacts[i] = h;
            }
            contacts.Sort((a, b) => a.Time.CompareTo(b.Time));
            foreach (Drop d in drops)
            {
                d.Land *= scale;
                for (int k = 0; k < d.Path.Length; k++) d.Path[k].Time *= scale;
                completed[d.Bin] = Math.Max(completed[d.Bin], d.Land);
            }
            Array.Sort(drops, (a, b) => a.Land.CompareTo(b.Land));
        }

        private static void Ballistic(Drop drop, double time, out double x, out double y)
        {
            int k = drop.Path.Length - 1;
            Node mouth = drop.Path[k];
            if (time >= drop.Land)
            {
                double age = time - drop.Land;
                x = drop.X; y = drop.Y;
                if (age < .091) y -= 3.17 * 4 * (age / .091) * (1 - age / .091);
                else if (age < .144) y -= .75 * 4 * ((age - .091) / .053) * (1 - (age - .091) / .053);
                return;
            }
            if (time >= mouth.Time)
            {
                double u = (time - mouth.Time) / (drop.Land - mouth.Time);
                x = MathEx.Lerp(mouth.X, drop.X, u * (2 - u));
                y = MathEx.Lerp(mouth.Y, drop.Y, u * (.71 + .29 * u));
                return;
            }
            while (k > 1 && drop.Path[k - 1].Time > time) --k;
            Node a = drop.Path[k - 1], b = drop.Path[k];
            double dt = b.Time - a.Time, f = MathEx.Saturate((time - a.Time) / dt);
            x = MathEx.Lerp(a.X, b.X, k == drop.Path.Length - 1 ? f * (1.7 - .7 * f) : f);
            y = MathEx.Lerp(a.Y, b.Y, f) - .5 * Gravity * dt * dt * f * (1 - f);
        }
    }
}
