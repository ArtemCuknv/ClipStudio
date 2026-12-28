using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace ClipStudio
{
    // One foreground operation at a time keeps long transcodes off the UI thread.
    internal sealed class Job
    {
        private readonly object gate = new object();
        public readonly string Id = Util.Id();
        public readonly string Kind;
        private string status = "running", message = "Подготовка…";
        private double progress;
        private bool cancel;
        private readonly CancellationTokenSource cancellation = new CancellationTokenSource();
        private object result;
        private readonly List<string> files = new List<string>();
        private Process child;
        private Thread worker;
        private IntPtr group;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateJobObject(IntPtr attributes, string name);
        [DllImport("kernel32.dll")] private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
        [DllImport("kernel32.dll")] private static extern bool TerminateJobObject(IntPtr job, uint exitCode);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);

        public Job(string kind) { Kind = kind; }
        public bool Running { get { lock (gate) return status == "running"; } }
        public CancellationToken Token { get { return cancellation.Token; } }
        public object Snapshot()
        {
            lock (gate) return new { id = Id, kind = Kind, status, message, progress, result, files = files.ToArray() };
        }
        public void AddFile(string name) { lock (gate) files.Add(name); }
        public void Report(string label, double percent)
        {
            lock (gate)
            {
                if (cancel) return;
                message = label;
                progress = Math.Max(0, Math.Min(99.9, percent));
            }
        }
        public void Check()
        {
            lock (gate) if (cancel) throw new OperationCanceledException();
        }
        public void Attach(Process process)
        {
            lock (gate)
            {
                Check();
                child = process;
                group = CreateJobObject(IntPtr.Zero, null);
                if (group != IntPtr.Zero) AssignProcessToJobObject(group, process.Handle);
            }
        }
        public void Detach(Process process)
        {
            lock (gate)
            {
                if (child != process) return;
                child = null;
                if (group != IntPtr.Zero) { CloseHandle(group); group = IntPtr.Zero; }
            }
        }
        public void Cancel()
        {
            lock (gate)
            {
                if (status != "running") return;
                cancel = true;
                cancellation.Cancel();
                message = "Остановка…";
                if (group != IntPtr.Zero) TerminateJobObject(group, 1);
                try { if (child != null && !child.HasExited) child.Kill(); } catch { }
            }
        }
        public void StopAndWait()
        {
            Cancel();
            if (worker != null) worker.Join(4000);
        }
        public void Start(Func<Job, object> work)
        {
            worker = new Thread(delegate()
            {
                try
                {
                    var value = work(this);
                    lock (gate)
                    {
                        result = value; status = "done"; message = "Готово"; progress = 100;
                    }
                }
                catch (Exception ex)
                {
                    lock (gate)
                    {
                        if (cancel) { status = "cancelled"; message = "Операция отменена"; }
                        else
                        {
                            Util.Log(Kind + " " + ex);
                            status = "error";
                            message = ex is UserError ? ex.Message : "Операция не завершена. Проверьте исходники и свободное место на диске.";
                        }
                    }
                }
            });
            worker.IsBackground = true;
            worker.Start();
        }
        public void Run(string program, IEnumerable<string> args, Action<string> onLine, string failure,
            Action<string> onError = null, Func<string,string> failureText = null)
        {
            var log = new StringBuilder();
            using (var p = new Process { StartInfo = Binaries.Command(program, args) })
            {
                p.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs e)
                {
                    if (e.Data == null) return;
                    if (log.Length > 16384) log.Remove(0, 8192);
                    log.AppendLine(e.Data);
                    if (onError != null)
                        try { onError(e.Data); } catch (Exception ex) { Util.Log("Progress: " + ex.Message); }
                };
                p.OutputDataReceived += delegate(object sender, DataReceivedEventArgs e)
                {
                    if (e.Data == null) return;
                    try { onLine(e.Data); } catch (Exception ex) { Util.Log("Progress: " + ex.Message); }
                };
                lock (gate)
                {
                    Check();
                    p.Start();
                    child = p;
                    group = CreateJobObject(IntPtr.Zero, null);
                    if (group != IntPtr.Zero) AssignProcessToJobObject(group, p.Handle);
                }
                try
                {
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();
                    try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
                    p.WaitForExit();
                }
                finally
                {
                    lock (gate)
                    {
                        child = null;
                        if (group != IntPtr.Zero) { CloseHandle(group); group = IntPtr.Zero; }
                    }
                }
                Check();
                if (p.ExitCode != 0)
                {
                    Util.Log(Path.GetFileName(program) + " " + log);
                    if (log.ToString().IndexOf("No space left", StringComparison.OrdinalIgnoreCase) >= 0)
                        throw new UserError("На диске закончилось место.");
                    throw new UserError(failureText == null ? failure : failureText(log.ToString()) ?? failure);
                }
            }
        }

        public void Encode(List<string> args, double duration, string label, double start, double span)
        {
            Report(label, start);
            args.InsertRange(0, new [] { "-nostdin", "-hide_banner", "-loglevel", "error", "-nostats", "-progress", "pipe:1", "-n" });
            Run(Binaries.FFmpeg, args, delegate(string line)
            {
                long us;
                if (line.StartsWith("out_time_us=") && Int64.TryParse(line.Substring(12), out us))
                    Report(label, start + span * Math.Min(1, Math.Max(0, us / 1000000.0 / duration)));
            }, "FFmpeg не смог обработать видео. Проверьте исходники и место на диске. Подробности в data\\studio.log.");
        }
    }

    internal sealed class Jobs
    {
        private readonly object gate = new object();
        private Job active;
        public Job Current { get { lock (gate) return active; } }
        public object Submit(string kind, Func<Job, object> work)
        {
            lock (gate)
            {
                if (active != null && active.Running) throw new UserError("Сейчас выполняется другая операция.", 409);
                active = new Job(kind);
                active.Start(work);
                return active.Snapshot();
            }
        }
        public object Find(string id, bool cancel)
        {
            var j = Current;
            if (j == null || j.Id != id) throw new UserError("Операция не найдена.", 404);
            if (cancel) j.Cancel();
            return j.Snapshot();
        }
    }
}
