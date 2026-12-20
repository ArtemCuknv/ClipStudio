using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace ClipStudio
{
    internal sealed class UserError : Exception
    {
        public readonly int Status;
        public UserError(string message, int status = 400) : base(message) { Status = status; }
    }

    internal static class Util
    {
        public static readonly string Root = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ".."));
        public static readonly string Web = Path.Combine(Root, "web");
        public static readonly string Data = Path.Combine(Root, "data");
        public static readonly string Imports = Path.Combine(Data, "imports");
        public static readonly string Cache = Path.Combine(Data, "preview");
        public static readonly string Exports = Path.Combine(Root, "exports");
        public static readonly Encoding Utf8 = new UTF8Encoding(false);
        public static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        public static string Number(double n) { return n.ToString("0.######", Inv); }
        public static string Id() { return Guid.NewGuid().ToString("N"); }
        public static string Json(object o) { return new JavaScriptSerializer { MaxJsonLength=32*1024*1024 }.Serialize(o); }
        public static T Parse<T>(string text) { return new JavaScriptSerializer { RecursionLimit = 32, MaxJsonLength=32*1024*1024 }.Deserialize<T>(text); }
        private static readonly object logLock = new object();
        public static void Log(string message)
        {
            try
            {
                lock (logLock)
                {
                    var path = Path.Combine(Data, "studio.log");
                    if (File.Exists(path) && new FileInfo(path).Length > 1024 * 1024)
                        File.WriteAllText(path, "", Utf8);
                    File.AppendAllText(path, DateTime.Now.ToString("s") + " " + message + Environment.NewLine, Utf8);
                }
            }
            catch { }
        }

        public static string SafeName(string value, string fallback)
        {
            string s = (value ?? "").Trim();
            foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
            s = Regex.Replace(s, @"\s+", " ");
            if (s.Length > 90) s = s.Substring(0, 90);
            s = s.Trim(' ', '.', '_');
            if (s.Length == 0 || Regex.IsMatch(s, @"^(?:CON|PRN|AUX|NUL|COM\d|LPT\d)(\.|$)", RegexOptions.IgnoreCase)) return fallback;
            return s;
        }

        // Quote individual Windows argv entries. No command interpreter is used.
        public static string Quote(string s)
        {
            var sb = new StringBuilder("\"");
            int slashes = 0;
            foreach (char c in s)
            {
                if (c == '\\') { slashes++; continue; }
                if (c == '"') sb.Append('\\', slashes * 2 + 1);
                else sb.Append('\\', slashes);
                slashes = 0;
                sb.Append(c);
            }
            sb.Append('\\', slashes * 2);
            return sb.Append('"').ToString();
        }

        public static string FindTool(string name, params string[] packages)
        {
            var exe = name + ".exe";
            var dirs = new List<string> { Path.Combine(Root, "tools") };
            string winget = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WinGet");
            var packagesDir = Path.Combine(winget, "Packages");
            if (Directory.Exists(packagesDir))
            {
                foreach (string prefix in packages)
                    foreach (string dir in Directory.GetDirectories(packagesDir, prefix + "_*"))
                    {
                        dirs.Add(dir);
                        dirs.Add(Path.Combine(dir, "bin"));
                        foreach (var sub in Directory.GetDirectories(dir).OrderByDescending(x => x)) dirs.Add(Path.Combine(sub, "bin"));
                    }
            }
            dirs.Add(Path.Combine(winget, "Links"));
            dirs.AddRange((Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'));
            foreach (string dir in dirs)
            {
                try
                {
                    string d = dir.Trim(' ', '"');
                    if (!Path.IsPathRooted(d) || d.StartsWith(@"\\")) continue;
                    string path = Path.Combine(d, exe);
                    if (File.Exists(path)) return path;
                }
                catch (ArgumentException) { }
            }
            return null;
        }
    }

    internal static class Binaries
    {
        public static readonly string FFmpeg = Util.FindTool("ffmpeg", "Gyan.FFmpeg", "Gyan.FFmpeg.Essentials", "yt-dlp.FFmpeg");
        public static readonly string FFprobe = Util.FindTool("ffprobe", "Gyan.FFmpeg", "Gyan.FFmpeg.Essentials", "yt-dlp.FFmpeg");
        public static readonly string Ytdlp = Util.FindTool("yt-dlp", "yt-dlp.yt-dlp");
        public static readonly string Deno = Util.FindTool("deno", "DenoLand.Deno");

        public static ProcessStartInfo Command(string file, IEnumerable<string> args)
        {
            return new ProcessStartInfo
            {
                FileName = file, Arguments = String.Join(" ", args.Select(Util.Quote)),
                WorkingDirectory = Util.Data, UseShellExecute = false, CreateNoWindow = true,
                StandardOutputEncoding = Util.Utf8, StandardErrorEncoding = Util.Utf8,
                RedirectStandardOutput = true, RedirectStandardError = true
            };
        }

        public static string Probe(string path)
        {
            var args = new [] { "-v", "error", "-protocol_whitelist", "file,pipe", "-show_entries",
                "stream=index,codec_type,codec_name,width,height,duration,sample_aspect_ratio,avg_frame_rate,r_frame_rate,nb_frames:stream_disposition=attached_pic:stream_side_data=rotation:format=duration",
                "-of", "json", "-i", path };
            using (var p = new Process { StartInfo = Command(FFprobe, args) })
            {
                p.Start();
                var stdout = p.StandardOutput.ReadToEndAsync();
                var stderr = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(30000))
                {
                    try { p.Kill(); } catch { }
                    throw new UserError("Файл слишком долго открывается. Проверьте, что он доступен на диске.");
                }
                if (p.ExitCode != 0)
                {
                    Util.Log("ffprobe " + stderr.Result);
                    throw new UserError("Не удалось прочитать видео. Попробуйте другой файл.");
                }
                return stdout.Result;
            }
        }
    }
}
