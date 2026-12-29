using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace Tappo {
    internal class FakeClient : IAppClient {
        bool connected=true;
        public bool Connected {get{return connected;}set{connected=value;}}
        public Snapshot State=Tests.State(); public int Reads,Boosts,Claims,Quits,Closed,Recoveries; public bool ThrowClaim,OmitReward;
        public Func<Snapshot> ClaimResult,SnapshotResult;
        public Func<Task<Snapshot>> SnapshotTask;
        public Func<ServerState> ServerResult;
        public Func<string> VersionResult;
        public Func<Journal,Snapshot> RecoveryResult;
        public Func<Journal,string,PairResult> PairResult;
        public bool SupportsClaimPair {get{return PairResult!=null;}}
        public Task<PairResult> ClaimPair(Journal journal,string command) {return Task.FromResult(PairResult(journal,command));}
        public int QueryRetries; public Func<int> RetryQueryResult;
        public Task<int> RetryQuery() {QueryRetries++;return Task.FromResult(RetryQueryResult==null?0:RetryQueryResult());}
        public Task<Snapshot> Recover(Journal journal) {Recoveries++;return Task.FromResult(RecoveryResult==null?new Snapshot {accountKey=State.accountKey,operationId=journal.id,outcome="unknown",failureStage="receipt-missing"}:RecoveryResult(journal));}
        public Task<string> CheckVersion() {return Task.FromResult(VersionResult==null?State.appVersion:VersionResult());}
        public Func<int,Snapshot,Snapshot> BoostResult;
        public Task<Snapshot> Snapshot() {return SnapshotTask==null?Task.FromResult(SnapshotResult==null?State:SnapshotResult()):SnapshotTask();}
        public Task<ServerState> Server() {Reads++;return Task.FromResult(ServerResult==null?new ServerState {accountKey=State.accountKey,total=State.cumulative,consumed=State.consumed,left=State.left,right=State.right}:ServerResult());}
        public Task<Snapshot> Boost(int delta,Snapshot before) {Boosts++;if(BoostResult!=null)return Task.FromResult(BoostResult(delta,before));var result=Tests.Copy(before);result.cumulative+=delta;result.available+=delta;State=result;return Task.FromResult(result);}
        public Task<Snapshot> Claim(Journal journal) {var before=journal.before;Claims++;if(ThrowClaim) throw new TimeoutException("调用超时，禁止自动重发操作");var result=ClaimResult==null?Tests.Copy(before):ClaimResult();result.operationId=before.operationId;result.rewardVerified=!OmitReward;result.reward=OmitReward?null:new RewardReceipt {assetId=123,assetName="test",assetType="accessory",quantityBefore=0,quantityAfter=1};State=result;return Task.FromResult(result);}
        public Func<Task> QuitResult;
        public Task Quit() {Quits++;return QuitResult==null?Task.FromResult(0):QuitResult();}
        public void Dispose() {Closed++;}
    }
    internal static class Tests {
        static int checks;static string root;
        public static Snapshot State() {return new Snapshot {accountKey="test-key",time=5000,loggedIn=true,available=2000,cumulative=4000,consumed=2000,left=6000,right=7000,buttons=new Dictionary<string,bool>{{"left",true},{"right",true}}};}
        public static Snapshot Copy(Snapshot s) {return Json.Decode<Snapshot>(Json.Encode(s));}
        static void Check(bool value,string message) {if(!value) throw new Exception(message);checks++;}
        static void Reject(Action action,string message) {bool rejected=false;try{action();}catch{rejected=true;}Check(rejected,message);}
        static RuntimeStore Store() {return new RuntimeStore(Path.Combine(root,Guid.NewGuid().ToString("N")));}
        internal static void Stage(string name) {Console.WriteLine("[test] "+name);}
        static void FailCallback(Exception error) {
            Console.Error.WriteLine("Unhandled test callback: "+error);
            Environment.Exit(1);
        }
        [STAThread] public static int Main(string[] args) {
            FixtureRestart.ConfigureErrorMode();
            // Configure every fixture entry point before creating controls or pumping messages.
            System.Windows.Forms.Application.SetUnhandledExceptionMode(System.Windows.Forms.UnhandledExceptionMode.CatchException);
            System.Windows.Forms.Application.ThreadException+=(sender,evt)=>FailCallback(evt.Exception);
            Dispatcher.CurrentDispatcher.UnhandledException+=(sender,evt)=>FailCallback(evt.Exception);
            try {return Run(args,UpdateInstaller.TakeRestartTicket());}
            catch(Exception error) {Console.Error.WriteLine(error);return 1;}
        }
        static int Run(string[] args,string restart) {
            if(args.Length==2&&args[0]=="--update-retry-fixture") {
                using(var release=EventWaitHandle.OpenExisting(args[1]))return release.WaitOne(15000)?1:2;
            }
            if(args.Length==2&&args[0]=="--diagnostic-process")return DiagnosticEvidenceChecks.Fixture(args[1]);
            if(args.Length>=2&&args[0]=="--hosted-webview-fixture")return HostedWebViewChecks.Fixture(args);
            if(args.Length>=2&&args[0]=="--pet-fixture")return PetLifecycleChecks.Fixture(args[1]);
            if(args.Length==2&&args[0]=="--apply-update")return FixtureRestart.Apply(args[1]);
            if(args.Length==2&&args[0]=="--update-participant") {
                var isolatedRoot=AppDomain.CurrentDomain.BaseDirectory;
                var isolatedStore=Instances.Open(isolatedRoot,args[1]=="primary"?null:args[1]);
                var app=new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
                using(var panel=new Panel(isolatedStore,preview:true)) {
                    if(!panel.ClaimInstance())return 2;
                    panel.StartTimer();
                    isolatedStore.Write("update-ready.json",new {ready=true});
                    var timeout=new DispatcherTimer {Interval=TimeSpan.FromSeconds(30)};timeout.Tick+=(s,e)=>app.Shutdown(3);timeout.Start();
                    app.Run();timeout.Stop();
                    if(!panel.AllowExit)return 3;
                    isolatedStore.Write("update-stopped.json",new {stopped=true});return 0;
                }
            }
            if(File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"update-test-mode"))&&(args.Length==0||args.Length==2&&args[0]=="--instance")) {
                var isolatedStore=Instances.Open(AppDomain.CurrentDomain.BaseDirectory,args.Length==0?null:args[1]);
                return InstallerChecks.RestartFixture(isolatedStore,restart);
            }
            var startupCheck=Array.IndexOf(args,"--startup-args-check");
            if(startupCheck>=0&&startupCheck+2<args.Length) {
                var debug=args[startupCheck+1]=="debug";
                var expected=args[startupCheck+2]=="-"?null:Encoding.UTF8.GetString(Convert.FromBase64String(args[startupCheck+2]));
                var switches=args.Where(a=>a.StartsWith("--edge-webview-switches=",StringComparison.Ordinal)).ToArray();
                return Environment.GetEnvironmentVariable(StartupChecks.ArgumentsVariable)==expected&&
                    (debug?switches.Length==1&&switches[0]=="--edge-webview-switches="+StartupChecks.DebugArguments:switches.Length==0)?0:1;
            }
            if(args.Length==2&&args[0]=="--update-probe") {
                try {var update=new GitHubReleases().CheckUpdate(CancellationToken.None).GetAwaiter().GetResult();File.WriteAllText(args[1],Json.Encode(new {current=Updates.CurrentVersion,build=Updates.BuildVersion,latest=update.version,available=update.available,url=update.url}));return 0;}
                catch(Exception error){Console.Error.WriteLine("TLS="+System.Net.ServicePointManager.SecurityProtocol);while(error!=null){Console.Error.WriteLine(error.GetType().Name+": "+error.Message);error=error.InnerException;}return 1;}
            }
            if(args.Length==2&&args[0]=="--process-check") {
                var alive=RuntimeStore.Alive(int.Parse(args[1]));Console.WriteLine("Query-only process check: "+alive);return alive?0:2;
            }
            if(args.Length==1&&args[0]=="--dual-probe") {
                foreach(var process in Process.GetProcessesByName("WuwaTappo"))using(process) {
                    var path=Platform.ProcessPath(process.Id);
                    Console.WriteLine("pid="+process.Id+" installation="+(path==null?"unavailable":new DirectoryInfo(Path.GetDirectoryName(path)).Name));
                    if(path!=null)try {Console.WriteLine("verifiedPort="+Instances.PortFor(path));}catch(Exception error){Console.WriteLine(error.Message);}
                }
                return 0;
            }
            if(args.Length==2&&args[0]=="--panel-lease-check") {
                using(var panel=new Panel(new RuntimeStore(args[1]),preview:true))return panel.ClaimInstance()?0:2;
            }
            if(args.Length==2&&args[0]=="--instance-lease-check") {
                try {using(Instances.Acquire(args[1]))return 0;}catch(InvalidOperationException){return 2;}
            }
            if(args.Length==2&&args[0]=="--panel-child") return PanelChild(args[1]);
            var suite=args.Length==0?"All":args.Length==2&&args[0]=="--suite"?args[1]:null;
            suite=new[]{"All","Worker","Panel","Platform","ClaimPresentation"}.FirstOrDefault(value=>string.Equals(value,suite,StringComparison.OrdinalIgnoreCase));
            if(suite==null) {Console.Error.WriteLine("Use --suite All|Worker|Panel|Platform|ClaimPresentation");return 1;}
            Console.SetOut(new StreamWriter(Console.OpenStandardOutput(),new UTF8Encoding(false)) {AutoFlush=true});
            Console.SetError(new StreamWriter(Console.OpenStandardError(),new UTF8Encoding(false)) {AutoFlush=true});
            root=Path.Combine(Path.GetTempPath(),"tappo-native-tests-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
            try {
                if(suite=="All"||suite=="Worker") {
                    Stage("Policies");Policies();
                    Stage("Files");Files();
                    Stage("ClaimHistoryChecks");checks+=ClaimHistoryChecks.Run();
                    Stage("SynthesisChecks");checks+=SynthesisChecks.Run();
                    Stage("DiagnosticEvidenceChecks");checks+=DiagnosticEvidenceChecks.Run();
                    Stage("Clocks");Clocks().GetAwaiter().GetResult();
                    Stage("Workers");Workers().GetAwaiter().GetResult();
                    Stage("WakeReplenishment");WakeReplenishment().GetAwaiter().GetResult();
                    Stage("BoostObservations");BoostObservations().GetAwaiter().GetResult();
                    Stage("Resets");Resets().GetAwaiter().GetResult();
                    Stage("QueryRetries");QueryRetries().GetAwaiter().GetResult();
                    Stage("Connections");Connections().GetAwaiter().GetResult();
                    Stage("ServerChestConfirmation");ServerChestConfirmation().GetAwaiter().GetResult();
                    Stage("WaitForServerClaimBalance");WaitForServerClaimBalance().GetAwaiter().GetResult();
                    Stage("VersionPreflight");VersionPreflight().GetAwaiter().GetResult();
                    Stage("StartupChestClock");StartupChestClock().GetAwaiter().GetResult();
                    Stage("PendingChestClock");PendingChestClock().GetAwaiter().GetResult();
                    Stage("FixedPairWorker");FixedPairWorker().GetAwaiter().GetResult();
                    Stage("ClaimClickSync");ClaimClickSync().GetAwaiter().GetResult();
                    Stage("ClaimClickPersistence");ClaimClickPersistence().GetAwaiter().GetResult();
                    Stage("ClaimClickBackup");ClaimClickBackup().GetAwaiter().GetResult();
                    Stage("ClaimArchiveRetry");ClaimArchiveRetry().GetAwaiter().GetResult();
                    Stage("ClaimRetryDeadline");ClaimRetryDeadline().GetAwaiter().GetResult();
                    Stage("PairScheduling");PairScheduling().GetAwaiter().GetResult();
                    Stage("ConnectionChecks");checks+=ConnectionChecks.Run().GetAwaiter().GetResult();
                    Stage("RetryChecks");checks+=RetryChecks.Run().GetAwaiter().GetResult();
                    Stage("ResumeChecks");checks+=ResumeChecks.Run().GetAwaiter().GetResult();
                    Stage("RecoveryChecks");checks+=RecoveryChecks.Run().GetAwaiter().GetResult();
                    Stage("CapabilityChecks");checks+=CapabilityChecks.Run().GetAwaiter().GetResult();
                }
                if(suite=="All"||suite=="Panel") {
                    Stage("ResetPanels");ResetPanels();
                    Stage("Layouts");Layouts();
                    Stage("ClaimActivities");ClaimActivities();
                    Stage("CloseBehavior");CloseBehavior();
                    Stage("Lifecycle");Lifecycle();
                    Stage("ConnectionChecks.Panels");checks+=ConnectionChecks.Panels();
                    Stage("UpdatePanels");UpdatePanels();
                    Stage("StartupPanels");StartupPanels();
                    Stage("TrayRunControls");TrayRunControls();
                    Stage("ConsoleUiChecks");checks+=ConsoleUiChecks.Run();
                    Stage("PanelMessagingChecks");checks+=PanelMessagingChecks.Run();
                    Stage("PanelLifetimeChecks");checks+=PanelLifetimeChecks.Run();
                    Stage("DiagnosticChecks");checks+=DiagnosticChecks.Run();
                    Stage("AutoRunChecks");checks+=AutoRunChecks.Run();
                    Stage("ReleaseNotesChecks");checks+=ReleaseNotesChecks.Run();
                }
                if(suite=="All"||suite=="Panel"||suite=="ClaimPresentation") {
                    Stage("ClaimPresentation");ClaimPresentation();
                }
                if(suite=="All"||suite=="Platform") {
                    Stage("StartupChecks");checks+=StartupChecks.Run();
                    Stage("PetLifecycleChecks");checks+=PetLifecycleChecks.Run();
                    Stage("TransportChecks");checks+=TransportChecks.Run().GetAwaiter().GetResult();
                    Stage("UpdateChecks");checks+=Task.Run(() => UpdateChecks.Run()).GetAwaiter().GetResult();
                    Stage("InstallerChecks");checks+=InstallerChecks.Run().GetAwaiter().GetResult();
                }
                Stage("Cleanup");
            } finally {
                var target=Path.GetFullPath(root);var temp=Path.GetFullPath(Path.GetTempPath());
                if(target.StartsWith(temp,StringComparison.OrdinalIgnoreCase)&&Path.GetFileName(target).StartsWith("tappo-native-tests-")) Directory.Delete(target,true);
            }
            Console.WriteLine("PASS: "+checks+" native checks ("+suite+"); no account mutations, app restarts, or system policy changes.");return 0;
        }
        internal static string ActivitySummary(Panel panel) {
            return string.Join("\n",panel.E<ItemsControl>("ActivityRecords").Items.Cast<ActivityRecord>().Select(entry=>entry.Line));
        }
        static void ClaimPresentation() {
            var store=Store();
            var receipt=RuntimeStore.Now-10000;
            var state=State();
            var server=new ServerState {accountKey=state.accountKey,total=4000,consumed=2000,left=6000,right=7000};
            var journal=store.Begin(new Plan {kind="claim",side="left"},state,server);
            var reward=new RewardReceipt {assetId=123,assetName="fixture-reward",assetType="accessory",rarity="Rare"};
            journal.claimReceipt=ClaimEntry.FromReceipt(journal.id,receipt,reward);
            store.Write("pending.json",journal);
            store.Log("claim-received",new {side="left",operationId=journal.id,receivedAt=receipt});
            var status=new Status {running=true,paused=true,recovering=true,connected=true,pid=Process.GetCurrentProcess().Id,
                at=DateTimeOffset.UtcNow.ToString("o"),state=state};
            var observed=new Snapshot {operationId=journal.id,accountKey=state.accountKey,observedServer=server,
                outcome="pending",failureStage="verify",waitReason="consumption.cooldown",
                reward=reward,claimReceivedAt=receipt};
            using(var panel=new Panel(store,preview:true)) {
                panel.ReadStatus=()=>status;
                panel.Refresh();
                var initial=ActivitySummary(panel);
                var recent=panel.E<ItemsControl>("HarvestRecords");
                var row=(Panel.HarvestRow)recent.Items[0];
                Check(initial.EndsWith("已领取宝箱一 · 确认中")&&row.ConfirmationText=="确认中"&&
                    Worker.SingleClaimSync(journal,observed)==null,"legacy receipts or receipts without a bag increase should remain pending");
                observed.bagSatisfiedAt=receipt+60;
                status.claimSync=Worker.SingleClaimSync(journal,observed);
                panel.Refresh();
                Check(status.claimSync!=null&&ActivitySummary(panel)==initial.Replace("确认中","奖励已到账，等待账号同步"),
                    "the existing activity line did not change phase in place");
                Check(ReferenceEquals(row,recent.Items[0])&&row.ConfirmationText=="同步中"&&panel.E<TextBlock>("TotalValue").Text=="0"&&
                    panel.E<TextBlock>("StatusLabel").Text=="检查中"&&panel.E<TextBlock>("MainMessage").Text=="奖励已到账，正在等待账号同步",
                    "syncing should retain the reward row and leave the ledger total at zero");
                panel.E<ListBox>("Navigation").SelectedValue="ActivityPage";
                panel.Refresh();
                Check(panel.LogList.Items.Cast<ActivityRecord>().Any(item=>item.Message.Contains("奖励已到账，等待账号同步")),
                    "the full activity list did not update the receipt");
                panel.E<ListBox>("Navigation").SelectedValue="HarvestPage";
                panel.Refresh();
                Check(panel.HarvestHistoryList.Items.Cast<Panel.HarvestRow>().Single().ConfirmationText=="同步中",
                    "harvest details did not show the same phase");
                status.connected=false;
                panel.Refresh();
                Check(row.ConfirmationText=="确认中"&&!ActivitySummary(panel).Contains("奖励已到账")&&
                    panel.E<TextBlock>("MainMessage").Text!="奖励已到账，正在等待账号同步","disconnection kept the syncing display");
                status.connected=true;status.fault="结果尚未确认";
                panel.Refresh();
                Check(row.ConfirmationText=="确认中"&&!ActivitySummary(panel).Contains("奖励已到账"),"a fault kept the syncing display");
                status.fault=null;state.accountKey="other-account";
                panel.Refresh();
                Check(row.ConfirmationText=="确认中"&&!ActivitySummary(panel).Contains("奖励已到账"),"account change kept the syncing display");
                state.accountKey=server.accountKey;
                panel.Refresh();
                panel.ReadStatus=()=>{throw new IOException("fixture status unreadable");};
                panel.Refresh();
                Check(row.ConfirmationText=="确认中"&&!ActivitySummary(panel).Contains("奖励已到账"),
                    "unreadable runtime status left a live syncing label");
                panel.ReadStatus=()=>status;
                observed.accountSatisfiedAt=receipt+500;
                Check(Worker.SingleClaimSync(journal,observed)==null,"a prior account match must not be described as waiting for sync");
                new ClaimHistory(store,null).Record(journal.claimReceipt);
                store.Log("claim-confirmed",new {side="left",operationId=journal.id,receivedAt=receipt});
                store.ClearPending();status.recovering=false;status.paused=false;
                panel.Refresh();
                Check(ActivitySummary(panel)==initial.Replace("确认中","消耗 1,000 次")&&recent.Items.Count==1&&
                    ((Panel.HarvestRow)recent.Items[0]).ConfirmationText==""&&panel.E<TextBlock>("TotalValue").Text=="1",
                    "final confirmation duplicated the reward or changed the original receipt time");
            }
            var pairStore=Store();
            var pair=pairStore.Begin(new Plan {kind="claim-pair",side="left"},state,server);
            pair.left.outcome="success";pair.left.assetId=123;pair.left.clickNum=4000;pair.left.cost=1000;
            pair.left.sentAt=receipt-100;pair.left.receivedAt=receipt;pair.left.reward=reward;
            pair.right=new PairSlot {id="right",outcome="unknown"};
            var result=new PairResult {operationId=pair.id,accountKey=state.accountKey,outcome="pending",stage="verify",
                timing=new PairVerificationTiming {bagSatisfiedAt=receipt+60,awaitingDebit=true}};
            Check(Worker.PairClaimSync(pair,result,server)==null,"a pair with unknown right outcome was presented as syncing");
            pair.right.outcome="skipped";
            var leftOnly=Worker.PairClaimSync(pair,result,server);
            Check(leftOnly!=null&&leftOnly.receiptIds.SequenceEqual(new[]{pair.left.id}),"a skipped right box inherited left evidence");
            pair.right=new PairSlot {id="right",outcome="success",assetId=123,clickNum=4000,cost=1000,
                sentAt=receipt+50,receivedAt=receipt+70,reward=reward};
            Check(Worker.PairClaimSync(pair,result,server)==null,"a pair used bag evidence preceding the right receipt");
            result.timing.bagSatisfiedAt=receipt+100;
            status.claimSync=Worker.PairClaimSync(pair,result,server);
            Check(status.claimSync!=null&&status.claimSync.receiptIds.SequenceEqual(new[]{pair.left.id,pair.right.id}),
                "valid pair evidence did not cover both receipt IDs");
            pairStore.Write("pending.json",pair);
            pairStore.Log("claim-pair-slot",new {side="left",operationId=pair.left.id,outcome="success",receivedAt=pair.left.receivedAt});
            pairStore.Log("claim-pair-slot",new {side="right",operationId=pair.right.id,outcome="success",receivedAt=pair.right.receivedAt});
            status.recovering=true;status.paused=true;
            using(var panel=new Panel(pairStore,preview:true)) {
                panel.ReadStatus=()=>status;
                panel.Refresh();
                var activities=ActivitySummary(panel).Split('\n');
                var recent=panel.E<ItemsControl>("HarvestRecords").Items.Cast<Panel.HarvestRow>().ToArray();
                Check(activities.Length==2&&activities.All(line=>line.EndsWith("奖励已到账，等待账号同步"))&&
                    recent.Length==2&&recent.All(row=>row.ConfirmationText=="同步中")&&panel.E<TextBlock>("TotalValue").Text=="0",
                    "pair activity and harvest must update both matching receipt rows without counting them");
                status.claimSync=new ClaimSync {operationId="previous-operation",receiptIds=new[]{pair.left.id,pair.right.id}};
                panel.Refresh();
                Check(recent.All(row=>row.ConfirmationText=="确认中")&&!ActivitySummary(panel).Contains("奖励已到账"),
                    "stale status from a different operation was applied to the current pair");
            }
            result.stage="reward-verify";
            Check(Worker.PairClaimSync(pair,result,server)==null,"waiting for a bag reread was presented as account sync");
        }
        static void ClaimActivities() {
            var store=Store();
            var receivedAt=RuntimeStore.Now-10000;
            store.Log("claim-pair-slot",new {side="left",operationId="left",outcome="success",receivedAt});
            store.Log("claim-pair-slot",new {side="right",operationId="skipped",outcome="skipped"});
            store.Log("claim-received",new {side="right",operationId="right",receivedAt=receivedAt+2000});
            store.Log("boost-confirmed",new {delta=100});
            using(var panel=new Panel(store,preview:true)) {
                panel.Refresh();
                var pending=ActivitySummary(panel);
                var lines=pending.Split('\n');
                Check(lines.Length==3&&lines[0].EndsWith("已补充 100 次")&&
                    lines[1].EndsWith("已领取宝箱二 · 确认中")&&lines[2].EndsWith("已领取宝箱一 · 确认中"),
                    "activity did not show both successful receipts in time order");
                Check(lines[1].StartsWith(DateTimeOffset.FromUnixTimeMilliseconds(receivedAt+2000).ToLocalTime().ToString("MM-dd HH:mm:ss")+"    ")&&
                    lines[2].StartsWith(DateTimeOffset.FromUnixTimeMilliseconds(receivedAt).ToLocalTime().ToString("MM-dd HH:mm:ss")+"    "),
                    "activity receipt times are not shown in the local time zone");
                store.Log("claim-confirmed",new {side="left",operationId="left",receivedAt});
                panel.Refresh();
                Check(ActivitySummary(panel)==pending.Replace("宝箱一 · 确认中","宝箱一 · 消耗 1,000 次"),
                    "pair confirmation changed the original time or added another activity");
                store.Log("claim-confirmed",new {side="right",operationId="right",receivedAt=receivedAt+2000});
                store.Log("claim-confirmed",new {side="right",operationId="right",receivedAt=receivedAt+2000});
                panel.Refresh();
                Check(ActivitySummary(panel)==pending.Replace(" · 确认中"," · 消耗 1,000 次"),
                    "single confirmation changed the original time or added another activity");
            }
        }
        static void TrayRunControls() {
            var store=Store();using(var panel=new Panel(store,preview:true)) {
                var now=RuntimeStore.Now;Status status=null;string command=null;
                panel.ReadStatus=()=>status;panel.ReadClock=()=>now;panel.DispatchOverride=action=>command=action;panel.InitializeTray();
                var menu=(System.Windows.Forms.ContextMenuStrip)typeof(Panel).GetField("menu",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(panel);
                var run=panel.TrayRun;
                var exit=(System.Windows.Forms.ToolStripMenuItem)typeof(Panel).GetField("trayExit",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(panel);
                Check(!menu.Items.Cast<System.Windows.Forms.ToolStripItem>().Any(item=>item.Text.Contains("暂停")||item.Text.Contains("停止并")||item.Text=="停止后台"),"tray retains obsolete pause/stop entries");
                Check(run.Text=="启动后台"&&run.Enabled&&exit.Text=="退出助手","idle tray actions do not match the panel");
                run.PerformClick();Check(command=="start","idle tray does not start the background");
                status=new Status {running=true,pid=Process.GetCurrentProcess().Id,at=DateTimeOffset.FromUnixTimeMilliseconds(now).ToString("o"),connected=true};panel.Refresh();command=null;
                Check(run.Text=="停止运行"&&run.Enabled==panel.E<Button>("StartButton").IsEnabled&&exit.Text=="退出助手","running tray actions do not match the panel");
                status.paused=true;status.manuallyPaused=true;
                run.PerformClick();Check(command==null,"a stale tray action changed direction when clicked");
                panel.Refresh();command=null;
                Check(run.Text=="恢复运行"&&run.Enabled,"paused tray action does not offer resume");
                run.PerformClick();Check(command=="resume","stopped tray action does not resume the existing background");
                store.Write("pending.json",new {historical=true});panel.Refresh();command=null;
                run.PerformClick();Check(!run.Enabled&&!panel.E<Button>("StartButton").IsEnabled&&command==null,"tray bypasses pending-operation safeguards");
                store.ClearPending();status.at=DateTimeOffset.FromUnixTimeMilliseconds(now-60000).ToString("o");panel.Refresh();
                Check(!run.Enabled&&!panel.E<Button>("StartButton").IsEnabled,"stale status permits tray resume");
                panel.ReadStatus=()=>{throw new IOException("fixture read failure");};panel.Refresh();
                Check(!run.Enabled&&exit.Enabled&&exit.Text=="退出助手","failed status read leaves inconsistent tray controls");
            }
        }
        static void StartupPanels() {
            var store=Store();
            var startup=new LogonStartup(@"C:\测试目录\helper folder\WuwaTappoHelper.exe",store);
            string value=null;int writes=0;
            startup.ReadValue=()=>value;startup.WriteValue=text=>{value=text;writes++;};
            Check(!startup.Enabled,"autostart default enabled");
            Check(startup.Command=="\"C:\\测试目录\\helper folder\\WuwaTappoHelper.exe\"","autostart path not quoted");
            var other=new LogonStartup(@"C:\helper.exe",Instances.Open(store.Root,new string('A',64)));
            Check(other.Name!=startup.Name&&other.Command.EndsWith(" --instance "+new string('A',64)),"autostart instances share entry or lose binding");
            string oldValue=other.Command;
            other.ReadValue=()=>oldValue;other.WriteValue=text=>oldValue=text;
            startup.MigrateLegacy(new[]{other});
            Check(startup.Enabled&&oldValue==null,"global autostart did not replace the old owned entry");
            oldValue="some other command";
            startup.MigrateLegacy(new[]{other});
            Check(oldValue=="some other command","startup migration removed an unrelated command");
            value=null;writes=0;
            using(var panel=new Panel(store,preview:true)) {
                panel.ReadStartup=()=>startup.Enabled;panel.WriteStartup=startup.SetEnabled;
                panel.InitializeTray();
                var toggle=panel.E<CheckBox>("StartupCheckBox");
                toggle.IsChecked=true;toggle.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Check(startup.Enabled&&toggle.IsChecked==true&&panel.TrayStartup.Checked,"panel startup switch not synchronized");
                panel.TrayStartup.PerformClick();
                Check(value==null&&toggle.IsChecked==false&&!panel.TrayStartup.Checked,"tray startup switch not synchronized");
                value=startup.Command;panel.Refresh();
                Check(toggle.IsChecked==true&&panel.TrayStartup.Checked&&writes==2,"external startup change not reflected or refresh writes settings");
                startup.WriteValue=text=>{throw new UnauthorizedAccessException("denied");};
                panel.TrayStartup.PerformClick();
                Check(toggle.IsChecked==true&&panel.TrayStartup.Checked,"failed startup write changed state");
                Check(panel.E<TextBlock>("PageNotice").Text=="未能保存开机自启设置，请重试。","startup write failure missing or exposes system details");
                panel.ReadStartup=()=>{throw new IOException("unavailable");};panel.Refresh();
                Check(!toggle.IsEnabled&&!panel.TrayStartup.Enabled&&toggle.IsChecked==true,"startup read failure lost state or remained editable");
                Check(toggle.ToolTip==null&&string.IsNullOrEmpty(panel.TrayStartup.ToolTipText),"startup error retains a tooltip");
                panel.ReadStartup=()=>startup.Enabled;panel.Refresh();
                Check(toggle.IsEnabled&&panel.TrayStartup.Enabled,"startup read recovery remained disabled");
                Check(!File.Exists(store.FilePath("control.json")),"startup switch dispatched background command");
            }
            startup.WriteValue=text=>{};value=null;
            Reject(()=>startup.SetEnabled(true),"startup failed readback accepted");
            var longPath=new LogonStartup("C:\\"+new string('x',245)+"\\WuwaTappoHelper.exe",store);
            longPath.ReadValue=()=>null;longPath.WriteValue=text=>{throw new Exception("write should not run");};
            try {longPath.SetEnabled(true);throw new Exception("long startup command accepted");}
            catch(InvalidOperationException error){Check(error.Message.Contains("路径过长"),"long command reached registry write");}
        }
        static void Policies() {
            var s=State();Func<double> random=()=>0.5;
            var legacy=Json.Decode<Preference>("{\"mode\":\"clicker\"}");legacy.Validate();
            Check(legacy.reserveTarget==2000&&legacy.clickerRate==100,"legacy preference defaults");
            foreach(var target in Preference.ReserveTargets) foreach(var rate in Preference.ClickerRates) {
                s=State();s.available=0;
                var plan=Policy.Choose(s,"clicker",true,random,target,rate);
                Check(plan.delta==rate&&plan.delayMs==1000,"configured clicker rate");
                s.available=target-1;Check(Policy.Choose(s,"clicker",true,random,target,rate).delta==rate,"last clicker batch truncated");
                Check(Policy.Choose(s,"human",true,random,target,rate).delta==1,"legacy human mode inherited an inactive clicker speed");
                s.available=target-1+rate;Check(Policy.Choose(s,"clicker",true,random,target,rate).kind=="wait","clicker continued after overshoot");
                s.available=target+4;Check(Policy.Choose(s,"human",true,random,target,rate).kind=="wait","human continued after overshoot");
                s.available=target;Check(Policy.Choose(s,"clicker",true,random,target,rate).kind=="wait","configured target reached");
                s.available=target+200;Check(Policy.Choose(s,"human",true,random,target,rate).kind=="wait","lower target consumed balance");
            }
            foreach(var targetValue in new[]{1000,12345,99999999})foreach(var speed in new[]{1,1234,2000}) {
                s=State();s.available=targetValue-1;
                var custom=Policy.Choose(s,"brute",true,random,targetValue,speed);
                Check(custom.delta==speed&&custom.delayMs==1000,"custom brute batch or cadence");
                s.available+=speed;Check(Policy.Choose(s,"brute",true,random,targetValue,speed).kind=="wait","brute target stop");
                Check(Policy.Choose(State(),"brute",false,random,targetValue,speed).kind=="wait","brute throttle");
            }
            foreach(var invalid in new[]{0,-1,999,100000000,int.MaxValue})Reject(()=>new Preference {mode="brute",bruteReserveTarget=invalid}.Validate(),"invalid brute target accepted");
            foreach(var invalid in new[]{0,-1,2001,int.MaxValue})Reject(()=>new Preference {mode="brute",bruteRate=invalid}.Validate(),"invalid brute speed accepted");
            s=State();s.available=0;s.left=s.time;
            Check(Policy.Choose(s,"brute",true,random,10000,1000).delta==1000,"brute custom rate");
            Reject(()=>Policy.Choose(s,"clicker",true,random,3000,100),"invalid target accepted");
            Reject(()=>Policy.Choose(s,"clicker",true,random,2000,2000),"invalid rate accepted");
            s=State();s.available=0;
            Check(Policy.Choose(s,"brute",true,random).kind=="boost","brute must accumulate early");
            s.left=5000;s.available=721;Check(Policy.Choose(s,"brute",true,random).delta==100,"brute delta");
            s=State();s.available=0;s.buttons["left"]=false;s.buttons["right"]=false;
            Check(Policy.Choose(s,"brute",true,random).kind=="boost","brute must accumulate without buttons");
            s.left=s.time;Check(Policy.Choose(s,"brute",true,random).delta==100,"due chest without button must replenish");
            s.available=379;Check(Policy.Choose(s,"brute",true,random).delta==100,"low balance after wake must replenish");
            s.available=2000;Check(Policy.Choose(s,"brute",true,random).kind=="wait","claim at cooldown boundary");
            s.time+=2999;Check(Policy.Choose(s,"brute",true,random).kind=="wait","claim before safety margin");
            s.time++;Check(Policy.Choose(s,"brute",true,random).kind=="claim","API claim must not require a button after safety margin");
            foreach(var mode in Policy.Modes) {
                var boundary=State();boundary.left=boundary.time-2999;
                Check(Policy.Choose(boundary,mode,true,random).kind=="wait",mode+" claimed inside safety margin");
                boundary.left--;
                Check(Policy.Choose(boundary,mode,true,random).side=="left",mode+" missed safety margin boundary");
                boundary.left=boundary.time;boundary.right=boundary.time-3000;
                Check(Policy.Choose(boundary,mode,true,random).side=="right",mode+" blocked eligible other slot");
            }
            s.available=0;
            Check(Policy.Choose(s,"clicker",true,random).delta==100,"clicker rate");
            Check(Policy.Choose(s,"human",true,random).delta==1,"human rate");
            Check(Policy.Choose(s,"human",true,()=>0).delayMs==1000,"human rest");
            Check(Policy.Choose(s,"clicker",false,random).kind=="wait","boost throttling");
            s.left=s.time+1000;s.available=1234;
            var fullBatch=Policy.Choose(s,"clicker",true,random,2000,1000);s.available+=fullBatch.delta;
            Check(s.available==2234&&Policy.Choose(s,"clicker",true,random,2000,1000).kind=="wait","1234 to 2234 reserve threshold");
            s=State();s.time=7000;s.available=1000;s.left=s.right=4000;Check(Policy.Choose(s,"brute",false,random).side=="left","serial slots");
            s.claimBusy=true;Check(Policy.Choose(s,"clicker",true,random).kind=="wait","animation lock");
            s=State();s.available=null;Reject(()=>Policy.Choose(s,"brute",true,random),"missing count accepted");
            s=State();s.left=null;Reject(()=>Policy.Choose(s,"brute",true,random),"missing cooldown accepted");
            s=State();s.loggedIn=false;Check(Policy.Choose(s,"brute",true,random).kind=="wait","logged out");s.loggedIn=true;s.locked=true;Check(Policy.Choose(s,"brute",true,random).kind=="wait","update lock");
            var before=State();before.time=7000;before.left=before.right=4000;var after=Copy(before);after.consumed+=1000;after.available-=1000;after.left=9000;
            var a=new ServerState {accountKey="test-key",total=4000,consumed=2000,left=4000,right=4000};var b=new ServerState {accountKey="test-key",total=4000,consumed=3000,left=9000,right=4000};
            Policy.Confirm("left",before,after,a,b);checks++;
            Check(Policy.Choose(after,"brute",true,random).side=="right","second slot after confirmation");
            foreach(var damage in new Action<Snapshot>[] {x=>x.right=9000,x=>x.consumed=4000,x=>x.claimBusy=true,x=>{x.left=4000;x.right=9000;}}) {
                var bad=Copy(after);damage(bad);Reject(()=>Policy.Confirm("left",before,bad,a,b),"invalid claim confirmed");
            }
            b.left=9500;Reject(()=>Policy.Confirm("left",before,after,a,b),"server mismatch confirmed");
            Check(Policy.ConfirmRejected(70006,before,before,a,a).Contains("冷却"),"known rejection");
            Reject(()=>Policy.ConfirmRejected(12345,before,before,a,a),"unknown rejection cleared");
            Reject(()=>Policy.ConfirmRejected(70006,before,after,a,a),"changed state rejection cleared");
        }
        static void Files() {
            Check(RuntimeStore.Alive(Process.GetCurrentProcess().Id),"current process is not alive");
            Check(!RuntimeStore.Alive(0)&&!RuntimeStore.Alive(-1),"invalid process accepted");
            var store=Store();store.Write("preferences.json",new Preference {mode="human"});Check(store.Read<Preference>("preferences.json").mode=="human","preferences roundtrip");
            File.WriteAllText(store.FilePath("pending.json"),"{\"historical\":true}");
            Reject(()=>store.Begin(new Plan {kind="claim"},State(),new ServerState()),"historical journal overwritten");
            Check(File.ReadAllText(store.FilePath("pending.json"))=="{\"historical\":true}","journal changed");
            using(var reader=new FileStream(store.FilePath("preferences.json"),FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)) {
                store.Write("preferences.json",new Preference {mode="brute"});
                store.Write("preferences.json",new Preference {mode="clicker"});
            }
            Check(store.Read<Preference>("preferences.json").mode=="clicker","atomic status replacement");
            Check(Platform.InstallExecutable("\"Z:\\Missing App\"")==@"Z:\Missing App\WuwaTappo.exe","quoted install path");
            Check(!Platform.ValidPath(@"Z:\Missing App\WuwaTappo.exe"),"missing app accepted");
            Check(!Platform.ValidPath("WuwaTappo.exe"),"relative app accepted");
            var missing=Json.Decode<Snapshot>("{\"loggedIn\":true}");Reject(()=>Policy.Choose(missing,"brute",true,()=>0.5),"missing JSON counts accepted");
            RenderClaimScript();
            store.Write("control.json",new Command {id="previous-stop",action="disconnect"});Panel.PrepareStart(store);
            Check(store.Read<Command>("control.json").id=="previous-stop","start preflight wrote an unbound command");
            store.Write("lock.json",new {pid=Process.GetCurrentProcess().Id});
            var command=RuntimeStore.ReadText(store.FilePath("control.json"));Reject(()=>Panel.PrepareStart(store),"duplicate worker start accepted");
            Check(RuntimeStore.ReadText(store.FilePath("control.json"))==command,"duplicate start resumed active worker");
            var pid=Process.GetCurrentProcess().Id;
            store.Write("status.json",new {pid=pid,running=true});
            WorkerOwnership.BindControl(store,store.ReadWorkerStatus("status.json"),new Command());
            store.Write("lock.json",new {pid=pid,identity=(object)null});
            store.Write("status.json",new {pid=pid,running=true,identity=(object)null});
            var incomplete=store.ReadWorkerStatus("status.json");
            Check(WorkerOwnership.CanStart(store)&&!WorkerOwnership.MayBeRunning(store,incomplete),"incomplete native record fell back to a live PID");
            using(WorkerOwnership.Acquire(store)) {
                Check(WorkerOwnership.MayBeRunning(store,incomplete),"incomplete status ignored an occupied guard");
                Reject(()=>WorkerOwnership.BindControl(store,incomplete,new Command()),"incomplete native identity authorized a command");
            }
        }
        static void RenderClaimScript() {
            var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
            var socket=new System.Net.WebSockets.ClientWebSocket();
            var constructor=typeof(AppClient).GetConstructor(flags,null,new[]{typeof(System.Net.WebSockets.ClientWebSocket)},null);
            using(var client=(AppClient)constructor.Invoke(new object[]{socket})) {
                var caps=(Capabilities)typeof(AppClient).GetField("capabilities",flags).GetValue(client);
                var profile=new AppProfile {commonPath="/assets/common.js",clickPath="/assets/clicks.js",exports=new Dictionary<string,string> {
                    {"environment","env"},{"cookie",""},{"store","state"},{"locked","locked"},{"userInfo","user"},{"decode","decodeAlias"},
                    {"openChest","openAlias"},{"saveClicks","persistAlias"},{"bagList","bagAlias"},{"refreshPanel","ready"},
                    {"chestHost","https://api-mc-wuwatappo.kurogames-global.com"},{"chestCookie","cookieAlias"},{"chestToast","toastAlias"},{"chestRenew","renewAlias"}}};
                typeof(Capabilities).GetProperty("Profile").GetSetMethod(true).Invoke(caps,new object[]{profile});
                var journal=new Journal {action=new Plan {side="left"},before=State(),server=new ServerState {observedAt=123}};
                var script=(string)typeof(AppClient).GetMethod("ClaimScript",flags).Invoke(client,new object[]{journal,false});
                var tokens=System.Text.RegularExpressions.Regex.Matches(script,"__[A-Z_]+__");
                Check(tokens.Cast<System.Text.RegularExpressions.Match>().All(t=>new[]{"__SIDE__","__RECOVER__","__TAURI_INTERNALS__","__TAPPO_HELPER_TX__","__TAPPO_HELPER_QUERY__","__TAPPO_HELPER_CLICK_REPORT__","__TAPPO_HELPER_REPORT_TIMING__","__TAPPO_HELPER_NATIVE_COOLDOWN__"}.Contains(t.Value)),"unresolved claim bridge placeholders");
                Check(script.Contains("m[\"openAlias\"]")&&script.Contains("m[\"decodeAlias\"]"),"discovered claim aliases not rendered");
                Check(script.Contains("\"observedAt\":123"),"claim query baseline not rendered");
                Check(!script.Contains("persistAlias")&&!script.Contains("/assets/clicks.js"),"claim still depends on click persistence");
                Check(!script.Contains("__CLAIM_TRANSPORT__")&&script.Contains("const requestChest="),"single claim transport was not rendered");
                var pair=(string)typeof(AppClient).GetMethod("Script",flags).Invoke(client,new object[]{"pair",null});
                Check(!pair.Contains("__CLAIM_TRANSPORT__")&&pair.Contains("const requestChest=")&&pair.Contains("m[\"cookieAlias\"]"),
                    "paired claim transport was not rendered");
                journal.action.kind="claim-pair";
                foreach(var step in new[]{"left","observe"}) {
                    bool reachedTransport=false;
                    try {client.ClaimPair(journal,step).GetAwaiter().GetResult();}
                    catch(IOException) {reachedTransport=true;}
                    Check(reachedTransport,"paired claim could not reach the disconnected test transport");
                }
                var boost=(string)typeof(AppClient).GetMethod("Script",flags).Invoke(client,new object[]{"boost",State()});
                Check(boost.Contains("clicks[\"persistAlias\"]")&&boost.Contains("import(\"/assets/clicks.js\")"),"boost click persistence not rendered");
            }
        }
        static async Task Clocks() {
            long now=1000;int reads=0;var clock=new ChestClock(()=>now);Func<Task<ServerState>> read=()=>{reads++;return Task.FromResult(new ServerState {left=90000,right=120000});};
            await clock.Poll(read);for(now=2000;now<31000;now+=1000) await clock.Poll(read);Check(reads==1,"poll rate");
            await clock.Poll(read);Check(reads==2,"poll due");now=40000;clock.Accept(new ServerState {left=180000,right=120000});now=61000;await clock.Poll(read);Check(reads==2,"transaction refresh not reused");
            now=70000;await clock.Poll(()=>{throw new IOException("timeout");});Check(clock.Value.error!=null&&clock.Value.updatedAt==40000,"query failure freshness");
            now=71000;await clock.Poll(read);Check(reads==2,"failure hot retry");now=100000;await clock.Poll(read);Check(clock.Value.error==null,"query recovery");
            clock.Reset();Check(!clock.Value.updatedAt.HasValue,"logout cache retained");Reject(()=>clock.Accept(new ServerState {right=10}),"missing server time accepted");
        }
        static async Task Workers() {
            foreach(var action in new[]{"disconnect","stop-background","stop","poll","timeout","reject","success","boost","skip","wrong-slot","unknown-rejection","unverified-reward"}) {
                var store=Store();var client=new FakeClient();long now=100000;int loops=0,restores=0;
                bool historical=action=="disconnect"||action=="stop-background"||action=="stop"||action=="poll";
                if(historical) File.WriteAllText(store.FilePath("pending.json"),"{\"historical\":true}");
                if(!historical) {client.State.left=4000;client.State.time=7000;}
                if(action=="timeout") client.ThrowClaim=true;
                if(action=="reject") client.ClaimResult=()=>{var s=Copy(client.State);s.rejected=true;s.code=70006;return s;};
                if(action=="success") client.ClaimResult=()=>{var s=Copy(client.State);s.left=90000;s.consumed+=1000;s.available-=1000;return s;};
                if(action=="unverified-reward") {client.OmitReward=true;client.ClaimResult=()=>{var s=Copy(client.State);s.outcome="confirmed";s.left=90000;s.consumed+=1000;s.available-=1000;return s;};}
                if(action=="boost") {client.State.left=900000;client.State.right=900000;client.State.available=0;store.Write("preferences.json",new Preference {mode="clicker"});}
                if(action=="skip") client.ClaimResult=()=>{var s=Copy(client.State);s.skipped=true;s.reason="条件已变化";s.left=900000;return s;};
                if(action=="wrong-slot") client.ClaimResult=()=>{var s=Copy(client.State);s.right=90000;s.consumed+=1000;s.available-=1000;return s;};
                if(action=="unknown-rejection") client.ClaimResult=()=>{var s=Copy(client.State);s.rejected=true;s.code=12345;return s;};
                Worker worker=null;
                worker=new Worker(store,()=> {
                    if(action=="disconnect"||action=="stop-background"||action=="stop")
                        store.Write("control.json",new Command {id="fixture",action=action,targetSession=worker.Status.identity.session});
                    return Task.FromResult<IAppClient>(client);
                },async c=>{restores++;await c.Quit();},ms=>{now+=30000;if(++loops==2)worker.RequestDisconnect();return Task.FromResult(0);},()=>now);
                await worker.Run();
                Check(restores==(action=="stop"?1:0),action+" restore intent");Check(client.Quits==restores,action+" quit intent");Check(client.Closed==1,action+" connection cleanup");
                Check(!worker.Status.running&&worker.Status.automationDisconnected,action+" disconnect confirmation");
                Check(worker.Status.petClosed==(action=="stop"),action+" pet close result");
                Check(new ClaimHistory(store,null).Total==worker.Status.claimsThisRun,action+" persistent claim count");
                using(new FileStream(store.FilePath("worker.guard"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None)) { }
                store.Write("control.json",new Command {id="old-stop",action="stop",targetSession=worker.Status.identity.session});
                var nextClient=new FakeClient();nextClient.State.loggedIn=false;Worker next=null;int restartLoops=0;
                next=new Worker(store,()=>Task.FromResult<IAppClient>(nextClient),c=>{throw new Exception("restarting closed another pet");},ms=> {
                    if(++restartLoops==1)store.Write("control.json",new Command {id="unbound-stop",action="stop"});
                    else if(restartLoops==2)store.Write("control.json",new Command {id="restart",action="disconnect",targetSession=next.Status.identity.session});
                    else next.RequestDisconnect();
                    return Task.FromResult(0);
                },()=>now);
                await next.Run();Check(nextClient.Closed==1&&!next.Status.running,action+" worker could not restart after stopping");Check(!store.Exists("lock.json"),action+" stale lock");
                Check(restartLoops==2&&next.Status.commandId=="restart",action+" worker applied an old or unbound command");
                if(historical) {Check(File.ReadAllText(store.FilePath("pending.json"))=="{\"historical\":true}","historical record changed");Check(client.Claims==0&&client.Boosts==0,"pending allowed mutations");}
                if(action=="poll") Check(client.Reads==2,"paused historical polling");
                if(action=="timeout") Check(store.Exists("pending.json")&&client.Claims==1,"uncertain claim retried");
                if(action=="reject") Check(!store.Exists("pending.json")&&worker.Status.fault==null&&worker.Status.readRetryAt.HasValue&&client.Claims==2,"known rejection must wait and retry");
                if(action=="success") Check(!store.Exists("pending.json")&&worker.Status.claimsThisRun==1,"confirmed claim not cleared");
                if(action=="unverified-reward") Check(store.Exists("pending.json")&&worker.Status.claimsThisRun==0&&client.Claims==1&&worker.Status.fault!=null,"deduction without reward was counted as success");
                if(action=="boost") Check(!store.Exists("pending.json")&&client.Boosts==2&&client.State.available==200,"native boost loop");
                if(action=="skip") Check(!store.Exists("pending.json")&&client.Claims==1,"skipped action left journal");
                if(action=="wrong-slot"||action=="unknown-rejection") Check(store.Exists("pending.json")&&client.Claims==1,"unconfirmed result retried");
            }
        }
        static async Task VersionPreflight() {
            foreach(var scenario in new[]{"upgrade","failure"}) {
                var store=Store();var client=new FakeClient();client.State.appVersion="1.0.1";client.State.left=4000;client.State.time=7000;
                client.SnapshotResult=()=>Copy(client.State);
                client.VersionResult=()=> {
                    if(scenario=="failure") throw new IOException("version unavailable");
                    client.State.appVersion="1.0.2";return client.State.appVersion;
                };
                client.ClaimResult=()=> {var after=Copy(client.State);after.left=900000;after.consumed+=1000;after.available-=1000;return after;};
                Worker worker=null;int loops=0;
                worker=new Worker(store,()=>Task.FromResult<IAppClient>(client),c=>Task.FromResult(0),ms=> {
                    loops++;
                    if(loops==1)Check(client.Claims==0&&client.Boosts==0&&!store.Exists("pending.json"),scenario+" submitted before version validation");
                    if(scenario=="failure"||loops==2)worker.RequestDisconnect();return Task.FromResult(0);
                },()=>5000);
                await worker.Run();
                Check(client.Claims==(scenario=="upgrade"?1:0),scenario+" version preflight result");
                Check(!store.Exists("pending.json"),scenario+" version read created pending mutation");
                if(scenario=="failure")Check(worker.Status.readRetryCount==1,"version failure must use read-only retry");
            }
        }
        static async Task ServerChestConfirmation() {
            var store=Store();var client=new FakeClient();client.State.left=client.State.right=4000;client.State.time=7000;
            // The other local slot is already stale before this claim starts.
            client.State.right=3000;
            var raw=client.State;
            var server=new ServerState {accountKey="test-key",total=4000,consumed=2000,left=4000,right=4000};
            client.ServerResult=()=>new ServerState {accountKey="test-key",total=server.total,consumed=server.consumed,left=server.left,right=server.right};
            client.ClaimResult=()=> {
                server.consumed+=1000;server.left=900000;
                raw.consumed+=1000;raw.available-=1000;
                raw.buttons["left"]=false;raw.buttons["right"]=false;
                var confirmed=Copy(raw);confirmed.left=server.left;confirmed.right=server.right;
                return confirmed;
            };
            // Return the stale raw local times on subsequent reads, as the real pet does.
            client.SnapshotResult=()=>Copy(raw);
            Worker worker=null;
            worker=new Worker(store,()=>Task.FromResult<IAppClient>(client),c=>Task.FromResult(0),ms=> {
                worker.RequestDisconnect();return Task.FromResult(0);
            },()=>5000);
            await worker.Run();
            Check(client.Claims==1&&worker.Status.claimsThisRun==1,"server confirmation with stale local other-slot time");
            Check(worker.Status.fault==null&&!store.Exists("pending.json"),"server-confirmed claim retained as uncertain");
            Check(raw.left==4000&&raw.right==3000,"helper mutated pet local times");
        }
        static async Task StartupChestClock() {
            foreach(var scenario in new[]{"normal","missing","observed","wrong-account","wrong-operation","rate-limited"}) {
                var store=Store();var client=new FakeClient();const long now=100000;
                client.State.time=now;client.State.left=client.State.right=1000;
                var server=new ServerState {accountKey=client.State.accountKey,total=4000,consumed=2000,left=900000,right=1000};
                client.ServerResult=()=>server;
                bool publishedBeforeClaim=false;
                client.VersionResult=()=>{
                    publishedBeforeClaim=store.Read<Status>("status.json").chestTimes.left==server.left;
                    return "changed";
                };
                if(scenario!="normal")store.Begin(new Plan {kind="claim",side="left"},Copy(client.State),server);
                client.RecoveryResult=journal=>{
                    var after=Copy(client.State);
                    after.operationId=scenario=="wrong-operation"?"different":journal.id;
                    after.outcome=scenario=="missing"?"unknown":"pending";
                    if(scenario=="rate-limited"){after.httpStatus=429;after.retryAfterMs=60000;after.errorType="HttpError";}
                    if(scenario=="observed"||scenario=="wrong-account"||scenario=="wrong-operation") {
                        after.serverObservedAt=now-1;
                        after.observedServer=new ServerState {accountKey=scenario=="wrong-account"?"other":server.accountKey,
                            total=server.total,consumed=server.consumed,left=800000,right=server.right};
                    }
                    return after;
                };
                Worker worker=null;
                worker=new Worker(store,()=>Task.FromResult<IAppClient>(client),c=>Task.FromResult(0),ms=> {
                    worker.RequestDisconnect();return Task.FromResult(0);
                },()=>now);
                await worker.Run();
                var clock=worker.Status.chestTimes;
                Check(client.Claims==0&&store.Exists("pending.json")==(scenario!="normal"),scenario+" startup mutated a pending claim");
                if(scenario=="observed")Check(client.Reads==0&&clock.left==800000&&clock.updatedAt==now-1,"startup did not reuse the verified query");
                else if(scenario=="rate-limited")Check(client.Reads==0&&!clock.updatedAt.HasValue,"startup bypassed query backoff");
                else Check(client.Reads==1&&clock.left==server.left,scenario+" startup did not read the current account clock");
                if(scenario=="normal")Check(publishedBeforeClaim,"first cooldown was not published before version preflight");
            }
        }
        static async Task ClaimClickSync() {
            foreach(var scenario in new[]{"pair","single","boost","manual","report","query","regression","damaged"}) {
                var store=Store();var client=new FakeClient();var state=client.State;
                long now=100000,total=4000;
                state.time=now;state.left=1000;state.right=scenario=="single"?900000:2000;
                state.cumulative=4015;state.local=15;state.serverTotal=4000;state.available=2015;
                if(scenario=="regression")state.recentReportTotal=4015;
                if(scenario=="damaged")File.WriteAllText(store.FilePath("claim-click-blocks.json"),"{");
                if(scenario=="boost"||scenario=="damaged")store.Write("preferences.json",new Preference {mode=Preference.UnifiedMode,reserveTarget=5000});
                client.ServerResult=()=>new ServerState {accountKey=state.accountKey,total=total,consumed=state.consumed,
                    left=state.left,right=state.right,observedAt=now};
                var calls=new List<string>();
                client.PairResult=(j,c)=>{
                    calls.Add(c);
                    var result=new PairResult {operationId=j.id,accountKey=state.accountKey,outcome="unknown",stage="receipt-missing"};
                    if(c=="left") {
                        result.stage="request";
                        result.slot=new PairSlot{id=j.left.id,outcome="unknown",code=70003,clickNum=4000,queryTotal=4000,sentAt=now};
                    }
                    return result;
                };
                client.ClaimResult=()=>{var s=Copy(state);s.outcome="pending";return s;};
                client.RecoveryResult=j=>new Snapshot {operationId=j.id,accountKey=state.accountKey,outcome="unknown",
                    failureStage="receipt-missing",clickNum=4000,code=70003};
                int loops=0,waiting=0;long heldAt=0;bool archived=false;
                Worker worker=null;
                worker=new Worker(store,()=>Task.FromResult<IAppClient>(client),c=>Task.FromResult(0),ms=>{
                    loops++;now+=Math.Max(1000,ms);state.time=now;
                    if(worker.Status.recoveryStage=="receipt-missing"&&!archived) {
                        if(heldAt==0)heldAt=now;
                        if(now-heldAt>=48000) {
                            archived=true;
                            if(scenario=="manual"){state.left=state.right=900000;state.consumed+=2000;state.available-=2000;}
                            store.Write("control.json",new Command {targetSession=worker.Status.identity.session,id="archive",
                                action="reset",pendingHash=store.PendingHash()});
                        }
                    }
                    if(worker.Status.message=="等待桌宠同步点击数"&&++waiting==6) {
                        if(scenario=="report"){state.serverTotal=state.reportedClickTotal=4015;state.local=0;}
                        if(scenario=="query"||scenario=="regression")total=4015;
                    }
                    if(loops>=70||calls.Count>=4||client.Claims>1||client.Boosts>0||
                       scenario=="regression"&&calls.Count>0)worker.RequestDisconnect();
                    return Task.FromResult(0);
                },()=>now);
                await worker.Run();
                var resumed=scenario=="report"||scenario=="query";
                if(scenario=="damaged") {
                    Check(calls.Count==0&&client.Claims==0&&client.Boosts==1&&!store.Exists("pending.json"),"damaged guard blocked boost or allowed claim");
                    var repaired=new RuntimeStore(store.Root);
                    Check(repaired.ClickBlock(state.accountKey,399999).retryAt==400000&&
                        Directory.GetFiles(store.Runtime,"*.invalid").Length==1,"guard repair lost evidence or extended the wait");
                    continue;
                }
                var expected=scenario=="single"?"":resumed?"left,observe,left,observe":"left,observe";
                Check(string.Join(",",calls)==expected&&client.Claims==(scenario=="single"?1:0)&&client.Recoveries==client.Claims,
                    scenario+" repeated verification or sent an unexpected claim: "+string.Join(",",calls));
                Check((scenario=="regression"||archived)&&store.Exists("pending.json")== (resumed||scenario=="regression")&&
                    new ClaimHistory(store,null).Total==0,scenario+" archive or ledger mismatch");
                Check(scenario=="boost"?client.Boosts==1:scenario=="manual"?waiting==0:waiting>=6,scenario+" sync wait or boost mismatch");
                if(scenario=="pair") {
                    var reopened=new RuntimeStore(store.Root);var server=client.ServerResult();
                    var block=reopened.ClickBlock(server.accountKey);
                    Check(block.clickNum==4000&&block.retryAt==heldAt+48000+60000,"restart lost click block or changed deadline");
                    Check(reopened.ClickBlock("another")==null,"block leaked across accounts");
                }
            }
            var rightStore=Store();var before=State();
            var baseline=new ServerState {accountKey=before.accountKey,total=4000,consumed=2000,left=1000,right=2000};
            var pair=rightStore.Begin(new Plan {kind="claim-pair",side="left"},before,baseline);
            pair.left.outcome="success";pair.right=new PairSlot {outcome="unknown",sentAt=100000,code=70003,clickNum=4015};
            rightStore.Write("pending.json",pair);rightStore.ResolvePending(rightStore.PendingHash());
            baseline.consumed=3000;baseline.left=900000;
            var rightBlock=rightStore.ClickBlock(baseline.accountKey);
            Check(rightBlock.clickNum==4015&&rightBlock.AppliesTo(baseline),"left debit released the failed right claim");
            baseline.right=901000;Check(!rightBlock.AppliesTo(baseline),"manual right claim did not release block");
            using(var locked=File.Open(rightStore.FilePath("claim-click-blocks.json"),FileMode.Open,FileAccess.Read,FileShare.None))
                Check(rightStore.ClickBlock(baseline.accountKey).retryAt==long.MaxValue,"locked guard allowed a claim");
            Check(rightStore.ClickBlock(baseline.accountKey).retryAt==rightBlock.retryAt,"lock release did not restore the original guard");
        }
        static async Task ClaimClickPersistence() {
            const string guards="claim-click-blocks.json",backup="pending-claim-click.json";
            var store=Store();var client=new FakeClient();var state=client.State;
            var baseline=new ServerState {accountKey=state.accountKey,total=4000,consumed=2000,left=1000,right=900000};
            var claim=store.Begin(new Plan {kind="claim",side="left"},Copy(state),baseline);
            var hash=store.PendingHash();
            client.RecoveryResult=j=>new Snapshot {operationId=j.id,accountKey=state.accountKey,outcome="unknown",
                failureStage="receipt-missing",clickNum=4015,code=70003};
            Worker worker=null;int loops=0;
            worker=new Worker(store,()=>Task.FromResult<IAppClient>(client),c=>Task.FromResult(0),ms=>{
                if(++loops>=2)worker.RequestDisconnect();
                return Task.FromResult(0);
            },()=>100000);
            using(File.OpenRead(store.FilePath("pending.json")))await worker.Run();
            Check(client.Recoveries==1&&client.Claims==0&&store.PendingHash()==hash&&store.Exists(backup),
                "locked single claim lost its fallback or repeated recovery");
            // Reopen with no worker memory. Losing the archive race must not count as another 70003.
            store=new RuntimeStore(store.Root);
            using(File.OpenRead(store.FilePath("pending.json")))Reject(()=>store.ResolvePending(hash,148000),"locked archive moved");
            var first=store.ClickBlock(state.accountKey,148000);
            Check(store.PendingHash()==hash&&store.Exists(backup)&&first!=null&&first.clickNum==4015&&
                first.operationId==claim.id&&first.retryAt==208000,"offline confirmation lost the actual sent count");
            store=new RuntimeStore(store.Root);
            store.ResolvePending(hash,149000);
            var retry=store.ClickBlock(state.accountKey,149000);
            Check(!store.Exists(backup)&&!store.Exists("pending.json")&&retry.waitSeconds==60&&retry.retryAt==209000,
                "archive retry doubled the wait or lost the confirmation deadline");
            var next=store.Begin(new Plan {kind="claim",side="left"},Copy(state),baseline);
            next.clickNum=4015;next.claimErrorCode=70003;store.Write("pending.json",next);
            store.ResolvePending(store.PendingHash(),210000);
            Check(store.ClickBlock(state.accountKey,210000).retryAt==330000,"a distinct failure did not double the wait");

            var locked=Store();var recovering=new FakeClient {RecoveryResult=client.RecoveryResult};
            locked.Begin(new Plan {kind="claim",side="left"},Copy(state),baseline);
            locked.Write(backup,new {operationId=claim.id,accountKey=state.accountKey,code=70003,clickNum=4000});
            long now=100000;bool deferred=false;loops=0;
            using(var primary=File.OpenRead(locked.FilePath("pending.json")))
            using(var secondary=File.OpenRead(locked.FilePath(backup))) {
                worker=new Worker(locked,()=>Task.FromResult<IAppClient>(recovering),c=>Task.FromResult(0),ms=>{
                    if(++loops==1) {
                        deferred=worker.Status.recovering&&worker.Status.readRetryAt.HasValue;
                        primary.Dispose();secondary.Dispose();
                    } else worker.RequestDisconnect();
                    now+=10000;return Task.FromResult(0);
                },()=>now);
                await worker.Run();
            }
            var saved=locked.Read<Journal>("pending.json");
            Check(deferred&&saved.claimErrorCode==70003&&saved.clickNum==4015&&recovering.Recoveries==1&&
                recovering.Claims==0&&worker.Status.recoveryStage=="receipt-missing","double lock lost or repeated the observation");
            using(File.Open(locked.FilePath(backup),FileMode.Open,FileAccess.Read,FileShare.None))
                locked.ResolvePending(locked.PendingHash(),now);
            Check(!locked.Exists("pending.json")&&locked.ClickBlock(state.accountKey,now).retryAt==now+60000,
                "complete primary still depended on the locked backup");

            foreach(var foreignAccount in new[]{false,true}) {
                var other=Store();var j=other.Begin(new Plan {kind="claim",side="left"},Copy(state),baseline);
                other.Write(backup,new {operationId=foreignAccount?j.id:claim.id,accountKey=foreignAccount?"other":state.accountKey,
                    code=70003,clickNum=4015});
                other.ResolvePending(other.PendingHash(),100000);
                Check(!other.Exists(guards),"unrelated fallback blocked another claim");
            }
            foreach(var field in new[]{"retryAt","clickNum","consumed","side","deadline","waitSeconds"}) {
                var broken=Store();
                var record=Json.Decode<Dictionary<string,object>>(Json.Encode(first));record.Remove(field);
                broken.Write(guards,new Dictionary<string,object>{{state.accountKey,record}});
                var original=RuntimeStore.ReadText(broken.FilePath(guards));
                var fallback=broken.ClickBlock(state.accountKey,100000);
                Check(fallback!=null&&fallback.retryAt==400000&&fallback.AppliesTo(baseline)&&
                    new RuntimeStore(broken.Root).ClickBlock("another",399999).retryAt==400000&&
                    RuntimeStore.ReadText(Directory.GetFiles(broken.Runtime,"*.invalid").Single())==original,
                    "missing "+field+" bypassed or extended the damaged-file wait");
            }
        }
        static async Task ClaimClickBackup() {
            const string backup="pending-claim-click.json";
            foreach(var mode in new[]{"complete","empty","malformed","locked","conflict","missing-count","guard-locked"}) {
                var store=Store();var client=new FakeClient();var state=client.State;
                long now=100000;
                state.time=now;state.left=1000;state.right=900000;state.serverTotal=4000;state.local=0;
                var server=new ServerState {accountKey=state.accountKey,total=4000,consumed=2000,left=1000,right=900000};
                var j=store.Begin(new Plan {kind="claim",side="left"},Copy(state),server);
                if(mode=="complete"||mode=="missing-count")j.claimErrorCode=70003;
                if(mode=="complete"||mode=="conflict")j.clickNum=4015;
                store.Write("pending.json",j);
                var hash=store.PendingHash();
                if(mode=="conflict")store.Write(backup,new {operationId=j.id,accountKey=state.accountKey,code=70003,clickNum=4000});
                else if(mode!="missing-count")File.WriteAllText(store.FilePath(backup),mode=="empty"?"":"{");
                if(mode=="guard-locked") {
                    using(File.Open(store.FilePath("claim-click-blocks.json"),FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None))
                        Reject(()=>store.ResolvePending(hash,now),"archived without persisting the fallback wait");
                    Check(store.PendingHash()==hash&&store.Exists(backup),"failed guard write lost evidence");
                    continue;
                }
                using(mode=="locked"?File.Open(store.FilePath(backup),FileMode.Open,FileAccess.Read,FileShare.None):null)
                    store.ResolvePending(hash,now);
                store=new RuntimeStore(store.Root);
                var guard=store.ClickBlock(state.accountKey,now);
                Check(!store.Exists("pending.json")&&guard!=null&&guard.operationId==j.id&&
                    guard.retryAt==(mode=="complete"?160000:400000)&&store.ClickBlock("other",now)==null&&
                    store.Exists(backup)==(mode!="missing-count"),mode+" wrong backup ownership or deadline");
                if(mode=="complete") {
                    Check(guard.clickNum==4015,"damaged backup changed the primary count");
                    continue;
                }
                if(mode!="malformed")continue;
                // A new trusted total cannot bypass an unknown sent count. Boosting must still work.
                state.serverTotal=state.cumulative=server.total=4100;state.available=2100;
                store.Write("preferences.json",new Preference {mode=Preference.UnifiedMode,reserveTarget=5000});
                client.ServerResult=()=>new ServerState {accountKey=state.accountKey,total=4100,consumed=2000,
                    left=1000,right=900000,observedAt=now,queryStartedAt=now};
                long sentAt=0;int loops=0;
                client.ClaimResult=()=>{sentAt=now;var s=Copy(client.State);s.outcome="pending";return s;};
                Worker worker=null;
                worker=new Worker(store,()=>Task.FromResult<IAppClient>(client),c=>Task.FromResult(0),ms=>{
                    if(++loops==1)now=399999;
                    else if(loops==2)now=400000;
                    else worker.RequestDisconnect();
                    client.State.time=now;return Task.FromResult(0);
                },()=>now);
                await worker.Run();
                Check(client.Boosts==2&&client.Claims==1&&sentAt==400000&&client.Recoveries==0&&
                    new ClaimHistory(store,null).Total==0,"backup uncertainty blocked boosting or released the claim too early");
            }
        }
        static async Task ClaimArchiveRetry() {
            foreach(var mode in new[]{"backup","already-counted","changed","still-unknown"}) {
                var store=Store();var state=State();var account=state.accountKey;
                state.left=1000;state.right=900000;state.serverTotal=4000;state.local=0;
                var baseline=new ServerState {accountKey=account,total=4000,consumed=2000,left=1000,right=900000};
                Func<Journal> begin=()=>store.Begin(new Plan {kind="claim",side="left"},Copy(state),baseline);
                foreach(long at in new[]{100000L,210000L}) {
                    var prior=begin();prior.claimErrorCode=70003;prior.clickNum=4000;
                    store.SaveClaimEvidence(prior);
                    store.ResolvePending(store.PendingHash(),at);
                }
                Check(store.ClickBlock(account,330000).waitSeconds==120,"missing second failure baseline");
                var third=begin();third.claimErrorCode=70003;third.clickNum=mode=="changed"?4015:4000;
                var hash=store.PendingHash();
                using(File.OpenRead(store.FilePath("pending.json"))) {
                    store.SaveClaimEvidence(third);
                    if(mode=="already-counted") {
                        Reject(()=>store.ResolvePending(hash,379000),"locked archive moved");
                        Check(store.ClickBlock(account,379000).waitSeconds==240,"third failure not counted");
                    }
                    using(File.Open(store.FilePath("pending-claim-click.json"),FileMode.Open,FileAccess.Read,FileShare.None)) {
                        foreach(long at in new[]{380000L,381000L}) {
                            Reject(()=>store.ResolvePending(hash,at),"double lock moved pending");
                            store=new RuntimeStore(store.Root);
                            var hold=store.ClickBlock(account,at);
                            Check(store.PendingHash()==hash&&hold.waitSeconds==0&&hold.retryAt==at+300000&&
                                store.ClickBlock("other",at)==null,"temporary hold was lost or leaked across accounts");
                        }
                    }
                }
                long now=382000;
                using(mode=="still-unknown"?File.Open(store.FilePath("pending-claim-click.json"),FileMode.Open,FileAccess.Read,FileShare.None):null)
                    store.ResolvePending(hash,now);
                store=new RuntimeStore(store.Root);
                long due=mode=="changed"?442000:mode=="still-unknown"?682000:622000;
                Check(!store.Exists("pending.json")&&store.ClickBlock(account,now).retryAt==due,
                    mode+" archive retry lost the wait or counted the same failure twice");
                if(mode!="backup")continue;

                var client=new FakeClient {State=state};state.time=now;
                long sentAt=0;int loops=0;
                client.ClaimResult=()=>{sentAt=now;var result=Copy(state);result.outcome="pending";return result;};
                Worker worker=null;
                worker=new Worker(store,()=>Task.FromResult<IAppClient>(client),c=>Task.FromResult(0),ms=>{
                    if(++loops==1)now=442000;
                    else if(loops==2)now=621999;
                    else if(loops==3)now=622000;
                    else worker.RequestDisconnect();
                    state.time=now;return Task.FromResult(0);
                },()=>now);
                await worker.Run();
                Check(client.Claims==1&&sentAt==622000&&client.Recoveries==0&&store.Read<Journal>("pending.json").id!=third.id,
                    "worker did not respect the third failure deadline after archive retry");
            }
        }
        static async Task ClaimRetryDeadline() {
            foreach(var scenario in new[]{"repeat","cooldown","query-error","single","joined"}) {
                var store=Store();var client=new FakeClient();var state=client.State;
                long now=100000,deadline=0;int loops=0,confirmed=0;
                var attempts=new List<long>();var reads=new List<long>();var ids=new HashSet<string>();
                int observations=0;bool failed=false;
                state.time=now;state.left=1000;state.right=scenario=="single"?900000:2000;
                state.serverTotal=state.cumulative=4000;state.local=0;
                client.ServerResult=()=>{
                    reads.Add(now);
                    if(now==160000&&scenario=="query-error"){failed=true;throw new IOException("fixture");}
                    // Old single journals may record a request below the worker's original query.
                    bool joined=scenario=="joined"&&now==160000&&reads.Count(t=>t==now)==1;
                    bool cooling=(scenario=="cooldown"||scenario=="joined"&&!joined)&&now>=160000;
                    return new ServerState {accountKey=state.accountKey,total=scenario=="single"&&confirmed==0?4015:4000,consumed=2000,observedAt=now,
                        queryStartedAt=joined?159999:now,left=cooling?900000:state.left,right=cooling?900000:state.right};
                };
                client.PairResult=(j,c)=>{
                    var r=new PairResult {operationId=j.id,accountKey=state.accountKey,outcome="unknown",stage="receipt-missing"};
                    if(c=="observe")observations++;
                    else {
                        attempts.Add(now);ids.Add(j.id);r.stage="request";
                        r.slot=new PairSlot {id=j.left.id,outcome="unknown",sentAt=now,clickNum=4000,code=70003};
                    }
                    return r;
                };
                client.ClaimResult=()=>{attempts.Add(now);var s=Copy(state);s.outcome="pending";return s;};
                client.RecoveryResult=j=>new Snapshot {operationId=j.id,accountKey=state.accountKey,outcome="unknown",
                    failureStage="receipt-missing",clickNum=4000,code=70003};
                var waits=scenario=="repeat"?new[]{60,120,240,300,300}:new[]{60};
                Worker worker=null;
                worker=new Worker(store,()=>Task.FromResult<IAppClient>(client),c=>Task.FromResult(0),ms=>{
                    if(++loops>32)worker.RequestDisconnect();
                    if(worker.Status.recoveryStage=="receipt-missing"&&attempts.Count>confirmed) {
                        if(confirmed==waits.Length) {
                            // Leaving a second failure unconfirmed must never start a timer-driven recovery loop.
                            if(now>deadline+600000)worker.RequestDisconnect();
                            now+=601000;
                        } else {
                            deadline=now+waits[confirmed++]*1000L;
                            store.Write("control.json",new Command {targetSession=worker.Status.identity.session,id="reset"+confirmed,
                                action="reset",pendingHash=store.PendingHash()});
                        }
                    } else if(now<deadline)now=now<deadline-1?deadline-1:deadline;
                    else if(failed||scenario=="cooldown"&&now>=160000||scenario=="joined"&&now>=161000)worker.RequestDisconnect();
                    else now+=Math.Max(ms,1000);
                    state.time=now;return Task.FromResult(0);
                },()=>now);
                await worker.Run();
                Check(loops<=32&&confirmed==waits.Length,scenario+" deadline test stalled");
                if(scenario=="single") {
                    Check(attempts.Count==2&&attempts[1]==deadline&&client.Recoveries==2,"single retry deadline or duplicate verification");
                } else {
                    var expected=scenario=="repeat"?"100000,160000,280000,520000,820000,1120000":"100000";
                    Check(string.Join(",",attempts)==expected&&ids.Count==attempts.Count&&observations==attempts.Count,
                        scenario+" unexpected attempts or observations: "+string.Join(",",attempts));
                    Check(reads.Contains(159999)&&reads.Contains(160000)&&failed==(scenario=="query-error"),
                        scenario+" deadline did not refresh the pre-expiry query");
                    if(scenario=="joined")Check(reads.Any(t=>t>160000)||reads.Count(t=>t==160000)==2,"no fresh query after pre-expiry shared reply");
                }
                Check(client.Boosts==0&&new ClaimHistory(store,null).Total==0,"retry changed balance or reward history");
            }
        }
        static async Task FixedPairWorker() {
            foreach(var scenario in new[]{"success","left-skipped","right-skipped","right-timeout","left-result-lost","right-result-lost","pause-after-left","old-pause-after-left","reward-stalled","receipt-clock"}) {
                var store=Store();var client=new FakeClient();var calls=new List<string>();
                long now=100000;
                var state=client.State;state.time=now;state.left=1000;state.right=2000;
                state.cumulative=4015;state.local=15;state.serverTotal=4000;state.available=2015;
                var baseline=new ServerState {accountKey=state.accountKey,total=4000,consumed=2000,left=1000,right=2000,observedAt=now-400};
                client.ServerResult=()=>baseline;
                Worker worker=null;
                PairResult lost=null;
                client.PairResult=(journal,command)=>{
                    calls.Add(command);
                    var disk=store.Read<Journal>("pending.json");
                    var result=new PairResult {operationId=journal.id,accountKey=state.accountKey};
                    if(command!="observe") {
                        var intent=command=="left"?disk.left:disk.right;
                        Check(intent.outcome=="armed","pair intent missing before call");
                        if(command=="right") {
                            Check(disk.left.outcome=="success"&&disk.left.receivedAt.HasValue&&disk.bagBefore!=null&&
                                disk.left.id!=disk.right.id,"right started before durable first receipt");
                            if(scenario=="receipt-clock") {
                                var times=store.Read<Status>("status.json").chestTimes;
                                Check(times.left==900000&&times.right==baseline.right,"first receipt was not published before right submission");
                            }
                            if(scenario=="right-timeout")throw new IOException("fixture lost response");
                            if(scenario=="right-skipped"){result.outcome="skipped";return result;}
                        }else if(scenario=="left-skipped") {
                            result.outcome="skipped";
                            result.server=new ServerState {accountKey=baseline.accountKey,total=4000,consumed=2000,
                                left=900000,right=901000,observedAt=now-123};
                            return result;
                        }else if(scenario=="pause-after-left"||scenario=="old-pause-after-left") {
                            var session=scenario=="pause-after-left"?worker.Status.identity.session:Guid.NewGuid().ToString("N");
                            store.Write("control.json",new Command {targetSession=session,id="pause",action="pause"});
                        }
                        result.outcome="success";
                        var sentAt=scenario=="reward-stalled"?now-61000:now;
                        result.slot=new PairSlot {id=intent.id,outcome="success",assetId=42,cost=1000,clickNum=4000,sentAt=sentAt,
                            receivedAt=sentAt+(command=="left"?1:2),applied=true,
                            reward=new RewardDetails {assetName=command,assetType="emote",rarity="rare"}};
                        if(scenario=="receipt-clock")result.slot.receiptCooldown=command=="left"?900000:901000;
                        result.bagBefore=new Dictionary<string,long>{{"42",3}};
                        if(command+"-result-lost"==scenario) {
                            lost=result;throw new IOException("fixture lost response");
                        }
                        return result;
                    }
                    if(lost!=null) {
                        string side=scenario.StartsWith("left")?"left":"right";
                        result.outcome="recovered";result.recovered=new Dictionary<string,PairResult>{{side,lost}};
                        lost=null;return result;
                    }
                    var both=disk.right!=null&&disk.right.outcome=="success";
                    Check(new ClaimHistory(store,null).Total==0,"pair receipt was recorded before confirmation");
                    result.server=new ServerState {accountKey=baseline.accountKey,total=4000,consumed=both?4000:3000,left=900000,right=both?901000:2000};
                    result.state=Copy(state);result.state.consumed=result.server.consumed;
                    result.state.left=result.server.left;result.state.right=result.server.right;
                    result.outcome=scenario=="reward-stalled"?"pending":
                        disk.right!=null&&!both&&disk.right.outcome!="skipped"?"unknown":"confirmed";
                    if(scenario=="right-timeout")result.stage="receipt-missing";
                    if(scenario=="receipt-clock"){result.server=baseline;result.outcome="pending";}
                    return result;
                };
                var loops=0;
                Func<Worker> make=()=>new Worker(store,()=>Task.FromResult<IAppClient>(client),c=>Task.FromResult(0),
                    ms=>{
                        if(scenario.EndsWith("-result-lost"))now+=ms;
                        loops++;
                        if(scenario.EndsWith("-result-lost")?worker.Status.claimsThisRun>0||loops>30:
                           scenario!="left-skipped"||loops>=2)worker.RequestDisconnect();
                        return Task.FromResult(0);
                    },()=>now);
                worker=make();await worker.Run();
                if(scenario=="left-skipped") {
                    var times=worker.Status.chestTimes;
                    Check(string.Join(",",calls)=="left"&&client.Reads==1&&!store.Exists("pending.json")&&
                        times.left==900000&&times.right==901000&&times.updatedAt==now-123,
                        "unsent left slot lost the new query or scheduled another mutation");
                }else if(scenario=="right-skipped") {
                    Check(string.Join(",",calls)=="left,right,observe"&&!store.Exists("pending.json")&&worker.Status.claimsThisRun==1,
                        "unsent right slot prevented independent verification of the left receipt");
                }else if(scenario=="right-timeout") {
                    Check(store.Read<Journal>("pending.json").right.outcome=="armed","lost response discarded second intent");
                    worker=make();await worker.Run();
                    Check(store.Exists("pending.json")&&string.Join(",",calls)=="left,right,observe","restart replayed a pair request");
                    Check(worker.Status.recoveryStage=="receipt-missing"&&worker.Status.readRetryAt==null&&worker.Status.fault!=null,
                        "missing evidence failed to expose an actionable hold");
                }else if(scenario.EndsWith("-result-lost")) {
                    var both=scenario.StartsWith("right");
                    Check(string.Join(",",calls)==(both?"left,right,observe,observe":"left,observe,observe")&&
                        !store.Exists("pending.json")&&worker.Status.claimsThisRun==(both?2:1)&&new ClaimHistory(store,null).Total==(both?2:1),
                        "lost pair response was resent or failed to confirm exactly the original slots");
                }else if(scenario=="reward-stalled") {
                    Check(store.Exists("pending.json")&&worker.Status.fault!=null&&worker.Status.claimsThisRun==0,
                        "pair verification timeout did not preserve the journal and expose the fault");
                }else if(scenario=="receipt-clock") {
                    Check(store.Exists("pending.json")&&worker.Status.claimsThisRun==0&&
                          worker.Status.chestTimes.left==900000&&worker.Status.chestTimes.right==901000,
                          "stale verification rolled back receipt cooldowns or retired the journal");
                }else if(scenario=="pause-after-left") {
                    Check(string.Join(",",calls)=="left,observe"&&!store.Exists("pending.json")&&worker.Status.claimsThisRun==1,
                        "pause did not prevent right handoff");
                }else {
                    Check(string.Join(",",calls)=="left,right,observe"&&!store.Exists("pending.json")&&worker.Status.claimsThisRun==2,
                        "pair did not send both before verifying");
                }
                Check(client.Claims==0&&client.Boosts==0,"pair fell through to another mutation");
                var ledger=new ClaimHistory(store,null).Read();
                Check(ledger.operations.Length==worker.Status.claimsThisRun,"pair total differs from confirmed count");
                if(ledger.operations.Length>0) {
                    Check(ledger.receipts[0].receivedAt==100001&&ledger.receipts[0].reward.assetName=="left","left pair reward lost its receipt");
                    if(ledger.operations.Length==2)
                        Check(ledger.receipts[1].receivedAt==100002&&ledger.receipts[1].reward.assetName=="right","right pair reward merged with left");
                }
            }
        }
        static async Task PairScheduling() {
            const long start=100000;
            foreach(var scenario in new[]{"left-near","right-near","far","slots-change"}) {
                var store=Store();var client=new FakeClient();
                var now=start;
                var first=start-Policy.ClaimSafetyMarginMs;
                var gap=scenario=="far"?60000:scenario=="right-near"?5000:1750;
                var left=scenario=="right-near"?first+gap:first;
                var right=scenario=="right-near"?first:first+gap;
                var state=client.State;
                state.time=now;state.left=left;state.right=right;state.serverTotal=4000;
                client.ServerResult=()=>new ServerState {accountKey=state.accountKey,total=4000,consumed=2000,
                    left=left,right=right,observedAt=now};
                string selected=null;
                client.PairResult=(journal,command)=>{
                    Check(command=="left"&&selected==null&&now==start+gap,scenario+" double claim started at the wrong time");
                    selected="pair";
                    return new PairResult {operationId=journal.id,accountKey=state.accountKey,outcome="skipped"};
                };
                client.ClaimResult=()=>{
                    selected=store.Read<Journal>("pending.json").action.side;
                    return new Snapshot {accountKey=state.accountKey,outcome="skipped",skipped=true};
                };
                Worker worker=null;
                worker=new Worker(store,()=>Task.FromResult<IAppClient>(client),c=>Task.FromResult(0),ms=>{
                    if(selected!=null||now>=start+5000)worker.RequestDisconnect();
                    else {
                        Check(!store.Exists("pending.json")&&client.Boosts==0,scenario+" mutated while waiting for the other slot");
                        now+=ms;state.time=now;
                        if(scenario=="slots-change")state.right=right+1000;
                    }
                    return Task.FromResult(0);
                },()=>now);
                await worker.Run();
                var expected=scenario=="far"?0:scenario=="slots-change"?1000:gap;
                Check(selected==(scenario=="far"||scenario=="slots-change"?"left":"pair")&&now==start+expected&&
                    !store.Exists("pending.json")&&client.Boosts==0,scenario+" selected the wrong claim or exceeded the wait window");
            }
        }
        static async Task PendingChestClock() {
            var store=Store();var client=new FakeClient();long now=5000;var sides=new List<string>();
            var receivedAt=RuntimeStore.Now-1000;
            var state=client.State;state.time=now;state.left=state.right=1000;state.cumulative=5000;state.available=3000;
            var initial=new ServerState {accountKey=state.accountKey,total=5000,consumed=2000,left=1000,right=1000};
            var advanced=new ServerState {accountKey=state.accountKey,total=5000,consumed=3000,left=900000,right=1000};
            client.ServerResult=()=>initial;
            client.ClaimResult=()=>{
                sides.Add(store.Read<Journal>("pending.json").action.side);
                var after=Copy(client.State);after.outcome="pending";
                after.claimReceivedAt=sides.Count==1?receivedAt:(long?)null;
                if(sides.Count==1){after.receiptCooldown=900000;after.left=after.receiptCooldown;}
                return after;
            };
            client.RecoveryResult=journal=>{
                var after=Copy(client.State);after.operationId=journal.id;after.claimReceivedAt=receivedAt;
                after.left=advanced.left;after.consumed=advanced.consumed;after.available=2000;
                after.observedServer=advanced;after.serverObservedAt=6000;after.outcome="pending";
                if(now==8000){
                    after.outcome="confirmed";after.confirmedServer=advanced;
                    after.rewardVerified=true;after.reward=new RewardReceipt {assetId=1,quantityBefore=1,quantityAfter=2};
                    client.State=after;
                }
                return after;
            };
            Worker worker=null;
            worker=new Worker(store,()=>Task.FromResult<IAppClient>(client),c=>Task.FromResult(0),ms=>{
                var status=store.Read<Status>("status.json");
                if(now==5000)Check(status.chestTimes.left==advanced.left&&status.chestTimes.right==initial.right&&
                    store.Read<Journal>("pending.json").receiptCooldown==advanced.left&&status.claimsThisRun==0,
                    "single receipt did not publish its cooldown while verification was pending");
                if(now==5000)Check(File.ReadLines(store.FilePath("events.jsonl")).Any(line=>line.Contains("\"event\":\"claim-received\"")),
                    "single receipt did not publish an activity before verification");
                if(now==5000) {
                    var receipt=store.Read<Journal>("pending.json").claimReceipt;
                    Check(receipt!=null&&receipt.receivedAt==receivedAt&&receipt.reward.assetName=="test"&&
                        new ClaimHistory(store,null).Total==0,"single receipt lost its display evidence or entered the ledger too early");
                }
                if(now==6000||now==7000)Check(status.chestTimes.left==advanced.left&&status.chestTimes.updatedAt==6000&&
                    store.Exists("pending.json")&&status.claimsThisRun==0&&client.Claims==1,"early clock retired or replayed the pending claim");
                if(now==8000)Check(!store.Exists("pending.json")&&status.claimsThisRun==1&&client.Claims==1,"final confirmation did not retire just the first claim");
                if(now>=9000)worker.RequestDisconnect();
                now+=ms;client.State.time=now;
                return Task.FromResult(0);
            },()=>now);
            await worker.Run();
            Check(string.Join(",",sides)=="left,right"&&client.Reads==1,"second slot scheduling or query reuse changed");
            Check(File.ReadLines(store.FilePath("events.jsonl")).Count(line=>line.Contains("\"event\":\"claim-received\""))==1,
                "single receipt activity repeated during recovery");
        }
        static async Task WaitForServerClaimBalance() {
            var store=Store();var client=new FakeClient();long now=7000;int loops=0;
            client.State.time=now;client.State.left=4000;client.State.right=900000;
            client.State.cumulative=3015;client.State.available=1015;
            var server=new ServerState {accountKey="test-key",total=2990,consumed=2000,left=4000,right=900000};
            client.ServerResult=()=>new ServerState {accountKey=server.accountKey,total=server.total,consumed=server.consumed,left=server.left,right=server.right};
            client.ClaimResult=()=> {
                var after=Copy(client.State);after.available-=1000;after.consumed+=1000;after.left=900001;
                server.consumed=after.consumed;server.left=after.left;return after;
            };
            Worker worker=null;
            worker=new Worker(store,()=>Task.FromResult<IAppClient>(client),c=>Task.FromResult(0),ms=> {
                if(++loops<=2) {
                    Check(client.Claims==0&&client.Boosts==1&&!store.Exists("pending.json"),"balance wait must allow only the scheduled boost");
                    if(loops==2)Check(worker.Status.message=="等待桌宠同步服务器余额","balance sync wait not shown between boosts");
                    if(loops==2){server.total=3000;now+=5000;client.State.time=now;}
                } else worker.RequestDisconnect();
                return Task.FromResult(0);
            },()=>now);
            await worker.Run();
            Check(client.Claims==1&&worker.Status.claimsThisRun==1&&!store.Exists("pending.json"),"server-confirmed balance did not permit a single claim");
            foreach(var scenario in new[]{"total-behind","slot-not-due","reserve-met","consumed-mismatch"}) {
                store=Store();client=new FakeClient();now=7000;
                client.State.time=11000;client.State.left=4000;client.State.right=900000;
                client.State.available=scenario=="reserve-met"?2000:1200;
                client.State.cumulative=client.State.available+2000;
                client.State.serverTotal=scenario=="total-behind"?3200:3100;
                client.ServerResult=()=>new ServerState {accountKey="test-key",total=scenario=="reserve-met"?2900:3100,
                    consumed=scenario=="consumed-mismatch"?2001:2000,
                    left=scenario=="slot-not-due"?8000:4000,right=900000};
                worker=new Worker(store,()=>Task.FromResult<IAppClient>(client),c=>Task.FromResult(0),ms=>{
                    worker.RequestDisconnect();return Task.FromResult(0);
                },()=>now);
                await worker.Run();
                int expected=scenario=="total-behind"||scenario=="slot-not-due"?1:0;
                Check(client.Claims==0&&client.Boosts==expected&&!store.Exists("pending.json"),scenario+" blocked claim fallback");
            }
        }
        static async Task WakeReplenishment() {
            var store=Store();var client=new FakeClient();long now=5000;int loops=0;
            store.Write("preferences.json",new Preference {mode="brute",bruteRate=1621});
            client.State.available=379;client.State.buttons["left"]=client.State.buttons["right"]=false;
            client.BoostResult=(delta,before)=> {
                var after=Copy(before);after.available+=delta;after.cumulative+=delta;
                after.buttons["left"]=true;client.State=after;return after;
            };
            client.ClaimResult=()=> {
                var after=Copy(client.State);after.available-=1000;after.consumed+=1000;
                after.left=now+1800000;after.buttons["left"]=false;return after;
            };
            Worker worker=null;
            worker=new Worker(store,()=>Task.FromResult<IAppClient>(client),c=>Task.FromResult(0),ms=> {
                // Cross both cooldowns while the worker is suspended, then resume observation.
                if(++loops==1) {now+=7200000;client.State.time=now;}
                if(client.Claims>=1||loops>=5)worker.RequestDisconnect();return Task.FromResult(0);
            },()=>now);
            await worker.Run();
            Check(client.Boosts==1&&client.Claims==1,"wake must replenish before API claim");
            Check(worker.Status.fault==null&&!store.Exists("pending.json"),"wake recovery left uncertain operation");
            Check(client.State.available==1000&&client.State.consumed==3000,"wake balance confirmation");
        }
        static async Task BoostObservations() {
            foreach(var customMode in new[]{false,true}) {
                var store=Store();var client=new FakeClient();client.State.available=4900;client.State.left=client.State.right=900000;
                store.Write("preferences.json",new Preference {mode=customMode?"brute":"clicker",reserveTarget=5000,clickerRate=500,bruteReserveTarget=5000,bruteRate=500});
                long time=100000;int loops=0;var deltas=new List<int>();
                client.BoostResult=(delta,before)=>{deltas.Add(delta);var after=Copy(before);after.available+=delta;after.cumulative+=delta;client.State=after;return after;};
                Worker worker=null;
                worker=new Worker(store,()=>Task.FromResult<IAppClient>(client),c=>Task.FromResult(0),ms=>{
                    time+=ms;loops++;
                    if(deltas.Count==1)store.Write("preferences.json",new Preference {mode=customMode?"brute":"clicker",reserveTarget=10000,clickerRate=1000,bruteReserveTarget=10000,bruteRate=1000});
                    if(deltas.Count==2)store.Write("preferences.json",new Preference {mode=customMode?"brute":"clicker",reserveTarget=2000,clickerRate=100,bruteReserveTarget=2000,bruteRate=100});
                    if(loops>=8)worker.RequestDisconnect();
                    return Task.FromResult(0);
                },()=>time);
                await worker.Run();
                Check(deltas.SequenceEqual(new[]{500,1000}),"worker did not apply full batches, live target/rate or lower-target stop");
                Check(client.State.available==6400&&worker.Status.reserveTarget==2000&&worker.Status.clickerRate==100,"worker parameter status or balance incorrect");
                Check(!store.Exists("pending.json")&&worker.Status.fault==null,"configured boost left pending operation");
            }
            foreach(var scenario in new[]{"delayed","report-reset","timeout","consumed","slot","logout","overwritten","invalid-receipt"}) {
                var store=Store();var client=new FakeClient();client.State.available=0;client.State.left=client.State.right=900000;
                store.Write("preferences.json",new Preference {mode="clicker"});
                var before=Copy(client.State);int observations=0,waits=0;
                client.BoostResult=(delta,s)=> {
                    var after=Copy(s);
                    if(scenario=="report-reset") {after.cumulative-=50;after.available-=50;}
                    if(scenario=="consumed") after.consumed+=1000;
                    if(scenario=="slot") after.left++;
                    if(scenario=="logout") after.loggedIn=false;
                    if(scenario=="overwritten"||scenario=="invalid-receipt") {
                        after.boostOverwritten=true;after.boostAppliedTotal=s.cumulative+delta;after.boostReportTotal=s.cumulative;
                        after.serverTotal=s.cumulative;after.local=0;
                        if(scenario=="invalid-receipt")after.boostAppliedTotal=null;
                    }
                    return after;
                };
                client.SnapshotResult=()=> {
                    if(client.Boosts==0) return client.State;
                    observations++;var after=Copy(before);
                    if(scenario!="timeout"&&scenario!="invalid-receipt"&&observations>=3) {after.cumulative+=100;after.available+=100;}
                    return after;
                };
                Worker worker=null;
                worker=new Worker(store,()=>Task.FromResult<IAppClient>(client),c=>Task.FromResult(0),ms=> {
                    if(ms==250) waits++;else worker.RequestDisconnect();return Task.FromResult(0);
                },()=>100000);
                await worker.Run();
                bool confirmed=scenario=="delayed"||scenario=="report-reset"||scenario=="overwritten";
                Check(client.Boosts==1,scenario+" resent mutation");
                Check(store.Exists("pending.json")!=confirmed,scenario+" journal handling");
                Check((worker.Status.fault==null)==confirmed,scenario+" confirmation result");
                Check(waits==(scenario=="overwritten"?0:confirmed?3:scenario=="timeout"||scenario=="invalid-receipt"?12:0),scenario+" observation bound");
                if(scenario=="overwritten")Check(RuntimeStore.ReadText(store.FilePath("events.jsonl")).Contains("boost-overwritten"),"overwritten boost misreported as success");
                if(!confirmed) {
                    Check(RuntimeStore.ReadText(store.FilePath("events.jsonl")).Contains("boost-unconfirmed"),scenario+" observation missing");
                    Check(store.Read<Journal>("pending.json").before.cumulative==before.cumulative,scenario+" original state changed");
                    // Restarting must retain the operation and describe which action is blocked.
                    client.Boosts=0;worker=new Worker(store,()=>Task.FromResult<IAppClient>(client),c=>Task.FromResult(0),ms=>{worker.RequestDisconnect();return Task.FromResult(0);},()=>100000);
                    await worker.Run();
                    Check(client.Boosts==0&&worker.Status.fault.Contains("补充 100 次"),scenario+" restart lost pending action");
                }
            }
        }
        static async Task Resets() {
            foreach(var scenario in new[]{"success","changed","archive-failed","replayed"}) {
                var store=Store();var client=new FakeClient();client.State.left=client.State.right=900000;
                var journal="{\"action\":{\"kind\":\"boost\",\"delta\":5},\"at\":\"2026-10-27T05:22:16Z\"}";
                if(scenario!="replayed") File.WriteAllText(store.FilePath("pending.json"),journal);
                var hash=scenario=="replayed"?"old-hash":store.PendingHash();
                if(scenario=="archive-failed") File.WriteAllText(store.FilePath("history"),"blocked");
                Worker worker=null;worker=new Worker(store,()=> {
                    store.Write("control.json",new Command {id="reset-test",action="reset",pendingHash=scenario=="changed"?"wrong-hash":hash,targetSession=worker.Status.identity.session});
                    return Task.FromResult<IAppClient>(client);
                },c=>Task.FromResult(0),ms=>{worker.RequestDisconnect();return Task.FromResult(0);},()=>100000);
                await worker.Run();
                var success=scenario=="success"||scenario=="replayed";
                Check(worker.Status.resetCommandId=="reset-test"&&(worker.Status.resetError==null)==success,scenario+" reset acknowledgement");
                Check(!worker.Status.paused==success,scenario+" reset pause state");
                Check(client.Claims==0&&client.Boosts==0&&client.Quits==0,scenario+" reset mutated account");
                Check(store.Exists("pending.json")!=success,scenario+" reset pending retention");
                if(scenario=="success") {
                    var archive=Directory.GetFiles(store.FilePath("history"),"*.json").Single(p=>!p.EndsWith(".resolution.json"));
                    Check(File.ReadAllText(archive)==journal,"reset changed original bytes");
                    Check(File.ReadAllText(archive+".resolution.json").Contains(hash),"reset missing original digest");
                }
            }
        }
        // Skip idle one-second ticks, but let Worker run just before and exactly at the deadline.
        internal static long NextRetryTime(long now,int ms,long? deadline) {
            if(ms!=1000||!deadline.HasValue||deadline.Value<=now)return now+ms;
            return deadline.Value-now==1?deadline.Value:deadline.Value-1;
        }
        static async Task QueryRetries() {
            foreach(var scenario in new[]{"recover","bridge-switch","manual-pause","disconnect","persistent","snapshot","invalid-state"}) {
                var store=Store();var client=new FakeClient();long now=100000;int loops=0,snapshots=0;bool pauseSent=false;
                client.State.left=client.State.right=900000;
                store.Write("preferences.json",new Preference {mode="clicker"});
                if(scenario!="snapshot") client.State.available=0;
                long? expectedRetry=null;
                var retryDelays=new List<long?>();
                bool earlyQuery=false;
                client.ServerResult=()=> {
                    if(now<expectedRetry)earlyQuery=true;
                    if(scenario=="bridge-switch"&&client.Reads<=2)throw new AppQueryException(new QueryReply {errorType="AccountChanged"});
                    if(scenario=="recover"&&client.Reads==1)throw new AppQueryException(new QueryReply {errorType="TimeoutError"});
                    if(scenario=="recover"&&client.Reads==2)return new ServerState {accountKey="different-account"};
                    if(scenario!="snapshot"&&scenario!="invalid-state"&&(client.Reads<=2||scenario=="persistent")) throw new InvalidOperationException("query unavailable");
                    return new ServerState {accountKey="test-key",total=scenario=="invalid-state"?null:client.State.cumulative,consumed=client.State.consumed,left=client.State.left,right=client.State.right};
                };
                client.SnapshotResult=()=>{
                    if(now<expectedRetry)earlyQuery=true;
                    if(++snapshots==1&&scenario=="snapshot")throw new TimeoutException("read timeout");
                    return client.State;
                };
                Worker worker=null;
                worker=new Worker(store,()=>Task.FromResult<IAppClient>(client),c=>Task.FromResult(0),ms=> {
                    loops++;
                    expectedRetry=worker.Status.readRetryAt;
                    // Sample once per failed query, before advancing the simulated clock.
                    if(scenario=="persistent"&&client.Reads>retryDelays.Count)retryDelays.Add(expectedRetry-now);
                    bool controlPending=scenario=="disconnect"||scenario=="manual-pause"&&!pauseSent;
                    now=controlPending?now+ms:NextRetryTime(now,ms,expectedRetry);
                    if(scenario=="recover"&&worker.Status.readRetryCount==1&&worker.Status.readRetryQueryMessage!="服务器状态查询超时")
                        throw new Exception("server timeout classification missing");
                    if((scenario=="recover"||scenario=="bridge-switch")&&worker.Status.readRetryCount==2&&worker.Status.readRetryQueryMessage!="查询期间账号已变化")
                        throw new Exception("account change hidden by query retry");
                    if(worker.Status.readRetryCount>0&&scenario=="manual-pause"&&!pauseSent) {store.Write("control.json",new Command {targetSession=worker.Status.identity.session,id="pause-test",action="pause"});pauseSent=true;}
                    if(worker.Status.readRetryCount>0&&scenario=="disconnect") store.Write("control.json",new Command {targetSession=worker.Status.identity.session,id="disconnect-test",action="disconnect"});
                    if(client.Boosts>0||worker.Status.fault!=null||scenario=="persistent"&&worker.Status.readRetryCount==6||
                        scenario=="manual-pause"&&pauseSent&&worker.Status.readRetryCount==0||scenario=="snapshot"&&snapshots>1&&worker.Status.readRetryCount==0||loops>260) worker.RequestDisconnect();
                    return Task.FromResult(0);
                },()=>now);
                await worker.Run();
                Check(!earlyQuery,scenario+" queried before retry deadline");
                Check(loops<=260,scenario+" retry did not terminate");
                var log=RuntimeStore.ReadText(store.FilePath("events.jsonl"));
                var retries=log.Split('\n').Where(l=>l.Contains("\"read-query-retry\"")).Select(l=>Json.Decode<Dictionary<string,object>>(l)).ToArray();
                if(scenario=="recover"||scenario=="bridge-switch"||scenario=="manual-pause") {
                    Check(retries.Length==2&&Convert.ToInt32(retries[0]["backoffSeconds"])==5&&Convert.ToInt32(retries[1]["backoffSeconds"])==10,scenario+" backoff sequence");
                    Check(log.Contains("read-query-recovered")&&worker.Status.fault==null&&worker.Status.readRetryAt==null&&worker.Status.readRetryQueryMessage==null,scenario+" did not recover");
                    Check(client.Boosts==(scenario=="manual-pause"?0:1)&&client.Claims==0,scenario+" manual pause overridden");
                    Check(worker.Status.paused==(scenario=="manual-pause"),scenario+" pause intent lost");
                } else if(scenario=="persistent") {
                    Check(string.Join(",",retries.Select(r=>r["backoffSeconds"].ToString()))=="5,10,20,40,60,60","retry delay not capped");
                    var minimumMs=new[]{5000,10000,20000,40000,59000,59000};
                    Check(retryDelays.Count==minimumMs.Length,"unexpected retry deadline count: "+retryDelays.Count);
                    for(int i=0;i<minimumMs.Length;i++) {
                        int min=minimumMs[i],max=min+1000;
                        Check(retryDelays[i]>=min&&retryDelays[i]<=max,
                            "retry "+(i+1)+" expected "+min+".."+max+" ms, got "+(retryDelays[i].HasValue?retryDelays[i].ToString():"no deadline"));
                    }
                    Check(client.Boosts==0&&client.Claims==0&&worker.Status.fault==null,"read failure allowed mutation or permanent fault");
                } else if(scenario=="invalid-state") {
                    Check(retries.Length==0&&worker.Status.fault!=null&&client.Boosts==0,"malformed state retried");
                } else if(scenario=="snapshot") {
                    Check(retries.Length==1&&log.Contains("read-query-recovered")&&client.Boosts==0,"snapshot retry did not recover");
                } else Check(retries.Length==1&&client.Reads==1&&client.Boosts==0,"disconnect waited for retry");
            }
        }
        static async Task Connections() {
            long now=0;int reads=0;
            var ready=new object();
            var result=await AppClient.WaitForMain(()=>Task.FromResult(++reads<4?null:ready),ms=>{now+=ms;return Task.FromResult(0);},()=>now,2000);
            Check(result==ready&&reads==4&&now==1200,"lazy main window not awaited");
            now=0;bool expired=false;
            try {await AppClient.WaitForMain(()=>Task.FromResult<object>(null),ms=>{now+=ms;return Task.FromResult(0);},()=>now,1000);}catch(TimeoutException){expired=true;}
            Check(expired&&now==1200,"main window deadline ignored");
            reads=0;bool rejected=false;
            try {await AppClient.WaitForMain<object>(()=>{reads++;throw new InvalidOperationException("主窗口不唯一");},ms=>Task.FromResult(0),()=>0,1000);}catch(InvalidOperationException){rejected=true;}
            Check(rejected&&reads==1,"ambiguous main window retried");
            foreach(var scenario in new[]{"reconnect","unavailable","http","pending","claim-disconnect"}) {
                var store=Store();var old=new FakeClient();var fresh=new FakeClient();int initial=0,reconnections=0,loops=0;now=100000;
                old.State.left=old.State.right=fresh.State.left=fresh.State.right=900000;
                if(scenario=="pending") File.WriteAllText(store.FilePath("pending.json"),"{\"historical\":true}");
                old.SnapshotResult=()=>{if(scenario!="http")old.Connected=false;if(scenario!="claim-disconnect")throw new IOException("connection lost");return old.State;};
                if(scenario=="claim-disconnect") {old.State.left=4000;old.State.time=7000;old.ClaimResult=()=>{old.Connected=false;throw new IOException("claim connection lost");};}
                Worker worker=null;
                worker=new Worker(store,()=>{initial++;return Task.FromResult<IAppClient>(old);},c=>{throw new Exception("must not restart pet");},ms=> {
                    now+=ms;loops++;
                    if(fresh.Reads>0||fresh.Recoveries>0||scenario=="http"&&worker.Status.readRetryCount==2||loops>50)worker.RequestDisconnect();
                    return Task.FromResult(0);
                },()=>now,()=>{reconnections++;if(scenario=="unavailable"&&reconnections<3)throw new IOException("port not ready");return Task.FromResult<IAppClient>(fresh);});
                await worker.Run();
                Check(initial==1&&loops<=50,scenario+" restarted pet or stalled");
                if(scenario=="reconnect"||scenario=="unavailable") {
                    Check(reconnections==(scenario=="unavailable"?3:1)&&fresh.Reads>0&&worker.Status.fault==null,scenario+" did not restore connection");
                    Check(old.Closed==1&&fresh.Closed==1,scenario+" connection not disposed");
                } else if(scenario=="http")Check(reconnections==0,"HTTP failure restarted a live transport");
                else Check(reconnections==1,scenario+" pending outcome blocked reconnection");
                if(scenario=="claim-disconnect")Check(old.Claims==1&&store.Exists("pending.json"),"uncertain claim journal cleared");
                Check(old.Boosts==0&&fresh.Claims==0&&fresh.Boosts==0,scenario+" reconnect resent mutations");
            }
        }
        static void ResetPanels() {
            var store=Store();File.WriteAllText(store.FilePath("pending.json"),"{\"historical\":true}");
            using(var panel=new Panel(store,preview:true)) {
                panel.ReadStatus=()=>new Status();panel.ConfirmReset=()=>false;
                panel.ResetPending().GetAwaiter().GetResult();Check(store.Exists("pending.json"),"cancelled reset removed journal");
                panel.ConfirmReset=()=>true;
                using(var guard=new FileStream(store.FilePath("worker.guard"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None)) {
                    panel.ResetPending().GetAwaiter().GetResult();Check(store.Exists("pending.json"),"reset ignored worker guard");
                }
                panel.ConfirmReset=null;
                panel.Window.Show();panel.Refresh();panel.Window.UpdateLayout();
                var reset=panel.E<Button>("ResetPendingButton");
                var center=reset.TranslatePoint(new Point(reset.ActualWidth/2,reset.ActualHeight/2),panel.Window);
                var hit=System.Windows.Media.VisualTreeHelper.HitTest(panel.Window,center);
                Check(reset.IsVisible&&reset.IsEnabled&&hit!=null&&((System.Windows.Media.Visual)hit.VisualHit).IsDescendantOf(reset),
                    "offline reset button is not visible and clickable");
                bool accepted=false;
                var confirm=panel.Window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>{
                    var dialog=panel.Window.OwnedWindows.Cast<Window>().FirstOrDefault(window=>window.Title=="确认操作结果");
                    if(dialog==null)return;
                    var primary=dialog.FindName("PrimaryButton") as Button;
                    if(primary==null){dialog.Close();return;}
                    RenderConfirmation(dialog,"pending-confirmation.png");
                    accepted=true;primary.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }));
                reset.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if(confirm.Status==DispatcherOperationStatus.Pending)confirm.Abort();
                Check(accepted&&!store.Exists("pending.json")&&Directory.GetFiles(store.FilePath("history"),"*.resolution.json").Length==1&&
                    !store.Exists("control.json"),"offline reset button did not open the real dialog and archive the journal");
                Check(panel.E<Button>("ResetPendingButton").Visibility==Visibility.Collapsed,"resolved reset button visible");
                Check(ActivityLog.Parse(File.ReadAllLines(store.FilePath("events.jsonl")).Last()).message=="已保留记录，未重发上次操作",
                    "offline confirmation claimed the worker had resumed");
                File.WriteAllText(store.FilePath("pending.json"),"{broken");
                panel.Refresh();
                Check(!reset.IsEnabled&&panel.E<TextBlock>("PendingInstruction").Text.Contains("无法读取")&&
                    panel.E<TextBlock>("PendingConsequence").Visibility==Visibility.Collapsed,"unreadable journal offered normal confirmation");
                bool prompted=false;panel.ConfirmReset=()=>{prompted=true;return true;};
                panel.ResetPending().GetAwaiter().GetResult();
                Check(!prompted&&File.ReadAllText(store.FilePath("pending.json"))=="{broken","unreadable journal was confirmed");
                store.Write("pending.json",new Journal {id="synthesis",action=new Plan {kind=SynthesisPlan.Upgrade}});
                panel.Refresh();
                Check(reset.IsEnabled&&panel.E<TextBlock>("PendingConsequence").Visibility==Visibility.Visible,"repaired journal remained blocked");
                var synthesisDialog=ConfirmationDialog.ForPending(panel.Window,new Journal {action=new Plan {kind=SynthesisPlan.Upgrade}},"桌宠 2",true);
                Check(((TextBlock)synthesisDialog.Window.FindName("Message")).Text.Contains("关闭自动升阶合成"),"missing synthesis reset warning");
                synthesisDialog.Window.Close();
                var legacy=ConfirmationDialog.ForPending(panel.Window,new Journal {action=new Plan {kind="same-tier-synthesis"}},"桌宠 2",true);
                var legacyMessage=((TextBlock)legacy.Window.FindName("Message")).Text;
                Check(legacyMessage.Contains("桌宠 2 · 平阶合成")&&legacyMessage.Contains("后台已停止")&&legacyMessage.Contains("关闭自动升阶合成"),
                    "legacy synthesis confirmation lost action or consequences");
                legacy.Window.Close();
            }
            store=Store();File.WriteAllText(store.FilePath("pending.json"),"{}");
            using(var panel=new Panel(store)) {
                var identity=RuntimeIdentity.Create(store,"worker");
                panel.ReadStatus=()=>new Status {running=true,pid=Process.GetCurrentProcess().Id,at=DateTimeOffset.UtcNow.ToString("o")};
                panel.Refresh();Check(panel.E<TextBlock>("StatusLabel").Text=="状态未知","legacy PID-only status presented as current");
                using(WorkerOwnership.Acquire(store)) {
                    panel.ReadStatus=()=>new Status {identity=identity,running=true,paused=true,pid=Process.GetCurrentProcess().Id,at=DateTimeOffset.UtcNow.ToString("o")};
                    panel.Refresh();Check(!panel.E<Button>("ResetPendingButton").IsEnabled&&
                        panel.E<TextBlock>("StatusLabel").Text!="需处理"&&!panel.E<TextBlock>("DetailMessage").Text.Contains("确认并继续"),
                        "in-flight pause incorrectly directs the user to manual confirmation");
                    bool asked=false;panel.ConfirmReset=()=>{asked=true;return true;};panel.ResetPending().GetAwaiter().GetResult();
                    Check(!asked&&store.Exists("pending.json"),"in-flight reset accepted");
                    panel.ReadStatus=()=>new Status {identity=identity,running=true,paused=true,fault="unknown",pid=Process.GetCurrentProcess().Id,at=DateTimeOffset.UtcNow.ToString("o")};
                    panel.Refresh();Check(panel.E<Button>("ResetPendingButton").IsEnabled&&panel.E<Button>("ResetPendingButton").Visibility==Visibility.Visible,"blocked reset disabled");
                    string dispatched=null;panel.DispatchOverride=action=>dispatched=action;
                    panel.E<Button>("ResetPendingButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(dispatched=="reset","reset button did not dispatch");
                }
            }
        }
        static void Layouts() {
            var store=Store();
            using(var guard=WorkerOwnership.Acquire(store))
            using(var panel=new Panel(store)) {
                panel.InitializeTray();
                var state=State();state.left=RuntimeStore.Now+650000;state.right=RuntimeStore.Now-1000;
                var status=new Status {identity=RuntimeIdentity.Create(store,"worker"),at=DateTimeOffset.UtcNow.ToString("o"),pid=Process.GetCurrentProcess().Id,running=true,mode="brute",state=state,
                    chestTimes=new ChestTimes {updatedAt=RuntimeStore.Now,left=state.left,right=state.right}};
                panel.ReadStatus=()=>status;
                var images=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"previews");Directory.CreateDirectory(images);
                panel.Render(Path.Combine(images,"running.png"));
                Check(panel.Window.FindName("MainScroll")==null,"main panel still scrolls");Check(panel.E<Border>("ChestArea").ActualHeight<180,"chests too tall");
                Check(panel.E<TextBlock>("LeftTime").Text.Contains(":"),"server countdown missing");
                Check(panel.E<TextBlock>("RightTime").Text=="已就绪","ready slot missing");
                Check(panel.E<Button>("StartButton").IsEnabled&&(string)panel.E<Button>("StartButton").Content=="停止运行","running controls");
                status.readRetryAt=RuntimeStore.Now+10000;status.readRetryError="读取服务器状态失败";panel.Refresh();
                Check(panel.E<TextBlock>("StatusLabel").Text=="等待重试"&&panel.E<TextBlock>("DetailMessage").Text.Contains("秒后重试"),"retry status missing");
                status.readRetryStage="query";status.readRetryQueryMessage="服务器状态查询超时";panel.Refresh();
                Check(panel.E<TextBlock>("MainMessage").Text=="服务器状态查询超时"&&
                    panel.E<TextBlock>("DetailMessage").Text.EndsWith("秒后自动重试")&&
                    Convert.ToString(panel.E<TextBlock>("MiniStatusLabel").ToolTip).Contains("服务器状态查询超时"),"query cause or countdown missing");
                status.readRetryStage=status.readRetryQueryMessage=null;
                Check(panel.Window.FindName("RetryButton")==null,"removed retry entry is still present");
                string retryAction=null;panel.DispatchOverride=action=>retryAction=action;
                panel.E<Button>("StartButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(retryAction=="pause","retrying run cannot be stopped");
                status.paused=true;status.manuallyPaused=true;panel.Refresh();retryAction=null;
                panel.E<Button>("StartButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(retryAction=="resume","restart did not dispatch the retry-capable resume action");panel.DispatchOverride=null;
                status.paused=false;status.manuallyPaused=false;
                status.paused=true;panel.Refresh();Check(panel.E<TextBlock>("StatusLabel").Text=="已暂停","retry hid manual pause");
                status.paused=false;status.readRetryAt=null;status.readRetryError=null;panel.Refresh();
                Check(panel.Window.FindName("ExitButton")==null,"unexpected title exit button");
                Check(panel.Window.FindName("ExitMenuItem")==null&&panel.E<Border>("RootSurface").ContextMenu==null&&panel.TrayExitEnabled,"exit entry unavailable");
                panel.ReadStatus=()=>{throw new UnauthorizedAccessException("模拟读取失败");};panel.Refresh();
                Check(panel.TrayExitEnabled&&panel.E<Border>("RootSurface").ContextMenu==null,"status error disabled exit");panel.ReadStatus=()=>status;panel.Refresh();
                Check(panel.E<ItemsControl>("ActivityRecords").Visibility==Visibility.Visible&&panel.Window.FindName("ActivityScroll")==null&&panel.Window.FindName("ViewLogsButton")==null,"activity still exposes scrolling or a log window entry");
                status.paused=true;panel.Refresh();Check((string)panel.E<Button>("StartButton").Content=="启动后台","resume label");
                File.WriteAllText(store.FilePath("pending.json"),"{\"historical\":true}");status.manuallyPaused=true;panel.Refresh();Check(!panel.E<Button>("StartButton").IsEnabled,"pending controls");
                status.recovering=true;status.manuallyPaused=false;panel.Refresh();
                var trayRun=panel.TrayRun;
                Check(panel.E<Button>("StartButton").IsEnabled&&(string)panel.E<Button>("StartButton").Content=="停止运行"&&trayRun.Enabled&&trayRun.Text=="停止运行","automatic recovery disabled stop");
                string pauseCommand=null;panel.DispatchOverride=action=>pauseCommand=action;
                panel.E<Button>("StartButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Check(pauseCommand=="pause","pending panel requested resume instead of manual pause");
                pauseCommand=null;trayRun.PerformClick();Check(pauseCommand=="pause","pending tray requested resume instead of manual pause");panel.DispatchOverride=null;
                status.manuallyPaused=true;panel.Refresh();Check(!panel.E<Button>("StartButton").IsEnabled&&!trayRun.Enabled&&panel.E<TextBlock>("DetailMessage").Text.Contains("检查后也不会自动继续"),"pending manual pause allowed resume or hid intent");
                status.recovering=false;
                panel.ReadActivityInBackground=false;
                store.Log("started");store.Log("boost-confirmed",new {delta=100});store.Log("claim-confirmed",new {side="left"});panel.Render(Path.Combine(images,"paused.png"));
                Check(Tests.ActivitySummary(panel).Split('\n').Length==3,"activity history");
                foreach(var overwritten in new[]{false,true}) {
                    store.Log("boost-recovered",new {delta=100,after=new Snapshot {boostOverwritten=overwritten}});panel.Refresh();
                    var line=Tests.ActivitySummary(panel).Split('\n').First();
                    Check(line.Contains(overwritten?"本次补数被旧上报覆盖":"已补充 100 次"),"legacy boost activity hidden or misclassified");
                }
                status.chestTimes.error="timeout";panel.Refresh();Check(panel.E<TextBlock>("LeftTime").Text=="等待同步"&&panel.E<Border>("LeftFill").Width==0,"failed API displayed live time");
                status.chestTimes.error=null;status.chestTimes.updatedAt=RuntimeStore.Now-100000;panel.Refresh();Check(panel.E<TextBlock>("LeftTime").Text=="等待同步","expired time");
                status.running=false;guard.Dispose();panel.Render(Path.Combine(images,"disconnected.png"));Check(panel.E<TextBlock>("LeftTime").Text=="未连接","disconnected view");
                status.fault="桌宠主窗口尚未就绪";panel.Refresh();Check(panel.E<TextBlock>("DetailMessage").Text.StartsWith(status.fault)&&panel.E<StackPanel>("PendingGuidance").Visibility==Visibility.Visible&&panel.E<TextBlock>("PendingInstruction").Text.Contains("请在桌宠中核对结果"),"stopped failure or confirmation guidance hidden");status.fault=null;
                panel.SetPath(@"C:\Long installation path\Long installation path\Long installation path\WuwaTappo.exe");panel.Render(Path.Combine(images,"minimum.png"),820,660);
                var surface=panel.E<Border>("RootSurface");var start=panel.E<Button>("StartButton").TranslatePoint(new Point(),surface);
                Check(start.X+panel.E<Button>("StartButton").ActualWidth<796&&panel.Window.FindName("PauseButton")==null&&panel.Window.FindName("StopButton")==null,"single run control missing or overflowing");
                var target=panel.E<ComboBox>("ReserveTarget");var rate=panel.E<ComboBox>("ClickerRate");
                Check(target.IsEditable&&rate.IsEditable&&panel.Window.FindName("ModeSelector")==null,"unified inputs missing");
                target.Text="12,345";rate.Text="275";panel.SaveParameters();
                var preference=store.Read<Preference>("preferences.json");
                Check(preference.mode==Preference.UnifiedMode&&preference.reserveTarget==12345&&preference.clickerRate==275,"custom settings not saved");
                rate.Text="2001";panel.SaveParameters();
                Check(store.Read<Preference>("preferences.json").clickerRate==275&&rate.Text=="275","invalid rate replaced saved data");
                target.SelectedIndex=4;rate.SelectedIndex=2;
                Check(store.Read<Preference>("preferences.json").reserveTarget==50000&&store.Read<Preference>("preferences.json").clickerRate==1000,"preset selection not saved");
                using(var reopened=new Panel(store,true))
                    Check(reopened.E<ComboBox>("ReserveTarget").Text=="50,000"&&reopened.E<ComboBox>("ClickerRate").Text=="1,000","reopen lost parameters");
            }
            using(var panel=new Panel(Store())) {
                panel.InitializeTray();panel.ReadStatus=()=>new Status {running=true,pid=Process.GetCurrentProcess().Id};string dispatched=null;panel.DispatchOverride=action=>dispatched=action;
                ((System.Windows.Forms.ToolStripMenuItem)typeof(Panel).GetField("trayExit",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(panel)).PerformClick();
                Check(dispatched=="disconnect","tray exit requested pet closure");
            }
        }
        static void UpdatePanels() {
            var store=Store();using(var panel=new Panel(store,preview:true)) {
                var now=DateTimeOffset.UtcNow;var state=State();state.time=now.ToUnixTimeMilliseconds();state.available=1800;state.cumulative=12800;state.consumed=11000;
                state.left=state.time+240000;state.right=state.time+754000;
                panel.ReadClock=()=>now.ToUnixTimeMilliseconds();
                panel.ReadStatus=()=>new Status {running=true,pid=Process.GetCurrentProcess().Id,at=now.ToString("o"),mode="brute",state=state,claimsThisRun=2,
                    chestTimes=new ChestTimes {updatedAt=state.time,left=state.left,right=state.right}};
                panel.SetPath(@"C:\WuwaTappo\WuwaTappo.exe");
                store.Log("started");store.Log("claim-confirmed",new {side="right"});store.Log("boost-confirmed",new {delta=100});
                var previewActivities=File.ReadAllText(store.FilePath("events.jsonl"));
                var shortcut=panel.E<Button>("TitleSettingsButton");
                shortcut.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(panel.E<ListBoxItem>("GlobalSettingsNav").IsSelected&&shortcut.ToolTip==null&&shortcut.IsTabStop,
                    "title shortcut did not select the existing settings entry or has incorrect affordances");
                var versionLabel="v"+Updates.DisplayVersion;
                Check(panel.E<TextBlock>("VersionLabel").Text==versionLabel&&panel.E<Button>("UpdateButton").Content.ToString()=="检查更新","version and check action were not split");
                var resultLabel=panel.E<TextBlock>("UpdateCheckResult");
                Check(resultLabel.Visibility==Visibility.Collapsed,"update result was shown before a check");
                RenderAboutLinks(panel);
                panel.UpdateCheck=token=>Task.FromResult(new UpdateInfo {version="0.1.1",available=false});
                panel.CheckForUpdates().GetAwaiter().GetResult();
                Check(panel.E<Button>("UpdateButton").Content.ToString()=="检查更新","up-to-date UI lost the check action");
                Check(panel.E<TextBlock>("VersionLabel").Text==versionLabel,"up-to-date UI missing local version");
                Check(resultLabel.Visibility==Visibility.Visible&&resultLabel.Text=="已是最新","successful check did not show its result");
                Check(panel.E<Button>("UpdateButton").ToolTip==null,"normal update retains a tooltip");
                panel.UpdateCheck=token=>{throw new IOException("offline");};
                panel.CheckForUpdates().GetAwaiter().GetResult();
                Check(resultLabel.Text=="无法检查更新","failed check did not report its actual result");
                Check(panel.E<Button>("UpdateButton").Content.ToString()=="检查更新","failed refresh changed the check action");
                panel.UpdateCheck=token=>Task.FromResult(new UpdateInfo {version="0.1.17",available=true,url="https://github.com/kano0222/WuwaTappo-helper/releases/tag/v0.1.17"});
                panel.CheckForUpdates().GetAwaiter().GetResult();string opened=null;panel.OpenUpdatePage=url=>opened=url;
                Check(resultLabel.Text=="发现新版 v0.1.17","available release version was not shown");
                panel.Render(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"previews","update-available.png"),820,660);
                RenderUpdateState(panel,"update-available");
                var updateButton=panel.E<Button>("UpdateButton");var position=updateButton.TranslatePoint(new Point(),panel.E<Border>("RootSurface"));
                Check(updateButton.Content.ToString()=="下载新版"&&updateButton.ToolTip==null,"new release action or tooltip is incorrect");
                Check((string)updateButton.Tag=="update"&&((System.Windows.Media.SolidColorBrush)updateButton.Background).Color==System.Windows.Media.Color.FromRgb(246,232,210),"new update not highlighted");
                Check(position.X>=0&&position.X+updateButton.ActualWidth<=820&&position.Y+updateButton.ActualHeight<=660,"update button overflow");
                int downloads=0;panel.UpdateDownload=(info,progress,token)=>{downloads++;throw new IOException("offline");};
                panel.UpdateAction().GetAwaiter().GetResult();Check(downloads==1&&opened==null&&updateButton.Content.ToString()=="重试下载","download failure or browser fallback");
                RenderUpdateState(panel,"update-download-failed");
                panel.UpdateAction().GetAwaiter().GetResult();Check(downloads==2&&updateButton.IsEnabled,"download retry unavailable");
                var feedback=panel.E<Button>("FeedbackButton");
                ConsoleUiChecks.Feedback(panel,feedback,dialog=>{
                    ((Button)dialog.FindName("Report")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(opened!=null&&opened.StartsWith(Updates.IssuesUrl+"/new?template=bug.yml&environment="),"feedback form not opened");
                });
                panel.E<Button>("ProjectHomeButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(opened==Updates.ProjectUrl,"project home page not opened");
                panel.OpenUpdatePage=url=>{throw new InvalidOperationException("browser failed");};
                ConsoleUiChecks.Feedback(panel,feedback,dialog=>{
                    ((Button)dialog.FindName("Report")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    var link=(TextBox)dialog.FindName("LinkUrl");
                    var copy=(Button)dialog.FindName("CopyLink");
                    Check(feedback.ToolTip==null&&link.IsVisible&&link.IsReadOnly&&copy.IsVisible&&
                        link.Text.StartsWith(Updates.IssuesUrl+"/new?template=bug.yml&environment="),"feedback browser fallback missing");
                    panel.FeedbackClipboard.WriteLink=url=>{throw new IOException("clipboard busy");};
                    copy.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(link.SelectedText==link.Text&&((TextBlock)dialog.FindName("LinkHint")).Text.Contains("复制失败"),
                        "manual copy unavailable after clipboard failure");
                });
                foreach(var kind in new[]{"main-not-ready","incompatible","debug-unavailable"}) {
                    store.Log("read-query-retry",new {stage="query",connectionFailure=kind});panel.Refresh();
                    Check(Tests.ActivitySummary(panel).Split('\n')[0].Contains(Connection.RetryMessage("query",kind)),"connection activity misclassified");
                }
                var limitError=new GitHubRateLimitException(true,DateTimeOffset.UtcNow.AddMinutes(5));
                panel.UpdateCheck=token=>{throw limitError;};panel.CheckForUpdates().GetAwaiter().GetResult();
                Check(resultLabel.Text==limitError.Message&&resultLabel.Text.Contains("后重试"),"update rate limit did not show its retry time");
                panel.E<ComboBox>("LanguageSelect").SelectedIndex=1;
                Check(resultLabel.Text.StartsWith("GitHub quota exhausted.",StringComparison.Ordinal),"update rate limit was not localized");
                panel.E<ComboBox>("LanguageSelect").SelectedIndex=0;
                Check(panel.E<Button>("UpdateButton").IsEnabled&&panel.E<Button>("UpdateButton").Content.ToString()=="检查更新","update failure did not restore the check action");
                Check(panel.E<TextBlock>("VersionLabel").Text==versionLabel&&updateButton.ToolTip==null,"failed check hid version or retains a tooltip");
                panel.UpdateCheck=token=>{throw new System.Net.Http.HttpRequestException("offline");};panel.CheckForUpdates().GetAwaiter().GetResult();
                Check(panel.E<TextBlock>("VersionLabel").Text==versionLabel&&updateButton.ToolTip==null,"offline check hid local version or retains a tooltip");
                panel.Render(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"previews","update-failed.png"),820,660);
                int retries=0;panel.UpdateCheck=token=>{retries++;return Task.FromResult(new UpdateInfo {version="0.1.1"});};
                panel.UpdateAction().GetAwaiter().GetResult();Check(retries==1,"retry opened stale update page");
                Check(!store.Exists("control.json")&&panel.ReadStatus().running,"update check changed automation");
                var waiting=new TaskCompletionSource<UpdateInfo>();int calls=0;
                panel.UpdateCheck=token=>{calls++;return waiting.Task;};var first=panel.CheckForUpdates();
                Check(updateButton.Content.ToString()=="检查中…"&&panel.E<TextBlock>("VersionLabel").Text==versionLabel,"pending check hid local version");
                Check(updateButton.ToolTip==null,"checking update retains a tooltip");
                panel.CheckForUpdates().GetAwaiter().GetResult();Check(calls==1&&!panel.E<Button>("UpdateButton").IsEnabled,"overlapping update requests");
                waiting.SetResult(new UpdateInfo {version="0.1.1"});panel.Window.Dispatcher.Invoke(new Action(()=>{}),DispatcherPriority.ApplicationIdle);first.GetAwaiter().GetResult();
                Check(panel.E<Button>("UpdateButton").IsEnabled,"update button not restored");
                File.WriteAllText(store.FilePath("events.jsonl"),previewActivities);
                panel.UpdateCheck=token=>Task.FromResult(new UpdateInfo {version="0.1.17",available=true});panel.CheckForUpdates().GetAwaiter().GetResult();
                var download=new TaskCompletionSource<string>();downloads=0;
                panel.UpdateDownload=(info,progress,token)=>{downloads++;progress(50);return download.Task;};
                var downloading=panel.UpdateAction();panel.UpdateAction().GetAwaiter().GetResult();panel.CheckForUpdates().GetAwaiter().GetResult();
                Check(downloads==1&&!updateButton.IsEnabled,"overlapping download or check");
                panel.Window.Dispatcher.Invoke(new Action(()=>{}),DispatcherPriority.ApplicationIdle);
                RenderUpdateState(panel,"update-downloading");
                download.SetResult("isolated-stage");panel.Window.Dispatcher.Invoke(new Action(()=>{}),DispatcherPriority.ApplicationIdle);downloading.GetAwaiter().GetResult();
                Check(updateButton.Content.ToString()=="重启更新"&&updateButton.IsEnabled,"download did not enable restart");
                Check(updateButton.ToolTip.ToString().Contains("双服")&&updateButton.ToolTip.ToString().Contains("自动运行"),"ready update omits its impact on instances or the background");
                RenderUpdateState(panel,"update-ready");
                panel.CheckForUpdates().GetAwaiter().GetResult();Check(updateButton.Content.ToString()=="重启更新","automatic check discarded staged update");
                int installs=0;panel.InstallUpdate=stage=>{Check(stage=="isolated-stage","wrong update stage");installs++;throw new IOException("launch failed");};
                panel.UpdateAction().GetAwaiter().GetResult();Check(installs==1&&updateButton.IsEnabled&&panel.E<TextBlock>("PageNotice").Text.Contains("启动失败")&&updateButton.ToolTip.ToString().Contains("自动运行"),"installer launch failure lost retry or update impact");
                var releaseName="Local\\TappoUpdateTest-"+Guid.NewGuid().ToString("N");
                using(var release=new EventWaitHandle(false,EventResetMode.ManualReset,releaseName))
                using(var child=Process.Start(new ProcessStartInfo(typeof(Tests).Assembly.Location,"--update-retry-fixture "+releaseName) {UseShellExecute=false,CreateNoWindow=true})) {
                    try {
                        panel.InstallUpdate=stage=>{installs++;return child;};
                        panel.UpdateAction().GetAwaiter().GetResult();
                        panel.UpdateAction().GetAwaiter().GetResult();
                        Check(installs==2&&downloads==1&&!updateButton.IsEnabled,"restart allowed a second updater while the first was active");
                        release.Set();
                        Check(child.WaitForExit(5000)&&child.ExitCode==1,"retry fixture did not finish with a failure");
                        panel.InstallUpdate=stage=>{installs++;return null;};
                        panel.UpdateAction().GetAwaiter().GetResult();
                        Check(installs==3&&downloads==1&&updateButton.IsEnabled,"restart did not reuse the download after the updater exited");
                        Check(UpdateEvidence.Read(store.BaseRoot).Any(e=>e.phase=="updater-exit"&&e.exitCode==1),"failed updater exit was not recorded");
                    } finally {release.Set();}
                }
                panel.InstallUpdate=UpdateInstaller.Launch;
                panel.UpdateAction().GetAwaiter().GetResult();
                Check(updateButton.IsEnabled&&updateButton.Content.ToString()=="重新下载"&&updateButton.ToolTip==null,"missing update did not restore download or clear impact hint");
                Check(!panel.AllowExit&&!store.Exists("control.json")&&panel.ReadStatus().running,"invalid update stopped automation or closed panel");
                RenderUpdateState(panel,"update-invalid");
                panel.UpdateDownload=(info,progress,token)=>{downloads++;return Task.FromResult("replacement-stage");};
                panel.UpdateAction().GetAwaiter().GetResult();
                Check(downloads==2&&updateButton.Content.ToString()=="重启更新","invalid update could not be downloaded again");
                panel.InstallUpdate=stage=>{Check(stage=="replacement-stage","invalid stage reused after download");installs++;return null;};
                panel.UpdateAction().GetAwaiter().GetResult();Check(installs==4,"replacement update did not reach installer");
                Check(!store.Exists("control.json"),"download or launch directly mutated automation");
            }
        }
        static void RenderAboutLinks(Panel panel) {
            var themes=panel.E<ComboBox>("ThemeSelect");var languages=panel.E<ComboBox>("LanguageSelect");
            var shortcut=panel.E<Button>("TitleSettingsButton");
            var links=panel.E<StackPanel>("AboutLinks");
            foreach(var theme in themes.Items.Cast<ComboBoxItem>()) {
                themes.SelectedItem=theme;
                foreach(var language in languages.Items.Cast<ComboBoxItem>()) {
                    languages.SelectedItem=language;
                    var suffix=theme.Tag+"-"+language.Tag;
                    panel.Render(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"previews","about-links-"+suffix+".png"),760,724);
                    Check(System.Windows.Automation.AutomationProperties.GetName(shortcut)==((string)language.Tag=="en"?"Settings":"全局设置"),
                        "title shortcut name did not follow language: "+suffix);
                    var cardContent=(FrameworkElement)links.Parent;
                    Check(Math.Abs(links.TranslatePoint(new Point(links.ActualWidth/2,0),cardContent).X-cardContent.ActualWidth/2)<=1,
                        "about links are not centered within the card: "+suffix);
                    double? previousEnd=null;
                    foreach(Button link in links.Children) {
                        var content=(StackPanel)link.Content;
                        var icon=(System.Windows.Shapes.Path)content.Children[0];
                        var x=content.TranslatePoint(new Point(),links).X;
                        Check(link.ToolTip==null&&(!previousEnd.HasValue||Math.Abs(x-previousEnd.Value-26)<=1),
                            "about links have incorrect spacing or tooltip: "+suffix);
                        previousEnd=x+content.ActualWidth;
                        Check(content.Children.Count==2&&content.Children[1] is TextBlock&&icon.Data!=null&&
                            icon.Width==16&&icon.Height==16&&icon.StrokeThickness==1.5&&
                            Equals(icon.Stroke,panel.Window.FindResource("Ink")),"about link icon or label changed: "+link.Name+" "+suffix);
                        if(link.Name=="FeedbackButton")
                            Check(icon.Data==((System.Windows.Shapes.Path)panel.E<Button>("QuickFeedbackButton").Content).Data,
                                "feedback icons differ: "+suffix);
                    }
                }
            }
            languages.SelectedIndex=0;themes.SelectedIndex=0;
        }
        static void RenderUpdateState(Panel panel,string name) {
            foreach(var size in new[]{new Size(960,900),new Size(820,660)}) {
                var suffix=size.Width==960?"-full":"-minimum";
                panel.Render(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"previews",name+suffix+".png"),(int)size.Width,(int)size.Height);
                var button=panel.E<Button>("UpdateButton");var links=panel.E<StackPanel>("AboutLinks");var surface=panel.E<Border>("RootSurface");
                var position=button.TranslatePoint(new Point(),surface);var other=links.TranslatePoint(new Point(),surface);
                var column=panel.E<StackPanel>("GlobalSettingsColumn");
                var versionLabel=panel.E<TextBlock>("VersionLabel");
                var versionLink=panel.E<Button>("ReleaseNotesButton");
                bool hasVersionLink=versionLink.Visibility==Visibility.Visible;
                FrameworkElement version=hasVersionLink?(FrameworkElement)versionLink:versionLabel;
                var versionText=hasVersionLink?(TextBlock)((StackPanel)versionLink.Content).Children[0]:versionLabel;
                var versionPosition=version.TranslatePoint(new Point(version.ActualWidth,version.ActualHeight/2),surface);
                Check(column.ActualWidth>=424&&column.ActualWidth<=720&&button.ActualWidth>=90&&button.ActualHeight>=28&&links.Children.Count==3&&
                    other.Y>=position.Y+button.ActualHeight,"settings card or action rows lost their layout: "+name);
                Check(Math.Abs(versionPosition.X-(position.X+button.ActualWidth))<=1&&versionPosition.Y<position.Y&&
                    versionText.Text=="v"+Updates.DisplayVersion&&
                    (button.Content.ToString()=="重启更新"?button.ToolTip!=null:button.ToolTip==null),"version alignment or update tooltip changed");
                Check(position.X>=0&&position.X+button.ActualWidth<=size.Width-20&&other.X>=0&&
                    other.X+links.ActualWidth<=size.Width-20&&other.Y+links.ActualHeight<=size.Height,"update or link controls overflow: "+name);
                var text=new TextBlock {Text=button.Content.ToString(),FontFamily=button.FontFamily,FontSize=button.FontSize,FontWeight=button.FontWeight};text.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
                Check(text.DesiredSize.Width<=button.ActualWidth-button.Padding.Left-button.Padding.Right-button.BorderThickness.Left-button.BorderThickness.Right+0.01,"update label clipped: "+name);
                Check(button.Opacity==1,"update progress text faded: "+name);
            }
        }
        static void CloseBehavior() {
            foreach(bool mini in new[]{false,true}) {
                var store=Store();
                if(mini)store.Write("panel-mini.json",true);
                using(var panel=new Panel(store,preview:true)) {
                    panel.InitializeTray();panel.Window.Show();
                    int commands=0;
                    panel.DispatchOverride=action=>commands++;
                    var choice=panel.E<ComboBox>("CloseBehavior");
                    Check(choice.Items.Count==2&&choice.SelectedIndex==0&&panel.TrayExitEnabled&&
                        panel.Window.FindName("TrayButton")==null&&panel.Window.FindName("MiniTrayButton")==null,
                        "default close action or tray exit is incorrect");
                    panel.E<Button>(mini?"MiniCloseButton":"CloseButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(!panel.Window.IsVisible&&!panel.Window.ShowInTaskbar&&!panel.AllowExit&&commands==0,"default close changed the worker or failed to hide");
                    panel.Show();
                    Check(panel.Window.IsVisible&&panel.Window.ShowInTaskbar,"default close lost the window on restore");
                    choice.SelectedIndex=1;
                    Check(store.Read<bool>("exit-on-close.json"),"close action was not saved");
                }
                using(var panel=new Panel(store,preview:true)) {
                    panel.InitializeTray();panel.ReadStatus=()=>new Status {running=true,pid=Process.GetCurrentProcess().Id};
                    store.Write("pending.json",new Journal {id="close-pending"});
                    string dispatched=null;panel.DispatchOverride=action=>dispatched=action;
                    panel.Window.Show();
                    Check(panel.E<ComboBox>("CloseBehavior").SelectedIndex==1,"saved exit action was not restored");
                    panel.E<Button>(mini?"MiniCloseButton":"CloseButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(panel.AllowExit&&!panel.Window.IsVisible&&dispatched=="disconnect"&&
                        store.Read<Journal>("pending.json").id=="close-pending","exit bypassed worker shutdown or pending history");
                }
            }
            foreach(var action in new[]{"primary","secondary","escape","close-button"}) {
                var dialog=ConfirmationDialog.ForRemoval(null,"桌宠 2");
                dialog.Window.ContentRendered+=(s,e)=>dialog.Window.Dispatcher.BeginInvoke(new Action(()=> {
                    if(action=="escape") {
                        var content=(FrameworkElement)dialog.Window.Content;content.UpdateLayout();
                        Check(content.ActualWidth>=360&&content.ActualWidth<=420&&
                            dialog.PrimaryButton.ActualWidth>=76&&dialog.PrimaryButton.ActualWidth<content.ActualWidth/3&&
                            dialog.PrimaryButton.RenderSize==dialog.SecondaryButton.RenderSize&&
                            (string)dialog.PrimaryButton.Content=="删除"&&(string)dialog.SecondaryButton.Content=="取消",
                            "removal confirmation lost its compact layout");
                        RenderConfirmation(dialog.Window,"remove-instance-dialog.png");
                    }
                    if(action=="primary")dialog.PrimaryButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    else if(action=="secondary")dialog.SecondaryButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    else if(action=="close-button")((Button)dialog.Window.FindName("CancelButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    else dialog.Window.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,
                        PresentationSource.FromVisual(dialog.Window),0,Key.Escape){RoutedEvent=Keyboard.PreviewKeyDownEvent});
                }));
                Check(dialog.Show()==(action=="primary"?ConfirmationChoice.Primary:ConfirmationChoice.Cancel),action+" removal dialog result");
            }
            using(var panel=new Panel(Store())) {
                panel.Window.Show();
                panel.Window.Close();panel.Window.Dispatcher.Invoke(new Action(()=>{}),DispatcherPriority.ApplicationIdle);
                Check(!panel.AllowExit&&!panel.Window.IsVisible,"native close bypassed the tray preference");
            }
        }
        internal static void RenderConfirmation(Window dialog,string file,Window owner=null) {
            var content=(FrameworkElement)dialog.Content;
            content.UpdateLayout();
            var backdrop=owner==null?content:(FrameworkElement)owner.Content;
            backdrop.UpdateLayout();
            var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(backdrop.ActualWidth),
                (int)Math.Ceiling(backdrop.ActualHeight),96,96,System.Windows.Media.PixelFormats.Pbgra32);
            if(owner==null)bitmap.Render(content);
            else {
                var drawing=new System.Windows.Media.DrawingVisual();
                using(var context=drawing.RenderOpen()) {
                    context.DrawRectangle(new System.Windows.Media.VisualBrush(backdrop),null,new Rect(0,0,backdrop.ActualWidth,backdrop.ActualHeight));
                    context.DrawRectangle(new System.Windows.Media.VisualBrush(content),null,new Rect(
                        (backdrop.ActualWidth-content.ActualWidth)/2,(backdrop.ActualHeight-content.ActualHeight)/2,content.ActualWidth,content.ActualHeight));
                }
                bitmap.Render(drawing);
            }
            var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
            var directory=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"previews");
            Directory.CreateDirectory(directory);
            using(var output=File.Create(Path.Combine(directory,file)))encoder.Save(output);
        }
        static int PanelChild(string directory) {
            try {
                var app=new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};var store=new RuntimeStore(directory);
                using(WorkerOwnership.Acquire(store))
                using(var panel=new Panel(store)) {
                    if(!panel.ClaimInstance()) return 2;
                    var owner=RuntimeIdentity.Create(store,"worker");
                    panel.ReadStatus=()=>new Status {running=true,identity=owner,pid=owner.pid,at=DateTimeOffset.UtcNow.ToString("o"),
                        connected=false,connectionFailure="incompatible"};
                    panel.DispatchOverride=action=>Check(action=="disconnect","unexpected lifecycle command");
                    panel.ForegroundOverride=()=>false;
                    panel.BalloonSink=(title,body)=>File.AppendAllText(store.FilePath("alert-count.txt"),"1");
                    panel.InitializeTray();panel.RefreshWithAlerts();panel.FinishBalloon(false);panel.StartTimer();
                    Action checkRestored=()=>{
                        panel.RefreshWithAlerts();panel.FinishBalloon(false);
                        panel.RequestClose().GetAwaiter().GetResult();
                        panel.RefreshWithAlerts();panel.Show();panel.RefreshWithAlerts();
                    };
                    EventHandler rendered=null;
                    rendered=async(s,e)=>{
                        panel.Window.ContentRendered-=rendered;
                        try {
                            if(panel.SilentStartup) {
                                Check(panel.Window.IsVisible&&panel.Window.ShowInTaskbar,"silent startup did not restore");
                                checkRestored();
                                await panel.Exit();
                                return;
                            }
                            // Closing queues the hide. Resume after Show returns, outside the visibility callback.
                            var restored=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                            bool hidden=false;
                            panel.Window.IsVisibleChanged+=(sender,change)=>{
                                if(!panel.Window.IsVisible)hidden=true;
                                else if(hidden)restored.TrySetResult(true);
                            };
                            panel.Window.Close();
                            await Task.WhenAny(restored.Task,Task.Delay(8000));
                            Check(hidden,"close did not hide the panel");
                            Check(restored.Task.IsCompleted&&panel.Window.IsVisible,"duplicate did not restore");
                            checkRestored();
                            await panel.Exit();
                        } catch(Exception error) {
                            File.WriteAllText(store.FilePath("test-error.txt"),error.ToString());Environment.Exit(1);
                        }
                    };
                    panel.Window.ContentRendered+=rendered;
                    panel.Run(app,afterUpdate:false);
                }
                return 0;
            }catch(Exception error){Console.Error.WriteLine(error);return 1;}
        }
        static void Lifecycle() {
            var store=new RuntimeStore(Path.Combine(Path.GetTempPath(),"tappo-panel-lifecycle-"+Guid.NewGuid().ToString("N")));
            var children=new FixtureProcesses(store.Root);
            bool passed=false;
            try {
                var executable=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"WuwaTappoHelper.exe");
                var copy=Path.Combine(store.Root,"WuwaTappoHelper.exe");
                File.Copy(executable,copy);
                for(int round=0;round<3;round++) {
                    var silent=round==2;
                    if(silent)store.Write("silent-startup.json",true);
                    var first=children.Start(new ProcessStartInfo(typeof(Tests).Assembly.Location,"--panel-child \""+store.Root+"\"")
                        {UseShellExecute=false,CreateNoWindow=true});
                    var wait=Stopwatch.StartNew();var log=store.FilePath("panel-lifecycle.log");
                    var hidden=" pid="+first.Id+(silent?" started-in-tray":" hidden-to-tray");
                    while(!File.Exists(log)||!RuntimeStore.ReadText(log).Contains(hidden)) {
                        if(first.HasExited||wait.ElapsedMilliseconds>=12000)throw new Exception("panel did not hide to tray: PID "+first.Id);
                        Thread.Sleep(50);
                    }
                    if(silent)Check(!RuntimeStore.ReadText(log).Contains(" pid="+first.Id+" visible"),"silent startup showed the window");
                    var duplicateInfo=new ProcessStartInfo(copy) {UseShellExecute=false,CreateNoWindow=true};
                    duplicateInfo.EnvironmentVariables["PATH"]=Environment.GetFolderPath(Environment.SpecialFolder.System);
                    var duplicate=children.Start(duplicateInfo);
                    Check(duplicate.WaitForExit(8000)&&duplicate.ExitCode==0,"duplicate launch without runtimes failed");
                    Check(first.WaitForExit(12000)&&first.ExitCode==0,"test panel lifecycle failed");
                    Check(RuntimeStore.ReadText(store.FilePath("alert-count.txt"))=="1","unchanged issue notified again on reopen, round "+round);
                }
                Check(!RuntimeStore.Alive(999999),"nonexistent process alive");
                passed=true;
            } finally {children.Finish(passed);}
        }
    }
}
