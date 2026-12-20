using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;

namespace Tappo {
    internal static class DiagnosticEvidenceChecks {
        static int checks;
        static void Check(bool pass,string message) {checks++;if(!pass)throw new Exception(message);}
        internal static int Fixture(string root) {
            var store=new RuntimeStore(root);
            using(var session=new DiagnosticSession(store,"worker")) {
                store.Write("status.json",new Status {identity=session.Identity,pid=session.Identity.pid,running=true,at=DateTimeOffset.UtcNow.ToString("o")});
                store.Write("fixture-ready.json",new {ready=true});
                Thread.Sleep(30000);
            }
            return 0;
        }
        internal static int Run() {
            checks=0;var root=Path.Combine(Path.GetTempPath(),"tappo-evidence-"+Guid.NewGuid().ToString("N"));
            try {
                Stages(new RuntimeStore(Path.Combine(root,"stages"))).GetAwaiter().GetResult();
                ReadDuringReplace(new RuntimeStore(Path.Combine(root,"replace")));
                BlockedWorker(new RuntimeStore(Path.Combine(root,"blocked-worker"))).GetAwaiter().GetResult();
                Exit(new RuntimeStore(Path.Combine(root,"exit")));
                WriteFailure(new RuntimeStore(Path.Combine(root,"write-failure"))).GetAwaiter().GetResult();
                PauseTimeout(new RuntimeStore(Path.Combine(root,"pause")));
                Retention(new RuntimeStore(Path.Combine(root,"retention")));
            } finally {Directory.Delete(root,true);}
            return checks;
        }
        static void ReadDuringReplace(RuntimeStore store) {
            var path=store.FilePath("health.json");
            Check(DiagnosticSession.ReadBounded<DiagnosticState>(path)==null,"missing health file was treated as a sample");
            var sample=new DiagnosticState {phase="read-snapshot"};
            RuntimeStore.AtomicWrite(path,sample);
            var writer=Task.Run(()=>{
                for(int i=1;i<=60;i++) {sample.phaseElapsedMs=i;RuntimeStore.AtomicWrite(path,sample);}
            });
            try {
                do {
                    var observed=DiagnosticSession.ReadBounded<DiagnosticState>(path);
                    if(observed!=null&&observed.phase!="read-snapshot")throw new Exception("partial health snapshot");
                } while(!writer.IsCompleted);
            } finally {writer.GetAwaiter().GetResult();}
            Check(DiagnosticSession.ReadBounded<DiagnosticState>(path).phaseElapsedMs==60,"last heartbeat lost");
            using(var file=File.Create(path))file.SetLength(DiagnosticSession.MaxFileBytes+1);
            bool refused=false;
            try {DiagnosticSession.ReadBounded<DiagnosticState>(path);}catch(IOException) {refused=true;}
            Check(refused,"oversized health file accepted");
        }
        static async Task BlockedWorker(RuntimeStore store) {
            var previous=RuntimeIdentity.Create(store,"worker");previous.processCreated--;
            store.Write("lock.json",new Status {pid=previous.pid,identity=previous});
            store.Write("control.json",new Command {id="previous",action="disconnect",targetSession=previous.session});
            Panel.PrepareStart(store);
            Check(store.Read<Status>("lock.json").identity.session==previous.session,"panel preflight replaced the native reservation");
            var gate=new TaskCompletionSource<Snapshot>();var client=new FakeClient {SnapshotTask=()=>gate.Task};
            // Only teardown releases the blocked read. Skip the final scheduler delay after disconnect.
            var worker=new Worker(store,()=>Task.FromResult<IAppClient>(client),c=>Task.FromResult(0),
                ms=>gate.Task.IsCompleted?Task.CompletedTask:Task.Delay(ms),()=>RuntimeStore.Now);
            var run=worker.Run();
            try {
                var owner=store.Read<Status>("lock.json").identity;
                Check(owner.session==worker.Status.identity.session&&owner.session!=previous.session,"worker could not replace a stale native reservation");
                var command=store.Read<Command>("control.json").id;
                bool preflightRejected=false;
                try {Panel.PrepareStart(store);}catch(InvalidOperationException) {preflightRejected=true;}
                Check(preflightRejected&&store.Read<Command>("control.json").id==command,"startup preflight rewrote a running worker's command");
                Worker duplicate=null;bool connected=false;
                duplicate=new Worker(store,()=>{connected=true;duplicate.RequestDisconnect();return Task.FromResult<IAppClient>(new FakeClient());},
                    c=>Task.FromResult(0),_=>Task.FromResult(0),()=>RuntimeStore.Now);
                bool rejected=false;
                try {await duplicate.Run();}catch(InvalidOperationException) {rejected=true;}
                Check(rejected&&!connected&&store.Read<Status>("lock.json").identity.session==owner.session,"duplicate startup bypassed the active guard");
                var path=Path.Combine(store.Runtime,"diagnostics",worker.Status.identity.session,"health.json");
                var until=DateTime.UtcNow.AddSeconds(8);DiagnosticState first=null,latest=null;
                while(DateTime.UtcNow<until) {
                    latest=DiagnosticSession.ReadBounded<DiagnosticState>(path);
                    if(latest!=null&&latest.phase=="read-snapshot") {
                        if(first==null)first=latest;
                        else if(latest.at!=first.at&&latest.phaseElapsedMs>first.phaseElapsedMs)break;
                    }
                    await Task.Delay(first==null?30:100);
                }
                Check(first!=null&&latest!=null&&latest.at!=first.at&&latest.phaseElapsedMs>first.phaseElapsedMs&&!run.IsCompleted,
                    "independent thread heartbeat stalled with the production worker call");
                Check(latest.phase=="read-snapshot"&&latest.phaseId!=null&&latest.phaseId==first.phaseId,"production client wrapper loses blocked call identity");
                Check(client.Boosts==0&&client.Claims==0,"health sampling triggered a business operation");
            } finally {
                worker.RequestDisconnect();gate.TrySetResult(new Snapshot {loggedIn=false});run.GetAwaiter().GetResult();
            }
        }
        static async Task Stages(RuntimeStore store) {
            long now=RuntimeStore.Now;
            using(var session=new DiagnosticSession(store,"worker",false,()=>now)) {
                var status=new Status {identity=session.Identity,pid=session.Identity.pid,running=true,at=DateTimeOffset.UtcNow.ToString("o")};
                store.Write("status.json",status);session.Published(status);
                try {
                    await session.Call<int>("connect",()=>{throw new ConnectionFailureException("debug-unavailable","PRIVATE-COMMAND-LINE","port-listeners-unverified");});
                } catch(ConnectionFailureException) { }
                var evidence=Json.Encode(session.Copy());
                Check(evidence.Contains("port-listeners-unverified")&&!evidence.Contains("PRIVATE-COMMAND-LINE"),"port failure classification missing or raw exception leaked into diagnostics");
                Check(RuntimeIdentity.Inspect(session.Identity)=="matched","own PID/creation identity does not match");
                var replacement=Json.Decode<RuntimeIdentity>(Json.Encode(session.Identity));replacement.processCreated--;
                Check(RuntimeIdentity.Inspect(replacement)=="pid-reused","PID reuse is presented as a matching worker");
                Check(DiagnosticSession.Category(status,session.Copy(),now,"pid-reused")=="pid-reused","PID mismatch category lost");
                var gate=new TaskCompletionSource<int>();var call=session.Call("read-server",()=>gate.Task);
                now+=46000;session.Tick();session.ObserveSelf();
                var blocked=session.Copy();
                Check(!call.IsCompleted&&blocked.phase=="read-server"&&blocked.phaseElapsedMs>=46000,"blocked call stage or elapsed time unavailable");
                Check(DiagnosticSession.Category(status,blocked,now,"matched")=="operation-waiting","blocked operation is indistinguishable from dead heartbeat");
                Check(blocked.events.Any(e=>e.kind=="heartbeat-gap"),"scheduling gap not captured");
                session.Power("Suspend");session.Power("Resume");session.Tick();
                Check(session.Copy().powerEvent=="Resume"&&session.Copy().events.Count(e=>e.kind=="power")==2,"power evidence lost");
                gate.SetResult(7);Check(await call==7,"instrumentation changed the result");
                Check(session.Copy().events.Any(e=>e.kind=="stage-end"&&e.result=="completed"&&e.elapsedMs==46000),"stage completion correlation missing");
                var outerGate=new TaskCompletionSource<int>();
                var outer=session.Call("close-pet",async()=>{await session.Call("quit",()=>Task.FromResult(0));return await outerGate.Task;});
                Check(session.Copy().phase=="close-pet","nested quit hides the remaining close-pet wait");outerGate.SetResult(0);await outer;
                try {await session.Call<int>("read-snapshot",()=>{throw new IOException("Cookie: PRIVATE-SECRET C:\\Users\\private\\token");});}catch(IOException) { }
                store.Log("operation-state",new {operationId="test-op",stage="verify",code=70006,httpStatus=503,errorType="AppQueryException",detail="PRIVATE-SECRET",before=new {accountKey="PRIVATE-ACCOUNT"}});
                store.Log("operation-state",new {operationId="test-op",stage="verify",outcome="pending",waitReason="consumption.cooldown.cumulative"});
                store.Log("claim-startup-timing",new {stage="first-claim-check",result="server-total-behind",
                    timing=new {observedFrom=1000L,loginAt=1100L,listenerAt=1300L,firstNativeSuccessAt=1200L,
                        evidenceLostReason="PRIVATE-SECRET",accountKey="PRIVATE-ACCOUNT"},
                    decisionAt=1400L,snapshotAt=1350L,queryAt=(long?)null,queryBehind=true,reportEvidenceUsable=false});
                var timing=session.Copy().claimStartupEvents.Single();
                Check(timing.result=="server-total-behind"&&timing.decisionAt==1400L&&timing.snapshotAt==1350L&&timing.queryAt==null&&
                    timing.queryBehind==true&&timing.reportEvidenceUsable==false&&timing.timing.firstNativeSuccessAt==1200L&&
                    timing.timing.listenerAt==1300L&&timing.timing.evidenceLostReason==null,"startup timing lost event order, decision, or sanitization");
                store.Log("claim-review",new {stage="verify",waitReason="reward-verify",outcome="verification-timeout",
                    evidence=new {attempts=5,assetId=123,quantityBefore=1,quantityAfter=1,accountKey="PRIVATE-ACCOUNT"}});
                session.Tick();
                var bundle=Path.Combine(store.Root,"stages.zip");session.Export(bundle);
                var text=Bundle(bundle);
                Check(text.Contains("operation-waiting")&&text.Contains("read-server")&&text.Contains("70006")&&text.Contains("503"),"ZIP cannot identify stage/business error category");
                Check(text.Contains("verification-timeout")&&text.Contains("\"quantityAfter\":1"),"review evidence missing from ZIP");
                Check(text.Contains("consumption.cooldown.cumulative"),"ZIP omitted the claim wait conditions");
                Check(text.Contains("claim-startup-timing")&&text.Contains("firstNativeSuccessAt"),"ZIP omitted startup timing");
                Check(!text.Contains("PRIVATE-SECRET")&&!text.Contains("PRIVATE-ACCOUNT")&&!text.Contains(store.Root)&&!text.Contains("C:\\\\Users"),"export leaked a credential, account or personal path");
                var stale=Json.Decode<DiagnosticState>(Json.Encode(blocked));stale.at=DateTimeOffset.FromUnixTimeMilliseconds(now-20000).ToString("o");
                Check(DiagnosticSession.Category(status,stale,now,"matched")=="heartbeat-stale","dead heartbeat presented as live business stall");
                var other=Json.Decode<Status>(Json.Encode(status));other.identity.session=Guid.NewGuid().ToString("N");
                Check(session.ReadWorker(other)==null&&DiagnosticSession.Category(other,blocked,now,"matched")=="session-evidence-missing","history silently treated as current health");
                other.identity.dataDirectory="other-directory";Check(!session.StatusBelongs(other),"wrong data directory accepted");
                store.Write("lock.json",other);Check(!session.StatusBelongs(status),"old status accepted after a new session reservation");
                Check(DiagnosticSession.Category(new Status(),null,now,"matched")=="legacy-status-identity-unavailable","legacy PID-only state presented as confirmed identity");
            }
            using(var panel=new DiagnosticSession(store,"panel",false)) {
                panel.Observe();panel.Export(Path.Combine(store.Root,"reopened.zip"));
                Check(Bundle(Path.Combine(store.Root,"reopened.zip")).Contains("operation-waiting"),"reopening loses previous blocked-operation snapshot");
            }
        }
        static void Exit(RuntimeStore store) {
            var info=new ProcessStartInfo(typeof(Tests).Assembly.Location,"--diagnostic-process \""+store.Root+"\"") {UseShellExecute=false,CreateNoWindow=true};
            using(var process=Process.Start(info)) {
                try {
                    var until=DateTime.UtcNow.AddSeconds(10);
                    while(!store.Exists("fixture-ready.json")&&DateTime.UtcNow<until)Thread.Sleep(20);
                    Check(store.Exists("fixture-ready.json"),"isolated worker fixture did not start");
                    process.Kill();Check(process.WaitForExit(5000),"isolated fixture failed to exit");
                } finally {if(!process.HasExited){process.Kill();process.WaitForExit(5000);}}
            }
            using(var observer=new DiagnosticSession(store,"panel",false)) {
                observer.Observe();observer.Export(Path.Combine(store.Root,"exit.zip"));
                Check(Bundle(Path.Combine(store.Root,"exit.zip")).Contains("process-exited"),"abrupt exit requires the worker's exit log to be diagnosed");
            }
            using(var observer=new DiagnosticSession(store,"panel",false)) {
                observer.Export(Path.Combine(store.Root,"reopened.zip"));
                Check(Bundle(Path.Combine(store.Root,"reopened.zip")).Contains("process-exited"),"panel restart loses abrupt-exit evidence");
            }
        }
        static async Task WriteFailure(RuntimeStore store) {
            // Force the production Publish path to fail without changing permissions or real runtime files.
            Directory.CreateDirectory(store.FilePath("status.json"));
            var client=new FakeClient();
            var worker=new Worker(store,()=>Task.FromResult<IAppClient>(client),c=>Task.FromResult(0),Task.Delay,()=>RuntimeStore.Now);
            try {await worker.Run();}catch(IOException) { }catch(UnauthorizedAccessException) { }
            using(var observer=new DiagnosticSession(store,"panel",false)) {
                observer.Observe();observer.Export(Path.Combine(store.Root,"write.zip"));
                var text=Bundle(Path.Combine(store.Root,"write.zip"));
                Check(text.Contains("status-write-failed")&&text.Contains("status-read-failed"),"status write failure lost when worker exits");
                Check(client.Boosts==0&&client.Claims==0,"write-failure diagnosis mutated account state");
            }
        }
        static void PauseTimeout(RuntimeStore store) {
            using(WorkerOwnership.Acquire(store))
            using(var worker=new DiagnosticSession(store,"worker",false)) {
                var status=new Status {identity=worker.Identity,pid=worker.Identity.pid,running=true,at=DateTimeOffset.UtcNow.ToString("o")};
                store.Write("status.json",status);worker.Published(status);worker.Tick();
                store.Write("lock.json",status);
                using(var panel=new Panel(store,preview:true)) {
                    panel.ControlTimeoutMs=1;
                    var previous=SynchronizationContext.Current;
                    try {
                        var dispatcher=System.Windows.Threading.Dispatcher.CurrentDispatcher;
                        SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext(dispatcher));
                        var task=panel.Act("pause");var frame=new System.Windows.Threading.DispatcherFrame();
                        task.ContinueWith(_=>dispatcher.BeginInvoke(new Action(()=>frame.Continue=false)));
                        System.Windows.Threading.Dispatcher.PushFrame(frame);
                        try {task.GetAwaiter().GetResult();throw new Exception("unacknowledged pause succeeded");}catch(TimeoutException) { }
                    } finally {SynchronizationContext.SetSynchronizationContext(previous);}
                    var command=store.Read<Command>("control.json");
                    Check(command.action=="pause"&&command.targetSession==worker.Identity.session,"panel sent an unbound pause");
                    Check(panel.E<Button>("ExportDiagnosticsButton").IsEnabled,"timeout prevents exporting diagnostics");
                    panel.E<ListBox>("Navigation").SelectedValue="ActivityPage";
                    panel.Render(Path.Combine(store.Root,"diagnostic-button.png"),820,560);
                    var button=panel.E<Button>("ExportDiagnosticsButton");
                    var point=button.TranslatePoint(new System.Windows.Point(),panel.E<System.Windows.Controls.Border>("RootSurface"));
                    Check(button.ActualWidth>=36&&point.X>=0&&point.X+button.ActualWidth<=820,"export button clipped at the minimum supported width");
                }
                using(var collector=new DiagnosticSession(store,"panel",false)) {
                    collector.Export(Path.Combine(store.Root,"pause.zip"));var text=Bundle(Path.Combine(store.Root,"pause.zip"));
                    Check(text.Contains("control-timeout")&&text.Contains("command-requested")&&text.Contains(store.Read<Command>("control.json").id),"ZIP cannot correlate unacknowledged pause");
                }
            }
        }
        static void Retention(RuntimeStore store) {
            // A recycled PID must not pin an abandoned session forever.
            var retired=RuntimeIdentity.Create(store,"worker");retired.processCreated--;
            var retiredDirectory=Path.Combine(store.Runtime,"diagnostics",retired.session);Directory.CreateDirectory(retiredDirectory);
            RuntimeStore.AtomicWrite(Path.Combine(retiredDirectory,"health.json"),new DiagnosticState {identity=retired,ended=false});
            Directory.SetLastWriteTimeUtc(retiredDirectory,DateTime.UtcNow.AddDays(-1));
            var root=store.FilePath("diagnostics");
            // Evicted sessions need only one snapshot. Leave one slot for the exporting panel.
            for(int i=0;i<4;i++) {
                string id;
                using(var old=new DiagnosticSession(store,"worker",false)) {
                    id=old.Identity.session;
                    old.Capture("fixture");
                }
                Directory.SetLastWriteTimeUtc(Path.Combine(root,id),DateTime.UtcNow.AddHours(-1));
            }
            for(int i=0;i<DiagnosticSession.MaxSessions-1;i++)using(var session=new DiagnosticSession(store,"worker",false)) {
                int count=DiagnosticSession.MaxSnapshots+(i==0?2:0);
                for(int j=0;j<count;j++)session.Capture("fixture");
            }
            using(var session=new DiagnosticSession(store,"panel",false)) {
                session.Tick();
                var sessions=new DirectoryInfo(root).GetDirectories();
                Check(sessions.Length==DiagnosticSession.MaxSessions,"inactive session history not rotated");
                Check(!Directory.Exists(retiredDirectory),"PID reuse prevented abandoned session rotation");
                Check(sessions.All(d=>d.GetFiles("fault-*.json").Length==(d.Name==session.Identity.session?0:DiagnosticSession.MaxSnapshots)),
                    "fault snapshot rotation lost evidence or exceeded limit");
                store.Write("config.json",new {token="PRIVATE-CONFIG"});
                var path=Path.Combine(store.Root,"retention.zip");
                session.Export(path);
                Check(!Bundle(path).Contains("PRIVATE-CONFIG"),"non-allowlisted config included");
                using(var zip=ZipFile.OpenRead(path)) {
                    Check(zip.Entries.Sum(e=>e.Length)<=DiagnosticSession.MaxBundleBytes,"ZIP uncompressed content exceeds limit");
                    var expected=sessions.SelectMany(d=>d.GetFiles("fault-*.json").Select(f=>f.Name).Concat(new[]{"health.json"})
                        .Select(name=>"sessions/"+d.Name+"/"+name));
                    var exported=zip.Entries.Where(e=>e.FullName.StartsWith("sessions/")).Select(e=>e.FullName);
                    Check(expected.OrderBy(n=>n).SequenceEqual(exported.OrderBy(n=>n)),"ZIP session evidence does not match retained files");
                }
            }
        }
        static string Bundle(string path) {
            using(var zip=ZipFile.OpenRead(path))return string.Join("\n",zip.Entries.Select(entry=>{using(var reader=new StreamReader(entry.Open()))return reader.ReadToEnd();}));
        }
    }
}
