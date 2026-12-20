using System;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace ClipStudio
{
    internal sealed class CaptionWord
    {
        public string text { get; set; }
        public double at { get; set; }
        public string color { get; set; }
        public bool highlight { get; set; }
    }

    internal sealed class CaptionLine
    {
        public double start { get; set; }
        public double end { get; set; }
        public CaptionWord[] words { get; set; }
        public int breakAt { get; set; }
        public double font { get; set; }
    }

    internal sealed class TextLayer
    {
        public double start { get; set; }
        public double end { get; set; }
        public double x { get; set; }
        public double y { get; set; }
        public double font { get; set; }
        public string color { get; set; }
        public string[] rows { get; set; }
        public string[] colors { get; set; }
        public bool outline { get; set; }
        public void Validate(int width, double length)
        {
            if (!(start>=0 && end>start && end<=length+.1 && x>=0 && x<=100 && y>=0 && y<=100 &&
                font>0 && font<=width*.25) || !Regex.IsMatch(color??"","^#[0-9A-Fa-f]{6}$") ||
                rows==null || rows.Length<1 || rows.Length>50 || rows.Any(s=>s==null||s.Length>500) ||
                colors!=null && (colors.Length>500 || colors.Any(c=>!Captions.OptionalColor(c))))
                throw new UserError("Проверьте размер, текст и время надписи.");
        }
    }

    // Times stay in the top source's clock. Inserting a banner creates a gap
    // in the ASS events without changing any saved source timestamps.
    internal sealed class Captions
    {
        public string color { get; set; }
        public string baseColor { get; set; }
        public double y { get; set; }
        public CaptionLine[] lines { get; set; }
        public static bool OptionalColor(string css)
        {
            return css==null || Regex.IsMatch(css, @"\A#[0-9A-Fa-f]{6}\z");
        }
        public void Validate(double duration, int width)
        {
            if (!(y>=5 && y<=95) || color==null || !OptionalColor(color) || !OptionalColor(baseColor) ||
                lines==null || lines.Length>100000) throw new UserError("Проверьте оформление субтитров.");
            double last=0;
            foreach (var line in lines)
            {
                if (line==null || !(line.start>=last-.001 && line.start>=0 && line.end>line.start &&
                    line.end<=duration+.02 && line.font>0 && line.font<=width*.15) || line.words==null ||
                    line.words.Length<1 || line.words.Length>120 || line.breakAt<0 || line.breakAt>=line.words.Length)
                    throw new UserError("Проверьте время и длину фраз. Субтитры не должны пересекаться.");
                double prev=line.start;
                foreach (var word in line.words)
                {
                    if (word==null || String.IsNullOrWhiteSpace(word.text) || word.text.Length>400 || !OptionalColor(word.color) ||
                        !(word.at>=prev-.001 && word.at<=line.end+.001))
                        throw new UserError("Проверьте текст субтитров и время слов.");
                    prev=word.at;
                }
                last=line.end;
            }
        }

        private static string Time(double sec, int fps)
        {
            // ASS stores hundredths of a second. Choose a timestamp after the
            // preceding frame but no later than the intended output frame.
            long frame=(long)Math.Ceiling(Math.Max(0,sec)*fps-.00051);
            long t=frame*100/fps;
            return String.Format(Util.Inv,"{0}:{1:00}:{2:00}.{3:00}",t/360000,(t/6000)%60,(t/100)%60,t%100);
        }

        private static string Safe(string s)
        {
            // Dialogue text is never interpreted as an ASS tag or newline.
            return Regex.Replace(s,@"[\x00-\x1f]+"," ").Replace(@"\","\\\u2060").Replace("{","｛").Replace("}","｝");
        }
        private static void Event(StringBuilder text, int fps, double from, double until, string phrase, int layer=0)
        {
            if (until<=from) return;
            string a=Time(from,fps), b=Time(until,fps);
            if (a==b) return;
            text.Append("Dialogue: ").Append(layer).Append(',').Append(a).Append(',').Append(b).Append(",Sub,,0,0,0,,").AppendLine(phrase);
        }

        private static string Ink(string rgb)
        {
            return @"{\1c&H"+rgb.Substring(5,2)+rgb.Substring(3,2)+rgb.Substring(1,2)+"&}";
        }
        private static string ColoredText(TextLayer t)
        {
            int i=0;
            return String.Join(@"\N",t.rows.Select(s=>Regex.Replace(s,@"\S+",delegate(Match m) {
                string custom=t.colors!=null && i<t.colors.Length ? t.colors[i] : null;
                i++;
                return Ink(custom??t.color)+Safe(m.Value);
            })));
        }
        public string Script(Segment part, int width, int height, int fps)
        {
            var events=new StringBuilder();
            double pause=part.banner==null?Double.PositiveInfinity:part.banner.PauseAt;
            double gap=part.banner==null?0:part.banner.AddedTime;
            foreach (var line in lines)
            {
                if (line.end<=part.start) continue;
                if (line.start>=part.end) break;
                double padding=line.font*(line.breakAt>0?1.22:.65);
                double center=Math.Max(padding,Math.Min(height-padding,height*y/100));
                string position=@"{\an5\q2\pos("+width/2+","+Util.Number(center)+@")";
                string prefix=position+@"\fs"+Util.Number(line.font*1.12)+@"\bord"+Util.Number(Math.Max(1,line.font*.072))+
                    @"\shad"+Util.Number(line.font*.038)+"}";
                var words=line.words;
                for (int i=0;i<words.Length;i++)
                {
                    double start=Math.Max(part.start,i==0?line.start:words[i].at)-part.start;
                    double end=Math.Min(part.end,i+1<words.Length?words[i+1].at:line.end)-part.start;
                    if (end<=start) continue;
                    var row=new StringBuilder(prefix);
                    for (int j=0;j<words.Length;j++)
                    {
                        if (j>0) row.Append(line.breakAt==j?@"\N":" ");
                        string ink=i==j && (words[j].color==null || words[j].highlight) ?
                            color : words[j].color??baseColor??"#ffffff";
                        row.Append(Ink(ink));
                        row.Append(Safe(words[j].text));
                    }
                    var phrase=row.ToString();
                    Event(events,fps,start,Math.Min(pause,end),phrase);
                    if (end>pause) Event(events,fps,Math.Max(pause,start)+gap,end+gap,phrase);
                }
            }
            if (part.texts!=null)
            {
                for(int i=0;i<part.texts.Length;i++)
                {
                    var t=part.texts[i];
                    string prefix=@"{\an5\q2\pos("+Util.Number(width*t.x/100)+","+Util.Number(height*t.y/100)+
                        @")\fs"+Util.Number(t.font*1.12)+@"\bord"+Util.Number(t.outline?Math.Max(1,t.font*.072):0)+
                        @"\shad"+Util.Number(t.outline?t.font*.038:0)+"}";
                    Event(events,fps,t.start,Math.Min(t.end,part.Length),prefix+ColoredText(t),i+1);
                }
            }
            if (events.Length==0) return null;
            return "[Script Info]\r\nScriptType: v4.00+\r\nPlayResX: "+width+"\r\nPlayResY: "+height+
                "\r\nWrapStyle: 2\r\nScaledBorderAndShadow: yes\r\nYCbCr Matrix: TV.709\r\n\r\n[V4+ Styles]\r\n"+
                "Format: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding\r\n"+
                "Style: Sub,Arial,60,&H00FFFFFF,&H00FFFFFF,&H0009090B,&H65000000,-1,0,0,0,100,100,0,0,1,4,2,5,0,0,0,1\r\n\r\n"+
                "[Events]\r\nFormat: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text\r\n"+events;
        }
    }
}
