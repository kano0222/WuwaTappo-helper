using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Tappo {
    internal static class AutoRunChecks {
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool DrawIconEx(IntPtr dc,int x,int y,IntPtr icon,int width,int height,uint step,IntPtr brush,uint flags);

        static int checks;
        static void Check(bool pass,string message) {checks++;if(!pass)throw new Exception(message);}
        public static int Run() {
            checks=0;
            var root=Path.Combine(Path.GetTempPath(),"tappo-auto-run-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try {
                // A tiny executable with the expected metadata; never run it or start a real worker.
                var source=Path.Combine(root,"pet.cs");var pet=Path.Combine(root,"WuwaTappo.exe");
                File.WriteAllText(source,"[assembly:System.Reflection.AssemblyProduct(\"Wuwa Tappo\")][assembly:System.Reflection.AssemblyTitle(\"Wuwa Tappo\")]class Pet {static void Main(){}}");
                var compiler=Path.Combine(System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory(),"csc.exe");
                using(var process=Process.Start(new ProcessStartInfo(compiler,"/nologo /target:winexe /out:\""+pet+"\" \""+source+"\"") {UseShellExecute=false,CreateNoWindow=true})) {
                    if(!process.WaitForExit(10000)||process.ExitCode!=0)throw new Exception("auto-run pet metadata fixture did not compile");
                }
                Check(Platform.ValidPath(pet),"fixture path is invalid");
                RegionPathReplacement(root,pet);
                InstanceAdditionForm(root,pet);
                InstanceRemoval(root,pet);
                ManagedTray(root,pet);
                FreshManagedDiscovery(root,pet);
                SilentStartup(root,pet);
                LauncherConflict(root,pet);
                ControlSession(root);
                var freshRoot=Path.Combine(root,"first-open");Directory.CreateDirectory(freshRoot);
                File.Copy(pet,Path.Combine(freshRoot,"WuwaTappo.exe"));
                var fresh=new RuntimeStore(freshRoot);fresh.Write("preferences.json",new Preference {mode="clicker",autoRun=true});
                using(var panel=new Panel(fresh,true)) {
                    panel.InitializeTray();panel.Window.Show();
                    int calls=0;string command=null;panel.DispatchOverride=action=>{calls++;command=action;panel.ReadStatus=()=>new Status {running=true,pid=Process.GetCurrentProcess().Id,connected=true,at=DateTimeOffset.UtcNow.ToString("o")};};
                    Check(Instances.SavedPath(fresh.Root)==null&&!fresh.Exists("status.json"),"first-open fixture already has a saved path or run history");
                    panel.AutoRunOnOpen().GetAwaiter().GetResult();panel.AutoRunOnOpen().GetAwaiter().GetResult();
                    Check(calls==1&&command=="start","first automatic run requires a previous manual run despite discovering the pet");
                    Check(panel.Window.IsVisible&&panel.Window.ShowInTaskbar,"successful first automatic start hid the panel");
                }
                var store=new RuntimeStore(root);Platform.SavePath(store,pet);
                GuardedAutoRun(root,pet);
                StartupKeepsSelection(root,pet);
                using(var panel=new Panel(store,true)) {
                    int calls=0;panel.DispatchOverride=action=>calls++;
                    panel.InitializeTray();
                    Check(!panel.TrayAutoRun.Checked&&panel.TrayAutoRun.Text=="自动运行","tray auto-run defaults on or has wrong text");
                    Check(panel.E<CheckBox>("AutoRunCheckBox").IsChecked==false,"auto-run defaults on");
                    panel.AutoRunOnOpen().GetAwaiter().GetResult();Check(calls==0,"disabled setting ran a worker");
                    panel.E<CheckBox>("AutoRunCheckBox").IsChecked=true;
                    panel.E<CheckBox>("AutoRunCheckBox").RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
                    Check(calls==0&&store.Read<Preference>("preferences.json").autoRun,"switch did not save or started immediately");
                    Check(panel.TrayAutoRun.Checked,"panel toggle did not update tray");
                    panel.TrayAutoRun.PerformClick();
                    Check(panel.E<CheckBox>("AutoRunCheckBox").IsChecked==false&&!store.Read<Preference>("preferences.json").autoRun&&calls==0,"tray toggle did not save, update panel or started immediately");
                    panel.TrayAutoRun.PerformClick();
                    Check(panel.E<CheckBox>("AutoRunCheckBox").IsChecked==true&&panel.TrayAutoRun.Checked&&calls==0,"tray toggle did not enable panel without running");
                    panel.E<ComboBox>("ReserveTarget").SelectedIndex=1;
                    Check(store.Read<Preference>("preferences.json").autoRun&&store.Read<Preference>("preferences.json").mode==Preference.UnifiedMode,"changing the reserve target lost auto-run");
                    Check(!store.Exists("control.json"),"saving settings wrote a worker command");
                }
                using(var panel=new Panel(store,true)) {
                    int calls=0;string command=null;panel.DispatchOverride=action=>{calls++;command=action;};
                    panel.InitializeTray();Check(panel.TrayAutoRun.Checked,"reopened tray lost saved setting");
                    Check(panel.E<CheckBox>("AutoRunCheckBox").IsChecked==true,"setting not restored");
                    panel.AutoRunOnOpen().GetAwaiter().GetResult();panel.AutoRunOnOpen().GetAwaiter().GetResult();
                    Check(calls==1&&command=="start","opening did not start once or reopening from tray ran again");
                    panel.SetAutoRun(false);var settings=store.Read<Preference>("preferences.json");
                    Check(!settings.autoRun&&settings.mode==Preference.UnifiedMode&&settings.reserveTarget==5000&&settings.clickerRate==100,
                        "auto-run overwrote the replenishment parameters");
                }
                foreach(var scenario in new[]{"running","paused","pending","stale","failure","disconnected","fault","retry"}) {
                    store.Write("preferences.json",new Preference {mode="clicker",autoRun=true});
                    using(var panel=new Panel(store,true)) {
                        var now=RuntimeStore.Now;
                        var status=new Status {running=true,pid=Process.GetCurrentProcess().Id,at=DateTimeOffset.FromUnixTimeMilliseconds(now).ToString("o"),connected=true};
                        if(new[]{"paused","pending","stale","failure"}.Contains(scenario)) {status.paused=true;status.manuallyPaused=true;}
                        if(scenario=="disconnected")status.connected=false;
                        if(scenario=="fault")status.fault="需要处理";
                        if(scenario=="retry")status.readRetryAt=now+10000;
                        if(scenario=="stale")status.at=DateTimeOffset.FromUnixTimeMilliseconds(now-60000).ToString("o");
                        if(scenario=="pending")store.Write("pending.json",new {historical=true});
                        panel.ReadClock=()=>now;panel.ReadStatus=()=>status;
                        int calls=0;string command=null;
                        panel.InitializeTray();panel.Window.Show();
                        panel.DispatchOverride=action=>{calls++;command=action;if(scenario=="failure")throw new InvalidOperationException("启动未获允许");status.paused=false;status.manuallyPaused=false;};
                        panel.AutoRunOnOpen().GetAwaiter().GetResult();panel.AutoRunOnOpen().GetAwaiter().GetResult();
                        var shouldRun=scenario=="paused"||scenario=="failure";
                        Check(calls==(shouldRun?1:0)&&(!shouldRun||command=="resume"),"auto-run bypassed existing state: "+scenario);
                        Check(panel.Window.IsVisible&&panel.Window.ShowInTaskbar,"auto-run hid the panel: "+scenario);
                        if(scenario=="pending")Check(store.Exists("pending.json"),"auto-run cleared pending confirmation");
                        if(scenario=="failure")Check(panel.E<TextBlock>("DetailMessage").Text=="启动未获允许","auto-run failure hidden or retried");
                    }
                    store.ClearPending();
                }
                StartupAnnouncements(root);
                ReleaseHints(root);
                PackageUpdates(root);
                RejectedReleaseHint(root);
                checks+=NotificationChecks.Run(root,pet);
                var missing=new RuntimeStore(Path.Combine(root,"missing"),"missing-pet");missing.Write("preferences.json",new Preference {mode="clicker",autoRun=true});
                using(var panel=new Panel(missing,true)) {
                    int calls=0;panel.DispatchOverride=action=>calls++;panel.AutoRunOnOpen().GetAwaiter().GetResult();
                    panel.InitializeTray();
                    Check(calls==0&&panel.E<TextBlock>("PageNotice").Text.Contains("请先选择桌宠程序"),"missing path opened selection or started a worker");
                    File.Delete(missing.FilePath("preferences.json"));Directory.CreateDirectory(missing.FilePath("preferences.json"));
                    panel.TrayAutoRun.PerformClick();
                    Check(panel.E<CheckBox>("AutoRunCheckBox").IsChecked==true&&panel.TrayAutoRun.Checked&&panel.E<TextBlock>("PageNotice").Text.Contains("未能保存"),"failed settings write changed a switch");
                }
                return checks;
            } finally {Directory.Delete(root,true);}
        }
        static void SilentStartup(string root,string pet) {
            var install=new RuntimeStore(Path.Combine(root,"silent"));
            Platform.SavePath(install,pet);
            install.Write("preferences.json",new Preference {autoRun=true});
            using(var panel=new Panel(install,preview:true,managed:true)) {
                var toggle=panel.E<CheckBox>("SilentStartupCheckBox");
                Check(toggle.IsChecked==false&&!panel.SilentStartup,"silent startup should default off");
                toggle.IsChecked=true;
                toggle.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            }
            using(var panel=new Panel(install,managed:true)) {
                Check(panel.SilentStartup&&panel.E<CheckBox>("SilentStartupCheckBox").IsChecked==true,"silent startup not persisted");
                panel.UseRewardResources=false;
                int calls=0;
                panel.DispatchOverride=action=>{if(action=="start")calls++;};
                panel.StartBackgroundTasks().GetAwaiter().GetResult();
                Check(calls==1&&!panel.Window.IsVisible,"hidden panel skipped automatic run or showed itself");
                panel.Show();
                panel.StartBackgroundTasks().GetAwaiter().GetResult();
                Check(calls==1&&panel.Window.IsVisible,"restore repeated startup or failed to show");
            }
        }
        static void FreshManagedDiscovery(string root,string pet) {
            var install=new RuntimeStore(Path.Combine(root,"managed-first-open"));
            File.Copy(pet,Path.Combine(install.Root,"WuwaTappo.exe"));
            using(var panel=new Panel(install,preview:true,managed:true)) {
                var button=panel.E<Button>("StartButton");
                Check((string)button.Content=="选择程序"&&button.IsEnabled,"fresh managed overview has no direct picker");
                var discovery=panel.DiscoverManagedOnOpen();
                var frame=new DispatcherFrame();
                discovery.ContinueWith(_=>panel.Window.Dispatcher.BeginInvoke(new Action(()=>frame.Continue=false)));
                Dispatcher.PushFrame(frame);discovery.GetAwaiter().GetResult();
                Check(Platform.ValidPath(Instances.SavedPath(install.Root))&&(string)button.Content=="启动后台"&&button.IsEnabled&&
                    panel.E<StackPanel>("InstanceTabs").Visibility==Visibility.Visible&&panel.E<Button>("AddInstanceButton").Visibility==Visibility.Visible,
                    "first-open discovery did not activate the default profile and show its add entry");
                string action=null;panel.DispatchOverride=next=>action=next;
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(action=="start","first-open discovery did not reach the normal start action");
            }
        }
        static void EnglishDefaultInstance(string root,string pet) {
            var store=new RuntimeStore(Path.Combine(root,"english-instance"));
            var first=Path.Combine(store.Root,"WuwaTappo.exe");
            var second=Path.Combine(store.Root,"other","WuwaTappo.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(second));
            File.Copy(pet,first);File.Copy(pet,second);
            Platform.SavePath(store,first);
            store.Write(AppearanceSettings.FileName,new AppearanceSettings {language="en"});
            var previous=UiText.Language;
            try {
                using(var panel=new Panel(store,preview:true,managed:true)) {
                    panel.Window.ShowActivated=false;panel.Window.ShowInTaskbar=false;panel.Window.Opacity=0;panel.Window.Show();
                    RuntimeStore added=null;
                    var dialog=panel.MakeAdditionDialog(Instances.Managed(store)[0],second,result=>added=result);
                    Check(((TextBox)dialog.Window.FindName("NewInstanceName")).Text=="Pet 2","English default name is not localized");
                    dialog.Window.ContentRendered+=(s,e)=>dialog.Window.Dispatcher.BeginInvoke(new Action(()=>{
                        Tests.RenderConfirmation(dialog.Window,"add-instance-English.png");
                        dialog.PrimaryButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        if(dialog.Window.IsVisible)dialog.Window.Close();
                    }));
                    Check(dialog.Show()==ConfirmationChoice.Primary&&added!=null,"could not save the default name through the form");
                    var entry=Instances.Managed(store)[1];
                    Check(entry.name=="桌宠 2"&&entry.generatedName&&entry.DisplayName=="Pet 2","default name lost its stable identity");
                    panel.E<ComboBox>("LanguageSelect").SelectedIndex=0;
                    Check(entry.DisplayName=="桌宠 2","generated name did not follow language");
                    Instances.Rename(store,added,"桌宠 2");
                    panel.E<ComboBox>("LanguageSelect").SelectedIndex=1;
                    entry=Instances.Managed(store)[1];
                    Check(!entry.generatedName&&entry.DisplayName=="桌宠 2","custom name was translated");
                }
            } finally {UiText.Language=previous;}
        }
        static void InstanceAdditionForm(string root,string pet) {
            EnglishDefaultInstance(root,pet);
            var install=new RuntimeStore(Path.Combine(root,"instance-addition-form"));
            var first=Path.Combine(install.Root,"WuwaTappo.exe");
            var second=Path.Combine(install.Root,"other","WuwaTappo.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(second));
            File.Copy(pet,first);File.Copy(pet,second);
            Platform.SavePath(install,first);
            using(var panel=new Panel(install,preview:true,managed:true)) {
                panel.Window.ShowActivated=false;panel.Window.ShowInTaskbar=false;panel.Window.Opacity=0;
                panel.Window.Show();
                var shade=panel.E<Border>("ModalShade");
                foreach(bool add in new[]{false,true}) {
                    var dialog=ConfirmationDialog.ForAddition(panel.Window,Instances.NextName(Instances.Managed(install)[0].name),second,
                        _=>second,(name,path)=>Instances.Add(install,path,name));
                    bool stayedOpen=false,styled=false;
                    dialog.Window.ContentRendered+=(s,e)=>dialog.Window.Dispatcher.BeginInvoke(new Action(()=>{
                        var fieldStyle=panel.Window.FindResource("RoundedFieldFrame");
                        styled=shade.Visibility==Visibility.Visible&&
                            ((Border)dialog.Window.FindName("AdditionNameFrame")).Style==fieldStyle&&
                            ((Border)dialog.Window.FindName("AdditionPathFrame")).Style==fieldStyle;
                        if(!add) {dialog.SecondaryButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));return;}
                        var pathInput=(TextBox)dialog.Window.FindName("NewInstancePath");
                        pathInput.Text=@"C:\Games\WuwaTappo\WuwaTappo.exe";
                        Tests.RenderConfirmation(dialog.Window,"add-instance-dialog.png");
                        Tests.RenderConfirmation(dialog.Window,"add-instance-shaded.png",panel.Window);
                        pathInput.Text=first;
                        dialog.PrimaryButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        stayedOpen=dialog.Window.IsVisible&&Instances.Managed(install).Length==1;
                        ((TextBox)dialog.Window.FindName("NewInstanceName")).Text="第二个桌宠";
                        pathInput.Text=second;
                        dialog.PrimaryButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        if(dialog.Window.IsVisible)dialog.Window.Close();
                    }));
                    var result=dialog.Show();
                    var entries=Instances.Managed(install);
                    Check(styled&&shade.Visibility==Visibility.Collapsed,"addition form lost shared field styling or modal shade was not restored");
                    Check(add?result==ConfirmationChoice.Primary&&stayedOpen&&entries.Length==2&&entries[1].name=="第二个桌宠":
                        result==ConfirmationChoice.Cancel&&entries.Length==1&&!Directory.Exists(install.FilePath("instances")),
                        "addition form committed on cancel, accepted a duplicate path or lost the entered name");
                }
            }
        }
        static void InstanceRemoval(string root,string pet) {
            var install=new RuntimeStore(Path.Combine(root,"instance-removal"));
            var firstPath=Path.Combine(install.Root,"WuwaTappo.exe");
            var secondPath=Path.Combine(install.Root,"other","WuwaTappo.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(secondPath));
            File.Copy(pet,firstPath);File.Copy(pet,secondPath);
            Platform.SavePath(install,firstPath);
            install.Write("preferences.json",new Preference {mode=Preference.UnifiedMode,autoRun=true,reserveTarget=5000});
            var reward=new RewardDetails {assetName="fixture",assetType="emote",rarity="rare"};
            new ClaimHistory(install,firstPath).Record(ClaimEntry.FromReceipt("retained-history",RuntimeStore.Now,reward));
            using(var panel=new Panel(install,preview:true,managed:true)) {
                panel.InitializeTray();
                panel.AddInstance(secondPath);
                var second=Instances.Managed(install)[1].Open(install);
                Check(panel.E<Button>("AddInstanceButton").Visibility==Visibility.Collapsed&&
                    panel.E<Button>("RemoveFirstInstance").Visibility==Visibility.Visible&&
                    (string)panel.E<Button>("FirstInstanceTab").Tag==""&&(string)panel.E<Button>("SecondInstanceTab").Tag==second.InstanceId,
                    "dual-instance tabs changed order or still offer a third instance");
                panel.SelectInstance("");
                panel.RemoveSelectedInstance(name=>false,second.InstanceId).GetAwaiter().GetResult();
                Check(panel.E<TextBlock>("AppPathText").Text==firstPath,"canceling removal of another tab changed selection");
                var status=new Status {running=true,pid=Process.GetCurrentProcess().Id,at=DateTimeOffset.UtcNow.ToString("o")};
                panel.ReadStatus=()=>status;
                int stops=0;
                panel.DispatchOverride=action=>{
                    Check(action=="stop-background","instance removal requested closure of the pet");
                    stops++;status.running=false;
                };
                panel.RemoveSelectedInstance(name=>false).GetAwaiter().GetResult();
                Check(Instances.Managed(install).Length==2&&stops==0,"canceled deletion changed the instance or stopped its worker");
                install.Write("pending.json",new Journal {id="keep-pending"});
                panel.RemoveSelectedInstance(name=>true).GetAwaiter().GetResult();
                Check(Instances.Managed(install).Length==2&&stops==0&&install.Read<Journal>("pending.json").id=="keep-pending",
                    "deletion bypassed pending confirmation");
                install.ClearPending();
                install.Write("global-startup-choice.json",false);
                install.Log("removed-fixture");
                Directory.CreateDirectory(install.FilePath("history"));
                var archived="history/pending-20261201T120000000Z-"+Guid.NewGuid().ToString("N")+".json";
                File.WriteAllText(install.FilePath(archived),"{}");
                second.Log("other-fixture");
                new ClaimHistory(second,secondPath).Record(ClaimEntry.FromReceipt("other-ledger",RuntimeStore.Now,reward));
                using(var hold=new FileStream(install.FilePath("events.jsonl"),FileMode.Open,FileAccess.Read,FileShare.Read)) {
                    panel.RemoveSelectedInstance(name=>name=="桌宠 1").GetAwaiter().GetResult();
                    Check(Instances.Managed(install).Length==2&&Instances.SavedPath(install.Root)==firstPath&&install.Exists("preferences.json"),
                        "failed deletion did not restore staged files");
                }
                panel.RemoveSelectedInstance(name=>name=="桌宠 1").GetAwaiter().GetResult();
                Check(Instances.Managed(install).Single().id==second.InstanceId&&stops==1&&!panel.TrayAutoRun.Checked&&
                    panel.E<StackPanel>("InstanceTabs").Visibility==Visibility.Visible&&panel.E<Button>("MiniSecondInstanceTab").Tag==null&&
                    (string)panel.E<Button>("FirstInstanceTab").Tag==second.InstanceId&&
                    panel.E<Button>("SecondInstanceTab").Visibility==Visibility.Collapsed&&
                    panel.E<Button>("RemoveFirstInstance").Visibility==Visibility.Collapsed&&
                    panel.E<Button>("AddInstanceButton").Visibility==Visibility.Visible&&!Instances.PathTaken(install,second,firstPath),
                    "deleting the default instance did not leave a clean, usable single-instance panel");
                panel.RemoveSelectedInstance(name=>true).GetAwaiter().GetResult();
                Check(Instances.Managed(install).Length==1,"deletion removed the last instance");
                Check(Instances.SavedPath(install.Root)==null&&!install.Exists("preferences.json")&&!install.Exists("events.jsonl")&&
                    !File.Exists(install.FilePath(archived))&&install.Exists("global-startup-choice.json")&&
                    !install.Exists(ClaimHistory.FileName(install,firstPath))&&new ClaimHistory(second,secondPath).Read().receipts.Single().reward.assetName=="fixture"&&
                    second.Exists("events.jsonl")&&File.Exists(firstPath),"deletion left instance data or affected a different ownership scope");
                panel.AddInstance(firstPath);
                var entries=Instances.Managed(install);
                var added=entries[1].Open(install);
                Check(entries.Length==2&&entries[1].id!=""&&entries[1].name=="桌宠 1"&&!panel.TrayAutoRun.Checked&&
                    !added.Exists("preferences.json")&&new ClaimHistory(added,firstPath).Total==0&&File.Exists(firstPath),
                    "re-adding a deleted path inherited old instance settings or history");
                RuntimeStore.AtomicWrite(Path.Combine(added.Root,"config.local.json"),
                    new Settings {appPath=firstPath,claimHistoryId=Instances.Key(secondPath)});
                panel.RemoveSelectedInstance(name=>true).GetAwaiter().GetResult();
                Check(Instances.Managed(install).Single().id==second.InstanceId&&new ClaimHistory(second,secondPath).Total==1,
                    "deleting the second tab removed a ledger still owned by the first");
            }
        }
        static void RegionPathReplacement(string root,string pet) {
            var install=new RuntimeStore(Path.Combine(root,"region-paths"));
            var oldPath=Path.Combine(install.Root,"original","WuwaTappo.exe");
            var newPath=Path.Combine(install.Root,"replacement","WuwaTappo.exe");
            foreach(var path in new[]{oldPath,newPath}) {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.Copy(pet,path);
            }
            var domestic=Instances.Open(install.Root,Instances.Key(oldPath));
            Platform.SavePath(domestic,oldPath);
            install.Write("instance-regions.json",new System.Collections.Generic.Dictionary<string,string>{{"cn-cn-prod",domestic.InstanceId}});
            var journal=new Journal {id="keep-current"};
            domestic.Write("pending.json",journal);
            try {
                Instances.ReplacePath(install,domestic,newPath);
                throw new Exception("accepted a path change with an unresolved operation");
            } catch(InvalidOperationException error) {if(!error.Message.Contains("待确认"))throw;}
            Check(Instances.SavedPath(domestic.Root)==oldPath&&domestic.Read<Journal>("pending.json").id==journal.id&&
                Instances.Managed(install).Length==1,"rejected path change altered the original binding or pending operation");
            domestic.ClearPending();
            new ClaimHistory(domestic,oldPath).Record("keep-claim");
            Instances.ReplacePath(install,domestic,newPath);
            var international=Instances.Add(install,oldPath);
            Check(Instances.SavedPath(domestic.Root)==newPath&&Instances.SavedPath(international.Root)==oldPath&&
                domestic.InstanceId!=international.InstanceId&&new ClaimHistory(domestic,newPath).Total==1&&
                new ClaimHistory(international,oldPath).Total==0,"the old directory hash blocked reuse or shared claim history");
            Instances.Rename(install,international,"日常");
            var entries=Instances.Managed(new RuntimeStore(install.Root));
            Check(entries.Length==2&&entries[0].id==domestic.InstanceId&&entries[0].name=="桌宠 1"&&
                entries[1].id==international.InstanceId&&entries[1].name=="日常","rename changed persistent instance order or identity");
        }
        static void ControlSession(string root) {
            var store=new RuntimeStore(Path.Combine(root,"control-session"));
            var exe=Path.Combine(store.Root,"WuwaTappoHelper.exe");
            File.Copy(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"WuwaTappoHelper.exe"),exe);
            File.Copy(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"WuwaTappoHelper.exe.config"),exe+".config");
            var current=RuntimeIdentity.Create(store,"worker");
            var status=new Status {pid=current.pid,identity=current,running=true};
            using(WorkerOwnership.Acquire(store)) {
                store.Write("lock.json",status);
                status.identity=RuntimeIdentity.Create(store,"worker");
                store.Write("status.json",status);
                using(var child=Process.Start(new ProcessStartInfo(exe,"--control pause") {UseShellExecute=false,CreateNoWindow=true}))
                    Check(child.WaitForExit(10000)&&child.ExitCode==1&&!store.Exists("control.json"),"CLI addressed a superseded session");
                status.identity=current;store.Write("status.json",status);
                using(var child=Process.Start(new ProcessStartInfo(exe,"--control pause") {UseShellExecute=false,CreateNoWindow=true}))
                    Check(child.WaitForExit(10000)&&child.ExitCode==0&&store.Read<Command>("control.json").targetSession==current.session,"CLI failed to bind control to the current session");
            }
        }
        static void StartupKeepsSelection(string root,string pet) {
            var install=new RuntimeStore(Path.Combine(root,"switch-during-start"));
            Platform.SavePath(install,pet);
            var otherPath=Path.Combine(install.Root,"other","WuwaTappo.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(otherPath));
            File.Copy(pet,otherPath);
            var other=Instances.Add(install,otherPath);
            using(var panel=new Panel(install,preview:true,managed:true)) {
                var launches=0;
                panel.LaunchWorker=info=>{
                    Check(info.WorkingDirectory==install.Root,"launch was addressed to the other instance");
                    launches++;
                };
                var start=panel.Act("start");
                Check(!start.IsCompleted&&panel.Busy&&launches==1,"startup did not enter the worker wait");
                panel.SelectInstance(other.InstanceId);
                Check(!panel.Busy&&panel.E<TextBlock>("AppPathText").Text==otherPath&&
                    !panel.E<Button>("StartButton").IsEnabled,"startup blocked viewing the other instance or allowed a second launch");
                panel.Act("start").GetAwaiter().GetResult();
                using(WorkerOwnership.Acquire(install)) {
                    var owner=RuntimeIdentity.Create(install,"worker");
                    install.Write("status.json",new Status {at=DateTimeOffset.UtcNow.AddSeconds(1).ToString("o"),
                        running=true,connected=true,pid=owner.pid,identity=owner});
                    var frame=new DispatcherFrame();
                    var timeout=new DispatcherTimer {Interval=TimeSpan.FromSeconds(3)};
                    timeout.Tick+=(s,e)=>frame.Continue=false;
                    start.ContinueWith(_=>panel.Window.Dispatcher.BeginInvoke(new Action(()=>frame.Continue=false)));
                    timeout.Start();
                    Dispatcher.PushFrame(frame);
                    timeout.Stop();
                    Check(start.IsCompleted&&launches==1&&panel.E<TextBlock>("AppPathText").Text==otherPath&&
                        !other.Exists("control.json"),"startup completion changed selection or wrote to the other instance");
                    start.GetAwaiter().GetResult();
                }
            }
        }
        static void GuardedAutoRun(string root,string pet) {
            var store=new RuntimeStore(Path.Combine(root,"guarded-auto-run"));
            Platform.SavePath(store,pet);
            store.Write("preferences.json",new Preference {autoRun=true});
            var owner=RuntimeIdentity.Create(store,"worker");owner.processCreated--;
            var status=new Status {pid=owner.pid,identity=owner,running=true,at=DateTimeOffset.UtcNow.AddHours(-1).ToString("o")};
            store.Write("status.json",status);store.Write("lock.json",status);
            Check(RuntimeIdentity.Inspect(owner)=="pid-reused","fixture PID does not belong to a different process incarnation");
            using(WorkerOwnership.Acquire(store))
            using(var panel=new Panel(store,true)) {
                panel.Refresh();
                Check(!panel.E<Button>("StartButton").IsEnabled,"confirmed PID reuse bypassed an occupied guard");
                bool rejected=false;
                try {panel.Act("pause").GetAwaiter().GetResult();}catch(InvalidOperationException) {rejected=true;}
                Check(rejected&&!store.Exists("control.json"),"confirmed PID reuse accepted a command for the old worker");
                int starts=0;panel.InspectIdentity=_=>"identity-unverifiable";panel.DispatchOverride=_=>starts++;
                panel.AutoRunOnOpen().GetAwaiter().GetResult();
                Check(starts==0&&panel.E<TextBlock>("StatusLabel").Text=="状态未知","denied identity allowed a second guarded worker");
            }
            using(var panel=new Panel(store,true)) {
                string action=null;panel.InspectIdentity=_=>"identity-unverifiable";panel.DispatchOverride=next=>action=next;
                panel.AutoRunOnOpen().GetAwaiter().GetResult();
                Check(action=="start"&&panel.E<Button>("StartButton").IsEnabled&&panel.E<TextBlock>("StatusLabel").Text=="已退出",
                    "released guard did not restore manual and automatic startup with a recycled PID");
            }
        }
        static void ManagedTray(string root,string pet) {
            var install=new RuntimeStore(Path.Combine(root,"managed-tray"));
            Platform.SavePath(install,pet);
            var otherPath=Path.Combine(install.Root,"other","WuwaTappo.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(otherPath));
            File.Copy(pet,otherPath);
            using(var panel=new Panel(install,preview:true,managed:true)) {
                panel.InitializeTray();
                var fields=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
                var tray=(System.Windows.Forms.NotifyIcon)typeof(Panel).GetField("tray",fields).GetValue(panel);
                var menu=tray.ContextMenuStrip;
                Check(menu.Items.Cast<System.Windows.Forms.ToolStripItem>().Count(item=>item.Text.StartsWith("桌宠 "))==1,
                    "one instance did not yield one direct tray group");
                panel.AddInstance(otherPath);
                var second=Instances.Managed(install)[1].Open(install);
                panel.SelectInstance("");
                var selectedPath=panel.E<TextBlock>("AppPathText");
                Func<string,System.Windows.Forms.ToolStripMenuItem> actionAfter=name=>{
                    var items=menu.Items.Cast<System.Windows.Forms.ToolStripItem>().ToArray();
                    return (System.Windows.Forms.ToolStripMenuItem)items[Array.FindIndex(items,item=>item.Text.StartsWith(name+" · "))+1];
                };
                using(WorkerOwnership.Acquire(second)) {
                    var owner=RuntimeIdentity.Create(second,"worker");
                    var status=new Status {running=true,connected=true,pid=owner.pid,identity=owner,
                        at=DateTimeOffset.UtcNow.ToString("o"),state=Tests.State()};
                    second.Write("lock.json",status);
                    second.Write("status.json",status);
                    panel.Refresh();
                    var action=actionAfter("桌宠 2");
                    Check(action.Text=="停止运行"&&action.Enabled&&actionAfter("桌宠 1").Text=="启动后台"&&tray.Text.Contains("1/2 运行中"),
                        "tray did not show two direct groups with independent running states");
                    second.Write("pending.json",new Journal {id="tray-pair",action=new Plan {kind="claim-pair"}});
                    status.paused=true;status.recovering=true;status.recoveryStage="verify";status.readRetryAt=RuntimeStore.Now+1000;
                    Action refreshStatus=()=>{second.Write("status.json",status);panel.Refresh();};
                    refreshStatus();
                    var description=menu.Items[menu.Items.IndexOf(action)-1];
                    Check(tray.Text.Contains("1/2 运行中")&&description.Text.Contains("运行中")&&description.Text.Contains("检查中")&&
                        action.Text=="停止运行"&&action.Enabled,"automatic chest verification disappeared from running tray count: "+tray.Text+" / "+description.Text);
                    status.recoveryStage="reward-verify";refreshStatus();
                    Check(tray.Text.Contains("1/2 运行中"),"reward verification dropped from tray count");
                    status.connected=false;refreshStatus();
                    Check(tray.Text.Contains("0/2 运行中"),"disconnected verification counted as running");
                    status.connected=true;status.manuallyPaused=true;refreshStatus();
                    Check(tray.Text.Contains("0/2 运行中")&&!action.Enabled,"manual stop during verification counted as running");
                    status.manuallyPaused=false;status.recovering=false;status.fault="长时间未能确认宝箱领取结果。";refreshStatus();
                    Check(tray.Text.Contains("0/2 运行中")&&description.Text.Contains("需处理"),"manual review counted as running");
                    second.ClearPending();status.fault=null;status.paused=false;status.recoveryStage=null;status.readRetryAt=null;refreshStatus();
                    Check(tray.Text.Contains("1/2 运行中")&&!description.Text.Contains("检查中"),"verification label remained after settlement");
                    var dot=panel.E<System.Windows.Shapes.Ellipse>("SecondInstanceDot");
                    foreach(var phase in new[]{"等待登录","等待更新","等待重试","运行中"}) {
                        status.state.loggedIn=phase!="等待登录";
                        status.state.locked=phase=="等待更新";
                        status.readRetryAt=phase=="等待重试"?(long?)RuntimeStore.Now+1000:null;
                        refreshStatus();
                        var running=phase=="运行中";
                        Check(description.Text.EndsWith(phase)&&tray.Text.Contains(running?"1/2 运行中":"0/2 运行中")&&
                            dot.Fill==(running?System.Windows.Media.Brushes.SeaGreen:System.Windows.Media.Brushes.Peru),
                            "tray and instance dot disagree: "+phase);
                    }
                    var toggle=(System.Windows.Forms.ToolStripMenuItem)menu.Items[menu.Items.IndexOf(action)+1];
                    toggle.PerformClick();
                    Check(second.Read<Preference>("preferences.json").autoRun&&!install.Exists("preferences.json")&&
                        selectedPath.Text==pet&&toggle.Checked&&!panel.TrayAutoRun.Checked,"another instance's tray toggle changed the selection or the wrong preference");
                    action.PerformClick();
                    var command=second.Read<Command>("control.json");
                    Check(command!=null&&command.action=="pause"&&command.targetSession==owner.session&&
                        !install.Exists("control.json")&&selectedPath.Text==pet,"tray stop did not target the other worker session");
                    status.paused=status.manuallyPaused=true;
                    status.commandId=command.id;
                    status.at=DateTimeOffset.UtcNow.ToString("o");
                    second.Write("status.json",status);
                    UiWait.Until(()=>action.Enabled&&action.Text=="恢复运行",3,"tray pause acknowledgement timed out");
                    Check(action.Text=="恢复运行"&&action.Enabled&&tray.Text.Contains("0/2 运行中")&&selectedPath.Text==pet,
                        "tray did not refresh the other instance after pause acknowledgement");
                    Instances.Rename(install,second,"国际服");
                    panel.Refresh();
                    Check(ReferenceEquals(action,actionAfter("国际服")),"tray rename did not update the existing group by instance ID");
                }
                FileStream launchGuard=null;
                ProcessStartInfo launched=null;
                try {
                    panel.LaunchWorker=info=>{
                        launched=info;
                        launchGuard=WorkerOwnership.Acquire(second);
                        var owner=RuntimeIdentity.Create(second,"worker");
                        var status=new Status {running=true,connected=true,pid=owner.pid,identity=owner,
                            at=DateTimeOffset.UtcNow.AddMilliseconds(50).ToString("o"),state=Tests.State()};
                        second.Write("lock.json",status);
                        second.Write("status.json",status);
                    };
                    panel.Refresh();
                    var start=actionAfter("国际服");
                    start.PerformClick();
                    Check(launched!=null&&launched.WorkingDirectory==second.Root&&launched.Arguments=="--worker"+Instances.Arguments(second)&&
                        selectedPath.Text==pet,"tray startup did not preserve selection and launch only the named instance");
                    UiWait.Until(()=>start.Enabled&&start.Text=="停止运行",3,"tray startup acknowledgement timed out");
                    Check(actionAfter("国际服").Text=="停止运行"&&tray.Text.Contains("1/2 运行中")&&selectedPath.Text==pet,
                        "tray did not refresh after the other worker started");
                } finally {if(launchGuard!=null)launchGuard.Dispose();}
                panel.RemoveSelectedInstance(name=>true,second.InstanceId).GetAwaiter().GetResult();
                Check(!menu.Items.Cast<System.Windows.Forms.ToolStripItem>().Any(item=>item.Text.StartsWith("国际服"))&&
                    !tray.Text.Contains("/2")&&selectedPath.Text==pet,"tray retained the deleted group or the dual-instance tooltip");
            }
        }

        static void RejectedReleaseHint(string root) {
            var store=new RuntimeStore(Path.Combine(root,"rejected-hint"));
            long now=RuntimeStore.Now,start=now;
            int requests=0,downloads=0;
            string version="99.1.2";
            Func<System.Threading.CancellationToken,Task<AnnouncementFeed>> feed=token=>
                Task.FromResult(new AnnouncementFeed {active=new Announcement[0],latestVersion=version});
            using(var panel=new Panel(store,true)) {
                panel.InitializeTray();panel.ReadClock=()=>now;panel.AnnouncementCheck=feed;
                panel.UpdateCheck=token=>{requests++;return Task.FromResult(new UpdateInfo {available=false});};
                panel.UpdateDownload=(info,progress,token)=>{downloads++;return Task.FromResult("unexpected");};
                panel.CheckAnnouncements().GetAwaiter().GetResult();
                panel.UpdateAction().GetAwaiter().GetResult();
                now+=21600000;panel.CheckAnnouncements().GetAwaiter().GetResult();
                Check(!panel.TrayUpdate.Available&&panel.E<Button>("UpdateButton").Content.ToString()=="检查更新"&&
                    requests==1&&downloads==0,"rejected hint returned on the next feed check");
            }
            using(var panel=new Panel(store,true)) {
                panel.InitializeTray();panel.ReadClock=()=>now;panel.AnnouncementCheck=feed;
                panel.CheckAnnouncements().GetAwaiter().GetResult();
                Check(!panel.TrayUpdate.Available,"restart forgot rejected version");
                now+=21600000;version="99.1.3";panel.CheckAnnouncements().GetAwaiter().GetResult();
                Check(panel.TrayUpdate.Available&&panel.TrayUpdate.Text.Contains(version),"different release was suppressed");
                panel.UpdateCheck=token=>{throw new IOException("offline");};
                panel.UpdateAction().GetAwaiter().GetResult();
                now+=21600000;panel.CheckAnnouncements().GetAwaiter().GetResult();
                Check(panel.E<Button>("UpdateButton").Content.ToString()=="下载新版","offline error rejected valid hint");
            }
            version="99.1.2";
            using(var panel=new Panel(store,true)) {
                panel.InitializeTray();panel.ReadClock=()=>now;panel.AnnouncementCheck=feed;
                panel.CheckAnnouncements().GetAwaiter().GetResult();
                Check(panel.TrayUpdate.Available&&panel.TrayUpdate.Text.Contains("99.1.3"),"suppressed older hint displaced newer release");
            }
            using(var panel=new Panel(store,true)) {
                panel.InitializeTray();panel.ReadClock=()=>now;
                panel.AnnouncementCheck=token=>Task.FromResult(Announcements.Parse("[]",Updates.DisplayVersion));
                panel.CheckAnnouncements().GetAwaiter().GetResult();
                Check(!panel.TrayUpdate.Available,"explicit withdrawal kept newer hint");
            }
            using(var panel=new Panel(store,true)) {
                panel.InitializeTray();panel.ReadClock=()=>now;panel.AnnouncementCheck=feed;
                panel.CheckAnnouncements().GetAwaiter().GetResult();
                Check(!panel.TrayUpdate.Available,"old hint returned before expiry");
                now=start+86400000;panel.CheckAnnouncements().GetAwaiter().GetResult();
                Check(panel.TrayUpdate.Available&&panel.TrayUpdate.Text.Contains(version),"hint suppression never expired");
                panel.UpdateCheck=token=>Task.FromResult(new UpdateInfo());
                panel.UpdateAction().GetAwaiter().GetResult();
                panel.UpdateCheck=token=>{requests++;return Task.FromResult(new UpdateInfo {available=true,version=version});};
                panel.UpdateAction().GetAwaiter().GetResult();
                Check(requests==2&&panel.TrayUpdate.Available,"manual check did not override a rejection");
            }
        }

        static void PackageUpdates(string root) {
            var store=new RuntimeStore(Path.Combine(root,"package-updates"));
            var digest="sha256:"+new string('a',64);
            var url=Updates.ReleasesUrl+"/download/v99.1.2/"+UpdateInstaller.PackageName;
            var text=new AnnouncementText {title="Helper",body="v99.1.2"};
            var row=new Announcement {id="helper.latest",latestVersion="99.1.2",maxVersion="0.0.0",en=text,
                package=new {url=url,size=1234,digest=digest}};
            var json=Json.Encode(new[]{row,new Announcement {id="notice",en=text}});
            var feed=Announcements.Parse(json,"99.1.2-beta.1");
            Check(feed.update!=null&&feed.update.available&&feed.update.asset.digest==digest&&
                !Announcements.Parse(json,"99.1.2").update.available,"package broke beta promotion or stable comparison");
            Check(Announcements.ForVersion(Json.Decode<Announcement[]>(json),"0.3.6").Single().id=="notice",
                "package appeared as a legacy notice");
            foreach(var invalid in new[]{json.Replace("github.com","example.org"),json.Replace("/v99.1.2/","/v99.1.1/"),
                json.Replace(digest,"bad"),json.Replace("1234","16777217"),json.Replace("1234","\"bad\""),Json.Encode(new[]{row,row,new Announcement {id="notice",en=text}})}) {
                var malformed=Announcements.Parse(invalid,"0.3.7");
                Check(malformed.update==null&&malformed.active.Single().id=="notice","unsafe package used or notice lost");
            }
            using(var panel=new Panel(store,true)) {
                int api=0,downloads=0;
                var current=json.Replace(digest,"bad");
                panel.AnnouncementCheck=token=>Task.FromResult(Announcements.Parse(current,Updates.DisplayVersion));
                panel.UpdateCheck=token=>{api++;throw new GitHubRateLimitException(true,DateTimeOffset.UtcNow.AddMinutes(1));};
                panel.UpdateDownload=(info,progress,token)=>{
                    Check(info.asset.browser_download_url==url&&info.asset.size==1234&&info.asset.digest==digest,"wrong package selected");
                    downloads++;return Task.FromResult("isolated-stage");
                };
                panel.CheckForUpdates().GetAwaiter().GetResult();
                Check(api==1&&downloads==0,"invalid package did not fall back to Releases");
                current=json;
                panel.UpdateAction().GetAwaiter().GetResult();
                Check(api==1&&downloads==0&&panel.E<Button>("UpdateButton").Content.ToString()=="下载新版","manual check required API quota");
                panel.UpdateAction().GetAwaiter().GetResult();
                Check(api==1&&downloads==1&&panel.E<Button>("UpdateButton").Content.ToString()=="重启更新","download required API quota");
            }
            using(var panel=new Panel(store,true)) {
                int downloads=0,api=0;
                panel.AnnouncementCheck=token=>Task.FromResult(Announcements.Parse(json,Updates.DisplayVersion));
                panel.UpdateCheck=token=>{api++;throw new IOException();};
                panel.UpdateDownload=(info,progress,token)=>{downloads++;return Task.FromResult("unexpected");};
                panel.CheckAnnouncements().GetAwaiter().GetResult();
                panel.AnnouncementCheck=token=>Task.FromResult(Announcements.Parse(json.Replace("99.1.2","99.1.3"),Updates.DisplayVersion));
                panel.UpdateAction().GetAwaiter().GetResult();
                Check(api==0&&downloads==0&&panel.E<TextBlock>("UpdateCheckResult").Text.Contains("99.1.3"),
                    "changed package downloaded without confirmation");
            }
            using(var panel=new Panel(new RuntimeStore(Path.Combine(root,"stale-package")),true)) {
                int api=0,downloads=0;
                var current=json.Replace("99.1.2",Updates.CurrentVersion);
                panel.AnnouncementCheck=token=>Task.FromResult(Announcements.Parse(current,Updates.CurrentVersion));
                panel.UpdateCheck=token=>{api++;return Task.FromResult(feed.update);};
                panel.CheckForUpdates().GetAwaiter().GetResult();
                Check(api==1&&panel.E<TextBlock>("UpdateCheckResult").Text.Contains("99.1.2"),"current feed masked a newer release");
                current=json.Replace("99.1.2","99.1.3");
                panel.CheckAnnouncements().GetAwaiter().GetResult();
                current=json;
                panel.UpdateCheck=token=>{api++;throw new GitHubRateLimitException(true,DateTimeOffset.UtcNow.AddMinutes(1));};
                panel.UpdateDownload=(info,progress,token)=>{downloads++;return Task.FromResult("unexpected");};
                panel.UpdateAction().GetAwaiter().GetResult();
                Check(api==2&&downloads==0&&panel.E<TextBlock>("UpdateCheckResult").Text.Contains("配额"),"older feed overrode the selected hint");
                current=json.Replace("99.1.2","99.1.3");
                panel.ReadClock=()=>RuntimeStore.Now+21600001L;
                panel.CheckAnnouncements().GetAwaiter().GetResult();
                Check(panel.E<TextBlock>("UpdateCheckResult").Text.Contains("99.1.3"),"stale feed suppressed a newer hint");
            }
            using(var panel=new Panel(new RuntimeStore(Path.Combine(root,"publishing-package")),true)) {
                int requests=0,downloads=0;
                panel.UpdateCheck=token=>Task.FromResult(Updates.Parse(UpdateChecks.Release("v99.1.2",++requests>1),Updates.DisplayVersion));
                panel.UpdateDownload=(info,progress,token)=>{downloads++;return Task.FromResult("verified");};
                var button=panel.E<Button>("UpdateButton");
                panel.UpdateAction().GetAwaiter().GetResult();
                Check(requests==1&&downloads==0&&button.Content.ToString()=="检查更新","missing package entered download retry");
                panel.UpdateAction().GetAwaiter().GetResult();
                Check(requests==2&&downloads==0&&button.Content.ToString()=="下载新版","published package was not rechecked");
                panel.UpdateAction().GetAwaiter().GetResult();
                Check(downloads==1&&button.Content.ToString()=="重启更新","published package not downloadable");
            }
            foreach(var retry in new[]{false,true}) {
                var cache=new RuntimeStore(Path.Combine(root,"older-refresh-"+retry));
                using(var panel=new Panel(cache,true)) {
                    long now=RuntimeStore.Now;
                    int api=0,downloads=0;
                    var current=json;
                    panel.ReadClock=()=>now;
                    panel.AnnouncementCheck=token=>Task.FromResult(Announcements.Parse(current,Updates.DisplayVersion));
                    panel.UpdateCheck=token=>{api++;return Task.FromResult(feed.update);};
                    panel.UpdateDownload=(info,progress,token)=>{
                        downloads++;
                        if(retry&&downloads==1)throw new PackageMismatchException("bad digest");
                        Check(info.version=="99.1.2","older refresh changed download target");
                        return Task.FromResult("verified");
                    };
                    panel.CheckAnnouncements().GetAwaiter().GetResult();
                    if(retry)panel.UpdateAction().GetAwaiter().GetResult();
                    foreach(var version in new[]{Updates.CurrentVersion,"99.1.1"}) {
                        current=json.Replace("99.1.2",version);
                        now+=21600000;
                        panel.CheckAnnouncements().GetAwaiter().GetResult();
                        Check(cache.Read<AnnouncementState>(Announcements.StateFile).latestVersion=="99.1.2"&&api==0,
                            "older refresh replaced the known release");
                    }
                    panel.UpdateAction().GetAwaiter().GetResult();
                    Check(api==1&&downloads==(retry?2:1)&&panel.E<Button>("UpdateButton").Content.ToString()=="重启更新",
                        "older refresh bypassed release verification");
                }
            }
            foreach(var change in new[]{"feed","api","version","limited"}) {
                using(var panel=new Panel(new RuntimeStore(Path.Combine(root,"retry-package-"+change)),true)) {
                    int api=0,downloads=0;
                    var current=json;
                    var corrected=json.Replace(digest,"sha256:"+new string('b',64));
                    var fresh=Announcements.Parse(corrected,Updates.DisplayVersion).update;
                    panel.AnnouncementCheck=token=>Task.FromResult(Announcements.Parse(current,Updates.DisplayVersion));
                    panel.UpdateCheck=token=>{
                        api++;
                        if(change=="limited")throw new GitHubRateLimitException(true,DateTimeOffset.UtcNow.AddMinutes(1));
                        return Task.FromResult(fresh);
                    };
                    panel.UpdateDownload=(info,progress,token)=>{
                        if(++downloads==1)throw new PackageMismatchException("bad digest");
                        Check(info.asset.digest==fresh.asset.digest,"retry reused stale digest");
                        return Task.FromResult("corrected");
                    };
                    panel.CheckForUpdates().GetAwaiter().GetResult();
                    panel.UpdateAction().GetAwaiter().GetResult();
                    Check(api==0&&downloads==1&&panel.E<Button>("UpdateButton").Content.ToString()=="重试下载","verification failure retried automatically");
                    if(change=="feed")current=corrected;
                    if(change=="version")current=corrected.Replace("99.1.2","99.1.3");
                    panel.UpdateAction().GetAwaiter().GetResult();
                    if(change=="limited") {
                        Check(api==1&&downloads==1&&panel.E<TextBlock>("UpdateCheckResult").Text.Contains("配额"),"limit reused failed package");
                        continue;
                    }
                    Check(api==(change=="api"?1:0)&&downloads==(change=="version"?1:2)&&
                        panel.E<Button>("UpdateButton").Content.ToString()==(change=="version"?"下载新版":"重启更新"),"stale download retry: "+change);
                }
            }
        }

        static void ReleaseHints(string root) {
            var store=new RuntimeStore(Path.Combine(root,"release-hints"));
            store.Write("panel-mini.json",true);
            var metadata=new Announcement {id="helper.latest",maxVersion="0.0.0",latestVersion="99.1.2",
                en=new AnnouncementText {title="Helper",body="v99.1.2"}};
            var json=Json.Encode(new[]{metadata});
            Check(Announcements.ForVersion(Json.Decode<Announcement[]>(json),"0.3.6").Length==0,"legacy client saw version as news");
            Check(Announcements.Parse(json,"99.1.2-beta.2").latestVersion=="99.1.2"&&
                Announcements.Parse(json,"99.1.2").latestVersion==null&&Announcements.Parse(json,"99.1.3").latestVersion==null,
                "beta promotion or installed version comparison failed");
            var notice=new Announcement {id="notice",en=metadata.en};
            var mixed=Json.Encode(new[]{metadata,notice});
            var invalid=Announcements.Parse(mixed.Replace("99.1.2","99.1.2-beta.3"),"0.3.6");
            Check(invalid.latestVersion==null&&invalid.active.Single().id=="notice","invalid version blocked maintenance or advertised beta");
            long now=RuntimeStore.Now;
            int requests=0,downloads=0,feeds=0;
            using(var panel=new Panel(store,true)) {
                panel.ReadClock=()=>now;
                panel.InitializeTray();
                panel.AnnouncementCheck=token=>{feeds++;return Task.FromResult(Announcements.Parse(json,Updates.DisplayVersion));};
                panel.UpdateCheck=token=>{requests++;return Task.FromResult(new UpdateInfo {available=true,version="99.1.2"});};
                panel.UpdateDownload=(info,progress,token)=>{downloads++;return Task.FromResult("isolated-stage");};
                panel.StartBackgroundTasks().GetAwaiter().GetResult();
                now+=6*60*60*1000L-1;
                panel.CheckAnnouncements().GetAwaiter().GetResult();
                var mini=panel.E<Button>("MiniAnnouncementButton");
                var tray=(System.Windows.Forms.NotifyIcon)typeof(Panel).GetField("tray",
                    System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(panel);
                Check(feeds==1&&requests==0&&downloads==0&&!panel.Window.IsVisible&&string.IsNullOrEmpty(tray.BalloonTipTitle)&&
                    store.Read<AnnouncementState>(Announcements.StateFile).notified.Length==0,"hint made a request or interrupted user");
                Check(panel.TrayUpdate.Available&&panel.TrayUpdate.Text.Contains("99.1.2")&&mini.Visibility==Visibility.Visible&&
                    panel.E<FrameworkElement>("AnnouncementsBadge").Visibility==Visibility.Visible&&
                    panel.E<FrameworkElement>("AnnouncementsCard").Visibility==Visibility.Collapsed,"update shortcut or badge missing");
                now++;
                panel.AnnouncementCheck=token=>Task.FromResult(Announcements.Parse(mixed,Updates.DisplayVersion));
                panel.CheckAnnouncements().GetAwaiter().GetResult();
                Check(mini.Content.ToString()=="有未读公告"&&store.Read<AnnouncementState>(Announcements.StateFile).notified.SequenceEqual(new[]{"notice"}),
                    "maintenance alert not kept separate from version");
                panel.E<Button>("ReadAnnouncements").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(mini.Content.ToString().Contains("99.1.2"),"reading news cleared the release hint");
                mini.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                panel.Window.UpdateLayout();
                Check(panel.E<ListBoxItem>("GlobalSettingsNav").IsSelected&&requests==0&&
                    panel.E<Button>("UpdateButton").Content.ToString()=="下载新版","Mini shortcut did not open update settings");
                panel.UpdateAction().GetAwaiter().GetResult();
                Check(requests==1&&downloads==1&&panel.E<Button>("UpdateButton").Content.ToString()=="重启更新","explicit download did not verify once");
                now+=6*60*60*1000L;
                panel.AnnouncementCheck=token=>Task.FromResult(Announcements.Parse("[]",Updates.DisplayVersion));
                panel.CheckAnnouncements().GetAwaiter().GetResult();
                Check(panel.E<Button>("UpdateButton").Content.ToString()=="重启更新","announcement refresh replaced staged update");
            }
            using(var panel=new Panel(store,true)) {
                panel.InitializeTray();
                panel.AnnouncementCheck=token=>{throw new IOException("offline");};
                panel.CheckAnnouncements().GetAwaiter().GetResult();
                Check(panel.TrayUpdate.Available,"offline restart lost cached release");
                panel.TrayUpdate.PerformClick();
                Check(panel.Window.IsVisible&&panel.E<ListBoxItem>("GlobalSettingsNav").IsSelected,"tray update did not restore settings");
                panel.UpdateCheck=token=>Task.FromResult(new UpdateInfo {available=true,version="99.1.3"});
                panel.UpdateDownload=(info,progress,token)=>{downloads++;return Task.FromResult("unexpected");};
                panel.UpdateAction().GetAwaiter().GetResult();
                Check(downloads==1&&panel.TrayUpdate.Text.Contains("99.1.3"),"different version downloaded without confirmation");
            }
            using(var panel=new Panel(store,true)) {
                panel.InitializeTray();
                panel.AnnouncementCheck=token=>Task.FromResult(Announcements.Parse("[]",Updates.DisplayVersion));
                panel.CheckAnnouncements().GetAwaiter().GetResult();
                Check(!panel.TrayUpdate.Available&&panel.E<Button>("UpdateButton").Content.ToString()=="检查更新","withdrawn hint persisted");
            }
        }

        static void StartupAnnouncements(string root) {
            var store=new RuntimeStore(Path.Combine(root,"announcements"));
            store.Write("panel-mini.json",true);
            var version=Updates.CurrentVersion;
            var news=Announcements.Parse("[{\"id\":\"a\",\"minVersion\":\""+version+"\",\"maxVersion\":\""+version+
                "\",\"en\":{\"title\":\"Notice\",\"body\":\"Details\"}}]",version);
            Check(news.active.Length==1&&news.active[0].Text("zh-Hans").title=="Notice","inclusive version bounds or language fallback");
            Check(Announcements.Parse(Json.Encode(news.active),"0.0.0").active.Length==0,"out-of-range announcement visible");
            long now=RuntimeStore.Now;
            int checks=0,updates=0;
            using(var panel=new Panel(store)) {
                var waiting=new TaskCompletionSource<AnnouncementFeed>();
                panel.ReadClock=()=>now;
                panel.AnnouncementCheck=token=>{checks++;return waiting.Task;};
                panel.UpdateCheck=token=>{updates++;return Task.FromResult(new UpdateInfo());};
                panel.InitializeTray();panel.Window.Show();
                panel.Window.Dispatcher.Invoke(new Action(()=>{}),DispatcherPriority.ApplicationIdle);
                Check(checks==1&&updates==0&&panel.Window.IsVisible&&panel.Window.ShowInTaskbar,"startup did not check only announcements");
                Check(panel.E<FrameworkElement>("AnnouncementsCard").Visibility==Visibility.Collapsed,"empty feed took space");
                waiting.SetResult(news);
                panel.Window.Dispatcher.Invoke(new Action(()=>{}),DispatcherPriority.ApplicationIdle);
                panel.CheckAnnouncements().GetAwaiter().GetResult();
                var mini=panel.E<Button>("MiniAnnouncementButton");
                var fields=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
                var tray=(System.Windows.Forms.NotifyIcon)typeof(Panel).GetField("tray",fields).GetValue(panel);
                var baseIcon=(System.Drawing.Icon)typeof(Panel).GetField("icon",fields).GetValue(panel);
                var entry=(System.Windows.Forms.ToolStripMenuItem)typeof(Panel).GetField("trayAnnouncements",fields).GetValue(panel);
                Check(tray.Icon!=baseIcon&&entry.Available&&entry.Text=="查看公告（未读）","unread announcement did not update the shared tray icon and entry");
                CheckUnreadIconMask(tray.Icon);
                Check(checks==1&&mini.IsVisible&&store.Read<AnnouncementState>(Announcements.StateFile).notified.SequenceEqual(new[]{"a"}),"unread Mini indicator or durable notification missing");
                Check(tray.BalloonTipTitle=="Notice"&&tray.BalloonTipText=="Details"&&tray.BalloonTipIcon==System.Windows.Forms.ToolTipIcon.None&&
                    Panel.AnnouncementSummary("- First\n- Second\n\n"+new string('字',150))=="First Second"&&
                    Panel.AnnouncementSummary(new string('字',150)).Length<=120,"notification did not use the announcement preview");
                mini.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(panel.E<ListBox>("Navigation").SelectedValue.ToString()=="GlobalSettingsPage","Mini did not open announcements");
                panel.Window.UpdateLayout();
                Check(store.Read<AnnouncementState>(Announcements.StateFile).active.Single().id=="a","successful response was not saved");
            }
            using(var panel=new Panel(store,true)) {
                panel.ReadClock=()=>now;
                panel.InitializeTray();
                var fields=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
                var tray=(System.Windows.Forms.NotifyIcon)typeof(Panel).GetField("tray",fields).GetValue(panel);
                var baseIcon=(System.Drawing.Icon)typeof(Panel).GetField("icon",fields).GetValue(panel);
                var entry=(System.Windows.Forms.ToolStripMenuItem)typeof(Panel).GetField("trayAnnouncements",fields).GetValue(panel);
                Check(panel.E<FrameworkElement>("AnnouncementsCard").Visibility==Visibility.Visible&&
                    panel.E<FrameworkElement>("AnnouncementsBadge").Visibility==Visibility.Visible&&entry.Available,
                    "unread announcement was not restored before the first request");
                panel.AnnouncementCheck=token=>{throw new System.Net.Http.HttpRequestException("offline");};
                panel.CheckAnnouncements().GetAwaiter().GetResult();
                Check(panel.E<FrameworkElement>("AnnouncementsCard").Visibility==Visibility.Visible&&
                    panel.E<FrameworkElement>("AnnouncementsBadge").Visibility==Visibility.Visible,"offline restart lost the unread announcement");
                now+=6*60*60*1000L;
                panel.AnnouncementCheck=token=>Task.FromResult(news);
                panel.CheckAnnouncements().GetAwaiter().GetResult();
                Check(string.IsNullOrEmpty(tray.BalloonTipTitle),"already notified unread announcement notified again after restart");
                panel.E<Button>("ReadAnnouncements").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(panel.E<FrameworkElement>("AnnouncementsCard").Visibility==Visibility.Visible&&
                    panel.E<FrameworkElement>("AnnouncementsBadge").Visibility==Visibility.Collapsed&&
                    store.Read<AnnouncementState>(Announcements.StateFile).read.SequenceEqual(new[]{"a"}),"marking read hid valid content or left a badge");
                Check(tray.Icon==baseIcon&&entry.Available&&entry.Text=="查看公告","read announcement did not restore the regular icon while keeping its entry");
                panel.UpdateCheck=token=>{updates++;return Task.FromResult(new UpdateInfo());};
                panel.E<Button>("UpdateButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(updates==1,"manual update button did not check");
                now+=6*60*60*1000L;
                panel.AnnouncementCheck=token=>{throw new System.Net.Http.HttpRequestException("offline");};
                panel.CheckAnnouncements().GetAwaiter().GetResult();
                Check(panel.E<FrameworkElement>("AnnouncementsCard").Visibility==Visibility.Visible&&updates==1,"offline refresh erased feed or checked updates");
            }
            using(var panel=new Panel(store,true)) {
                panel.ReadClock=()=>now;
                panel.InitializeTray();
                Check(panel.E<FrameworkElement>("AnnouncementsCard").Visibility==Visibility.Visible&&
                    panel.E<FrameworkElement>("AnnouncementsBadge").Visibility==Visibility.Collapsed,"read announcement was not restored without its badge");
                panel.AnnouncementCheck=token=>Task.FromResult(news);
                panel.CheckAnnouncements().GetAwaiter().GetResult();
                Check(panel.E<FrameworkElement>("AnnouncementsBadge").Visibility==Visibility.Collapsed,"read indicator returned after restart");
                now+=6*60*60*1000L;
                panel.AnnouncementCheck=token=>Task.FromResult(Announcements.Parse("[]",version));
                panel.CheckAnnouncements().GetAwaiter().GetResult();
                Check(panel.E<FrameworkElement>("AnnouncementsCard").Visibility==Visibility.Collapsed,"withdrawn announcements remained visible");
                var entry=(System.Windows.Forms.ToolStripMenuItem)typeof(Panel).GetField("trayAnnouncements",
                    System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(panel);
                Check(!entry.Available,"withdrawn announcement stayed in the tray menu");
            }
            using(var panel=new Panel(store,true))
                Check(panel.E<FrameworkElement>("AnnouncementsCard").Visibility==Visibility.Collapsed&&
                    store.Read<AnnouncementState>(Announcements.StateFile).active.Length==0,"withdrawn announcement came back after restart");
        }
        static void CheckUnreadIconMask(System.Drawing.Icon icon) {
            const uint drawMask=1;
            using(var color=icon.ToBitmap())
            using(var mask=new System.Drawing.Bitmap(color.Width,color.Height)) {
                using(var graphics=System.Drawing.Graphics.FromImage(mask)) {
                    var dc=graphics.GetHdc();
                    try {
                        Check(DrawIconEx(dc,0,0,icon.Handle,mask.Width,mask.Height,0,IntPtr.Zero,drawMask),"unread icon has no usable AND mask");
                    } finally {graphics.ReleaseHdc(dc);}
                }
                int mismatches=0;
                for(int y=0;y<mask.Height;y++)for(int x=0;x<mask.Width;x++)
                    if((color.GetPixel(x,y).A<128)!=(mask.GetPixel(x,y).R>128))mismatches++;
                Check(mismatches==0,"unread icon mask contradicts its alpha coverage");
            }
        }
        static void LauncherConflict(string root,string pet) {
            var store=new RuntimeStore(Path.Combine(root,"launcher-conflict"));Platform.SavePath(store,pet);
            var exe=Path.Combine(store.Root,"WuwaTappoHelper.exe");
            File.Copy(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"WuwaTappoHelper.exe"),exe);
            File.Copy(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"WuwaTappoHelper.exe.config"),exe+".config");
            using(Instances.Acquire(pet))
            using(var child=Process.Start(new ProcessStartInfo(exe,"--worker") {UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=store.Root})) {
                Check(child.WaitForExit(10000)&&child.ExitCode==1,"launcher did not reject an occupied fixture pet");
            }
            var failure=store.Read<LauncherStatus>("launcher-status.json");
            Check(failure!=null&&failure.error.Contains("已由另一个助手后台接管")&&!store.Exists("status.json"),"launcher lost the conflict reason or ran a worker");
            var now=RuntimeStore.Now;
            store.Write("status.json",new Status {running=true,pid=int.MaxValue,at=DateTimeOffset.FromUnixTimeMilliseconds(now-60000).ToString("o"),claimsThisRun=7});
            using(var panel=new Panel(store,preview:true)) {
                panel.ReadClock=()=>now;panel.Refresh();
                Check(panel.E<TextBlock>("MainMessage").Text=="后台已退出","conflict fixture does not start from an exited worker");
                int starts=0;
                panel.DispatchOverride=action=>{starts++;throw new InvalidOperationException(failure.error);};
                panel.E<Button>("StartButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                now+=30000;panel.Refresh();
                Check(starts==1&&panel.E<TextBlock>("StatusLabel").Text=="启动失败"&&panel.E<TextBlock>("DetailMessage").Text==failure.error&&
                    panel.E<TextBlock>("MiniDetailMessage").Text==failure.error&&panel.E<TextBlock>("ClaimsValue").Text=="7",
                    "old worker history or the notice timeout hid the current launch failure");
            }
        }
    }
}
