using System;
using System.IO;
using System.Threading;

namespace ClipStudio
{
    internal static class RingsChecks
    {
        private static void RunOne(Library library, string scene)
        {
            var request = new GenerateRequest {
                scene = scene, seed = 0, size = 240, fps = 12, seconds = 1,
                ringCount = 33, ballCount = 1, rows = 7, drops = 33, grid = 12, orbs = 1
            };
            var generator = new RingsGenerator(library);
            var job = new Job("generate");
            job.Start(j => generator.Execute(j, request));
            for (int i = 0; i < 2400 && job.Running; i++) Thread.Sleep(100);
            if (job.Running) { job.StopAndWait(); throw new Exception("Scene timed out: " + scene); }
            object snapshot = job.Snapshot();
            object media = snapshot.GetType().GetProperty("result").GetValue(snapshot, null);
            if (media == null) throw new Exception("Scene failed: " + scene + " " + Util.Json(snapshot));
            string id = (string)media.GetType().GetProperty("id").GetValue(media, null);
            var item = library.Get(id);
            if (!File.Exists(item.file) || item.width != 240 || item.height != 240 || item.duration <= 0)
                throw new Exception("Invalid generated media for scene: " + scene);
            Console.WriteLine("[ok] Generated " + scene + " video");
        }

        public static void Run(Library library)
        {
            var parsed = Util.Parse<GenerateRequest>("{\"scene\":\"rings\",\"seed\":0}");
            if (!parsed.seed.HasValue || parsed.seed.Value != 0) throw new Exception("Seed zero was not preserved");
            Console.WriteLine("[ok] Seed zero preserved");
            foreach (string scene in new[] { "rings", "marbles", "plinko", "blocks" }) RunOne(library, scene);
        }
    }
}
