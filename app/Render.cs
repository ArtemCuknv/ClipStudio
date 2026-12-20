using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace ClipStudio
{
    internal sealed class Segment
    {
        public double start { get; set; }
        public double end { get; set; }
        public int number { get; set; }
        public Banner banner { get; set; }
        // Missing in legacy requests. An explicit empty track always stays blank.
        public LowerClip[] lower { get; set; }
        internal LowerClip[] Pieces;
        public TextLayer[] texts { get; set; }
        public double Length { get { return banner == null ? end - start : banner.Total; } }
    }

    internal sealed class Track
    {
        public string id { get; set; }
        public string[] more { get; set; }
        public string fit { get; set; }
        public double x { get; set; }
        public double y { get; set; }
        public int volume { get; set; }
        public Media Source;
        public void Validate(Library library, bool allowEmpty=false)
        {
            if (fit != "cover" && fit != "contain" || !(x >= 0 && x <= 1 && y >= 0 && y <= 1) || volume < 0 || volume > 100)
                throw new UserError("Проверьте параметры кадрирования и звука.");
            Source = allowEmpty && String.IsNullOrEmpty(id) ? null : library.Get(id);
        }
    }

    internal sealed partial class Render
    {
        public string title { get; set; }
        public Track top { get; set; }
        public Track bottom { get; set; }
        public string ratio { get; set; }
        public int split { get; set; }
        public int contrast { get; set; }
        public double offset { get; set; }
        public int width { get; set; }
        public int fps { get; set; }
        public Segment[] clips { get; set; }
        public Captions captions { get; set; }
        private int height, boundary;
        private static string N(double n) { return Util.Number(n); }
        private static int Even(double n) { return 2 * (int)Math.Round(n * .5, MidpointRounding.AwayFromZero); }

        public void Validate(Library library)
        {
            if (top == null || bottom == null) throw new UserError("Выберите оба видео.");
            top.Validate(library);
            bottom.Validate(library,true);
            var lowerSources = new[] {bottom.Source}.Where(m=>m!=null)
                .Concat((bottom.more ?? new string[0]).Select(library.Get)).ToArray();
            if ((width != 1080 && width != 720 && width != 540) || (fps != 30 && fps != 60))
                throw new UserError("Недопустимый формат экспорта.");
            if (ratio == "9:16") height = width * 16 / 9;
            else if (ratio == "4:5") height = Even(width * 1.25);
            else if (ratio == "1:1") height = width;
            else throw new UserError("Неизвестные пропорции кадра.");
            if (split < 25 || split > 75 || contrast < -50 || contrast > 50)
                throw new UserError("Проверьте разделение кадра и контраст.");
            boundary = Even(height * split / 100.0);
            if (captions != null) captions.Validate(top.Source.duration,width);
            if (clips == null || clips.Length == 0 || clips.Length > 500) throw new UserError("Выберите фрагменты для рендера.");
            var available = lowerSources.GroupBy(m=>m.id).ToDictionary(group=>group.Key,group=>group.First());
            double legacyOffset=offset;
            foreach (var clip in clips)
            {
                if (clip == null || !(clip.start >= 0 && clip.end - clip.start >= .09 && clip.end <= top.Source.duration + .011) ||
                    clip.number < 1 || clip.number > 9999) throw new UserError("Границы фрагмента выходят за пределы видео.");
                if (clip.banner != null) clip.banner.Validate(library, clip.end - clip.start, fps, width, height);
                clip.Pieces=clip.lower;
                if (clip.Pieces==null)
                {
                    if (!(legacyOffset>=0) || Double.IsInfinity(legacyOffset))
                        throw new UserError("Проверьте начало нижнего видео.");
                    double length=LowerClip.Length(clip);
                    clip.Pieces=LowerClip.FromFiles(lowerSources,legacyOffset,length);
                    legacyOffset+=length;
                }
                LowerClip.Validate(clip, available);
                if (clip.texts!=null)
                {
                    if (clip.texts.Length>500 || clip.texts.Any(t=>t==null)) throw new UserError("Проверьте список надписей.");
                    foreach(var text in clip.texts) text.Validate(width,clip.Length);
                }
            }
            title = Util.SafeName(title, "Мой ролик");
        }

        private string Picture(string input, int i, Track track, int h, double duration, string label = null, long frames = 0)
        {
            var m = track.Source;
            bool fill = track.fit == "cover";
            double scale = fill ? Math.Max(width / (double)m.width, h / (double)m.height)
                                : Math.Min(width / (double)m.width, h / (double)m.height);
            int sw = Math.Max(2, Even(m.width * scale)), sh = Math.Max(2, Even(m.height * scale));
            if (sw > 16384 || sh > 16384) throw new UserError("Слишком вытянутый исходник. Выберите «Вписать».");
            var filters = new List<string> {
                "setpts=PTS-STARTPTS", "fps=" + fps, "scale=" + sw + ":" + sh + ":flags=bicubic", "setsar=1"
            };
            if (fill)
                filters.Add("crop=" + width + ":" + h + ":" + Even((sw - width) * track.x) + ":" + Even((sh - h) * track.y));
            else
                filters.Add("pad=" + width + ":" + h + ":(ow-iw)/2:(oh-ih)/2:black");
            if (i == 0 && contrast != 0)
            {
                string expr = "(val-127.5)*" + N(1 + contrast / 100.0) + "+127.5";
                filters.Add("format=gbrp");
                filters.Add("lutrgb=r=" + expr + ":g=" + expr + ":b=" + expr);
            }
            filters.Add("format=yuv420p");
            filters.Add("tpad=stop_mode=clone:stop_duration=" + N(duration));
            filters.Add(frames>0 ? "trim=end_frame="+frames : "trim=duration=" + N(duration));
            return input + String.Join(",", filters) + (label ?? ("[v" + i + "]"));
        }

        private List<string> Command(Segment clip, string target, string subtitles, Job job, double progress, double span, out double prepared)
        {
            var banner = clip.banner;
            double length = banner == null ? clip.Length : banner.Main;
            double lowerLength = banner != null && !banner.pauseBottom ? clip.Length : length;
            var args = new List<string> { "-protocol_whitelist", "file,pipe", "-ss", N(clip.start),
                "-t", N(length+.25), "-i", top.Source.file };
            var filters = new List<string>();
            filters.Add(Picture("[0:" + top.Source.videoStream + "]", 0, top, boundary, length));
            bool sequenceAudio = bottom.volume>0 && clip.Pieces.Any(p=>p.Source.audioStream>=0);
            int bannerIndex=Sequence(args,filters,clip.Pieces,lowerLength,sequenceAudio,job,progress,span,out prepared);
            if (banner != null) args.AddRange(new[] { "-protocol_whitelist", "file,pipe", "-i", banner.Source.file });
            if (banner != null) banner.Video(filters, bannerIndex);
            else filters.Add("[v0][v1]vstack=inputs=2:shortest=1[out]");
            var audio = new List<string>();
            var tracks = new[] { top, bottom };
            for (int i = 0; i < tracks.Length; i++)
            {
                var t = tracks[i];
                if (t.volume <= 0 || (i==1 ? !sequenceAudio : t.Source.audioStream < 0)) continue;
                string tag = "[a" + i + "]";
                double soundLength = i == 0 ? length : lowerLength;
                string stream = i==1 ? "[lowerSound]" : "[0:" + t.Source.audioStream + "]";
                filters.Add(stream + "aresample=48000:async=1:first_pts=0," +
                    "aformat=sample_fmts=fltp:channel_layouts=stereo,volume=" + N(t.volume / 100.0) +
                    ",apad,atrim=end_sample=" + (long)Math.Round(soundLength * 48000) + tag);
                audio.Add(i == 1 && banner != null && !banner.pauseBottom ? banner.SkipBottomAudio(filters, tag) : tag);
            }
            string mix = audio.FirstOrDefault();
            if (audio.Count == 2)
            {
                mix = "[mix]";
                filters.Add(audio[0] + audio[1] + "amix=inputs=2:duration=first:normalize=0,alimiter=limit=0.97:level=0:latency=1" + mix);
            }
            if (banner != null) mix = banner.Audio(filters, bannerIndex, mix);
            if (subtitles!=null) filters.Add("[out]ass=filename="+subtitles+"[captioned]");
            args.AddRange(new[] { "-filter_complex_threads", "3", "-filter_complex", String.Join(";", filters), "-map", subtitles==null?"[out]":"[captioned]" });
            if (mix != null) args.AddRange(new[] { "-map", mix, "-c:a", "aac", "-b:a", "192k" });
            else args.Add("-an");
            args.AddRange(new[] { "-map_metadata", "-1", "-c:v", "libx264", "-pix_fmt", "yuv420p", "-preset", "veryfast",
                "-crf", "18", "-threads", "4", "-t", N(clip.Length), "-movflags", "+faststart", target });
            return args;
        }

        public object Execute(Job job)
        {
            try { return ExecuteParts(job); }
            finally { CleanSequence(); }
        }

        private object ExecuteParts(Job job)
        {
            double total = clips.Sum(c => c.Length), finished = 0;
            for (int i = 0; i < clips.Length; i++)
            {
                job.Check();
                Segment clip = clips[i];
                string file = title + " — " + clip.number.ToString("00", Util.Inv);
                string temp = Path.Combine(Util.Exports, "." + Util.Id() + ".partial.mp4");
                string subtitles = null;
                double length = clip.Length;
                try
                {
                    var track=captions;
                    if (track==null && clip.texts!=null && clip.texts.Length>0)
                        track=new Captions { lines=new CaptionLine[0], color="#ffffff" };
                    var script=track==null?null:track.Script(clip,width,height,fps);
                    if (script!=null)
                    {
                        subtitles=Util.Id()+".ass";
                        File.WriteAllText(Path.Combine(Util.Data,subtitles),script,Util.Utf8);
                    }
                    double start=100*finished/total, span=100*length/total, prepared;
                    var command=Command(clip,temp,subtitles,job,start,span,out prepared);
                    job.Encode(command, length, "Рендер " + (i + 1) + " из " + clips.Length,
                        start+prepared, span-prepared);
                    job.Check();
                    var check = Media.Inspect(temp, null, Util.Id());
                    if (Math.Abs(check.duration - length) > .12 || check.width != width || check.height != height)
                        throw new UserError("Не удалось записать фрагмент целиком. Проверьте длительность исходников.");
                    job.Check();
                    string name = file + ".mp4";
                    for (int n = 2; File.Exists(Path.Combine(Util.Exports, name)); n++) name = file + " (" + n + ").mp4";
                    File.Move(temp, Path.Combine(Util.Exports, name));
                    job.AddFile(name);
                    finished += length;
                }
                finally
                {
                    if (File.Exists(temp)) File.Delete(temp);
                    if (subtitles!=null) File.Delete(Path.Combine(Util.Data,subtitles));
                }
            }
            return null;
        }
    }
}
