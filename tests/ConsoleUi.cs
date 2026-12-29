using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Threading;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Tappo {
    internal static class UiWait {
        // Let WPF process callbacks while waiting for an observable change on the UI thread.
        internal static void Until(Func<bool> ready,int seconds,string failure) {
            if(ready())return;
            var frame=new DispatcherFrame();
            var elapsed=Stopwatch.StartNew();
            var timer=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(10)};
            timer.Tick+=(s,e)=>{if(ready()||elapsed.Elapsed.TotalSeconds>=seconds)frame.Continue=false;};
            timer.Start();
            try {Dispatcher.PushFrame(frame);}
            finally {timer.Stop();}
            if(!ready())throw new TimeoutException(failure);
        }
    }

    // Isolated production-XAML fixtures: no timer, tray, worker, discovery or real startup writes.
    internal static class ConsoleUiChecks {
        [DllImport("user32.dll",EntryPoint="SendMessageW")]
        static extern IntPtr SendMessage(IntPtr window,int message,IntPtr wParam,IntPtr lParam);
        static int checks;
        static void Check(bool pass,string message) {checks++;if(!pass)throw new Exception(message);}
        static readonly DependencyPropertyKey ActiveWindowKey=(DependencyPropertyKey)typeof(Window).GetField("IsActivePropertyKey",
            System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic).GetValue(null);
        public static int Run() {
            checks=0;
            var root=Path.Combine(Path.GetTempPath(),"tappo-console-ui-"+Guid.NewGuid().ToString("N"));
            var output=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"console-previews");Directory.CreateDirectory(output);
            try {
                var store=new RuntimeStore(root);var now=RuntimeStore.Now;
                checks+=WindowLayoutChecks.Run(Path.Combine(root,"window-layout"));
                ManagedRegions(Path.Combine(root,"managed-regions"),output);
                HarvestPagination(Path.Combine(root,"harvest-pagination"),output);
                RecentActivityLimit(new RuntimeStore(Path.Combine(root,"recent-limit")));
                QueryActivity(new RuntimeStore(Path.Combine(root,"query-activity")));
                var context=System.Threading.SynchronizationContext.Current;
                try {
                    System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
                    Export(Path.Combine(root,"export"));
                    PendingArt(Path.Combine(root,"pending-art"),output);
                    Appearance(Path.Combine(root,"appearance"),output);
                    WindowHover(new RuntimeStore(Path.Combine(root,"window-hover")),output);
                } finally {System.Threading.SynchronizationContext.SetSynchronizationContext(context);}
                // Maximizing saves the restored bounds, which depend on the monitor work area.
                ResizeBorders(new RuntimeStore(Path.Combine(root,"resize-borders")),output);
                PendingOverview(Path.Combine(root,"pending-overview"),output);
                PendingOverview(Path.Combine(root,"pending-96dpi"),output,true);
                CenterViewToggle(new RuntimeStore(Path.Combine(root,"center-view")));
                ViewModes(Path.Combine(root,"view"),output);
                using(var panel=new Panel(store,preview:true)) {
                    Check(panel.Window.Width==960&&panel.Window.Height==780,"default console does not use the ten-row layout");
                    panel.FitToWorkArea(1080);Check(panel.Window.Height==780,"startup overrides the default height");
                    panel.Window.Height=880;panel.FitToWorkArea(860);Check(panel.Window.Height==820,"startup does not fit a smaller work area");
                    panel.FitToWorkArea(600);Check(panel.Window.Height==724,"startup shrinks below the minimum height");
                    panel.Window.Height=640;
                    Check(panel.Window.FindName("ModeSelector")==null&&panel.E<ComboBox>("ClickerRate").Text=="100","new console shows a mode selector or loses its default speed");
                    var humanStore=new RuntimeStore(Path.Combine(root,"legacy-human"));
                    humanStore.Write("preferences.json",new Preference {mode="human",clickerRate=1000});
                    using(var oldPanel=new Panel(humanStore,preview:true))
                        Check(oldPanel.E<ComboBox>("ClickerRate").Text=="1","legacy human mode inherited a fast speed");
                    panel.ReadClock=()=>now;panel.DispatchOverride=action=>{throw new Exception("Fixture dispatched automation");};
                    Status status=null;panel.ReadStatus=()=>status;panel.Refresh();
                    Check(panel.E<TextBlock>("AvailableValue").Text=="—"&&panel.E<TextBlock>("ClaimsValue").Text=="—","missing data rendered as zero");
                    Check(panel.E<TextBlock>("TotalValue").Text=="0"&&panel.E<TextBlock>("LeftTime").Text=="--:--"&&panel.E<TextBlock>("RightTime").Text=="--:--"&&panel.E<TextBlock>("SnapshotLabel").Text=="启动后同步","initial placeholders disagree");
                    Check(panel.E<TextBlock>("CountCaption").Text==""&&panel.E<StackPanel>("ActivityEmpty").Visibility==Visibility.Visible&&Tests.ActivitySummary(panel)=="","count hint or empty activity state is incorrect");
                    Check(panel.E<Button>("FeedbackButton").ToolTip==null&&panel.E<Button>("MinimizeButton").ToolTip==null&&panel.E<Button>("CloseButton").ToolTip==null&&panel.E<TextBlock>("TotalValue").ToolTip==null,"removed tooltips remain");
                    Check(panel.E<TextBlock>("AvailableValue").ToolTip==null&&panel.Window.FindName("LeftHint")==null&&panel.Window.FindName("RightHint")==null,"empty count or chest repeats visible state in a tooltip");
                    panel.SetPath(@"C:\Very long installation directory\Another long directory\WuwaTappo\WuwaTappo.exe");
                    Check(panel.E<Button>("BrowseAppButton").ToolTip.ToString()==panel.E<TextBlock>("AppPathText").Text,"path tooltip does not show the full path");
                    Check(ToolTipService.GetIsEnabled(panel.E<Button>("BrowseAppButton")),"path tooltip is disabled");
                    PathToolTip(panel);
                    Render(panel,output,"idle");
                    var normalHeight=panel.E<Border>("StatusArea").ActualHeight;
                    ScrollContent(panel,output);
                    foreach(var height in new[]{900,940}) {
                        panel.Render(Path.Combine(output,"empty-centered-"+height+".png"),1000,height);
                        var body=panel.E<Grid>("ActivityBody");var empty=panel.E<StackPanel>("ActivityEmpty");var point=empty.TranslatePoint(new Point(),body);
                        Check(body.ActualHeight>empty.ActualHeight&&point.Y>=0,"empty activity is not centered in the visible body");
                    }
                    RunButtonStates(panel,output,"start");
                    panel.Render(Path.Combine(output,"idle-width-880.png"),880,940);
                    string command=null;panel.DispatchOverride=action=>command=action;
                    panel.E<Button>("StartButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(command=="start","initial run button did not start the background");
                    var state=Tests.State();state.available=0;state.cumulative=0;state.left=now+600000;state.right=now+900000;
                    status=new Status {running=true,pid=Process.GetCurrentProcess().Id,at=DateTimeOffset.FromUnixTimeMilliseconds(now).ToString("o"),mode="brute",connected=true,state=state,
                        chestTimes=new ChestTimes {updatedAt=now,left=state.left,right=state.right}};
                    panel.Refresh();
                    Check(panel.E<TextBlock>("AvailableValue").Text=="0"&&panel.E<TextBlock>("TotalValue").Text=="0"&&panel.E<TextBlock>("ClaimsValue").Text=="0","known zero is missing");
                    Check(panel.E<Button>("StartButton").Content.ToString()=="停止运行","running button did not offer stop");
                    Check(!panel.E<Button>("BrowseAppButton").IsEnabled,"running worker allows changing its path");
                    bool pathBlocked=false;
                    try {panel.PreparePathChange(@"C:\Another pet\WuwaTappo.exe").GetAwaiter().GetResult();}catch(InvalidOperationException){pathBlocked=true;}
                    Check(pathBlocked,"path change did not reject an active worker");
                    status.paused=true;status.manuallyPaused=true;command=null;
                    panel.E<Button>("StartButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(command=="pause","a changed snapshot reversed the displayed stop action");
                    status.paused=false;status.manuallyPaused=false;
                    status.state=null;panel.Refresh();
                    Check(panel.E<TextBlock>("ClaimsValue").Text=="0"&&panel.E<TextBlock>("TotalValue").Text=="0","local history incorrectly depends on pet snapshot");
                    status.state=state;status.claimsThisRun=3;Render(panel,output,"running");
                    Check(panel.E<StackPanel>("RunDetails").Visibility==Visibility.Collapsed&&
                        panel.E<Border>("StatusArea").ActualHeight==normalHeight,"running status adds a redundant row");
                    Check(panel.E<TextBlock>("AvailableValue").ToolTip==null,"current count shows a redundant read timestamp hint");
                    status.message="等待桌宠同步点击数";panel.Refresh();
                    Check(panel.E<TextBlock>("MainMessage").Text==status.message,"click sync wait was hidden");
                    status.message="无法读取领取保护记录，稍后自动重试";panel.Refresh();
                    Check(panel.E<TextBlock>("MainMessage").Text==status.message,"guard read error was hidden");
                    status.message=null;panel.Refresh();
                    RunButtonStates(panel,output,"stop");
                    status.paused=true;status.manuallyPaused=true;Render(panel,output,"paused");command=null;
                    Check(panel.E<StackPanel>("RunDetails").Visibility==Visibility.Collapsed&&
                        panel.E<Border>("StatusArea").ActualHeight==normalHeight,"stopped status adds a redundant row");
                    panel.E<Button>("StartButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(command=="resume"&&panel.E<Button>("StartButton").Content.ToString()=="启动后台","stopped run button started another worker instead of resuming");
                    Check(panel.E<Button>("BrowseAppButton").IsEnabled,"manually stopped worker keeps the path disabled");
                    panel.DispatchOverride=action=>command=action;pathBlocked=false;
                    try {panel.PreparePathChange(@"C:\Another pet\WuwaTappo.exe").GetAwaiter().GetResult();}catch(InvalidOperationException){pathBlocked=true;}
                    Check(pathBlocked&&command=="stop-background","path change accepted an unconfirmed worker exit");
                    panel.DispatchOverride=action=>{command=action;status.running=false;};command=null;
                    panel.PreparePathChange(@"C:\Another pet\WuwaTappo.exe").GetAwaiter().GetResult();
                    Check(command=="stop-background"&&!status.running,"path change did not release the old worker without closing the pet");
                    status.running=true;panel.DispatchOverride=action=>command=action;
                    status.paused=false;status.manuallyPaused=false;
                    status.connected=false;status.disconnectedSince=now;panel.Refresh();
                    Check(panel.E<TextBlock>("AvailableValue").ToolTip==null&&panel.E<TextBlock>("ClaimsValue").Text=="3","disconnect lost session data or restored a tooltip");
                    Check(panel.E<TextBlock>("LeftTime").Text=="连接已断开"&&panel.E<Border>("LeftFill").Width==0,"disconnect shows live countdown");
                    Render(panel,output,"disconnected");
                    var controlHeight=panel.E<Border>("StatusArea").ActualHeight;
                    status.readRetryAt=now+10000;Render(panel,output,"retry");
                    Check(panel.Window.FindName("RetryButton")==null&&panel.E<Border>("StatusArea").ActualHeight==controlHeight,"retry added a row");
                    store.Write("pending.json",new {historical=true});Render(panel,output,"pending");
                    Check(!panel.E<Button>("BrowseAppButton").IsEnabled,"unconfirmed operation allows a path change");
                    Check(panel.E<Button>("ResetPendingButton").Visibility==Visibility.Collapsed&&panel.Window.FindName("RetryButton")==null&&panel.E<Border>("StatusArea").ActualHeight==controlHeight,"normal verification shows manual actions or adds a row");
                    status.paused=true;status.manuallyPaused=true;panel.Refresh();command=null;
                    panel.E<Button>("StartButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(command==null&&!panel.E<Button>("StartButton").IsEnabled,"single button bypassed pending confirmation");
                    status.fault=Worker.PendingMessage(store.Read<Journal>("pending.json"));panel.Refresh();
                    Check(panel.E<Button>("ResetPendingButton").Visibility==Visibility.Visible&&panel.E<Button>("ResetPendingButton").IsEnabled,"blocked verification lacks a manual confirmation entry");
                    var missingBoost=new Journal {action=new Plan {kind="boost",delta=100}};
                    store.Write("pending.json",missingBoost);
                    status.recoveryStage="receipt-missing";status.fault=Worker.PendingMessage(missingBoost);
                    panel.Refresh();panel.Window.UpdateLayout();
                    Check(panel.E<TextBlock>("PendingInstruction").Text.Contains("可用次数")&&
                        panel.E<TextBlock>("PendingConsequence").Text.Contains("不会重复补充")&&
                        panel.E<Button>("ResetPendingButton").IsEnabled&&panel.E<Button>("MiniResetPendingButton").IsEnabled&&
                        panel.E<Button>("ResetPendingButton").Visibility==Visibility.Visible&&
                        panel.E<Button>("MiniResetPendingButton").Visibility==Visibility.Visible&&
                        panel.E<Button>("RecheckButton").Visibility==Visibility.Collapsed&&
                        panel.E<Button>("MiniRecheckButton").Visibility==Visibility.Collapsed,
                        "missing boost receipt did not offer only manual confirmation");
                    store.Write("pending.json",new Journal {action=new Plan {kind="claim",side="left"},review=new ClaimReview {held=true}});
                    status.recoveryStage="verification-timeout";status.fault="长时间未能确认宝箱领取结果。";
                    panel.Refresh();panel.Window.UpdateLayout();
                    foreach(var name in new[]{"RecheckButton","MiniRecheckButton"}) {
                        var recheck=panel.E<Button>(name);
                        Check(recheck.Visibility==Visibility.Visible&&recheck.IsEnabled&&panel.E<TextBlock>("PendingInstruction").Text.Contains("核对超时"),"manual review unavailable");
                        command=null;recheck.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        Check(command=="recheck","wrong review command");
                    }
                    status.recovering=true;panel.Refresh();
                    Check(panel.E<Button>("RecheckButton").Visibility==Visibility.Collapsed,"automatic verification permits recheck");
                    store.Write("pending.json",new {historical=true});status.recoveryStage=null;
                    status.fault=Worker.PendingMessage(store.Read<Journal>("pending.json"));panel.Refresh();
                    Check(panel.E<TextBlock>("StatusLabel").Text=="检查中"&&
                        panel.E<Button>("ResetPendingButton").Visibility==Visibility.Collapsed&&
                        panel.E<Button>("MiniResetPendingButton").Visibility==Visibility.Collapsed&&
                        panel.E<StackPanel>("PendingGuidance").Visibility==Visibility.Collapsed&&panel.E<StackPanel>("MiniPendingGuidance").Visibility==Visibility.Collapsed,
                        "automatic recovery displayed a manual confirmation action");
                    status.recovering=false;
                    Render(panel,output,"blocked-confirmation");status.fault=null;
                    status.paused=false;status.manuallyPaused=false;
                    panel.DispatchOverride=action=>{throw new Exception("Fixture dispatched automation");};
                    store.ClearPending();status.readRetryAt=null;
                    status.connected=true;status.disconnectedSince=null;status.fault="桌宠连接未就绪，请检查桌宠状态。";status.paused=true;Render(panel,output,"fault");
                    status.running=false;panel.Refresh();
                    Check(panel.E<TextBlock>("ClaimsCaption").Text=="上次运行领取"&&panel.E<TextBlock>("ClaimsValue").Text=="3"&&panel.E<TextBlock>("AvailableValue").ToolTip==null,"stopped run lost history or restored a tooltip");
                    Render(panel,output,"stopped");status.running=true;status.fault=null;status.paused=false;
                    status.running=false;status.petClosed=true;status.connected=false;status.paused=true;status.manuallyPaused=true;
                    store.Write("status.json",status);
                    using(var reopened=new Panel(store,preview:true)) {
                        reopened.ReadClock=()=>now;reopened.Refresh();
                        Check(reopened.E<TextBlock>("StatusLabel").Text=="未运行"&&reopened.E<StackPanel>("RunDetails").Visibility==Visibility.Collapsed,"reopened panel shows redundant ready text");
                        Check(reopened.E<Button>("StartButton").IsEnabled&&reopened.E<Button>("StartButton").Content.ToString()=="启动后台"&&reopened.Window.FindName("PauseButton")==null&&reopened.Window.FindName("StopButton")==null,"stopped panel retains stale action labels");
                        Check(Tests.ActivitySummary(reopened).Contains("后台和桌宠已关闭"),"last stop result missing from activity");
                        Render(reopened,output,"reopened-after-stop");
                        status.petClosed=false;status.stoppedWithoutClose=true;store.Write("status.json",status);reopened.Refresh();
                        Check(reopened.E<StackPanel>("RunDetails").Visibility==Visibility.Collapsed&&Tests.ActivitySummary(reopened).Contains("未关闭桌宠"),"background-only stop lost its activity or repeats it in the status card");
                        store.Write("pending.json",new {historical=true});reopened.Refresh();
                        Check(reopened.E<TextBlock>("PendingInstruction").Text.Contains("上次操作尚未确认")&&reopened.E<Button>("ResetPendingButton").Visibility==Visibility.Visible,"idle pending operation hidden by ready state");
                        status.fault="桌宠尚未退出";store.Write("status.json",status);reopened.Refresh();
                        Check(reopened.E<TextBlock>("DetailMessage").Text.StartsWith(status.fault),"stop failure hidden by ready state");
                        store.ClearPending();status.fault=null;status.stoppedWithoutClose=false;status.running=true;status.pid=int.MaxValue;store.Write("status.json",status);reopened.Refresh();
                        Check(reopened.E<TextBlock>("MainMessage").Text=="后台已退出","unexpected worker exit presented as a normal stop");
                        store.Write("pending.json",new {historical=true});reopened.Refresh();
                        Check(reopened.E<TextBlock>("StatusLabel").Text=="已退出"&&reopened.E<TextBlock>("MainMessage").Visibility==Visibility.Collapsed&&
                            reopened.E<StackPanel>("PendingGuidance").Visibility==Visibility.Visible&&reopened.E<TextBlock>("PendingConsequence").Text.Contains("不会重发")&&reopened.E<Button>("ResetPendingButton").Visibility==Visibility.Visible,
                            "exited pending operation lost its status badge or verification guidance");
                        reopened.Render(Path.Combine(output,"exited-pending.png"));
                        store.ClearPending();
                    }
                    status.running=true;status.pid=Process.GetCurrentProcess().Id;status.connected=true;status.paused=false;status.manuallyPaused=false;
                    status.at=DateTimeOffset.FromUnixTimeMilliseconds(now-60000).ToString("o");panel.Refresh();
                    Check(panel.E<TextBlock>("AvailableValue").ToolTip==null&&panel.E<Border>("LeftFill").Width==0,"stale snapshot restored a tooltip or live progress");
                    status.at=DateTimeOffset.FromUnixTimeMilliseconds(now).ToString("o");
                    for(var i=0;i<6;i++)store.Log("boost-confirmed",new {delta=100+i,padding=i==5?new string('字',1800):""});
                    for(var i=0;i<20;i++)store.Log("internal-snapshot",new {padding=new string('字',1100)});
                    RuntimeStore.Append(store.FilePath("events.jsonl"),"{malformed record}\r\n");
                    panel.Refresh();
                    var activities=Tests.ActivitySummary(panel).Split('\n');
                    Check(activities.Length>=6&&activities[0].Contains("105")&&activities[2].Contains("103"),"three activities are lost behind internal logs, malformed rows or UTF-8 block boundaries");
                    CheckRecordCursor(panel.E<ItemsControl>("ActivityRecords"));
                    panel.E<Button>("RecordDetails").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    var logs=panel.E<ItemsControl>("LogEntries");
                    var navigation=panel.E<ListBox>("Navigation");
                    Check((string)navigation.SelectedValue=="ActivityPage"&&logs.Items.Count>=activities.Length,"details do not show more than the summary");
                    var logSource=logs.ItemsSource;
                    var search=panel.E<TextBox>("LogSearch");search.Text="105";
                    var filteredLogs=panel.LogList;
                    Check(filteredLogs.Items.Count==1&&((ActivityRecord)filteredLogs.Items[0]).message.Contains("105"),
                        "running log search did not match the parsed event");
                    var filteredSource=filteredLogs.ItemsSource;
                    search.Text="10";
                    Check(ReferenceEquals(filteredSource,panel.LogList.ItemsSource),"editing log search replaced its filtered source");
                    var clearLogSearch=panel.E<Button>("ClearLogSearch");
                    clearLogSearch.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(search.Text==""&&clearLogSearch.Visibility==Visibility.Collapsed&&
                        ReferenceEquals(logSource,panel.LogList.ItemsSource)&&logs.Items.Count>=activities.Length,
                        "clearing log search replaced its source or lost records");
                    navigation.SelectedValue="Overview";
                    var ledger=new ClaimHistory(store,null);
                    ledger.Record("legacy-undated");
                    panel.Refresh();
                    Check(((string)panel.E<TextBlock>("HarvestHeading").ToolTip).Contains("1 笔旧记录无明细"),
                        "legacy operation without a receipt was not disclosed");
                    var localDay=DateTimeOffset.FromUnixTimeMilliseconds(now).LocalDateTime.Date;
                    var noon=new DateTimeOffset(localDay.AddHours(12));
                    var reward=new RewardDetails {assetName="fixture",assetType="emote",rarity="rare"};
                    ledger.Record(ClaimEntry.FromReceipt("old",noon.AddDays(-8).ToUnixTimeMilliseconds(),reward),
                        ClaimEntry.FromReceipt("recent",noon.AddDays(-6).ToUnixTimeMilliseconds(),reward),
                        ClaimEntry.FromReceipt("today",noon.ToUnixTimeMilliseconds(),reward),
                        ClaimEntry.FromReceipt("today-incomplete",noon.ToUnixTimeMilliseconds(),null));
                    panel.Refresh();
                    var tabs=panel.E<TabControl>("RecordTabs");tabs.SelectedValue="HarvestPage";
                    var recentHarvest=panel.E<ItemsControl>("HarvestRecords");
                    CheckRecordCursor(recentHarvest);
                    Check(panel.E<TextBlock>("TotalValue").Text=="5"&&Rarity(panel,"Rare").Count=="3"&&
                        recentHarvest.Items.Count==4,"refresh reset legacy counts or lost a chest without reward details");
                    panel.E<Button>("RecordDetails").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    var rewardTable=panel.E<ItemsControl>("HarvestHistory");
                    var period=panel.E<ComboBox>("RewardPeriod");
                    Check((string)navigation.SelectedValue=="HarvestPage"&&rewardTable.Items.Count==3&&
                        ((Panel.HarvestRow)rewardTable.Items[0]).Source=="宝箱"&&Rarity(panel,"Rare").Actual=="占比 100%"&&
                        Rarity(panel,"Uncommon").Actual=="占比 0%"&&
                        Rarity(panel,"Rare").Expected=="概率 0.49%","harvest navigation or chest rarity failed");
                    period.SelectedIndex=1;Check(rewardTable.Items.Count==1,"today's reward filter failed");
                    period.SelectedIndex=2;Check(rewardTable.Items.Count==2&&Rarity(panel,"Rare").Count=="2","seven local calendar day filter failed");
                    period.SelectedIndex=0;
                    var beforeRun=panel.E<TextBlock>("ClaimsValue").Text;
                    var first=ClaimEntry.FromReceipt("pair-left",noon.AddSeconds(1).ToUnixTimeMilliseconds(),
                        new RewardDetails {assetName="fixture-pair",assetType="emote"});
                    var second=ClaimEntry.FromReceipt("pair-right",noon.AddSeconds(2).ToUnixTimeMilliseconds(),null);
                    var pending=new Journal {id=first.operationId,action=new Plan {kind="claim-pair",side="left"},
                        left=new PairSlot {id=first.operationId,receivedAt=first.receivedAt,outcome="success",reward=first.reward},
                        right=new PairSlot {id=second.operationId,outcome="armed"}};
                    store.Write("pending.json",pending);panel.Refresh();
                    var left=(Panel.HarvestRow)recentHarvest.Items[0];
                    Check(left.Name=="fixture-pair"&&left.ConfirmationText=="确认中"&&recentHarvest.Items.Count==5,
                        "left receipt did not appear before right returned");
                    pending.right.outcome="success";pending.right.receivedAt=second.receivedAt;
                    store.Write("pending.json",pending);panel.Refresh();
                    var right=(Panel.HarvestRow)recentHarvest.Items[0];
                    Check(right.Name=="宝箱奖励"&&right.ConfirmationText=="确认中"&&rewardTable.Items.Count==5&&
                        ((Panel.HarvestRow)rewardTable.Items[0]).ConfirmationText=="确认中"&&
                        panel.E<TextBlock>("TotalValue").Text=="5"&&Rarity(panel,"Rare").Count=="3"&&
                        panel.E<TextBlock>("ClaimsValue").Text==beforeRun,"pending rewards guessed details or entered official statistics");
                    var pendingSource=panel.E<ComboBox>("RewardHistorySource");
                    pendingSource.SelectedIndex=2;
                    Check(panel.HarvestHistoryList.Items.Count==0&&recentHarvest.Items.Count==6&&Rarity(panel,"Rare").Count=="3",
                        "synthesis filter included pending chests or changed the overview");
                    pendingSource.SelectedIndex=1;
                    Check(panel.HarvestHistoryList.Items.Count==5&&
                        ((Panel.HarvestRow)panel.HarvestHistoryList.Items[0]).ConfirmationText=="确认中",
                        "chest filter dropped a pending receipt without reward details");
                    pendingSource.SelectedIndex=0;
                    navigation.SelectedValue="Overview";
                    Render(panel,output,"harvest-receipts-pending");
                    ledger.Record(ClaimEntry.FromReceipt(first.operationId,first.receivedAt,reward),second);
                    // Simulate a refresh after the durable write but before the worker clears the journal.
                    status.claimsThisRun+=2;
                    panel.Refresh();
                    Check(recentHarvest.Items.Count==6&&((Panel.HarvestRow)recentHarvest.Items[0]).RecentTime==right.RecentTime&&
                        ((Panel.HarvestRow)recentHarvest.Items[1]).RecentTime==left.RecentTime&&
                        ((Panel.HarvestRow)recentHarvest.Items[0]).ConfirmationText==""&&
                        ((Panel.HarvestRow)recentHarvest.Items[1]).ConfirmationText==""&&rewardTable.Items.Count==4&&
                        panel.E<TextBlock>("TotalValue").Text=="7"&&Rarity(panel,"Rare").Count=="4"&&
                        panel.E<TextBlock>("ClaimsValue").Text==status.claimsThisRun.ToString("N0"),
                        "single refresh did not promote and deduplicate recent rewards while updating official statistics");
                    store.ClearPending();
                    var legacy=ClaimEntry.FromReceipt("other-rarity",noon.ToUnixTimeMilliseconds(),
                        new RewardDetails {assetName="future-tier",assetType="emote",rarity="mythic"});
                    legacy.source=null;
                    var synthesized=ClaimEntry.FromReceipt("synthesis",noon.ToUnixTimeMilliseconds(),reward,source:"same-tier-synthesis");
                    ledger.Record(legacy,synthesized,ClaimEntry.FromReceipt("currency",noon.ToUnixTimeMilliseconds(),
                        new RewardDetails {assetName="fixture-currency",assetType="currency",rarity="rare"}));
                    panel.Refresh();
                    Check(ledger.Total==9&&rewardTable.Items.Count==7&&Rarity(panel,"Rare").Count=="4"&&
                        Rarity(panel,"Epic").Count=="0"&&rewardTable.Items.Cast<Panel.HarvestRow>().Any(row=>row.Source=="平阶合成"),
                        "synthesis, non-collectible or unknown rarity entered the chest sample");
                    var known=ledger.Read().receipts.Where(entry=>entry.reward!=null&&entry.reward.HasIdentity).Select(entry=>SynthesisPlan.CategoryIndex(entry.reward.assetType)).ToArray();
                    Check(panel.E<TextBlock>("HarvestCollectionCounts").Text==UiText.Format("已获取 · 角色 {0} · 表情 {1} · 配件 {2}",
                        known.Count(category=>category==0),known.Count(category=>category==1),known.Count(category=>category==2)),
                        "category counts omitted confirmed synthesis receipts or counted currency");
                    Render(panel,output,"harvest-receipts-confirmed");
                    tabs.SelectedIndex=0;navigation.SelectedValue="Overview";
                    store.Log("manual-paused");store.Log("manual-resumed");store.Log("paused-on-error");store.Log("stopped-on-error");panel.Refresh();
                    activities=Tests.ActivitySummary(panel).Split('\n');
                    Check(activities.Length>=4&&activities[0].Contains("异常退出")&&activities[1].Contains("异常暂停")&&activities[2].Contains("手动恢复"),"manual actions are not distinguished from abnormal stops");
                    panel.E<ComboBox>("ReserveTarget").SelectedIndex=4;panel.E<ComboBox>("ClickerRate").SelectedIndex=2;
                    Check(panel.E<StackPanel>("ActivityEmpty").Visibility==Visibility.Collapsed&&Tests.ActivitySummary(panel).Contains("补充速度已改为 1,000 次/秒")&&Tests.ActivitySummary(panel).Contains("储备目标已改为 50,000 次"),"saved parameter changes are missing from activity");
                    Render(panel,output,"clicker-activity");
                    status.readRetryAt=now+10000;Render(panel,output,"clicker-retry-activity");status.readRetryAt=null;
                    panel.Render(Path.Combine(output,"restored-default.png"));
                    var activity=panel.E<Border>("ActivityArea");
                    Check(activity.ActualHeight>=activity.DesiredSize.Height,"activity content is clipped");
                }
            } finally {Directory.Delete(root,true);}
            return checks;
        }
        static void QueryActivity(RuntimeStore store) {
            Func<string,int,string> cause=(kind,http)=>Connection.QueryFailure("query","读取服务器状态",null,kind,http);
            Check(cause("TimeoutError",0)=="服务器状态查询超时"&&cause("NetworkError",0)=="无法连接服务器"&&
                cause("Error",0)=="服务器状态查询失败"&&cause("TypeError",0)=="服务器状态查询失败"&&cause(null,0)==null,
                "ambiguous query failure misclassified");
            Check(cause("Error",401).Contains("登录")&&cause("Error",403).Contains("拒绝")&&cause("Error",429)=="请求过于频繁"&&
                cause("Error",502)=="服务器暂时不可用"&&cause("Error",404).Contains("HTTP 404"),"HTTP failure classification");
            Check(Connection.QueryFailure("verify","读取服务器状态",null,"TimeoutError",0)==null&&
                Connection.QueryFailure("query","读取桌宠状态",null,"TimeoutError",0)==null&&
                Connection.QueryFailure("query","读取服务器状态","debug-unavailable","TimeoutError",0)==null,"query presentation leaked into other retries");
            var start=DateTimeOffset.UtcNow.AddHours(-1);
            Func<int,int,string,int,string> retry=(seconds,attempt,errorType,httpStatus)=>Json.Encode(new {
                at=start.AddSeconds(seconds).ToString("o"),@event="read-query-retry",stage="query",operation="读取服务器状态",
                attempt,errorType,httpStatus,message="服务器状态查询失败"});
            var path=store.FilePath("events.jsonl");
            File.WriteAllLines(path,new[]{0,12,31,60,109,178}.Select((s,i)=>retry(s,i+1,i==1?"Error":"TimeoutError",0)));
            using(var panel=new Panel(store,preview:true)) {
                Func<ActivityRecord[]> rows=()=>panel.E<ItemsControl>("ActivityRecords").Items.Cast<ActivityRecord>().ToArray();
                var summary=rows().Single();
                Check(summary.Message=="服务器状态查询异常 · 重试 6 次"&&summary.at==start.AddSeconds(178)&&summary.Marker==Brushes.Peru,
                    "alternating query failures flooded overview or lost last failure time");
                panel.E<ComboBox>("LanguageSelect").SelectedIndex=1;
                Check(rows().Single().Message=="Server status check failed · Retry count: 6","query summary not translated");
                panel.E<ComboBox>("LanguageSelect").SelectedIndex=0;
                store.Log("read-query-recovered",new {attempts=6});panel.Refresh();
                Check(rows().Length==2&&rows()[0].Message=="状态查询已恢复","query recovery hidden");
                panel.E<ListBox>("Navigation").SelectedValue="ActivityPage";
                Check(panel.LogList.Items.Count==7,"summary replaced original query events");
                panel.E<TextBox>("LogSearch").Text="超时";
                Check(panel.LogList.Items.Count==5&&panel.LogList.Items.Cast<ActivityRecord>().All(r=>r.Level=="WARN"),"query detail search lost timeouts");
            }
            var log=new ActivityLog(path,120);
            File.WriteAllLines(path,new[]{retry(0,1,"TimeoutError",0),retry(1,2,"TimeoutError",0),retry(2,3,"Error",429),
                retry(3,4,"Error",429),retry(4,5,"Error",403),retry(5,1,"Error",403)});
            log.Refresh();
            var groups=ActivityLog.Overview(log.OverviewRows).ToArray();
            Check(groups.Length==4&&groups[0].Message=="服务器拒绝了本次查询"&&groups[0].Marker==Brushes.IndianRed&&
                groups[2].Message=="请求过于频繁 · 重试 2 次"&&groups[2].Marker==Brushes.Peru&&groups[3].Message=="服务器状态查询超时 · 重试 2 次",
                "query grouping crossed an HTTP or attempt boundary");
            var changed=retry(1,2,"InvalidOperationException",0).Replace("服务器状态查询失败","查询期间账号已变化");
            File.WriteAllLines(path,new[]{retry(0,1,"TimeoutError",0),changed,retry(2,3,"TimeoutError",0)});
            log.Refresh();
            groups=ActivityLog.Overview(log.OverviewRows).ToArray();
            Check(groups.Length==3&&groups[1].Message=="查询期间账号已变化"&&groups[1].Marker==Brushes.IndianRed&&
                log.Recent[1].Message==groups[1].Message,"account change lost between timeouts");
            Check(cause("InvalidOperationException",0)==null&&
                ActivityLog.Parse(retry(0,1,"Error",0).Replace("服务器状态查询失败","服务端状态格式异常")).Message.Contains("服务端状态格式异常"),
                "specific query reason replaced by generic error");
        }
        static void RecentActivityLimit(RuntimeStore store) {
            for(int index=0;index<35;index++)store.Log("boost-confirmed",new {delta=index});
            using(var panel=new Panel(store,preview:true)) {
                Check(panel.E<ItemsControl>("ActivityRecords").Items.Count==30,"overview did not cap recent activities");
                for(int i=0;i<33;i++)store.Log("read-query-retry",new {stage="connect",connectionFailure="debug-unavailable",message="所选桌宠尚未运行。"});
                panel.Refresh();
                var items=panel.E<ItemsControl>("ActivityRecords").Items.Cast<ActivityRecord>().ToArray();
                Check(items.Length==30&&items[0].Message=="等待桌宠启动 · 重试 33 次"&&items[0].Marker==Brushes.Peru&&
                    items[1].Module=="次数补充","consecutive reconnects hid older activity");
                store.Log("read-query-retry",new {stage="connect",message="连接失败"});
                store.Log("read-query-retry",new {stage="connect",connectionFailure="debug-unavailable",message="所选桌宠尚未运行。"});
                panel.Refresh();
                items=panel.E<ItemsControl>("ActivityRecords").Items.Cast<ActivityRecord>().ToArray();
                Check(items[0].Message=="等待桌宠启动"&&items[1].Marker==Brushes.IndianRed&&items[2].Message.Contains("33 次"),
                    "merged different retry causes");
                panel.E<ListBox>("Navigation").SelectedValue="ActivityPage";
                Check(panel.E<ItemsControl>("LogEntries").Items.Count==70,"overview cap incorrectly reduced the log page");
            }
            var time=DateTimeOffset.UtcNow.AddHours(-3);
            Func<int,string,string,string> retry=(attempt,kind,reason)=>Json.Encode(new {
                at=time.AddSeconds(attempt).ToString("o"),@event="read-query-retry",stage="connect",connectionFailure=kind,message=reason,attempt});
            Func<int,string> waiting=index=>retry(index,"main-not-ready","桌宠还未启动完成，请稍候。");
            var path=store.FilePath("events.jsonl");
            File.WriteAllLines(path,new[]{Json.Encode(new {at=time.ToString("o"),@event="started"})}
                .Concat(Enumerable.Range(1,500).Select(waiting)));
            using(var panel=new Panel(store,preview:true)) {
                Func<ActivityRecord[]> rows=()=>panel.E<ItemsControl>("ActivityRecords").Items.Cast<ActivityRecord>().ToArray();
                Check(rows().Length==2&&rows()[0].Message=="正在等待桌宠启动 · 重试 500 次"&&rows()[0].Marker==Brushes.Peru&&
                    rows()[1].Message=="后台已连接","long startup retries hid earlier events or counted only the log page");
                const string ambiguous="所选桌宠尚未运行，或无法确认唯一实例。";
                RuntimeStore.Append(path,retry(501,"debug-unavailable",ambiguous)+"\n"+retry(502,"debug-unavailable",ambiguous)+"\n");
                panel.Refresh();
                Check(rows()[0].Message.Contains("重试 2 次")&&rows()[0].Marker==Brushes.IndianRed&&rows()[1].Message.Contains("500 次"),
                    "attempt total crossed retry reasons or hid an ambiguous pet");
                panel.E<ComboBox>("LanguageSelect").SelectedIndex=1;
                Check(rows()[0].Message.Contains("uniquely identified")&&rows()[0].Message.EndsWith("Retry count: 2")&&
                    rows()[1].Message.Contains("Retry count: 500"),"retry grouping lost translation");
                panel.E<ComboBox>("LanguageSelect").SelectedIndex=0;
                Check(rows()[0].Message.Contains(ambiguous),"retry translation did not switch back");
                panel.E<ListBox>("Navigation").SelectedValue="ActivityPage";
                Check(panel.E<ItemsControl>("LogEntries").Items.Count==120,"expanded overview changed log capacity");
            }
            var log=new ActivityLog(path,120);
            File.WriteAllLines(path,Enumerable.Range(1,ActivityLog.ScanLimit+1).Select(waiting));
            log.Refresh();
            Check(ActivityLog.Overview(log.OverviewRows).Single().Message.Contains("至少重试 "+ActivityLog.ScanLimit+" 次"),
                "scan limit presented as exact retry count");
            var previousRun=new[]{waiting(50),waiting(51)};
            time=time.AddMinutes(1);
            File.WriteAllLines(path,previousRun.Concat(new[]{waiting(1),waiting(2)}));
            log.Refresh();
            var groups=ActivityLog.Overview(log.OverviewRows).ToArray();
            Check(groups.Length==2&&groups[0].Message=="正在等待桌宠启动 · 重试 2 次"&&groups[1].Message.Contains("至少重试 2 次"),
                "retry counter restart merged separate runs or hid a truncated prefix");
        }
        static void HarvestPagination(string root,string output) {
            var primary=Instances.Open(root,null);
            var id=new string('B',64);
            var other=Instances.Open(root,id);
            primary.Write("managed-instances.json",new[]{
                new Instances.ManagedEntry {id="",name="实例 1"},new Instances.ManagedEntry {id=id,name="实例 2"}});
            var noon=new DateTimeOffset(DateTime.Now.Date.AddHours(12));
            var reward=new RewardDetails {assetType="emote",assetName="fixture",rarity="rare"};
            ClaimHistory primaryLedger=null;
            foreach(var instance in new[]{primary,other}) {
                var path=Path.Combine(instance.Root,"WuwaTappo.exe");
                RuntimeStore.AtomicWrite(Path.Combine(instance.Root,"config.local.json"),new Settings {appPath=path});
                var ledger=new ClaimHistory(instance,path);
                if(instance==primary)primaryLedger=ledger;
                ledger.Record(Enumerable.Range(0,instance==primary?125:52).Select(i=>ClaimEntry.FromReceipt(
                    (instance==primary?"a":"b")+i,noon.AddDays(instance==primary&&i>=105?-8:0).AddSeconds(-i).ToUnixTimeMilliseconds(),
                    instance==primary&&(i==5||i==55||i==115)?new RewardDetails {assetType="emote",assetName="Blue Ribbon",rarity="rare"}:reward)).ToArray());
            }
            using(var panel=new Panel(primary,preview:true,managed:true)) {
                panel.ReadClock=()=>noon.ToUnixTimeMilliseconds();
                var window=panel.Window;
                var surface=panel.E<Border>("RootSurface");
                panel.E<ListBox>("Navigation").SelectedValue="HarvestPage";
                var history=panel.E<ItemsControl>("HarvestHistory");
                var rarity=panel.E<ItemsControl>("RarityStatistics");
                var period=panel.E<ComboBox>("RewardPeriod");
                var pageSize=panel.E<ComboBox>("HarvestPageSize");
                var previous=panel.E<Button>("PreviousHarvestPage");
                var next=panel.E<Button>("NextHarvestPage");
                Func<string> page=()=>panel.E<TextBlock>("HarvestPageNumber").Text;
                Func<string> first=()=>((Panel.HarvestRow)history.Items[0]).Entry.operationId;
                Action<Button> click=button=>button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var defaults=rarity.ItemsSource;
                Check(page()=="1 / 7"&&history.Items.Count==20&&
                    string.Join(",",pageSize.Items.Cast<ComboBoxItem>().Select(item=>item.Tag))=="10,20,50",
                    "page size choices or backward-compatible default are wrong");
                var recent=panel.E<ItemsControl>("HarvestRecords").Items.Cast<Panel.HarvestRow>().ToArray();
                Check(recent.Length==20&&recent.First().Entry.operationId=="a0"&&recent.Last().Entry.operationId=="a19",
                    "overview did not keep the twenty newest rewards");
                pageSize.SelectedIndex=0;
                // Measure the default layout before the system can constrain a native window to the monitor.
                Check(window.Width==960&&window.Height==780,"full window no longer requests its default size");
                panel.Render(Path.Combine(output,"harvest-default-ten.png"),960,780);
                var defaultViewport=(ScrollViewer)history.Template.FindName("HarvestHistoryViewport",history);
                var last=history.ItemContainerGenerator.ContainerFromIndex(9) as FrameworkElement;
                var visibleBottom=last==null?double.PositiveInfinity:
                    last.TranslatePoint(new Point(0,last.ActualHeight),defaultViewport).Y;
                Check(history.Items.Count==10&&visibleBottom<=defaultViewport.ViewportHeight+0.1&&
                    defaultViewport.ScrollableHeight==0&&defaultViewport.ComputedVerticalScrollBarVisibility==Visibility.Collapsed&&
                    panel.E<ColumnDefinition>("NavigationColumn").Width.Value==152&&surface.ActualWidth==960&&surface.ActualHeight==780,
                    "the default full window clipped a reward row, scrolled ten rows, or lost its full sidebar: "+visibleBottom+
                    " / "+defaultViewport.ViewportHeight+" at "+surface.ActualWidth+" × "+surface.ActualHeight+" DIP");
                var navigation=panel.E<ListBox>("Navigation");
                navigation.SelectedValue="GlobalSettingsPage";
                panel.Render(Path.Combine(output,"global-settings-default.png"),960,780);
                var settings=panel.E<StackPanel>("GlobalSettingsColumn");
                Check(settings.ActualWidth>680&&settings.ActualWidth<=720&&window.Width==960&&window.Height==780,
                    "global settings did not use a bounded wider column or resized the window");
                navigation.SelectedValue="HarvestPage";
                window.Opacity=0;window.ShowActivated=false;window.ShowInTaskbar=false;window.Show();
                pageSize.SelectedIndex=2;
                Check(page()=="1 / 3"&&history.Items.Count==50&&first()=="a0"&&Rarity(panel,"Rare").Count=="125"&&!previous.IsEnabled,
                    "history did not start with its newest page and full-range sample");
                Check(ReferenceEquals(defaults,rarity.ItemsSource),"changing the page size replaced the cached statistics");
                var statistics=rarity.ItemsSource;
                click(next);click(next);
                Check(page()=="3 / 3"&&history.Items.Count==25&&first()=="a100"&&!next.IsEnabled&&ReferenceEquals(statistics,rarity.ItemsSource),
                    "last page was miscounted or changed the statistics input");
                period.SelectedIndex=1;click(next);window.UpdateLayout();
                Check(page()=="2 / 3"&&first()=="a50"&&Rarity(panel,"Rare").Count=="105","filter did not reset pagination or constrain the full sample");
                panel.SelectInstance(id);
                Check(page()=="1 / 2"&&first()=="b0"&&period.SelectedIndex==0,"second instance inherited a history page or period");
                period.SelectedIndex=2;click(next);
                panel.SelectInstance("");
                Check(page()=="2 / 3"&&first()=="a50"&&period.SelectedIndex==1,"returning to the first instance lost its filter and page");
                window.Width=760;window.Height=560;window.UpdateLayout();
                panel.Render(Path.Combine(output,"harvest-page-two.png"),760,560);
                primaryLedger.Record(ClaimEntry.FromReceipt("a-new",noon.AddSeconds(1).ToUnixTimeMilliseconds(),reward));
                panel.Refresh();
                window.Dispatcher.Invoke(new Action(()=>window.UpdateLayout()),DispatcherPriority.ApplicationIdle);
                var viewport=(ScrollViewer)history.Template.FindName("HarvestHistoryViewport",history);
                Check(page()=="2 / 3"&&history.Items.Cast<Panel.HarvestRow>().Any(row=>row.Entry.operationId=="a50")&&viewport.VerticalOffset>0&&
                    Rarity(panel,"Rare").Count=="106","new receipt jumped away from the history position or changed the sample scope");
                panel.SelectInstance(id);
                Check(page()=="2 / 2"&&first()=="b50"&&period.SelectedIndex==2,"returning to the second instance lost its independent pagination");
                panel.SelectInstance("");
                pageSize.SelectedIndex=1;
                for(int i=0;i<5;i++)click(next);
                Check(page()=="6 / 6","primary fixture did not reach the last page before size change");
                panel.SelectInstance(id);
                pageSize.SelectedIndex=2;
                Check(page()=="1 / 2"&&history.Items.Count==50&&!previous.IsEnabled&&next.IsEnabled,
                    "changing the global size did not reset the active page");
                panel.SelectInstance("");
                Check(page()=="3 / 3"&&history.Items.Count==6&&period.SelectedIndex==1&&Rarity(panel,"Rare").Count=="106",
                    "inactive instance's out-of-bounds page was not clamped or statistic scope changed");
                var theme=panel.E<ComboBox>("ThemeSelect");
                var language=panel.E<ComboBox>("LanguageSelect");
                var footer=panel.E<DockPanel>("HarvestPager");
                for(int i=0;i<3;i++) {
                    theme.SelectedIndex=i;
                    language.SelectedIndex=i%2;
                    window.UpdateLayout();
                    panel.Render(Path.Combine(output,"harvest-pager-"+i+".png"),760,560);
                    var elements=new FrameworkElement[]{pageSize,previous,panel.E<TextBlock>("HarvestPageNumber"),next};
                    Check(elements.Select(control=>control.TranslatePoint(new Point(),footer).X).SequenceEqual(
                        elements.Select(control=>control.TranslatePoint(new Point(),footer).X).OrderBy(x=>x))&&
                        elements.All(control=>control.TranslatePoint(new Point(control.ActualWidth,0),footer).X<=footer.ActualWidth+0.1)&&
                        Math.Abs(pageSize.ActualHeight-previous.ActualHeight)<0.1&&previous.ActualHeight==next.ActualHeight&&
                        previous.ToolTip==null&&next.ToolTip==null&&AutomationProperties.GetName(previous)==(i%2==0?"上一页":"Previous page"),
                        "minimum-width footer lost single-row alignment, icon sizing or accessible arrow names");
                }
                pageSize.SelectedIndex=0;
                Check(page()=="1 / 11"&&history.Items.Count==10&&first()=="a-new","ten-per-page did not reset to the newest rows");
                var search=panel.E<TextBox>("HarvestSearch");
                var clear=panel.E<Button>("ClearHarvestSearch");
                var count=panel.E<TextBlock>("HarvestRecordCount");
                var empty=panel.E<TextBlock>("HarvestHistoryEmpty");
                var hint=panel.E<TextBlock>("HarvestSearchHint");
                period.SelectedIndex=0;
                click(next);
                statistics=rarity.ItemsSource;
                var footerY=footer.TranslatePoint(new Point(),surface).Y;
                search.Text="  bLuE  ";
                history=panel.HarvestHistoryList;
                window.UpdateLayout();
                Check(page()=="1 / 1"&&history.Items.Count==3&&count.Text=="3 条记录"&&!hint.IsVisible&&clear.IsVisible&&
                    ((Panel.HarvestRow)history.Items[2]).Entry.operationId=="a115"&&ReferenceEquals(statistics,rarity.ItemsSource)&&
                    Math.Abs(footer.TranslatePoint(new Point(),surface).Y-footerY)<0.1,
                    "name search did not cover all pages, reset pagination or preserve fixed footer and statistics");
                panel.Render(Path.Combine(output,"reward-search-results.png"),760,560);
                period.SelectedIndex=1;
                Check(history.Items.Count==2&&count.Text=="2 条记录"&&Rarity(panel,"Rare").Count=="106",
                    "reward search did not combine with time filtering or changed the time-scoped statistics");
                panel.SelectInstance(id);
                history=panel.HarvestHistoryList;
                Check(search.Text==""&&first()=="b0","reward search leaked to the other instance");
                panel.SelectInstance("");
                history=panel.HarvestHistoryList;
                Check(search.Text=="  bLuE  "&&history.Items.Count==2,"returning to the instance lost its reward search");
                var searchRows=history.ItemsSource;
                var retainedMatch=history.Items[0];
                var searchStatistics=rarity.ItemsSource;
                panel.Refresh();
                Check(ReferenceEquals(searchRows,history.ItemsSource)&&ReferenceEquals(searchStatistics,rarity.ItemsSource)&&
                    ReferenceEquals(retainedMatch,history.Items[0]),"unchanged refresh replaced filtered rows or statistics");
                primaryLedger.Record(ClaimEntry.FromReceipt("blue-live",noon.AddMilliseconds(-500).ToUnixTimeMilliseconds(),
                    new RewardDetails {assetType="emote",assetName="Blue Ribbon Live",rarity="rare"}));
                panel.Refresh();
                Check(history.Items.Count==3&&first()=="blue-live"&&ReferenceEquals(retainedMatch,history.Items[1])&&
                    count.Text=="3 条记录"&&Rarity(panel,"Rare").Count=="107","new reward did not update the active search and time sample");
                search.Text="no-such-reward";
                window.UpdateLayout();
                Check(history.Items.Count==0&&empty.IsVisible&&empty.Text=="未找到匹配的奖励"&&page()=="1 / 1"&&
                    count.Text=="0 条记录"&&!previous.IsEnabled&&!next.IsEnabled,"empty search left stale rows, pager or count");
                click(clear);
                history=panel.HarvestHistoryList;
                window.UpdateLayout();
                Check(search.Text==""&&hint.IsVisible&&!clear.IsVisible&&page()=="1 / 11"&&first()=="a-new",
                    "clear did not restore the first page of the time-filtered list");
                var fullSource=history.ItemsSource;
                var firstContainer=history.ItemContainerGenerator.ContainerFromIndex(0);
                search.Text="blue";
                window.UpdateLayout();
                click(clear);
                window.UpdateLayout();
                Check(firstContainer!=null&&ReferenceEquals(panel.HarvestHistoryList.ItemsSource,fullSource)&&
                    ReferenceEquals(history.ItemContainerGenerator.ContainerFromIndex(0),firstContainer),
                    "clearing reward search rebuilt the unchanged full view");

                var source=panel.E<ComboBox>("RewardHistorySource");
                Check(source.Items.Cast<ComboBoxItem>().Select(item=>(string)item.Tag)
                    .SequenceEqual(new[]{"","chest",SynthesisPlan.Upgrade}),
                    "source options must only offer all, chest and helper-supported upgrade synthesis");
                var blueReward=new RewardDetails {assetType="emote",assetName="Blue Synthesis",rarity="rare"};
                primaryLedger.Record(
                    ClaimEntry.FromReceipt("legacy-source",noon.AddSeconds(-12).ToUnixTimeMilliseconds(),blueReward,source:null),
                    ClaimEntry.FromReceipt("upgrade-today",noon.AddSeconds(-120).ToUnixTimeMilliseconds(),blueReward,source:"upgrade-synthesis"),
                    ClaimEntry.FromReceipt("upgrade-red",noon.AddSeconds(-121).ToUnixTimeMilliseconds(),
                        new RewardDetails {assetType="emote",assetName="Red Synthesis",rarity="rare"},source:SynthesisPlan.Upgrade),
                    ClaimEntry.FromReceipt("upgrade-older",noon.AddDays(-8).ToUnixTimeMilliseconds(),blueReward,source:"upgrade-synthesis"),
                    ClaimEntry.FromReceipt("same-tier",noon.AddSeconds(-122).ToUnixTimeMilliseconds(),blueReward,source:"same-tier-synthesis"),
                    ClaimEntry.FromReceipt("unknown-source",noon.AddSeconds(-124).ToUnixTimeMilliseconds(),blueReward,source:"unrecognized"));
                panel.Refresh();
                statistics=rarity.ItemsSource;
                click(next);
                source.SelectedIndex=2;
                Func<string> sourceMatches=()=>string.Join(",",panel.HarvestHistoryList.Items.Cast<Panel.HarvestRow>().Select(row=>row.Entry.operationId));
                Check(page()=="1 / 1"&&count.Text=="2 条记录"&&sourceMatches()=="upgrade-today,upgrade-red"&&
                    ReferenceEquals(statistics,rarity.ItemsSource),
                    "source alone did not reset pagination and show both of today's upgrades");
                search.Text="blue";
                Check(page()=="1 / 1"&&count.Text=="1 条记录"&&sourceMatches()=="upgrade-today"&&ReferenceEquals(statistics,rarity.ItemsSource),
                    "source, date and name did not match across all pages or changed statistics");
                period.SelectedIndex=0;
                Check(sourceMatches()=="upgrade-today,upgrade-older","expanding the period dropped the active source filter");
                panel.SelectInstance(id);
                Check(source.SelectedIndex==0&&search.Text=="","source filter leaked to the other instance");
                panel.SelectInstance("");
                Check(source.SelectedIndex==2&&sourceMatches()=="upgrade-today,upgrade-older","returning to the instance lost its source filter");
                language.SelectedIndex=1;
                window.UpdateLayout();
                Check(sourceMatches()=="upgrade-today,upgrade-older"&&search.Text=="blue"&&
                    (string)((ComboBoxItem)source.SelectedItem).Content=="Enhance Synthesis"&&
                    ((Panel.HarvestRow)panel.HarvestHistoryList.Items[0]).Source=="Enhance Synthesis",
                    "language switch lost the source filter or left stale source labels");
                panel.Render(Path.Combine(output,"reward-search-source-en.png"),760,560);
                language.SelectedIndex=0;
                source.SelectedIndex=0;
                var allMatches=panel.HarvestHistoryList.Items.Cast<Panel.HarvestRow>().ToArray();
                Check(search.Text=="blue"&&allMatches.Length==9&&page()=="1 / 1"&&
                    allMatches.Any(row=>row.Entry.operationId=="same-tier"&&row.Source=="平阶合成")&&
                    allMatches.Any(row=>row.Entry.operationId=="unknown-source"&&row.Source=="来源未知"),
                    "all sources should keep the name search and display legacy and unknown receipts");
                source.SelectedIndex=1;
                Check(sourceMatches()=="blue-live,a5,legacy-source,a55,a115","legacy records with no source did not match Chest");
                click(clear);
                Check(source.SelectedIndex==1&&page()=="1 / 13"&&count.Text=="128 条记录",
                    "clearing the name should keep only chest rewards");
                panel.SelectInstance(id);
                source.SelectedIndex=2;
                Check(panel.HarvestHistoryList.Items.Count==0&&empty.Text=="未找到匹配的奖励"&&count.Text=="0 条记录"&&page()=="1 / 1",
                    "source filter with no matches left stale rows, count or page");
                source.SelectedIndex=0;
                Check(panel.HarvestHistoryList.Items.Count==10&&page()=="1 / 6","selecting all sources did not restore the first page");
            }
            using(var reopened=new Panel(primary,preview:true,managed:true)) {
                reopened.E<ListBox>("Navigation").SelectedValue="HarvestPage";
                Check(reopened.E<ComboBox>("HarvestPageSize").SelectedIndex==0&&reopened.E<ItemsControl>("HarvestHistory").Items.Count==10,
                    "global page size did not survive reopening");
                // Measure design sizes before a native window applies the system work-area constraints.
                reopened.E<ComboBox>("ThemeSelect").SelectedIndex=3;
                CheckHarvestSearchLayout(reopened,output,960,780,0,152,"expanded");
                CheckHarvestSearchLayout(reopened,output,760,560,1,56,"short");
                CheckHarvestSearchLayout(reopened,output,820,620,1,56,"collapsed");
            }
            var oldAppearance=AppearanceSettings.Read(primary);
            oldAppearance.harvestPageSize=100;
            primary.Write(AppearanceSettings.FileName,oldAppearance);
            using(var legacy=new Panel(primary,preview:true,managed:true)) {
                legacy.E<ListBox>("Navigation").SelectedValue="HarvestPage";
                Check(legacy.E<ComboBox>("HarvestPageSize").SelectedIndex==2&&legacy.E<ItemsControl>("HarvestHistory").Items.Count==50,
                    "legacy 100-per-page preference did not fall back to 50");
            }
        }
        static void CheckHarvestSearchLayout(Panel panel,string output,int width,int height,int locale,double sidebar,string scenario) {
            panel.E<ComboBox>("LanguageSelect").SelectedIndex=locale;
            var pageSize=panel.E<ComboBox>("HarvestPageSize");
            pageSize.SelectedIndex=0;
            panel.Render(Path.Combine(output,"reward-search-"+scenario+".png"),width,height);
            var toolbar=panel.E<Grid>("RewardHistoryToolbar");
            var title=panel.E<TextBlock>("RewardHistoryTitle");
            var frame=panel.E<Border>("HarvestSearchFrame");
            var period=panel.E<ComboBox>("RewardPeriod");
            var sourceFilter=panel.E<ComboBox>("RewardHistorySource");
            var search=panel.E<TextBox>("HarvestSearch");
            Check(panel.E<ColumnDefinition>("NavigationColumn").Width.Value==sidebar&&
                title.ActualWidth<=frame.TranslatePoint(new Point(),toolbar).X&&
                toolbar.Children.IndexOf(sourceFilter)<toolbar.Children.IndexOf(period)&&
                frame.TranslatePoint(new Point(frame.ActualWidth,0),toolbar).X<sourceFilter.TranslatePoint(new Point(),toolbar).X&&
                sourceFilter.TranslatePoint(new Point(sourceFilter.ActualWidth,0),toolbar).X<period.TranslatePoint(new Point(),toolbar).X&&
                period.TranslatePoint(new Point(period.ActualWidth,0),toolbar).X<=toolbar.ActualWidth+0.1&&
                frame.ActualHeight==period.ActualHeight&&period.ActualHeight==sourceFilter.ActualHeight&&frame.ActualWidth>period.ActualWidth&&
                AutomationProperties.GetName(search)==(locale==1?"Search rewards":"搜索奖励"),"reward filter toolbar overlaps or clips at "+width);
            Check(AutomationProperties.GetName(sourceFilter)==(locale==1?"Filter rewards by source":"筛选奖励来源"),
                "source filter accessible name was not localized");
            Check(locale!=0||sourceFilter.ActualWidth==period.ActualWidth,"Chinese source and period selectors should have equal widths");
            foreach(ComboBoxItem item in sourceFilter.Items)
                Check(!Panel.IsTextClipped(sourceFilter,(string)item.Content,sourceFilter.ActualWidth-sourceFilter.Padding.Left-sourceFilter.Padding.Right),
                    "source filter option clips at "+width+": "+item.Content);
            var history=panel.E<ItemsControl>("HarvestHistory");
            var sourceHeader=panel.E<TextBlock>("RewardSourceHeader");
            var timeHeader=panel.E<TextBlock>("RewardTimeHeader");
            var surface=panel.E<Border>("RootSurface");
            foreach(var sizeIndex in new[]{0,2}) {
                pageSize.SelectedIndex=sizeIndex;
                panel.Render(Path.Combine(output,"reward-search-alignment-"+scenario+".png"),width,height);
                var row=history.ItemContainerGenerator.ContainerFromIndex(0) as ContentPresenter;
                var source=(TextBlock)history.ItemTemplate.FindName("RewardRowSource",row);
                var time=(TextBlock)history.ItemTemplate.FindName("RewardRowTime",row);
                Check(Math.Abs(source.TranslatePoint(new Point(),surface).X-sourceHeader.TranslatePoint(new Point(),surface).X)<0.6&&
                    Math.Abs(time.TranslatePoint(new Point(),surface).X-timeHeader.TranslatePoint(new Point(),surface).X)<0.6&&
                    !Panel.IsTextClipped(time,time.Text,time.ActualWidth),"reward header misaligned or timestamp clipped at "+width);
            }
            pageSize.SelectedIndex=0;
        }
        static void ManagedRegions(string root,string output) {
            var cn=Instances.Open(root,null);
            var id=new string('A',64);
            var international=Instances.Open(root,id);
            foreach(var target in new[]{cn,international}) {
                var path=Path.Combine(root,target==cn?"cn":"global","WuwaTappo.exe");
                RuntimeStore.AtomicWrite(Path.Combine(target.Root,"config.local.json"),new Settings {appPath=path});
                if(target==cn)new ClaimHistory(target,path).Record(ClaimEntry.FromReceipt("cn-reward",RuntimeStore.Now,
                    new RewardDetails {assetName="fixture",assetType="emote",rarity="rare"}));
                target.Write("preferences.json",new Preference {mode="clicker",reserveTarget=target==cn?5000:10000});
                var snapshot=Tests.State();
                snapshot.available=target==cn?2222:4444;
                target.Write("status.json",new Status {running=true,paused=target==international,pid=Process.GetCurrentProcess().Id,
                    identity=RuntimeIdentity.Create(target,"worker"),at=DateTimeOffset.UtcNow.ToString("o"),state=snapshot});
            }
            cn.Write("managed-instances.json",new[]{new Instances.ManagedEntry {id="",name="默认"},new Instances.ManagedEntry {id=id,name="实例 2"}});
            using(var cnGuard=WorkerOwnership.Acquire(cn))
            using(var globalGuard=WorkerOwnership.Acquire(international))
            using(var panel=new Panel(cn,preview:true,managed:true))
            using(var duplicate=new Panel(international,preview:true,managed:true)) {
                Check(panel.ClaimInstance()&&!System.Threading.Tasks.Task.Run(()=>duplicate.ClaimInstance()).GetAwaiter().GetResult(),"managed regions created separate panel leases");
                Check(panel.E<System.Windows.Shapes.Ellipse>("FirstInstanceDot").Fill==System.Windows.Media.Brushes.SeaGreen&&
                    panel.E<System.Windows.Shapes.Ellipse>("SecondInstanceDot").Fill==System.Windows.Media.Brushes.Peru,
                    "region badges do not distinguish running and paused workers");
                InstanceTabRemoval(panel,output);
                var navigation=panel.E<ListBox>("Navigation");navigation.SelectedValue="SettingsPage";
                panel.SelectInstance(id);
                Check((string)navigation.SelectedValue=="SettingsPage"&&panel.E<TextBlock>("AppPathText").Text.Contains("global"),"switch changed page or used wrong path");
                Check(panel.E<ComboBox>("ReserveTarget").SelectedIndex==2,"international preference not loaded");
                var upgrade=panel.E<CheckBox>("AutoUpgradeSynthesisCheckBox");
                Check(upgrade.IsEnabled&&upgrade.IsChecked==false,"Global instance did not offer a default-off upgrade preference");
                Check(panel.E<ItemsControl>("HarvestRecords").Items.Count==0&&panel.E<TextBlock>("TotalValue").Text=="0",
                    "instance switch exposed another ledger");
                panel.E<ListBoxItem>("GlobalSettingsNav").IsSelected=true;
                Check(panel.E<Grid>("GlobalSettingsPage").Visibility==Visibility.Visible&&
                    panel.E<Grid>("SettingsPage").Visibility==Visibility.Collapsed&&
                    panel.E<StackPanel>("InstanceTabs").Visibility==Visibility.Collapsed&&panel.E<RowDefinition>("InstanceTabsRow").Height.Value==0,
                    "global settings did not hide the instance controls");
                navigation.SelectedValue="SettingsPage";
                Check(panel.E<StackPanel>("InstanceTabs").Visibility==Visibility.Visible&&panel.ReadStatus().state.available==4444,
                    "returning from global settings lost the selected instance");
                panel.SetAutoRun(true);
                panel.SelectInstance("");
                var readStatus=panel.ReadStatus;
                panel.ReadStatus=()=>null;panel.Refresh();
                Check(upgrade.IsEnabled&&upgrade.IsChecked==false&&upgrade.ToolTip==null,"offline instance could not edit its default-off upgrade preference");
                upgrade.IsChecked=true;upgrade.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));panel.Refresh();
                Check(cn.Read<Preference>("preferences.json").autoUpgradeSynthesis&&
                    upgrade.IsChecked==true&&!international.Read<Preference>("preferences.json").autoUpgradeSynthesis,
                    "offline upgrade preference did not save and reload for the selected instance only");
                panel.ReadStatus=readStatus;panel.Refresh();
                Check(panel.E<ItemsControl>("HarvestRecords").Items.Count==1,"instance switch back lost reward history");
                Check(panel.E<ComboBox>("ReserveTarget").SelectedIndex==1&&!cn.Read<Preference>("preferences.json").autoRun&&international.Read<Preference>("preferences.json").autoRun,
                    "managed regions share preferences");
                panel.E<Button>("ViewModeButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                panel.E<Button>("MiniSecondInstanceTab").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(panel.E<CheckBox>("AutoRunCheckBox").IsChecked==true&&panel.E<ScrollViewer>("MiniViewport").Visibility==Visibility.Visible,"mini did not switch instance in place");
                Check(panel.ReadStatus().state.available==4444,"mini did not read the selected worker");
                var firstMini=panel.E<Button>("MiniFirstInstanceTab");
                var secondMini=panel.E<Button>("MiniSecondInstanceTab");
                Check(firstMini.Style==panel.Window.FindResource("ToolbarButton")&&secondMini.Style==firstMini.Style&&
                    ((SolidColorBrush)firstMini.Background).Color.A==0&&secondMini.Background==panel.Window.FindResource("AccentTint"),
                    "mini selection retained a pill or a stale fill");
                panel.Render(Path.Combine(output,"mini-dual-tabs.png"),(int)panel.Window.Width,(int)Math.Ceiling(panel.Window.Height));
                var disconnected=new System.Collections.Generic.List<long?>();
                panel.DispatchOverride=action=>{if(action=="disconnect")disconnected.Add(panel.ReadStatus().state.available);};
                panel.Exit().GetAwaiter().GetResult();
                Check(disconnected.Contains(2222)&&disconnected.Contains(4444),"exit did not address both active workers");
            }
        }
        static void InstanceTabRemoval(Panel panel,string output) {
            var tabs=panel.E<StackPanel>("InstanceTabs");
            var group=panel.E<Grid>("SecondInstanceGroup");
            var tab=panel.E<Button>("SecondInstanceTab");
            var remove=panel.E<Button>("RemoveSecondInstance");
            panel.Render(Path.Combine(output,"instance-tabs-idle.png"));
            var tabPosition=tab.TranslatePoint(new Point(),tabs);
            var label=panel.E<TextBlock>("SecondInstanceLabel");
            var opening=typeof(ToolTipEventArgs).GetConstructor(System.Reflection.BindingFlags.Instance|
                System.Reflection.BindingFlags.NonPublic,null,new[]{typeof(bool)},null);
            Func<bool> tooltipSuppressed=()=>{
                var args=(ToolTipEventArgs)opening.Invoke(new object[]{true});
                tab.RaiseEvent(args);
                return args.Handled;
            };
            Check(tooltipSuppressed(),"fully visible instance name still showed a tooltip");
            var maxWidth=label.MaxWidth;
            label.MaxWidth=12;
            panel.Render(Path.Combine(output,"instance-tooltip-clipped.png"));
            Check(!tooltipSuppressed()&&(string)tab.ToolTip==label.Text&&AutomationProperties.GetName(tab)==label.Text,
                "clipped instance label lost its full name or accessibility label");
            label.MaxWidth=maxWidth;
            panel.E<Border>("RootSurface").UpdateLayout();
            var labelPosition=label.TranslatePoint(new Point(),tabs);
            var tabWidth=tab.ActualWidth;
            var removePosition=remove.TranslatePoint(new Point(),tab);
            var tip=(ToolTip)remove.ToolTip;
            Check(remove.Opacity==0&&(string)tip.Content=="删除实例"&&removePosition.X>=0&&
                removePosition.X+remove.ActualWidth<=tabWidth,"remove button is visible at rest or outside its tab");
            var flags=System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic;
            var hover=(DependencyPropertyKey)typeof(UIElement).GetField("IsMouseOverPropertyKey",flags).GetValue(null);
            var wasActive=panel.Window.IsActive;
            try {
                panel.Window.SetValue(ActiveWindowKey,true);
                group.SetValue(hover,true);
                panel.Render(Path.Combine(output,"instance-tabs-hover.png"));
                Check(remove.Opacity==1&&panel.E<Button>("RemoveFirstInstance").Opacity==0&&tab.ActualWidth==tabWidth&&
                    tab.TranslatePoint(new Point(),tabs)==tabPosition&&label.TranslatePoint(new Point(),tabs)==labelPosition,
                    "hover moved the label or revealed another tab's remove button");
                remove.SetValue(hover,true);
                var iconPreview=Path.Combine(output,"instance-remove-hover.png");
                panel.Render(iconPreview);
                var surface=(Border)remove.Template.FindName("ToolbarSurface",remove);
                Check(((SolidColorBrush)surface.Background).Color.A==0&&remove.Foreground==panel.Window.FindResource("RemovalInk"),
                    "instance remove hover should only color the cross");
                AddTooltipToPreview(iconPreview,tip,remove.TranslatePoint(new Point(0,remove.ActualHeight+tip.VerticalOffset),panel.E<Border>("RootSurface")));
            } finally {remove.SetValue(hover,false);group.SetValue(hover,false);panel.Window.SetValue(ActiveWindowKey,wasActive);}
            panel.Window.ShowActivated=false;panel.Window.ShowInTaskbar=false;panel.Window.Opacity=0;
            panel.Window.Show();
            var selectedPath=panel.E<TextBlock>("AppPathText").Text;
            var prompted=false;
            panel.Window.Dispatcher.BeginInvoke(new Action(()=>{
                foreach(Window dialog in panel.Window.OwnedWindows) {
                    if(dialog.Title!="删除实例")continue;
                    prompted=panel.E<TextBlock>("AppPathText").Text==selectedPath;
                    ((Button)dialog.FindName("SecondaryButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    break;
                }
            }));
            remove.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(prompted&&panel.E<TextBlock>("AppPathText").Text==selectedPath,"remove click selected another instance or bypassed confirmation");
            panel.Window.Hide();
        }
        static void CheckRecordCursor(ItemsControl list) {
            var args=new QueryCursorEventArgs(Mouse.PrimaryDevice,0){RoutedEvent=Mouse.QueryCursorEvent};
            list.RaiseEvent(args);
            Check(args.Cursor==Cursors.Arrow,"non-interactive record area inherited a tab's hand cursor");
        }
        static void AddTooltipToPreview(string file,ToolTip tip,Point position) {
            var frame=new BitmapImage();
            using(var stream=File.OpenRead(file)) {
                frame.BeginInit();frame.CacheOption=BitmapCacheOption.OnLoad;frame.StreamSource=stream;frame.EndInit();
            }
            tip.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
            var bounds=new Rect(position,tip.DesiredSize);
            tip.Arrange(new Rect(new Point(),tip.DesiredSize));tip.UpdateLayout();
            var drawing=new DrawingVisual();
            using(var context=drawing.RenderOpen()) {
                context.DrawImage(frame,new Rect(0,0,frame.PixelWidth,frame.PixelHeight));
                context.DrawRectangle(new VisualBrush(tip),null,bounds);
            }
            var bitmap=new RenderTargetBitmap(frame.PixelWidth,frame.PixelHeight,96,96,PixelFormats.Pbgra32);
            bitmap.Render(drawing);
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using(var stream=File.Create(file))encoder.Save(stream);
        }
        static void ViewModes(string root,string output) {
            var store=new RuntimeStore(root);
            var other=new RuntimeStore(Path.Combine(root,"second"),"second",root);
            store.Write("preferences.json",new Preference {mode="human",reserveTarget=10000,autoRun=true});
            var preferences=RuntimeStore.ReadText(store.FilePath("preferences.json"));
            using(var panel=new Panel(store,preview:true)) {
                var button=panel.E<Button>("ViewModeButton");
                var expand=panel.E<Button>("MiniViewModeButton");
                Check(button.Visibility==Visibility.Visible&&!store.Exists("panel-mini.json"),"default view is not full or was persisted without a click");
                var window=panel.Window;
                window.Width=900;window.Height=820;
                // Before creating an HWND, even an oversized request must round-trip exactly.
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                expand.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(window.Width==900&&window.Height==820,"view toggle lost the requested full size");
                // A native window can be constrained by the desktop. Use the startup sizing path.
                panel.FitToWorkArea(SystemParameters.WorkArea.Height);
                var fullHeight=window.Height;
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                window.ShowActivated=false;window.ShowInTaskbar=false;window.Opacity=0;
                window.Show();window.UpdateLayout();
                double idleHeight=window.ActualHeight;
                Check(panel.E<Grid>("MiniToolbar").Visibility==Visibility.Visible&&window.Width<820&&idleHeight<330,"mini mode did not compact the window");
                Check(RuntimeStore.ReadText(store.FilePath("preferences.json"))==preferences,"switching views changes automation preferences");
                var viewport=panel.E<ScrollViewer>("MiniViewport");
                Check(viewport.ScrollableHeight==0&&Math.Abs(viewport.ViewportHeight-panel.E<StackPanel>("MiniSections").DesiredSize.Height)<1,
                    "idle mini content is clipped or leaves a vertical gap in the native window: "+viewport.ScrollableHeight+
                    " scroll, "+viewport.ViewportHeight+" viewport, "+panel.E<StackPanel>("MiniSections").DesiredSize.Height+" content");
                RenderMini(panel,output,"idle");
                var statusPresentation=typeof(Panel).GetMethod("PresentMiniStatus",
                    System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);
                statusPresentation.Invoke(panel,new object[]{"未运行",""," ",false,false,true,false});
                window.UpdateLayout();
                Check(panel.E<Border>("MiniAlert").Visibility==Visibility.Collapsed&&window.ActualHeight==idleHeight,
                    "an empty Mini alert retained card height or margin");
                foreach(var name in new[]{"MiniStatusLabel","MiniStartButton","MiniStatsCard","ChestArea","MiniSettingsCard","MiniViewModeButton"}) {
                    var element=panel.E<FrameworkElement>(name);
                    Check(element.Visibility==Visibility.Visible&&element.ActualHeight>0,"mini mode lost "+name);
                }
                foreach(var name in new[]{"FullToolbar","FullWorkspace","MiniAlert"})
                    Check(panel.E<FrameworkElement>(name).Visibility==Visibility.Collapsed,"mini mode still shows "+name);
                Check(panel.E<TextBlock>("LeftTime").Text=="--:--"&&panel.E<TextBlock>("RightTime").Text=="--:--","idle mini timers lack placeholders");
                Check(panel.E<TextBlock>("ClaimsCaption").Text=="本次运行领取"&&panel.E<TextBlock>("MiniClaimsValue").Text=="—","fresh mini run count lost its caption or placeholder");
                var run=panel.E<Button>("MiniStartButton");
                Check(Math.Abs(run.ActualWidth-38)<1&&Math.Abs(run.ActualHeight-34)<1&&AutomationProperties.GetName(run)=="启动后台",
                    "mini start lost its hit target or accessible name: "+run.ActualWidth+" × "+run.ActualHeight+" / "+AutomationProperties.GetName(run));
                Check(expand.ActualWidth==panel.E<Button>("MiniCloseButton").Width&&((FrameworkElement)expand.Content).Width==14,
                    "mini switch lost its common hit area or compact icon");
                Check(object.Equals(button.ToolTip,"迷你模式")&&object.Equals(expand.ToolTip,"完整模式"),"view switches do not show their target mode");
                Check(run.ToolTip==null&&AutomationProperties.GetName(run)=="启动后台","mini start lost its accessible name or shows a tooltip");
                foreach(var name in new[]{"MiniMinimizeButton","MiniCloseButton"})
                    Check(panel.E<Button>(name).ToolTip==null,"routine toolbar button has a tooltip: "+name);
                CheckTabFocus(run);
                CheckTabFocus(expand);
                CheckTabFocus(panel.E<Button>("MiniMinimizeButton"));

                string command=null;panel.DispatchOverride=action=>command=action;
                run.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(command=="start","mini start did not use the existing action");
                var target=panel.E<ComboBox>("ReserveTarget");var speed=panel.E<ComboBox>("ClickerRate");
                Check(speed.Text=="1"&&target.Text=="10,000"&&target.ActualWidth==speed.ActualWidth,"mini did not preserve the conservative migrated rate or aligned editors");
                target.SelectedIndex=3;speed.SelectedIndex=2;
                var selected=store.Read<Preference>("preferences.json");
                Check(selected.mode==Preference.UnifiedMode&&selected.reserveTarget==20000&&selected.clickerRate==1000&&selected.autoRun,"mini lost saved parameters or auto-run");
                var now=RuntimeStore.Now;panel.ReadClock=()=>now;
                var status=new Status {running=true,pid=Process.GetCurrentProcess().Id,at=DateTimeOffset.FromUnixTimeMilliseconds(now).ToString("o"),
                    connected=true,state=Tests.State(),chestTimes=new ChestTimes {updatedAt=now,left=now+600000,right=now+1200000}};
                status.state.time=now;status.state.available=267304;
                panel.ReadStatus=()=>status;panel.Refresh();
                status.state.loggedIn=false;panel.Refresh();window.UpdateLayout();
                Check(panel.E<TextBlock>("StatusLabel").Text=="等待登录"&&panel.E<TextBlock>("MiniStatusLabel").Text=="等待登录"&&
                    panel.E<TextBlock>("LeftTime").Text=="--:--"&&window.ActualHeight==idleHeight,
                    "login requirement differs between views or changes mini height");
                RenderMini(panel,output,"waiting-login");
                status.state.loggedIn=true;panel.Refresh();
                Check(panel.E<TextBlock>("LeftTime").Text=="10:00"&&panel.E<TextBlock>("RightTime").Text=="20:00","mini chest slots do not show current progress independently");
                RenderMini(panel,output,"running");
                Check(window.ActualHeight==idleHeight&&AutomationProperties.GetName(run)=="停止运行"&&panel.E<TextBlock>("MiniAvailableValue").Text=="267,304",
                    "running changed the mini layout, accessible name or available count");
                Check(run.ToolTip==null&&AutomationProperties.GetName(run)=="停止运行","mini stop lost its accessible name or shows a tooltip");
                foreach(var name in new[]{"AvailableValue","TotalValue","ClaimsValue"})
                    Check(panel.E<TextBlock>("Mini"+name).Foreground==panel.Window.FindResource(name=="AvailableValue"?"AccentInk":"Ink"),
                        "mini statistic did not use its accent or neutral foreground");
                run.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(command=="pause","mini stop did not use the existing action");
                var width=window.Width;window.Width=window.MinWidth;
                target.SelectedIndex=4;
                RenderMini(panel,output,"minimum");
                Check(viewport.ScrollableHeight==0&&speed.TranslatePoint(new Point(0,speed.ActualHeight),viewport).Y<=viewport.ViewportHeight,
                    "minimum-width mini clips the replenishment controls");
                var toolbar=panel.E<Grid>("MiniToolbar");
                var minimize=panel.E<Button>("MiniMinimizeButton");
                var minimizeCenter=minimize.TranslatePoint(new Point(minimize.ActualWidth/2,minimize.ActualHeight/2),toolbar);
                var hit=toolbar.InputHitTest(minimizeCenter) as DependencyObject;
                Check(minimize.Style==expand.Style&&minimize.ActualWidth==expand.ActualWidth&&
                    minimize.TranslatePoint(new Point(),toolbar).X==expand.TranslatePoint(new Point(expand.ActualWidth,0),toolbar).X&&
                    hit!=null&&(hit==minimize||minimize.IsAncestorOf(hit))&&panel.E<Border>("MiniTitleGrip").ActualWidth>=24,
                    "mini minimize button is misplaced or clipped at minimum width");
                foreach(var editor in new[]{target,speed}) {
                    var selectedText=new TextBlock {Text=editor.Text,FontFamily=editor.FontFamily,FontSize=editor.FontSize};
                    selectedText.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
                    Check(selectedText.DesiredSize.Width+editor.Padding.Left+editor.Padding.Right<=editor.ActualWidth,"mini setting value is clipped at minimum width");
                }
                window.Width=width;

                status.disconnectedSince=now;status.connected=false;status.connectionFailure="debug-unavailable";
                panel.Refresh();window.UpdateLayout();
                Check(window.ActualHeight==idleHeight&&panel.E<Border>("MiniAlert").Visibility==Visibility.Collapsed&&
                    panel.E<TextBlock>("MiniStatusLabel").ToolTip.ToString().Contains("正在重新连接桌宠"),"routine reconnect expands mini or loses its hint");
                status.disconnectedSince=now-61000;panel.Refresh();
                Check(panel.E<Border>("MiniAlert").Visibility==Visibility.Visible&&panel.E<TextBlock>("MiniDetailMessage").Text.Contains("请先停止运行"),
                    "mini reconnect hides actionable guidance");
                status.disconnectedSince=null;status.connected=true;status.connectionFailure=null;

                store.Write("pending.json",new Journal {action=new Plan {kind=SynthesisPlan.Upgrade}});
                status.paused=true;status.fault="当前账号与待确认操作不一致，已保留记录。";panel.Refresh();
                var confirm=panel.E<Button>("MiniResetPendingButton");
                var fullConfirm=panel.E<Button>("ResetPendingButton");
                status.recoveryStage="synthesis-receipt";status.recovering=true;panel.Refresh();
                Check(fullConfirm.Visibility==Visibility.Collapsed&&confirm.Visibility==Visibility.Collapsed,
                    "a synthesis still being verified offers manual confirmation");
                status.recovering=false;panel.Refresh();
                Check(fullConfirm.Visibility==Visibility.Visible&&fullConfirm.IsEnabled,
                    "full panel hides unconfirmable synthesis while the worker is running");
                RenderMini(panel,output,"pending");
                Check(panel.E<Border>("MiniAlert").Visibility==Visibility.Visible&&panel.E<TextBlock>("MiniDetailMessage").Text.StartsWith(status.fault)&&
                    panel.E<TextBlock>("PendingInstruction").Text.Contains("上次合成")&&panel.E<TextBlock>("MiniPendingConsequence").Text.Contains("不会重发")&&panel.E<StackPanel>("MiniPendingGuidance").IsVisible&&confirm.Visibility==Visibility.Visible&&confirm.IsEnabled,
                    "mini mode hides pending confirmation or its explanation");
                Check(confirm.TranslatePoint(new Point(0,confirm.ActualHeight),viewport).Y<=viewport.ViewportHeight,"mini confirmation is clipped in the default window");
                int prompts=0;panel.ConfirmReset=()=>{prompts++;return true;};
                confirm.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(command=="reset"&&prompts==1&&store.Exists("pending.json"),"mini confirmation bypasses the existing confirmation path");
                store.Write("pending.json",new Journal {action=new Plan {kind="claim-pair"},review=new ClaimReview {held=true}});
                status.recoveryStage="verification-timeout";status.fault="长时间未能确认宝箱领取结果。";
                RenderMini(panel,output,"verification-timeout");
                var recheck=panel.E<Button>("MiniRecheckButton");
                Check(recheck.IsVisible&&recheck.IsEnabled&&confirm.IsVisible&&
                    recheck.TranslatePoint(new Point(0,recheck.ActualHeight),viewport).Y<=viewport.ViewportHeight&&
                    confirm.TranslatePoint(new Point(confirm.ActualWidth,confirm.ActualHeight),viewport).X<=viewport.ViewportWidth,
                    "mini review actions are clipped");
                recheck.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(command=="recheck"&&prompts==1,"rechecking a pair opened the archive dialog");
                var priorState=status.state;
                foreach(var kind in new[]{"boost","claim","claim-pair"}) {
                    var pendingReview=new Journal {before=Tests.State(),action=new Plan {kind=kind},
                        review=kind=="boost"?null:new ClaimReview {held=true}};
                    store.Write("pending.json",pendingReview);
                    status.recoveryStage=kind=="boost"?"receipt-missing":"verification-timeout";
                    status.fault=Worker.PendingMessage(pendingReview);
                    status.state=Tests.State();status.state.accountKey="other";
                    panel.Refresh();window.UpdateLayout();
                    Check(!confirm.IsVisible&&!recheck.IsVisible&&fullConfirm.Visibility==Visibility.Collapsed&&
                        panel.E<Button>("RecheckButton").Visibility==Visibility.Collapsed&&
                        panel.E<TextBlock>("MainMessage").Text==Journal.ReviewAccountHint&&
                        panel.E<TextBlock>("MiniAlertMessage").IsVisible&&panel.E<TextBlock>("MiniAlertMessage").Text==Journal.ReviewAccountHint,
                        kind+" offers review or lacks guidance on a different account");
                    command=null;panel.ResetPending().GetAwaiter().GetResult();
                    Check(prompts==1&&command==null,kind+" prompted for a different account");
                    status.state=Tests.State();panel.Refresh();window.UpdateLayout();
                    Check(confirm.IsVisible&&confirm.IsEnabled&&recheck.IsVisible==(kind!="boost"),
                        kind+" review unavailable after switching back");
                    status.pauseSavePending=true;panel.Refresh();window.UpdateLayout();
                    Check(!confirm.IsVisible&&!recheck.IsVisible&&fullConfirm.Visibility==Visibility.Collapsed&&
                        panel.E<TextBlock>("MainMessage").Text==Worker.PauseSaveMessage&&
                        panel.E<TextBlock>("MiniAlertMessage").IsVisible&&panel.E<TextBlock>("MiniAlertMessage").Text==Worker.PauseSaveMessage,
                        kind+" failed to show the pending pause save");
                    status.pauseSavePending=false;
                }
                status.state=priorState;
                store.ClearPending();

                window.Hide();
                expand.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(panel.E<Grid>("FullToolbar").Visibility==Visibility.Visible&&window.Width==900&&window.Height==fullHeight&&panel.E<Grid>("FullWorkspace").Visibility==Visibility.Visible&&
                    panel.E<Border>("FullTargetHost").Child==panel.E<Grid>("TargetEditor"),
                    "returning to full mode did not restore window size and controls: expected 900x"+fullHeight+
                    ", got "+window.Width+"x"+window.Height+", work area "+SystemParameters.WorkArea);
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            using(var reopened=new Panel(store,preview:true))
            using(var separate=new Panel(other,preview:true)) {
                var button=reopened.E<Button>("MiniViewModeButton");
                Check(reopened.E<Grid>("MiniToolbar").Visibility==Visibility.Visible&&separate.E<Grid>("FullToolbar").Visibility==Visibility.Visible,"mini preference did not persist or leaked to another instance");
                var window=reopened.Window;
                window.ShowActivated=false;window.ShowInTaskbar=false;window.Opacity=0;
                window.Show();window.Hide();reopened.Show();window.UpdateLayout();
                Check(button.IsVisible,"restoring the window changed the chosen view");
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                window.UpdateLayout();
                Check(window.WindowState==WindowState.Normal&&window.ActualWidth>=820&&window.ActualHeight>=Math.Min(724,SystemParameters.WorkArea.Height),"shown mini window did not expand to full size");
            }
            using(var reopened=new Panel(store,preview:true))
                Check(reopened.E<Grid>("FullToolbar").Visibility==Visibility.Visible,"explicit return to full mode did not persist");
        }
        static void RenderMini(Panel panel,string output,string name) {
            panel.Window.UpdateLayout();
            panel.Render(Path.Combine(output,"mini-"+name+".png"),(int)Math.Ceiling(panel.Window.ActualWidth),(int)Math.Ceiling(panel.Window.ActualHeight));
        }
        static void CenterViewToggle(RuntimeStore store) {
            using(var panel=new Panel(store,preview:true)) {
                var window=panel.Window;
                window.ShowActivated=false;window.ShowInTaskbar=false;window.Opacity=0;
                panel.FitToWorkArea(SystemParameters.WorkArea.Height);
                window.Show();window.UpdateLayout();
                var shrink=panel.E<Button>("ViewModeButton");
                var expand=panel.E<Button>("MiniViewModeButton");
                CheckTabFocus(shrink);
                CheckTabFocus(panel.E<Button>("StartButton"));
                var navigation=panel.E<ListBox>("Navigation");
                CheckTabFocus((ListBoxItem)navigation.Items[0]);
                var recordTabs=panel.E<TabControl>("RecordTabs");
                CheckTabFocus((TabItem)recordTabs.Items[0]);
                CheckSharedFocus(panel.E<ItemsControl>("ActivityRecords"),window);
                recordTabs.SelectedIndex=1;window.UpdateLayout();
                CheckSharedFocus(panel.E<ItemsControl>("HarvestRecords"),window);
                recordTabs.SelectedIndex=0;
                store.Log("boost-confirmed",new {delta=1729});
                navigation.SelectedValue="ActivityPage";panel.Refresh();window.UpdateLayout();
                var logs=panel.E<ItemsControl>("LogEntries");
                CheckSharedFocus(logs,window);
                var firstRow=logs.ItemContainerGenerator.ContainerFromIndex(logs.Items.Count-1);
                var log=FindLogText(firstRow);
                Check(log.IsReadOnly&&log.Focusable&&log.Text.Contains("1729"),"log body is no longer readable or selectable");
                log.Select(0,2);
                CheckTabFocus(log);
                Check(log.SelectionLength==2,"Alt changed a log selection after mouse focus");
                navigation.SelectedValue="HarvestPage";window.UpdateLayout();
                CheckSharedFocus(panel.E<ItemsControl>("HarvestHistory"),window);
                navigation.SelectedValue="SettingsPage";
                window.UpdateLayout();
                CheckTabFocus(panel.E<Button>("BrowseAppButton"));
                navigation.SelectedValue="GlobalSettingsPage";
                window.UpdateLayout();
                CheckTabFocus(panel.E<Button>("UpdateButton"));
                navigation.SelectedValue="Overview";
                window.UpdateLayout();

                var center=window.PointToScreen(new Point(window.ActualWidth/2,window.ActualHeight/2));
                shrink.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                window.UpdateLayout();
                var compactCenter=window.PointToScreen(new Point(window.ActualWidth/2,window.ActualHeight/2));
                Check((compactCenter-center).Length<=2,"shrinking the window moves its center");
                expand.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                window.UpdateLayout();
                var restoredCenter=window.PointToScreen(new Point(window.ActualWidth/2,window.ActualHeight/2));
                Check((restoredCenter-center).Length<=2,"expanding the window moves its center");

                shrink.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                window.UpdateLayout();
                var area=System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(window).Handle).WorkingArea;
                var corner=window.PointFromScreen(new Point(area.Right,area.Bottom));
                window.Left+=corner.X-window.ActualWidth;window.Top+=corner.Y-window.ActualHeight;
                expand.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                window.UpdateLayout();
                var expandedCorner=window.PointToScreen(new Point(window.ActualWidth,window.ActualHeight));
                Check(Math.Abs(expandedCorner.X-area.Right)<=2&&Math.Abs(expandedCorner.Y-area.Bottom)<=2,
                    "expanding near the window work area edge does not stay inside it");
            }
        }
        static TextBox FindLogText(DependencyObject root) {
            if(root is TextBox)return (TextBox)root;
            if(root==null)return null;
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++) {
                var result=FindLogText(VisualTreeHelper.GetChild(root,i));
                if(result!=null)return result;
            }
            return null;
        }
        static void CheckSharedFocus(FrameworkElement element,Window window) {
            var couldFocus=element.Focusable;
            var args=new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice,0,null,element) {
                RoutedEvent=Keyboard.PreviewGotKeyboardFocusEvent
            };
            element.RaiseEvent(args);
            Check(ReferenceEquals(element.FocusVisualStyle,window.FindResource("PanelKeyboardFocusVisual"))&&
                element.Focusable==couldFocus&&!args.Handled,"a records container can fall back to WPF's dotted focus style");
        }
        static void CheckTabFocus(Control button) {
            var flags=System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic;
            var key=(DependencyPropertyKey)typeof(UIElement).GetField("IsKeyboardFocusedPropertyKey",flags).GetValue(null);
            var oldValue=button.IsKeyboardFocused;
            var ring=(Border)button.Template.FindName("TabFocusRing",button);
            var source=PresentationSource.FromVisual(button);
            Action settle=()=>button.Dispatcher.Invoke(new Action(()=>{}),System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Action<Key> press=input=>{
                var args=new KeyEventArgs(Keyboard.PrimaryDevice,source,0,input){RoutedEvent=Keyboard.PreviewKeyDownEvent};
                button.RaiseEvent(args);
                settle();
                Check(!args.Handled,"panel intercepts a keyboard key: "+input);
            };
            try {
                button.SetValue(key,true);
                button.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,0,MouseButton.Left){RoutedEvent=Mouse.PreviewMouseDownEvent});
                press(Key.LeftAlt);
                press(Key.System);
                Check(ring.Visibility==Visibility.Collapsed&&button.FocusVisualStyle==null&&button.Focusable&&button.IsTabStop,
                    "Alt reveals a button outline or focus navigation was disabled");
                press(Key.Tab);
                Check(Equals(Window.GetWindow(button).Tag,"Tab"),"the panel does not recognize the Tab key");
                Check(ring.Visibility==Visibility.Visible&&!ring.IsHitTestVisible,"Tab does not reveal the focused button or the outline blocks mouse clicks");
                button.SetValue(key,false);
                settle();
                Check(ring.Visibility==Visibility.Collapsed,"unfocused button keeps its outline");
                button.SetValue(key,true);
                press(Key.RightAlt);
                Check(ring.Visibility==Visibility.Visible,"Alt clears a focus outline requested by Tab");
                button.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,0,MouseButton.Left){RoutedEvent=Mouse.PreviewMouseDownEvent});
                settle();
                Check(ring.Visibility==Visibility.Collapsed&&Equals(button.GetValue(UIElement.IsKeyboardFocusedProperty),true),
                    "mouse input changes focus instead of clearing just the outline");
            } finally {button.SetValue(key,oldValue);}
        }
        static void Wheel(FrameworkElement source,int delta) {
            source.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice,0,delta){RoutedEvent=Mouse.MouseWheelEvent});
        }
        static void ScrollContent(Panel panel,string output) {
            var surface=panel.E<Border>("RootSurface");
            var viewport=panel.E<ScrollViewer>("MainViewport");
            var title=panel.E<Grid>("TitleGrip");
            panel.Render(Path.Combine(output,"scroll-default.png"));
            Check(viewport.ScrollableHeight==0&&viewport.VerticalOffset==0,"default overview needs scrolling");
            var parameter=panel.E<ComboBox>("ReserveTarget");
            var activity=panel.E<Border>("ActivityArea");
            var defaultActivityWidth=activity.ActualWidth;
            panel.Render(Path.Combine(output,"scroll-wide.png"),1380,800);
            var pixel=1/VisualTreeHelper.GetDpi(surface).DpiScaleX;
            var statisticsWidth=panel.E<Border>("Statistics").ActualWidth;
            Check(parameter.ActualWidth<=156+pixel&&activity.ActualWidth>defaultActivityWidth+150&&
                Math.Abs(statisticsWidth-activity.ActualWidth)<=pixel,
                "wide right cards do not share their width or input stretched: "+parameter.ActualWidth+", "+statisticsWidth+", "+activity.ActualWidth);
            panel.Render(Path.Combine(output,"scroll-minimum.png"),760,724);
            var sidebar=panel.E<Border>("Sidebar");
            var navigationMenu=panel.E<Button>("NavigationMenu");
            var settings=panel.E<ListBoxItem>("GlobalSettingsNav");
            Check(sidebar.Visibility==Visibility.Visible&&sidebar.Width==56&&(string)settings.ToolTip=="全局设置",
                "minimum layout did not retain the collapsed sidebar and its tooltip");
            foreach(ListBoxItem item in panel.E<ListBox>("Navigation").Items) {
                var background=(Border)item.Template.FindName("NavSurface",item);
                var icon=(FrameworkElement)((StackPanel)item.Content).Children[0];
                var center=sidebar.ActualWidth/2;
                var backgroundCenter=background.TranslatePoint(new Point(background.ActualWidth/2,0),sidebar).X;
                var iconCenter=icon.TranslatePoint(new Point(icon.ActualWidth/2,0),sidebar).X;
                Check(Math.Abs(backgroundCenter-center)<=pixel/2+0.01&&Math.Abs(iconCenter-backgroundCenter)<=pixel/2+0.01,
                    "collapsed navigation background or icon was not horizontally centered: "+item.Tag);
            }
            navigationMenu.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(panel.E<Image>("LilyCluster").Visibility==Visibility.Visible&&panel.E<Image>("LilySingle").Visibility==Visibility.Collapsed,
                "expanded navigation did not switch to the lily cluster");
            Check(settings.ToolTip==null&&sidebar.Width==152,"minimum layout cannot open the full sidebar");
            navigationMenu.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(panel.E<Image>("LilyCluster").Visibility==Visibility.Collapsed&&panel.E<Image>("LilySingle").Visibility==Visibility.Visible,
                "collapsed navigation did not switch to the single lily");
            Check(sidebar.Width==56,"minimum layout cannot collapse the sidebar manually");
            navigationMenu.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var navigation=panel.E<ListBox>("Navigation");
            settings.IsSelected=true;
            Check(sidebar.Visibility==Visibility.Visible&&sidebar.Width==56&&panel.E<Grid>("GlobalSettingsPage").Visibility==Visibility.Visible,
                "selecting a page did not close the expanded sidebar overlay");
            panel.Render(Path.Combine(output,"global-settings-icons.png"),820,560);
            Check((string)panel.E<ListBoxItem>("GlobalSettingsNav").ToolTip=="全局设置","collapsed global settings icon has no label");
            var language=panel.E<ComboBox>("LanguageSelect");
            var previousLanguage=language.SelectedIndex;
            language.SelectedIndex=1;
            navigation.SelectedValue="SettingsPage";
            panel.Render(Path.Combine(output,"settings-minimum-en.png"),760,724);
            var description=panel.E<TextBlock>("AutoUpgradeSynthesisDescription");
            Check(description.ActualWidth>450&&!Panel.IsTextClipped(description),
                "pet settings collapsed after changing language at the minimum width");
            language.SelectedIndex=previousLanguage;
            panel.Render(Path.Combine(output,"scroll-short.png"),720,430);
            navigation.SelectedValue="Overview";surface.UpdateLayout();
            double titleTop=title.TranslatePoint(new Point(),surface).Y;
            Check(viewport.ScrollableHeight>0,"short overview has no scroll fallback");
            Wheel(viewport,-120);surface.UpdateLayout();
            Check(viewport.VerticalOffset>0&&title.TranslatePoint(new Point(),surface).Y==titleTop,"scroll fallback moved the window controls");
            panel.Render(Path.Combine(output,"scroll-restored.png"));
            Check(viewport.ScrollableHeight==0&&viewport.VerticalOffset==0,"default size did not restore the whole overview");
            navigation.SelectedValue="GlobalSettingsPage";
            var settingsScroll=panel.E<ScrollViewer>("GlobalSettingsScroll");
            var cards=panel.E<StackPanel>("GlobalSettingsColumn");
            panel.Render(Path.Combine(output,"settings-scrollbar-hidden.png"),1380,780);
            var cardsWidth=cards.ActualWidth;
            var cardsX=cards.TranslatePoint(new Point(),surface).X;
            settingsScroll.VerticalScrollBarVisibility=ScrollBarVisibility.Visible;
            try {
                panel.Render(Path.Combine(output,"settings-scrollbar-visible.png"),1380,780);
                var rail=(FrameworkElement)settingsScroll.Template.FindName("PART_VerticalScrollBar",settingsScroll);
                var right=rail.TranslatePoint(new Point(rail.ActualWidth,0),surface).X;
                Check(settingsScroll.ActualWidth>cards.ActualWidth+200&&Math.Abs(surface.ActualWidth-right-18)<=1&&
                    Math.Abs(cards.ActualWidth-cardsWidth)<=pixel&&Math.Abs(cards.TranslatePoint(new Point(),surface).X-cardsX)<=pixel,
                    "settings scrollbar did not stay at the viewport edge or moved the cards");
            } finally {
                settingsScroll.ClearValue(ScrollViewer.VerticalScrollBarVisibilityProperty);
                navigation.SelectedValue="Overview";
            }
        }
        static int HitTest(Window window,Point point) {
            const int wmNcHitTest=0x0084;
            Point screen=window.PointToScreen(point);
            int position=(ushort)Math.Round(screen.X)|((int)(ushort)Math.Round(screen.Y)<<16);
            return SendMessage(new WindowInteropHelper(window).Handle,wmNcHitTest,IntPtr.Zero,new IntPtr(position)).ToInt32();
        }
        static void PendingOverview(string root,string output,bool standardDpi=false) {
            var store=new RuntimeStore(root);
            RuntimeStore.AtomicWrite(Path.Combine(root,"config.local.json"),new Settings {appPath=@"C:\WuwaTappo\WuwaTappo.exe"});
            var journal=new Journal {id="layout",at=DateTimeOffset.UtcNow.ToString("o"),action=new Plan {kind="claim",side="left"}};
            store.Write("pending.json",journal);
            using(var panel=new Panel(store,preview:true,managed:true)) {
                if(standardDpi) {
                    VisualTreeHelper.SetRootDpi(panel.Window,new DpiScale(1,1));
                    output=Path.Combine(output,"96dpi");
                    Directory.CreateDirectory(output);
                }
                var now=RuntimeStore.Now;
                var status=new Status {running=true,connected=true,paused=true,pid=Process.GetCurrentProcess().Id,
                    at=DateTimeOffset.FromUnixTimeMilliseconds(now).ToString("o"),fault=Worker.PendingMessage(journal),
                    state=new Snapshot {time=now,loggedIn=true},chestTimes=new ChestTimes {updatedAt=now,left=now+5000,right=now+750000}};
                panel.ReadStatus=()=>status;panel.ReadClock=()=>now;
                var viewport=panel.E<ScrollViewer>("MainViewport");
                var confirm=panel.E<Button>("ResetPendingButton");
                var language=panel.E<ComboBox>("LanguageSelect");
                foreach(int index in new[]{1,0}) {
                    language.SelectedIndex=index;
                    foreach(var size in new[]{new Size(760,724),new Size(960,780),new Size(1000,860)}) {
                        panel.Render(Path.Combine(output,"pending-"+index+"-"+size.Width+".png"),(int)size.Width,(int)size.Height);
                        if(size.Width==760) {
                            var left=panel.E<Border>("FullParameters");
                            var right=panel.E<Border>("ActivityArea");
                            var bottom=left.TranslatePoint(new Point(0,left.ActualHeight),right).Y;
                            Check(Math.Abs(bottom-right.ActualHeight)<=5,"pending columns misaligned at minimum size, language "+index+", DPI "+VisualTreeHelper.GetDpi(left).PixelsPerInchY+": "+bottom+" vs "+right.ActualHeight);
                        }
                        var label=(TextBlock)((StackPanel)confirm.Content).Children[1];
                        Check(viewport.ScrollableHeight==0&&confirm.Visibility==Visibility.Visible&&
                            label.TranslatePoint(new Point(label.ActualWidth,0),confirm).X<=confirm.ActualWidth&&
                            confirm.TranslatePoint(new Point(),panel.E<StackPanel>("PendingGuidance")).Y>=panel.E<StackPanel>("PendingGuidance").ActualHeight,"pending overview clipped at "+size+" language "+index);
                    }
                }
                var instruction=panel.E<TextBlock>("PendingInstruction");
                Check(panel.E<TextBlock>("PendingContext").Text.Contains("宝箱一")&&instruction.Text.Contains("奖励是否到账")&&
                    panel.E<TextBlock>("PendingConsequence").Text.Contains("不会重复领取")&&
                    panel.E<StackPanel>("RunDetails").Visibility==Visibility.Collapsed,"claim guidance repeated the worker prompt");
                journal.action=new Plan {kind="boost",delta=100};
                store.Write("pending.json",journal);status.fault=Worker.PendingMessage(journal);panel.Refresh();
                Check(panel.E<TextBlock>("PendingContext").Text.Contains("补充 100 次")&&instruction.Text.Contains("可用次数")&&
                    panel.E<TextBlock>("PendingConsequence").Text.Contains("不会重复补充"),"refill guidance retained claim text");
                journal.action=new Plan {kind="claim-pair"};
                store.Write("pending.json",journal);status.fault="缺少原始领取证据。请核对桌宠结果，再确认并继续。";panel.Refresh();
                Check(panel.E<TextBlock>("PendingContext").Text.Contains("双箱领取")&&instruction.Text.Contains("奖励是否到账")&&
                    instruction.Text.Contains("领取记录不完整")&&panel.E<TextBlock>("StatusLabel").Text=="需处理","missing receipt lost its reason or duplicated instructions");
                status.running=false;
                foreach(var kind in new[]{"claim","claim-pair","boost",SynthesisPlan.Upgrade,"same-tier-synthesis"}) {
                    journal.action=new Plan {kind=kind,side="left",delta=100};
                    store.Write("pending.json",journal);status.fault=Worker.PendingMessage(journal);panel.Refresh();
                    Check(panel.E<TextBlock>("PendingTime").Text.Contains("后台已停止"),"stopped worker hidden for "+kind);
                }
                Check(panel.E<TextBlock>("PendingContext").Text=="平阶合成结果待确认","legacy synthesis title missing");
                status.running=true;
                status.fault=new string('字',400);
                panel.Render(Path.Combine(output,"pending-long.png"),760,724);
                Check(viewport.ScrollableHeight>0,"long failure lost its scroll fallback");
            }
        }
        static void CheckResizeMinimum(Window window,double width,double height,bool contentHeight=false) {
            Check(window.MinWidth==width&&window.MinHeight==height,"incorrect panel minimum size");
            var handle=new WindowInteropHelper(window).Handle;
            var dpi=HwndSource.FromHwnd(handle).CompositionTarget.TransformToDevice;
            const int wmGetMinMaxInfo=0x0024;
            const int minTrackSizeOffset=6*sizeof(int);
            const int maxTrackHeightOffset=9*sizeof(int);
            var info=Marshal.AllocHGlobal(10*sizeof(int));
            try {
                Marshal.Copy(new int[10],0,info,10);
                SendMessage(handle,wmGetMinMaxInfo,IntPtr.Zero,info);
                var minTrackHeight=Marshal.ReadInt32(info,minTrackSizeOffset+sizeof(int));
                Check(Marshal.ReadInt32(info,minTrackSizeOffset)==Math.Ceiling(width*dpi.M11)&&
                    minTrackHeight==(contentHeight?Math.Round(window.ActualHeight*dpi.M22):Math.Ceiling(height*dpi.M22)),
                    "native window tracking ignores the WPF minimum size");
                if(contentHeight)Check(Marshal.ReadInt32(info,maxTrackHeightOffset)==minTrackHeight,
                    "mini native tracking can change the content height");
            } finally {Marshal.FreeHGlobal(info);}
        }
        static void ResizeBorders(RuntimeStore store,string output) {
            using(var panel=new Panel(store,preview:true)) {
                var window=panel.Window;
                window.ShowActivated=false;window.ShowInTaskbar=false;window.Opacity=0;
                window.Show();window.UpdateLayout();
                double width=window.ActualWidth,height=window.ActualHeight;
                var points=new[]{new Point(3,height/2),new Point(width-3,height/2),new Point(width/2,3),new Point(16,3),
                    new Point(width-16,3),new Point(width/2,height-3),new Point(16,height-3),new Point(width-16,height-3)};
                for(int i=0;i<points.Length;i++)Check(HitTest(window,points[i])==10+i,"incorrect native resize hit at "+points[i]);

                foreach(var name in new[]{"TitleGrip","ViewModeButton","CloseButton","MinimizeButton","ReserveTarget","UpdateButton"}) {
                    if(name=="UpdateButton") {
                        panel.E<ListBox>("Navigation").SelectedValue="GlobalSettingsPage";
                        window.UpdateLayout();
                    }
                    var control=panel.E<FrameworkElement>(name);
                    var center=control.TranslatePoint(new Point(control.ActualWidth/2,control.ActualHeight/2),window);
                    Check(HitTest(window,center)==1,"resize border interferes with "+name);
                }
                panel.E<ListBox>("Navigation").SelectedValue="Overview";
                window.UpdateLayout();
                Check(window.ResizeMode==ResizeMode.CanResizeWithGrip,"existing resize grip was removed");
                CheckResizeMinimum(window,760,724);
                panel.E<Button>("ViewModeButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                CheckResizeMinimum(window,390,0,contentHeight:true);
                Check(!panel.E<Button>("QuickFeedbackButton").IsVisible,"full feedback shortcut visible in Mini");
                Check(window.ResizeMode==ResizeMode.CanResize&&window.SizeToContent==SizeToContent.Height&&
                    HitTest(window,new Point(window.ActualWidth/2,window.ActualHeight-3))==1&&
                    HitTest(window,new Point(window.ActualWidth-3,window.ActualHeight/2))==11,
                    "mini can resize vertically or has lost horizontal resizing");
                panel.E<Button>("MiniViewModeButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                CheckResizeMinimum(window,760,724);
                Check(panel.E<Button>("QuickFeedbackButton").IsVisible,"feedback shortcut missing after leaving Mini");

                window.WindowState=WindowState.Maximized;window.UpdateLayout();
                Check(HitTest(window,new Point(window.ActualWidth/2,3))==1,"maximized panel exposes a resize border");
                var area=System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(window).Handle).WorkingArea;
                var top=window.PointToScreen(new Point(0,0));
                var bottom=window.PointToScreen(new Point(window.ActualWidth,window.ActualHeight));
                Check(Math.Abs(top.X-area.Left)<=2&&Math.Abs(top.Y-area.Top)<=2&&
                    Math.Abs(bottom.X-area.Right)<=2&&Math.Abs(bottom.Y-area.Bottom)<=2,
                    "maximized window exceeds the monitor work area: "+top+" / "+bottom+" expected "+area);
                panel.Render(Path.Combine(output,"maximized-work-area.png"),(int)window.ActualWidth,(int)window.ActualHeight);
            }
        }
        static void PathToolTip(Panel panel) {
            var button=panel.E<Button>("BrowseAppButton");
            var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
            // IsMouseOver reads WPF's cached flag; changing only its dependency property does not simulate hover.
            var writeFlag=typeof(UIElement).GetMethod("WriteFlag",flags);
            var hoverFlag=Enum.Parse(writeFlag.GetParameters()[0].ParameterType,"IsMouseOverCache");
            var constructor=typeof(ToolTipEventArgs).GetConstructor(flags,null,new[]{typeof(bool)},null);
            var wasHovered=button.IsMouseOver;var wasEnabled=button.IsEnabled;var path=button.ToolTip;
            try {
                foreach(var enabled in new[]{true,false}) foreach(var hovered in new[]{false,true}) {
                    button.IsEnabled=enabled;writeFlag.Invoke(button,new object[]{hoverFlag,hovered});
                    Check(button.IsMouseOver==hovered,"fixture did not establish the requested mouse state");
                    var opening=(ToolTipEventArgs)constructor.Invoke(new object[]{true});
                    button.RaiseEvent(opening);
                    Check(opening.Handled==!hovered,"path tooltip does not require mouse hover: enabled="+enabled+", hovered="+hovered);
                    Check(object.Equals(button.ToolTip,path),"tooltip filtering changed the full path");
                }
                Check(ToolTipService.GetShowOnDisabled(button),"disabled-button path hints unavailable");
            } finally {button.IsEnabled=wasEnabled;writeFlag.Invoke(button,new object[]{hoverFlag,wasHovered});}
        }
        static Panel.RarityRow Rarity(Panel panel,string label) {
            return panel.E<ItemsControl>("RarityStatistics").Items.Cast<Panel.RarityRow>().Single(row=>row.Label==label);
        }
        static void RunButtonStates(Panel panel,string output,string name) {
            var full=panel.E<Button>("StartButton");var mini=panel.E<Button>("MiniStartButton");
            Check(ReferenceEquals(full.Style,mini.Style)&&full.Width==mini.Width&&full.Height==mini.Height&&
                full.ToolTip==null&&mini.ToolTip==null&&AutomationProperties.GetName(full)==(string)full.Content,
                "shared run control has inconsistent dimensions or accessible feedback");
            var flags=System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic;
            var hoverKey=(DependencyPropertyKey)typeof(UIElement).GetField("IsMouseOverPropertyKey",flags).GetValue(null);
            var pressedKey=(DependencyPropertyKey)typeof(System.Windows.Controls.Primitives.ButtonBase).GetField("IsPressedPropertyKey",flags).GetValue(null);
            var wasActive=panel.Window.IsActive;
            try {
                panel.Window.SetValue(ActiveWindowKey,true);
                foreach(var state in new[]{"default","hover","pressed"}) {
                    full.SetValue(hoverKey,state!="default");full.SetValue(pressedKey,state=="pressed");
                    panel.Render(Path.Combine(output,name+"-"+state+".png"));
                    var surface=(Border)full.Template.FindName("ToolbarSurface",full);
                    var expected=state=="default"?Brushes.Transparent:name=="stop"?
                        (SolidColorBrush)UiTheme.For(panel.Window).Brush(state=="pressed"?"#E7CFC5":"#F0E0DA"):
                        (SolidColorBrush)panel.Window.FindResource(state=="pressed"?"AccentPressed":"AccentHover");
                    Check(((SolidColorBrush)surface.Background).Color==expected.Color,
                        "shared run control has incorrect activation feedback");
                }
            } finally {full.SetValue(pressedKey,false);full.SetValue(hoverKey,false);panel.Window.SetValue(ActiveWindowKey,wasActive);}
        }
        static void Settle(Task work,Dispatcher dispatcher) {
            if(!work.IsCompleted) {
                var frame=new DispatcherFrame();
                var timeout=new DispatcherTimer {Interval=TimeSpan.FromSeconds(10)};
                timeout.Tick+=(s,e)=>frame.Continue=false;
                work.ContinueWith(_=>dispatcher.BeginInvoke(new Action(()=>frame.Continue=false)));
                timeout.Start();
                try {Dispatcher.PushFrame(frame);}
                finally {timeout.Stop();}
            }
            Check(work.IsCompleted,"isolated asynchronous UI work did not finish");
            work.GetAwaiter().GetResult();
        }
        internal static void Feedback(Panel panel,Button entry,Action<Window> inspect) {
            new WindowInteropHelper(panel.Window).EnsureHandle();
            bool opened=false;
            Exception failure=null;
            var callback=entry.Dispatcher.BeginInvoke(new Action(()=>{
                var dialog=panel.Window.OwnedWindows.Cast<Window>().First(w=>w.FindName("Report")!=null);
                opened=true;
                try {dialog.UpdateLayout();inspect(dialog);}
                catch(Exception error) {failure=error;}
                finally {dialog.Close();}
            }),DispatcherPriority.ApplicationIdle);
            entry.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            callback.Abort();
            if(failure!=null)throw new Exception("Feedback check failed",failure);
            Check(opened,"feedback dialog missing: "+panel.E<TextBlock>("PageNotice").Text);
        }
        static void FeedbackFocus(Window dialog) {
            var close=(Button)dialog.FindName("Dismiss");
            var report=(Button)dialog.FindName("Report");
            var flags=System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic;
            var hover=(DependencyPropertyKey)typeof(UIElement).GetField("IsMouseOverPropertyKey",flags).GetValue(null);
            var pressed=(DependencyPropertyKey)typeof(System.Windows.Controls.Primitives.ButtonBase).GetField("IsPressedPropertyKey",flags).GetValue(null);
            var focused=(DependencyPropertyKey)typeof(UIElement).GetField("IsKeyboardFocusedPropertyKey",flags).GetValue(null);
            var wasFocused=report.GetValue(UIElement.IsKeyboardFocusedProperty);
            var wasActive=dialog.IsActive;
            try {
                dialog.SetValue(ActiveWindowKey,true);
                close.SetValue(hover,true);
                Check(close.Template.FindName("ToolbarSurface",close)!=null&&((SolidColorBrush)close.Background).Color.A!=0,"dialog close lost toolbar hover");
                Tests.RenderConfirmation(dialog,"feedback-close-hover.png");
                close.SetValue(hover,false);
                CheckTabFocus(close);
                var surface=(Border)report.Template.FindName("Surface",report);
                report.SetValue(focused,true);
                report.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(report),0,Key.Tab){RoutedEvent=Keyboard.PreviewKeyDownEvent});
                dialog.Dispatcher.Invoke(new Action(()=>{}),DispatcherPriority.ApplicationIdle);
                Tests.RenderConfirmation(dialog,"feedback-tab.png");
                Check(report.FocusVisualStyle==null&&report.IsTabStop&&surface.BorderBrush==dialog.FindResource("AccentFocus"),
                    "dialog Tab cue missing: "+report.FocusVisualStyle+" / "+report.IsTabStop+" / "+report.IsKeyboardFocused+" / "+dialog.Tag+" / "+surface.BorderBrush+" / "+dialog.FindResource("AccentFocus"));
                report.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,0,MouseButton.Left){RoutedEvent=Mouse.PreviewMouseDownEvent});
                report.SetValue(pressed,true);
                Tests.RenderConfirmation(dialog,"feedback-pressed.png");
                Check(surface.BorderThickness==new Thickness(1)&&surface.BorderBrush==dialog.FindResource("AccentFocus")&&
                    report.Template.FindName("Feedback",report)==null,"dialog press overlays a second border");
                report.SetValue(pressed,false);
                report.SetValue(hover,false);
                dialog.Dispatcher.Invoke(new Action(()=>{}),DispatcherPriority.ApplicationIdle);
                Tests.RenderConfirmation(dialog,"feedback-released.png");
                Check(dialog.Tag==null&&surface.BorderBrush==report.BorderBrush,
                    "mouse click left a focus ring: "+dialog.Tag+" / "+surface.BorderBrush+" / "+report.BorderBrush);
                Check(Equals(report.GetValue(UIElement.IsKeyboardFocusedProperty),true),"mouse cue cleared keyboard focus");
            } finally {
                close.SetValue(hover,false);report.SetValue(pressed,false);
                report.SetValue(focused,wasFocused);dialog.SetValue(ActiveWindowKey,wasActive);
            }
        }
        static void GenerateZip(Window dialog,string action="Generate") {
            var generate=(Button)dialog.FindName("Generate");
            ((Button)dialog.FindName(action)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            UiWait.Until(()=>generate.IsEnabled,10,"feedback timed out");
            dialog.UpdateLayout();
            Check(generate.IsEnabled,"feedback timed out");
        }
        static void Export(string root) {
            var store=new RuntimeStore(root);
            var path=Path.Combine(root,"Pet","WuwaTappo.exe");
            var id=Instances.Key(path);
            var pet=Instances.Open(root,id);
            RuntimeStore.AtomicWrite(Path.Combine(pet.Root,"config.local.json"),new Settings {appPath=path});
            store.Write("managed-instances.json",new[]{new Instances.ManagedEntry {id="",name="未配置实例"},
                new Instances.ManagedEntry {id=id,name="导出测试实例"}});
            using(var panel=new Panel(store,preview:true,managed:true)) {
                var button=panel.E<Button>("ExportDiagnosticsButton");
                Check(!button.IsEnabled,"unconfigured export state changed");
                panel.SelectInstance(id);
                Check(button.IsEnabled&&(string)button.ToolTip=="导出日志"&&panel.E<TextBox>("LogSearch").IsEnabled&&
                    panel.E<CheckBox>("AutoRunCheckBox").IsEnabled,"configured instance did not restore its controls");
                panel.ReadStatus=()=>new Status {running=false,state=new Snapshot {available=123}};
                panel.Refresh();
                Check(panel.E<Border>("HistoryTag").Visibility==Visibility.Visible&&panel.E<TextBlock>("AvailableValue").Foreground==panel.Window.FindResource("Muted"),
                    "historical value not marked in full overview");
                panel.SelectInstance("");
                Check(panel.E<Border>("HistoryTag").Visibility==Visibility.Collapsed&&panel.E<TextBlock>("AvailableValue").Foreground==panel.Window.FindResource("AccentInk")&&
                    panel.E<TextBlock>("AvailableCaption").Text=="可用次数","unconfigured instance inherited historical presentation");
                panel.SelectInstance(id);
                var output=Path.Combine(root,"logs, fixture.zip");
                File.WriteAllText(output,"prior contents");
                string revealed=null;
                panel.RevealLogExport=file=>{
                    using(var archive=ZipFile.OpenRead(file)) {
                        if(archive.GetEntry("manifest.json")==null)throw new IOException("Explorer called before ZIP was committed");
                    }
                    revealed=file;
                };
                panel.ChooseLogExportPath=()=>output;
                pet.Write("pending.json",new Journal {id="fixture"});
                File.WriteAllText(pet.FilePath("events.jsonl"),"PRIVATE-RAW-COOKIE");
                panel.Refresh();
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                UiWait.Until(()=>button.IsEnabled,10,"log export timed out");
                panel.Refresh();
                Check(button.IsEnabled&&panel.E<TextBlock>("PageNotice").Text=="日志已保存。","export completion disappeared in a pending state");
                Check(revealed==output,"export did not reveal the committed ZIP");
                using(var zip=ZipFile.OpenRead(output)) {
                    Check(zip.GetEntry("collector.json")!=null&&zip.GetEntry("assessment.json")!=null&&zip.GetEntry("manifest.json")!=null&&
                        zip.GetEntry("pending.json")==null&&zip.GetEntry("events.jsonl")==null,
                        "diagnostic archive contents invalid");
                    Check(zip.Entries.All(entry=>{using(var reader=new StreamReader(entry.Open()))return !reader.ReadToEnd().Contains("PRIVATE-RAW-COOKIE");}),
                        "raw activity payload entered diagnostic export");
                }
                panel.RevealLogExport=file=>{throw new IOException("fixture Explorer failure");};
                Settle(panel.ExportLogs(),button.Dispatcher);
                Check(panel.E<TextBlock>("PageNotice").Text=="日志已保存，未能在资源管理器中定位。"&&File.Exists(output)&&button.IsEnabled,
                    "Explorer failure changed a successful export");
                panel.ChooseLogExportPath=()=>Path.Combine(root,"missing","cannot-write.zip");
                Settle(panel.ExportLogs(),button.Dispatcher);
                Check(panel.E<TextBlock>("PageNotice").Text.StartsWith("日志保存失败：")&&button.IsEnabled,
                    "failed export did not report the write failure or restore the button");
                var quick=panel.E<Button>("QuickFeedbackButton");
                string issue=null,copied=null,link=null;
                uint clipboardSequence=1;
                panel.FeedbackClipboard.Sequence=()=>clipboardSequence;
                panel.FeedbackClipboard.WriteLink=url=>{link=url;clipboardSequence++;};
                bool browserFailed=false;
                panel.OpenUpdatePage=url=>{if(browserFailed)throw new IOException("browser unavailable");issue=url;};
                panel.FeedbackClipboard.WriteFile=file=>copied=file;
                panel.RevealLogExport=file=>revealed=file;
                panel.Window.ShowActivated=false;panel.Window.ShowInTaskbar=false;panel.Window.Opacity=0;
                panel.Window.Show();panel.Window.UpdateLayout();
                Check(quick.IsVisible&&quick.Content is System.Windows.Shapes.Path&&(string)quick.ToolTip=="问题反馈","overview feedback missing");
                var evidence=new Status {identity=RuntimeIdentity.Create(pet,"worker"),
                    state=new Snapshot {appVersion="1.0.6",environment="global-global-prod",accountKey="PRIVATE"}};
                pet.Write("status.json",evidence);
                var directory=store.FilePath("feedback");
                revealed=null;
                Feedback(panel,quick,dialog=>{
                    var select=(ComboBox)dialog.FindName("Selector");
                    Check(select.SelectedIndex==1&&select.Text.Contains("国际服"),"wrong initial feedback instance");
                    Tests.RenderConfirmation(dialog,"feedback.png");
                    FeedbackFocus(dialog);
                    GenerateZip(dialog);
                    Check(issue==null&&revealed==null&&File.Exists(copied)&&((TextBlock)dialog.FindName("Guide")).Text.Contains("已复制"),"generate and copy failed");
                    ((Button)dialog.FindName("Existing")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(issue==Updates.IssuesUrl,"wrong issue list");
                    copied=null;
                    ((Button)dialog.FindName("Copy")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    ((Button)dialog.FindName("Reveal")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(copied==revealed&&File.Exists(copied)&&Path.GetDirectoryName(copied)==directory,"file actions used wrong ZIP");
                    using(var zip=ZipFile.OpenRead(copied))
                    using(var reader=new StreamReader(zip.GetEntry("manifest.json").Open()))
                        Check(reader.ReadToEnd().Contains(id)&&zip.GetEntry("pending.json")==null,"wrong instance archive");
                    Tests.RenderConfirmation(dialog,"feedback-ready.png");
                    ((Button)dialog.FindName("Report")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(Uri.UnescapeDataString(issue)==Updates.IssuesUrl+"/new?template=bug.yml&environment=Helper "+Updates.DisplayVersion+" · Tappo 1.0.6 · 国际服","unexpected issue data");
                    browserFailed=true;
                    var copyLink=(Button)dialog.FindName("CopyLink");
                    var warning=(TextBlock)dialog.FindName("ClipboardWarning");
                    ((Button)dialog.FindName("Report")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(copyLink.IsVisible&&link==null&&((TextBox)dialog.FindName("LinkUrl")).Text==issue,
                        "browser failure lost prefill or replaced clipboard");
                    Tests.RenderConfirmation(dialog,"feedback-link.png");
                    copyLink.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(link==issue&&!((TextBlock)dialog.FindName("Guide")).Text.Contains("已复制"),"link copy left ZIP paste guidance");
                    ((Button)dialog.FindName("Suggest")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    copyLink.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(link==Updates.IssuesUrl+"/new?template=feature.yml","suggestion link included instance data");
                    browserFailed=false;
                    var first=copied;
                    GenerateZip(dialog);
                    ((Button)dialog.FindName("Copy")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(first!=copied&&File.Exists(first)&&File.Exists(copied),"regeneration replaced previous archive");
                    select.SelectedIndex=0;
                    Check(!((Button)dialog.FindName("Copy")).IsVisible&&!((Button)dialog.FindName("Generate")).IsVisible,"unconfigured instance retained file actions");
                    Check(warning.IsVisible&&!copyLink.IsVisible,"switch lost clipboard warning or kept the other link");
                    Tests.RenderConfirmation(dialog,"feedback-warning.png");
                    ((Button)dialog.FindName("Report")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(issue==Updates.IssuesUrl+"/new?template=bug.yml&environment=Helper%20"+Updates.DisplayVersion,"unconfigured feedback leaked instance data");
                    select.SelectedIndex=1;
                    Check(!warning.IsVisible,"return to source pet kept clipboard warning");
                    Check(((Button)dialog.FindName("Copy")).IsVisible&&((TextBlock)dialog.FindName("Summary")).Text==Path.GetFileName(copied),
                        "returning to the same instance did not restore its own ZIP");
                });
                var navigation=panel.E<ListBox>("Navigation");
                foreach(ListBoxItem page in navigation.Items) {
                    page.IsSelected=true;
                    panel.Window.UpdateLayout();
                    Check(panel.E<FrameworkElement>((string)page.Tag).IsVisible&&quick.IsVisible&&quick.IsEnabled,
                        "feedback shortcut unavailable on "+page.Tag);
                }
                navigation.SelectedValue="GlobalSettingsPage";
                var settingsFeedback=panel.E<Button>("FeedbackButton");
                Check(settingsFeedback.IsVisible&&quick.IsVisible,"global settings must show both feedback buttons");
                copied=null;
                var previousCount=Directory.GetFiles(directory,"*.zip").Length;
                Feedback(panel,quick,dialog=>{
                    ((Button)dialog.FindName("Generate")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    // Close before the dispatcher processes the export completion.
                });
                Feedback(panel,settingsFeedback,dialog=>{
                    var generate=(Button)dialog.FindName("Generate");
                    UiWait.Until(()=>generate.IsEnabled,10,"reopened feedback export timed out");
                    Check(copied==null&&((Button)dialog.FindName("Copy")).IsVisible&&Directory.GetFiles(directory,"*.zip").Length==previousCount+1,
                        "reopened dialog lost or repeated a running export");
                });
                navigation.SelectedValue="Overview";
                RuntimeStore.AtomicWrite(Path.Combine(root,"config.local.json"),new Settings {appPath=Path.Combine(root,"Other","WuwaTappo.exe")});
                var selectedPath=panel.E<TextBlock>("AppPathText").Text;
                Feedback(panel,quick,dialog=>{
                    var selector=(ComboBox)dialog.FindName("Selector");
                    selector.SelectedIndex=0;
                    var warning=(TextBlock)dialog.FindName("ClipboardWarning");
                    Check(warning.IsVisible&&copied==null,"reopening lost clipboard origin or copied another ZIP");
                    clipboardSequence++;
                    selector.SelectedIndex=1;selector.SelectedIndex=0;
                    Check(!warning.IsVisible,"warning survived a clipboard change");
                    GenerateZip(dialog);
                    ((Button)dialog.FindName("Copy")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    using(var zip=ZipFile.OpenRead(copied))
                    using(var reader=new StreamReader(zip.GetEntry("manifest.json").Open()))
                        Check(reader.ReadToEnd().Contains("\"instance\":\"primary\""),"export followed panel instead of feedback selection");
                    File.Move(copied,copied+".moved");
                    ((Button)dialog.FindName("Reveal")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(!((Button)dialog.FindName("Copy")).IsVisible&&((TextBlock)dialog.FindName("Notice")).Text.Contains("重新生成"),
                        "moved file still offered for sharing");
                });
                Check(button.IsEnabled&&panel.E<TextBlock>("AppPathText").Text==selectedPath,"feedback changed panel selection");
                evidence.identity.dataDirectory=Instances.Key(store.Runtime);
                pet.Write("status.json",evidence);
                Check(new FeedbackDialog.Target("fixture",pet,true).BugUrl()==Updates.IssuesUrl+"/new?template=bug.yml&environment=Helper%20"+Updates.DisplayVersion,
                    "feedback used status from another data directory");
                var broken=Instances.Open(root,new string('B',64));
                File.WriteAllText(Path.Combine(broken.Root,"config.local.json"),"{invalid");
                File.WriteAllText(broken.FilePath("preferences.json"),"{invalid");
                File.WriteAllText(broken.FilePath("status.json"),"{invalid");
                store.Write("managed-instances.json",new[]{new Instances.ManagedEntry {id=broken.InstanceId,name="损坏实例"},
                    new Instances.ManagedEntry {id=id,name="导出测试实例"}});
                panel.Refresh();
                Feedback(panel,quick,dialog=>{
                    var select=(ComboBox)dialog.FindName("Selector");
                    Check(select.SelectedIndex==1&&((Button)dialog.FindName("Generate")).IsVisible,"bad sibling blocked healthy feedback");
                    select.SelectedIndex=0;
                    Check(((TextBlock)dialog.FindName("Notice")).Text.Contains("配置读取失败"),"bad config warning missing");
                    GenerateZip(dialog);
                    ((Button)dialog.FindName("Copy")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    using(var zip=ZipFile.OpenRead(copied))
                    using(var manifest=new StreamReader(zip.GetEntry("manifest.json").Open()))
                    using(var assessment=new StreamReader(zip.GetEntry("assessment.json").Open()))
                        Check(manifest.ReadToEnd().Contains(broken.InstanceId)&&assessment.ReadToEnd().Contains("status-or-health-unreadable")&&
                            zip.GetEntry("preferences.json")==null&&zip.GetEntry("config.local.json")==null,"damaged instance ZIP mismatch");
                    Check(!Directory.Exists(broken.FilePath("diagnostics")),"offline export started a monitor or wrote a new session");
                });
                panel.FeedbackClipboard.WriteFile=file=>{throw new IOException("clipboard busy");};
                File.WriteAllText(store.FilePath("managed-instances.json"),"{invalid");
                Feedback(panel,quick,dialog=>{
                    Check(!((ComboBox)dialog.FindName("Selector")).IsVisible&&((TextBlock)dialog.FindName("Notice")).Text.Contains("实例列表"),
                        "damaged list did not isolate the current pet");
                    GenerateZip(dialog);
                    Check(((TextBlock)dialog.FindName("Guide")).Text.Contains("复制失败")&&((Button)dialog.FindName("Reveal")).IsVisible,"copy failure hid archive");
                    ((Button)dialog.FindName("Suggest")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(issue==Updates.IssuesUrl+"/new?template=feature.yml","damaged list blocked direct feedback");
                });
                store.Write("managed-instances.json",new[]{new Instances.ManagedEntry {id="",name="主实例"},
                    new Instances.ManagedEntry {id=id,name="导出测试实例"}});
                panel.FeedbackClipboard.WriteFile=file=>copied=file;
                Directory.Move(directory,directory+"-saved");
                File.WriteAllText(directory,"blocked");
                panel.ChooseLogExportPath=()=>Path.Combine(root,"fallback.zip");
                Feedback(panel,quick,dialog=>{
                    Check(((ComboBox)dialog.FindName("Selector")).SelectedIndex==1,"feedback selection became active");
                    GenerateZip(dialog);
                    Check(((Button)dialog.FindName("SaveAs")).IsVisible,"save as missing on failure");
                    GenerateZip(dialog,"SaveAs");
                    Check(copied==Path.Combine(root,"fallback.zip")&&File.Exists(copied),"save as failed");
                    DiagnosticSession.ExportExisting(store,Path.Combine(root,"fallback.zip"),true);
                    copied=null;
                    ((Button)dialog.FindName("Copy")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(copied==null&&!((Button)dialog.FindName("Copy")).IsVisible,
                        "copy accepted another instance's replacement at the same path");
                });
            }
        }
        static void PendingArt(string root,string output) {
            var store=new RuntimeStore(root);
            var path=Path.Combine(root,"WuwaTappo.exe");
            File.WriteAllText(path,"com.kuro.wuwatappo.global");
            RuntimeStore.AtomicWrite(Path.Combine(root,"config.local.json"),new Settings {appPath=path});
            var bitmap=BitmapSource.Create(8,8,96,96,PixelFormats.Bgra32,null,
                Enumerable.Repeat(new byte[]{160,129,75,255},64).SelectMany(pixel=>pixel).ToArray(),32);
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
            byte[] image;
            using(var stream=new MemoryStream()) {encoder.Save(stream);image=stream.ToArray();}
            var art=new TaskCompletionSource<byte[]>();
            int downloads=0;
            using(var panel=new Panel(store,preview:true)) {
                panel.UseRewardResources=true;
                var pet=new Status {petLocale="en"};
                panel.ReadStatus=()=>pet;
                panel.Refresh();
                panel.DownloadRewardResource=(url,limit)=>{
                    object document;
                    switch(url.AbsolutePath) {
                        case "/app/json-host/dict_host.json":
                            document=new {url=new {en="/app/dict/en.json",jp="/app/dict/jp.json",zh="/app/dict/zh.json"}};break;
                        case "/app/dict/zh.json":
                            document=new {character=new {},emote=new {known="国服表情"}};break;
                        case "/app/dict/en.json":
                            document=new {character=new {},emote=new {known="Demo emote"}};break;
                        case "/app/dict/jp.json":
                            document=new {character=new {},emote=new {known="デモ表情"}};break;
                        case "/api/common/atlas":
                            document=new {code=0,data=new[]{new {asset_id=7,asset_name="known.png",asset_type="emote_atlas"}}};break;
                        case "/app/asset-json/appearance_asset.json":
                            document=new System.Collections.Generic.Dictionary<string,object> {
                                {"character_skin_atlas",new{}},{"emote_atlas",new System.Collections.Generic.Dictionary<string,object> {
                                    {"7",new {url="/emote_atlas/known.png"}}
                                }}
                            };break;
                        case "/emote_atlas/known.png":
                            System.Threading.Interlocked.Increment(ref downloads);
                            return art.Task;
                        default:throw new InvalidOperationException("Unexpected reward resource "+url);
                    }
                    return Task.FromResult(System.Text.Encoding.UTF8.GetBytes(Json.Encode(document)));
                };
                var entry=ClaimEntry.FromReceipt("known-reward",RuntimeStore.Now,
                    new RewardDetails {assetId=7,assetName="原版旧显示名",assetType="emote",rarity="uncommon"});
                store.Write("pending.json",new Journal {id=entry.operationId,action=new Plan {kind="claim"},claimReceipt=entry});
                panel.Window.ShowActivated=false;panel.Window.ShowInTaskbar=false;panel.Window.Opacity=0;
                panel.Window.Width=760;panel.Window.Height=560;panel.Window.Show();
                var navigation=panel.E<ListBox>("Navigation");
                navigation.SelectedValue="HarvestPage";
                var history=panel.E<ItemsControl>("HarvestHistory");
                var recent=panel.E<ItemsControl>("HarvestRecords");
                panel.Render(Path.Combine(output,"harvest-pending-placeholder.png"),760,560);
                Check(panel.Window.ActualWidth==760&&panel.E<Border>("RootSurface").ActualWidth==760&&
                    panel.Window.FindName("RarityCoverage")==null,"harvest header contains the removed count or exceeds minimum width");
                var pending=(Panel.HarvestRow)history.Items[0];
                Check(history.Items.Count==1&&pending.ConfirmationText=="确认中"&&pending.Thumbnail==null&&
                    Rarity(panel,"Uncommon").Actual=="占比 -"&&Rarity(panel,"Uncommon").Count=="0",
                    "cold pending claim lacks placeholder or entered statistics");
                art.SetResult(image);
                WaitForArt(pending);
                panel.Render(Path.Combine(output,"harvest-pending-art.png"),760,560);
                navigation.SelectedValue="Overview";
                panel.Window.Width=1000;panel.Window.Height=640;
                panel.E<TabControl>("RecordTabs").SelectedValue="HarvestPage";
                panel.Window.UpdateLayout();
                var recentPending=(Panel.HarvestRow)recent.Items[0];
                WaitForArt(recentPending);
                Check(ReferenceEquals(pending.Thumbnail,recentPending.Thumbnail)&&downloads==1&&
                    pending.Name=="Demo emote"&&recentPending.Name==pending.Name&&recentPending.Source==pending.Source&&pending.Source=="宝箱",
                    "pending art, client language or source differs across views");
                panel.Render(Path.Combine(output,"recent-harvest-pending-art.png"));
                new ClaimHistory(store,path).Record(entry);
                panel.Refresh();
                var confirmed=(Panel.HarvestRow)history.Items[0];
                Check(history.Items.Count==1&&recent.Items.Count==1&&ReferenceEquals(confirmed,pending)&&
                    ReferenceEquals(pending.Thumbnail,confirmed.Thumbnail)&&confirmed.ConfirmationText==""&&downloads==1&&
                    Rarity(panel,"Uncommon").Actual=="占比 100%"&&Rarity(panel,"Uncommon").Count=="1",
                    "confirmation lost the image or duplicated the in-flight record");
                navigation.SelectedValue="HarvestPage";
                panel.Window.Width=760;panel.Window.Height=560;panel.Window.UpdateLayout();
                panel.Render(Path.Combine(output,"harvest-confirmed-art.png"),760,560);
                var search=panel.E<TextBox>("HarvestSearch");
                search.Text="dEMo";
                Check(panel.HarvestHistoryList.Items.Count==1&&ReferenceEquals(panel.HarvestHistoryList.Items[0],confirmed)&&downloads==1,
                    "reward search did not use the localized name or fetched the thumbnail again");
                search.Clear();
                store.ClearPending();
                pet.petLocale="jp";
                panel.Refresh();
                var japanese=(Panel.HarvestRow)history.Items[0];
                WaitForArt(japanese);
                Check(japanese.Name=="デモ表情"&&downloads==1&&UiText.Language=="zh-Hans",
                    "changing the pet language did not preserve its image or used Helper language");
                var receiptIdDiffers=new RewardResources(path,store.FilePath("reward-resources"),panel.DownloadRewardResource,"en");
                var exact=receiptIdDiffers.Resolve(new RewardDetails {assetId=999,assetName="known.png",assetType="emote"});
                Settle(Task.WhenAll(exact.Name,exact.Thumbnail.Value),panel.Window.Dispatcher);
                Check(exact.Name.Result=="Demo emote"&&exact.Thumbnail.Value.Result!=null&&downloads==1,
                    "a receipt ID outside the atlas prevented the unique resource name from resolving");
                var domesticPath=Path.Combine(root,"domestic.exe");
                File.WriteAllText(domesticPath,"com.kuro.wuwatappo.cn");
                var domestic=new RewardResources(domesticPath,store.FilePath("reward-resources"),panel.DownloadRewardResource,"jp");
                var domesticReward=domestic.Resolve(entry.reward);
                Settle(Task.WhenAll(domesticReward.Name,domesticReward.Thumbnail.Value),panel.Window.Dispatcher);
                Check(domesticReward.Name.Result=="国服表情"&&domesticReward.Thumbnail.Value.Result!=null&&downloads==2&&
                    japanese.Name=="デモ表情","client catalogs or image caches crossed between regions");
            }
            using(var panel=new Panel(new RuntimeStore(Path.Combine(root,"empty")),preview:true)) {
                panel.E<ListBox>("Navigation").SelectedValue="HarvestPage";
                panel.Render(Path.Combine(output,"harvest-empty.png"),760,560);
            }
        }
        static void WaitForArt(Panel.HarvestRow row) {
            UiWait.Until(()=>row.Thumbnail!=null,8,"pending thumbnail timed out");
            Check(row.Thumbnail!=null,"a visible pending row did not load art on a cold cache");
        }
        static void Appearance(string root,string output) {
            var store=new RuntimeStore(root);
            var picture=Path.Combine(root,"fixture.png");
            RenderBackgroundFixture(picture);
            var previous=UiText.Language;
            try {
                var path=Path.Combine(root,"Pet","WuwaTappo.exe");
                var id=Instances.Key(path);
                var pet=Instances.Open(root,id);
                RuntimeStore.AtomicWrite(Path.Combine(pet.Root,"config.local.json"),new Settings {appPath=path});
                store.Write("managed-instances.json",new[]{new Instances.ManagedEntry {id="",name="桌宠 1"},
                    new Instances.ManagedEntry {id=id,name="桌宠 2",generatedName=true}});
                var savedAppearance=new RuntimeStore(Path.Combine(root,"saved-appearance"));
                savedAppearance.Write(AppearanceSettings.FileName,new AppearanceSettings {theme="warm"});
                Check(AppearanceSettings.Read(savedAppearance).theme=="warm","saved Classic theme was replaced by the default");
                using(var panel=new Panel(store,preview:true,managed:true)) {
                    var theme=panel.E<ComboBox>("ThemeSelect");var language=panel.E<ComboBox>("LanguageSelect");
                    var nav=panel.E<ListBox>("Navigation");
                    var surface=panel.E<Border>("RootSurface");
                    var opacity=panel.E<Slider>("BackgroundOpacity");
                    var search=panel.E<TextBox>("LogSearch");
                    panel.DispatchOverride=action=>{throw new Exception("Appearance dispatched a worker action");};
                    panel.SelectInstance(id);
                    var now=RuntimeStore.Now;
                    panel.ReadClock=()=>now;
                    var status=new Status {at=DateTimeOffset.FromUnixTimeMilliseconds(now).ToString("o"),
                        running=true,connected=true,pid=Process.GetCurrentProcess().Id,state=new Snapshot {
                            time=now,available=3200,loggedIn=true}};
                    panel.ReadStatus=()=>status;
                    panel.InitializeTray();
                    search.Text="321";
                    nav.SelectedValue="GlobalSettingsPage";
                    Check((string)((ComboBoxItem)theme.SelectedItem).Tag==AppearanceSettings.LilyTheme&&language.SelectedIndex==0&&
                        panel.E<StackPanel>("BackgroundOpacityRow").Visibility==Visibility.Collapsed,"old install did not get default appearance");
                    var window=panel.Window;
                    var autoRunDescription=panel.E<TextBlock>("AutoRunDescription");
                    var warm=(ComboBoxItem)theme.Items[0];
                    window.Width=1000;window.Height=640;
                    window.ShowInTaskbar=false;window.ShowActivated=false;window.Opacity=0;window.Show();window.UpdateLayout();
                    var chineseThemes=string.Join("/",theme.Items.Cast<ComboBoxItem>().Select(x=>x.Content));
                    Check(window.Language.IetfLanguageTag=="zh-cn"&&autoRunDescription.FontSize==12&&
                        autoRunDescription.FontWeight==FontWeights.Normal&&theme.FontWeight==FontWeights.Normal&&
                        chineseThemes=="经典/现代/夜间/莉莉",
                        "Chinese typography or labels did not use the shared resources: "+window.Language.IetfLanguageTag+
                        ", "+autoRunDescription.FontSize+", "+autoRunDescription.FontWeight+", "+theme.FontWeight+", "+chineseThemes);
                    window.WindowState=WindowState.Maximized;window.UpdateLayout();
                    var hwnd=new WindowInteropHelper(window).Handle;
                    var release=new ReleaseNotesDialog(window,"0.3.3",new[]{new ReleaseNote {version="0.3.3",body="Version notes"}});
                    release.Window.ShowActivated=false;release.Window.Opacity=0;release.Window.Show();
                    var confirmation=ConfirmationDialog.ForPending(window,new Journal(),"",true);
                    const string removalName="Desktop pet 02 (evening)";
                    var removal=ConfirmationDialog.ForRemoval(window,removalName);
                    removal.Window.ShowActivated=false;removal.Window.Opacity=0;removal.Window.Show();
                    try {
                        theme.SelectedIndex=2;language.SelectedIndex=1;
                        Check(panel.E<Image>("LilyCardButterfly").Visibility==Visibility.Collapsed&&!panel.E<Grid>("LilyRest").IsVisible&&
                            removal.PrimaryButton.Background==window.FindResource("RemovalFill")&&
                            removal.PrimaryButton.Foreground==window.FindResource("RemovalInk")&&
                            ((TextBlock)removal.Window.FindName("Message")).Text.Contains("stop the worker for “"+removalName+"”"),
                            "removal did not follow the night theme and English language");
                        Tests.RenderConfirmation(removal.Window,"remove-instance-dark-en.png");
                        Check(removal.PrimaryButton.RenderSize==removal.SecondaryButton.RenderSize&&removal.PrimaryButton.ActualWidth>=76,
                            "English removal actions no longer share the same size");
                        Check(ReferenceEquals(window,panel.Window)&&new WindowInteropHelper(window).Handle==hwnd&&
                            window.WindowState==WindowState.Maximized&&
                            (string)nav.SelectedValue=="GlobalSettingsPage"&&search.Text=="321"&&
                            (string)panel.E<Button>("StartButton").Content=="Stop worker"&&
                            panel.E<TextBlock>("StatusLabel").Text=="Running"&&
                            (string)panel.E<Button>("ExportDiagnosticsButton").ToolTip=="Export logs"&&
                            panel.E<TextBlock>("FirstInstanceLabel").Text=="桌宠 1"&&
                            panel.E<TextBlock>("SecondInstanceLabel").Text=="Pet 2"&&
                            panel.TrayAutoRun.Text=="Run automatically"&&
                            ((MenuItem)panel.E<Button>("SecondInstanceTab").ContextMenu.Items[0]).Header.ToString()=="Rename",
                            "live appearance lost view state or left old labels on a running instance");
                        Check(!pet.Exists("control.json")&&panel.ReadStatus()==status&&status.running&&
                            release.Window.Title=="v0.3.3 Release notes"&&
                            ((TextBlock)release.Window.FindName("Heading")).Text==release.Window.Title&&
                            (string)confirmation.PrimaryButton.Content=="Checked"&&
                            ((SolidColorBrush)surface.Background).Color==(Color)ColorConverter.ConvertFromString("#191C21"),
                            "live resources missed dialog chrome or affected the running worker fixture");
                        Check(window.Language.IetfLanguageTag=="en-us"&&autoRunDescription.Language==window.Language&&
                            confirmation.Window.Language==window.Language&&release.Window.Language==window.Language&&
                            confirmation.PrimaryButton.FontWeight==FontWeights.Normal&&
                            panel.E<Button>("BackgroundChoose").FontWeight==FontWeights.Normal&&
                            panel.E<TextBlock>("ChestHeading").FontWeight==FontWeights.SemiBold&&
                            panel.E<TextBlock>("StatusLabel").FontWeight==FontWeights.Medium&&
                            window.UseLayoutRounding&&TextOptions.GetTextFormattingMode(window)==TextFormattingMode.Display&&
                            panel.E<TextBlock>("AvailableValue").FontFamily.Source=="Bahnschrift"&&
                            string.Join("/",theme.Items.Cast<ComboBoxItem>().Select(x=>x.Content))=="Classic/Modern/Night/Lily",
                            "live appearance lost shared typography, language, or the original metric face");
                        var menu=panel.E<Button>("SecondInstanceTab").ContextMenu;
                        menu.ApplyTemplate();
                        var menuFrame=(Border)menu.Template.FindName("MenuFrame",menu);
                        Check(menuFrame!=null&&menuFrame.Child is ItemsPresenter&&menuFrame.CornerRadius.TopLeft>0&&
                            ((SolidColorBrush)menuFrame.Background).Color==(Color)ColorConverter.ConvertFromString("#242830")&&
                            menu.Language==window.Language&&menu.UseLayoutRounding,
                            "instance menu used system chrome or lost popup theme and typography");
                        Check(((SolidColorBrush)panel.E<Button>("SecondInstanceTab").Background).Color==
                            (Color)ColorConverter.ConvertFromString("#344B61")&&
                            ((SolidColorBrush)panel.E<Border>("StatusPill").Background).Color==
                            (Color)ColorConverter.ConvertFromString("#2A4634")&&
                            ((SolidColorBrush)confirmation.PrimaryButton.Background).Color==
                            (Color)ColorConverter.ConvertFromString("#9EB7CF"),
                            "dark accent was not shared or replaced the running-state color");
                        theme.SelectedIndex=3;
                        var lily=UiTheme.For(window);
                        Check(removal.PrimaryButton.Background==window.FindResource("RemovalFill")&&
                            removal.PrimaryButton.BorderBrush==window.FindResource("RemovalEdge")&&
                            removal.PrimaryButton.Foreground==window.FindResource("RemovalInk")&&
                            removal.PrimaryButton.Foreground!=confirmation.PrimaryButton.Foreground,
                            "removal did not switch back to the Lily warning colors");
                        var delete=removal.PrimaryButton;
                        var over=(DependencyPropertyKey)typeof(UIElement).GetField("IsMouseOverPropertyKey",
                            System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic).GetValue(null);
                        var hovered=delete.IsMouseOver;
                        var removalActive=removal.Window.IsActive;
                        try {
                            removal.Window.SetValue(ActiveWindowKey,true);
                            delete.SetValue(over,true);
                            Tests.RenderConfirmation(removal.Window,"remove-instance-hover.png");
                            var edge=(Border)delete.Template.FindName("Surface",delete);
                            Check(edge.BorderBrush==window.FindResource("RemovalInk")&&edge.BorderThickness==new Thickness(1),
                                "delete hover lost the red single border");
                        } finally {delete.SetValue(over,hovered);removal.Window.SetValue(ActiveWindowKey,removalActive);}
                        var nativeMenu=((System.Windows.Forms.NotifyIcon)typeof(Panel).GetField("tray",
                            System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(panel)).ContextMenuStrip;
                        Check(panel.E<Image>("LilyCardButterfly").Visibility==Visibility.Visible&&panel.E<Grid>("LilyRest").IsVisible&&AppearanceSettings.Read(store).theme=="Lily"&&
                            ((SolidColorBrush)surface.Background).Color==(Color)ColorConverter.ConvertFromString("#F6F1FA")&&
                            ((SolidColorBrush)menuFrame.Background).Color==(Color)ColorConverter.ConvertFromString("#FFFCFA")&&
                            nativeMenu.BackColor==System.Drawing.ColorTranslator.FromHtml("#FFFCFA")&&
                            new[]{confirmation.PrimaryButton,panel.E<Button>("ResetPendingButton"),
                                panel.E<Button>("MiniResetPendingButton"),(Button)release.Window.FindName("DismissButton")}
                                .All(button=>((SolidColorBrush)button.Background).Color==(Color)ColorConverter.ConvertFromString("#E4D2F5")&&
                                    ((SolidColorBrush)button.Foreground).Color==(Color)ColorConverter.ConvertFromString("#593868")),
                            "Lily did not propagate from appearance settings to the panel, popup, dialog and tray");
                        Check(((SolidColorBrush)panel.E<Border>("StatusPill").Background).Color==(Color)ColorConverter.ConvertFromString("#E2EFDD")&&
                            lily.Map("#FFF0D1")=="#FFF0D1"&&lily.Map("#F8E0D8")=="#F8E0D8"&&
                            new[]{"#427349","#375F9C","#724B99","#88602D"}.All(color=>lily.Map(color)==color),
                            "Lily replaced the existing success, warning, error or rarity colors");
                        theme.SelectedIndex=2;
                        status.running=false;
                        panel.DispatchOverride=op=>{throw new InvalidOperationException("所选桌宠调试入口验证失败：调试端口归属不匹配。");};
                        panel.Refresh();
                        var action=typeof(Panel).GetMethod("UserAction",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);
                        Settle((Task)action.Invoke(panel,new object[]{"start"}),window.Dispatcher);
                        Check(panel.E<TextBlock>("DetailMessage").Text==
                            "Could not verify the selected desktop pet debug endpoint: Debug port ownership did not match.",
                            "nested startup failure leaked untranslated Helper text");
                        window.WindowState=WindowState.Normal;
                        nav.SelectedValue="Overview";window.UpdateLayout();
                        panel.Render(Path.Combine(output,"English-startup-error.png"));
                        nav.SelectedValue="GlobalSettingsPage";
                        panel.DispatchOverride=op=>{throw new Exception("Appearance dispatched a worker action");};
                        status.running=true;status.at=DateTimeOffset.FromUnixTimeMilliseconds(now+1).ToString("o");panel.Refresh();
                        pet.Write("pending.json",new Journal {id="appearance-check"});
                        var pending=File.ReadAllText(pet.FilePath("pending.json"));
                        status.recovering=true;
                        language.SelectedIndex=0;
                        Check(panel.E<TextBlock>("StatusLabel").Text=="检查中"&&release.Window.Title=="v0.3.3 更新内容"&&
                            (string)confirmation.PrimaryButton.Content=="已核对","reversing live language left stale presentation");
                        language.SelectedIndex=1;
                        Check(panel.E<TextBlock>("StatusLabel").Text=="Verifying"&&
                            File.ReadAllText(pet.FilePath("pending.json"))==pending&&!pet.Exists("control.json"),
                            "switching language affected the pending operation");
                        pet.ClearPending();status.recovering=false;panel.Refresh();
                    } finally {removal.Window.Close();confirmation.Window.Close();release.Window.Close();}
                    window.WindowState=WindowState.Normal;window.UpdateLayout();
                    Settle(panel.ChangeBackground(picture),window.Dispatcher);
                    opacity.Value=84;
                    var material=panel.E<Border>("StatusArea").Background as SolidColorBrush;
                    Check(panel.E<StackPanel>("BackgroundOpacityRow").Visibility==Visibility.Visible&&
                        ((ImageBrush)panel.E<Border>("CustomBackground").Background).Opacity==1&&
                        Math.Abs(material.Opacity-0.84)<0.001&&panel.E<TextBlock>("StatusLabel").Opacity==1,
                        "wallpaper blended content opacity instead of its brush");
                    panel.Render(Path.Combine(output,"dark-English-settings.png"),1000,640);
                    foreach(var name in new[]{"BackgroundChoose","UpdateButton"}) {
                        var button=panel.E<Button>(name);
                        var label=new TextBlock {Text=button.Content.ToString(),FontFamily=button.FontFamily,
                            FontWeight=button.FontWeight,FontSize=button.FontSize};
                        label.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
                        Check(button.ActualWidth+1>=label.DesiredSize.Width+button.Padding.Left+button.Padding.Right,
                            "live translation clipped "+name+" at "+button.ActualWidth+" for text width "+label.DesiredSize.Width);
                    }
                    SettingsLinkHover(panel,output);
                    nav.SelectedValue="Overview";
                    panel.Render(Path.Combine(output,"dark-English-wallpaper.png"),1000,640);
                    theme.SelectedIndex=1;
                    panel.Render(Path.Combine(output,"light-English-wallpaper.png"),1000,640);
                    theme.SelectedIndex=3;
                    Check(((SolidColorBrush)panel.E<Border>("StatusArea").Background).Color==(Color)ColorConverter.ConvertFromString("#FFFCFA")&&
                        Math.Abs(panel.E<Border>("StatusArea").Background.Opacity-0.84)<0.001,
                        "Lily lost the wallpaper surface or saved opacity");
                    panel.Render(Path.Combine(output,"Lily-wallpaper.png"),1000,640);
                    theme.SelectedIndex=0;language.SelectedIndex=0;
                    Check(window.Language.IetfLanguageTag=="zh-cn"&&(string)warm.Content=="经典"&&
                        warm.FontWeight==FontWeights.Normal&&autoRunDescription.FontSize==12,
                        "switching back lost Chinese typography or reset the theme label");
                    panel.Render(Path.Combine(output,"warm-wallpaper.png"),1000,640);
                    theme.SelectedIndex=2;language.SelectedIndex=1;
                    panel.E<Button>("ViewModeButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    var width=390;
                    window.Width=width;window.UpdateLayout();
                    surface.Measure(new Size(width,double.PositiveInfinity));
                    panel.Render(Path.Combine(output,"dark-English-mini.png"),width,(int)Math.Ceiling(surface.DesiredSize.Height));
                    Check(panel.E<TextBlock>("MiniStatusLabel").Text=="Running"&&
                        Math.Abs(panel.E<Border>("MiniStatsCard").Background.Opacity-0.84)<0.001,"Mini lost live appearance");
                    panel.E<Button>("MiniViewModeButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    window.Width=760;window.Height=560;window.UpdateLayout();
                    nav.SelectedValue="HarvestPage";
                    panel.Render(Path.Combine(output,"harvest-English-minimum.png"),760,724);
                    theme.SelectedIndex=3;
                }
                using(var panel=new Panel(store,preview:true,managed:true)) {
                    Settle(panel.InitialBackground,panel.Window.Dispatcher);
                    Check(panel.E<ComboBox>("ThemeSelect").SelectedIndex==3&&panel.E<ComboBox>("LanguageSelect").SelectedIndex==1&&
                        panel.E<Slider>("BackgroundOpacity").Value==84&&
                        panel.E<Border>("CustomBackground").Visibility==Visibility.Visible&&
                        (string)panel.E<Button>("ExportDiagnosticsButton").ToolTip=="Export logs","saved appearance did not reopen");
                    File.Delete(picture);
                }
                using(var panel=new Panel(store,preview:true,managed:true)) {
                    Settle(panel.InitialBackground,panel.Window.Dispatcher);
                    Check(panel.E<Border>("CustomBackground").Visibility==Visibility.Collapsed&&
                        panel.E<StackPanel>("BackgroundOpacityRow").Visibility==Visibility.Collapsed&&
                        panel.E<Border>("StatusArea").Background.Opacity==1,"missing wallpaper did not restore solid theme surfaces");
                    panel.E<Button>("BackgroundReset").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(AppearanceSettings.Read(store).background==null,"reset did not erase the background path");
                }
            } finally {UiText.Language=previous;}
        }
        static void RenderBackgroundFixture(string path) {
            const int width=1000,height=640;
            var visual=new DrawingVisual();
            using(var drawing=visual.RenderOpen()) {
                drawing.DrawRectangle(new LinearGradientBrush(Color.FromRgb(29,101,161),Color.FromRgb(245,176,106),45),
                    null,new Rect(0,0,width,height));
                drawing.DrawEllipse(new SolidColorBrush(Color.FromRgb(255,215,154)),null,new Point(720,198),102,102);
                var ridge=Geometry.Parse("M0,415 L130,350 236,438 385,313 540,403 721,301 1000,426 V640 H0 Z");
                drawing.DrawGeometry(new LinearGradientBrush(Color.FromRgb(31,100,118),Color.FromRgb(21,44,75),90),null,ridge);
                drawing.DrawGeometry(new SolidColorBrush(Color.FromRgb(18,52,85)),null,
                    Geometry.Parse("M0,516 L157,439 318,518 471,449 632,525 913,451 1000,494 V640 H0 Z"));
            }
            var bitmap=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using(var stream=File.Create(path))encoder.Save(stream);
        }
        static void SettingsLinkHover(Panel panel,string output) {
            var urls=new System.Collections.Generic.List<string>();
            panel.OpenUpdatePage=url=>urls.Add(url);
            var hover=(DependencyPropertyKey)typeof(UIElement).GetField("IsMouseOverPropertyKey",
                System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic).GetValue(null);
            var wasActive=panel.Window.IsActive;
            panel.Window.SetValue(ActiveWindowKey,true);
            try {
                foreach(var name in new[]{"ProjectHomeButton","ReleasesButton","FeedbackButton"}) {
                    var button=panel.E<Button>(name);
                    var normal=button.Background;
                    button.SetValue(hover,true);
                    try {
                        panel.Render(Path.Combine(output,name+"-hover.png"));
                        var row=(Border)button.Template.FindName("LinkSurface",button);
                        Check(row.ActualWidth==button.ActualWidth&&row.Padding.Left==8&&row.Padding.Right==8&&
                            !ReferenceEquals(row.Background,normal)&&button.Focusable&&button.ToolTip==null,
                            "link hover lost hit area, inset or focus access");
                        if(name=="FeedbackButton")Feedback(panel,button,dialog=>{
                            Tests.RenderConfirmation(dialog,"feedback-settings.png");
                            ((Button)dialog.FindName("Suggest")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        });
                        else button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    } finally {button.SetValue(hover,false);}
                }
                Check(urls.SequenceEqual(new[]{Updates.ProjectUrl,Updates.ReleasesUrl,Updates.IssuesUrl+"/new?template=feature.yml"}),"settings links dispatched the wrong targets");
                panel.OpenUpdatePage=url=>{throw new IOException("browser unavailable");};
                Feedback(panel,panel.E<Button>("FeedbackButton"),dialog=>{
                    ((Button)dialog.FindName("Suggest")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Tests.RenderConfirmation(dialog,"feedback-settings-link.png");
                    Check(((TextBox)dialog.FindName("LinkUrl")).Text==urls.Last(),"settings fallback lost suggestion URL");
                });
                panel.OpenUpdatePage=url=>urls.Add(url);
            } finally {panel.Window.SetValue(ActiveWindowKey,wasActive);}
        }
        static void WindowHover(RuntimeStore store,string output) {
            using(var panel=new Panel(store,preview:true)) {
                var window=panel.Window;
                var root=panel.E<Border>("RootSurface");
                var sidebar=panel.E<Border>("Sidebar");
                var target=panel.E<ComboBox>("ReserveTarget");
                var disabled=panel.E<Button>("BackgroundReset");
                var nav=panel.E<ListBox>("Navigation");
                var tabs=panel.E<TabControl>("RecordTabs");
                var hover=(DependencyPropertyKey)typeof(UIElement).GetField("IsMouseOverPropertyKey",
                    System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic).GetValue(null);
                var size=new Size(window.Width,window.Height);
                for(int index=0;index<panel.E<ComboBox>("ThemeSelect").Items.Count;index++) {
                    panel.E<ComboBox>("ThemeSelect").SelectedIndex=index;
                    window.SetValue(ActiveWindowKey,true);
                    target.SetValue(hover,false);
                    panel.Refresh();
                    root.Measure(size);root.Arrange(new Rect(size));root.UpdateLayout();
                    var field=(Border)target.Template.FindName("SelectSurface",target);
                    var defaultField=field.Background;
                    var background=root.Background;var outline=root.BorderBrush;var navMaterial=sidebar.Background;
                    var selectedNav=nav.SelectedItem;var selectedTab=tabs.SelectedItem;
                    disabled.ApplyTemplate();
                    var disabledOpacity=disabled.Opacity;
                    target.SetValue(hover,true);root.UpdateLayout();
                    Check(field.Background!=defaultField,"active panel lost field hover");
                    window.SetValue(ActiveWindowKey,false);root.UpdateLayout();
                    Check(field.Background==defaultField&&root.Opacity==1&&window.Opacity==1&&
                        root.Background==background&&root.BorderBrush==outline&&sidebar.Background==navMaterial&&
                        nav.SelectedItem==selectedNav&&tabs.SelectedItem==selectedTab&&disabled.Opacity==disabledOpacity&&
                        !disabled.IsEnabled&&disabledOpacity<1,"inactive appearance changed content or disabled styling");
                    window.SetValue(ActiveWindowKey,true);root.UpdateLayout();
                    Check(field.Background!=defaultField,"activation did not restore hover");
                }
                panel.Render(Path.Combine(output,"window-hover.png"));
            }
        }
        static void Render(Panel panel,string output,string name) {
            panel.Render(Path.Combine(output,name+".png"));
            var surface=panel.E<Border>("RootSurface");
            var viewport=panel.E<ScrollViewer>("MainViewport");
            var activity=panel.E<Border>("ActivityArea");
            var start=panel.E<Button>("StartButton");
            var startPoint=start.TranslatePoint(new Point(),surface);
            Check(viewport.ClipToBounds&&viewport.ComputedHorizontalScrollBarVisibility==Visibility.Collapsed,"overview viewport lost its clipping");
            Check(startPoint.X+start.ActualWidth<activity.TranslatePoint(new Point(),surface).X,"run controls overlap right column");
            var reset=panel.E<Button>("ResetPendingButton");
            if(reset.Visibility==Visibility.Visible) {
                var point=reset.TranslatePoint(new Point(),viewport);
                Check(point.Y>=0&&point.Y+reset.ActualHeight<=viewport.ViewportHeight,"pending action is outside the overview");
            }
        }
    }
}
