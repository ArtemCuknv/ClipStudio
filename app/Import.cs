using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace ClipStudio
{
    internal static class Import
    {
        public static string YoutubeId(string text)
        {
            string s = (text ?? "").Trim();
            if (!s.Contains("://")) s = "https://" + s;
            Uri uri;
            string id = "";
            if (s.Length < 4096 && Uri.TryCreate(s, UriKind.Absolute, out uri) &&
                (uri.Scheme == "http" || uri.Scheme == "https") && uri.UserInfo == "" && uri.IsDefaultPort)
            {
                var parts = uri.AbsolutePath.Trim('/').Split('/');
                if (uri.Host == "youtu.be" || uri.Host == "www.youtu.be") id = parts[0];
                if (new[] { "www.youtube.com", "youtube.com", "m.youtube.com", "music.youtube.com" }.Contains(uri.Host))
                {
                    if (parts[0] == "watch")
                        id = Regex.Match(uri.Query, @"(?:[?&])v=([^&]*)").Groups[1].Value;
                    else if (parts.Length >= 2 && new[] { "shorts", "embed", "live", "v" }.Contains(parts[0])) id = parts[1];
                }
            }
            if (!Regex.IsMatch(id, @"^[A-Za-z0-9_-]{11}$"))
                throw new UserError("Нужна ссылка на одно видео YouTube. Подойдут также youtu.be и Shorts.");
            return id;
        }

        private static string Downloads { get { return Path.Combine(Util.Data,"youtube"); } }

        // Video IDs are case-sensitive. Hex keeps different IDs in separate
        // working directories even on case-insensitive Windows volumes.
        internal static string DownloadFolder(string id, int quality)
        {
            var key = BitConverter.ToString(Util.Utf8.GetBytes(id)).Replace("-", "");
            return Path.Combine(Downloads, key + "-" + quality.ToString(Util.Inv));
        }

        private static Media Cached(string dir, Library library)
        {
            try
            {
                string index = Path.Combine(dir, "source.id");
                if (!File.Exists(index)) return null;
                string id = File.ReadAllText(index, Util.Utf8).Trim();
                return Regex.IsMatch(id, "^[a-f0-9]{32}$") ? library.Get(id) : null;
            }
            catch (UserError) { return null; }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        public static object[] Recent(Library library)
        {
            if (!Directory.Exists(Downloads)) return new object[0];
            return Directory.GetDirectories(Downloads)
                .OrderByDescending(d => File.GetLastWriteTimeUtc(Path.Combine(d,"source.id")))
                .Select(d => Cached(d, library)).Where(m => m != null).Take(12)
                .Select(m => m.Public()).ToArray();
        }

        private static string DownloadError(string text)
        {
            var s=text.ToLowerInvariant();
            if (s.Contains("confirm you") || s.Contains("login required") || s.Contains("sign in"))
                return "YouTube требует вход или подтверждение. Попробуйте позже или откройте доступный файл с компьютера.";
            if (s.Contains("private video") || s.Contains("video unavailable") || s.Contains("not available in your country"))
                return "Этот ролик недоступен для загрузки без входа. Проверьте ссылку и доступ к видео.";
            if (s.Contains("requested format is not available"))
                return "YouTube не отдал выбранный формат. Попробуйте другое качество.";
            if (s.Contains("429") || s.Contains("too many requests"))
                return "YouTube временно ограничил загрузку. Повторите попытку позже.";
            if (s.Contains("403") || s.Contains("forbidden"))
                return "YouTube отклонил запрос к видео. Повторите для обновления ссылки или выберите другое качество.";
            if (Transient(s))
                return "Сервер YouTube не ответил. Нажмите «Повторить», чтобы продолжить с сохранённой части.";
            return null;
        }

        private static bool Transient(string lower)
        {
            return lower.Contains("timed out") || lower.Contains("timeout") || lower.Contains("connection") ||
                lower.Contains("network") || lower.Contains("unexpected_eof") || lower.Contains("eof occurred") ||
                lower.Contains("remote end closed") || lower.Contains("temporarily unavailable") ||
                lower.Contains("http error 502") || lower.Contains("http error 503") || lower.Contains("http error 504");
        }

        private static string Format(int quality)
        {
            string limit = "[height<=" + quality.ToString(Util.Inv) + "]";
            string combined = "b" + limit + "[ext=mp4][protocol=https]";
            string split = "bv" + limit + "[vcodec^=avc1][protocol=https]+ba[ext=m4a][protocol=https]";
            string fallback = "bv" + limit + "[vcodec^=avc1]+ba[ext=m4a]/bv" + limit + "+ba/b" + limit;
            return (quality == 360 ? combined + "/" + split : split + "/" + combined) + "/" + fallback;
        }

        public static object Download(Job job, string youtubeId, Library library, int quality=1080)
        {
            var dir = DownloadFolder(youtubeId, quality);
            var prior = Cached(dir, library);
            if (prior != null) return prior.Public();
            Directory.CreateDirectory(dir);
            var target = Path.Combine(dir,"video");
            var nameFile = Path.Combine(dir,"title.txt");
            var title = "YouTube " + youtubeId;
            var completed = target + ".mp4";
            if (!File.Exists(completed))
            {
                if (Binaries.Ytdlp == null) throw new UserError("Не найден yt-dlp.exe. Выберите видео с компьютера.");
                bool resume = Directory.GetFiles(dir,"*.part*").Length > 0;
                job.Report(resume ? "Обновляем ссылку для докачки…" : "Получаем видео с YouTube…",0);
                var args = new List<string> {
                    "--ignore-config", "--no-plugin-dirs", "--no-remote-components", "--no-cache-dir",
                    "--no-playlist", "--no-overwrites", "--no-simulate", "--no-warnings", "--no-color", "--encoding", "utf-8",
                    "--force-ipv4", "--continue", "--http-chunk-size", "8M", "--socket-timeout", "8",
                    "--retries", "8", "--retry-sleep", "0.5", "--extractor-retries", "2",
                    "--fragment-retries", "8", "--abort-on-unavailable-fragments",
                    "--match-filters", "!is_live", "--ffmpeg-location", Path.GetDirectoryName(Binaries.FFmpeg),
                    "-f", Format(quality), "--merge-output-format", "mp4", "--remux-video", "mp4",
                    "--print", "before_dl:NAME=%(title)s", "--no-quiet", "--progress", "--newline", "--progress-delta", "0.5",
                    "--progress-template", "download:DATA=%(progress._percent_str)s|%(info.vcodec)s|%(info.acodec)s|%(progress.downloaded_bytes)s",
                    "-o", target + ".%(ext)s"
                };
                if (Binaries.Deno != null) args.AddRange(new[] { "--js-runtimes", "deno:" + Binaries.Deno });
                args.Add("https://www.youtube.com/watch?v=" + youtubeId);
                double last = 0;
                var progressGate = new object();
                Action<string> onLine = delegate(string line)
                {
                    lock (progressGate)
                    {
                        if (line.StartsWith("NAME="))
                        {
                            title = Util.SafeName(line.Substring(5),title);
                            File.WriteAllText(nameFile,title,Util.Utf8);
                        }
                        var retry = Regex.Match(line, @"Retrying \((\d+)/(\d+)\)");
                        if (retry.Success)
                            job.Report("Нет ответа. Повтор " + retry.Groups[1].Value + " из " + retry.Groups[2].Value, last);
                        if (line.Contains("Resuming download")) job.Report("Продолжаем загрузку…",last);
                        if (line.Contains("[Merger]")) job.Report("Объединяем видео и звук…",98);
                        if (!line.StartsWith("DATA=")) return;
                        var fields=line.Substring(5).Split('|');
                        if (fields.Length != 4) return;
                        bool audio=fields[1]=="none";
                        double percent;
                        if (Double.TryParse(fields[0].Trim().TrimEnd('%'),NumberStyles.Float,Util.Inv,out percent))
                            last = Math.Max(last,audio ? 90 + percent * .08 : percent * (fields[2]=="none" ? .90 : .98));
                        long bytes;
                        string size=Int64.TryParse(fields[3],out bytes) ? " · " +
                            (bytes / 1048576.0).ToString("0.#", Util.Inv).Replace('.',',') + " МБ" : "";
                        job.Report((audio ? "Загрузка звука" : "Загрузка видео") + size,last);
                    }
                };
                // A failed media endpoint may keep closing the same connection.
                // Re-extract the link after a batch of retries. Keep partial
                // streams in this directory even if the user cancels the job.
                int stalled=0;
                for (int attempt=0;;attempt++)
                {
                    job.Check();
                    bool retry=false;
                    double before=last;
                    try
                    {
                        job.Run(Binaries.Ytdlp,args,onLine,"Не удалось получить видео. Попробуйте повторить загрузку.",
                            onLine, delegate(string log) {
                                string lower=log.ToLowerInvariant();
                                retry=Transient(lower) && !lower.Contains("sign in") && !lower.Contains("too many requests") &&
                                    !lower.Contains("login required") && !lower.Contains("http error 429");
                                return DownloadError(log);
                            });
                        break;
                    }
                    catch (UserError)
                    {
                        job.Check();
                        stalled=last>before ? 0 : stalled+1;
                        if (!retry || stalled>=3 || attempt>=5) throw;
                        job.Report("Обновляем ссылку для докачки…",last);
                    }
                }
            }
            job.Check();
            if (!File.Exists(completed))
                throw new UserError("Видео недоступно для загрузки. Выберите обычный ролик, без прямой трансляции.");
            job.Report("Проверяем файл…",99);
            if (File.Exists(nameFile)) title = Util.SafeName(File.ReadAllText(nameFile,Util.Utf8),title);
            string baseName=title + " [" + youtubeId + "]";
            string file=Path.Combine(Util.Imports,baseName+".mp4");
            for (int i=2; File.Exists(file); i++) file=Path.Combine(Util.Imports,baseName+" ("+i+").mp4");
            File.Move(completed,file);
            Media item;
            try { item=library.Register(file,title+".mp4"); }
            catch
            {
                // Keep a failed final file out of the next resume attempt.
                if (File.Exists(file)) File.Move(file,Path.Combine(dir,Util.Id()+".unverified.mp4"));
                throw;
            }
            File.WriteAllText(Path.Combine(dir,"source.id"),item.id,Util.Utf8);
            return item.Public();
        }

        public static object Preview(Job job, Media m)
        {
            if (File.Exists(m.Proxy)) return m.Public();
            var temp = Path.Combine(Util.Cache, m.id + ".partial.mp4");
            if (File.Exists(temp)) File.Delete(temp);
            try
            {
                var args = new List<string> { "-protocol_whitelist", "file,pipe", "-i", m.file,
                    "-map", "0:" + m.videoStream, "-map", "0:a:0?", "-vf",
                    "fps=30,scale=960:960:force_original_aspect_ratio=decrease:force_divisible_by=2:reset_sar=1",
                    "-c:v", "libx264", "-threads", "4", "-crf", "24", "-preset", "ultrafast", "-pix_fmt", "yuv420p",
                    "-c:a", "aac", "-b:a", "128k", "-ac", "2", "-movflags", "+faststart", temp };
                job.Encode(args, m.duration, "Готовим видео для браузера…", 0, 100);
                job.Check();
                File.Move(temp, m.Proxy);
                return m.Public();
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }
}
