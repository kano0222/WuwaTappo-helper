using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace Tappo {
    internal sealed class FixtureProcesses {
        sealed class Child {
            internal string path,arguments,workingDirectory;
            internal bool useShellExecute,createNoWindow;
            internal Process process;
        }

        readonly string root,log;
        readonly List<Child> children=new List<Child>();
        FixtureRestart restart;
        bool restartExitRecorded;

        internal FixtureProcesses(string root) {
            this.root=root;
            Directory.CreateDirectory(root);
            log=root+".processes.jsonl";
        }

        void Record(object entry) {RuntimeStore.Append(log,Json.Encode(entry)+"\n");}

        internal Process Start(ProcessStartInfo info,Func<Process> launch=null) {
            var child=new Child {path=Path.GetFullPath(info.FileName),arguments=info.Arguments,
                workingDirectory=string.IsNullOrEmpty(info.WorkingDirectory)?Environment.CurrentDirectory:info.WorkingDirectory,
                useShellExecute=info.UseShellExecute,createNoWindow=info.CreateNoWindow};
            children.Add(child);
            Record(new {eventName="launch-requested",at=DateTimeOffset.UtcNow,child.path,child.arguments,child.workingDirectory,
                child.useShellExecute,child.createNoWindow});
            child.process=launch==null?Process.Start(info):launch();
            if(child.process==null)throw new InvalidOperationException("fixture process did not start: "+child.path);
            return RecordStarted(child);
        }

        internal FixtureRestart ExpectRestart(string path,string workingDirectory) {
            Record(new {eventName="launch-requested",at=DateTime.UtcNow,path,arguments="",workingDirectory});
            return restart=new FixtureRestart(workingDirectory,path);
        }

        internal void AttachRestart() {
            restart.Attach();
            Record(new {eventName="started",at=restart.StartTime,observedAt=DateTime.UtcNow,path=restart.Image,
                arguments=restart.Arguments,workingDirectory=restart.WorkingDirectory,useShellExecute=restart.UseShellExecute,
                pid=restart.Pid,parentPid=restart.UpdaterPid});
        }

        internal bool WaitForRestartExit(int milliseconds,string phase,bool forced=false) {
            if(restartExitRecorded)return true;
            if(!restart.WaitForExit(milliseconds)) {
                Record(new {eventName="restart-wait-timeout",at=DateTime.UtcNow,phase,waitMs=milliseconds,path=restart.Image,pid=restart.Pid});
                return false;
            }
            int code=restart.ExitCode;
            Record(new {eventName="exited",at=restart.ExitTime,observedAt=DateTime.UtcNow,phase,path=restart.Image,
                arguments=restart.Arguments,pid=restart.Pid,exitCode=code,exitHex="0x"+unchecked((uint)code).ToString("X8"),forced});
            restartExitRecorded=true;
            return true;
        }

        Process RecordStarted(Child child) {
            Record(new {eventName="started",at=child.process.StartTime.ToUniversalTime(),observedAt=DateTime.UtcNow,
                child.path,child.arguments,child.workingDirectory,pid=child.process.Id});
            return child.process;
        }

        internal void Finish(bool passed,params string[] quitFolders) {
            var failures=new List<Exception>();
            foreach(var folder in quitFolders) {
                try {if(Directory.Exists(folder))File.WriteAllText(Path.Combine(folder,"quit"),"quit");}
                catch(Exception error) {failures.Add(error);}
            }
            foreach(var child in children) {
                try {
                    if(child.process==null) {
                        Record(new {eventName="exit-unobserved",at=DateTimeOffset.UtcNow,child.path,child.arguments});
                        if(passed)failures.Add(new InvalidOperationException("fixture process was never observed: "+child.path));
                        continue;
                    }
                    var process=child.process;
                    bool forced=!process.WaitForExit(3000);
                    if(forced) {
                        try {process.Kill();}catch(InvalidOperationException) {if(!process.HasExited)throw;}
                        if(!process.WaitForExit(5000))throw new TimeoutException("fixture process did not exit: "+child.path);
                        if(passed)failures.Add(new TimeoutException("fixture process required termination: "+child.path));
                    }
                    int code=process.ExitCode;
                    Record(new {eventName="exited",at=process.ExitTime.ToUniversalTime(),child.path,child.arguments,
                        pid=process.Id,exitCode=code,exitHex="0x"+unchecked((uint)code).ToString("X8"),forced});
                } catch(Exception error) {failures.Add(error);}
                finally {if(child.process!=null)child.process.Dispose();}
            }
            if(restart!=null) {
                try {
                    if(!restart.Read&&restart.Published)AttachRestart();
                    // Keep the validated handle through a bounded grace period without overwriting the child's natural exit code.
                    if(restart.Observed&&!WaitForRestartExit(passed?3000:10000,"cleanup")) {
                        bool forced=restart.StopStalledFixture();
                        if(forced)failures.Add(new TimeoutException("restart fixture required termination: "+restart.Pid));
                        WaitForRestartExit(forced?3000:0,"final",forced);
                    }
                    if(!restartExitRecorded) {
                        Record(new {eventName="exit-unobserved",at=DateTime.UtcNow,path=restart.Image,pid=restart.Pid,
                            reason=restart.Observed?"still-running":"handle-unavailable"});
                        if(passed)failures.Add(new InvalidOperationException("restart fixture exit was not observed"));
                    }
                } catch(Exception error) {failures.Add(error);}
                finally {restart.Dispose();}
                if(!passed||failures.Count!=0)
                    try {restart.SaveFailureEvents();}catch(Exception error) {failures.Add(error);}
            }
            if(passed&&failures.Count==0) {
                try {
                    DeleteWhenReleased();
                    File.Delete(log);
                    return;
                } catch(Exception error) {failures.Add(error);}
            }
            Console.Error.WriteLine("Fixture retained: "+root+" (process log: "+log+")");
            foreach(var failure in failures)Console.Error.WriteLine(failure);
            if(passed)throw new AggregateException("fixture cleanup failed",failures);
        }

        void DeleteWhenReleased() {
            var wait=Stopwatch.StartNew();
            for(;;) {
                try {Directory.Delete(root,true);return;}
                catch(IOException) {if(wait.ElapsedMilliseconds>=5000)throw;}
                catch(UnauthorizedAccessException) {if(wait.ElapsedMilliseconds>=5000)throw;}
                Thread.Sleep(50);
            }
        }
    }
}
