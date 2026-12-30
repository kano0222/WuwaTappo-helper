using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;

namespace Tappo {
    internal static class Program {
        [STAThread] public static int Main(string[] args) {
            var restart=UpdateInstaller.TakeRestartTicket();
            if(args.Length==2&&args[0]=="--apply-update")return UpdateInstaller.Apply(args[1]);
            // Branch before constructing the real runtime store, including on preview errors.
            if(args.Length>0&&args[0]=="--render-preview") {
                try {
                    if(args.Length!=2) throw new ArgumentException("用法：--render-preview 帧输出目录");
                    ReadmePreview.Render(Path.GetFullPath(args[1]));return 0;
                } catch(Exception error) {Console.Error.WriteLine(error.Message);return 1;}
            }
            if(args.Length==1&&args[0]=="--check") {
                try {
                    Resources.Text("Panel.xaml");Resources.Text("English.tsv");Resources.Text("bridge.discover.js");Resources.Text("bridge.state.js");Resources.Text("bridge.boost.js");Resources.Text("bridge.claim.js");
                    Resources.Text("bridge.pair.js");Resources.Text("bridge.claim-transport.js");Resources.Text("bridge.claim-evidence.js");Resources.Text("bridge.cooldown.js");
                    Resources.Text("bridge.cooldown-scope-105.js");Resources.Text("bridge.cooldown-scope-106.js");Resources.Text("bridge.cooldown-scope-107.js");
                    Resources.Text("bridge.synthesis-probe.js");
                    Resources.Text("bridge.synthesis-session.js");Resources.Text("bridge.synthesis-send.js");
                    if(ReleaseNotesFeed.Embedded.Length==0)return 1;
                    using(var icon=System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("helper.ico")) if(icon==null) return 1;
                    return 0;
                } catch {return 1;}
            }
            var baseRoot=AppDomain.CurrentDomain.BaseDirectory;
            if(args.Length==0||args[0]=="--render"||args[0]=="--instance")
                UiText.Language=AppearanceSettings.ReadInstalled(baseRoot).language;
            if(UpdateInstaller.Installing(baseRoot)) {if(restart==null)MessageBox.Show(UiText.Get("助手正在更新，请稍后重新打开。"));return 1;}
            var lockedStage=UpdateInstaller.Cleanup(baseRoot);
            string instance=null;
            if(args.Length>=2&&args[args.Length-2]=="--instance") {instance=args[args.Length-1];args=args.Take(args.Length-2).ToArray();}
            RuntimeStore store;
            try {
                store=Instances.Open(baseRoot,instance);
            }
            catch(Exception error) {if(restart==null)MessageBox.Show(UiText.Display(error.Message));return 1;}
            bool headless=args.Length>0;
            try {
                if(args.Length==1&&args[0]=="--worker") {
                    var appPath=Platform.LoadPath(store);
                    var worker=new Worker(store,async()=>{await Platform.EnsureDebugSession(store,appPath,allowRestart:true).ConfigureAwait(false);return await ConnectInstance(store,appPath,25000).ConfigureAwait(false);},
                        client=>Platform.ClosePet(client,appPath),Task.Delay,()=>RuntimeStore.Now,async()=>await ConnectInstance(store,appPath,5000).ConfigureAwait(false),()=>Platform.EnsureDebugSession(store,appPath));
                    using(Instances.Acquire(appPath)) return worker.Run().GetAwaiter().GetResult();
                }
                if(args.Length==2&&args[0]=="--probe") {Probe(args[1],store).GetAwaiter().GetResult();return 0;}
                if(args.Length==2&&args[0]=="--probe-synthesis") {ProbeSynthesis(args[1],store).GetAwaiter().GetResult();return 0;}
                if(args.Length==2&&args[0]=="--describe-synthesis") {ProbeSynthesis(args[1],store,describeMaterials:true).GetAwaiter().GetResult();return 0;}
                if(args.Length==2&&args[0]=="--control") {
                    if(Array.IndexOf(new[]{"pause","resume","stop","disconnect"},args[1])<0) throw new InvalidOperationException("未知控制操作。");
                    var command=new Command {id=Guid.NewGuid().ToString(),action=args[1]};
                    WorkerOwnership.BindControl(store,store.ReadWorkerStatus("status.json"),command);
                    if(args[1]=="resume"&&store.Exists("pending.json")) throw new InvalidOperationException("存在未确认记录，禁止恢复。");
                    using(var diagnostics=new DiagnosticSession(store,"control")) {
                        diagnostics.Command("command-requested",command);store.Write("control.json",command);diagnostics.Command("command-sent",command);
                    }
                    return 0;
                }
                var render=args.Length==2&&args[0]=="--render";
                if(args.Length>0&&!render) throw new InvalidOperationException("不支持的启动参数。");
                using(var panel=new Panel(store,managed:!render)) {
                    if(render) {panel.Render(Path.GetFullPath(args[1]));return 0;}
                    if(!panel.ClaimInstance()) {UpdateInstaller.ConfirmRestart(restart,true);return 0;}
                    panel.MigrateStartup();
                    panel.AnnouncementCheck=Announcements.Check;
                    panel.AutoShowReleaseNotes=true;
                    var app=new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
                    app.DispatcherUnhandledException+=(s,e)=>{RuntimeStore.Append(store.FilePath("panel-launcher-error.log"),e.Exception.Message+"\n");e.Handled=true;};
                    panel.FitToWorkArea(SystemParameters.WorkArea.Height);
                    panel.InitializeTray();panel.StartTimer();panel.Refresh();
                    if(restart!=null)panel.Window.Loaded+=async(s,e)=>{
                        if(restart==null)return;
                        UpdateInstaller.ConfirmRestart(restart);
                        restart=null;
                        if(lockedStage!=null)await UpdateInstaller.CleanupWhenReleased(lockedStage);
                    };
                    panel.Run(app,afterUpdate:restart!=null);
                }
                return 0;
            } catch(Exception error) {
                try {using(var diagnostics=new DiagnosticSession(store,"launcher")) {
                    diagnostics.Record("launcher-failed",stage:headless?"background-launch":"panel-launch",errorType:error.GetType().Name,result:Connection.Classify(error));
                    diagnostics.Capture("launcher-failed");
                }}catch { }
                store.Write("launcher-status.json",new LauncherStatus {failedAt=DateTimeOffset.UtcNow.ToString("o"),error=error.Message});
                RuntimeStore.Append(store.FilePath("panel-launcher-error.log"),DateTimeOffset.Now.ToString("o")+" "+error+"\n");
                if(!headless&&restart==null) MessageBox.Show(UiText.Display(error.Message),UiText.Get("Wuwa Tappo · 后台助手"),MessageBoxButton.OK,MessageBoxImage.Error);
                return 1;
            }
        }
        static async Task<AppClient> ConnectInstance(RuntimeStore store,string path,int waitMs) {
            var client=await AppClient.Connect(waitMs,path).ConfigureAwait(false);
            try {
                Instances.VerifyConnectionPath(store,path);
                return client;
            } catch {client.Dispose();throw;}
        }
        static async Task Probe(string output,RuntimeStore store) {
            using(var client=await AppClient.Connect(appPath:Platform.LoadPath(store)).ConfigureAwait(false)) {
                var state=await client.Snapshot().ConfigureAwait(false);
                Policy.Choose(state,"brute",true,()=>0.5); // Validate local state without executing the returned plan.
                var server=await client.Server().ConfigureAwait(false);server.Validate();
                RuntimeStore.AtomicWrite(Path.GetFullPath(output),new {version=client.Profile.version,environment=client.Profile.environment,capabilitiesValidated=true,localStateValidated=true,serverChestTimesValid=server.left.HasValue&&server.right.HasValue,mutationsExecuted=false});
            }
        }
        static async Task ProbeSynthesis(string output,RuntimeStore store,bool describeMaterials=false) {
            using(var client=await ConnectInstance(store,Platform.LoadPath(store),5000).ConfigureAwait(false)) {
                var planning=await client.ProbeSynthesis(describeMaterials).ConfigureAwait(false);
                RuntimeStore.AtomicWrite(Path.GetFullPath(output),new {version=client.Profile.version,environment=client.Profile.environment,planning,mutationsExecuted=false});
            }
        }
    }
}
