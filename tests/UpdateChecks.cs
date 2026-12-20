using System;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace ClipStudio
{
    // The test runner lives in a disposable clone, so the updater is tested
    // against a real Git remote without a network or the user's working tree.
    internal static class UpdateChecks
    {
        private static string git;
        private static string Run(string folder,string exe,params string[] args)
        {
            var start=Binaries.Command(exe,args);
            start.WorkingDirectory=folder;
            var env=start.EnvironmentVariables;
            env["PATH"]=Path.GetDirectoryName(git)+";"+env["PATH"];
            env["GIT_CONFIG_NOSYSTEM"]="1";
            env["GIT_CONFIG_GLOBAL"]=Path.Combine(Util.Data,"empty.gitconfig");
            env["GIT_AUTHOR_NAME"]=env["GIT_COMMITTER_NAME"]="ClipStudio Test";
            env["GIT_AUTHOR_EMAIL"]=env["GIT_COMMITTER_EMAIL"]="test@example.invalid";
            foreach (var key in new[]{"GIT_DIR","GIT_WORK_TREE","GIT_INDEX_FILE","GIT_CONFIG_COUNT","GIT_CONFIG_PARAMETERS"})
                env.Remove(key);
            using (var proc=Process.Start(start))
            {
                var output=proc.StandardOutput.ReadToEndAsync();
                var error=proc.StandardError.ReadToEndAsync();
                if (!proc.WaitForExit(30000)) { proc.Kill(); throw new Exception("Update test timeout"); }
                if (proc.ExitCode!=0) throw new Exception("Update test: "+error.Result);
                return output.Result.Trim();
            }
        }
        private static void Check(bool success,string label)
        {
            if (!success) throw new Exception(label);
            Console.WriteLine("[ok] "+label);
        }
        private static void Put(string root,string name,string text)
        {
            string path=Path.Combine(root,name);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path,text,Util.Utf8);
        }
        private static void Commit(string root)
        {
            Run(root,git,"add","-A");
            Run(root,git,"commit","-qm","fixture");
        }

        internal static int Probe(string mode)
        {
            if (Path.GetFileName(Util.Root)!="update-fixture" || !File.Exists(Path.Combine(Util.Root,".git","config"))) return 2;
            bool asked=false,failed=false;
            bool installed=GitUpdate.OnStartup(delegate { asked=true; return mode=="accept"; },
                delegate(string reason) { failed=true; });
            Console.WriteLine(failed?"failed":installed?"installed":asked?"declined":"unchanged");
            return 0;
        }

        internal static void Verify(string project)
        {
            git=Util.FindTool("git","Git.Git") ??
                Path.Combine(project,@".work\git-tools\git-2.56.1.2\cmd\git.exe");
            if (!File.Exists(git)) {Console.WriteLine("[skip] Git unavailable for local update fixtures.");return;}
            string remote=Path.Combine(Util.Data,"Git источник"),local=Path.Combine(Util.Data,"update-fixture");
            try { Exercise(project,remote,local); }
            finally
            {
                // Loose Git objects are read-only on Windows. The outer runner
                // removes its temporary data folder after these tests.
                foreach (string repo in new[]{remote,local})
                {
                    string objects=Path.Combine(repo,".git","objects");
                    if (!Directory.Exists(objects)) continue;
                    foreach (var file in Directory.EnumerateFiles(objects,"*",SearchOption.AllDirectories))
                        File.SetAttributes(file,File.GetAttributes(file) & ~FileAttributes.ReadOnly);
                }
            }
        }

        private static void Exercise(string project,string remote,string local)
        {
            Directory.CreateDirectory(remote);
            Run(remote,git,"init","-q","-b","main");
            Put(remote,".gitignore","/.work/\n/bin/\n/data/\n/exports/\n/tools/speech/\n");
            Put(remote,"Start.cmd","@echo off");
            File.Copy(Path.Combine(project,"build.cmd"),Path.Combine(remote,"build.cmd"));
            const string app="class Program { public static void Main() {} }";
            Put(remote,@"app\Program.cs",app);
            Put(remote,@"web\editor.js","// original");
            Put(remote,@"web\index.html","old");
            Commit(remote);
            Run(Util.Data,git,"clone","-q","--no-hardlinks",remote,local);
            string runner=System.Reflection.Assembly.GetExecutingAssembly().Location;
            string live=Path.Combine(local,@"bin\ClipStudio.exe"), probe=Path.Combine(local,@"bin\Probe.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(live));
            File.Copy(runner,live);
            File.Copy(runner,probe);
            string[] paths={@"data\original",@"exports\old.mp4",@"tools\speech\model\keep"};
            foreach (var path in paths) Put(local,path,"saved");
            Func<string> head=()=>Run(local,git,"rev-parse","HEAD");
            Func<string,string> check=answer=>Run(local,probe,"--update-probe",answer);
            string initial=head();
            Check(check("accept")=="unchanged","No startup prompt when up to date");
            Put(remote,@"web\index.html","new");
            Commit(remote);
            Check(check("decline")=="declined" && head()==initial,"Declining an update leaves HEAD untouched");
            Put(local,@"web\index.html","my edits");
            Check(check("accept")=="unchanged" && File.ReadAllText(Path.Combine(local,@"web\index.html"))=="my edits",
                "Local edits prevent automatic installation");
            Put(local,@"web\index.html","old");
            Check(Run(local,live,"--update-probe","accept")=="installed" && head()==Run(remote,git,"rev-parse","HEAD")
                && File.ReadAllText(Path.Combine(local,@"web\index.html"))=="new"
                && System.Reflection.AssemblyName.GetAssemblyName(live).Name=="ClipStudio"
                && paths.All(p=>File.ReadAllText(Path.Combine(local,p))=="saved"),
                "Startup update builds and replaces its own executable while preserving user data");
            string updated=head();
            byte[] binary=File.ReadAllBytes(live);
            Put(remote,@"app\Program.cs","invalid build");
            Commit(remote);
            Check(check("accept")=="failed" && head()==updated && binary.SequenceEqual(File.ReadAllBytes(live)),
                "Broken release changes neither checkout nor binary");
            Put(remote,@"app\Program.cs",app);
            Put(remote,@"data\original","changed");
            Run(remote,git,"add","-f","data/original");
            Commit(remote);
            Check(check("accept")=="failed" && head()==updated && paths.All(p=>File.ReadAllText(Path.Combine(local,p))=="saved"),
                "Update cannot overwrite protected folders");
            Run(local,git,"remote","set-url","origin",Path.Combine(Util.Data,"missing-remote"));
            Check(check("accept")=="unchanged" && head()==updated,"Offline startup keeps the installed version");
        }
    }
}
