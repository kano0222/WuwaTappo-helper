using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Forms=System.Windows.Forms;

namespace Tappo {
    internal sealed partial class Panel {
        const string AlertPreference="issue-notifications.json",AlertFile="notification-state.json";
        bool alertsEnabled;
        sealed class AlertState {
            public string issue,operation;
            public long lastConnection;
        }
        sealed class AlertTracker {
            internal AlertState state;
            internal bool startFailed;
            internal long? loginSince;
            internal long? absentUntil;
            internal string liveSession;
            internal static string Session(Status s) {
                return s==null?null:s.identity==null?s.pid.ToString():s.identity.session;
            }
        }
        sealed class Alert {
            internal InstanceView target;
            internal string key,message,name;
            internal bool pending;
        }

        void BindAlerts() {
            try {alertsEnabled=install.Read<bool?>(AlertPreference)??true;}
            catch(Exception) {alertsEnabled=true;}
            var toggle=E<CheckBox>("AlertCheckBox");
            toggle.IsChecked=alertsEnabled;
            toggle.Click+=(s,e)=>{
                var enabled=toggle.IsChecked==true;
                try {install.Write(AlertPreference,enabled);alertsEnabled=enabled;}
                catch(Exception) {toggle.IsChecked=alertsEnabled;SetNotice("设置未能保存，请重试。");}
            };
        }

        static void SaveAlertState(InstanceView target) {
            try {target.store.Write(AlertFile,target.alerts.state);}
            catch(System.IO.IOException) {} catch(UnauthorizedAccessException) {}
        }

        static Alert ReviewAlert(InstanceRuntime r) {
            var journal=r.Review;
            if(journal==null)return null;
            var kind=journal.action==null?null:journal.action.kind;
            var account=journal.before==null?null:journal.before.accountKey;
            var snapshot=r.status==null?null:r.status.state;
            var mismatch=!string.IsNullOrEmpty(account)&&snapshot!=null&&!string.IsNullOrEmpty(snapshot.accountKey)&&
                snapshot.accountKey!=account&&(!r.alive||snapshot.loggedIn);
            if(!mismatch&&!r.NeedsReview)return null;
            if(!mismatch&&journal.ReviewBlocked(r.status,r.alive))return null;
            var message=mismatch?"请切回原账号，继续核对未完成的操作。":
                kind=="claim"||kind=="claim-pair"?"宝箱领取结果未能确认，请打开助手核对。":
                kind=="boost"?"次数补充结果未能确认，请打开助手核对。":
                SynthesisPlan.IsPendingKind(kind)?"自动升阶合成已暂停，请核对合成结果。":"有未确认的操作，请打开助手核对。";
            return new Alert {pending=true,key=InstanceKey(journal.id??journal.at??"pending"),message=message};
        }

        Alert CurrentAlert(InstanceRuntime r,long now) {
            var tracker=r.target.alerts;
            var s=r.status;
            var session=AlertTracker.Session(s);
            if(!r.alive||s.connectionFailure!="debug-unavailable"||tracker.liveSession!=session)tracker.absentUntil=null;
            var waiting=r.alive&&s.connected==true&&s.state!=null&&!s.state.loggedIn&&!s.state.locked&&
                !s.manuallyPaused&&!s.retrying&&!s.readRetryAt.HasValue;
            if(!waiting||tracker.liveSession!=session)tracker.loginSince=null;
            if(r.alive) {
                tracker.liveSession=session;
                if(tracker.startFailed&&r.target.autoRun&&s.manuallyPaused)
                    return new Alert {key="startup",message="自动运行失败，请打开助手查看原因。"};
                tracker.startFailed=false;
            } else {
                if(tracker.startFailed&&r.target.autoRun)
                    return new Alert {key="startup",message="自动运行失败，请打开助手查看原因。"};
                if(s!=null&&(s.manuallyPaused||s.petClosed||s.stoppedWithoutClose)&&tracker.liveSession==session)return null;
                if(r.pending)return r.target.autoRun||tracker.liveSession!=null?ReviewAlert(r):null;
                if(r.target.autoRun&&r.pathUnavailable&&r.target.autoRunAttempted)
                    return new Alert {key="startup",message="自动运行失败，请打开助手查看原因。"};
                if(s!=null&&session!=null&&tracker.liveSession==session&&WorkerOwnership.Exited(r.identity)&&
                   (s.running||s.fault!=null))
                    return new Alert {key="exit",message="助手后台已意外停止，请打开助手查看。"};
                return null;
            }
            if(s.manuallyPaused||s.pauseSavePending||s.retrying)return null;
            if(r.connectionNeedsUserAction) {
                if(s.connectionFailure=="incompatible")
                    return new Alert {key="version",message="当前桌宠版本暂不兼容，请检查助手更新。"};
                return new Alert {key="connect",message="无法连接桌宠，请检查程序路径和连接权限。"};
            }
            if(s.connected!=true||s.state==null||s.state.locked)return null;
            if(waiting) {
                if(!tracker.loginSince.HasValue)tracker.loginSince=now;
                return now-tracker.loginSince.Value>=180000?new Alert {key="login",message="请在桌宠中登录，登录后将自动继续。"}:null;
            }
            if(!s.state.loggedIn)return null;
            if(r.pending)return r.NeedsReview||s.recovering?ReviewAlert(r):null;
            if(s.fault!=null&&s.paused&&!s.recovering&&!s.readRetryAt.HasValue)
                return new Alert {key="fault",message="后台已暂停，请打开助手查看原因。"};
            return null;
        }

