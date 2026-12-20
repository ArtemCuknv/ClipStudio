using System;
using System.IO;
using System.Linq;

namespace ClipStudio
{
    internal static class ManualChecks
    {
        private static void Check(bool ok,string message)
        {
            if (!ok) throw new Exception(message);
        }

        private static LowerClip Piece(Media m,double at,double duration,double offset=0)
        {
            return new LowerClip {id=m.id,at=at,duration=duration,offset=offset};
        }

        private static void Invalid(Library lib, Render spec, params LowerClip[] invalid)
        {
            spec.clips[0].lower=invalid;
            try {spec.Validate(lib);}
            catch(UserError) {return;}
            throw new Exception("Invalid manual track accepted");
        }

        private static void Frames(string file,int count,Func<int,int> expected)
        {
            string raw=Path.Combine(Util.Data,Util.Id()+".y");
            BannerChecks.FF("-i",file,"-map","0:v:0","-vf","crop=4:4:268:400,extractplanes=y","-f","rawvideo",raw);
            byte[] data=File.ReadAllBytes(raw);
            Check(data.Length==count*16,"Wrong number of frames in "+file+": "+data.Length/16);
            for(int i=0;i<count;i++)
                Check(Math.Abs(data[16*i]-expected(i))<=3,"Unexpected lower frame "+i+" in "+file+
                    ", expected "+expected(i)+", got "+data[16*i]);
        }

