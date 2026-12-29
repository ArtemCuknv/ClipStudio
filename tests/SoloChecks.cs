using System;
using System.IO;
using System.Linq;
using System.Threading;

namespace ClipStudio
{
    internal static class SoloChecks
    {
        private static void Need(bool ok,string message)
        {
            if (!ok) throw new Exception(message);
        }

        private static string[] RenderFiles(Library lib,Render spec)
        {
            spec.Validate(lib);
            var job=new Job("render");
            job.Start(spec.Execute);
            for(int i=0;i<1200 && job.Running;i++) Thread.Sleep(100);
            if(job.Running) job.StopAndWait();
            var state=Util.Json(job.Snapshot());
            Need(state.Contains("\"status\":\"done\""),state);
            var files=Directory.GetFiles(Util.Exports,spec.title+"*.mp4").OrderBy(x=>x).ToArray();
            Need(files.Length==spec.clips.Length,"Expected all solo outputs: "+spec.title);
            return files;
        }

        private static byte[] Frame(string file)
        {
            string raw=Path.Combine(Util.Data,Util.Id()+".rgb");
            BannerChecks.FF("-i",file,"-frames:v","1","-f","rawvideo","-pix_fmt","rgb24",raw);
            var b=File.ReadAllBytes(raw);
            Need(b.Length>0,"No decoded frame in "+file);
            return b;
        }

        private static int Pixel(byte[] b,int w,int x,int y,int c) { return b[(y*w+x)*3+c]; }
        private static void Near(byte[] b,int w,int x,int y,int r,int g,int bl,string label)
        {
            Need(Math.Abs(Pixel(b,w,x,y,0)-r)<35 && Math.Abs(Pixel(b,w,x,y,1)-g)<35 &&
                Math.Abs(Pixel(b,w,x,y,2)-bl)<35,label+" pixel mismatch got "+Pixel(b,w,x,y,0)+","+
                    Pixel(b,w,x,y,1)+","+Pixel(b,w,x,y,2));
        }

        private static void TopAudioOnly(string file)
        {
            string pcm=Path.Combine(Util.Data,Util.Id()+".pcm");
            BannerChecks.FF("-i",file,"-map","0:a:0","-ac","1","-ar","48000","-f","s16le",pcm);
            var b=File.ReadAllBytes(pcm);
            Need(b.Length>12000,"Solo output lost top audio");
            // Count positive-going crossings in a stable 100 ms window. 770 Hz
            // is the upper source, while the forbidden lower source is 180 Hz.
            int crossings=0;
            for(int i=4800;i<9600;i++) if(BitConverter.ToInt16(b,2*i)<=0 && BitConverter.ToInt16(b,2*i+2)>0) crossings++;
            Need(crossings>65 && crossings<90,"Lower audio leaked into solo output: "+crossings+" crossings");
        }

