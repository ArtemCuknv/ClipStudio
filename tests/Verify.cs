using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace ClipStudio
{
    internal static class Verify
    {
        private static void Check(bool success, string label)
        {
            if (!success) throw new Exception(label);
            Console.WriteLine("[ok] " + label);
        }
        private static void Reject(Action action, string label)
        {
            try { action(); } catch (UserError) { Check(true, label); return; }
            throw new Exception(label);
        }
        private static void Wait(Job job)
        {
            for (int i = 0; i < 1200 && job.Running; i++) Thread.Sleep(100);
            if (job.Running) job.StopAndWait();
            var state = Util.Json(job.Snapshot());
            if (!state.Contains("\"status\":\"done\"")) throw new Exception(state);
        }
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool DeviceIoControl(SafeFileHandle h, uint code, IntPtr input,
            int inputSize, IntPtr output, int outputSize, out int returned, IntPtr overlapped);

        private static void LargeSource(string input, Library library)
        {
            // Simulate a very large local MP4 without allocating gigabytes of storage.
            string file = Path.Combine(Util.Data, "Тест #1 & 2.mp4");
            using (var stream = new FileStream(file, FileMode.CreateNew, FileAccess.ReadWrite))
            {
                int returned;
                if (!DeviceIoControl(stream.SafeFileHandle, 0x900c4, IntPtr.Zero, 0, IntPtr.Zero, 0, out returned, IntPtr.Zero))
                {
                    Console.WriteLine("[skip] Sparse files unavailable on this volume.");
                    return;
                }
                using (var src = File.OpenRead(input)) src.CopyTo(stream);
                byte[] box = {0,0,0,1,102,114,101,101,0,0,0,1,0,0,0,32};
                stream.Write(box, 0, box.Length);
                stream.Position += (1L << 32) + 15;
                stream.WriteByte(42);
            }
            var m = library.Register(file, null);
            Check(m.bytes > UInt32.MaxValue && m.file == file && Directory.GetFiles(Util.Imports).Length == 0,
                "Large Unicode file registered without copying");
            var port = new TcpListener(IPAddress.Loopback, 0);
            port.Start();
            int number = ((IPEndPoint)port.LocalEndpoint).Port;
            port.Stop();
            using (var server = new Server())
            {
                server.Start(number);
                var request = (HttpWebRequest)WebRequest.Create(server.Address + "media/" + m.id);
                request.Proxy = null;
                request.AddRange(m.bytes-1, m.bytes-1);
                using (var response = (HttpWebResponse)request.GetResponse())
                using (var data = response.GetResponseStream())
                {
                    Check(response.StatusCode == HttpStatusCode.PartialContent && response.ContentLength == 1 &&
                        data.ReadByte() == 42 && data.ReadByte() == -1, "Seek beyond the 4 GiB boundary");
                }
            }
        }

        public static int Main(string[] args)
        {
            if (args.Length==2 && args[0]=="--update-probe") return UpdateChecks.Probe(args[1]);
            bool created = false;
            try
            {
                if (args.Length != 1 || !Path.GetFileName(Util.Root).StartsWith("check-") ||
                    Path.GetFileName(Path.GetDirectoryName(Util.Root)) != ".work" ||
                    Directory.Exists(Util.Data) || Directory.Exists(Util.Exports)) return 2;
                created = true;
                foreach (string dir in new[] { Util.Data, Util.Imports, Util.Cache, Util.Exports })
                    Directory.CreateDirectory(dir);
                Check(Binaries.FFmpeg != null && Binaries.FFprobe != null, "FFmpeg and FFprobe available");
                if (args[0]=="--solo-check") { SoloChecks.Run(new Library()); return 0; }
                Check(Import.YoutubeId("https://youtu.be/AbC_1234-56?t=8") == "AbC_1234-56", "Short link");
                Check(Import.YoutubeId("https://youtube.com/watch?a=b&v=AbC_1234-56&list=some") == "AbC_1234-56", "Single video, no playlist");
                Reject(() => Import.YoutubeId("https://youtube.com.example.org/watch?v=AbC_1234-56"), "Foreign link rejected");
                var library = new Library();
                if (args[0]=="--rings-check") { RingsChecks.Run(library); return 0; }
                var top = library.Register(Path.Combine(args[0], "mountains.mp4"), null);
                var bottom = library.Register(Path.Combine(args[0], "neon.mp4"), null);
                Check(top.audio != null && bottom.audio == null, "Audio selection");
                Check(new Library().Get(top.id).duration == top.duration, "Restore after reopening");
                LargeSource(top.file, library);
                Check(library.OpenPath("\"" + top.file + "\"").file == top.file, "Quoted Windows path");
                var special = Path.Combine(Util.Data, "Тест #1 & 2.mp4");
                if (File.Exists(special))
                    Check(library.OpenPath(new Uri(special).AbsoluteUri).file == special, "Escaped local file URL");
                Reject(()=>library.OpenPath("https://example.org/a.mp4"), "Internet URLs not accepted as local paths");
                Reject(()=>library.OpenPath(@"\\server\share\a.mp4"), "Network paths rejected");
                Reject(()=>library.OpenPath(Path.ChangeExtension(top.file,"exe")), "Non-video files rejected");
                const string exampleId = "AbC_1234-56";
                string pending=Import.DownloadFolder(exampleId,1080);
                Check(pending!=Import.DownloadFolder(exampleId,720) && pending!=Import.DownloadFolder(exampleId.ToLowerInvariant(),1080),
                    "Independent YouTube quality and case-sensitive IDs");
                Directory.CreateDirectory(pending);
                File.Copy(top.file,Path.Combine(pending,"video.mp4"));
                File.WriteAllText(Path.Combine(pending,"title.txt"),"Проверка кэша",Util.Utf8);
                var firstDownload=Import.Download(new Job("youtube"),exampleId,library);
                var secondDownload=Import.Download(new Job("youtube"),exampleId,new Library());
                Check(Util.Json(firstDownload)==Util.Json(secondDownload) && Import.Recent(library).Length==1 &&
                    Directory.GetFiles(Util.Imports).Length==1, "Saved YouTube video opens offline without duplication");
                var render = new Render {
                    title = "Рендер: тест", width = 540, ratio = "9:16", fps = 30,
                    top = new Track { id=top.id, x=.7, y=.5, fit="cover", volume=75 },
                    bottom = new Track { id=bottom.id, x=.5, y=.5, fit="contain" },
                    offset=9.6, split=45, contrast=9,
                    clips = new[] { new Segment { start=3.1, end=4.5, number=1 }, new Segment { start=21, end=22, number=2 } }
                };
                render.Validate(library);
                Check(render.clips[0].Pieces.Length==1 && Math.Abs(render.clips[0].Pieces[0].duration-.4)<.001 &&
                    render.clips[1].Pieces.Length==0,"A legacy batch consumes the remaining source only once");
                var job = new Job("render");
                job.Start(render.Execute);
                Wait(job);
                string[] files = Directory.GetFiles(Util.Exports, "*.mp4").OrderBy(p=>p).ToArray();
                Check(files.Length == 2 && !files.Any(x=>x.EndsWith(".partial.mp4")), "Two completed outputs");
                var a = Media.Inspect(files[0], null, Util.Id());
                var b = Media.Inspect(files[1], null, Util.Id());
                Check(a.codec == "h264" && a.audio == "aac" && a.width == 540 && a.height == 960 && a.fps == 30, "Portrait H.264 + AAC");
                Check(Math.Abs(1.4-a.duration) < .04 && Math.Abs(1-b.duration)<.04, "Requested trim durations");
                render.clips[0].end=top.duration+2;
                Reject(()=>render.Validate(library), "Out of bounds trim rejected");
                BannerChecks.Run(library);
                OverlayChecks.Run(library,top,bottom);
                ManualChecks.Run(library);
                RingsChecks.Run(library);
                SoloChecks.Run(library);
                UpdateChecks.Verify(Path.GetFullPath(Path.Combine(args[0],"..","..")));
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
            finally
            {
                if (created)
                    foreach (var dir in new[] { Util.Data, Util.Exports })
                    {
                        var full = Path.GetFullPath(dir);
                        if (Path.GetDirectoryName(full) == Util.Root && Directory.Exists(full))
                            Directory.Delete(full, true);
                    }
            }
        }
    }
}
