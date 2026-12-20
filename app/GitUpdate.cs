using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace ClipStudio
{
    // Runs once under the application's single-instance mutex, before the
    // HTTP listener opens. No browser endpoint can initiate an installation.
    internal sealed class GitUpdate
    {
        private sealed class Info
        {
            public string Current, Latest;
        }

        private const string Remote = "origin";
        private const string Branch = "main";
        private const string Ref = "refs/remotes/" + Remote + "/" + Branch;
        private const string Archive = "MinGit-2.56.1.2-64-bit.zip";
        private const string Download = "https://github.com/git-for-windows/git/releases/download/v2.56.1.windows.2/" + Archive;
        private const string Digest = "E9A9CAD9BE796C049D2BF709AADB728D85615011675B8E0C67548BDA66F30D28";
        private static readonly string Cache = Path.Combine(Util.Root, ".work", "git-tools");
        private readonly string git;

        private static string Run(string program, string directory, string[] args, string error, int seconds=30)
        {
            var start=Binaries.Command(program,args);
            start.WorkingDirectory=directory;
            var env=start.EnvironmentVariables;
            foreach (var key in new[]{"GIT_DIR","GIT_WORK_TREE","GIT_INDEX_FILE","GIT_OBJECT_DIRECTORY",
                "GIT_ALTERNATE_OBJECT_DIRECTORIES","GIT_CONFIG_COUNT","GIT_CONFIG_PARAMETERS","GIT_ASKPASS"})
                env.Remove(key);
            env["GIT_TERMINAL_PROMPT"]="0";
            env["GCM_INTERACTIVE"]="Never";
            env["GIT_SSH_COMMAND"]="ssh -o BatchMode=yes";
            env["LC_ALL"]="C";
            using (var proc=Process.Start(start))
            {
                var output=proc.StandardOutput.ReadToEndAsync();
                var diagnostic=proc.StandardError.ReadToEndAsync();
                if (!proc.WaitForExit(seconds*1000))
                {
                    try { proc.Kill(); } catch { }
                    throw new UserError("Время ожидания истекло. Проверьте подключение и повторите попытку.");
                }
                // A Git diagnostic can include a private remote URL. Never return
                // the raw output to the page or write it to the application log.
                if (proc.ExitCode!=0)
                {
                    if (diagnostic.Result.Contains("dubious ownership"))
                        throw new UserError("Git не доверяет владельцу этой папки. Проверьте владельца репозитория.");
                    throw new UserError(error);
                }
                return output.Result.TrimEnd('\r','\n');
            }
        }

        private static bool Verified(string archive)
        {
            if (!File.Exists(archive)) return false;
            try
            {
                using (var sha=SHA256.Create())
                using (var file=File.OpenRead(archive))
                    return BitConverter.ToString(sha.ComputeHash(file)).Replace("-","")==Digest;
            }
            catch (UnauthorizedAccessException) { return false; }
            catch (IOException) { return false; }
        }

        private static string FindGit()
        {
            string portable=Path.Combine(Cache,"git-2.56.1.2");
            string exe=Path.Combine(portable,"cmd","git.exe");
            var installed=Util.FindTool("git","Git.Git");
            if (installed!=null) return installed;
            foreach (var path in new[] {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"Git","cmd","git.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","Git","cmd","git.exe"),exe
            }) if (File.Exists(path)) return path;
            const string install="Не удалось подготовить Git. Установите Git for Windows и повторите проверку.";
            if (!Environment.Is64BitOperatingSystem || Directory.Exists(portable)) throw new UserError(install);
            string scratch=Path.Combine(Cache,Util.Id());
            Directory.CreateDirectory(scratch);
            try
            {
                string archive=Path.Combine(Util.Root,".work",Archive);
                if (!Verified(archive))
                {
                    string curl=Path.Combine(Environment.SystemDirectory,"curl.exe");
                    if (!File.Exists(curl)) throw new UserError(install);
                    archive=Path.Combine(scratch,Archive);
                    Run(curl,scratch,new[]{"-q","--silent","--show-error","--fail","--location","--proto","=https",
                        "--proto-redir","=https","--connect-timeout","15","--max-time","150","--output",archive,Download},install,160);
                    if (!Verified(archive)) throw new UserError("Контрольная сумма MinGit не совпала. Установка отменена.");
                }
                string unpacked=Path.Combine(scratch,"git");
                ZipFile.ExtractToDirectory(archive,unpacked);
                if (!File.Exists(Path.Combine(unpacked,"cmd","git.exe"))) throw new UserError(install);
                Directory.Move(unpacked,portable);
                return exe;
            }
            finally { Clean(scratch); }
        }

        private static void Clean(string path)
        {
            try
            {
                if (Path.GetDirectoryName(Path.GetFullPath(path))==Cache && Regex.IsMatch(Path.GetFileName(path),"^[a-f0-9]{32}$"))
                    Directory.Delete(path,true);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private GitUpdate() { git=FindGit(); }

        private string Git(params string[] args)
        {
            var options=new[]{"-c","http.sslBackend=schannel","-c","core.hooksPath="+Path.Combine(Cache,"no-hooks")};
            bool fetch=args[0]=="fetch", probe=args[0]=="ls-remote";
            string error=fetch || probe ? "Не удалось скачать обновление. Проверьте подключение к интернету." :
                args[0]=="merge" ? "Не удалось заменить файлы. Проверьте местные изменения и закройте программы, которые используют эти файлы." :
                "Не удалось проверить версию ClipStudio.";
            return Run(git,Util.Root,options.Concat(args).ToArray(),error,fetch?150:probe?5:30);
        }

        private bool Dirty()
        {
            return Git("status","--porcelain=v1","--untracked-files=no").Length>0 ||
                Git("ls-files","--others","--exclude-standard","--","app","web").Length>0;
        }

        private void CheckBranch()
        {
            string root=Path.GetFullPath(Git("rev-parse","--show-toplevel"));
            if (!String.Equals(root,Util.Root,StringComparison.OrdinalIgnoreCase) || Git("branch","--show-current")!=Branch)
                throw new UserError("Обновление доступно только в основной ветке проекта.");
        }

        private Info Inspect()
        {
            CheckBranch();
            string current=Git("rev-parse","--verify","HEAD");
            string remoteRef="refs/heads/"+Branch;
            string[] row=Git("ls-remote","--refs","--exit-code",Remote,remoteRef).Split('\t');
            if (row.Length!=2 || row[1]!=remoteRef || !Regex.IsMatch(row[0],"^[0-9a-f]{40}$"))
                throw new UserError("Не удалось определить доступную версию ClipStudio.");
            string latest=row[0];
            if (current==latest) return null;
            // Locally developed versions may already contain the remote tip.
            if (Git("for-each-ref","--format=%(objectname)",Ref)==latest &&
                Git("merge-base",current,latest)==latest) return null;
            if (Dirty()) throw new UserError("Есть локальные изменения кода. Сохраните их в Git перед обновлением.");
            return new Info { Current=current, Latest=latest };
        }

        private void Install(Info info)
        {
            Git("fetch","--quiet","--no-tags","--no-recurse-submodules",Remote,"refs/heads/"+Branch+":"+Ref);
            if (Git("rev-parse",Ref)!=info.Latest)
                throw new UserError("На сервере уже другая версия. Проверка повторится при следующем запуске.");
            if (Git("merge-base",info.Current,info.Latest)!=info.Current)
                throw new UserError("В этой копии ClipStudio есть свои изменения. Сначала объедините их с новой версией.");
            var files=Git("ls-tree","-r","--name-only","-z",info.Latest).Split('\0');
            if (files.Any(f=>Regex.IsMatch(f,@"^(\.work|bin|data|exports|tools/speech)(/|$)",RegexOptions.IgnoreCase)))
                throw new UserError("Новая версия затрагивает локальные папки ClipStudio. Установка отменена.");
            string scratch=Path.Combine(Cache,Util.Id());
            string stage=Path.Combine(scratch,"project");
            string archive=Path.Combine(scratch,"source.zip");
            Directory.CreateDirectory(scratch);
            try
            {
                // Compile the exact reviewed commit before touching the checkout.
                Git("archive","--format=zip","--output="+archive,info.Latest);
                ZipFile.ExtractToDirectory(archive,stage);
                string candidate=Path.Combine(stage,"bin","ClipStudio.exe");
                const string failed="Новая версия не собралась. Текущие файлы и программа сохранены.";
                foreach (string file in new[]{"build.cmd","Start.cmd",@"web\index.html",@"web\editor.js",@"app\Program.cs"})
                    if (!File.Exists(Path.Combine(stage,file))) throw new UserError(failed);
                Run(Path.Combine(Environment.SystemDirectory,"cmd.exe"),stage,new[]{"/d","/c","build.cmd"},failed,120);
                if (!File.Exists(candidate) || System.Reflection.AssemblyName.GetAssemblyName(candidate).Name!="ClipStudio")
                    throw new UserError(failed);
                CheckBranch();
                if (Git("rev-parse","HEAD")!=info.Current || Git("rev-parse",Ref)!=info.Latest || Dirty())
                    throw new UserError("Во время сборки изменились файлы или ветка. Проверьте обновления заново.");
                string live=Path.Combine(Util.Root,"bin","ClipStudio.exe");
                string backup=Path.Combine(Cache,"previous.exe");
                bool existed=File.Exists(live);
                if (existed) File.Replace(candidate,live,backup,true);
                else File.Move(candidate,live);
                try
                {
                    Git("merge","--quiet","--ff-only","--no-edit","--no-overwrite-ignore",info.Latest);
                }
                catch
                {
                    if (existed) File.Replace(backup,live,null,true);
                    else File.Move(live,candidate);
                    throw;
                }
            }
            finally { Clean(scratch); }
        }

        // Never block offline editing. Only the main thread may ask the user
        // or install code. A late network reply cannot change a running app.
        internal static bool OnStartup(Func<bool> confirm,Action<string> failed)
        {
            string metadata=Path.Combine(Util.Root,".git");
            if (!Directory.Exists(metadata) && !File.Exists(metadata)) return false;
            bool accepted=false;
            try
            {
                GitUpdate updater=null;
                var probe=Task.Run(delegate
                {
                    updater=new GitUpdate();
                    return updater.Inspect();
                });
                if (!probe.Wait(6000)) return false;
                var info=probe.Result;
                if (info==null || !confirm()) return false;
                accepted=true;
                updater.Install(info);
                return true;
            }
            catch (Exception ex)
            {
                var cause=ex.GetBaseException();
                Util.Log("Git update: "+cause.Message);
                if (accepted) failed(cause is UserError ? cause.Message : "Не удалось установить обновление. Проверьте права на папку и свободное место.");
                return false;
            }
        }
    }
}
