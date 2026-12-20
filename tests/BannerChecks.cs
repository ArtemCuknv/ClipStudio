using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

namespace ClipStudio
{
    internal static class BannerChecks
    {
        internal static void FF(params string[] args)
        {
            using (var p = new Process { StartInfo = Binaries.Command(Binaries.FFmpeg,
                new[] { "-nostdin", "-v", "error", "-n" }.Concat(args)) })
            {
                p.Start();
                var error = p.StandardError.ReadToEndAsync();
                p.StandardOutput.ReadToEnd();
                p.WaitForExit();
                if (p.ExitCode != 0) throw new Exception(error.Result);
            }
        }

        private static void Require(bool ok, string message)
        {
            if (!ok) throw new Exception(message);
        }

        private static void Invalid(Render spec, Library library)
        {
            try { spec.Validate(library); }
            catch (UserError) { return; }
            throw new Exception("Invalid insertion accepted");
        }

        // A light ramp identifies source frame numbers after H.264 compression.
        // A white rectangle of exactly 18 frames makes both time and bounds testable.
        public static void Run(Library library)
        {
            Require(Util.Parse<Banner>("{}").pauseBottom && !Util.Parse<Banner>("{\"pauseBottom\":false}").pauseBottom,
                "A banner should pause both videos unless lower playback is explicitly enabled");
            string ramp = Path.Combine(Util.Data, "ramp.mp4");
            string white = Path.Combine(Util.Data, "white.mp4");
            FF("-f", "lavfi", "-i", "nullsrc=s=180x180:r=30:d=2,geq=lum=24+3*N:cb=128:cr=128",
                "-f", "lavfi", "-i", "sine=frequency=440:sample_rate=48000:duration=2",
                "-c:v", "libx264", "-qp", "0", "-c:a", "aac", ramp);
            FF("-f", "lavfi", "-i", "color=c=white:size=192x108:r=30:d=0.6",
                "-c:v", "libx264", "-qp", "0", white);
            var main = library.Register(ramp, null);
            var spot = library.Register(white, null);
            var box = new BannerBox { x=51, y=105, width=311, height=175 };
            var banner = new Banner { id=spot.id, at=.4, volume=100, box=box };
            var part = new Segment { start=.1, end=1.1, number=1, banner=banner };
            var spec = new Render {
                title="Pause", width=540, ratio="1:1", fps=30, split=50,
                top=new Track { id=main.id, x=.5, y=.5, fit="cover", volume=75 },
                bottom=new Track { id=main.id, x=.5, y=.5, fit="cover", volume=25 },
                clips=new[]{part}
            };
            banner.at=1.5;
            Invalid(spec,library);
            banner.at=.4;
            box.x=230;
            Invalid(spec,library);
            box.x=51;
            box.height=-2;
            Invalid(spec,library);
            box.height=175;
            Console.WriteLine("[ok] Invalid banner times and geometry rejected");
            foreach (bool hold in new[] { false, true })
            {
                banner.pauseBottom=hold;
                spec.title=hold?"Held":"Moving";
                spec.Validate(library);
                var job = new Job("render");
                job.Start(spec.Execute);
                for (int i=0; i<600 && job.Running; i++) Thread.Sleep(100);
                if (job.Running) job.StopAndWait();
                var file = Directory.GetFiles(Util.Exports,spec.title+"*.mp4").FirstOrDefault();
                Require(file!=null, Util.Json(job.Snapshot()));
                string raw = Path.Combine(Util.Data,spec.title+".y");
                string audio = Path.Combine(Util.Data,spec.title+".pcm");
                FF("-i",file,"-map","0:v:0","-vf","extractplanes=y","-f","rawvideo",raw,
                    "-map","0:a:0","-ac","1","-ar","48000","-f","s16le",audio);
                var bytes=File.ReadAllBytes(raw);
                Require(bytes.Length==48*540*540,"Unexpected output frame count");
                Func<int,int,int,int> pixel=(frame,x,y)=>bytes[(540*frame+y)*540+x];
                for(int n=0;n<48;n++)
                {
                    bool inside=n>=12 && n<30;
                    int src=n<12?n:(inside?12:n-18);
                    int a=pixel(n,20,20), b=pixel(n,20,460);
                    Require(Math.Abs(a-(24+(src+3)*3))<=2, "Unexpected main value at "+n+": "+a);
                    Require(Math.Abs(b-(24+(hold?src:n)*3))<=2,"Unexpected bottom value at "+n+": "+b);
                    Require((pixel(n,150,180)>215)==inside,"Incorrect insertion boundary at "+n);
                }
                Console.WriteLine("[ok] All 48 output frames verified, hold bottom = "+hold);
                int left=Enumerable.Range(0,540).First(x=>pixel(15,x,180)>215);
                int right=Enumerable.Range(0,540).Last(x=>pixel(15,x,180)>215);
                int top=Enumerable.Range(0,540).First(y=>pixel(15,150,y)>215);
                int bottom=Enumerable.Range(0,540).Last(y=>pixel(15,150,y)>215);
                Require(left==box.x && top==box.y && right-left+1==box.width && bottom-top+1==box.height,
                    "Unexpected overlay bounds "+left+","+top+" to "+right+","+bottom);
                var pcm=File.ReadAllBytes(audio);
                Func<int,int,int> peak=(ms,len)=>Enumerable.Range(ms*48,len*48).Max(i=>Math.Abs((int)BitConverter.ToInt16(pcm,i*2)));
                Require(peak(100,250)>1000 && peak(450,500)<20 && peak(1100,300)>1000, "Audio gap differs from the pause");
                Console.WriteLine("[ok] Pixel placement and original audio pause/resume");
            }
        }
    }
}