        public static void Run(Library lib)
        {
            string upper=Path.Combine(Util.Data,"solo-upper.mp4"), lower=Path.Combine(Util.Data,"solo-lower.mp4");
            BannerChecks.FF("-f","lavfi","-i","color=c=red:s=320x180:r=30:d=2,drawbox=x=140:y=70:w=40:h=40:color=green:t=fill",
                "-f","lavfi","-i","sine=frequency=770:sample_rate=48000:duration=2","-c:v","libx264","-qp","0","-c:a","aac",upper);
            BannerChecks.FF("-f","lavfi","-i","color=c=blue:s=320x180:r=30:d=2",
                "-f","lavfi","-i","sine=frequency=180:sample_rate=48000:duration=2","-c:v","libx264","-qp","0","-c:a","aac",lower);
            var a=lib.Register(upper,null); var b=lib.Register(lower,null);
            Func<string,Render> spec=layout=>new Render {
                title="Solo_"+layout,width=540,ratio="1:1",fps=30,layout=layout,
                top=new Track{id=a.id,fit="cover",x=.5,y=.5,volume=100},
                bottom=new Track{id=b.id,fit="cover",x=.5,y=.5,volume=100},
                split=50,
                clips=new[]{new Segment{number=1,start=.1,end=.5},new Segment{number=2,start=.8,end=1.4}}
            };

            // Old requests and missing/empty layout values keep split behavior.
            Need(Util.Parse<Render>("{}").layout==null && Util.Parse<Render>("{\"layout\":\"\"}").layout=="","Layout JSON compatibility");
            var split=spec(null);
            string splitFile=RenderFiles(lib,split)[0];
            Need(Media.Inspect(splitFile,null,Util.Id()).width==540,"Split output width");
            var splitRgb=Frame(splitFile);
            Near(splitRgb,540,270,35,255,0,0,"Default split top");
            Near(splitRgb,540,270,440,0,0,255,"Default split lower");

            foreach(string layout in new[]{"single","blur"})
            {
                var s=spec(layout);
                // Solo mode must work without a lower source at all; the stale
                // posted lower track must not contribute video or audio either.
                if(layout=="blur") s.bottom=null;
                string[] files=RenderFiles(lib,s);
                string one=files[0], two=files[1];
                var m=Media.Inspect(one,null,Util.Id());
                Need(m.width==540 && m.height==540 && Math.Abs(m.duration-.4)<.05,"Solo output dimensions/duration: "+layout);
                byte[] rgb=Frame(one);
                if(layout=="single") {
                    Near(rgb,540,270,270,0,128,0,"Single full-frame top.fit");
                    Near(rgb,540,25,270,255,0,0,"Single fills the frame");
                } else {
                    Near(rgb,540,270,270,0,128,0,"Blur centered contain image");
                    int edgeR=Pixel(rgb,540,270,35,0), edgeG=Pixel(rgb,540,270,35,1), edgeB=Pixel(rgb,540,270,35,2);
                    Need(edgeR>100 || edgeG>100 || edgeB>100,"Blur background is empty/black");
                }
                TopAudioOnly(one);
                Need(Math.Abs(Media.Inspect(two,null,Util.Id()).duration-.6)<.05,"Second solo slice duration: "+layout);
            }

            var original=spec("original");
            original.bottom=null;
            string originalFile=RenderFiles(lib,original)[0];
            var originalMedia=Media.Inspect(originalFile,null,Util.Id());
            Need(originalMedia.width==540 && originalMedia.height==304,"Original aspect should follow source at requested width: "+originalMedia.width+"x"+originalMedia.height);
            var orig=Frame(originalFile);
            Near(orig,540,270,152,0,128,0,"Original keeps top content");
            var native=spec("original");
            native.title="Native";
            native.width=320;
            native.clips=native.clips.Take(1).ToArray();
            var nativeMedia=Media.Inspect(RenderFiles(lib,native)[0],null,Util.Id());
            Need(nativeMedia.width==320 && nativeMedia.height==180,"Native dimensions retained");

            var insert=spec("blur");
            insert.title="SoloBanner";
            insert.bottom=null;
            insert.ratio="9:16";
            insert.blurStrength=88;
            insert.clips=insert.clips.Take(1).ToArray();
            insert.clips[0].banner=new Banner{id=b.id,at=.2,pauseBottom=false,volume=0,
                box=new BannerBox{x=50,y=70,width=240,height=136}};
            var withBanner=Media.Inspect(RenderFiles(lib,insert)[0],null,Util.Id());
            Need(withBanner.width==540 && withBanner.height==960 && Math.Abs(withBanner.duration-2.4)<.05,
                "Vertical blur with a pause banner must not need a bottom track");
            var invalid=spec("blur");
            invalid.blurStrength=101;
            bool rejected=false;
            try { invalid.Validate(lib); } catch(UserError) { rejected=true; }
            Need(rejected,"Invalid blur strength was accepted");
            Need(!new[]{"*.partial.mp4","*.ffconcat","*.mov"}.Any(p=>Directory.GetFiles(Util.Exports,p).Any()),"Solo intermediates leaked");
            Console.WriteLine("[ok] Solo single/blur/original, default split, source audio isolation, pixel geometry and multi-slice exports");
        }
    }
}