        void CheckAlerts(List<InstanceRuntime> snapshots,Instances.ManagedEntry[] entries) {
            var now=ReadClock();
            if(balloonClick!=null&&now>=balloonUntil)FinishBalloon(false);
            if(!alertsEnabled||choosingInstance||launchingUpdate||updaterProcess!=null)return;
            var batch=new List<Alert>();
            foreach(var r in snapshots) {
                var view=r.target;
                var tracker=view.alerts;
                if(r.unknown||r.stale||r.unconfigured||view.busy) {tracker.loginSince=null;continue;}
                if(tracker.state==null) {
                    try {tracker.state=view.store.Read<AlertState>(AlertFile);}
                    catch(Exception) {}
                    if(tracker.state==null)tracker.state=new AlertState();
                }
                var state=tracker.state;
                Alert alert;
                try {alert=CurrentAlert(r,now);}
                catch(Exception) {continue;}
                if(!r.pending&&state.operation!=null) {state.operation=null;SaveAlertState(view);}
                if(alert==null) {
                    // A transient retry, reconnect or startup is not proof that an issue cleared.
                    if(state.issue!=null&&r.alive&&r.countsAsRunning&&r.status.connected==true&&
                       r.status.state!=null&&r.status.state.loggedIn&&!r.pending&&r.status.fault==null) {
                        state.issue=null;SaveAlertState(view);
                    }
                    continue;
                }
                if(alert.key==(alert.pending?state.operation:state.issue))continue;
                if(alert.key=="connect"&&state.lastConnection>0&&now>=state.lastConnection&&now-state.lastConnection<1800000)continue;
                if(alert.key=="connect"&&r.status.connectionFailure=="debug-unavailable") {
                    // A closed pet also reports debug-unavailable. Only warn for a running pet.
                    if(tracker.absentUntil>now)continue;
                    try {
                        var path=Instances.SavedPath(view.store.Root);
                        tracker.absentUntil=r.status.readRetryAt>now?r.status.readRetryAt:now+60000;
                        if(path==null||!Platform.CheckRunningApp(path))continue;
                        tracker.absentUntil=null;
                    } catch(Exception) {continue;}
                }
                alert.target=view;
                alert.name=entries.First(entry=>entry.id==(view.store.InstanceId??"")).DisplayName;
                if(view==active&&OverviewInForeground()&&!mini&&Window.WindowState!=WindowState.Minimized&&
                   (string)E<ListBox>("Navigation").SelectedValue=="Overview") {
                    RememberAlert(alert,now);
                } else batch.Add(alert);
            }
            // Re-evaluate busy alerts next tick rather than queueing obsolete worker snapshots.
            if(batch.Count==0||balloonClick!=null)return;
            var first=batch.OrderByDescending(item=>item.pending).First();
            var title=UiText.Get("Wuwa Tappo 助手")+" · "+(batch.Count==1?first.name:UiText.Get("两个桌宠需要处理"));
            var text=batch.Count==1?UiText.Get(first.message):string.Join("\n",batch.Select(a=>a.name+" · "+UiText.Get(a.message)));
            if(ShowBalloon(title,text,()=>OpenAlert(first.target)))
                foreach(var alert in batch)RememberAlert(alert,now);
        }

        static void RememberAlert(Alert alert,long now) {
            var state=alert.target.alerts.state;
            if(alert.pending)state.operation=alert.key;
            else state.issue=alert.key;
            if(alert.key=="connect")state.lastConnection=now;
            SaveAlertState(alert.target);
        }

        internal Func<bool> ForegroundOverride;
        bool OverviewInForeground() {return ForegroundOverride==null?Window.IsActive:ForegroundOverride();}

        InstanceView pendingAlertTarget;
        void OpenAlert(InstanceView target) {
            pendingAlertTarget=target;
            TryOpenAlert();
        }

        void TryOpenAlert() {
            var target=pendingAlertTarget;
            if(target==null||commandDepth!=0||choosingInstance)return;
            pendingAlertTarget=null;
            if(disposed||AllowExit||exiting||!views.Values.Contains(target))return;
            if(managed)SelectInstance(target.store.InstanceId??"");
            if(active!=target)return;
            if(mini)ToggleView();
            E<ListBox>("Navigation").SelectedValue="Overview";
            Show();
        }

        // NotifyIcon has a single click event shared by all balloon types.
        Action balloonClick;
        long balloonUntil;
        internal Action<string,string> BalloonSink;
        bool ShowBalloon(string title,string text,Action click) {
            balloonClick=click;
            balloonUntil=ReadClock()+60000;
            try {
                if(BalloonSink!=null)BalloonSink(title,text);
                else {
                    tray.BalloonTipTitle=title;
                    tray.BalloonTipText=text;
                    tray.BalloonTipIcon=Forms.ToolTipIcon.None;
                    tray.ShowBalloonTip(5000);
                }
                return true;
            } catch(Exception) {balloonClick=null;return false;}
        }
        internal void FinishBalloon(bool clicked) {
            var click=balloonClick;
            balloonClick=null;
            if(disposed||AllowExit)return;
            if(clicked&&click!=null)click();
            if(announcementWaiting)NotifyAnnouncements();
        }
    }
}
