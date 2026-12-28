using System;
using System.IO;

namespace ClipStudio
{
    internal sealed class GenerateRequest
    {
        public string scene { get; set; }
        public int? seed { get; set; }
        public int size { get; set; }
        public int fps { get; set; }
        public double seconds { get; set; }
        public int ringCount { get; set; }
        public int ballCount { get; set; }
        public int rows { get; set; }
        public int drops { get; set; }
        public int grid { get; set; }
        public int orbs { get; set; }
    }

    internal sealed class RingsGenerator
    {
        private readonly Library library;
        public RingsGenerator(Library sourceLibrary) { library = sourceLibrary; }

        public object Execute(Job job, GenerateRequest request)
        {
            if (request == null) throw new UserError("Укажите параметры генерации.");
            var cfg = new Settings {
                Mode = ParseScene(request.scene), Count = 1,
                Seed = request.seed.HasValue ? request.seed.Value : 739,
                Size = request.size == 0 ? 720 : request.size,
                Fps = request.fps == 0 ? 30 : request.fps,
                Seconds = request.seconds == 0 ? 10 : request.seconds,
                RingCount = request.ringCount == 0 ? 739 : request.ringCount,
                BallCount = request.ballCount == 0 ? 1 : request.ballCount,
                Rows = request.rows == 0 ? 10 : request.rows,
                Drops = request.drops == 0 ? 297 : request.drops,
                Grid = request.grid == 0 ? 21 : request.grid,
                Orbs = request.orbs == 0 ? 1 : request.orbs,
                Folder = Path.Combine(Util.Imports, "generated-" + job.Id)
            };
            try { cfg.Validate(); }
            catch (ArgumentException e) { throw new UserError(e.Message); }
            if (cfg.Size > 1080 || cfg.Fps > 60 || cfg.Seconds > 60)
                throw new UserError("Для генерации в ClipStudio доступны размер до 1080 px, частота до 60 fps и длительность до 60 с.");
            var clip = new Clip(cfg, cfg.Mode, cfg.Seed);
            if ((long)cfg.Size * cfg.Size * clip.Frames > 1500000000L)
                throw new UserError("Слишком большой ролик. Уменьшите размер, частоту кадров, длительность или число объектов.");
            Directory.CreateDirectory(cfg.Folder);
            var files = Encoder.Export(cfg, job.Token, delegate(int index, int total, int frame, int frames, Mode mode, int seed, string file)
                {
                    double part = frames <= 0 ? 0 : frame * 100.0 / frames;
                    job.Report("Генерация " + Settings.Name(mode) + " · кадр " + frame + " из " + frames,
                        total <= 0 ? part : ((index - 1) * 100.0 + part) / total);
                }, null, job.Attach, job.Detach);
            job.Check();
            if (files.Count != 1) throw new IOException("Генератор не создал видео.");
            return library.Register(files[0], Path.GetFileName(files[0])).Public();
        }

        private static Mode ParseScene(string value)
        {
            switch ((value ?? "rings").Trim().ToLowerInvariant())
            {
                case "rings": return Mode.Rings;
                case "marbles": return Mode.Balls;
                case "plinko": return Mode.Plinko;
                case "blocks": return Mode.Blocks;
                default: throw new UserError("Выберите сцену: rings, marbles, plinko или blocks.");
            }
        }
    }
}
