using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace ClipStudio
{
    internal sealed class Server : IDisposable
    {
        private readonly HttpListener listener = new HttpListener();
        private readonly string key = Util.Id();
        private readonly Library library = new Library();
        private readonly RingsGenerator generator;
        public readonly Jobs Jobs = new Jobs();
        public string Origin { get; private set; }
        public string Address { get { return Origin + "/"; } }
        private sealed class Parameter
        {
            public string id { get; set; }
            public string url { get; set; }
            public string path { get; set; }
            public int quality { get; set; }
        }

        public Server() { generator = new RingsGenerator(library); }

        public void Start(int port)
        {
            Origin = "http://127.0.0.1:" + port;
            listener.Prefixes.Add(Address);
            listener.IgnoreWriteExceptions = false;
            listener.Start();
            var loop = new Thread(delegate()
            {
                while (listener.IsListening)
                {
                    try
                    {
                        var ctx = listener.GetContext();
                        ThreadPool.QueueUserWorkItem(delegate { Handle(ctx); });
                    }
                    catch (ObjectDisposedException) { return; }
                    catch (HttpListenerException) { return; }
                }
            });
            loop.IsBackground = true;
            loop.Start();
        }
        public void Dispose()
        {
            listener.Close();
            var job = Jobs.Current;
            if (job != null && job.Running) job.StopAndWait();
        }

        private static void Json(HttpListenerResponse res, object value, int status = 200)
        {
            var bytes = Util.Utf8.GetBytes(Util.Json(value));
            res.StatusCode = status;
            res.ContentType = "application/json; charset=utf-8";
            res.ContentLength64 = bytes.Length;
            res.OutputStream.Write(bytes, 0, bytes.Length);
        }
        private static string Mime(string path)
        {
            switch (Path.GetExtension(path).ToLowerInvariant())
            {
                case ".html": return "text/html; charset=utf-8";
                case ".js": return "text/javascript; charset=utf-8";
                case ".css": return "text/css; charset=utf-8";
                case ".svg": return "image/svg+xml";
                case ".ico": return "image/x-icon";
                case ".woff2": return "font/woff2";
                case ".webm": return "video/webm";
                case ".ogg": case ".ogv": return "video/ogg";
                case ".mkv": return "video/x-matroska";
                case ".mov": return "video/quicktime";
                default: return "video/mp4";
            }
        }

        // Range reads let the browser seek a multi-gigabyte source without loading it into memory.
        private static void SendFile(HttpListenerContext ctx, string path)
        {
            if (!File.Exists(path)) throw new UserError("Файл не найден.", 404);
            var res = ctx.Response;
            res.ContentType = Mime(path);
            res.Headers["Accept-Ranges"] = "bytes";
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 65536))
            {
                long size = stream.Length, first = 0, last = size - 1;
                string range = ctx.Request.Headers["Range"];
                if (!String.IsNullOrEmpty(range))
                {
                    var m = Regex.Match(range, @"^bytes=(\d*)-(\d*)$");
                    bool ok = m.Success;
                    if (m.Groups[1].Length > 0)
                    {
                        ok &= Int64.TryParse(m.Groups[1].Value, out first);
                        if (m.Groups[2].Length > 0) ok &= Int64.TryParse(m.Groups[2].Value, out last);
                        last = Math.Min(last, size - 1);
                    }
                    else
                    {
                        long suffix;
                        ok &= Int64.TryParse(m.Groups[2].Value, out suffix);
                        first = Math.Max(0, size - suffix);
                    }
                    if (!ok || first > last || first >= size)
                    {
                        res.StatusCode = 416;
                        res.Headers["Content-Range"] = "bytes */" + size;
                        res.ContentLength64 = 0; return;
                    }
                    res.StatusCode = 206;
                    res.Headers["Content-Range"] = "bytes " + first + "-" + last + "/" + size;
                }
                long left = last - first + 1;
                res.ContentLength64 = left;
                if (ctx.Request.HttpMethod == "HEAD") return;
                stream.Position = first;
                var buffer = new byte[65536];
                while (left > 0)
                {
                    int n = stream.Read(buffer, 0, (int)Math.Min(buffer.Length, left));
                    if (n <= 0) break;
                    res.OutputStream.Write(buffer, 0, n);
                    left -= n;
                }
            }
        }
        private object Post(HttpListenerRequest req, string path)
        {
            if (req.Headers["X-Clip-Key"] != key) throw new UserError("Обновите страницу для подключения к редактору.", 403);
            if (path == "/api/drop")
            {
                string name = Uri.UnescapeDataString(req.Headers["X-File-Name"] ?? "");
                if (String.IsNullOrEmpty(name) || Path.GetFileName(name) != name) throw new UserError("Проверьте имя файла.");
                return library.Receive(req.InputStream, req.ContentLength64, name).Public();
            }
            long limit=path=="/api/render" ? 16L*1024*1024 : 256L*1024;
            if (req.ContentLength64 < 0 || req.ContentLength64 > limit) throw new UserError("Слишком большой запрос.");
            string json;
            using (var reader = new StreamReader(req.InputStream, Util.Utf8)) json = reader.ReadToEnd();
            if (path == "/api/render")
            {
                var render = Util.Parse<Render>(json);
                render.Validate(library);
                return Jobs.Submit("render", render.Execute);
            }
            if (path == "/api/speech")
            {
                var speech=Util.Parse<Speech>(json);
                if (speech==null) throw new UserError("Выберите видео для распознавания.");
                speech.Validate(library);
                return Jobs.Submit("speech",speech.Execute);
            }
            if (path == "/api/generate")
            {
                var request = Util.Parse<GenerateRequest>(json);
                return Jobs.Submit("generate", job => generator.Execute(job, request));
            }
            var p = Util.Parse<Parameter>(json) ?? new Parameter();
            switch (path)
            {
                case "/api/info": return library.Get(p.id).Public();
                case "/api/path": return library.OpenPath(p.path).Public();
                case "/api/pick": throw new UserError("Обновите вкладку через Ctrl+F5, чтобы выбрать файл в браузере.");
                case "/api/preview":
                    var media = library.Get(p.id);
                    return Jobs.Submit("preview", job => Import.Preview(job, media));
                case "/api/youtube":
                    var id = Import.YoutubeId(p.url);
                    int quality = p.quality == 720 || p.quality == 360 ? p.quality : 1080;
                    return Jobs.Submit("youtube", job => Import.Download(job, id, library, quality));
                case "/api/cancel": return Jobs.Find(p.id, true);
                case "/api/folder": Program.OpenFolder(); return new { ok = true };
                default: throw new UserError("Неизвестный запрос.", 404);
            }
        }
        private void Route(HttpListenerContext ctx)
        {
            var req = ctx.Request;
            var res = ctx.Response;
            res.Headers["Cache-Control"] = "no-store";
            res.Headers["X-Content-Type-Options"] = "nosniff";
            res.Headers["Referrer-Policy"] = "no-referrer";
            res.Headers["Cross-Origin-Resource-Policy"] = "same-origin";
            res.Headers["X-Frame-Options"] = "DENY";
            res.Headers["Content-Security-Policy"] = "default-src 'self'; connect-src 'self'; img-src 'self' data: blob:; media-src 'self' blob:; style-src 'self' 'unsafe-inline'; object-src 'none'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'";
            string origin = req.Headers["Origin"];
            var path = Uri.UnescapeDataString(req.Url.AbsolutePath);
            bool entry = req.HttpMethod == "GET" && (path == "/" || path == "/index.html") &&
                req.Headers["Sec-Fetch-Mode"] == "navigate";
            if (!IPAddress.IsLoopback(req.RemoteEndPoint.Address) || "http://" + req.UserHostName != Origin ||
                (!entry && ((!String.IsNullOrEmpty(origin) && origin != Origin) || req.Headers["Sec-Fetch-Site"] == "cross-site")))
                throw new UserError("Разрешён только локальный доступ.", 403);
            if (req.HttpMethod == "POST") { Json(res, Post(req, path)); return; }
            if (req.HttpMethod != "GET" && req.HttpMethod != "HEAD") throw new UserError("Метод недоступен.", 405);
            if (path == "/api/session")
            {
                var job = Jobs.Current;
                Json(res, new { key, youtube = Binaries.Ytdlp != null, speech=Speech.Available, generate=true, manualLower=true, emptyLower=true,
                    folder = Util.Exports, job = job != null && job.Running ? job.Snapshot() : null });
                return;
            }
            if (path.StartsWith("/api/job/")) { Json(res, Jobs.Find(path.Substring(9), false)); return; }
            if (path == "/api/downloads") { Json(res, Import.Recent(library)); return; }
            if (path.StartsWith("/media/"))
            {
                var parts = path.Split('/');
                var item = library.Get(parts[2]);
                SendFile(ctx, parts.Length == 4 && parts[3] == "preview" ? item.Proxy : item.file);
                return;
            }
            if (path.StartsWith("/export/"))
            {
                var name = path.Substring(8);
                if (name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && name.EndsWith(".mp4") && !name.StartsWith("."))
                {
                    SendFile(ctx, Path.Combine(Util.Exports, name)); return;
                }
            }
            if (path == "/") path = "/index.html";
            if (Regex.IsMatch(path, @"^/[A-Za-z0-9_-]+\.(js|html|css|woff2|svg|ico)$"))
            {
                SendFile(ctx, Path.Combine(Util.Web, path.Substring(1))); return;
            }
            throw new UserError("Страница не найдена.", 404);
        }

        private void Handle(HttpListenerContext ctx)
        {
            try { Route(ctx); }
            catch (HttpListenerException) { } // A seek or closing a tab aborts the previous range request.
            catch (ObjectDisposedException) { }
            catch (Exception ex)
            {
                try
                {
                    var user = ex as UserError;
                    if (user != null) Json(ctx.Response, new { error = user.Message }, user.Status);
                    else
                    {
                        Util.Log(ex.ToString());
                        Json(ctx.Response, new { error = "Не удалось выполнить операцию. Проверьте файл и место на диске." }, 500);
                    }
                }
                catch { }
            }
            finally { try { ctx.Response.Close(); } catch { } }
        }
    }
}
