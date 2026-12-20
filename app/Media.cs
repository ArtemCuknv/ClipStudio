using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Text.RegularExpressions;

namespace ClipStudio
{
    internal sealed class Media
    {
        public string id { get; set; }
        public string name { get; set; }
        public string file { get; set; }
        public long bytes { get; set; }
        public long modified { get; set; }
        public double duration { get; set; }
        public int width { get; set; }
        public int height { get; set; }
        public double fps { get; set; }
        public bool constantRate { get; set; }
        public string codec { get; set; }
        public string audio { get; set; }
        public int videoStream { get; set; }
        public int audioStream { get; set; }
        public string Proxy { get { return Path.Combine(Util.Cache, id + ".mp4"); } }
        public bool IsDemo { get { return id == "demo-main" || id == "demo-balls" || id == "demo-banner"; } }
        public object Public()
        {
            bool proxy = File.Exists(Proxy);
            return new { id, name, bytes, duration, width, height, fps, codec, audio, proxy, demo = IsDemo,
                url = "/media/" + id + (proxy ? "/preview" : "") };
        }

        private sealed class ProbeInfo
        {
            public VideoStream[] streams { get; set; }
            public VideoStream format { get; set; }
        }
        private sealed class VideoStream
        {
            public int index { get; set; }
            public string codec_type { get; set; }
            public string codec_name { get; set; }
            public string duration { get; set; }
            public int width { get; set; }
            public int height { get; set; }
            public string avg_frame_rate { get; set; }
            public string r_frame_rate { get; set; }
            public string nb_frames { get; set; }
            public string sample_aspect_ratio { get; set; }
            public Dictionary<string, int> disposition { get; set; }
            public SideData[] side_data_list { get; set; }
        }
        private sealed class SideData { public int rotation { get; set; } }
        private static double Value(string s)
        {
            double n;
            return Double.TryParse(s, NumberStyles.Float, Util.Inv, out n) && n > 0 && !Double.IsInfinity(n) ? n : 0;
        }
        private static double Ratio(string s, double fallback)
        {
            var a = (s ?? "").Split(':', '/');
            return a.Length == 2 && Value(a[1]) > 0 && Value(a[0]) > 0 ? Value(a[0]) / Value(a[1]) : fallback;
        }
        public static Media Inspect(string file, string display, string id)
        {
            var info = new FileInfo(file);
            if (!info.Exists) throw new UserError("Исходный файл не найден. Выберите его заново.", 404);
            var result = Util.Parse<ProbeInfo>(Binaries.Probe(file));
            var video = result.streams.FirstOrDefault(x => x.codec_type == "video" && x.width > 0 && x.height > 0 &&
                (x.disposition == null || !x.disposition.ContainsKey("attached_pic") || x.disposition["attached_pic"] == 0));
            if (video == null) throw new UserError("В этом файле нет видеодорожки.");
            var audio = result.streams.FirstOrDefault(x => x.codec_type == "audio");
            double duration = Value(video.duration);
            if (duration <= 0 && result.format != null) duration = Value(result.format.duration);
            if (duration < .1) throw new UserError("Не удалось определить длительность видео.");
            int width = (int)Math.Round(video.width * Ratio(video.sample_aspect_ratio, 1));
            int height = video.height;
            if (video.side_data_list != null && video.side_data_list.Any(x => Math.Abs(x.rotation % 180) == 90))
            {
                int w = width; width = height; height = w;
            }
            double rate = Ratio(video.avg_frame_rate, 30);
            return new Media {
                id = id, file = file, name = display ?? info.Name, bytes = info.Length, modified = info.LastWriteTimeUtc.Ticks,
                duration = duration, width = width, height = height, fps = rate,
                constantRate = Math.Abs(rate - Ratio(video.r_frame_rate, 0)) < .001 &&
                    (Value(video.nb_frames) == 0 || Math.Abs(Value(video.nb_frames) - rate * duration) < .5),
                codec = video.codec_name, audio = audio == null ? null : audio.codec_name,
                videoStream = video.index, audioStream = audio == null ? -1 : audio.index
            };
        }
    }

    internal sealed class Library
    {
        private readonly Dictionary<string, Media> sources = new Dictionary<string, Media>();
        private readonly string registry = Path.Combine(Util.Data, "sources");
        public Library()
        {
            Directory.CreateDirectory(registry);
        }

