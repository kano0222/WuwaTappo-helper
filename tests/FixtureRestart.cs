using Microsoft.Win32.SafeHandles;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace Tappo {
    internal static partial class UpdateInstaller {
        static partial void ConfigureFixtureLaunch(ProcessStartInfo info) {
            // ShellExecute can reset the error mode before the new image reaches Main.
            info.UseShellExecute=false;
            info.CreateNoWindow=true;
        }
        static partial void ObserveRestart(Process process,string root) {FixtureRestart.Publish(process,root);}
    }

    // The updater can exit before the restarted image reaches any managed code.
    internal sealed class FixtureRestart : IDisposable {
        sealed class Request {
            public int pid;
            public long created;
            public object context;
        }
        sealed class Response {
            public int pid,updaterPid;
            public long handle;
            public string path,arguments,workingDirectory,error;
            public bool useShellExecute;
        }
        const string RequestFile="restart-observer.json",ResponseFile="restart-handle.json";
        readonly string root;
        readonly DateTime since=DateTime.UtcNow;
        SafeProcessHandle handle;
        internal int Pid {get;private set;}
        internal int UpdaterPid {get;private set;}
        internal string Image {get;private set;}
        internal string Arguments {get;private set;}
        internal string WorkingDirectory {get;private set;}
        internal bool UseShellExecute {get;private set;}
        internal bool Published {get{return File.Exists(Path.Combine(root,ResponseFile));}}
        internal bool Observed {get{return handle!=null;}}
        internal bool Read {get;private set;}

        [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll",SetLastError=true)] static extern SafeProcessHandle OpenProcess(uint access,bool inherit,int pid);
        [DllImport("kernel32.dll",SetLastError=true)] static extern bool DuplicateHandle(IntPtr source,IntPtr handle,IntPtr target,out IntPtr duplicate,uint access,bool inherit,uint options);
        [DllImport("kernel32.dll",SetLastError=true)] static extern bool GetProcessTimes(SafeProcessHandle process,out long created,out long exited,out long kernel,out long user);
        [DllImport("kernel32.dll",SetLastError=true)] static extern uint GetProcessId(SafeProcessHandle process);
        [DllImport("kernel32.dll",SetLastError=true)] static extern uint WaitForSingleObject(SafeProcessHandle process,uint milliseconds);
        [DllImport("kernel32.dll",SetLastError=true)] static extern bool GetExitCodeProcess(SafeProcessHandle process,out int code);
        [DllImport("kernel32.dll",SetLastError=true,CharSet=CharSet.Unicode)]
        static extern bool QueryFullProcessImageName(SafeProcessHandle process,uint flags,StringBuilder name,ref int size);
        [DllImport("kernel32.dll",SetLastError=true)] static extern bool TerminateProcess(SafeProcessHandle process,uint code);
        [DllImport("kernel32.dll")] static extern uint GetErrorMode();
        [DllImport("kernel32.dll")] static extern uint SetErrorMode(uint mode);
        [DllImport("kernel32.dll")] static extern uint GetConsoleCP();

        internal const uint UnattendedMode=0x0001|0x0002|0x8000; // FAILCRITICALERRORS, NOGPFAULTERRORBOX, NOOPENFILEERRORBOX
        static uint initialErrorMode;
        internal static void ConfigureErrorMode() {
            initialErrorMode=GetErrorMode();
            SetErrorMode(initialErrorMode|UnattendedMode);
        }

        internal static object LaunchContext() {
            var hashes=new Dictionary<string,string>();
            using(var sha=SHA256.Create()) {
                foreach(var name in new[]{"PATH","TEMP","TMP","SystemRoot","USERPROFILE","LOCALAPPDATA","__COMPAT_LAYER",
                    "COMPLUS_Version","COMPLUS_ApplicationMigrationRuntimeActivationConfigPath","COR_ENABLE_PROFILING","COR_PROFILER",
                    "COR_PROFILER_PATH","DOTNET_ROOT"}) {
                    var value=Environment.GetEnvironmentVariable(name);
                    hashes[name]=value==null?null:BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(value))).Replace("-","");
                }
            }
            using(var process=Process.GetCurrentProcess())
                return new {pid=process.Id,created=process.StartTime.ToUniversalTime().ToString("o"),sessionId=process.SessionId,
                    environmentHashes=hashes,workingDirectory=Environment.CurrentDirectory,baseDirectory=AppDomain.CurrentDomain.BaseDirectory,
                    interactive=Environment.UserInteractive,consoleCodePage=GetConsoleCP(),initialErrorMode,errorMode=GetErrorMode(),
                    osVersion=Environment.OSVersion.Version.ToString(),is64Bit=Environment.Is64BitProcess};
        }

        internal static int Apply(string stage) {
            RuntimeStore.AtomicWrite(Path.Combine(stage,"updater-launch-context.json"),LaunchContext());
            return UpdateInstaller.Apply(stage,(message,title)=>
                RuntimeStore.Append(Path.Combine(stage,"fixture-errors.log"),title+" "+message+"\n"));
        }

        internal FixtureRestart(string root,string image) {
            this.root=root;
            Image=image;
            using(var observer=Process.GetCurrentProcess())
                RuntimeStore.AtomicWrite(Path.Combine(root,RequestFile),
                    new Request {pid=observer.Id,created=observer.StartTime.ToUniversalTime().ToFileTimeUtc(),context=LaunchContext()});
        }

        internal static void Publish(Process process,string root) {
            var requestPath=Path.Combine(root,RequestFile);
            if(!File.Exists(requestPath))return;
            var response=new Response();
            try {
                if(process==null)throw new InvalidOperationException("restart returned no process handle");
                var request=Json.Decode<Request>(RuntimeStore.ReadText(requestPath));
                response.pid=process.Id;
                response.path=Path.GetFullPath(process.StartInfo.FileName);
                response.arguments=process.StartInfo.Arguments;
                response.workingDirectory=process.StartInfo.WorkingDirectory;
                response.useShellExecute=process.StartInfo.UseShellExecute;
                using(var updater=Process.GetCurrentProcess())response.updaterPid=updater.Id;
                using(var observer=OpenProcess(0x1040,false,request.pid)) { // QUERY_LIMITED_INFORMATION | DUP_HANDLE
                    long created,exited,kernel,user;
                    if(observer.IsInvalid||!GetProcessTimes(observer,out created,out exited,out kernel,out user)||created!=request.created)
                        throw new InvalidOperationException("restart observer process identity changed");
                    IntPtr remote;
                    if(!DuplicateHandle(GetCurrentProcess(),process.Handle,observer.DangerousGetHandle(),out remote,0,false,2))
                        throw new Win32Exception();
                    response.handle=remote.ToInt64();
                    try {RuntimeStore.AtomicWrite(Path.Combine(root,ResponseFile),response);}
                    catch {
                        IntPtr local;
                        if(DuplicateHandle(observer.DangerousGetHandle(),remote,GetCurrentProcess(),out local,0,false,3))
                            using(var closed=new SafeProcessHandle(local,true)) {}
                        throw;
                    }
                }
            } catch(Exception error) {
                response.handle=0;
                response.error=error.Message;
                RuntimeStore.AtomicWrite(Path.Combine(root,ResponseFile),response);
            }
        }

        internal void Attach() {
            Read=true;
            var response=Json.Decode<Response>(RuntimeStore.ReadText(Path.Combine(root,ResponseFile)));
            Pid=response.pid;
            UpdaterPid=response.updaterPid;
            Arguments=response.arguments;
            WorkingDirectory=response.workingDirectory;
            UseShellExecute=response.useShellExecute;
            if(response.error!=null||response.handle==0)
                throw new InvalidOperationException("restart handle was not captured: "+response.error);
            handle=new SafeProcessHandle(new IntPtr(response.handle),true);
            if(!string.Equals(Image,response.path,StringComparison.OrdinalIgnoreCase)||GetProcessId(handle)!=Pid) {
                Dispose();
                throw new InvalidOperationException("restart handle does not match the fixture image and PID");
            }
        }

        internal bool WaitForExit(int milliseconds) {
            var result=WaitForSingleObject(handle,(uint)milliseconds);
            if(result==0)return true;
            if(result==258)return false;
            throw new Win32Exception();
        }

        internal bool StopStalledFixture() {
            // Only the original process handle, inside this marked test installation. Never look up a PID to kill.
            if(WaitForExit(0)||!File.Exists(Path.Combine(root,"update-test-mode")))return false;
            int size=32768;
            var path=new StringBuilder(size);
            if(!QueryFullProcessImageName(handle,0,path,ref size)||
                !string.Equals(path.ToString(),Path.Combine(root,"WuwaTappoHelper.exe"),StringComparison.OrdinalIgnoreCase))return false;
            return TerminateProcess(handle,1460); // ERROR_TIMEOUT, not a natural exit code
        }

        internal int ExitCode {
            get {int code;if(!GetExitCodeProcess(handle,out code))throw new Win32Exception();return code;}
        }
        internal DateTime StartTime {get{return ProcessTime(false);}}
        internal DateTime ExitTime {get{return ProcessTime(true);}}
        DateTime ProcessTime(bool exit) {
            long created,exited,kernel,user;
            if(!GetProcessTimes(handle,out created,out exited,out kernel,out user))throw new Win32Exception();
            return DateTime.FromFileTimeUtc(exit?exited:created);
        }

        internal void SaveFailureEvents() {
            var timestamp=since.ToString("yyyy-MM-ddTHH:mm:ss.fffZ",CultureInfo.InvariantCulture);
            SaveEvents("System","(EventID=26)",timestamp);
            SaveEvents("Application","(EventID=26 or EventID=33 or EventID=59 or EventID=1000 or EventID=1001 or EventID=1026 or Provider[@Name='Microsoft-Windows-User-Loader'])",timestamp);
            SaveEvents("Microsoft-Windows-User-Loader/Operational","Level<=4",timestamp);
            SaveEvents("Microsoft-Windows-CodeIntegrity/Operational","Level<=4",timestamp);
            SaveEvents("Microsoft-Windows-WER-PayloadHealth/Operational","Level<=4",timestamp);
        }

        void SaveEvents(string channel,string filter,string timestamp) {
            var evidence=Path.Combine(root,"restart-events.jsonl");
            var query=new EventLogQuery(channel,PathType.LogName,"*[System["+filter+" and TimeCreated[@SystemTime >= '"+timestamp+"']]]");
            try {
                int matches=0;
                using(var reader=new EventLogReader(query)) {
                    EventRecord entry;
                    while((entry=reader.ReadEvent())!=null)using(entry) {
                        var xml=entry.ToXml();
                        if(xml.IndexOf(Path.GetFileName(Image),StringComparison.OrdinalIgnoreCase)<0&&
                            !(Pid>0&&entry.ProcessId==Pid))continue;
                        RuntimeStore.Append(evidence,Json.Encode(new {channel,xml})+"\n");
                        matches++;
                    }
                }
                RuntimeStore.Append(evidence,Json.Encode(new {channel,matches})+"\n");
            } catch(EventLogException error) {
                RuntimeStore.Append(evidence,Json.Encode(new {channel,error=error.Message})+"\n");
            } catch(UnauthorizedAccessException error) {
                RuntimeStore.Append(evidence,Json.Encode(new {channel,error=error.Message})+"\n");
            }
        }

        public void Dispose() {
            if(handle!=null) {handle.Dispose();handle=null;}
        }
    }
}
