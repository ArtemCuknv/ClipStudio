using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Threading;
using System.Windows.Forms;

namespace ClipStudio
{
    internal static class Program
    {
        public static void OpenFolder()
        {
            Directory.CreateDirectory(Util.Exports);
            Process.Start(new ProcessStartInfo { FileName = Util.Exports, UseShellExecute = true });
        }
        private static void Open(string address)
        {
            try { Process.Start(new ProcessStartInfo { FileName = address, UseShellExecute = true }); }
            catch (System.ComponentModel.Win32Exception)
            {
                var browser = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                    "Microsoft", "Edge", "Application", "msedge.exe");
                if (File.Exists(browser)) Process.Start(browser, address);
                else MessageBox.Show("Откройте в браузере " + address, "ClipStudio");
            }
        }
        private static void Tray(Server server, EventWaitHandle reopen, bool openBrowser)
        {
            using (var menu = new ContextMenuStrip())
            using (var icon = new NotifyIcon())
            using (var timer = new System.Windows.Forms.Timer())
            {
                menu.Items.Add("Открыть ClipStudio", null, delegate { Open(server.Address); });
                menu.Items.Add("Папка экспорта", null, delegate { OpenFolder(); });
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add("Выйти", null, delegate
                {
                    if (server.Jobs.Current != null && server.Jobs.Current.Running &&
                        MessageBox.Show("Остановить текущую операцию и выйти?", "ClipStudio", MessageBoxButtons.YesNo,
                            MessageBoxIcon.Question) != DialogResult.Yes) return;
                    Application.ExitThread();
                });
                string image = Path.Combine(Util.Web, "app.ico");
                icon.Icon = File.Exists(image) ? new Icon(image) : SystemIcons.Application;
                icon.Text = "ClipStudio • " + server.Address;
                icon.ContextMenuStrip = menu;
                icon.DoubleClick += delegate { Open(server.Address); };
                icon.Visible = true;
                timer.Interval = 400;
                timer.Tick += delegate { if (reopen.WaitOne(0)) Open(server.Address); };
                timer.Start();
                if (openBrowser) Open(server.Address);
                Application.Run();
                icon.Visible = false;
            }
        }

        private static bool ConfirmUpdate()
        {
            return MessageBox.Show("Доступна новая версия ClipStudio. Установить перед запуском?",
                "Обновление ClipStudio",MessageBoxButtons.YesNo,
                MessageBoxIcon.Information)==DialogResult.Yes;
        }

        private static void UpdateFailed(string reason)
        {
            MessageBox.Show(reason+"\n\nОткроется текущая версия.","Обновление ClipStudio",
                MessageBoxButtons.OK,MessageBoxIcon.Warning);
        }

        private static void Serve(int port, bool test, bool background, EventWaitHandle reopen)
        {
            Server server = null;
            for (int attempt = 0; attempt < 12; attempt++)
            {
                server = new Server();
                try { server.Start(port + attempt); break; }
                catch (HttpListenerException)
                {
                    server.Dispose();
                    if (test || attempt == 11) throw;
                }
            }
            using (server)
            {
                if (test) Thread.Sleep(Timeout.Infinite);
                else Tray(server, reopen, !background);
            }
        }

        [STAThread]
        public static int Main(string[] args)
        {
            bool test = args.Length == 1 && args[0].StartsWith("--test=");
            try
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Directory.CreateDirectory(Util.Data);
                Directory.CreateDirectory(Util.Imports);
                Directory.CreateDirectory(Util.Cache);
                Directory.CreateDirectory(Util.Exports);
                if (Binaries.FFmpeg == null || Binaries.FFprobe == null)
                    throw new UserError("Не найдены ffmpeg.exe и ffprobe.exe. Поместите оба файла в папку ClipStudio\\tools и повторите запуск.");
                string name;
                using (var sha = SHA256.Create())
                    name = @"Local\ClipStudio-" + BitConverter.ToString(sha.ComputeHash(Util.Utf8.GetBytes(Util.Root.ToLowerInvariant())), 0, 10);
                if (test) name += "-test-" + args[0].Substring(7);
                bool background=Array.IndexOf(args,"--background")>=0;
                bool first;
                using (var guard = new Mutex(true, name, out first))
                using (var reopen = new EventWaitHandle(false, EventResetMode.AutoReset, name + "-open"))
                {
                    if (!first) { reopen.Set(); return 0; }
                    if (test || Array.IndexOf(args,"--updated")>=0 || !GitUpdate.OnStartup(ConfirmUpdate,UpdateFailed))
                    {
                        Serve(test ? Int32.Parse(args[0].Substring(7)) : 17854,test,background,reopen);
                        return 0;
                    }
                }
                // Release the single-instance mutex before starting the new binary.
                Process.Start(new ProcessStartInfo {
                    FileName=Path.Combine(Util.Root,"bin","ClipStudio.exe"),
                    WorkingDirectory=Util.Root, UseShellExecute=false, CreateNoWindow=true,
                    Arguments=background?"--updated --background":"--updated"
                });
                return 0;
            }
            catch (Exception ex)
            {
                Util.Log(ex.ToString());
                if (!test) MessageBox.Show(ex.Message, "ClipStudio", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
        }
    }
}
