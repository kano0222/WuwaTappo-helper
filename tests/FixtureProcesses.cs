using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace Tappo {
    internal sealed class FixtureProcesses {
        sealed class Child {
            internal string path,arguments,workingDirectory;
            internal Process process;
        }
        sealed class Started {
            public int pid;
            public long created;
        }

        readonly string root,log;
        readonly List<Child> children=new List<Child>();
        FixtureRestart restart;

        internal FixtureProcesses(string root) {
            this.root=root;
            Directory.CreateDirectory(root);
            log=root+".processes.jsonl";
        }

        void Record(object entry) {RuntimeStore.Append(log,Json.Encode(entry)+"\n");}

        internal Process Start(ProcessStartInfo info) {
            var child=Expect(info.FileName,info.Arguments,info.WorkingDirectory);
            child.process=Process.Start(info);
            if(child.process==null)throw new InvalidOperationException("fixture process did not start: "+child.path);
            return RecordStarted(child);
        }

        Child Expect(string path,string arguments,string workingDirectory) {
            var child=new Child {path=Path.GetFullPath(path),arguments=arguments,workingDirectory=string.IsNullOrEmpty(workingDirectory)?Environment.CurrentDirectory:workingDirectory};
            children.Add(child);
            Record(new {eventName="launch-requested",at=DateTimeOffset.UtcNow,child.path,child.arguments,child.workingDirectory});
            return child;
        }

        internal void ExpectIndirect(string path,string arguments,string workingDirectory) {
            Expect(path,arguments,workingDirectory);
        }

        internal FixtureRestart ExpectRestart(string path,string workingDirectory) {
            Record(new {eventName="launch-requested",at=DateTime.UtcNow,path,arguments="",workingDirectory});
            return restart=new FixtureRestart(workingDirectory,path);
        }

        internal void AttachRestart() {
            restart.Attach();
            Record(new {eventName="started",at=DateTime.UtcNow,path=restart.Image,arguments="",pid=restart.Pid,parentPid=restart.UpdaterPid});
        }

        Process RecordStarted(Child child) {
            Record(new {eventName="started",at=DateTimeOffset.UtcNow,child.path,child.arguments,child.workingDirectory,pid=child.process.Id});
            return child.process;
        }

        internal Process Attach(string path,string marker) {
            var child=children.Find(item=>item.path==path&&item.process==null);
            if(child==null)throw new InvalidOperationException("unexpected fixture process: "+path);
            var started=Json.Decode<Started>(RuntimeStore.ReadText(marker));
            var process=Process.GetProcessById(started.pid);
            try {
                // Hold the exact OS process while checking identity and until exit is observed.
                if(process.Handle==IntPtr.Zero||process.StartTime.ToUniversalTime().ToFileTimeUtc()!=started.created||
                    !string.Equals(process.MainModule.FileName,path,StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("fixture process identity changed: "+path);
            } catch {process.Dispose();throw;}
            child.process=process;
            RecordStarted(child);
            File.WriteAllText(marker+".ack","ok");
            return process;
        }

        internal static bool PublishAndWait(string marker) {
            using(var process=Process.GetCurrentProcess())
                RuntimeStore.AtomicWrite(marker,new {pid=process.Id,created=process.StartTime.ToUniversalTime().ToFileTimeUtc()});
            var wait=Stopwatch.StartNew();
            while(!File.Exists(marker+".ack")&&wait.ElapsedMilliseconds<10000)Thread.Sleep(20);
            return File.Exists(marker+".ack");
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
                    if(restart.Observed&&restart.WaitForExit(3000)) {
                        int code=restart.ExitCode;
                        Record(new {eventName="exited",at=restart.ExitTime,path=restart.Image,arguments="",
                            pid=restart.Pid,exitCode=code,exitHex="0x"+unchecked((uint)code).ToString("X8"),forced=false});
                    } else {
                        Record(new {eventName="exit-unobserved",at=DateTime.UtcNow,path=restart.Image,arguments="",pid=restart.Pid});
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