        public static string Extension(string name)
        {
            var ext = Path.GetExtension(name).ToLowerInvariant();
            if (!Regex.IsMatch(ext, @"^\.(mp4|mov|webm|mkv|avi|m4v|mpg|mpeg|ts|mts|m2ts|flv|wmv|3gp|ogv|vob)$"))
                throw new UserError("Выберите видео в формате MP4, MOV, WebM, MKV или другом видеоформате.");
            return ext;
        }

        public Media Get(string id)
        {
            if (String.IsNullOrEmpty(id) || !Regex.IsMatch(id, @"^(?:demo-main|demo-balls|demo-banner|[0-9a-f]{32})$"))
                throw new UserError("Выберите видео.", 404);
            Media item;
            lock (sources) sources.TryGetValue(id, out item);
            if (item == null)
            {
                if (id == "demo-banner")
                {
                    item = Media.Inspect(Path.Combine(Util.Web, "media", "beecase.mp4"), "BeeCase.mp4", id);
                }
                else if (id.StartsWith("demo-"))
                {
                    bool main = id == "demo-main";
                    item = Media.Inspect(Path.Combine(Util.Web, "media", main ? "mountains.mp4" : "neon.mp4"),
                        main ? "Горизонт.mp4" : "Шарики.mp4", id);
                }
                else
                {
                    string record = Path.Combine(registry, id + ".json");
                    if (!File.Exists(record)) throw new UserError("Выберите исходное видео заново.", 404);
                    item = Util.Parse<Media>(File.ReadAllText(record, Util.Utf8));
                }
                lock (sources) sources[id] = item;
            }
            var info = new FileInfo(item.file);
            if (!info.Exists || info.Length != item.bytes || info.LastWriteTimeUtc.Ticks != item.modified)
                throw new UserError("Файл «" + item.name + "» перемещён или изменён. Выберите его заново.", 404);
            return item;
        }

        public Media Register(string file, string display)
        {
            Extension(file);
            var item = Media.Inspect(file, display, Util.Id());
            File.WriteAllText(Path.Combine(registry, item.id + ".json"), Util.Json(item), Util.Utf8);
            lock (sources) sources.Add(item.id, item);
            return item;
        }

        public Media OpenPath(string value)
        {
            string path=(value ?? "").Trim().Trim('"');
            if (path.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
            {
                Uri local;
                if (!Uri.TryCreate(path,UriKind.Absolute,out local) || !local.IsFile || local.IsUnc ||
                    local.Host.Length != 0 || local.Query.Length != 0 || local.Fragment.Length != 0)
                    throw new UserError("Вставьте локальный путь к видео, например C:\\Видео\\ролик.mp4.");
                path=local.LocalPath;
            }
            if (!Regex.IsMatch(path, @"^[A-Za-z]:[\\/]") || path.IndexOf(':',2) >= 0 ||
                path.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
                throw new UserError("Нужен полный путь к файлу на компьютере. Подойдёт и ссылка file:///.");
            try
            {
                string full = Path.GetFullPath(path);
                var drive = new DriveInfo(Path.GetPathRoot(full));
                if (drive.DriveType != DriveType.Fixed && drive.DriveType != DriveType.Removable &&
                    drive.DriveType != DriveType.CDRom && drive.DriveType != DriveType.Ram)
                    throw new UserError("Откройте видео на локальном диске.");
                Extension(full);
                if (!File.Exists(full)) throw new UserError("Файл не найден. Проверьте путь и расширение.");
                return Register(full, null);
            }
            catch (ArgumentException) { throw new UserError("Проверьте путь к видео."); }
            catch (PathTooLongException) { throw new UserError("Слишком длинный путь. Выберите видео кнопкой «Файл»."); }
            catch (UnauthorizedAccessException) { throw new UserError("Нет доступа к файлу. Откройте его кнопкой «Файл»."); }
        }

        public Media Receive(Stream input, long size, string name)
        {
            if (size <= 0) throw new UserError("Файл пуст.");
            string ext = Extension(name);
            long space = new DriveInfo(Path.GetPathRoot(Util.Data)).AvailableFreeSpace;
            if (size + 64L * 1024 * 1024 > space) throw new UserError("Мало места. Откройте видео кнопкой «Выбрать файл» без копирования.");
            string file = Path.Combine(Util.Imports, Util.Id() + ext);
            try
            {
                using (var output = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None, 256 * 1024, FileOptions.SequentialScan))
                {
                    input.CopyTo(output, 256 * 1024);
                    if (output.Length != size) throw new UserError("Копирование прервано.");
                }
                return Register(file, name);
            }
            catch { File.Delete(file); throw; }
        }
    }
}
