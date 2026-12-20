using System;
using System.IO;
using System.Linq;
using System.Threading;

namespace ClipStudio
{
    internal static class OverlayChecks
    {
        private static void Require(bool ok, string error)
        {
            if (!ok) throw new Exception(error);
        }
        private static Media Solid(Library lib,string color,int rate,double length,string size)
        {
            string file=Path.Combine(Util.Data,color+".mp4");
            BannerChecks.FF("-f","lavfi","-i","color=c="+color+":s="+size+":r="+rate+":d="+Util.Number(length),
                "-an","-c:v","libx264","-pix_fmt","yuv420p",file);
            return lib.Register(file,null);
        }
        internal static string RenderFile(Library lib, Render render)
        {
            render.Validate(lib);
            var job = new Job("render");
            job.Start(render.Execute);
            for (int i=0;i<600 && job.Running;i++) Thread.Sleep(100);
            if (job.Running) job.StopAndWait();
            var file=Directory.GetFiles(Util.Exports,render.title+"*.mp4").FirstOrDefault();
            Require(file!=null,Util.Json(job.Snapshot()));
            return file;
        }

        public static void Run(Library lib,Media withAudio,Media silent)
        {
            var speech=new Speech {id=withAudio.id,language="ru",ranges=new[] {
                new SpeechRange {start=3,end=7},new SpeechRange {start=0,end=4},
                new SpeechRange {start=9,end=9.9}}};
            speech.Validate(lib);
            Require(speech.ranges.Length==2 && speech.ranges[0].start==0 && speech.ranges[0].end==7,
                "Overlapping speech ranges");
            string folder=Path.Combine(Util.Data,"speech");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder,withAudio.id+"-ru-v1.json"),
                "[[1,1.3,\"Раз\"],[7,7.2,\"мимо\"],[9,9.3,\"Два\"]]",Util.Utf8);
            var hit=Util.Json(speech.Execute(new Job("speech")));
            Require(hit.Contains("Раз") && !hit.Contains("мимо") && hit.Contains("Два"),"Range filter on speech cache");
            bool caught=false;
            speech.id=silent.id;
            try {speech.Validate(lib);} catch(UserError) {caught=true;}
            Require(caught,"Speech on silent source must be rejected");
            Console.WriteLine("[ok] Local speech cache, range merging and silent media");

            var main=Solid(lib,"black",30,3,"320x180");
            var a=Solid(lib,"red",30,.3,"240x180");
            var b=Solid(lib,"blue",25,.2,"180x240");
            var insert=new Banner {id=b.id,at=.2,pauseBottom=false,box=new BannerBox{x=60,y=310,width=210,height=80}};
            var title = new TextLayer {start=.1,end=.5,x=50,y=13,font=40,color="#ff0000",
                colors=new[]{null,"#00ff00"},rows=new[]{"ТЕСТ ТЕСТ"},outline=true};
            var part=new Segment {number=1,start=.1,end=1.1,texts=new[]{title},banner=insert};
            var cap=new CaptionLine{start=.1,end=1.1,font=42,words=new[] {
                new CaptionWord {at=.1,text="МИР"}, new CaptionWord {at=.6,text="ТЕСТ",color="#ff0000"}}};
            var spec = new Render {
                title="Words",width=540,ratio="1:1",fps=30,split=50,offset=.1,
                top=new Track {id=main.id,x=.5,y=.5,fit="cover"},
                bottom=new Track {id=a.id,more=new[]{b.id},x=.5,y=.5,fit="cover"},
                clips=new[]{part},
                captions=new Captions{color="#00ff00",baseColor="#0000ff",y=37,lines=new[]{cap}}
            };
            var file=RenderFile(lib,spec);
            string raw=Path.Combine(Util.Data,"colors.rgb");
            BannerChecks.FF("-i",file,"-f","rawvideo","-pix_fmt","rgb24",raw);
            byte[] data=File.ReadAllBytes(raw);
            Require(data.Length==36*540*540*3,"36 output frames expected");
            Func<int,int,int,int> pixels=(frame,y,channel)=>{
                int count=0;
                for (int j=y-22;j<=y+22;j++)
                    for(int x=100;x<440;x++)
                    {
                        int k=((frame*540+j)*540+x)*3;
                        if (data[k+channel]>165 && data[k+(channel+1)%3]<90 && data[k+(channel+2)%3]<90) count++;
                    }
                return count;
            };
            for (int n=0;n<36;n++)
            {
                if (n<12) Require(pixels(n,480,n<6?0:2)>10000,"Lower source order at "+n);
                else {
                    int k=((n*540+480)*540+200)*3;
                    Require(data[k]<10 && data[k+1]<10 && data[k+2]<10,"Lower track should end at frame 12, got color at "+n);
                }
                bool speechVisible=n<6 || n>=12;
                Require((pixels(n,200,0)>100)==speechVisible,"Pinned red word or ad gap at "+n);
                Require((pixels(n,200,1)>100)==(speechVisible && n<21),"Active word at "+n);
                Require((pixels(n,200,2)>100)==(n>=21),"Base word color at "+n);
                bool titleVisible=n>=3 && n<15;
                Require((pixels(n,70,0)>100)==titleVisible && (pixels(n,70,1)>100)==titleVisible,
                    "Multicolor title clock at "+n);
            }
            Console.WriteLine("[ok] All 36 frames of titles, highlighted words and two lower files followed by black");
            title.colors[1]="unsafe";
            caught=false;
            try {spec.Validate(lib);} catch(UserError){caught=true;}
            Require(caught,"Invalid title color accepted");
            title.colors=null;
            part.banner=null;
            part.texts=null;
            part.start=0;
            part.end=2.8;
            spec.captions=null;
            spec.offset=.35;
            spec.fps=60;
            spec.title="LongQueue";
            // Repeated entries, and offset pointing into the second source.
            spec.bottom.more=new[]{b.id,b.id};
            var longFile=RenderFile(lib,spec);
            var m=Media.Inspect(longFile,null,Util.Id());
            Require(m.fps==60 && Math.Abs(m.duration-2.8)<.01,"Long playlist duration");
            Require(!new[]{"*.ass","*.mov","*.ffconcat"}.Any(pattern=>Directory.GetFiles(Util.Data,pattern).Any()),
                "Unreleased intermediate files");
            Console.WriteLine("[ok] 60 fps with explicit duplicate entries, offset and temporary-file cleanup");
            spec.title="ExactFrame";
            part.end=.25;
            title.start=.01667;
            title.end=.11667;
            title.color="#00ff00";
            part.texts=new[]{title};
            file=RenderFile(lib,spec);
            raw=Path.Combine(Util.Data,"timing.rgb");
            BannerChecks.FF("-i",file,"-f","rawvideo","-pix_fmt","rgb24",raw);
            data=File.ReadAllBytes(raw);
            Require(data.Length==15*540*540*3,"Expected exactly 15 frames at 60 fps");
            for (int n=0;n<15;n++)
                Require((pixels(n,70,1)>100)==(n>=1 && n<7),"Single-frame precision at 60 fps, frame "+n);
            Console.WriteLine("[ok] Title appears and disappears at selected frames at 60 fps");
        }
    }
}
