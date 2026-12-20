using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace ClipStudio
{
    internal sealed class SpeechRange
    {
        public double start { get; set; }
        public double end { get; set; }
    }

    internal sealed class Speech
    {
        public string id { get; set; }
        public string language { get; set; }
        public SpeechRange[] ranges { get; set; }
        private Media source;
        private static readonly string RuntimeFolder = Path.Combine(Util.Root,"tools","speech");
        private static readonly string Python = Path.Combine(RuntimeFolder,"python.exe");
        private static readonly string Worker = Path.Combine(Util.Root,"app","transcribe.py");
        private static readonly string Storage = Path.Combine(Util.Data,"speech");
        public static bool Available
        {
            get { return File.Exists(Worker) && File.Exists(Python) &&
                File.Exists(Path.Combine(RuntimeFolder,"model","model.bin")) &&
                File.Exists(Path.Combine(RuntimeFolder,"model","tokenizer.json")); }
        }

        public void Validate(Library library)
        {
            source=library.Get(id);
            if (source.audioStream < 0) throw new UserError("В основном видео нет звука. Добавьте субтитры вручную или из файла.");
            if (!new[]{"ru","auto","en","uk","de","fr","es"}.Contains(language))
                throw new UserError("Выберите язык речи.");
            if (ranges==null || ranges.Length<1 || ranges.Length>500 ||
                ranges.Any(r=>r==null || !(r.start>=0 && r.end>r.start && r.end<=source.duration+.011)))
                throw new UserError("Проверьте границы фрагмента для распознавания.");
            var merged=new List<SpeechRange>();
            foreach (var r in ranges.OrderBy(r=>r.start))
            {
                r.end=Math.Min(source.duration,r.end);
                if (r.end<=r.start) throw new UserError("Пустой участок для распознавания.");
                if (merged.Count==0 || merged.Last().end+.0001<r.start) merged.Add(r);
                else merged.Last().end=Math.Max(merged.Last().end,r.end);
            }
            ranges=merged.ToArray();
        }

        private object Result(string json)
        {
            var words=Util.Parse<object[][]>(json);
            // Return just the requested sections of a cached long recording.
            var result=new List<object[]>();
            int i=0;
            foreach (var w in words)
            {
                double midpoint=(Convert.ToDouble(w[0],Util.Inv)+Convert.ToDouble(w[1],Util.Inv))/2;
                while (i<ranges.Length && midpoint>=ranges[i].end) i++;
                if (i>=ranges.Length) break;
                if (midpoint>=ranges[i].start) result.Add(w);
            }
            return new {id,language,ranges,words=result};
        }

        public object Execute(Job job)
        {
            var file=Path.Combine(Storage,id+"-"+language+"-v1.json");
            if (File.Exists(file))
            {
                job.Report("Читаем готовую расшифровку…",90);
                try { return Result(File.ReadAllText(file,Util.Utf8)); }
                catch (Exception ex) { Util.Log("Speech cache: "+ex.Message); }
            }
            if (!Available) throw new UserError("Модель речи отсутствует в tools\\speech. Можно ввести текст или открыть SRT/VTT.");
            var dir=Path.Combine(Storage,Util.Id());
            Directory.CreateDirectory(dir);
            double total=ranges.Sum(r=>r.end-r.start);
            try
            {
                File.WriteAllText(Path.Combine(dir,"task.json"),Util.Json(new {language,ranges}),Util.Utf8);
                for (int i=0;i<ranges.Length;i++)
                {
                    job.Check();
                    var r=ranges[i];
                    var audio=Path.Combine(dir,i.ToString(Util.Inv)+".wav");
                    var args=new List<string> {
                        "-protocol_whitelist","file,pipe","-ss",Util.Number(r.start),"-i",source.file,
                        "-t",Util.Number(r.end-r.start),"-map","0:"+source.audioStream,"-vn","-ac","1","-ar","16000","-c:a","pcm_s16le",audio
                    };
                    job.Encode(args,r.end-r.start,"Читаем звук основного видео…",5.0*i/ranges.Length,5.0/ranges.Length);
                }
                job.Report("Запускаем локальную модель…",5);
                job.Run(Python,new[]{"-I","-B",Worker,dir},delegate(string line)
                {
                    if (line=="READY") job.Report("Распознаём речь на этом ПК…",6);
                    double t;
                    if (!line.StartsWith("TIME=") || !Double.TryParse(line.Substring(5),NumberStyles.Float,Util.Inv,out t)) return;
                    job.Report("Распознано "+(int)Math.Min(total,t)+" из "+(int)Math.Ceiling(total)+" с",6+92*Math.Min(t/total,1));
                },"Не удалось распознать речь. Проверьте локальную модель и свободное место.");
                job.Check();
                string output=Path.Combine(dir,"words.json");
                var reply=Result(File.ReadAllText(output,Util.Utf8));
                if (ranges.Length==1 && ranges[0].start==0 && ranges[0].end>=source.duration-.001 && !File.Exists(file))
                    File.Move(output,file);
                return reply;
            }
            finally
            {
                try
                {
                    foreach (var f in Directory.GetFiles(dir)) File.Delete(f);
                    Directory.Delete(dir);
                }
                catch (IOException e) { Util.Log("Speech temp: "+e.Message); }
            }
        }
    }
}