        public static void Run(Library lib)
        {
            string ramp=Path.Combine(Util.Data,"lower-ramp.mp4"), light=Path.Combine(Util.Data,"lower-light.mp4");
            BannerChecks.FF("-f","lavfi","-i","nullsrc=s=180x180:r=30:d=2,geq=lum=40+3*N:cb=128:cr=128",
                "-f","lavfi","-i","sine=frequency=770:sample_rate=48000:duration=2",
                "-c:v","libx264","-qp","0","-c:a","aac",ramp);
            BannerChecks.FF("-f","lavfi","-i","color=c=white:size=192x108:r=30:d=0.4",
                "-an","-c:v","libx264","-qp","0",light);
            var a=lib.Register(ramp,null);
            var b=lib.Register(light,null);
            var part=new Segment {number=1,start=.3,end=1.8};
            var spec=new Render {
                title="Manual",width=540,ratio="1:1",fps=30,split=50,offset=.13,
                top=new Track {id=a.id,fit="cover",x=.5,y=.5},
                bottom=new Track {id=a.id,fit="cover",x=.5,y=.5,volume=100},
                clips=new[]{part}
            };
            // A stale client may still post the former switch. Neither video
            // nor sound may restart, and the final frame must not be held.
            var old=Util.Parse<Render>(Util.Json(spec).Insert(1,"\"loop\":true,"));
            old.title="LegacyOnce";
            old.offset=1.6;
            string once=OverlayChecks.RenderFile(lib,old);
            Frames(once,45,n=>n<12?40+3*(48+n):16);
            string pcm=Path.Combine(Util.Data,"legacy.pcm");
            BannerChecks.FF("-i",once,"-map","0:a:0","-ac","1","-ar","48000","-f","s16le",pcm);
            byte[] wave=File.ReadAllBytes(pcm);
            Func<int,int> peakAt=ms=>Enumerable.Range(ms*48,48*70).Max(i=>Math.Abs((int)BitConverter.ToInt16(wave,i*2)));
            Check(peakAt(100)>1000 && peakAt(600)<50 && peakAt(1300)<50,"Legacy source audio repeated");
            Console.WriteLine("[ok] Legacy loop=true cannot repeat or hold the last frame or audio");

            Invalid(lib,spec,Piece(b,0,.2));
            Invalid(lib,spec,Piece(a,-.1,.2));
            Invalid(lib,spec,Piece(a,1.4,.2));
            Invalid(lib,spec,Piece(a,0,.3,1.8));
            Invalid(lib,spec,Piece(a,0,.3,-1));
            Invalid(lib,spec,Piece(a,.1,0));
            Invalid(lib,spec,Piece(a,0,.5),Piece(a,.4,.5));
            Invalid(lib,spec,Piece(a,.5,.5),Piece(a,0,.4));
            Invalid(lib,spec,new LowerClip[]{null});
            Invalid(lib,spec,new LowerClip[501]);
            Console.WriteLine("[ok] Invalid sources, offsets, durations, ordering and overlaps rejected");

            part.lower=new LowerClip[0];
            var blank=OverlayChecks.RenderFile(lib,spec);
            Frames(blank,45,n=>16);
            Check(Media.Inspect(blank,null,Util.Id()).audio==null,"Blank manual track leaked source audio");
            spec.title="NoLowerFiles";
            spec.bottom.id=null;
            Frames(OverlayChecks.RenderFile(lib,spec),45,n=>16);
            spec.bottom.id=a.id;
            spec.title="SingleManual";
            part.lower=new[]{Piece(a,.3,.4,.6)};
            Frames(OverlayChecks.RenderFile(lib,spec),45,n=>n>=9 && n<21 ? 40+3*(18+n-9) : 16);
            Console.WriteLine("[ok] Empty track with and without files, and a single placed cut");

            spec.bottom.more=new[]{b.id};
            part.lower=new[]{Piece(a,.2,.3,.6),Piece(b,.5,.2),Piece(a,.9,.4,.1)};
            spec.title="ManualEdits";
            var file=OverlayChecks.RenderFile(lib,Util.Parse<Render>(Util.Json(spec)));
            Frames(file,45,n=>n>=6 && n<15 ? 40+3*(18+n-6) : n>=15 && n<21 ? 235 :
                n>=27 && n<39 ? 40+3*(3+n-27) : 16);
            string audio=Path.Combine(Util.Data,"manual.pcm");
            BannerChecks.FF("-i",file,"-map","0:a:0","-ac","1","-ar","48000","-f","s16le",audio);
            byte[] samples=File.ReadAllBytes(audio);
            Func<int,int> peak=ms=>Enumerable.Range(ms*48,48*70).Max(i=>Math.Abs((int)BitConverter.ToInt16(samples,i*2)));
            Check(peak(60)<50 && peak(300)>1000 && peak(550)<50 && peak(750)<50 &&
                peak(1000)>1000 && peak(1390)<50,"Audio leaked across a gap, silent source or cut");
            Console.WriteLine("[ok] Hand-placed cuts, repeated sources, gaps and audio at 30 fps");

            part.end=1.3;
            part.banner=new Banner{id=b.id,at=.3,box=new BannerBox{x=0,y=0,width=50,height=50}};
            foreach (var hold in new[]{true,false})
            {
                spec.title=hold?"ManualHold":"ManualRun";
                part.banner.pauseBottom=hold;
                part.lower=new[]{Piece(a,.2,.3,.5),Piece(b,.7,.2)};
                Frames(OverlayChecks.RenderFile(lib,spec),42,n=>{
                    int t=hold && n>=9 ? (n<21?9:n-12) : n;
                    return t>=6 && t<15 ? 40+3*(15+t-6) : t>=21 && t<27 ? 235 : 16;
                });
            }
            Console.WriteLine("[ok] Manual lower clock with moving and frozen banner backgrounds");
            spec.title="ManualLong";
            spec.fps=60;
            part.banner=null;
            part.end=1.9;
            part.lower=Enumerable.Range(0,8).Select(i=>Piece(i%2==0?b:a,.2*i+.1,.1)).ToArray();
            file=OverlayChecks.RenderFile(lib,spec);
            Frames(file,96,n=>n%12<6?16:n%24<12?235:40+3*(n%12-6)/2);
            Check(!new[]{"*.mov","*.ffconcat"}.Any(pattern=>Directory.GetFiles(Util.Data,pattern).Any()),
                "Unreleased manual intermediates");
            Console.WriteLine("[ok] Long manual timeline with black intervals, audio and 60 fps");
        }
    }
}
