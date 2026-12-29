using System;
using System.Collections.Generic;

namespace ClipStudio
{
    internal sealed class BannerBox
    {
        public int x { get; set; }
        public int y { get; set; }
        public int width { get; set; }
        public int height { get; set; }
    }

    // One insertion is attached to a clip. Its time is relative to that clip,
    // while the rectangle is measured in pixels of the selected output.
    internal sealed class Banner
    {
        public Banner() { pauseBottom = true; }

        public string id { get; set; }
        public double at { get; set; }
        public int volume { get; set; }
        public bool pauseBottom { get; set; }
        public BannerBox box { get; set; }
        public Media Source;
        private int rate;
        private long before, frames, extra;
        private long Samples(long n) { return n * (48000 / rate); }
        public double Main { get { return frames / (double)rate; } }
        public double Total { get { return (frames + extra) / (double)rate; } }
        public double PauseAt { get { return before / (double)rate; } }
        public double AddedTime { get { return extra / (double)rate; } }

        public void Validate(Library library, double length, int fps, int width, int height)
        {
            if (!(at >= 0 && at <= length + .00001) || volume < 0 || volume > 100)
                throw new UserError("Проверьте время вставки и громкость баннера.");
            if (box == null || box.width < 2 || box.width > width || box.height < 2 || box.height > height ||
                box.x < 0 || box.x > width - box.width || box.y < 0 || box.y > height - box.height)
                throw new UserError("Баннер выходит за границы кадра. Проверьте размер и положение.");
            try { Source = library.Get(id); }
            catch (UserError e) { throw new UserError("Не удалось открыть баннер. " + e.Message); }
            rate = fps;
            frames = Math.Max(1L, (long)Math.Round(length * rate, MidpointRounding.AwayFromZero));
            before = Math.Min(frames, (long)Math.Round(at * rate, MidpointRounding.AwayFromZero));
            extra = Math.Max(1L, (long)Math.Round(Source.duration * rate, MidpointRounding.AwayFromZero));
            if (extra > Int32.MaxValue) throw new UserError("Видеофайл баннера слишком длинный.");
        }

        // All picture streams have already passed through fps. Loop one frame
        // only, so memory usage stays independent of the duration of a pause.
        private string Freeze(List<string> filters, int track)
        {
            string tag = "[held" + track + "]";
            // The loop filter starts counting input frames at 1.
            filters.Add("[v" + track + "]loop=loop=" + extra + ":size=1:start=" + Math.Min(before+1,frames) +
                ",settb=1/" + rate + ",setpts=N,trim=end_frame=" + (frames+extra) + tag);
            return tag;
        }

        public void Video(List<string> filters, int index, bool soloCanvas = false)
        {
            string top = Freeze(filters, 0);
            if (soloCanvas) filters.Add(top + "null,settb=1/" + rate + ",setpts=N[canvas]");
            else
            {
                string bottom = pauseBottom ? Freeze(filters, 1) : "[v1]";
                filters.Add(top + bottom + "vstack=inputs=2:shortest=1,settb=1/" + rate + ",setpts=N[canvas]");
            }
            // 4:2:0 overlay rounds its coordinates down to even numbers. Move
            // the missing pixel into a transparent margin on the insert alone.
            int dx = box.x % 2, dy = box.y % 2;
            string format = dx==0 && dy==0 ? "format=yuv420p" :
                "format=yuva444p,pad=" + (box.width+dx) + ":" + (box.height+dy) + ":" +
                dx + ":" + dy + ":color=black@0,format=yuva420p";
            filters.Add("[" + index + ":" + Source.videoStream + "]setpts=PTS-STARTPTS,fps=" + rate +
                ",scale=" + box.width + ":" + box.height + ":flags=lanczos,setsar=1," + format + "," +
                "tpad=stop_mode=clone:stop=" + extra + ",trim=end_frame=" + extra +
                ",settb=1/" + rate + ",setpts=N+" + before + "[spot]");
            filters.Add("[canvas][spot]overlay=x=" + (box.x-dx) + ":y=" + (box.y-dy) +
                ":eof_action=pass:repeatlast=0:enable='between(n," + before + "," + (before+extra-1) + ")'[out]");
        }

        // Keep the samples before and after the given interval. If an insert
        // is supplied, play it between them. Zero-length parts are omitted so
        // a pause can also be the first or the last thing in the export.
        private string Splice(List<string> filters, string input, string name, long from, long to,
            long total, string insert)
        {
            var parts = new List<string>();
            string head = input, tail = input;
            if (from > 0 && to < total)
            {
                head = "[" + name + "h]";
                tail = "[" + name + "t]";
                filters.Add(input + "asplit=2" + head + tail);
            }
            if (from > 0)
            {
                string tag = "[" + name + "pre]";
                filters.Add(head + "atrim=end_sample=" + from + ",asetpts=N/SR/TB" + tag);
                parts.Add(tag);
            }
            if (insert != null) parts.Add(insert);
            if (to < total)
            {
                string tag = "[" + name + "post]";
                filters.Add(tail + "atrim=start_sample=" + to + ":end_sample=" + total + ",asetpts=N/SR/TB" + tag);
                parts.Add(tag);
            }
            if (parts.Count == 1) return parts[0];
            string result = "[" + name + "]";
            filters.Add(String.Join("",parts) + "concat=n=" + parts.Count + ":v=0:a=1,asetpts=N/SR/TB" + result);
            return result;
        }

        public string SkipBottomAudio(List<string> filters, string input)
        {
            return Splice(filters,input,"lower",Samples(before),Samples(before+extra),Samples(frames+extra),null);
        }

        public string Audio(List<string> filters, int index, string mix)
        {
            bool audible = volume > 0 && Source.audioStream >= 0;
            if (!audible && mix == null) return null;
            const string silent = "anullsrc=r=48000:cl=stereo,aformat=sample_fmts=fltp";
            if (mix == null)
            {
                mix = "[quiet]";
                filters.Add(silent + ",atrim=end_sample=" + Samples(frames) + mix);
            }
            string sound = audible ? "[" + index + ":" + Source.audioStream + "]aresample=48000:async=1:first_pts=0," +
                "aformat=sample_fmts=fltp:channel_layouts=stereo,volume=" + Util.Number(volume/100.0) + ",apad" : silent;
            filters.Add(sound + ",atrim=end_sample=" + Samples(extra) + ",asetpts=N/SR/TB[spotSound]");
            return Splice(filters, mix, "sound", Samples(before), Samples(before), Samples(frames), "[spotSound]");
        }
    }
}
