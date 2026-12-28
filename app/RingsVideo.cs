using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace ClipStudio
{
    [Flags]
    internal enum Mode
    {
        Rings = 1, Balls = 2, Plinko = 4, Blocks = 8,
        Both = Rings | Balls, Duo = Plinko | Blocks, All = Both | Duo
    }

    internal struct FrameStats
    {
        public readonly Mode Scene;
        public readonly int Count, Total, Moving;
        public FrameStats(Mode scene, int count, int total = 0, int moving = 0)
        {
            Scene = scene; Count = count; Total = total; Moving = moving;
        }
    }

    internal sealed class Settings
    {
        public Mode Mode = Mode.Rings;
        public int Size = 1080, Fps = 60, Seed = 739, Count = 1, RingCount = 739, BallCount = 1;
        public int Rows = 10, Drops = 297, Grid = 21, Orbs = 1;
        public double Seconds = 10;
        public string Folder = Path.Combine(Root, "Видео");
        public static string Root
        {
            get
            {
                var dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
                return dir.Name.Equals("bin", StringComparison.OrdinalIgnoreCase) && dir.Parent != null
                    ? dir.Parent.FullName : dir.FullName;
            }
        }
        public Settings Copy() { return (Settings)MemberwiseClone(); }
        public static int NewSeed()
        {
            return new Random(Guid.NewGuid().GetHashCode()).Next(1000, 999999);
        }
        public IEnumerable<int> ExportSeeds()
        {
            if (Count == 1)
            {
                yield return Seed;
                yield break;
            }
            var used = new HashSet<int>();
            while (used.Count < Count)
            {
                int seed = NewSeed();
                if (used.Add(seed)) yield return seed;
            }
        }
        private static void Range(double n, double min, double max, string field)
        {
            if (double.IsNaN(n) || n < min || n > max)
                throw new ArgumentException(field + " — от " + min + " до " + max + ".");
        }
        public void Validate()
        {
            Range(Size, 240, 2160, "Сторона квадрата в пикселях");
            if ((Size & 1) != 0) throw new ArgumentException("Для MP4 нужна чётная сторона квадрата.");
            Range(Fps, 12, 120, "Кадров в секунду");
            Range(Seconds, 1, 300, "Длительность в секундах");
            Range(Seed, 0, 999999999, "Номер варианта");
            Range(Count, 1, 100, "Число вариантов");
            Range(RingCount, 1, 9999, "Число колец");
            Range(BallCount, 1, 180, "Шариков в начале");
            Range(Rows, 7, 12, "Рядов штырьков");
            Range(Drops, 33, 330, "Шариков в «Плинко»");
            Range(Grid, 12, 30, "Блоков по стороне");
            Range(Orbs, 1, 9, "Шаров в «Блоках»");
            if (Mode == 0 || (Mode & ~Mode.All) != 0) throw new ArgumentException("Выберите сцену.");
            if (String.IsNullOrWhiteSpace(Folder)) throw new ArgumentException("Выберите папку для видео.");
            Folder = Path.GetFullPath(Folder);
        }
        public static string Name(Mode scene)
        {
            switch (scene)
            {
                case Mode.Rings: return "Кольца";
                case Mode.Balls: return "Шарики";
                case Mode.Plinko: return "Плинко";
                case Mode.Blocks: return "Блоки";
                default: throw new ArgumentOutOfRangeException("scene");
            }
        }
        public string SceneFolder(Mode scene) { return Path.Combine(Folder, Name(scene)); }
        public static readonly Mode[] Scenes = { Mode.Rings, Mode.Balls, Mode.Plinko, Mode.Blocks };
        public bool Includes(Mode scene) { return (Mode & scene) == scene; }
        public int FileCount
        {
            get
            {
                int count = 0;
                foreach (Mode scene in Scenes) if (Includes(scene)) count += Count;
                return count;
            }
        }
        public string FileStem(Mode scene, int seed, double seconds)
        {
            string sceneName;
            switch (scene)
            {
                case Mode.Rings: sceneName = "rings_" + RingCount; break;
                case Mode.Balls: sceneName = "balls_" + BallCount; break;
                case Mode.Plinko: sceneName = "plinko_" + Rows + "r_" + Drops; break;
                case Mode.Blocks: sceneName = "blocks_" + Grid + "x" + Grid + "_" + Orbs; break;
                default: throw new ArgumentOutOfRangeException("scene");
            }
            return sceneName + "_v" + seed + "_" + Size + "x" + Size + "_" + Fps + "fps_" +
                seconds.ToString("0.###", CultureInfo.InvariantCulture) + "s";
        }
    }

    // Both the player and the encoder use this clock. Only the pixel size differs.
    internal sealed class Clip
    {
        private readonly Settings cfg;
        private readonly Mode scene;
        private readonly int seed;
        private readonly double frameStep;
        private readonly Marbles marbles;
        private readonly Plinko plinko;
        private readonly Blocks blocks;
        private Rings rings;
        private double last = -1;
        private byte[] early, middle;
        public int Frames { get; private set; }
        public double Seconds { get; private set; }
        public FrameStats Stats { get; private set; }
        public Clip(Settings config, Mode mode, int variant)
        {
            cfg = config.Copy(); scene = mode; seed = variant;
            if (scene == Mode.Rings)
            {
                // Frame zero is at t = 0. Include the first frame after the exit.
                frameStep = 1.0 / cfg.Fps;
                Frames = (int)Math.Ceiling(Rings.RunningTime(seed, cfg.RingCount) * cfg.Fps) + 1;
                Seconds = (double)Frames / cfg.Fps;
            }
            else
            {
                Seconds = cfg.Seconds;
                Frames = (int)Math.Round(Seconds * cfg.Fps, MidpointRounding.AwayFromZero);
                frameStep = 10.0 / (Frames - 1);
            }
            switch (scene)
            {
                case Mode.Rings: rings = new Rings(seed, cfg.RingCount); break;
                case Mode.Balls: marbles = new Marbles(seed, cfg.BallCount); break;
                case Mode.Plinko: plinko = new Plinko(seed, cfg.Rows, cfg.Drops); break;
                case Mode.Blocks: blocks = new Blocks(seed, cfg.Grid, cfg.Orbs); break;
                default: throw new ArgumentOutOfRangeException("mode");
            }
        }

        private void Sample(Canvas c, double time, double frameSeconds)
        {
            if (rings != null)
            {
                if (time < last) rings = new Rings(seed, cfg.RingCount, rings);
                rings.DrawMotion(c, time, frameSeconds);
                Stats = new FrameStats(scene, rings.Remaining, cfg.RingCount);
            }
            else if (marbles != null)
            {
                marbles.Draw(c, time);
                Stats = new FrameStats(scene, marbles.DisplayCount);
            }
            else if (plinko != null)
            {
                plinko.Draw(c, time);
                Stats = new FrameStats(scene, plinko.Landed, plinko.Total);
            }
            else
            {
                blocks.Draw(c, time);
                Stats = new FrameStats(scene, blocks.Broken, blocks.Total, blocks.Flying);
            }
            last = time;
        }

        public void Render(Canvas c, double fraction)
        {
            double f = MathEx.Saturate(fraction);
            double frame = rings == null ? f * (Frames - 1) : Math.Min(f * Frames, Frames - 1);
            Sample(c, frame * frameStep, 1.0 / Math.Min(cfg.Fps, 60));
            if (rings != null) rings.DrawCounter(c, rings.Remaining);
        }
        public void CacheMotion(CancellationToken token)
        {
            if (marbles != null) marbles.CacheMotion(token);
        }

        // The output includes both endpoints even in short clips. Three samples
        // on a short shutter soften rapid motion without blending the counter digits.
        public void RenderFrame(Canvas c, int index)
        {
            double dt = frameStep, t = index * dt;
            if (index == 0 || index == Frames - 1 || dt < .005)
            {
                Sample(c, t, dt);
                if (rings != null) rings.DrawCounter(c, rings.Remaining);
                return;
            }
            if (early == null)
            {
                early = new byte[c.Bytes.Length];
                middle = new byte[c.Bytes.Length];
            }
            double half = Math.Min(.0045, dt * .239);
            Sample(c, t - half, dt);
            Buffer.BlockCopy(c.Bytes, 0, early, 0, c.Bytes.Length);
            Sample(c, t, dt);
            int number = rings == null ? 0 : rings.Remaining;
            FrameStats stats = Stats;
            Buffer.BlockCopy(c.Bytes, 0, middle, 0, c.Bytes.Length);
            Sample(c, t + half, dt);
            Stats = stats;
            Integrate(c);
            if (rings != null) rings.DrawCounter(c, number);
        }
        private unsafe void Integrate(Canvas c)
        {
            fixed (byte* a = early, b = middle)
            {
                int* p = (int*)a, q = (int*)b, dst = c.Pixels;
                int length = c.Width * c.Height;
                for (int j = 0; j < length; j++)
                {
                    int x = p[j], y = q[j], z = dst[j];
                    int rb = (x & 0xff00ff) + 2 * (y & 0xff00ff) + (z & 0xff00ff) + 0x020002;
                    int g = (x & 0xff00) + 2 * (y & 0xff00) + (z & 0xff00) + 0x0200;
                    dst[j] = ((rb >> 2) & 0xff00ff) | ((g >> 2) & 0xff00);
                }
            }
        }
    }

    internal static class Encoder
    {
        public static string FindFFmpeg()
        {
            if (Binaries.FFmpeg == null) throw new FileNotFoundException("FFmpeg was not found.");
            return Binaries.FFmpeg;
        }
        public delegate void Report(int index, int total, int frame, int frames, Mode mode, int seed, string file);

        public static List<string> Export(Settings cfg, CancellationToken token, Report report,
            Action<Canvas, int, int, FrameStats> preview = null,
            Action<Process> attach = null, Action<Process> detach = null)
        {
            cfg.Validate();
            string ffmpeg = FindFFmpeg();
            var done = new List<string>();
            int total = cfg.FileCount;
            foreach (int seed in cfg.ExportSeeds())
            foreach (var mode in Settings.Scenes)
            {
                if (!cfg.Includes(mode)) continue;
                token.ThrowIfCancellationRequested();
                int index = done.Count + 1;
                string folder = cfg.SceneFolder(mode);
                Directory.CreateDirectory(folder);
                var clip = new Clip(cfg, mode, seed);
                string stem = cfg.FileStem(mode, seed, clip.Seconds);
                string part = Path.Combine(folder, "." + Guid.NewGuid().ToString("N") + ".partial.mp4");
                string dest = Path.Combine(folder, stem + ".mp4");
                try
                {
                    report(index, total, 0, clip.Frames, mode, seed, null);
                    WriteClip(cfg, clip, ffmpeg, part, token, preview, attach, detach,
                        i => report(index, total, i, clip.Frames, mode, seed, null));
                    token.ThrowIfCancellationRequested();
                    // File.Move never overwrites. Resolve a name collision even if a second
                    // instance finishes the same variant between our check and the move.
                    int suffix = 2;
                    while (true)
                    {
                        try { File.Move(part, dest); break; }
                        catch (IOException)
                        {
                            if (!File.Exists(dest)) throw;
                            dest = Path.Combine(folder, stem + "_" + (suffix++).ToString("00") + ".mp4");
                        }
                    }
                    done.Add(dest);
                    report(index, total, clip.Frames, clip.Frames, mode, seed, dest);
                }
                finally
                {
                    if (File.Exists(part)) File.Delete(part);
                }
            }
            return done;
        }
        private static void WriteClip(Settings cfg, Clip clip, string ffmpeg, string file,
            CancellationToken token, Action<Canvas, int, int, FrameStats> preview,
            Action<Process> attach, Action<Process> detach, Action<int> progress)
        {
            // .NET Framework opens the child's stdin through a text writer. It can flush
            // the console encoding's BOM before we even get the binary BaseStream. Skip
            // that exact preamble so the first pixel stays aligned on every code page.
            int preamble = Console.InputEncoding.GetPreamble().Length;
            string args = "-hide_banner -nostdin -loglevel error -n -f rawvideo -pixel_format bgr0 -video_size " +
                cfg.Size + "x" + cfg.Size + " -framerate " + cfg.Fps +
                " -skip_initial_bytes " + preamble + " -i pipe:0 -an " +
                "-vf scale=in_range=full:out_range=tv:out_color_matrix=bt709,format=yuv420p,setsar=1," +
                "setparams=range=limited:color_primaries=bt709:color_trc=bt709:colorspace=bt709 " +
                "-colorspace bt709 -color_primaries bt709 -color_trc bt709 -c:v libx264 -preset veryfast " +
                "-threads 4 -crf 16 -movflags +faststart -f mp4 \"" + file + "\"";
            var psi = new ProcessStartInfo(ffmpeg, args) {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardError = true,
                StandardErrorEncoding = Encoding.UTF8
            };
            using (var c = new Canvas(cfg.Size, cfg.Size))
            using (var p = new Process { StartInfo = psi })
            {
                var errors = new StringBuilder();
                p.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs e)
                {
                    if (!String.IsNullOrWhiteSpace(e.Data)) errors.AppendLine(e.Data);
                };
                p.Start();
                try { if (attach != null) attach(p); }
                catch { try { p.Kill(); p.WaitForExit(); } catch { } throw; }
                try
                {
                    p.BeginErrorReadLine();
                    using (var input = p.StandardInput.BaseStream)
                    {
                        var refresh = Stopwatch.StartNew();
                        for (int i = 0; i < clip.Frames; i++)
                        {
                            token.ThrowIfCancellationRequested();
                            clip.RenderFrame(c, i);
                            input.Write(c.Bytes, 0, c.Bytes.Length);
                            if (i % Math.Max(1, cfg.Fps / 12) == 0 || i + 1 == clip.Frames) progress(i + 1);
                            if (preview != null && (refresh.ElapsedMilliseconds >= 31 || i == 0 || i + 1 == clip.Frames))
                            {
                                preview(c, i, clip.Frames, clip.Stats);
                                refresh.Restart();
                            }
                        }
                    }
                    p.WaitForExit();
                    if (p.ExitCode != 0 || !File.Exists(file) || new FileInfo(file).Length == 0)
                        throw new IOException("FFmpeg не смог записать видео. " + errors.ToString().Trim());
                }
                catch (Exception ex)
                {
                    if (!p.HasExited) { try { p.Kill(); } catch (InvalidOperationException) { } }
                    p.WaitForExit();
                    if (ex is IOException && errors.Length > 0)
                        throw new IOException("Ошибка записи MP4. " + errors.ToString().Trim(), ex);
                    throw;
                }
                finally { if (detach != null) detach(p); }
            }
        }
    }
}
