using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace ClipStudio
{
    internal sealed partial class Render
    {
        private Media[] lowerSources;
        private sealed class Slice
        {
            public Media Source;
            public double Skip;
            public long Frames;
        }

        // Round the cumulative boundaries, not each file separately. A list of
        // variable-rate clips can otherwise drift by a frame on every join.
        private IEnumerable<Slice> Plan(double length)
        {
            double elapsed=0, skip=offset;
            long frames=0, target=Math.Max(1L,(long)Math.Ceiling(length*fps-.00001));
            int i=0;
            while (i+1<lowerSources.Length && skip>=lowerSources[i].duration-.000001)
                skip=Math.Max(0,skip-lowerSources[i++].duration);
            while (frames<target)
            {
                var m=lowerSources[i];
                elapsed+=Math.Max(0,m.duration-skip);
                bool last=i+1==lowerSources.Length;
                long next=last && !loop ? target : Math.Min(target,(long)Math.Ceiling(elapsed*fps-.00001));
                if (next>frames)
                {
                    yield return new Slice {Source=m,Skip=skip,Frames=next-frames};
                    frames=next;
                }
                skip=0;
                i=last?0:i+1;
            }
        }

        private void AddSlice(List<string> args, List<string> filters, Slice s, int index, bool audio)
        {
            var m=s.Source;
            double seconds=s.Frames/(double)fps;
            var track=new Track {Source=m,fit=bottom.fit,x=bottom.x,y=bottom.y};
            double seek=Math.Min(s.Skip,Math.Max(0,m.duration-1/Math.Max(1,m.fps)));
            args.AddRange(new[] {"-protocol_whitelist","file,pipe","-threads","2","-ss",N(seek),
                "-t",N(seconds+.25),"-i",m.file});
            filters.Add(Picture("["+index+":"+m.videoStream+"]",1,track,height-boundary,seconds,
                "[partV"+index+"]",s.Frames));
            if (!audio) return;
            string source=m.audioStream<0 ? "anullsrc=r=48000:cl=stereo," :
                "["+index+":"+m.audioStream+"]aresample=48000:async=1:first_pts=0,";
            filters.Add(source+"aformat=sample_fmts=fltp:channel_layouts=stereo,apad,atrim=end_sample="+
                (s.Frames*(48000/fps))+",asetpts=N/SR/TB[partA"+index+"]");
        }

        private int Sequence(List<string> args, List<string> filters, double length, bool audio,
            Job job, double progress, double span, out double prepared)
        {
            prepared=0;
            var plan=Plan(length);
            var first=plan.Take(13).ToArray();
            if (first.Length>12 || first.Sum(p=>p.Source.file.Length)>9000)
            {
                // Very long timelines should never spawn a decoder per repeat.
                // Cache each distinct piece once and stream a local concat list.
                prepared=span*.35;
                return StreamSequence(args,filters,plan,audio,job,progress,prepared,length);
            }
            var video=new StringBuilder();
            var sound=new StringBuilder();
            int index=1;
            foreach (var slice in first)
            {
                AddSlice(args,filters,slice,index,audio);
                video.Append("[partV").Append(index).Append(']');
                sound.Append("[partA").Append(index).Append(']');
                index++;
            }
            filters.Add(video+"concat=n="+first.Length+":v=1:a=0,settb=expr=1/"+fps+",setpts=N[v1]");
            if (audio) filters.Add(sound+"concat=n="+first.Length+":v=0:a=1,asetpts=N/SR/TB[queueSound]");
            return index;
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
                    string key=s.Source.id+":"+N(s.Skip)+":"+s.Frames;
                    string path;
                    double duration=s.Frames/(double)fps;
                    if (!preparedFiles.TryGetValue(key,out path))
                    {
                        path=TempName(".mov");
                        var cmd=new List<string>();
                        var fx=new List<string>();
                        AddSlice(cmd,fx,s,0,audio);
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
            if (audio) filters.Add("[1:a]asetpts=N/SR/TB[queueSound]");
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
