using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace ClipStudio
{
    internal sealed class LowerClip
    {
        public string id { get; set; }
        public double at { get; set; }
        public double offset { get; set; }
        public double duration { get; set; }
        public Media Source;

        internal static double Length(Segment clip)
        {
            return clip.end-clip.start+(clip.banner!=null && !clip.banner.pauseBottom ? clip.banner.Source.duration : 0);
        }

        // Old clients sent source IDs instead of edits. Read those files once
        // across the batch and leave the rest of the lower track empty.
        internal static LowerClip[] FromFiles(Media[] sources,double offset,double length)
        {
            var pieces=new List<LowerClip>();
            double at=0;
            foreach (var source in sources)
            {
                if (at>=length-.000001) break;
                if (offset>=source.duration-.000001)
                {
                    offset=Math.Max(0,offset-source.duration);
                    continue;
                }
                double duration=Math.Min(source.duration-offset,length-at);
                pieces.Add(new LowerClip {id=source.id,at=at,offset=offset,duration=duration});
                at+=duration;
                offset=0;
            }
            return pieces.ToArray();
        }

        public static void Validate(Segment clip, Dictionary<string, Media> available)
        {
            double length=Length(clip), previous=0;
            if (clip.Pieces.Length>500)
                throw new UserError("На нижней дорожке одного фрагмента можно разместить до 500 отрезков.");
            foreach (var p in clip.Pieces)
            {
                if (p==null || String.IsNullOrEmpty(p.id) || !available.TryGetValue(p.id,out p.Source))
                    throw new UserError("Для отрезка на нижней дорожке не найден исходный файл.");
                if (!(p.at>=0 && p.at>=previous-.000001 && p.duration>0 && p.at+p.duration<=length+.000001 &&
                    p.offset>=0 && p.offset+p.duration<=p.Source.duration+.000001))
                    throw new UserError("Проверьте границы и порядок отрезков на нижней дорожке фрагмента "+clip.number+".");
                previous=p.at+p.duration;
            }
        }
    }

    internal sealed partial class Render
    {
        private sealed class Slice
        {
            public Media Source;
            public double Skip;
            public long Frames;
        }

        // Round cumulative boundaries so cuts don't accumulate frame drift.
        private IEnumerable<Slice> Plan(LowerClip[] pieces, double length)
        {
            long frames=0, target=Math.Max(1L,(long)Math.Ceiling(length*fps-.00001));
            foreach (var piece in pieces)
            {
                long start=Math.Min(target,(long)Math.Ceiling(piece.at*fps-.00001));
                long end=Math.Min(target,(long)Math.Ceiling((piece.at+piece.duration)*fps-.00001));
                if (start>frames)
                {
                    yield return new Slice {Frames=start-frames};
                    frames=start;
                }
                if (end<=frames) continue;
                yield return new Slice {Source=piece.Source,Skip=piece.offset,Frames=end-frames};
                frames=end;
            }
            if (frames<target) yield return new Slice {Frames=target-frames};
        }

        private void AddSlice(List<string> args, List<string> filters, Slice s, int input, int index, bool audio)
        {
            var m=s.Source;
            double seconds=s.Frames/(double)fps;
            if (m==null)
            {
                filters.Add("color=c=black:s="+width+"x"+(height-boundary)+":r="+fps+
                    ",format=yuv420p,trim=end_frame="+s.Frames+"[partV"+index+"]");
            }
            else
            {
                var track=new Track {Source=m,fit=bottom.fit,x=bottom.x,y=bottom.y};
                double seek=Math.Min(s.Skip,Math.Max(0,m.duration-1/Math.Max(1,m.fps)));
                args.AddRange(new[] {"-protocol_whitelist","file,pipe","-threads","2","-ss",N(seek),
                    "-t",N(seconds+.25),"-i",m.file});
                filters.Add(Picture("["+input+":"+m.videoStream+"]",1,track,height-boundary,seconds,
                    "[partV"+index+"]",s.Frames));
            }
            if (!audio) return;
            string source=m==null || m.audioStream<0 ? "anullsrc=r=48000:cl=stereo," :
                "["+input+":"+m.audioStream+"]aresample=48000:async=1:first_pts=0,";
            filters.Add(source+"aformat=sample_fmts=fltp:channel_layouts=stereo,apad,atrim=end_sample="+
                (s.Frames*(48000/fps))+",asetpts=N/SR/TB[partA"+index+"]");
        }

        private int Sequence(List<string> args, List<string> filters, LowerClip[] pieces, double length, bool audio,
            Job job, double progress, double span, out double prepared)
        {
            prepared=0;
            var plan=Plan(pieces,length);
            var first=plan.Take(13).ToArray();
            if (first.Length>12 || first.Sum(p=>p.Source==null?0:p.Source.file.Length)>9000)
            {
                // Very long timelines should never spawn a decoder per piece.
                // Cache each distinct piece once and stream a local concat list.
                prepared=span*.35;
                return StreamSequence(args,filters,plan,audio,job,progress,prepared,length);
            }
            var video=new StringBuilder();
            var sound=new StringBuilder();
            int index=1, input=1;
            foreach (var slice in first)
            {
                AddSlice(args,filters,slice,input,index,audio);
                if (slice.Source!=null) input++;
                video.Append("[partV").Append(index).Append(']');
                sound.Append("[partA").Append(index).Append(']');
                index++;
            }
            filters.Add(video+"concat=n="+first.Length+":v=1:a=0,settb=expr=1/"+fps+",setpts=N[v1]");
            if (audio) filters.Add(sound+"concat=n="+first.Length+":v=0:a=1,asetpts=N/SR/TB[lowerSound]");
            return input;
        }

        private readonly Dictionary<string,string> preparedFiles=new Dictionary<string,string>();
        private readonly List<string> temporaryFiles=new List<string>();
        private string TempName(string extension)
        {
            string file=Util.Id()+extension;
            temporaryFiles.Add(Path.Combine(Util.Data,file));
            return file;
        }

        private int StreamSequence(List<string> args,List<string> filters,IEnumerable<Slice> plan,bool audio,
            Job job,double progress,double span,double length)
        {
            var list=TempName(".ffconcat");
            double done=0;
            using (var output=new StreamWriter(Path.Combine(Util.Data,list),false,new UTF8Encoding(false)))
            {
                output.WriteLine("ffconcat version 1.0");
                foreach (var s in plan)
                {
                    job.Check();
                    string key=(s.Source==null?"gap":s.Source.id)+":"+N(s.Skip)+":"+s.Frames+":"+audio;
                    string path;
                    double duration=s.Frames/(double)fps;
                    if (!preparedFiles.TryGetValue(key,out path))
                    {
                        path=TempName(".mov");
                        var cmd=new List<string>();
                        var fx=new List<string>();
                        AddSlice(cmd,fx,s,0,0,audio);
                        cmd.AddRange(new[] {"-filter_complex_threads","3","-filter_complex",String.Join(";",fx),
                            "-map","[partV0]","-c:v","libx264","-pix_fmt","yuv420p","-preset","veryfast",
                            "-crf","14","-bf","0","-threads","4"});
                        if (audio) cmd.AddRange(new[] {"-map","[partA0]","-c:a","pcm_s16le"});
                        cmd.AddRange(new[] {"-map_metadata","-1",path});
                        job.Encode(cmd,duration,"Готовим нижнюю дорожку…",progress+span*done/length,span*duration/length);
                        preparedFiles[key]=path;
                    }
                    output.WriteLine("file "+path);
                    output.WriteLine("duration "+N(duration));
                    done+=duration;
                }
            }
            args.AddRange(new[]{"-protocol_whitelist","file,pipe","-f","concat","-safe","1","-i",list});
            filters.Add("[1:v]settb=expr=1/"+fps+",setpts=N[v1]");
            if (audio) filters.Add("[1:a]asetpts=N/SR/TB[lowerSound]");
            return 2;
        }
        private void CleanSequence()
        {
            foreach (var file in temporaryFiles)
            {
                try { File.Delete(file); }
                catch (Exception e) { Util.Log("Playlist temp: "+e.Message); }
            }
            temporaryFiles.Clear();
            preparedFiles.Clear();
        }
    }
}
