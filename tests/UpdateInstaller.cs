using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Tappo {
    internal sealed class PackageHandler : HttpMessageHandler {
        internal byte[] Data; internal HttpStatusCode Code=HttpStatusCode.OK;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token) {
            token.ThrowIfCancellationRequested();
            if(request.RequestUri.Scheme!="https"||request.Headers.Authorization!=null)throw new Exception("unexpected package request");
            return Task.FromResult(new HttpResponseMessage(Code) {Content=new ByteArrayContent(Data)});
        }
    }
    internal static class InstallerChecks {
        static int checks;
        static void Check(bool value,string message) {if(!value)throw new Exception(message);checks++;}
        static void Reject(Action action,string message) {bool rejected=false;try {action();}catch {rejected=true;}Check(rejected,message);}
        static string Stage(string root) {var stage=Path.Combine(root,"runtime","updates",Guid.NewGuid().ToString("N"));Directory.CreateDirectory(stage);return stage;}
        static void Package(string path,string bad=null) {
            using(var zip=ZipFile.Open(path,ZipArchiveMode.Create)) {
                foreach(var name in UpdateInstaller.Files) {
                    if(bad=="missing"&&name=="LICENSE")continue;
                    using(var output=zip.CreateEntry(name).Open()) {
                        var data=name=="WuwaTappoHelper.exe"?File.ReadAllBytes(typeof(Updates).Assembly.Location):
                            name=="WuwaTappoHelper.exe.config"?File.ReadAllBytes(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,name)):Encoding.UTF8.GetBytes("new "+name);
                        output.Write(data,0,data.Length);
                    }
                }
                if(bad!=null&&bad!="missing")using(var writer=new StreamWriter(zip.CreateEntry(bad).Open()))writer.Write("unexpected");
            }
        }
        static async Task WaitFor(Func<bool> condition,string message) {
            var until=DateTime.UtcNow.AddSeconds(25);
            while(!condition()) {if(DateTime.UtcNow>=until)throw new Exception(message);await Task.Delay(50).ConfigureAwait(false);}
        }
        sealed class Context {
            public int pid;
            public uint initialErrorMode,errorMode,consoleCodePage;
            public Context context;
        }
        static void CheckContext(string role,Context snapshot,int pid) {
            Check(snapshot!=null&&snapshot.pid==pid,role+" launch snapshot PID mismatch");
            Console.WriteLine("[fixture] {0} PID {1}, console CP {2}, error mode 0x{3:X} -> 0x{4:X}",
                role,pid,snapshot.consoleCodePage,snapshot.initialErrorMode,snapshot.errorMode);
            Check((snapshot.initialErrorMode&snapshot.errorMode&FixtureRestart.UnattendedMode)==FixtureRestart.UnattendedMode,
                role+" did not inherit and retain unattended error handling");
        }
        internal static int RestartFixture(RuntimeStore store,string ticket) {
            if(ticket==null||UpdateInstaller.TakeRestartTicket()!=null)return 7;
            var mode=File.ReadAllText(Path.Combine(store.Root,"update-test-mode"));
            if(mode=="early")return unchecked((int)0xC0000142);
            if(mode=="zero")return 0;
            if(mode=="existing") {UpdateInstaller.ConfirmRestart(ticket,true);return 0;}
            if(mode=="slow") {
                var watch=Stopwatch.StartNew();
                while(!store.Exists("continue")) {
                    if(watch.ElapsedMilliseconds>10000)return 8;
                    Thread.Sleep(25);
                }
            }
            store.Write("update-restarted.json",new {readme=File.ReadAllText(Path.Combine(store.Root,"README.md")),context=FixtureRestart.LaunchContext()});
            UpdateInstaller.ConfirmRestart(ticket);
            return 0;
        }

        static void RestartOutcomes(string root) {
            Tests.Stage("InstallerChecks.RestartOutcomes");
            foreach(var mode in new[]{"early","zero","existing","slow","missing"}) {
                var folder=Path.Combine(root,"restart-"+mode);
                var store=new RuntimeStore(folder);
                var stage=Stage(folder);
                var image=Path.Combine(folder,"WuwaTappoHelper.exe");
                File.WriteAllText(Path.Combine(folder,"update-test-mode"),mode);
                File.WriteAllText(Path.Combine(folder,"README.md"),"fixture");
                var children=new FixtureProcesses(folder);
                bool passed=false;
                try {
                    if(mode!="missing") {
                        File.Copy(typeof(Updates).Assembly.Location,image);
                        children.ExpectRestart(image,folder);
                    }
                    int reports=0;string notice=null;
                    bool ok=UpdateInstaller.Restart(folder,stage,true,(message,title)=>{reports++;notice=title+" "+message;},mode=="slow"?250:5000);
                    var log=UpdateEvidence.Read(folder);
                    Check(log.Count(e=>e.outcome=="spawned")== (mode=="missing"?0:1),"unexpected restart count: "+mode);
                    var last=log.Last();
                    if(mode!="missing") {
                        children.AttachRestart();
                        if(mode=="slow") {
                            Check(!children.WaitForRestartExit(0,"restart"),"timeout killed the new helper");
                            File.WriteAllText(store.FilePath("continue"),"ok");
                        }
                        Check(children.WaitForRestartExit(5000,"restart"),"fixture did not exit: "+mode);
                        Check(last.processId==log.First().processId,"restart outcome PID mismatch");
                    }
                    if(mode=="existing")Check(ok&&reports==0&&last.outcome=="already-open","existing panel handoff failed");
                    else {
                        Check(!ok&&reports==1&&notice.Contains("更新已安装")&&notice.Contains("WuwaTappoHelper.exe"),"wrong restart recovery: "+mode);
                        if(mode=="slow")Check(last.outcome=="timeout"&&!last.exitCode.HasValue&&notice.Contains("托盘")&&store.Exists("update-restarted.json"),"late startup lost");
                        else if(mode=="missing")Check(last.outcome=="failed"&&!last.processId.HasValue,"launch failure lost");
                        else {
                            var code=mode=="zero"?0:unchecked((int)0xC0000142);
                            Check(last.outcome=="early-exit"&&last.exitCode==code&&notice.Contains("0x"+code.ToString("X8")),"unconfirmed exit lost: "+mode);
                        }
                    }
                    passed=true;
                } finally {children.Finish(passed);}
            }
        }
        static async Task CrossProcess(string root,string zip,FixtureProcesses children) {
            Tests.Stage("InstallerChecks.Participants");
            var install=Path.Combine(root,"用户 目录","助手 更新");Directory.CreateDirectory(install);
            File.Copy(typeof(Updates).Assembly.Location,Path.Combine(install,"WuwaTappoHelper.exe"));
            var hasCallerConfig=File.Exists(typeof(Updates).Assembly.Location+".config");
            File.Copy(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"WuwaTappoHelper.exe.config"),Path.Combine(install,"WuwaTappoHelper.exe.config"));
            File.WriteAllText(Path.Combine(install,"README.md"),"old readme");File.WriteAllText(Path.Combine(install,"update-test-mode"),"isolated");
            var primary=new RuntimeStore(install);var id=new string('B',64);var secondary=Instances.Open(install,id);
            primary.Write("pending.json",new {keep=true});secondary.Write("pending.json",new {keep=true});
            var stage=Stage(install);UpdateInstaller.Prepare(zip,stage,install,Updates.CurrentVersion);
            var helper=Path.Combine(install,"WuwaTappoHelper.exe");
            var first=children.Start(new ProcessStartInfo(helper,"--update-participant primary") {UseShellExecute=false,CreateNoWindow=true});
            var second=children.Start(new ProcessStartInfo(helper,"--update-participant "+id) {UseShellExecute=false,CreateNoWindow=true});
            await WaitFor(()=>primary.Exists("update-ready.json")&&secondary.Exists("update-ready.json"),"participants not ready").ConfigureAwait(false);
            Check(UpdateInstaller.ProcessesRunning(helper,new[]{first,second},Platform.ProcessPath),"same-directory helpers did not block replacement");
            Check(!UpdateInstaller.ProcessesRunning(Path.Combine(root,"WuwaTappoHelper.exe"),new[]{first,second},Platform.ProcessPath),"another installation blocked replacement");
            bool blocked=false;
            try {UpdateInstaller.ProcessesRunning(helper,new[]{first},pid=>null);}
            catch(InvalidOperationException error) {blocked=error.Message=="无法核实助手进程归属，已停止更新。";}
            Check(blocked,"unreadable live helper bypassed ownership check");
            using(var unknown=new Process())
                Check(!Platform.ConfirmedExited(unknown),"unavailable process state was accepted as proof of exit");
            Tests.Stage("InstallerChecks.Apply");
            var runner=Path.Combine(stage,"updater.exe");
            var reopened=children.ExpectRestart(helper,install);
            var updater=children.Start(new ProcessStartInfo(runner,"--apply-update \""+stage+"\"") {WorkingDirectory=stage,UseShellExecute=false,CreateNoWindow=true},
                ()=>UpdateInstaller.Launch(stage));
            await WaitFor(()=>reopened.Published||updater.HasExited,"updater did not publish the restart handle").ConfigureAwait(false);
            if(!reopened.Published)throw new InvalidOperationException("updater exited without publishing a restart handle");
            children.AttachRestart();
            Tests.Stage("InstallerChecks.Restart");
            Check(!updater.StartInfo.UseShellExecute&&!reopened.UseShellExecute,"fixture unexpectedly launched through the shell");
            if(!children.WaitForRestartExit(5000,"restart"))throw new TimeoutException("restarted fixture did not exit");
            Check(reopened.ExitCode==0&&primary.Exists("update-restarted.json"),
                "restarted fixture PID "+reopened.Pid+" failed before completion (exit 0x"+unchecked((uint)reopened.ExitCode).ToString("X8")+")");
            Check(!secondary.Exists("update-restarted.json"),"updater reopened a separate instance window");
            Check(first.HasExited&&first.ExitCode==0&&second.HasExited&&second.ExitCode==0&&primary.Exists("update-stopped.json")&&secondary.Exists("update-stopped.json"),"participants did not stop cleanly before replacement");
            Check(!UpdateInstaller.ProcessesRunning(helper,new[]{first},pid=>null),"helper exiting after enumeration blocked replacement");
            using(var live=Process.GetCurrentProcess())
                Check(UpdateInstaller.ProcessesRunning(helper,new[]{first,live},pid=>pid==live.Id?helper:null),"exited helper hid a remaining participant");
            Check(updater.WaitForExit(5000)&&updater.ExitCode==0&&File.Exists(Path.Combine(stage,"completed"))&&
                File.ReadAllText(Path.Combine(install,"README.md"))=="new README.md","cross-process installation incomplete");
            Check(primary.Exists("pending.json")&&secondary.Exists("pending.json"),"cross-process update lost pending journals");
            Check(RuntimeStore.ReadText(Path.Combine(stage,"updater-launch-context.json")).Contains("\"environmentHashes\"")&&
                RuntimeStore.ReadText(primary.FilePath("update-restarted.json")).Contains("\"consoleCodePage\""),
                "updater or restarted child launch context was not recorded");
            CheckContext("updater",Json.Decode<Context>(RuntimeStore.ReadText(Path.Combine(stage,"updater-launch-context.json"))),updater.Id);
            CheckContext("restart",Json.Decode<Context>(RuntimeStore.ReadText(primary.FilePath("update-restarted.json"))).context,reopened.Pid);
            var evidence=UpdateEvidence.Read(install);
            Check(evidence.Any(e=>e.phase=="start-updater"&&e.outcome=="spawned")&&
                evidence.Any(e=>e.phase=="mark-completed"&&e.outcome=="completed")&&evidence.Any(e=>e.phase=="restart"&&e.outcome=="spawned")&&
                evidence.Any(e=>e.phase=="restart"&&e.outcome=="ready"&&e.processId==reopened.Pid),
                "install or restart handoff evidence was lost");
            Reject(()=>UpdateInstaller.ValidatePlan(stage),"completed update could be installed twice");
            if(!hasCallerConfig)Check(evidence.Any(e=>e.phase=="copy-updater-config"&&e.outcome=="source-missing"),
                "updater did not start when the caller config was missing");
        }
        static void ObserveDelayedExit(string root,bool stalled) {
            var folder=Path.Combine(root,stalled?"restart-stalled":"restart-observation");
            var observed=new FixtureProcesses(folder);
            var image=typeof(Updates).Assembly.Location;
            if(stalled) {
                var copy=Path.Combine(folder,"WuwaTappoHelper.exe");
                File.Copy(image,copy);
                image=copy;
            }
            var gateName="Local\\TappoUpdateObserverTest-"+Guid.NewGuid().ToString("N");
            bool passed=false;
            try {
                using(var gate=new EventWaitHandle(false,EventResetMode.ManualReset,gateName))
                using(var child=Process.Start(new ProcessStartInfo(image,"--update-retry-fixture "+gateName) {
                    UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=folder
                })) {
                    try {
                        var restart=observed.ExpectRestart(image,folder);
                        FixtureRestart.Publish(child,folder);
                        observed.AttachRestart();
                        Check(!observed.WaitForRestartExit(0,"restart"),"running child was reported as exited");
                        if(stalled) {
                            Check(!restart.StopStalledFixture(),"unmarked application was stopped");
                            File.WriteAllText(Path.Combine(folder,"update-test-mode"),"isolated");
                            Check(restart.StopStalledFixture()&&observed.WaitForRestartExit(3000,"final",true)&&
                                restart.ExitCode==1460&&RuntimeStore.ReadText(folder+".processes.jsonl").Contains("\"forced\":true"),
                                "stalled fixture exit was not recorded as forced");
                            passed=true;
                            return;
                        }
                    } finally {gate.Set();}
                    Check(observed.WaitForRestartExit(5000,"cleanup"),"child exit was not recoverable after the initial timeout");
                    var log=RuntimeStore.ReadText(folder+".processes.jsonl");
                    Check(log.Contains("\"eventName\":\"restart-wait-timeout\"")&&log.Contains("\"observedAt\"")&&
                        log.Contains("\"exitHex\":\"0x00000001\"")&&log.Contains("\"phase\":\"cleanup\""),
                        "restart evidence lost the timeout, observation time or natural exit code");
                    passed=true;
                }
            } finally {observed.Finish(passed);}
        }
        public static async Task<int> Run() {
            checks=0;var root=Path.Combine(Path.GetTempPath(),"tappo-installer-tests-"+Guid.NewGuid().ToString("N"));
            var children=new FixtureProcesses(root);
            bool passed=false;
            try {
                var zip=Path.Combine(root,"package.zip");Package(zip);
                var asset=new ReleaseAsset {name=UpdateInstaller.PackageName,state="uploaded",size=new FileInfo(zip).Length,digest="sha256:"+UpdateInstaller.Hash(zip),browser_download_url="https://github.com/kano0222/WuwaTappo-helper/releases/download/v"+Updates.CurrentVersion+"/"+UpdateInstaller.PackageName};
                var feed=Json.Encode(new[]{new Announcement {id="helper.latest",maxVersion="0.0.0",latestVersion=Updates.CurrentVersion,
                    en=new AnnouncementText {title="Helper",body="v"+Updates.CurrentVersion},
                    package=new {url=asset.browser_download_url,asset.size,asset.digest}}});
                var info=Announcements.Parse(feed,"0.0.0").update;
                Check(info!=null&&info.available&&info.version==Updates.CurrentVersion,"feed package missing from installer");
                asset=info.asset;
                string json=Json.Encode(new ReleaseInfo {tag_name="v"+Updates.CurrentVersion,html_url="https://github.com/kano0222/WuwaTappo-helper/releases/tag/v"+Updates.CurrentVersion,assets=new[]{asset}});
                Check(Updates.Parse(json,"0.0.0").asset.digest==asset.digest,"asset not parsed");
                var stableTagUrl=Updates.ReleasesUrl+"/tag/v";
                var olderStable=Json.Encode(new ReleaseInfo {tag_name="v0.3.2",html_url=stableTagUrl+"0.3.2"});
                var nextStable=UpdateChecks.Release("v0.3.3");
                Reject(()=>Updates.Parse(olderStable,"0.3.1"),"missing asset list offered a download");
                var nextBeta=Json.Encode(new ReleaseInfo {tag_name="v0.3.3-beta.1",html_url=stableTagUrl+"0.3.3-beta.1",prerelease=true});
                Reject(()=>Updates.Parse(nextBeta,"0.3.2"),"the stable channel accepted a prerelease response");
                Check(!Updates.Parse(olderStable,"0.3.3-beta.1").available,"beta offered a downgrade to the prior stable version");
                Check(Updates.Parse(nextStable,"0.3.3-beta.1").available,"beta did not offer the same-version stable release");
                Reject(()=>Updates.Parse(json.Replace("sha256:","md5:"),"0.0.0"),"bad asset digest accepted");
                Reject(()=>Updates.Parse(json.Replace("/releases/download/","/other/"),"0.0.0"),"foreign asset URL accepted");
                Reject(()=>Updates.Parse(json.Replace("\"uploaded\"","\"new\""),"0.0.0"),"incomplete asset accepted");
                var bytes=File.ReadAllBytes(zip);int progress=0;
                var stage=await UpdateInstaller.Download(info,root,value=>progress=value,CancellationToken.None,new PackageHandler {Data=bytes}).ConfigureAwait(false);
                Check(progress==100&&UpdateInstaller.ValidatePlan(stage).hashes.Count==5,"download not verified and staged");
                Check(!File.Exists(Path.Combine(root,"WuwaTappoHelper.exe")),"download changed installed program");
                var pending=Path.Combine(root,"runtime","pending.json");File.WriteAllText(pending,"preserve journal");
                var config=Path.Combine(root,"config.local.json");File.WriteAllText(config,"preserve config");
                var id=new string('A',64);var extra=Instances.Open(root,id);extra.Write("preferences.json",new Preference {mode="human"});extra.Write("pending.json",new {keep=true});
                foreach(var name in UpdateInstaller.Files)File.WriteAllText(Path.Combine(root,name),"old "+name);
                int copies=0;
                Reject(()=>UpdateInstaller.Replace(stage,(source,target)=>{File.Copy(source,target,true);if(++copies==2)throw new IOException("injected partial copy failure");}),"copy failure not reported");
                Check(UpdateInstaller.Files.All(name=>File.ReadAllText(Path.Combine(root,name))=="old "+name),"rollback did not restore old files");
                Check(File.ReadAllText(pending)=="preserve journal"&&File.ReadAllText(config)=="preserve config"&&extra.Exists("pending.json"),"rollback modified runtime");
                File.Delete(Path.Combine(root,"LICENSE"));copies=0;
                Reject(()=>UpdateInstaller.Replace(stage,(source,target)=>{File.Copy(source,target,true);if(++copies==5)throw new IOException("new file failure");}),"new-file failure not reported");
                Check(!File.Exists(Path.Combine(root,"LICENSE")),"rollback retained newly created file");
                UpdateInstaller.Replace(stage);
                Check(UpdateInstaller.Files.All(name=>UpdateInstaller.Hash(Path.Combine(root,name))==UpdateInstaller.Hash(Path.Combine(stage,"payload",name))),"installation hashes differ");
                Check(File.ReadAllText(pending)=="preserve journal"&&File.ReadAllText(config)=="preserve config"&&extra.Read<Preference>("preferences.json").mode=="human"&&extra.Exists("pending.json"),"installation changed user data");
                Check(UpdateInstaller.Stores(root).Count==2,"second instance missing from coordination");
                File.AppendAllText(Path.Combine(stage,"payload","README.md"),"tamper");
                bool invalidFiles=false;try {UpdateInstaller.ValidatePlan(stage);}catch(InvalidUpdateFilesException){invalidFiles=true;}
                Check(invalidFiles,"staged tampering not classified for redownload");
                // A rejected plan must surface the updater error without opening a modal dialog.
                Check(FixtureRestart.Apply(stage)==1&&new FileInfo(Path.Combine(stage,"fixture-errors.log")).Length>0,
                    "isolated updater did not report a rejected plan");
                invalidFiles=false;try {UpdateInstaller.ValidatePlan(Path.Combine(root,"deleted-stage"));}catch(InvalidUpdateFilesException){invalidFiles=true;}
                Check(invalidFiles,"missing stage not classified for redownload");
                foreach(var bad in new[]{"missing","../config.local.json","runtime/pending.json","LICENSE"}) {
                    var malformed=Path.Combine(root,Guid.NewGuid().ToString("N")+".zip");Package(malformed,bad);
                    Reject(()=>UpdateInstaller.Prepare(malformed,Stage(root),root,Updates.CurrentVersion),"invalid archive accepted: "+bad);
                }
                Reject(()=>UpdateInstaller.Prepare(zip,Stage(root),root,"99.0.0"),"wrong executable version accepted");
                var originalDigest=asset.digest;asset.digest="sha256:"+new string('0',64);
                bool rejected=false;try {await UpdateInstaller.Download(info,root,null,CancellationToken.None,new PackageHandler {Data=bytes}).ConfigureAwait(false);}catch(PackageMismatchException){rejected=true;}
                Check(rejected,"corrupt download accepted");asset.digest=originalDigest;
                rejected=false;try {await UpdateInstaller.Download(info,root,null,CancellationToken.None,new PackageHandler {Data=bytes.Take(10).ToArray()}).ConfigureAwait(false);}catch(PackageMismatchException){rejected=true;}
                Check(rejected,"truncated download accepted");
                using(var cancelled=new CancellationTokenSource()) {
                    cancelled.Cancel();rejected=false;
                    try {await UpdateInstaller.Download(info,root,null,cancelled.Token,new PackageHandler {Data=bytes}).ConfigureAwait(false);}catch(OperationCanceledException){rejected=true;}
                    Check(rejected,"download cancellation ignored");
                }
                using(var signal=new EventWaitHandle(false,EventResetMode.ManualReset,UpdateInstaller.EventName(AppDomain.CurrentDomain.BaseDirectory))) {
                    Check(!UpdateInstaller.Requested(AppDomain.CurrentDomain.BaseDirectory),"unsignalled update active");
                    signal.Set();
                    var client=new FakeClient();var store=new RuntimeStore(Path.Combine(root,"worker"));store.Write("pending.json",new {keep=true});
                    var worker=new Worker(store,()=>Task.FromResult<IAppClient>(client),c=>{throw new Exception("update restored pet");},ms=>{throw new Exception("update continued loop");},()=>1000);
                    await worker.Run().ConfigureAwait(false);
                    Check(!worker.Status.running&&worker.Status.automationDisconnected&&client.Boosts==0&&client.Claims==0&&client.Quits==0&&store.Exists("pending.json"),"update stop changed account or pending journal");
                    signal.Reset();
                    foreach(var timing in new[]{"preflight","inflight"}) {
                        var active=new FakeClient();active.State.available=0;
                        var activeStore=new RuntimeStore(Path.Combine(root,timing));
                        activeStore.Write("preferences.json",new Preference {mode="clicker"});
                        if(timing=="preflight")active.VersionResult=()=>{signal.Set();return active.State.appVersion;};
                        else active.BoostResult=(delta,before)=> {
                            Check(activeStore.Exists("pending.json"),"in-flight operation lacked journal");signal.Set();
                            var after=Tests.Copy(before);after.cumulative+=delta;after.available+=delta;active.State=after;return after;
                        };
                        int delays=0;
                        var activeWorker=new Worker(activeStore,()=>Task.FromResult<IAppClient>(active),c=>{throw new Exception("update restarted pet");},ms=>{if(++delays>10)throw new Exception("fixture did not reach update boundary");return Task.FromResult(0);},()=>1000);
                        await activeWorker.Run().ConfigureAwait(false);
                        Check(UpdateInstaller.Requested(AppDomain.CurrentDomain.BaseDirectory)&&active.Boosts==(timing=="inflight"?1:0)&&active.Claims==0&&!activeStore.Exists("pending.json")&&!activeWorker.Status.running,"update interrupted confirmation or started another operation: "+timing);
                        signal.Reset();
                    }
                }
                File.WriteAllText(Path.Combine(stage,"completed"),"ok");
                string locked;
                using(var runner=new FileStream(Path.Combine(stage,"updater.exe"),FileMode.Create,FileAccess.Write,FileShare.None)) {
                    locked=UpdateInstaller.Cleanup(root);
                    Check(locked==stage&&File.Exists(Path.Combine(stage,"completed")),"cleanup removed the active updater");
                }
                await UpdateInstaller.CleanupWhenReleased(locked).ConfigureAwait(false);
                Check(!Directory.Exists(stage),"completed update not cleaned after the updater exited");
                var bundle=Path.Combine(root,"update-evidence.zip");
                using(var diagnostics=new DiagnosticSession(extra,"panel",background:false))diagnostics.Export(bundle);
                using(var archive=ZipFile.OpenRead(bundle))
                using(var reader=new StreamReader(archive.GetEntry(UpdateEvidence.FileName).Open())) {
                    var content=reader.ReadToEnd();
                    var events=Json.Decode<UpdateEvent[]>(content);
                    Check(events.Any(e=>e.phase=="replace"&&e.errorType=="IOException"&&e.file=="WuwaTappoHelper.exe.config")&&
                        events.Any(e=>e.phase=="rollback"&&e.outcome=="restored")&&
                        events.Any(e=>e.phase=="verify-download"&&e.outcome=="failed"&&e.httpStatus==200),
                        "update stage failures did not survive staging cleanup or export from another instance");
                    Check(!content.Contains("injected partial copy failure")&&!content.Contains(Json.Encode(root).Trim('"')),
                        "update evidence exported raw exception detail or a personal path");
                }
                var notesStore=new RuntimeStore(Path.Combine(root,"release-notes-upgrade"));
                var notesStage=Stage(notesStore.Root);
                var backup=Path.Combine(notesStage,"backup");Directory.CreateDirectory(backup);
                File.Copy(typeof(Updates).Assembly.Location,Path.Combine(backup,UpdateInstaller.Files[0]));
                var installedVersion=Updates.ParseVersion(Updates.CurrentVersion);
                var notesTarget=new Version(installedVersion.Major,installedVersion.Minor,installedVersion.Build+1).ToString(3);
                RuntimeStore.AtomicWrite(Path.Combine(notesStage,"plan.json"),new UpdatePlan {root=notesStore.Root,version=notesTarget});
                UpdateInstaller.PreserveReleaseNotesUpgrade(notesStore.Root,notesStage,notesTarget);
                Check(!notesStore.Exists(ReleaseNotes.UpgradeFile),"incomplete update supplied a release notes origin");
                File.WriteAllText(Path.Combine(notesStage,"completed"),"ok");
                UpdateInstaller.PreserveReleaseNotesUpgrade(notesStore.Root,notesStage,notesTarget);
                var origin=ReleaseNotes.ReadUpgrade(notesStore);
                var expectedFrom=ReleaseNotes.Valid(Updates.BuildVersion)?Updates.BuildVersion:Updates.CurrentVersion;
                Check(origin!=null&&origin.from==expectedFrom&&origin.to==notesTarget,"completed update did not preserve the backed-up version");
                Tests.Stage("InstallerChecks.DelayedExit");
                ObserveDelayedExit(root,false);
                ObserveDelayedExit(root,true);
                RestartOutcomes(root);
                await CrossProcess(root,zip,children).ConfigureAwait(false);
                passed=true;
                return checks;
            } finally {children.Finish(passed);}
        }
    }
}
