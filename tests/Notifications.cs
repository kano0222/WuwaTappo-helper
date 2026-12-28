using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Tappo {
    internal static class NotificationChecks {
        static int checks;
        static void Check(bool ok,string message) {checks++;if(!ok)throw new Exception(message);}
        static Status Live(long now) {
            return new Status {pid=Process.GetCurrentProcess().Id,running=true,connected=true,state=Tests.State(),
                at=DateTimeOffset.FromUnixTimeMilliseconds(now).ToString("o")};
        }
        static void Toggle(Panel panel,bool enabled) {
            var box=panel.E<CheckBox>("AlertCheckBox");
            box.IsChecked=enabled;box.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
        }
        public static int Run(string root,string pet) {
            checks=0;
            long now=RuntimeStore.Now;
            var store=new RuntimeStore(Path.Combine(root,"alerts"));
            Platform.SavePath(store,pet);
            var messages=new List<string>();
            Action<string,string> sink=(title,body)=>messages.Add(title+" "+body);
            var status=Live(now);
            using(var panel=new Panel(store,true)) {
                panel.InitializeTray();panel.BalloonSink=sink;panel.ReadClock=()=>now;panel.ReadStatus=()=>status;
                Check(panel.E<CheckBox>("AlertCheckBox").IsChecked==true,"alerts not enabled by default");
                Action tick=()=>{status.at=DateTimeOffset.FromUnixTimeMilliseconds(now).ToString("o");panel.RefreshWithAlerts();};
                status.state.loggedIn=false;tick();now+=179999;tick();
                Check(messages.Count==0,"login warning fired early");
                now++;tick();panel.FinishBalloon(false);tick();
                Check(messages.Count==1&&messages[0].Contains("登录"),"login threshold or duplicate warning");
                status=Live(now);tick();
                status.connected=false;status.connectionFailure="debug-unavailable";status.disconnectedSince=now-90000;tick();
                status.connectionFailure="main-not-ready";tick();
                status.connectionFailure="connection-failed";tick();
                status=Live(now);status.state.locked=true;tick();
                status=Live(now);status.readRetryAt=now+300000;tick();
                status.manuallyPaused=true;status.connectionFailure="incompatible";tick();
                Check(messages.Count==1,"closed pet, update, retry or manual pause notified");
                status=Live(now);status.connectionFailure="app-mismatch";tick();panel.FinishBalloon(false);
                status=Live(now);tick();status.connectionFailure="app-mismatch";now+=1799999;tick();
                Check(messages.Count==2&&messages[1].Contains("连接"),"connection cooldown not applied");
                now++;tick();panel.FinishBalloon(false);
                Check(messages.Count==3,"connection still blocked at 30 minutes");
                status=Live(now);tick();status.connectionFailure="incompatible";tick();panel.FinishBalloon(false);
                Check(messages.Count==4&&messages[3].Contains("不兼容"),"compatibility warning missing");
                status=Live(now);tick();
                status.fault="private diagnostic";status.paused=true;status.recovering=true;
                var journal=new Journal {id="one",action=new Plan {kind="claim-pair"},before=Tests.State()};
                store.Write("pending.json",journal);tick();
                Check(messages.Count==4,"normal verification warned");
                status.recovering=false;status.recoveryStage="verification-timeout";tick();panel.FinishBalloon(false);tick();
                status.recovering=true;tick();status.recovering=false;tick();
                Check(messages.Count==5&&messages[4].Contains("宝箱")&&!messages[4].Contains("private"),"manual review duplicated or exposed fault");
            }
            using(var panel=new Panel(store,true)) {
                panel.InitializeTray();panel.BalloonSink=sink;panel.ReadClock=()=>now;panel.ReadStatus=()=>status;
                panel.RefreshWithAlerts();
                Check(messages.Count==5,"restart repeated same pending operation");
                Action<string> pending=kind=>{
                    store.Write("pending.json",new Journal {id=Guid.NewGuid().ToString(),action=new Plan {kind=kind},before=Tests.State()});
                    panel.RefreshWithAlerts();panel.FinishBalloon(false);
                };
                status.recoveryStage="receipt-missing";pending("boost");pending("claim");
                status.recoveryStage="synthesis-receipt";pending(SynthesisPlan.Upgrade);
                status.recovering=true;status.state.accountKey="other-account";pending("claim");
                Check(messages.Count==9&&messages[5].Contains("补充")&&messages[6].Contains("宝箱")&&messages[7].Contains("合成")&&
                    messages[8].Contains("原账号")&&!messages[8].Contains("other-account"),"operation types or mismatch warning");
                store.ClearPending();status=Live(now);panel.RefreshWithAlerts();
                status.running=false;status.stoppedWithoutClose=true;status.fault="old";panel.RefreshWithAlerts();
                Check(messages.Count==9,"intentional disconnect warned");
                status=Live(now);panel.RefreshWithAlerts();status.running=false;status.pid=999999;status.fault="failure";
                panel.RefreshWithAlerts();
                Check(messages.Count==9,"unobserved worker session warned");
                Toggle(panel,false);
            }
            using(var panel=new Panel(store,true)) {
                panel.InitializeTray();panel.BalloonSink=sink;
                Check(panel.E<CheckBox>("AlertCheckBox").IsChecked==false,"global off setting lost");
                status=Live(RuntimeStore.Now);status.connectionFailure="incompatible";panel.ReadStatus=()=>status;
                panel.RefreshWithAlerts();
                Check(messages.Count==9,"disabled alert was shown");
                Toggle(panel,true);
                panel.ForegroundOverride=()=>true;
                panel.RefreshWithAlerts();
                panel.ForegroundOverride=()=>false;
                panel.RefreshWithAlerts();
                Check(messages.Count==9,"foreground overview produced a duplicate notification after hiding");
                status=Live(RuntimeStore.Now);panel.RefreshWithAlerts();
                status.connectionFailure="incompatible";panel.RefreshWithAlerts();
                Check(messages.Count==10,"new warning after successful recovery suppressed");
                panel.FinishBalloon(false);
                status=Live(RuntimeStore.Now);panel.RefreshWithAlerts();
                status.paused=true;status.fault="private fault";status.at=DateTimeOffset.UtcNow.AddMinutes(-2).ToString("o");
                panel.RefreshWithAlerts();
                Check(messages.Count==10,"stale fault produced a notification");
            }
            StartupAndExit(root,pet);
            QueuedNews(root);
            TwoInstances(root,pet);
            return checks;
        }

        static void StartupAndExit(string root,string pet) {
            var install=new RuntimeStore(Path.Combine(root,"alert-start"));
            Platform.SavePath(install,pet);
            install.Write("preferences.json",new Preference {autoRun=true});
            var messages=new List<string>();
            using(var panel=new Panel(install,true,true)) {
                panel.InitializeTray();panel.BalloonSink=(title,body)=>messages.Add(body);
                panel.DispatchOverride=action=>{throw new InvalidOperationException("private path");};
                panel.AutoRunOnOpen().GetAwaiter().GetResult();panel.RefreshWithAlerts();panel.FinishBalloon(false);
                Check(messages.Count==1&&messages[0].Contains("自动运行")&&!messages[0].Contains("private")&&!panel.Window.IsVisible,
                    "silent automatic failure warning missing");
                using(WorkerOwnership.Acquire(install)) {
                    var status=Live(RuntimeStore.Now);status.identity=RuntimeIdentity.Create(install,"worker");
                    install.Write("status.json",status);panel.RefreshWithAlerts();
                }
                panel.RefreshWithAlerts();panel.FinishBalloon(false);panel.RefreshWithAlerts();
                Check(messages.Count==2&&messages[1].Contains("意外"),"unexpected exit not detected exactly once");
            }
        }

        static void QueuedNews(string root) {
            var store=new RuntimeStore(Path.Combine(root,"queued-news"));
            var news=new AnnouncementFeed {active=new[]{new Announcement {id="delayed",zh=new AnnouncementText {title="维护",body="详情"}}}};
            int sent=0;
            using(var panel=new Panel(store,true)) {
                panel.InitializeTray();
                panel.BalloonSink=(title,body)=>{if(title=="维护")sent++;};
                var status=Live(RuntimeStore.Now);status.connectionFailure="incompatible";
                panel.ReadStatus=()=>status;panel.RefreshWithAlerts();
                panel.AnnouncementCheck=token=>Task.FromResult(news);
                panel.CheckAnnouncements().GetAwaiter().GetResult();
                var cached=store.Read<AnnouncementState>(Announcements.StateFile);
                Check(sent==0&&cached.active.Length==1&&cached.notified.Length==0,"queued news was marked as sent before delivery");
            }
            using(var panel=new Panel(store,true)) {
                panel.InitializeTray();panel.BalloonSink=(title,body)=>{if(title=="维护")sent++;};
                panel.AnnouncementCheck=token=>{throw new IOException("offline");};
                panel.CheckAnnouncements().GetAwaiter().GetResult();
                Check(sent==1&&store.Read<AnnouncementState>(Announcements.StateFile).notified.Length==1,"offline restart lost queued news");
            }
            using(var panel=new Panel(store,true)) {
                long now=RuntimeStore.Now;panel.ReadClock=()=>now;
                panel.InitializeTray();panel.BalloonSink=(title,body)=>sent++;
                panel.AnnouncementCheck=token=>Task.FromResult(news);
                panel.CheckAnnouncements().GetAwaiter().GetResult();
                Check(sent==1,"delivered news repeated on restart");
                news.active[0].id="retry";now+=21600000;
                panel.BalloonSink=(title,body)=>{throw new InvalidOperationException("failed to submit");};
                panel.CheckAnnouncements().GetAwaiter().GetResult();
                Check(store.Read<AnnouncementState>(Announcements.StateFile).notified.Length==1,"failed send consumed announcement");
                now+=21600000;panel.BalloonSink=(title,body)=>sent++;
                panel.CheckAnnouncements().GetAwaiter().GetResult();
                Check(sent==2,"failed news did not retry");
                news.active[0].id="read-while-queued";now+=21600000;
                panel.CheckAnnouncements().GetAwaiter().GetResult();
                panel.E<Button>("ReadAnnouncements").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                panel.FinishBalloon(false);
                Check(sent==2,"already read queued news appeared after dismissal");
            }
        }

        static void TwoInstances(string root,string pet) {
            var install=new RuntimeStore(Path.Combine(root,"alert-dual"));
            Platform.SavePath(install,pet);
            var other=Path.Combine(install.Root,"other","WuwaTappo.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(other));File.Copy(pet,other);
            var second=Instances.Add(install,other,"小蓝");
            Instances.Rename(install,install,"小红");
            var messages=new List<string>();
            using(WorkerOwnership.Acquire(install))
            using(WorkerOwnership.Acquire(second))
            using(var panel=new Panel(install,true,true)) {
                panel.InitializeTray();panel.BalloonSink=(title,body)=>messages.Add(title+" "+body);
                var status=Live(RuntimeStore.Now);status.connectionFailure="incompatible";
                status.identity=RuntimeIdentity.Create(install,"worker");install.Write("status.json",status);
                var pending=Live(RuntimeStore.Now);pending.fault="pending";pending.paused=true;
                pending.identity=RuntimeIdentity.Create(second,"worker");
                second.Write("pending.json",new Journal {id="other",action=new Plan {kind="boost"}});
                second.Write("status.json",pending);
                panel.RefreshWithAlerts();
                Check(messages.Count==1&&messages[0].Contains("小红")&&messages[0].Contains("小蓝"),"dual alert was not merged");
                panel.AnnouncementCheck=token=>Task.FromResult(new AnnouncementFeed {active=new[]{
                    new Announcement {id="queued",zh=new AnnouncementText {title="维护",body="详情"}}}});
                panel.CheckAnnouncements().GetAwaiter().GetResult();
                Check(messages.Count==1,"announcement displaced active worker warning");
                panel.FinishBalloon(true);
                Check(panel.Window.IsVisible&&(string)panel.E<ListBox>("Navigation").SelectedValue=="Overview"&&
                    panel.E<TextBlock>("AppPathText").Text==other&&messages.Count==2&&messages[1].Contains("维护"),
                    "combined click missed pending pet or lost queued announcement");
                panel.FinishBalloon(true);
                Check(panel.E<ListBoxItem>("GlobalSettingsNav").IsSelected&&second.Exists("pending.json")&&!second.Exists("control.json"),
                    "announcement click misrouted or alert dispatched a command");
                panel.SelectInstance("");
                install.Write("lock.json",status);
                second.Write("pending.json",new Journal {id="next",action=new Plan {kind="claim"}});
                panel.RefreshWithAlerts();
                var pause=panel.Act("pause");
                var command=install.Read<Command>("control.json");
                Check(messages.Count==3&&!pause.IsCompleted&&command.action=="pause","missing alert or pause fixture");
                panel.FinishBalloon(true);
                Check(panel.E<TextBlock>("AppPathText").Text==pet&&panel.E<ListBoxItem>("GlobalSettingsNav").IsSelected,
                    "busy click opened the wrong overview");
                status.commandId=command.id;status.manuallyPaused=status.paused=true;
                status.at=DateTimeOffset.UtcNow.AddSeconds(1).ToString("o");install.Write("status.json",status);
                UiWait.Until(()=>pause.IsCompleted,4,"isolated pause did not finish");
                pause.GetAwaiter().GetResult();
                UiWait.Until(()=>panel.E<TextBlock>("AppPathText").Text==other,2,"deferred notification did not open the target");
                Check((string)panel.E<ListBox>("Navigation").SelectedValue=="Overview"&&
                    second.Read<Journal>("pending.json").id=="next"&&!second.Exists("control.json"),"deferred click changed worker state");
            }
        }
    }
}
