using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Forms=System.Windows.Forms;

namespace Tappo {
    public static class ClippedRecordToolTip {
        public static readonly DependencyProperty EnabledProperty=DependencyProperty.RegisterAttached("Enabled",typeof(bool),
            typeof(ClippedRecordToolTip),new PropertyMetadata(false,(element,args)=>{
                var text=element as TextBox;
                if(text==null)return;
                if((bool)args.NewValue)text.ToolTipOpening+=OnOpening;
                else text.ToolTipOpening-=OnOpening;
            }));
        public static bool GetEnabled(DependencyObject element) {return (bool)element.GetValue(EnabledProperty);}
        public static void SetEnabled(DependencyObject element,bool value) {element.SetValue(EnabledProperty,value);}
        static void OnOpening(object sender,ToolTipEventArgs args) {
            var text=(TextBox)sender;
            args.Handled=!Panel.IsTextClipped(text,text.Text,text.ActualWidth-text.Padding.Left-text.Padding.Right);
        }
    }

    public sealed class HarvestItemsControl : ItemsControl {
        protected override void PrepareContainerForItemOverride(DependencyObject element,object item) {
            base.PrepareContainerForItemOverride(element,item);
            var row=item as Panel.HarvestRow;
            if(row!=null)row.Load();
        }
    }

    internal sealed partial class Panel : IDisposable {
        const string ViewModeFile="panel-mini.json";
        const double MiniMinimumWidth=390;
        int HarvestPageSize {get{return appearance.HarvestPageSize;}}
        internal sealed class HarvestRow : INotifyPropertyChanged {
            internal readonly ClaimEntry Entry;
            readonly RewardResources resources;
            readonly UiTheme theme;
            bool confirming;
            bool accountSync;
            bool requested;
            public HarvestRow(ClaimEntry entry,RewardResources resources,bool confirming,UiTheme theme) {
                Entry=entry;this.resources=resources;this.confirming=confirming;this.theme=theme;
                Name=InitialName(entry);
            }
            internal static string InitialName(ClaimEntry entry) {return entry.reward==null?UiText.Get("宝箱奖励"):entry.reward.assetName??"—";}
            public DateTime AcquiredAt {get{return ReceiptLocalTime(Entry);}}
            public string RecentTime {get{return ActivityRecord.FormatTime(AcquiredAt);}}
            public string ConfirmationText {get{return confirming?UiText.Get(accountSync?"同步中":"确认中"):"";}}
            public string Name {get;private set;}
            public BitmapSource Thumbnail {get;private set;}
            public event PropertyChangedEventHandler PropertyChanged;
            internal async void Load() {
                if(requested||resources==null||Entry.reward==null||!Entry.reward.HasIdentity)return;
                requested=true;
                var presentation=resources.Resolve(Entry.reward);
                var thumbnail=presentation.Thumbnail.Value;
                var name=await presentation.Name;
                if(name!=null&&name!=Name) {
                    Name=name;
                    if(PropertyChanged!=null)PropertyChanged(this,new PropertyChangedEventArgs("Name"));
                }
                Thumbnail=await thumbnail;
                if(Thumbnail!=null&&PropertyChanged!=null)PropertyChanged(this,new PropertyChangedEventArgs("Thumbnail"));
            }
            public string Type {
                get {
                    if(Entry.reward==null||string.IsNullOrEmpty(Entry.reward.assetType))return "—";
                    switch(Entry.reward.assetType.ToLowerInvariant()) {
                        case "character_skin":return UiText.Get("角色");
                        case "accessory":return UiText.Get("配件");
                        case "emote":return UiText.Get("表情");
                        default:return Entry.reward.assetType;
                    }
                }
            }
            internal static string SourceKey(ClaimEntry entry) {return entry.IsChest?"chest":entry.source;}
            public string Source {
                get {
                    switch(SourceKey(Entry)) {
                        case "chest":return UiText.Get("宝箱");
                        case SynthesisPlan.Upgrade:return UiText.Get("升阶合成");
                        case "same-tier-synthesis":return UiText.Get("平阶合成");
                        default:return UiText.Get("来源未知");
                    }
                }
            }
            public Brush NameColor {get{return RarityColor(theme,Entry.reward==null?null:Entry.reward.rarity);}}
            internal void RefreshAppearance() {
                if(Entry.reward==null)Name=UiText.Get("宝箱奖励");
                if(PropertyChanged!=null)PropertyChanged(this,new PropertyChangedEventArgs(null));
            }
            internal void SetConfirming(bool pending) {
                if(confirming==pending)return;
                confirming=pending;
                if(PropertyChanged!=null)PropertyChanged(this,new PropertyChangedEventArgs("ConfirmationText"));
            }
            internal void SetAccountSync(bool syncing) {
                if(accountSync==syncing)return;
                accountSync=syncing;
                if(PropertyChanged!=null)PropertyChanged(this,new PropertyChangedEventArgs("ConfirmationText"));
            }
            internal bool Matches(ClaimEntry next,RewardResources source) {
                return ReferenceEquals(resources,source)&&SameReceipt(Entry,next);
            }
            internal static bool SameReceipt(ClaimEntry entry,ClaimEntry next) {
                var previous=entry.reward;var reward=next.reward;
                return entry.operationId==next.operationId&&entry.receivedAt==next.receivedAt&&
                    entry.IsChest==next.IsChest&&(entry.IsChest||entry.source==next.source)&&
                    (previous==null||reward==null?previous==reward:
                        previous.assetId==reward.assetId&&previous.assetName==reward.assetName&&previous.assetType==reward.assetType&&previous.rarity==reward.rarity);
            }
        }
        sealed class InstanceView {
            internal string[] claimSyncReceipts=Array.Empty<string>();
            internal RuntimeStore store;
            internal ActivityLog activityLog;
            internal bool activityReading,needsLegacyReceipt;
            internal string activityIdentity;
            internal List<ActivityRecord> displayedLogs;
            internal ObservableCollection<ActivityRecord> fullLogs,filteredLogs,visibleLogs;
            internal bool separateLogResults,separateHarvestResults;
            internal string[] logSearchText;
            internal string logQuery,logLanguage;
            internal ClaimHistory.Ledger ledger;
            internal string ledgerPath;
            internal long ledgerLength;
            internal DateTime ledgerWritten;
            internal ObservableCollection<HarvestRow> recentHarvest,fullHarvestHistory,filteredHarvestHistory;
            internal HarvestProjection harvestProjection;
            internal string harvestQuery="",harvestSource="";
            internal bool HasHarvestFilter {get{return harvestSource.Length>0||!string.IsNullOrWhiteSpace(harvestQuery);}}
            internal int harvestPage,rewardPeriod,boundHarvestPageSize;
            internal double harvestOffset;
            internal bool followLog=true;
            internal DiagnosticSession diagnostics;
            internal string notice;
            internal bool noticeIsSuccess;
            internal string busyAction;
            internal string busyCommandId;
            internal string unconfirmedCommand;
            internal string unconfirmedAction;
            internal string unconfirmedSession;
            internal string startupError;
            internal bool startupElevation;
            internal Status lastDisplayedStatus;
            internal long noticeUntil;
            internal bool noticeActionFailure;
            internal string noticeStatusAt;
            internal int savedTarget=2000;
            internal int savedRate=100;
            internal bool invalidReplenishment;
            internal string runAction="start";
            internal bool autoRun;
            internal bool autoRunAttempted;
            internal readonly AlertTracker alerts=new AlertTracker();
            internal bool busy;
        }
        InstanceView active;
        readonly Dictionary<string,InstanceView> views=new Dictionary<string,InstanceView>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string,RewardResources> rewardResources=new Dictionary<string,RewardResources>(StringComparer.OrdinalIgnoreCase);
        internal bool UseRewardResources;
        internal bool ReadActivityInBackground;
        internal Func<Uri,int,Task<byte[]>> DownloadRewardResource;
        readonly RuntimeStore install;
        readonly bool managed;
        bool choosingInstance,exiting,startingInstances,startupInProgress,unconfigured;
        int instanceSelection;
        int commandDepth;
        RuntimeStore store {get{return active.store;}set{active.store=value;}}
        ActivityLog activityLog {get{return active.activityLog;}set{active.activityLog=value;}}
        List<ActivityRecord> displayedLogs {get{return active.displayedLogs;}set{active.displayedLogs=value;}}
        bool followLog {get{return active.followLog;}set{active.followLog=value;}}
        DiagnosticSession diagnostics {get{return active.diagnostics;}set{active.diagnostics=value;}}
        string notice {get{return active.notice;}set{active.notice=value;}}
        bool noticeIsSuccess {get{return active.noticeIsSuccess;}set{active.noticeIsSuccess=value;}}
        string busyAction {get{return active.busyAction;}set{active.busyAction=value;}}
        string busyCommandId {get{return active.busyCommandId;}set{active.busyCommandId=value;}}
        string unconfirmedCommand {get{return active.unconfirmedCommand;}set{active.unconfirmedCommand=value;}}
        string unconfirmedAction {get{return active.unconfirmedAction;}set{active.unconfirmedAction=value;}}
        string unconfirmedSession {get{return active.unconfirmedSession;}set{active.unconfirmedSession=value;}}
        string startupError {get{return active.startupError;}set{active.startupError=value;}}
        bool startupElevation {get{return active.startupElevation;}set{active.startupElevation=value;}}
        Status lastDisplayedStatus {get{return active.lastDisplayedStatus;}set{active.lastDisplayedStatus=value;}}
        long noticeUntil {get{return active.noticeUntil;}set{active.noticeUntil=value;}}
        bool noticeActionFailure {get{return active.noticeActionFailure;}set{active.noticeActionFailure=value;}}
        string noticeStatusAt {get{return active.noticeStatusAt;}set{active.noticeStatusAt=value;}}
        int savedTarget {get{return active.savedTarget;}set{active.savedTarget=value;}}
        int savedRate {get{return active.savedRate;}set{active.savedRate=value;}}
        string runAction {get{return active.runAction;}set{active.runAction=value;}}
        bool autoRun {get{return active.autoRun;}set{active.autoRun=value;}}
        bool autoRunAttempted {get{return active.autoRunAttempted;}set{active.autoRunAttempted=value;}}
        public readonly Window Window;
        readonly Size fullMinimum;
        Size fullSize;
        const double DefaultMiniWidth=480;
        double miniWidth=DefaultMiniWidth;
        bool mini;
        readonly bool verifyIdentity;
        public bool Busy {get{return active.busy;}} public bool AllowExit;
        internal bool TrayExitEnabled {get {return trayExit!=null&&trayExit.Enabled;}}
        bool selecting,exitOnClose;
        internal Func<RuntimeIdentity,string> InspectIdentity=RuntimeIdentity.Inspect;
        bool startupEnabled;
        ReleaseNotes releaseNotes;
        ReleaseNotesDialog releaseNotesDialog;
        readonly ReleaseNotesFeed releaseNotesFeed;
        internal Window ReleaseNotesWindow {get {return releaseNotesDialog==null?null:releaseNotesDialog.Window;}}
        internal Func<bool> ReadStartup=()=>false;
        internal Action<bool> WriteStartup=enabled=>{};
        DispatcherTimer timer; Mutex mutex; EventWaitHandle showEvent; bool ownsMutex;
        public Func<Status> ReadStatus; public Action<string> DispatchOverride;
        internal Func<bool> ConfirmReset;
        internal bool AutoShowReleaseNotes;
        internal Func<CancellationToken,Task<string>> ReleaseNotesCheck;
        internal Func<CancellationToken,Task<UpdateInfo>> UpdateCheck;
        internal Func<UpdateInfo,Action<int>,CancellationToken,Task<string>> UpdateDownload=(info,progress,token)=>UpdateInstaller.Download(info,AppDomain.CurrentDomain.BaseDirectory,progress,token);
        internal Func<string,Process> InstallUpdate=UpdateInstaller.Launch;
        Process updaterProcess;
        internal Action<string> OpenUpdatePage=url=>{Process.Start(new ProcessStartInfo(url){UseShellExecute=true});};
        readonly CancellationTokenSource remoteCancellation=new CancellationTokenSource();
        bool checkingUpdates,downloadingUpdate,launchingUpdate,disposed; UpdateInfo update; string updateStage;
        internal Func<long> ReadClock=()=>RuntimeStore.Now;
        internal int ControlTimeoutMs=40000;
        readonly UiTheme theme;
        AppearanceSettings appearance;
        internal Task InitialBackground {get;private set;}
        int backgroundRequest;
        readonly bool preview;
        public Panel(RuntimeStore initialStore,bool preview=false,bool managed=false) {
            this.preview=preview;
            this.managed=managed;
            UseRewardResources=!preview;
            ReadActivityInBackground=!preview;
            install=initialStore.InstanceId==null?initialStore:new RuntimeStore(initialStore.BaseRoot);
            releaseNotesFeed=new ReleaseNotesFeed(install);
            var releases=new GitHubReleases();
            UpdateCheck=releases.CheckUpdate;
            if(!preview)ReleaseNotesCheck=ReleaseNotesFeed.Check;
            verifyIdentity=!preview;
            active=GetView(initialStore);
            appearance=AppearanceSettings.Read(install);
            UiText.Language=appearance.language;
            theme=new UiTheme(appearance.theme,appearance.language);
            Window=theme.Parse(Resources.Text("Panel.xaml"));
            foreach(var name in new[]{"RemoveFirstInstance","RemoveSecondInstance","AddInstanceButton"})
                theme.Attach((ToolTip)E<Button>(name).ToolTip);
            BindAppearance();
            InitialBackground=RestoreBackground();
            fullMinimum=new Size(Window.MinWidth,Window.MinHeight);
            fullSize=new Size(Window.Width,Window.Height);
            BindWindowLayout();
            E<Border>("RootSurface").SizeChanged+=(s,e)=>LayoutNavigation(e.NewSize.Width);
            E<Image>("LilyCluster").Source=ReadDecoration("lily-spray.png");
            var flower=ReadDecoration("lily-front.png");
            E<Image>("LilySingle").Source=flower;
            E<Image>("LilyCardButterfly").Source=ReadDecoration("lily-glow.png");
            UpdateTitleIcon(VisualTreeHelper.GetDpi(Window));
            BindSilentStartup();
            BindAlerts();
            BindCloseBehavior();
            BindPages();
            BindAnnouncements();
            Window.SourceInitialized+=(s,e)=>{
                HwndSource.FromHwnd(new WindowInteropHelper(Window).Handle).AddHook(ResizeHitTest);
                UpdateTitleIcon(VisualTreeHelper.GetDpi(Window));
            };
            Window.DpiChanged+=(s,e)=>{
                UpdateTitleIcon(e.NewDpi);
                if(movingWindow)Window.Dispatcher.BeginInvoke(new Action(FitCurrentMonitor));
                else ScheduleScreenFit();
            };
             if(!preview) {
                var startup=new LogonStartup(System.Reflection.Assembly.GetExecutingAssembly().Location,managed?install:store);
                ReadStartup=()=>startup.Enabled;WriteStartup=startup.SetEnabled;
            }
            E<CheckBox>("StartupCheckBox").Click+=(s,e)=>SetStartup(E<CheckBox>("StartupCheckBox").IsChecked==true);
            E<CheckBox>("AutoRunCheckBox").Click+=(s,e)=>SetAutoRun(E<CheckBox>("AutoRunCheckBox").IsChecked==true);
            E<CheckBox>("AutoUpgradeSynthesisCheckBox").Click+=(s,e)=>
                SetAutoUpgradeSynthesis(E<CheckBox>("AutoUpgradeSynthesisCheckBox").IsChecked==true);
            ReadStatus=()=>store.ReadWorkerStatus("status.json");
            E<CheckBox>("AutoRunCheckBox").IsChecked=autoRun;
            E<ComboBox>("ReserveTarget").ItemsSource=Preference.ReserveTargets.Select(v=>new ComboBoxItem {Content=v.ToString("N0"),Tag=v}).ToArray();
            E<ComboBox>("ClickerRate").ItemsSource=Preference.ClickerRates.Select(v=>new ComboBoxItem {Content=v.ToString("N0"),Tag=v}).ToArray();
            ShowReplenishmentRange();
            RestoreSelection();
            BindParameters("ReserveTarget");
            BindParameters("ClickerRate");
            var focusVisual=(Style)Window.FindResource("PanelKeyboardFocusVisual");
            Window.AddHandler(Keyboard.PreviewGotKeyboardFocusEvent,new KeyboardFocusChangedEventHandler((s,e)=>{
                var element=e.NewFocus as FrameworkElement;
                if(element==null||element.FocusVisualStyle==null)return;
                // Framework WPF can resolve its default style from theme resources before consulting this window.
                var source=DependencyPropertyHelper.GetValueSource(element,FrameworkElement.FocusVisualStyleProperty).BaseValueSource;
                if(source==BaseValueSource.Default||source==BaseValueSource.DefaultStyle||source==BaseValueSource.DefaultStyleTrigger)
                    element.SetCurrentValue(FrameworkElement.FocusVisualStyleProperty,focusVisual);
            }),true);
            foreach(var name in new[]{"StartButton","MiniStartButton"})
                E<Button>(name).Click+=async(s,e)=>{if(E<Button>("StartButton").IsEnabled) {if(runAction=="choose")await ChooseProgram();else await UserAction(runAction);}};
            foreach(var name in new[]{"ResetPendingButton","MiniResetPendingButton"})
                E<Button>(name).Click+=async(s,e)=>await ResetPending();
            foreach(var name in new[]{"RecheckButton","MiniRecheckButton"})
                E<Button>(name).Click+=async(s,e)=>{
                    if(Busy)return;
                    try {await Act("recheck",store.PendingHash());}
                    catch(Exception error) {SetNotice(error.Message);}
                };
            E<Button>("BrowseAppButton").Click+=async(s,e)=>await ChooseProgram();
            E<Button>("AddInstanceButton").Click+=async(s,e)=>await ChooseProgram(additional:true);
            foreach(var name in new[]{"RemoveFirstInstance","RemoveSecondInstance"})
                E<Button>(name).Click+=async(s,e)=>{
                    var id=(string)((Button)s).Tag;
                    if(id!=null)await RemoveSelectedInstance(current=>
                        ConfirmationDialog.ForRemoval(Window,current).Show()==ConfirmationChoice.Primary,id);
                };
            E<Button>("NavigationMenu").Click+=(s,e)=>{
                navigationOpen=!navigationOpen;LayoutNavigation(E<Border>("RootSurface").ActualWidth);
            };
            E<Button>("BrowseAppButton").ToolTipOpening+=(s,e)=>{if(!E<Button>("BrowseAppButton").IsMouseOver)e.Handled=true;};
            foreach(var name in new[]{"MiniAvailableValue","MiniTotalValue","MiniClaimsValue"})
                E<TextBlock>(name).ToolTipOpening+=ShowClippedNumberToolTip;
            if(managed) {
                foreach(var name in new[]{"FirstInstanceTab","SecondInstanceTab","MiniFirstInstanceTab","MiniSecondInstanceTab"}) {
                    var tab=E<Button>(name);
                    var label=name.StartsWith("Mini",StringComparison.Ordinal)?(TextBlock)tab.Content:
                        E<TextBlock>(name.Replace("Tab","Label"));
                    tab.ToolTipOpening+=(s,e)=>e.Handled=!IsTextClipped(label);
                    tab.Click+=(s,e)=>SelectInstance((string)tab.Tag);
                    var rename=new MenuItem();
                    rename.Click+=(s,e)=>RenameInstance((string)tab.Tag);
                    tab.ContextMenu=new ContextMenu {Style=(Style)Window.FindResource("InstanceContextMenu"),
                        ItemContainerStyle=(Style)Window.FindResource("InstanceMenuItem"),Items={rename}};
                    theme.Attach(tab.ContextMenu);
                    theme.ReferenceText(rename,HeaderedItemsControl.HeaderProperty,"重命名");
                }
            }
            foreach(var name in new[]{"ViewModeButton","MiniViewModeButton"})
                E<Button>(name).Click+=(s,e)=>ToggleView();
            foreach(var name in new[]{"MinimizeButton","MiniMinimizeButton"})
                E<Button>(name).Click+=(s,e)=>Window.WindowState=WindowState.Minimized;
            foreach(var name in new[]{"CloseButton","MiniCloseButton"})
                E<Button>(name).Click+=async(s,e)=>await RequestClose();
            Text("VersionLabel","v"+Updates.DisplayVersion);
            var notesButton=E<Button>("ReleaseNotesButton");
            if(ReleaseNotes.Valid(Updates.BuildVersion)) {
                E<TextBlock>("VersionLabel").Visibility=Visibility.Collapsed;
                notesButton.Visibility=Visibility.Visible;
                notesButton.Click+=(s,e)=>ShowReleaseNotes(manual:true);
            }
            UpdateCaption("检查更新");
            ApplyUpdateHint();
            E<Button>("UpdateButton").Click+=async(s,e)=>await UpdateAction();
            E<Button>("ProjectHomeButton").Click+=(s,e)=>OpenProjectLink(Updates.ProjectUrl);
            E<Button>("ReleasesButton").Click+=(s,e)=>OpenProjectLink(Updates.ReleasesUrl);
            E<Button>("FeedbackButton").Click+=(s,e)=>ShowFeedback();
            E<Button>("QuickFeedbackButton").Click+=(s,e)=>ShowFeedback();
            E<Button>("ExportDiagnosticsButton").Click+=async(s,e)=>await ExportLogs();
            foreach(var name in new[]{"TitleGrip","MiniTitleGrip"})
                E<FrameworkElement>(name).MouseLeftButtonDown+=(s,e)=>{
                    if(e.ClickCount==2) Window.WindowState=Window.WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized;
                    else if(e.LeftButton==MouseButtonState.Pressed) Window.DragMove();
                };
            Window.Closing+=(s,e)=>{SaveWindowLayout();if(!AllowExit){e.Cancel=true;Window.Dispatcher.BeginInvoke(new Action(async()=>await RequestClose()));}};
            Window.Closed+=(s,e)=>Life("closed");
            Window.ContentRendered+=async(s,e)=>{
                if(disposed)return;
                Life("visible");
                if(!preview) {
                    FitCurrentMonitor();
                    if(AutoShowReleaseNotes)ShowReleaseNotes();
                }
                await StartBackgroundTasks();
            };
            if(managed) {
                var entries=Instances.Managed(install);
                var entry=entries.FirstOrDefault(item=>item.id==(initialStore.InstanceId??""))??entries[0];
                Activate(entry.Open(install));
            }
            var path=managed?Instances.SavedPath(active.store.Root):preview?null:Platform.Discover(store);SetPath(path);
            if(ReadMiniView())ApplyView(true);
            Refresh();
        }
        void UpdateTitleIcon(DpiScale dpi) {
            var image=E<Image>("AppIcon");
            var pixels=(int)Math.Ceiling(image.Width*dpi.DpiScaleX);
            image.Source=ReadHelperIcon(pixels);
        }
        static BitmapSource ReadDecoration(string name) {
            using(var stream=System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream(name)) {
                return BitmapFrame.Create(stream,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
            }
        }
        static BitmapSource ReadHelperIcon(int pixels) {
            using(var stream=System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("helper.ico")) {
                var decoder=new IconBitmapDecoder(stream,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
                var frames=decoder.Frames.OrderBy(frame=>frame.PixelWidth);
                return frames.FirstOrDefault(frame=>frame.PixelWidth>=pixels)??frames.Last();
            }
        }
        void BindAppearance() {
            var themeSelect=E<ComboBox>("ThemeSelect");
            var languageSelect=E<ComboBox>("LanguageSelect");
            SelectTag(themeSelect,appearance.theme);
            SelectTag(languageSelect,appearance.language);
            var opacity=E<Slider>("BackgroundOpacity");
            opacity.Value=appearance.Opacity;
            opacity.ValueChanged+=(s,e)=>SaveMaterialOpacity();
            themeSelect.SelectionChanged+=(s,e)=>{if(e.Source==themeSelect)SaveStyleSelection();};
            languageSelect.SelectionChanged+=(s,e)=>{if(e.Source==languageSelect)SaveStyleSelection();};
            E<Button>("BackgroundReset").IsEnabled=!string.IsNullOrEmpty(appearance.background);
            E<Button>("BackgroundChoose").Click+=async(s,e)=>{
                var dialog=new Microsoft.Win32.OpenFileDialog {Title=UiText.Get("选择背景图片"),Filter=UiText.Get(
                    "图片文件|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff"),CheckFileExists=true};
                if(dialog.ShowDialog(Window)==true)await ChangeBackground(dialog.FileName);
            };
            E<Button>("BackgroundReset").Click+=async(s,e)=>await ChangeBackground(null);
        }
        static string SelectedTag(ComboBox box) {return (string)((ComboBoxItem)(box.SelectedItem??box.Items[0])).Tag;}
        static void SelectTag(ComboBox box,string key) {
            box.SelectedItem=box.Items.Cast<ComboBoxItem>().FirstOrDefault(item=>(string)item.Tag==key)??box.Items[0];
        }
        bool restoringAppearance;
        void SaveStyleSelection() {
            if(restoringAppearance)return;
            var themeSelect=E<ComboBox>("ThemeSelect");
            var languageSelect=E<ComboBox>("LanguageSelect");
            var updated=appearance.Copy();
            updated.theme=SelectedTag(themeSelect);updated.language=SelectedTag(languageSelect);
            if(updated.theme==appearance.theme&&updated.language==appearance.language)return;
            var languageChanged=updated.language!=appearance.language;
            if(!SaveAppearance(updated)) {
                restoringAppearance=true;
                try {SelectTag(themeSelect,appearance.theme);SelectTag(languageSelect,appearance.language);}
                finally {restoringAppearance=false;}
                return;
            }
            UiText.Language=updated.language;
            theme.Apply(updated.theme,updated.language);
            UpdateTrayAppearance();
            if(languageChanged) {
                UpdateCaption(updateCaption);
                ShowReplenishmentRange();
                RenderAnnouncements();
                ShowPageNotice();
                var follow=E<Button>("FollowLog");
                follow.ToolTip=UiText.Get(followLog?"暂停日志滚动":"恢复日志滚动");
                LayoutNavigation(E<Border>("RootSurface").ActualWidth);
                foreach(var name in new[]{"ActivityRecords","LogEntries","FilteredLogEntries"})
                    foreach(ActivityRecord row in E<ItemsControl>(name).Items)row.RefreshLanguage();
                if(!unconfigured)ShowLogEntries();
            }
            PaintInstances();
            foreach(var name in new[]{"HarvestRecords","HarvestHistory","FilteredHarvestHistory"})
                foreach(HarvestRow row in E<ItemsControl>(name).Items)row.RefreshAppearance();
            foreach(var view in views.Values)view.harvestProjection=null;
            Refresh();
            if(languageChanged)UiTheme.InvalidateViewMeasure(Window);
        }
        void SaveMaterialOpacity() {
            if(restoringAppearance||E<Border>("CustomBackground").Background==null)return;
            var slider=E<Slider>("BackgroundOpacity");
            var updated=appearance.Copy();
            updated.opacity=(int)Math.Round(slider.Value);
            if(updated.Opacity==appearance.Opacity)return;
            if(!SaveAppearance(updated)) {
                restoringAppearance=true;
                try {slider.Value=appearance.Opacity;} finally {restoringAppearance=false;}
            }
            ApplyBackgroundMaterial(true);
        }
        bool SaveAppearance(AppearanceSettings updated) {
            try {install.Write(AppearanceSettings.FileName,updated);appearance=updated;return true;}
            catch(Exception) {SetNotice("外观设置未能保存，请重试。");return false;}
        }
        async Task RestoreBackground() {
            if(string.IsNullOrEmpty(appearance.background))return;
            var request=++backgroundRequest;
            var path=appearance.background;
            var image=await Task.Run(()=>Wallpaper.Read(path)).ConfigureAwait(false);
            await Window.Dispatcher.InvokeAsync(()=>{
                if(!disposed&&request==backgroundRequest)ShowBackground(image);
            }).Task.ConfigureAwait(false);
        }
        internal async Task ChangeBackground(string path) {
            var request=++backgroundRequest;
            var image=path==null?null:await Task.Run(()=>Wallpaper.Read(path));
            if(disposed||request!=backgroundRequest)return;
            if(path!=null&&image==null) {
                SetNotice("无法打开这张图片，请选择其他图片。");
                return;
            }
            var updated=appearance.Copy();updated.background=path;
            if(!SaveAppearance(updated))return;
            ShowBackground(image);
            E<Button>("BackgroundReset").IsEnabled=path!=null;
        }
        void ShowBackground(Wallpaper image) {
            var layer=E<Border>("CustomBackground");
            layer.Background=image==null?null:new ImageBrush(image.Original){Stretch=Stretch.UniformToFill};
            layer.Visibility=image==null?Visibility.Collapsed:Visibility.Visible;
            FrostedBorder.SetBackdrop(E<Border>("RootSurface"),image==null?null:new Backdrop(layer,image.Blurred));
            ApplyBackgroundMaterial(image!=null);
        }
        void ApplyBackgroundMaterial(bool hasImage) {
            E<StackPanel>("BackgroundOpacityRow").Visibility=hasImage?Visibility.Visible:Visibility.Collapsed;
            E<TextBlock>("BackgroundOpacityValue").Text=appearance.Opacity+"%";
            theme.SetMaterial(hasImage,appearance.Opacity);
        }
        bool exportingLogs;
        internal Func<string> ChooseLogExportPath;
        internal Action<string> RevealLogExport=SelectExportInExplorer;
        static void SelectExportInExplorer(string path) {
            var explorer=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe");
            using(Process.Start(new ProcessStartInfo(explorer,"/select,\""+Path.GetFullPath(path)+"\"") {UseShellExecute=false})) { }
        }
        internal readonly FeedbackDialog.ClipboardState FeedbackClipboard=new FeedbackDialog.ClipboardState();
        readonly Dictionary<string,FeedbackDialog.ExportState> feedbackExports=
            new Dictionary<string,FeedbackDialog.ExportState>(StringComparer.OrdinalIgnoreCase);
        bool ExportBusy() {
            FeedbackDialog.ExportState state;
            return exportingLogs||feedbackExports.TryGetValue(store.Root,out state)&&state.Busy;
        }
        FeedbackDialog.Target FeedbackTarget(string name,RuntimeStore target,string warning=null) {
            FeedbackDialog.ExportState state;
            if(!feedbackExports.TryGetValue(target.Root,out state))
                feedbackExports[target.Root]=state=new FeedbackDialog.ExportState();
            return new FeedbackDialog.Target(name,target,!managed,state,warning:warning);
        }
        FeedbackDialog.Target[] FeedbackTargets() {
            if(!managed)return new[]{FeedbackTarget(UiText.Get("桌宠 1"),store)};
            Instances.ManagedEntry[] entries;
            try {entries=Instances.Managed(install);}
            catch {entries=null;}
            if(entries==null||!entries.Any(entry=>entry.id==(store.InstanceId??"")))
                return new[]{FeedbackTarget(UiText.Get("当前实例"),store,"实例列表读取失败，仅显示当前实例。")};
            return entries.Select(entry=>{
                try {return FeedbackTarget(entry.DisplayName,entry.id==(store.InstanceId??"")?store:entry.Open(install));}
                catch {return new FeedbackDialog.Target(entry.DisplayName,null,false,id:entry.id);}
            }).ToArray();
        }
        void ShowFeedback() {
            if(exportingLogs)return;
            try {
                var dialog=new FeedbackDialog(Window,FeedbackTargets(),store.InstanceId??"",install.FilePath("feedback"),
                    target=>{
                        InstanceView view;
                        return views.TryGetValue(target.Root,out view)?view.diagnostics:null;
                    },OpenUpdatePage,RevealLogExport,FeedbackClipboard,ChooseLogExportPath);
                dialog.Show();
            } catch(Exception error) {SetNotice(UiText.Format("无法打开反馈窗口：{0}",error.Message));}
        }
        internal async Task ExportLogs() {
            if(ExportBusy()||managed&&unconfigured)return;
            var button=E<Button>("ExportDiagnosticsButton");
            var collector=diagnostics;
            exportingLogs=true;
            button.IsEnabled=E<Button>("FeedbackButton").IsEnabled=E<Button>("QuickFeedbackButton").IsEnabled=false;
            try {
                var dialog=FeedbackDialog.SaveDialog();
                var output=ChooseLogExportPath!=null?ChooseLogExportPath():dialog.ShowDialog(Window)==true?dialog.FileName:null;
                if(string.IsNullOrEmpty(output))return;
                var overwrite=File.Exists(output);
                await Task.Run(()=>collector.Export(output,overwrite));
                string message="日志已保存。";
                try {RevealLogExport(output);}
                catch(Exception) {message="日志已保存，未能在资源管理器中定位。";}
                if(!disposed&&collector==diagnostics)SetNotice(message);
            } catch(Exception error) {
                if(!disposed&&collector==diagnostics)SetNotice("日志保存失败："+error.Message);
            } finally {
                exportingLogs=false;
                if(!disposed) {
                    E<Button>("FeedbackButton").IsEnabled=E<Button>("QuickFeedbackButton").IsEnabled=true;
                    button.IsEnabled=!managed||!unconfigured;
                }
            }
        }
        InstanceView GetView(RuntimeStore target) {
            InstanceView view;
            if(views.TryGetValue(target.Root,out view))return view;
            var preference=target.Read<Preference>("preferences.json");
            view=new InstanceView {store=target,activityLog=new ActivityLog(target.FilePath("events.jsonl"),120)};
            if(preference!=null) {
                view.autoRun=preference.autoRun;
                try {
                    var effective=preference.ForReplenishment();
                    view.savedTarget=effective.reserveTarget;view.savedRate=effective.clickerRate;
                } catch(InvalidOperationException) {
                    view.invalidReplenishment=true;
                    view.notice="储备目标或补充速度配置无效，请重新保存。";
                }
            }
            view.diagnostics=new DiagnosticSession(target,"panel",background:verifyIdentity);
            try {
                view.diagnostics.Sample=view.diagnostics.Observe;
                views.Add(target.Root,view);
            } catch {view.diagnostics.Dispose();throw;}
            return view;
        }
        IEnumerable<RuntimeStore> ManagedStores() {
            return Instances.Managed(install).Select(entry=>entry.Open(install));
        }
        void Activate(RuntimeStore target,Instances.ManagedEntry[] entries=null) {
            RememberHarvestOffset();
            active=GetView(target);
            restoringHarvestFilters=true;
            try {
                E<ComboBox>("RewardPeriod").SelectedIndex=active.rewardPeriod;
                SelectTag(E<ComboBox>("RewardHistorySource"),active.harvestSource);
                E<TextBox>("HarvestSearch").Text=active.harvestQuery;
            } finally {restoringHarvestFilters=false;}
            unconfigured=managed&&Instances.SavedPath(target.Root)==null&&!target.Exists("pending.json");
            ReadStatus=()=>target.ReadWorkerStatus("status.json");
            E<CheckBox>("AutoRunCheckBox").IsChecked=autoRun;
            RestoreSelection();
            SetPath(Instances.SavedPath(target.Root));
            var follow=E<Button>("FollowLog");
            follow.Tag=followLog?null:"paused";
            follow.ToolTip=UiText.Get(followLog?"暂停日志滚动":"恢复日志滚动");
            ShowPageNotice();
            PaintInstances(entries);
            Refresh();
        }
        internal void SelectInstance(string id) {
            if(commandDepth!=0||choosingInstance||exiting||id==(store.InstanceId??""))return;
            var entries=Instances.Managed(install);
            var entry=entries.FirstOrDefault(item=>item.id==id);
            if(entry==null)return;
            CommitParameterEditing();
            instanceSelection++;
            Activate(entry.Open(install),entries);
        }
        void PaintInstances(Instances.ManagedEntry[] currentEntries=null) {
            if(!managed)return;
            var entries=currentEntries??Instances.Managed(install);
            var both=entries.Length==2;
            UpdateInstanceTabsVisibility();
            E<Button>("AddInstanceButton").Visibility=both?Visibility.Collapsed:Visibility.Visible;
            E<Grid>("SecondInstanceGroup").Visibility=both?Visibility.Visible:Visibility.Collapsed;
            for(int index=0;index<2;index++) {
                var entry=index<entries.Length?entries[index]:null;
                var button=E<Button>(index==0?"FirstInstanceTab":"SecondInstanceTab");
                var miniButton=E<Button>(index==0?"MiniFirstInstanceTab":"MiniSecondInstanceTab");
                var remove=E<Button>(index==0?"RemoveFirstInstance":"RemoveSecondInstance");
                remove.Visibility=both?Visibility.Visible:Visibility.Collapsed;
                remove.Tag=entry==null?null:entry.id;
                var caption=entry==null?"":entry.DisplayName;
                AutomationProperties.SetName(remove,UiText.Format("删除实例 {0}",caption));
                E<TextBlock>(index==0?"FirstInstanceLabel":"SecondInstanceLabel").Text=caption;
                ((TextBlock)miniButton.Content).Text=caption;
                foreach(var tab in new[]{button,miniButton}) {
                    bool visible=entry!=null&&(tab==button||both);
                    tab.IsEnabled=visible;
                    tab.Tag=entry==null?null:entry.id;
                    tab.ToolTip=entry==null?null:caption;
                    AutomationProperties.SetName(tab,caption);
                    tab.Visibility=visible?Visibility.Visible:Visibility.Collapsed;
                    bool selected=entry!=null&&entry.id==(store.InstanceId??"");
                    if(selected)tab.SetResourceReference(Control.BackgroundProperty,"AccentTint");
                    else if(tab==button)tab.SetResourceReference(Control.BackgroundProperty,"PageLabelMaterial");
                    else tab.ClearValue(Control.BackgroundProperty);
                    tab.SetResourceReference(Control.ForegroundProperty,selected?"AccentInk":"Ink");
                    if(tab==button)tab.SetResourceReference(Control.BorderBrushProperty,selected?"AccentEdge":"Line");
                }
            }
        }
        void UpdateInstanceTabsVisibility() {
            var show=managed&&!E<ListBoxItem>("GlobalSettingsNav").IsSelected;
            E<StackPanel>("InstanceTabs").Visibility=E<Border>("InstanceDivider").Visibility=
                show?Visibility.Visible:Visibility.Collapsed;
            E<RowDefinition>("InstanceTabsRow").Height=new GridLength(show?38:0);
        }
        void RefreshUnconfigured() {
            foreach(var name in new[]{"AvailableValue","ClaimsValue","TotalValue","LeftTime","RightTime"})Text(name,"—");
            HistoricalNumbers(null,false);
            Text("CountCaption","");
            ShowHarvest(null);
            E<ItemsControl>("ActivityRecords").ItemsSource=null;
            Text("SnapshotLabel","等待配置");Text("StatusLabel","未配置");
            ShowRunDetails("尚未找到桌宠程序","请选择已安装的 WuwaTappo.exe。");
            Text("AppPathText","选择桌宠程序");
            Text("InstanceTitle","Wuwa Tappo Helper");
            E<Button>("BrowseAppButton").ToolTip=null;
            E<Button>("BrowseAppButton").IsEnabled=true;
            runAction="choose";E<Button>("StartButton").Content=UiText.Get("选择程序");E<Button>("StartButton").Tag=runAction;E<Button>("StartButton").IsEnabled=!startingInstances;
            E<Button>("ResetPendingButton").Visibility=Visibility.Collapsed;
            E<Button>("RecheckButton").Visibility=Visibility.Collapsed;
            E<Border>("StatusPill").Background=theme.Brush("#EAE7E1");
            E<Border>("LeftFill").Width=E<Border>("RightFill").Width=0;
            E<ItemsControl>("LogEntries").ItemsSource=null;
            E<ItemsControl>("FilteredLogEntries").ItemsSource=null;
            E<TextBlock>("LogEmpty").Visibility=Visibility.Visible;
            E<TextBox>("LogSearch").IsEnabled=false;
            E<FrameworkElement>("ActivityEmpty").Visibility=Visibility.Visible;
            E<CheckBox>("AutoRunCheckBox").IsChecked=false;
            E<CheckBox>("AutoRunCheckBox").IsEnabled=false;
            E<FrameworkElement>("FullParameters").Visibility=Visibility.Collapsed;
            E<FrameworkElement>("MiniSettingsCard").Visibility=Visibility.Collapsed;
            E<Button>("ExportDiagnosticsButton").IsEnabled=false;
            PresentMiniStatus("未配置","尚未选择桌宠程序","",false,false,false,false);
        }
        internal async Task RemoveSelectedInstance(Func<string,bool> confirm,string id=null) {
            if(!managed||Busy||commandDepth!=0||choosingInstance||startingInstances||startupInProgress||exiting)return;
            choosingInstance=true;
            try {
                var entries=Instances.Managed(install);
                if(entries.Length!=2)throw new InvalidOperationException("至少保留一个实例。");
                var entry=entries.Single(item=>item.id==(id??store.InstanceId??""));
                var target=entry.Open(install);
                if(target.Exists("pending.json"))throw new InvalidOperationException("请先核对待确认操作，再删除实例。");
                if(!confirm(entry.DisplayName))return;
                if(entry.id!=(store.InstanceId??"")) {
                    CommitParameterEditing();
                    Activate(target);
                }
                if(Alive(ReadStatus()))await Act("stop-background");
                if(Alive(ReadStatus()))throw new InvalidOperationException("后台尚未退出，实例仍保留。");
                var removed=active;
                removed.diagnostics.Dispose();
                RuntimeStore remaining;
                bool cleanupComplete;
                try {
                    if(!removed.diagnostics.Finished)throw new InvalidOperationException("实例日志尚未停止写入，请稍后重试。");
                    remaining=Instances.Remove(install,target,out cleanupComplete);
                } catch {
                    removed.diagnostics=new DiagnosticSession(target,"panel",background:verifyIdentity);
                    removed.diagnostics.Sample=removed.diagnostics.Observe;
                    throw;
                }
                Activate(remaining);
                views.Remove(target.Root);
                feedbackExports.Remove(target.Root);
                if(!cleanupComplete)SetNotice("实例已移除，部分历史文件尚未清理。");
                if(verifyIdentity) try {
                    var startup=new LogonStartup(Platform.Executable,install);
                    startup.MigrateLegacy(new[]{new LogonStartup(Platform.Executable,target)},allowEnable:false);
                } catch(Exception error) {SetNotice("实例已移除，但旧开机启动项未能清理："+error.Message);}
            } catch(Exception error) {if(!noticeActionFailure||notice!=error.Message)SetNotice(error.Message);}
            finally {choosingInstance=false;Refresh();TryOpenAlert();}
        }
        string PickProgram(Window owner=null) {
            var dialog=new Microsoft.Win32.OpenFileDialog {Title=UiText.Get("选择已安装的 WuwaTappo.exe"),
                Filter="Wuwa Tappo (WuwaTappo.exe)|WuwaTappo.exe",CheckFileExists=true};
            return dialog.ShowDialog(owner??Window)==true?dialog.FileName:null;
        }
        async Task ChooseProgram(bool additional=false) {
            if(choosingInstance||Busy||startingInstances||startupInProgress||exiting)return;
            choosingInstance=true;
            try {
                if(!additional) {await ChoosePath(true);return;}
                var entries=Instances.Managed(install);
                if(entries.Length!=1)return;
                var used=new HashSet<string>(entries.Select(entry=>Instances.SavedPath(entry.Open(install).Root))
                    .Where(path=>path!=null).Select(Instances.Key),StringComparer.OrdinalIgnoreCase);
                string discovered=null;
                try {discovered=await Task.Run(()=>Platform.Discover(install,path=>!used.Contains(Instances.Key(path))));}
                catch(IOException) { }
                catch(UnauthorizedAccessException) { }
                catch(System.Security.SecurityException) { }
                if(disposed)return;
                RuntimeStore added=null;
                var form=MakeAdditionDialog(entries[0],discovered,result=>added=result);
                if(form.Show()==ConfirmationChoice.Primary)ActivateAddedInstance(added);
            } catch(Exception error) {SetNotice(error.Message);Refresh();}
            finally {choosingInstance=false;TryOpenAlert();}
        }
        internal ConfirmationDialog MakeAdditionDialog(Instances.ManagedEntry existing,string discovered,Action<RuntimeStore> added) {
            var defaultName=Instances.NextDefaultName(existing);
            var suggestion=UiText.DefaultPetName(defaultName);
            return ConfirmationDialog.ForAddition(Window,suggestion,discovered,PickProgram,(name,path)=>{
                var useDefault=string.Equals(name.Trim(),suggestion,StringComparison.Ordinal);
                added(Instances.Add(install,path,useDefault?defaultName:name,useDefault));
            });
        }
        internal void AddInstance(string path) {
            ActivateAddedInstance(Instances.Add(install,path));
        }
        void ActivateAddedInstance(RuntimeStore added) {
            Activate(added);
            if(verifyIdentity)MigrateStartup();
        }
        internal async Task DiscoverManagedOnOpen() {
            if(!managed||Platform.ValidPath(Instances.SavedPath(store.Root))||store.Exists("pending.json")||
                !WorkerOwnership.CanStart(store))return;
            var view=active;
            startingInstances=true;
            try {
                var target=view.store;
                var path=await Task.Run(()=>Platform.Discover(target,candidate=>!Instances.PathTaken(install,target,candidate)));
                if(!disposed&&path!=null) {
                    Instances.ReplacePath(install,target,path);
                    if(ReferenceEquals(view,active))Activate(target);
                }
            } catch(Exception error) {SetNotice(view,error.Message);}
            finally {startingInstances=false;if(!disposed)Refresh();}
        }
        void RenameInstance(string id) {
            if(!managed||id==null||Busy||commandDepth!=0||choosingInstance||startingInstances||startupInProgress||exiting)return;
            choosingInstance=true;
            try {
                var entry=Instances.Managed(install).FirstOrDefault(item=>item.id==id);
                if(entry==null)return;
                var name=ConfirmationDialog.RenameInstance(Window,entry.DisplayName);
                if(name==null||name==entry.DisplayName)return;
                Instances.Rename(install,entry.Open(install),name);
                PaintInstances();
                RefreshTray();
            } catch(Exception error) {SetNotice(error.Message);}
            finally {choosingInstance=false;TryOpenAlert();}
        }
        async Task AutoRunInstances() {
            startingInstances=true;
            try {
                foreach(var target in ManagedStores().ToArray()) {
                    while(!disposed&&(commandDepth!=0||choosingInstance))await Task.Delay(50);
                    if(disposed||exiting)return;
                    if(Instances.SavedPath(target.Root)==null)continue;
                    var selection=instanceSelection;
                    var previous=active;
                    if(!ReferenceEquals(previous,GetView(target)))Activate(target);
                    var task=AutoRunOnOpen();
                    if(startupInProgress&&commandDepth==0&&!ReferenceEquals(previous,active))Activate(previous.store);
                    await task;
                    if(selection==instanceSelection&&!ReferenceEquals(previous,active))Activate(previous.store);
                }
            } finally {
                startingInstances=false;
                if(!disposed)Refresh();
            }
        }
        internal void MigrateStartup() {
            if(!managed)return;
            var executable=System.Reflection.Assembly.GetExecutingAssembly().Location;
            var global=new LogonStartup(executable,install);
            try {global.MigrateLegacy(ManagedStores().Select(target=>new LogonStartup(executable,target)),
                allowEnable:install.Read<bool?>("global-startup-choice.json")!=false);}
            catch(Exception error){SetNotice("旧开机启动项未能迁移："+error.Message);}
        }
        bool ReadMiniView() {
            try {return (managed?install:store).Read<bool>(ViewModeFile);}
            catch(Exception) {return false;}
        }
        void ToggleView() {
            SaveWindowLayout();
            try {(managed?install:store).Write(ViewModeFile,!mini);}
            catch(Exception) {SetNotice("未能保存窗口模式，请重试。");Refresh();return;}

            var previousButton=E<Button>(mini?"MiniViewModeButton":"ViewModeButton");
            bool restoreFocus=previousButton.IsKeyboardFocused;
            var handle=new WindowInteropHelper(Window).Handle;
            NativeRect bounds;
            Forms.Screen screen=null;
            Point? center=null;
            if(Window.IsVisible&&GetWindowRect(handle,out bounds)) {
                screen=Forms.Screen.FromHandle(handle);
                center=new Point((bounds.left+(double)bounds.right)/2,(bounds.top+(double)bounds.bottom)/2);
            }
            if(mini)miniWidth=Window.Width;else fullSize=new Size(Window.Width,Window.Height);
            applyingLayout=true;
            try {
                Window.WindowState=WindowState.Normal;
                ApplyView(!mini);
                Refresh();
                if(screen!=null&&!RestoreWindowLayout())FitViewOnScreen(screen.WorkingArea,center);
            } finally {applyingLayout=false;}
            if(restoreFocus)E<Button>(mini?"MiniViewModeButton":"ViewModeButton").Focus();
        }
        void ApplyView(bool compact) {
            mini=compact;
            RefreshAnnouncementIndicators();
            E<RowDefinition>("ToolbarRow").Height=new GridLength(mini?46:51);
            E<Border>("RootSurface").CornerRadius=new CornerRadius(mini?20:18);
            E<Border>("ToolbarMaterialSurface").CornerRadius=mini?new CornerRadius(19,19,0,0):new CornerRadius(17,17,0,0);
            foreach(var name in new[]{"FullToolbar","FullWorkspace"})
                E<FrameworkElement>(name).Visibility=mini?Visibility.Collapsed:Visibility.Visible;
            foreach(var name in new[]{"MiniToolbar","MiniViewport"})
                E<FrameworkElement>(name).Visibility=mini?Visibility.Visible:Visibility.Collapsed;

            // Each view hosts the same chest and parameter controls.
            MoveViewContent("FullChestHost","MiniChestHost");
            MoveViewContent("FullTargetHost","MiniTargetHost");
            MoveViewContent("FullSpeedHost","MiniSpeedHost");
            var chest=E<Border>("ChestArea");
            chest.Padding=mini?new Thickness(11,8,11,8):new Thickness(17,9,17,9);
            E<Grid>("ChestHeader").Margin=new Thickness(0,0,0,mini?6:9);
            var leftSlot=E<StackPanel>("LeftChestSlot");var rightSlot=E<StackPanel>("RightChestSlot");
            Grid.SetColumnSpan(leftSlot,mini?1:2);Grid.SetColumnSpan(rightSlot,mini?1:2);
            Grid.SetColumn(rightSlot,mini?1:0);Grid.SetRow(rightSlot,mini?0:1);
            leftSlot.Margin=mini?new Thickness(0,0,16,0):new Thickness(0);
            rightSlot.Margin=mini?new Thickness(16,0,0,0):new Thickness(0,15,0,0);
            E<TextBlock>("ChestHeading").FontSize=mini?13:16;
            foreach(var name in new[]{"LeftTime","RightTime"}) {
                var time=E<TextBlock>(name);
                time.FontSize=mini?13:19;
                time.FontFamily=mini?Window.FontFamily:new FontFamily("Bahnschrift");
            }
            E<TextBlock>("ChestCostCaption").Visibility=mini?Visibility.Collapsed:Visibility.Visible;
            E<Grid>("TargetEditor").Height=E<Grid>("SpeedEditor").Height=mini?32:36;
            foreach(var name in new[]{"ReserveTarget","ClickerRate"}) {
                var editor=E<ComboBox>(name);
                if(mini) {
                    var padding=editor.Padding;
                    padding.Right=25;
                    editor.Padding=padding;
                }
                else editor.ClearValue(Control.PaddingProperty);
            }

            Window.SizeToContent=mini?SizeToContent.Height:SizeToContent.Manual;
            Window.ResizeMode=mini?ResizeMode.CanResize:ResizeMode.CanResizeWithGrip;
            Window.MaxHeight=double.PositiveInfinity;
            Window.MinWidth=mini?MiniMinimumWidth:fullMinimum.Width;
            Window.MinHeight=mini?0:fullMinimum.Height;
            Window.Width=mini?miniWidth:fullSize.Width;
            if(!mini)Window.Height=fullSize.Height;
            E<ScrollViewer>(mini?"MiniViewport":"MainViewport").ScrollToHome();
        }
        void MoveViewContent(string full,string compact) {
            var from=E<Border>(mini?full:compact);
            var to=E<Border>(mini?compact:full);
            var child=from.Child;
            from.Child=null;to.Child=child;
        }
        void FitCurrentMonitor() {
            var handle=new WindowInteropHelper(Window).Handle;
            if(disposed||handle==IntPtr.Zero||!Window.IsVisible||Window.WindowState!=WindowState.Normal)return;
            FitViewOnScreen(Forms.Screen.FromHandle(handle).WorkingArea);
        }
        void FitViewOnScreen(System.Drawing.Rectangle area,Point? center=null,WindowPlacement saved=null) {
            var handle=new WindowInteropHelper(Window).Handle;
            var dpi=VisualTreeHelper.GetDpi(Window);
            var width=area.Width/dpi.DpiScaleX;
            var height=area.Height/dpi.DpiScaleY;
            Window.MinWidth=Math.Min(mini?MiniMinimumWidth:fullMinimum.Width,width);
            Window.MinHeight=mini?0:Math.Min(fullMinimum.Height,height);
            if(mini)Window.MaxHeight=Math.Max(Window.MinHeight,height);
            else if(saved!=null||Window.Height>height)Window.Height=Math.Min(saved==null?Window.Height:saved.height.Value,height);
            if(saved!=null||Window.Width>width)Window.Width=Math.Min(saved==null?Window.Width:saved.width,width);
            Window.UpdateLayout();
            NativeRect bounds;
            if(!GetWindowRect(handle,out bounds))return;
            var pixelWidth=bounds.right-bounds.left;
            var pixelHeight=bounds.bottom-bounds.top;
            var left=center.HasValue?CenterCoordinate(center.Value.X,pixelWidth):bounds.left;
            var top=center.HasValue?CenterCoordinate(center.Value.Y,pixelHeight):bounds.top;
            if(saved!=null&&!center.HasValue) {
                var origin=saved.Origin(area,dpi);
                left=(int)origin.X;
                top=(int)origin.Y;
            }
            left=ClampCoordinate(left,area.Left,area.Right,pixelWidth);
            top=ClampCoordinate(top,area.Top,area.Bottom,pixelHeight);
            if(left!=bounds.left||top!=bounds.top)
                SetWindowPos(handle,IntPtr.Zero,left,top,0,0,0x0001|0x0004|0x0010); // NOSIZE, NOZORDER, NOACTIVATE
        }
        static int CenterCoordinate(double center,int length) {
            var leading=center-length/2.0;
            // Opposite tie directions make even-to-odd and odd-to-even view changes reversible.
            return (int)(length%2==0?Math.Ceiling(leading):Math.Floor(leading));
        }
        [StructLayout(LayoutKind.Sequential)]
        struct NativeRect {internal int left,top,right,bottom;}
        [DllImport("user32.dll")]
        static extern bool GetWindowRect(IntPtr window,out NativeRect rect);
        [DllImport("user32.dll")]
        static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")]
        static extern bool SetWindowPos(IntPtr window,IntPtr after,int x,int y,int width,int height,uint flags);
        static void ShowClippedNumberToolTip(object sender,ToolTipEventArgs e) {
            var value=(TextBlock)sender;
            e.Handled=!value.IsMouseOver||!IsTextClipped(value);
        }
        internal static bool IsTextClipped(TextBlock value) {
            return IsTextClipped(value,value.Text,value.ActualWidth);
        }
        internal static bool IsTextClipped(FrameworkElement value,string text,double available) {
            var dpi=VisualTreeHelper.GetDpi(value);
            var measure=new TextBlock {Text=text,FontFamily=TextElement.GetFontFamily(value),FontSize=TextElement.GetFontSize(value),
                FontWeight=TextElement.GetFontWeight(value),FontStretch=TextElement.GetFontStretch(value),
                FontStyle=TextElement.GetFontStyle(value),Language=value.Language};
            TextOptions.SetTextFormattingMode(measure,TextOptions.GetTextFormattingMode(value));
            VisualTreeHelper.SetRootDpi(measure,dpi);
            measure.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
            return measure.DesiredSize.Width-available>0.5/dpi.DpiScaleX;
        }
        void PresentMiniStatus(string label,string message,string detail,bool busy,bool waiting,bool alert,bool canConfirm) {
            var indicator=E<TextBlock>("MiniStatusLabel");
            indicator.Text=UiText.Display(busy?message:label);
            indicator.Tag=busy||waiting||alert?"attention":label=="运行中"?"running":null;
            if(busy) {
                // Keep an existing alert and its dimensions while an operation is in flight.
                indicator.ToolTip=detail==message||string.IsNullOrWhiteSpace(detail)?null:UiText.Display(detail);
                return;
            }
            indicator.ToolTip=waiting&&!alert?UiText.Display(message)+(string.IsNullOrWhiteSpace(detail)||detail==message?"":"\n"+UiText.Display(detail)):null;
            var heading=E<TextBlock>("MiniAlertMessage");
            var explanation=E<TextBlock>("MiniDetailMessage");
            heading.Text=UiText.Display(message);
            explanation.Text=UiText.Display(detail);
            var hasHeading=!string.IsNullOrWhiteSpace(heading.Text);
            var hasExplanation=!string.IsNullOrWhiteSpace(explanation.Text);
            heading.Visibility=hasHeading?Visibility.Visible:Visibility.Collapsed;
            explanation.Visibility=hasExplanation?Visibility.Visible:Visibility.Collapsed;
            explanation.Margin=new Thickness(0,hasHeading?3:0,0,0);
            E<Button>("MiniResetPendingButton").Visibility=canConfirm?Visibility.Visible:Visibility.Collapsed;
            E<Border>("MiniAlert").Visibility=canConfirm||alert&&(hasHeading||hasExplanation)?Visibility.Visible:Visibility.Collapsed;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct NativePoint {
            internal int x,y;
            internal NativePoint(int x,int y) {this.x=x;this.y=y;}
        }
        [StructLayout(LayoutKind.Sequential)]
        struct MinMaxInfo {
            internal NativePoint reserved,maxSize,maxPosition,minTrackSize,maxTrackSize;
        }
        IntPtr ResizeHitTest(IntPtr hwnd,int message,IntPtr wParam,IntPtr lParam,ref bool handled) {
            const int wmGetMinMaxInfo=0x0024;
            if(message==wmGetMinMaxInfo) {
                var screen=Forms.Screen.FromHandle(hwnd);
                var area=screen.WorkingArea;
                var info=(MinMaxInfo)Marshal.PtrToStructure(lParam,typeof(MinMaxInfo));
                info.maxPosition=new NativePoint(area.Left-screen.Bounds.Left,area.Top-screen.Bounds.Top);
                info.maxSize=new NativePoint(area.Width,area.Height);
                // Native resize tracking uses device pixels, while WPF window limits use DIPs.
                var source=HwndSource.FromHwnd(hwnd);
                var target=source==null?null:source.CompositionTarget;
                if(target!=null) {
                    var minimum=target.TransformToDevice.Transform(new Vector(Window.MinWidth,Window.MinHeight));
                    info.minTrackSize=new NativePoint((int)Math.Ceiling(minimum.X),(int)Math.Ceiling(minimum.Y));
                    if(mini&&Window.ActualHeight>0) {
                        var height=target.TransformToDevice.Transform(new Vector(0,Window.ActualHeight)).Y;
                        info.minTrackSize.y=info.maxTrackSize.y=(int)Math.Round(height);
                    }
                }
                Marshal.StructureToPtr(info,lParam,false);
                handled=true;
                return IntPtr.Zero;
            }
            const int wmEnterSizeMove=0x0231,wmExitSizeMove=0x0232,wmDisplayChange=0x007e,wmSettingChange=0x001a,spiSetWorkArea=0x002f;
            if(message==wmEnterSizeMove)movingWindow=true;
            if(message==wmExitSizeMove) {movingWindow=false;RememberWindowBounds(hwnd);}
            if(message==wmDisplayChange||message==wmSettingChange&&wParam.ToInt64()==spiSetWorkArea)ScheduleScreenFit();
            if(message==wmExitSizeMove&&mini) {
                // WPF switches SizeToContent to Manual during native resizing, including side drags.
                Window.Dispatcher.BeginInvoke(new Action(()=>{
                    if(!disposed&&mini)Window.SizeToContent=SizeToContent.Height;
                }));
            }
            const int wmNcHitTest=0x0084;
            if(message!=wmNcHitTest||Window.WindowState!=WindowState.Normal||Window.ActualWidth==0||Window.ActualHeight==0)return IntPtr.Zero;

            // The screen coordinates in WM_NCHITTEST are signed, including on secondary monitors.
            long position=lParam.ToInt64();
            Point point=Window.PointFromScreen(new Point((short)position,(short)(position>>16)));
            double right=Window.ActualWidth-point.X,bottom=Window.ActualHeight-point.Y;
            if(point.X<0||point.Y<0||right<=0||bottom<=0)return IntPtr.Zero;

            const double border=7,corner=22;
            const int htLeft=10,htRight=11,htTop=12,htTopLeft=13,htTopRight=14,htBottom=15,htBottomLeft=16,htBottomRight=17;
            int hit;
            if(mini) {
                if(point.X<border)hit=htLeft;
                else if(right<border)hit=htRight;
                else return IntPtr.Zero;
            }
            else if(point.Y<border) hit=point.X<corner?htTopLeft:right<corner?htTopRight:htTop;
            else if(bottom<border) hit=point.X<corner?htBottomLeft:right<corner?htBottomRight:htBottom;
            else if(point.X<border) hit=point.Y<corner?htTopLeft:bottom<corner?htBottomLeft:htLeft;
            else if(right<border) hit=point.Y<corner?htTopRight:bottom<corner?htBottomRight:htRight;
            else return IntPtr.Zero;

            handled=true;
            return new IntPtr(hit);
        }
        public T E<T>(string name) where T:class { var value=Window.FindName(name) as T; if(value==null) throw new InvalidOperationException("界面元素缺失："+name);return value; }
        void Text(string name,string text) { E<TextBlock>(name).Text=UiText.Display(text); }
        bool navigationOpen;
        void LayoutNavigation(double width) {
            bool full=width>=940;
            if(full)navigationOpen=false;
            var sidebar=E<Border>("Sidebar");
            var expanded=full||navigationOpen;
            E<ColumnDefinition>("NavigationColumn").Width=new GridLength(full?152:56);
            E<Button>("NavigationMenu").Visibility=full?Visibility.Collapsed:Visibility.Visible;
            Grid.SetColumnSpan(sidebar,navigationOpen?2:1);
            sidebar.Width=expanded?152:56;
            E<Image>("LilyCluster").Visibility=expanded?Visibility.Visible:Visibility.Collapsed;
            E<Image>("LilySingle").Visibility=expanded?Visibility.Collapsed:Visibility.Visible;
            // Compensate for the sidebar's right-only border in the icon rail.
            var borderOffset=sidebar.BorderThickness.Right;
            E<Grid>("SidebarContent").Margin=expanded?new Thickness(12,16,12,15):new Thickness(7+borderOffset,16,7-borderOffset,15);
            foreach(ListBoxItem item in E<ListBox>("Navigation").Items) {
                var children=((StackPanel)item.Content).Children;
                var label=children.OfType<TextBlock>().First();
                label.Visibility=expanded?Visibility.Visible:Visibility.Collapsed;
                ((FrameworkElement)children[0]).Margin=new Thickness(0,0,expanded?9:0,0);
                item.Padding=expanded?new Thickness(10,0,10,0):new Thickness(0);
                item.HorizontalContentAlignment=expanded?HorizontalAlignment.Stretch:HorizontalAlignment.Center;
                AutomationProperties.SetName(item,label.Text);
                item.ToolTip=expanded?null:label.Text;
            }
        }
        void BindPages() {
            var navigation=E<ListBox>("Navigation");
            var tabs=E<TabControl>("RecordTabs");
            var follow=E<Button>("FollowLog");
            navigation.SelectionChanged+=(s,e)=>{
                if(e.Source!=navigation)return;
                RememberHarvestOffset();
                foreach(ListBoxItem item in navigation.Items)
                    E<FrameworkElement>((string)item.Tag).Visibility=item.IsSelected?Visibility.Visible:Visibility.Collapsed;
                UpdateInstanceTabsVisibility();
                if((string)navigation.SelectedValue=="GlobalSettingsPage"&&!HasUnreadAnnouncements&&latestVersion!=null)
                    E<ScrollViewer>("GlobalSettingsScroll").ScrollToBottom();
                if((string)navigation.SelectedValue=="SettingsPage")Refresh();
                if((string)navigation.SelectedValue=="ActivityPage"||(string)navigation.SelectedValue=="Overview")
                    ShowActivity(lastDisplayedStatus,active.activityIdentity);
                if((string)navigation.SelectedValue=="HarvestPage"||(string)navigation.SelectedValue=="Overview") {
                    if(managed&&unconfigured)ShowHarvest(null);
                    else RefreshTotal();
                }
                if(navigationOpen) {
                    navigationOpen=false;
                    LayoutNavigation(E<Border>("RootSurface").ActualWidth);
                    E<Button>("NavigationMenu").Focus();
                }
            };
            E<Button>("TitleSettingsButton").Click+=(s,e)=>navigation.SelectedValue="GlobalSettingsPage";
            E<Button>("RecordDetails").Click+=(s,e)=>{
                navigation.SelectedValue=tabs.SelectedValue;
                ((ListBoxItem)navigation.SelectedItem).Focus();
            };
            tabs.SelectionChanged+=(s,e)=>{
                var viewport=tabs.Template.FindName("RecordViewport",tabs) as ScrollViewer;
                if(viewport!=null)viewport.ScrollToTop();
            };
            var rewardPeriod=E<ComboBox>("RewardPeriod");
            rewardPeriod.SelectionChanged+=(s,e)=>{
                if(restoringHarvestFilters||e.Source!=rewardPeriod||rewardPeriod.SelectedIndex<0)return;
                active.rewardPeriod=rewardPeriod.SelectedIndex;
                active.harvestPage=0;active.harvestOffset=0;
                RecordViewport(HarvestHistoryList,"HarvestHistoryViewport").ScrollToTop();
                if(managed&&unconfigured)ShowHarvest(null);
                else RefreshTotal();
            };
            var rewardSource=E<ComboBox>("RewardHistorySource");
            rewardSource.SelectionChanged+=(s,e)=>{
                if(restoringHarvestFilters||e.Source!=rewardSource||rewardSource.SelectedIndex<0)return;
                active.harvestSource=SelectedTag(rewardSource);
                ApplyHarvestFilters();
            };
            var harvestSearch=E<TextBox>("HarvestSearch");
            harvestSearch.TextChanged+=(s,e)=>{
                if(restoringHarvestFilters)return;
                active.harvestQuery=harvestSearch.Text;
                ApplyHarvestFilters();
            };
            E<Button>("ClearHarvestSearch").Click+=(s,e)=>{harvestSearch.Clear();harvestSearch.Focus();};
            E<Button>("PreviousHarvestPage").Click+=(s,e)=>ChangeHarvestPage(-1);
            E<Button>("NextHarvestPage").Click+=(s,e)=>ChangeHarvestPage(1);
            var pageSize=E<ComboBox>("HarvestPageSize");
            SelectTag(pageSize,HarvestPageSize.ToString(System.Globalization.CultureInfo.InvariantCulture));
            pageSize.SelectionChanged+=(s,e)=>{if(e.Source==pageSize&&!restoringAppearance)ChangeHarvestPageSize(pageSize);};
            var recentRewards=E<ItemsControl>("HarvestRecords");
            recentRewards.IsVisibleChanged+=(s,e)=>LoadHarvestRows(recentRewards);
            var logSearch=E<TextBox>("LogSearch");
            logSearch.TextChanged+=(s,e)=>ShowLogEntries(resetScroll:true);
            E<Button>("ClearLogSearch").Click+=(s,e)=>{logSearch.Clear();logSearch.Focus();};
            follow.Click+=(s,e)=>{
                followLog=!followLog;follow.Tag=followLog?null:"paused";
                follow.ToolTip=UiText.Get(followLog?"暂停日志滚动":"恢复日志滚动");
                if(followLog)RecordViewport(LogList,"LogViewport").ScrollToEnd();
            };
            E<Button>("LatestLog").Click+=(s,e)=>RecordViewport(LogList,"LogViewport").ScrollToEnd();
        }
        internal ItemsControl LogList {get{return CurrentSearchList("LogEntries","FilteredLogEntries");}}
        internal ItemsControl HarvestHistoryList {get{return CurrentSearchList("HarvestHistory","FilteredHarvestHistory");}}
        ItemsControl CurrentSearchList(string fullName,string filteredName) {
            var filtered=E<ItemsControl>(filteredName);
            return filtered.Visibility==Visibility.Visible?filtered:E<ItemsControl>(fullName);
        }
        ItemsControl SelectSearchList(string fullName,string filteredName,bool filtering) {
            var full=E<ItemsControl>(fullName);
            var filtered=E<ItemsControl>(filteredName);
            // Keep the unfiltered list's realized containers while updating the search results.
            full.Visibility=filtering?Visibility.Collapsed:Visibility.Visible;
            filtered.Visibility=filtering?Visibility.Visible:Visibility.Collapsed;
            return filtering?filtered:full;
        }
        static bool KeepFullListForClear(bool separated,int retained,int current) {
            // Small edits can reuse the visible containers. A sparse result leaves the full viewport intact.
            return separated||retained*2<current;
        }
        ScrollViewer RecordViewport(ItemsControl list,string viewportName) {
            list.ApplyTemplate();
            return (ScrollViewer)list.Template.FindName(viewportName,list);
        }
        void ShowLogEntries(bool resetScroll=false) {
            if(managed&&unconfigured)return;
            var query=E<TextBox>("LogSearch").Text.Trim();
            var recent=activityLog.Recent;
            ApplyActivitySync();
            var snapshotChanged=!ReferenceEquals(displayedLogs,recent);
            var languageChanged=active.logLanguage!=UiText.Language;
            if(snapshotChanged)active.fullLogs=active.filteredLogs=null;
            if(snapshotChanged||languageChanged)active.logSearchText=null;
            if(active.visibleLogs==null||snapshotChanged||languageChanged||active.logQuery!=query) {
                if(query.Length>0&&active.logSearchText==null)
                    active.logSearchText=recent.Select(row=>row.Level+" "+row.Time+" "+row.ModuleLabel+" "+row.Message).ToArray();
                var matches=new List<ActivityRecord>();
                for(int index=recent.Count-1;index>=0;index--)
                    if(query.Length==0||active.logSearchText[index].IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0)
                        matches.Add(recent[index]);
                var wanted=new HashSet<ActivityRecord>(matches);
                var full=active.fullLogs;
                active.separateLogResults=query.Length>0&&KeepFullListForClear(active.separateLogResults,
                    full==null?recent.Count:full.Count(wanted.Contains),recent.Count);
                var rows=active.separateLogResults?active.filteredLogs:full;
                if(rows==null)rows=new ObservableCollection<ActivityRecord>(matches);
                else {
                    // Searches preserve chronological order and keep containers for rows that still match.
                    for(int index=rows.Count-1;index>=0;index--)
                        if(!wanted.Contains(rows[index]))rows.RemoveAt(index);
                    for(int index=0;index<matches.Count;index++)
                        if(index==rows.Count||!ReferenceEquals(rows[index],matches[index]))rows.Insert(index,matches[index]);
                }
                if(active.separateLogResults)active.filteredLogs=rows;
                else active.fullLogs=rows;
                active.visibleLogs=rows;
            }
            active.logQuery=query;active.logLanguage=UiText.Language;displayedLogs=recent;
            var list=SelectSearchList("LogEntries","FilteredLogEntries",active.separateLogResults);
            var viewport=RecordViewport(list,"LogViewport");
            var offset=viewport.VerticalOffset;
            var source=active.visibleLogs;
            var sourceChanged=!ReferenceEquals(list.ItemsSource,source);
            if(sourceChanged)list.ItemsSource=source;
            E<TextBlock>("LogEmpty").Visibility=list.HasItems?Visibility.Collapsed:Visibility.Visible;
            if(resetScroll)viewport.ScrollToTop();
            else if(sourceChanged) {
                if(followLog&&query.Length==0&&E<Border>("ActivityPage").IsVisible)viewport.ScrollToEnd();
                else viewport.ScrollToVerticalOffset(offset);
            }
        }
        void ShowReplenishmentRange() {
            E<TextBlock>("ReplenishmentReserveCaption").Text=UiText.Format("储备：{0} – {1}",
                Preference.MinBruteTarget.ToString("N0"),Preference.MaxBruteTarget.ToString("N0"));
            E<TextBlock>("ReplenishmentRateCaption").Text=UiText.Format("速度：{0} – {1}",
                Preference.MinBruteRate.ToString("N0"),Preference.MaxBruteRate.ToString("N0"));
        }
        void ShowPageNotice() {
            var text=E<TextBlock>("PageNotice");
            text.Text=UiText.Display(notice);
            E<Border>("NoticeSurface").Visibility=notice!=null&&!noticeActionFailure?Visibility.Visible:Visibility.Collapsed;
        }
        void SetNotice(string message,bool success=false,bool operationFailure=false) {
            SetNotice(active,message,success,operationFailure);
        }
        void SetNotice(InstanceView view,string message,bool success=false,bool operationFailure=false) {
            view.notice=message;view.noticeIsSuccess=success;view.noticeUntil=ReadClock()+(operationFailure?12000:4500);
            view.noticeActionFailure=operationFailure;view.noticeStatusAt=view.lastDisplayedStatus==null?null:view.lastDisplayedStatus.at;
            if(ReferenceEquals(view,active))ShowPageNotice();
        }
        internal static string TimeoutMessage(string action,bool elevation) {
            switch(action) {
                case "start":return string.Join(UiText.Language=="en"?" ":"",new[]{UiText.Get("后台启动尚未确认。"),
                    UiText.Get(elevation?"如出现管理员确认窗口，请处理后等待状态更新。":"请等待状态更新。"),
                    UiText.Get("请勿重复启动；仍无响应时请导出日志。")});
                case "pause":return "未能确认后台已停止运行，可能仍在执行。请勿重复启动；请等待状态更新或导出日志。";
                case "resume":return "未能确认后台已恢复运行，操作可能已执行。请等待状态更新，勿重复启动；仍无响应时请导出日志。";
                case "stop":return "未能确认后台和桌宠已关闭，可能仍在执行。请勿重复启动；请等待状态更新或导出日志。";
                case "stop-background":case "disconnect":return "未能确认自动化已断开，后台可能仍在执行。请勿重复启动；请等待状态更新或导出日志。";
                case "reset":return "未能确认核对记录已处理，操作可能已执行。请勿重复确认或启动；请等待状态更新或导出日志。";
                default:return "操作结果尚未确认。请等待状态更新或导出日志。";
            }
        }
        string PresentationIdentity(InstanceView target,Status status) {
            var identity=WorkerOwnership.Inspect(target.store,status,InspectIdentity);
            if(identity=="identity-unavailable"&&!verifyIdentity)return "matched";
            if(identity=="matched"&&!target.diagnostics.StatusBelongs(status))return "identity-unverifiable";
            return identity;
        }
        string RecordTime(string at) {DateTimeOffset value;return DateTimeOffset.TryParse(at,out value)?value.ToLocalTime().ToString("MM-dd HH:mm:ss"):"时间未知";}
        string StatusAge(Status status) {
            DateTimeOffset at;
            if(status==null||!DateTimeOffset.TryParse(status.at,out at))return UiText.Get("更新时间未知");
            var seconds=(ReadClock()-at.ToUnixTimeMilliseconds())/1000;
            if(seconds<0)return UiText.Get("更新时间异常");
            var duration=seconds<60?UiText.Format("{0} 秒",seconds):seconds<3600?UiText.Format("{0} 分 {1} 秒",seconds/60,seconds%60):
                UiText.Format("{0} 小时 {1} 分",seconds/3600,seconds%3600/60);
            return UiText.Format("上次状态距今 {0}",duration);
        }
        void HistoricalNumbers(Status status,bool history,bool? balanceHistory=null) {
            var oldBalance=balanceHistory??history;
            Text("AvailableCaption",oldBalance?"可用次数 · 上次记录":"可用次数");
            E<Border>("HistoryTag").Visibility=oldBalance?Visibility.Visible:Visibility.Collapsed;
            E<TextBlock>("AvailableValue").SetResourceReference(TextBlock.ForegroundProperty,oldBalance?"Muted":"AccentInk");
            Text("ClaimsCaption",status!=null&&history?status.running?"领取数 · 上次记录":"上次运行领取":"本次运行领取");
            Text("ClaimsHint",history?"记录于 "+RecordTime(status==null?null:status.at):"");
            var sampleAt=status==null?null:status.at;
            if(status!=null&&status.state!=null&&status.state.time>0) {
                try {sampleAt=DateTimeOffset.FromUnixTimeMilliseconds(status.state.time).ToString("o");}catch(ArgumentOutOfRangeException) {sampleAt=null;}
            }
            Text("ReserveCaption",oldBalance?"记录于 "+RecordTime(sampleAt):"");
        }
        void RefreshTotal() {
            // Defer binding hidden harvest controls while the user is reading logs.
            if((string)E<ListBox>("Navigation").SelectedValue=="ActivityPage")return;
            // Finalization saves the ledger before clearing the journal.
            var pending=ReadPendingHarvest();
            ClaimHistory.Ledger ledger;
            string path;
            try {
                path=Instances.SavedPath(store.Root);
                var history=new ClaimHistory(store,path);
                var info=new FileInfo(history.FullPath);
                var length=info.Exists?info.Length:-1;
                var written=info.LastWriteTimeUtc;
                if(active.ledger==null||active.ledgerPath!=info.FullName||active.ledgerLength!=length||active.ledgerWritten!=written) {
                    active.ledger=history.Read();
                    active.ledgerPath=info.FullName;active.ledgerLength=length;active.ledgerWritten=written;
                }
                ledger=active.ledger;
            }
            catch {active.ledger=null;Text("TotalValue","—");Text("CountCaption","统计读取失败");ShowHarvest(null,readError:true);return;}
            Text("TotalValue",ledger.ChestTotal.ToString("N0"));Text("CountCaption","");
            ShowHarvest(ledger,appPath:path,pending:pending);
        }
        bool IsClaimSync(string operationId) {
            return active.claimSyncReceipts.Contains(operationId);
        }
        void ApplyActivitySync() {
            bool changed=false;
            foreach(var row in activityLog.Recent)changed|=row.SetAccountSync(IsClaimSync(row.operationId));
            if(changed) {active.logQuery=null;active.logSearchText=null;}
        }
        void ApplyHarvestSync(IEnumerable<HarvestRow> rows) {
            if(rows==null)return;
            foreach(var row in rows)row.SetAccountSync(row.Entry.IsChest&&IsClaimSync(row.Entry.operationId));
        }
        void UpdateClaimSync(Status status,bool healthyPending) {
            var ids=Array.Empty<string>();
            var sync=status==null?null:status.claimSync;
            if(healthyPending&&sync!=null&&sync.receiptIds!=null&&!string.IsNullOrEmpty(sync.operationId)&&status.connected==true&&status.recovering&&
               status.fault==null&&status.connectionFailure==null&&!status.retrying&&status.state!=null&&
               status.state.loggedIn&&!status.state.locked&&!string.IsNullOrEmpty(status.state.accountKey)) {
                try {
                    var journal=store.Read<Journal>("pending.json");
                    if(journal!=null&&journal.id==sync.operationId&&journal.before!=null&&journal.before.accountKey==status.state.accountKey&&
                       journal.action!=null&&(journal.action.kind=="claim"||journal.action.kind=="claim-pair"))
                        ids=sync.receiptIds;
                } catch(IOException) {} catch(UnauthorizedAccessException) {} catch(ArgumentException) {} catch(InvalidOperationException) {}
            }
            if(active.claimSyncReceipts.SequenceEqual(ids))return;
            active.claimSyncReceipts=ids;
            ApplyActivitySync();
            ApplyHarvestSync(active.recentHarvest);
            ApplyHarvestSync(active.fullHarvestHistory);
            ApplyHarvestSync(active.filteredHarvestHistory);
        }
        ClaimEntry[] ReadPendingHarvest() {
            active.needsLegacyReceipt=false;
            try {
                var journal=store.Read<Journal>("pending.json");
                if(journal!=null&&journal.action!=null) {
                    if(journal.action.kind=="claim") {
                        if(journal.claimReceipt!=null&&journal.claimReceipt.operationId==journal.id)
                            return new[]{ClaimEntry.FromReceipt(journal.id,journal.claimReceipt.receivedAt,journal.claimReceipt.reward)};
                        active.needsLegacyReceipt=true;
                        if(!ReadActivityInBackground)activityLog.Refresh();
                        var receipt=activityLog.Recent.FirstOrDefault(record=>record.confirming&&record.operationId==journal.id);
                        if(receipt!=null)return new[]{ClaimEntry.FromReceipt(journal.id,receipt.at.ToUnixTimeMilliseconds(),null)};
                    }
                    if(journal.action.kind=="claim-pair")
                        return new[]{journal.left,journal.right}.Where(slot=>slot!=null&&slot.outcome=="success")
                            .Select(slot=>ClaimEntry.FromReceipt(slot.id,slot.receivedAt,slot.reward,slot.assetId)).ToArray();
                    var synthesis=SynthesisResult.PendingHarvest(journal);
                    if(synthesis!=null)return new[]{synthesis};
                }
            } catch(Exception) {
                // Optional receipt display can retry on the next regular refresh.
            }
            return new ClaimEntry[0];
        }
        static DateTime ReceiptLocalTime(ClaimEntry entry) {
            return DateTimeOffset.FromUnixTimeMilliseconds(entry.receivedAt).LocalDateTime;
        }
        static readonly string[] Rarities={"Common","Uncommon","Rare","Epic"};
        static readonly string[] RarityChances={"90%","9.5%","0.49%","0.01%"};
        static readonly string[] RarityColors={"#427349","#375F9C","#724B99","#88602D"};
        static int RarityIndex(string rarity) {
            return Array.FindIndex(Rarities,value=>string.Equals(value,rarity,StringComparison.OrdinalIgnoreCase));
        }
        static Brush RarityColor(UiTheme theme,string rarity) {
            var index=RarityIndex(rarity);
            return theme.Brush(index<0?"#302C28":RarityColors[index]);
        }
        internal sealed class RarityRow {
            public string Label {get;set;}
            public Brush Color {get;set;}
            public Thickness Divider {get;set;}
            public string Count {get;set;}
            public string Actual {get;set;}
            public string Expected {get;set;}
        }
        sealed class HarvestProjection {
            internal ClaimHistory.Ledger ledger;
            internal ClaimEntry[] pending;
            internal RewardResources source;
            internal DateTime today;
            internal int period;
            internal bool readError;
            internal RarityRow[] rarity;
            internal ClaimEntry[] periodEntries,filtered;
            internal Task<string>[] searchNames;
            internal HashSet<ClaimEntry> confirming;
            internal string coverage,collections;
            internal bool Matches(ClaimHistory.Ledger ledger,ClaimEntry[] pending,RewardResources source,DateTime today,int period,bool error) {
                if(this.ledger!=ledger||this.source!=source||this.today!=today||this.period!=period||
                    readError!=error||this.pending.Length!=pending.Length)return false;
                for(int i=0;i<pending.Length;i++)if(!HarvestRow.SameReceipt(this.pending[i],pending[i]))return false;
                return true;
            }
        }
        InstanceView harvestDisplayed;
        bool restoringHarvestFilters;
        void RememberHarvestOffset() {
            if(harvestDisplayed==active&&HarvestHistoryList.IsVisible)
                active.harvestOffset=RecordViewport(HarvestHistoryList,"HarvestHistoryViewport").VerticalOffset;
        }
        void ShowHarvest(ClaimHistory.Ledger ledger,bool readError=false,string appPath=null,ClaimEntry[] pending=null) {
            var today=DateTimeOffset.FromUnixTimeMilliseconds(ReadClock()).LocalDateTime.Date;
            var receipts=ledger==null?Array.Empty<ClaimEntry>():ledger.receipts??Array.Empty<ClaimEntry>();
            pending=pending??Array.Empty<ClaimEntry>();
            var period=active.rewardPeriod;
            var source=receipts.Length==0&&pending.Length==0?null:RewardSource(appPath,lastDisplayedStatus);
            var projection=active.harvestProjection;
            if(projection!=null&&projection.Matches(ledger,pending,source,today,period,readError)) {
                if(harvestDisplayed!=active) {
                    AttachHarvest("HarvestRecords","RecentHarvestEmpty",active.recentHarvest,
                        readError?"暂时无法读取收获记录":"暂无收获记录");
                    if(active.HasHarvestFilter)FilterHarvest(active,projection);
                    BindHarvestPage(projection,true);
                    ShowHarvestSummary(projection);
                }
                return;
            }
            var rewards=receipts.Where(entry=>entry.reward!=null&&entry.reward.HasIdentity);
            var from=today.AddDays(period==2?-6:0);
            Func<ClaimEntry,bool> inPeriod=entry=>{
                if(period<=0)return true;
                var date=ReceiptLocalTime(entry).Date;
                return date>=from&&date<=today;
            };
            var sample=new int[Rarities.Length];
            var collections=new int[3];
            int unclassified=0;
            foreach(var entry in receipts.Where(inPeriod)) {
                int category=entry.reward==null?-1:SynthesisPlan.CategoryIndex(entry.reward.assetType);
                if(category>=0&&entry.reward.HasIdentity)collections[category]++;
                if(!entry.IsChest)continue;
                if(entry.reward==null||!entry.reward.HasResource) {unclassified++;continue;}
                if(category<0)continue;
                var index=RarityIndex(entry.reward.rarity);
                if(index<0)unclassified++;
                else sample[index]++;
            }
            var size=sample.Sum();
            var rarityRows=Rarities.Select((rarity,index)=>new RarityRow {
                    Label=rarity,Color=RarityColor(theme,rarity),Divider=new Thickness(index==0?0:1,0,0,0),
                    Count=ledger==null?"—":sample[index].ToString("N0"),
                    Actual=UiText.Format("占比 {0}",size==0?"-":((double)sample[index]/size).ToString("0.##%")),
                    Expected=UiText.Format("概率 {0}",RarityChances[index])
                }).ToArray();
            var coverage=UiText.Get("占比仅统计所选时段内已到账且稀有度已知的宝箱收集物。")+
                (unclassified>0?"\n"+UiText.Format("{0} 笔详情或稀有度缺失",unclassified.ToString("N0")):"")+
                (period<=0&&ledger!=null&&ledger.operations.Length>receipts.Length?"\n"+
                    UiText.Format("{0} 笔旧记录无明细",(ledger.operations.Length-receipts.Length).ToString("N0")):"");
            var confirmed=new HashSet<string>(ledger==null||pending.Length==0?Array.Empty<string>():ledger.operations);
            var confirming=new HashSet<ClaimEntry>(pending.Where(entry=>
                entry.receivedAt>0&&!string.IsNullOrEmpty(entry.operationId)&&confirmed.Add(entry.operationId)));
            var recent=receipts.Concat(confirming).OrderByDescending(entry=>entry.receivedAt)
                .ThenBy(entry=>entry.operationId,StringComparer.Ordinal).Take(20).ToArray();
            var periodEntries=rewards.Concat(confirming).Where(inPeriod).OrderByDescending(entry=>entry.receivedAt)
                .ThenBy(entry=>entry.operationId,StringComparer.Ordinal).ToArray();
            BindHarvest("HarvestRecords","RecentHarvestEmpty",ref active.recentHarvest,recent,source,readError?"暂时无法读取收获记录":"暂无收获记录",confirming);
            active.harvestProjection=new HarvestProjection {ledger=ledger,pending=pending,source=source,today=today,period=period,
                readError=readError,rarity=rarityRows,coverage=coverage,periodEntries=periodEntries,confirming=confirming,
                collections=collections.Sum()==0?null:UiText.Format("已获取 · 角色 {0} · 表情 {1} · 配件 {2}",
                    collections[0].ToString("N0"),collections[1].ToString("N0"),collections[2].ToString("N0"))};
            FilterHarvest(active,active.harvestProjection);
            var restoreScroll=KeepHarvestPosition(projection,period,active.harvestProjection.filtered);
            BindHarvestPage(active.harvestProjection,restoreScroll||harvestDisplayed!=active||projection!=null&&projection.period!=period);
            ShowHarvestSummary(active.harvestProjection);
        }
        void ApplyHarvestFilters() {
            active.harvestPage=0;active.harvestOffset=0;
            var projection=active.harvestProjection;
            if(projection==null)return;
            FilterHarvest(active,projection);
            BindHarvestPage(projection,true,filtersChanged:true);
            ShowHarvestPager(projection);
        }
        void FilterHarvest(InstanceView view,HarvestProjection projection) {
            var query=view.harvestQuery.Trim();
            var entries=projection.periodEntries;
            if(!view.HasHarvestFilter) {
                projection.filtered=entries;
                return;
            }
            if(query.Length>0&&projection.source!=null&&projection.searchNames==null&&entries.Length>0) {
                projection.searchNames=entries.Select(entry=>entry.reward!=null&&entry.reward.HasIdentity?
                    projection.source.Resolve(entry.reward).Name:Task.FromResult<string>(null)).ToArray();
                if(projection.searchNames.Any(name=>!name.IsCompleted))RefreshHarvestSearchNames(view,projection);
            }
            projection.filtered=entries.Where((entry,index)=>{
                if(view.harvestSource.Length>0&&HarvestRow.SourceKey(entry)!=view.harvestSource)return false;
                if(query.Length==0)return true;
                var name=projection.searchNames==null?null:projection.searchNames[index];
                var displayName=name!=null&&name.Status==TaskStatus.RanToCompletion?name.Result:null;
                return (displayName??HarvestRow.InitialName(entry)).IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0;
            }).ToArray();
        }
        async void RefreshHarvestSearchNames(InstanceView view,HarvestProjection projection) {
            try {await Task.WhenAll(projection.searchNames).ConfigureAwait(false);}
            catch { /* Unavailable labels retain their receipt names. */ }
            await Window.Dispatcher.InvokeAsync(()=>{
                if(disposed||active!=view||view.harvestProjection!=projection||string.IsNullOrWhiteSpace(view.harvestQuery))return;
                FilterHarvest(view,projection);
                BindHarvestPage(projection,false,filtersChanged:true);
                ShowHarvestPager(projection);
            });
        }
        string HarvestEmptyMessage(HarvestProjection projection) {
            if(projection.readError)return "暂时无法读取收获记录";
            if(active.HasHarvestFilter)return "未找到匹配的奖励";
            return projection.period>0?"该时段暂无收获记录":"暂无收获记录";
        }
        int HarvestPageCount(HarvestProjection projection) {
            return Math.Max(1,(projection.filtered.Length+HarvestPageSize-1)/HarvestPageSize);
        }
        void ChangeHarvestPageSize(ComboBox selector) {
            var updated=appearance.Copy();
            updated.harvestPageSize=int.Parse(SelectedTag(selector),System.Globalization.CultureInfo.InvariantCulture);
            if(updated.HarvestPageSize==HarvestPageSize)return;
            if(!SaveAppearance(updated)) {
                restoringAppearance=true;
                try {SelectTag(selector,HarvestPageSize.ToString(System.Globalization.CultureInfo.InvariantCulture));}
                finally {restoringAppearance=false;}
                return;
            }
            active.harvestPage=0;active.harvestOffset=0;
            var projection=active.harvestProjection;
            if(projection==null)return;
            BindHarvestPage(projection,true);
            ShowHarvestPager(projection);
        }
        void ChangeHarvestPage(int delta) {
            var projection=active.harvestProjection;
            if(projection==null)return;
            var page=Math.Max(0,Math.Min(active.harvestPage+delta,HarvestPageCount(projection)-1));
            if(page==active.harvestPage)return;
            active.harvestPage=page;active.harvestOffset=0;
            BindHarvestPage(projection,true);
            ShowHarvestPager(projection);
        }
        bool KeepHarvestPosition(HarvestProjection old,int period,ClaimEntry[] filtered) {
            if(old==null||old.period!=period||old.filtered.Length==0||filtered.Length==0||active.boundHarvestPageSize!=HarvestPageSize)
                return false;
            var table=HarvestHistoryList;
            var scale=VisualTreeHelper.GetDpi(table).DpiScaleY;
            // Rows have a fixed minimum height and one line of text. Use its device-rounded height.
            var rowHeight=Math.Round(34*scale)/scale;
            var offset=harvestDisplayed==active&&table.IsVisible?
                RecordViewport(table,"HarvestHistoryViewport").VerticalOffset:active.harvestOffset;
            if(active.harvestPage==0&&offset<rowHeight)return false;
            var index=Math.Min(old.filtered.Length-1,active.harvestPage*HarvestPageSize+
                Math.Min(HarvestPageSize-1,(int)(offset/rowHeight)));
            var anchor=old.filtered[index].operationId;
            var next=Array.FindIndex(filtered,row=>row.operationId==anchor);
            if(next<0||next==index)return false;
            active.harvestPage=next/HarvestPageSize;
            active.harvestOffset=(next%HarvestPageSize)*rowHeight+offset%rowHeight;
            return true;
        }
        void BindHarvestPage(HarvestProjection projection,bool restoreScroll,bool filtersChanged=false) {
            var page=Math.Min(active.harvestPage,HarvestPageCount(projection)-1);
            if(page!=active.harvestPage||active.boundHarvestPageSize!=HarvestPageSize) {
                active.harvestPage=page;active.harvestOffset=0;active.boundHarvestPageSize=HarvestPageSize;restoreScroll=true;
            }
            var slice=projection.filtered.Skip(page*HarvestPageSize).Take(HarvestPageSize).ToArray();
            var full=active.fullHarvestHistory;
            var wanted=slice.ToDictionary(entry=>entry.operationId,StringComparer.Ordinal);
            var fullCount=Math.Min(HarvestPageSize,projection.periodEntries.Length);
            active.separateHarvestResults=active.HasHarvestFilter&&KeepFullListForClear(
                active.separateHarvestResults,full==null?fullCount:full.Count(row=>wanted.ContainsKey(row.Entry.operationId)),fullCount);
            var list=SelectSearchList("HarvestHistory","FilteredHarvestHistory",active.separateHarvestResults);
            var rows=active.separateHarvestResults?active.filteredHarvestHistory:full;
            var emptyMessage=HarvestEmptyMessage(projection);
            if(filtersChanged&&rows!=null) {
                // The sorted receipts keep their relative order across filters.
                // Retain matching rows and the virtualizing panel's existing ItemsSource.
                for(int i=rows.Count-1;i>=0;i--) {
                    ClaimEntry entry;
                    if(!wanted.TryGetValue(rows[i].Entry.operationId,out entry)||!rows[i].Matches(entry,projection.source))
                        rows.RemoveAt(i);
                }
                for(int i=0;i<slice.Length;i++) {
                    var entry=slice[i];
                    if(i<rows.Count&&rows[i].Matches(entry,projection.source))rows[i].SetConfirming(projection.confirming.Contains(entry));
                    else rows.Insert(i,new HarvestRow(entry,projection.source,projection.confirming.Contains(entry),theme));
                }
                ApplyHarvestSync(rows);
                AttachHarvest(list.Name,"HarvestHistoryEmpty",rows,emptyMessage);
            } else {
                BindHarvest(list.Name,"HarvestHistoryEmpty",ref rows,slice,projection.source,emptyMessage,projection.confirming);
            }
            if(active.separateHarvestResults)active.filteredHarvestHistory=rows;
            else active.fullHarvestHistory=rows;
            if(restoreScroll) {
                var viewport=RecordViewport(list,"HarvestHistoryViewport");
                if(!filtersChanged||viewport.VerticalOffset!=active.harvestOffset)viewport.ScrollToVerticalOffset(active.harvestOffset);
            }
        }
        void ShowHarvestPager(HarvestProjection projection) {
            var pages=HarvestPageCount(projection);
            var count=projection.filtered.Length;
            Text("HarvestRecordCount",count==1?"1 条记录":UiText.Format("{0} 条记录",count.ToString("N0")));
            Text("HarvestPageNumber",(active.harvestPage+1)+" / "+pages);
            AutomationProperties.SetName(E<TextBlock>("HarvestPageNumber"),UiText.Format("第 {0} 页，共 {1} 页",active.harvestPage+1,pages));
            E<Button>("PreviousHarvestPage").IsEnabled=active.harvestPage>0;
            E<Button>("NextHarvestPage").IsEnabled=active.harvestPage+1<pages;
        }
        void ShowHarvestSummary(HarvestProjection projection) {
            E<ItemsControl>("RarityStatistics").ItemsSource=projection.rarity;
            var collections=E<TextBlock>("HarvestCollectionCounts");
            collections.Text=projection.collections??"";
            collections.Visibility=projection.collections==null?Visibility.Collapsed:Visibility.Visible;
            E<TextBlock>("HarvestHeading").ToolTip=projection.readError?UiText.Get("暂时无法读取收获统计。"):projection.coverage;
            ShowHarvestPager(projection);
            harvestDisplayed=active;
        }
        RewardResources RewardSource(string appPath,Status status) {
            if(!UseRewardResources||string.IsNullOrEmpty(appPath))return null;
            var appKey=Instances.Key(appPath);
            var locale=status!=null&&(status.identity==null||status.identity.target==appKey)?
                RewardResources.NormalizeLocale(status.petLocale):null;
            var key=appKey+":"+locale;
            RewardResources source;
            if(!rewardResources.TryGetValue(key,out source))
                rewardResources[key]=source=new RewardResources(appPath,install.FilePath("reward-resources"),DownloadRewardResource,locale);
            return source;
        }
        async Task PreloadRewardMetadata() {
            if(!UseRewardResources)return;
            try {
                var targets=managed?ManagedStores():new[]{store};
                await Task.WhenAll(targets.Select(target=>RewardSource(Instances.SavedPath(target.Root),target.ReadWorkerStatus("status.json")))
                    .Where(source=>source!=null).Distinct().Select(source=>source.PreloadMetadata()));
            } catch(Exception) {
                // A stale instance or unavailable catalog must not interrupt panel startup.
            }
        }
        void BindHarvest(string listName,string emptyName,ref ObservableCollection<HarvestRow> rows,ClaimEntry[] entries,
            RewardResources source,string emptyMessage,HashSet<ClaimEntry> confirming) {
            var prefix=0;
            var suffix=0;
            if(rows!=null) {
                var shared=Math.Min(rows.Count,entries.Length);
                while(prefix<shared&&rows[prefix].Matches(entries[prefix],source))prefix++;
                while(prefix+suffix<shared&&rows[rows.Count-1-suffix].Matches(entries[entries.Length-1-suffix],source))suffix++;
            }
            var added=entries.Length-prefix-suffix;
            var removed=rows==null?0:rows.Count-prefix-suffix;
            if(rows==null||added+removed>4) {
                rows=new ObservableCollection<HarvestRow>(entries.Select(entry=>new HarvestRow(entry,source,confirming.Contains(entry),theme)));
            } else {
                for(int i=0;i<removed;i++)rows.RemoveAt(prefix);
                for(int i=0;i<added;i++) {
                    var entry=entries[prefix+i];
                    rows.Insert(prefix+i,new HarvestRow(entry,source,confirming.Contains(entry),theme));
                }
                for(int i=0;i<entries.Length;i++)rows[i].SetConfirming(confirming.Contains(entries[i]));
            }
            ApplyHarvestSync(rows);
            AttachHarvest(listName,emptyName,rows,emptyMessage,added+removed!=0);
        }
        void AttachHarvest(string listName,string emptyName,ObservableCollection<HarvestRow> rows,string emptyMessage,bool updated=false) {
            var list=E<ItemsControl>(listName);
            var changed=!ReferenceEquals(list.ItemsSource,rows);
            if(changed)list.ItemsSource=rows;
            if(listName=="HarvestRecords"&&(changed||updated))LoadHarvestRows(list);
            Text(emptyName,emptyMessage);
            E<TextBlock>(emptyName).Visibility=rows.Count==0?Visibility.Visible:Visibility.Collapsed;
        }
        void LoadHarvestRows(ItemsControl list) {
            var rows=list.ItemsSource as ObservableCollection<HarvestRow>;
            if(!list.IsVisible||rows==null)return;
            foreach(var row in rows)row.Load();
        }
        public void SetPath(string path) {E<TextBlock>("AppPathText").Text=path??UiText.Get("选择桌宠程序");E<Button>("BrowseAppButton").ToolTip=path;
            Window.Title="Wuwa Tappo Helper";
            Text("InstanceTitle","Wuwa Tappo Helper");
        }
        void Life(string phase) { RuntimeStore.Append(store.FilePath("panel-lifecycle.log"),DateTimeOffset.Now.ToString("o")+" pid="+Process.GetCurrentProcess().Id+" "+phase+"\n"); }
        public static string InstanceKey(string root) {
            using(var sha=SHA256.Create()) using(var user=WindowsIdentity.GetCurrent())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(root.ToUpperInvariant()+"|"+user.User.Value))).Replace("-","").Substring(0,16);
        }
        public bool ClaimInstance() {
            var key=InstanceKey(managed?install.Root:store.Root);mutex=new Mutex(false,"Local\\TappoPanel-"+key);showEvent=new EventWaitHandle(false,EventResetMode.AutoReset,"Local\\TappoPanelShow-"+key);
            try {ownsMutex=mutex.WaitOne(0);} catch(AbandonedMutexException){ownsMutex=true;}
            if(!ownsMutex) showEvent.Set(); return ownsMutex;
        }
        internal void FitToWorkArea(double height) {
            if(mini)Window.MaxHeight=Math.Max(Window.MinHeight,height-40);
            else Window.Height=Math.Max(Window.MinHeight,Math.Min(Window.Height,height-40));
        }
        public void Show() {
            var restore=!Window.IsVisible||Window.WindowState==WindowState.Minimized;
            Window.ShowInTaskbar=true;Window.Show();
            if(restore)RestoreOnShow();
            Window.Activate();
            if(releaseNotesDialog!=null) {
                if(!releaseNotesDialog.Window.IsVisible)releaseNotesDialog.Window.Show();
                releaseNotesDialog.Window.Activate();
            }
            Life("restored");
        }
        void HideToTray() {
            SaveWindowLayout();
            if(releaseNotesDialog!=null)releaseNotesDialog.Window.Hide();
            Window.Hide();Window.ShowInTaskbar=false;Life("hidden-to-tray");
        }
        internal bool SilentStartup {get;private set;}
        void BindSilentStartup() {
            const string file="silent-startup.json";
            try {SilentStartup=install.Read<bool>(file);}catch(Exception) {SilentStartup=false;}
            var toggle=E<CheckBox>("SilentStartupCheckBox");
            toggle.IsChecked=SilentStartup;
            toggle.Click+=(s,e)=>{
                var enabled=toggle.IsChecked==true;
                try {
                    install.Write(file,enabled);
                    SilentStartup=enabled;
                } catch(Exception) {
                    toggle.IsChecked=SilentStartup;
                    SetNotice("设置未能保存，请重试。");
                }
            };
        }
        internal void Run(Application app,bool afterUpdate) {
            // Update confirmation requires a loaded window.
            if(!SilentStartup||afterUpdate) {app.Run(Window);return;}
            app.MainWindow=Window;
            app.Startup+=async(s,e)=>{
                Life("started-in-tray");
                await StartBackgroundTasks();
            };
            app.Run();
        }
        bool backgroundStarted;
        internal async Task StartBackgroundTasks() {
            if(disposed||backgroundStarted)return;
            backgroundStarted=true;
            var warmRewards=PreloadRewardMetadata();
            var startupAnnouncements=CheckAnnouncements();
            if(!preview) {
                if(managed) {await DiscoverManagedOnOpen();if(!disposed)await AutoRunInstances();}
                else await AutoRunOnOpen();
            }
            await Task.WhenAll(startupAnnouncements,warmRewards);
        }
        void BindCloseBehavior() {
            const string file="exit-on-close.json";
            try {exitOnClose=install.Read<bool>(file);}catch(Exception) {exitOnClose=false;}
            var choice=E<ComboBox>("CloseBehavior");
            choice.SelectedIndex=exitOnClose?1:0;
            choice.SelectionChanged+=(s,e)=>{
                if(e.Source!=choice||choice.SelectedIndex<0)return;
                var proposed=choice.SelectedIndex==1;
                if(proposed==exitOnClose)return;
                try {
                    install.Write(file,proposed);
                    exitOnClose=proposed;
                } catch(Exception) {
                    choice.SelectedIndex=exitOnClose?1:0;
                    SetNotice("关闭行为未能保存，请重试。");
                }
            };
        }
        internal Task RequestClose() {
            if(exitOnClose)return Exit();
            HideToTray();
            return Task.CompletedTask;
        }
        public void StartTimer() {
            timer=new DispatcherTimer {Interval=TimeSpan.FromSeconds(1)};
            timer.Tick+=async(s,e)=>{
                RefreshUpdateLaunch();
                if(UpdateInstaller.Requested(AppDomain.CurrentDomain.BaseDirectory)) {
                    if(!Busy&&commandDepth==0&&!startingInstances&&!startupInProgress&&!exiting&&!choosingInstance&&!(managed?ManagedStores().Any(target=>WorkerOwnership.MayBeRunning(target,target.ReadWorkerStatus("status.json"),InspectIdentity)):Alive(ReadStatus()))) {AllowExit=true;Window.Close();if(Application.Current!=null)Application.Current.Shutdown();}
                    else {SetNotice("正在等待当前操作结束并退出，以安装更新…");Refresh();}
                    return;
                }
                if(showEvent!=null&&showEvent.WaitOne(0)) Show();
                RefreshWithAlerts();await CheckAnnouncements();
            };timer.Start();
        }
        internal void SetStartup(bool enabled) {
            var previous=startupEnabled;
            try {
                WriteStartup(enabled);var actual=ReadStartup();
                if(actual!=enabled)throw new InvalidOperationException("设置未能保存，请重试。");
                startupEnabled=actual;
                if(managed)install.Write("global-startup-choice.json",enabled);
            }
            catch {startupEnabled=previous;SetNotice("未能保存开机自启设置，请重试。");}
            Refresh();
        }
        internal void SetAutoRun(bool enabled) {SetAutoRun(active,enabled);}
        void SetAutoRun(InstanceView target,bool enabled) {
            try {
                var preference=target.store.Read<Preference>("preferences.json")??new Preference {mode=Preference.UnifiedMode};
                preference.autoRun=enabled;
                target.store.Write("preferences.json",preference);
                target.autoRun=enabled;
            } catch {SetNotice(target,"未能保存自动运行设置，请重试。");}
            if(ReferenceEquals(target,active))E<CheckBox>("AutoRunCheckBox").IsChecked=autoRun;
            Refresh();
        }
        void RefreshAutoUpgradeSynthesis() {
            var preference=store.Read<Preference>("preferences.json");
            E<CheckBox>("AutoUpgradeSynthesisCheckBox").IsChecked=preference!=null&&preference.autoUpgradeSynthesis;
        }
        void SetAutoUpgradeSynthesis(bool enabled) {
            try {
                var preference=store.Read<Preference>("preferences.json")??new Preference {mode=Preference.UnifiedMode};
                preference.autoUpgradeSynthesis=enabled;
                store.Write("preferences.json",preference);
            } catch {SetNotice("未能保存自动升阶合成设置，请重试。");}
            Refresh();
        }
        internal async Task AutoRunOnOpen() {
            if(autoRunAttempted)return;autoRunAttempted=true;
            if(!autoRun||Busy||disposed)return;
            var view=active;
            try {
                Refresh();
                if(store.Exists("pending.json")||!E<Button>("StartButton").IsEnabled||runAction=="pause"||runAction=="choose")return;
                if(runAction=="start"&&(managed?Instances.SavedPath(store.Root):Platform.Discover(store))==null) {
                    SetNotice("请先选择桌宠程序，再点击“启动后台”。");Refresh();return;
                }
                await UserActionFor(view,runAction,false,automatic:true);
            } catch(Exception error) {SetNotice(view,error.Message);Refresh();}
        }
        internal void ShowReleaseNotes(string version=null,ReleaseNote[] entries=null,bool manual=false) {
            if(disposed)return;
            if(releaseNotesDialog!=null) {
                if(manual) {
                    releaseNotesDialog.ShowHistory(releaseNotes.History,releaseNotesFeed.WithCache);
                    releaseNotesDialog.Window.Activate();
                    RefreshReleaseNotes(releaseNotes.Version,releaseNotesDialog);
                }
                return;
            }
            try {
                releaseNotes=ReleaseNotes.Open(install.Root,version??Updates.BuildVersion,
                    entries??ReleaseNotesFeed.Embedded,manual);
                if(releaseNotes==null)return;
                releaseNotesDialog=new ReleaseNotesDialog(Window,releaseNotes.Version,releaseNotes.Entries.Select(releaseNotesFeed.WithCache).ToArray(),manual);
                releaseNotesDialog.Window.Closing+=(s,e)=>{
                    var dialog=(Window)s;
                    // Keep the user's foreground app when a background notes window closes.
                    if(!disposed&&!AllowExit&&Window.IsVisible&&Window.WindowState!=WindowState.Minimized&&
                        GetForegroundWindow()==new WindowInteropHelper(dialog).Handle) Window.Activate();
                };
                releaseNotesDialog.Window.Closed+=(s,e)=>{
                    try {if(!disposed&&!AllowExit)releaseNotes.MarkRead();}
                    catch {SetNotice("更新内容已关闭，但未能保存已读状态，下次打开时可能再次显示。");Refresh();}
                    finally {releaseNotes.Dispose();releaseNotes=null;releaseNotesDialog=null;}
                };
                releaseNotesDialog.Window.Show();
                RefreshReleaseNotes(releaseNotes.Version,releaseNotesDialog);
            } catch {
                if(releaseNotes!=null)releaseNotes.Dispose();releaseNotes=null;releaseNotesDialog=null;
                SetNotice("暂时无法显示更新内容，请稍后重新打开助手。");Refresh();
            }
        }
        async void RefreshReleaseNotes(string version,ReleaseNotesDialog dialog) {
            var notes=await releaseNotesFeed.Refresh(version,ReleaseNotesCheck,ReadClock(),remoteCancellation.Token).ConfigureAwait(false);
            if(notes==null)return;
            try {
                await dialog.Window.Dispatcher.InvokeAsync(()=>{
                    if(disposed||!ReferenceEquals(releaseNotesDialog,dialog))return;
                    dialog.Update(notes);
                }).Task.ConfigureAwait(false);
            } catch(OperationCanceledException) { } // The dispatcher can shut down after the request completes.
        }
        void RefreshStartup() {
            string error=null;
            try {startupEnabled=ReadStartup();}catch {error="暂时无法读取开机自启设置。";}
            var toggle=E<CheckBox>("StartupCheckBox");toggle.IsChecked=startupEnabled;toggle.IsEnabled=error==null;
            if(TrayStartup!=null) {TrayStartup.Checked=startupEnabled;TrayStartup.Enabled=error==null;}
        }
        string updateCaption,updateCheckResult;
        bool showingUpdateHint;
        void ApplyUpdateHint() {
            if(update!=null&&update.available) {
                if(latestVersion==null||Updates.ParseVersion(latestVersion)<=Updates.ParseVersion(update.version))return;
                update=null;
            }
            if(latestVersion==null&&!showingUpdateHint)return;
            showingUpdateHint=latestVersion!=null;
            E<Button>("UpdateButton").Tag=latestVersion==null?null:"update";
            ShowUpdateCheckResult(latestVersion==null?null:"发现新版 v"+latestVersion);
            UpdateCaption(latestVersion==null?"检查更新":"下载新版");
        }
        void ShowUpdateCheckResult(string result) {
            updateCheckResult=result;
            Text("UpdateCheckResult",result);
            E<TextBlock>("UpdateCheckResult").Visibility=string.IsNullOrEmpty(result)?Visibility.Collapsed:Visibility.Visible;
        }
        void UpdateCaption(string text) {
            updateCaption=text;
            ShowUpdateCheckResult(updateCheckResult);
            var button=E<Button>("UpdateButton");button.Content=UiText.Display(text);
            button.ToolTip=updateStage==null?null:UiText.Get("更新会重启助手主窗口，桌宠保留。双服后台按“自动运行”设置启动。");
        }
        void OpenProjectLink(string url) {
            try {OpenUpdatePage(url);}
            catch {SetNotice("无法打开浏览器，请手动访问 "+url);Refresh();}
        }
        void RefreshUpdateLaunch() {
            if(updaterProcess==null||!updaterProcess.HasExited)return;
            int code=updaterProcess.ExitCode;
            UpdateEvidence.Record(store.BaseRoot,updateStage,"updater-exit","exited",processId:updaterProcess.Id,exitCode:code);
            updaterProcess.Dispose();updaterProcess=null;
            if(code!=0)SetNotice("更新未完成");
            UpdateCaption("重启更新");
            E<Button>("UpdateButton").IsEnabled=true;
        }
        internal async Task UpdateAction() {
            if(checkingUpdates||downloadingUpdate||launchingUpdate||disposed)return;
            RefreshUpdateLaunch();
            if(updaterProcess!=null)return;
            var button=E<Button>("UpdateButton");
            if(updateStage!=null) {
                try {
                    launchingUpdate=true;button.IsEnabled=false;UpdateCaption("准备更新…");
                    // Until the child exits, another attempt would overwrite its running image.
                    updaterProcess=InstallUpdate(updateStage);
                    if(updaterProcess==null)UpdateCaption("重启更新");
                } catch(InvalidUpdateFilesException error) {
                    updateStage=null;UpdateCaption("重新下载");
                    SetNotice(error.Message);Refresh();
                } catch {UpdateCaption("重启更新");SetNotice("更新启动失败，请重试。");Refresh();}
                finally {launchingUpdate=false;if(!disposed&&updaterProcess==null)button.IsEnabled=true;}
                return;
            }
            if(showingUpdateHint) {
                // A cached hint never authorizes a download. Recheck the selected version online.
                var expected=latestVersion;
                await CheckForUpdates();
                if(disposed||update==null||!update.available||update.version!=expected)return;
            }
            if(update!=null&&update.available) {
                downloadingUpdate=true;button.IsEnabled=false;UpdateCaption("下载中…");
                try {
                    updateStage=await UpdateDownload(update,percent=>Window.Dispatcher.BeginInvoke(new Action(()=>{
                        if(!disposed&&downloadingUpdate)UpdateCaption("下载 "+percent+"%");
                    })),remoteCancellation.Token);
                    if(disposed)return;
                    UpdateCaption("重启更新");
                } catch(Exception error) {
                    if(disposed)return;
                    if(error is PackageMismatchException) {
                        // Retry through the existing hint confirmation path, never automatically.
                        failedPackage=update.asset;
                        latestVersion=update.version;
                        update=null;
                        showingUpdateHint=true;
                    }
                    UpdateCaption("重试下载");
                } finally {downloadingUpdate=false;if(!disposed)button.IsEnabled=true;}
            } else await CheckForUpdates();
        }
        internal async Task CheckForUpdates() {
            if(checkingUpdates||downloadingUpdate||launchingUpdate||updateStage!=null||disposed)return;
            checkingUpdates=true;showingUpdateHint=false;
            var button=E<Button>("UpdateButton");button.IsEnabled=false;ShowUpdateCheckResult(null);UpdateCaption("检查中…");
            try {
                var result=await CheckPublishedUpdate(remoteCancellation.Token);
                if(disposed)return;
                update=result;button.Tag=result.available?"update":null;
                RecordReleaseCheck(result);
                RefreshAnnouncementIndicators();
                ShowUpdateCheckResult(result.available?"发现新版 v"+result.version:"已是最新");
                UpdateCaption(result.available?"下载新版":"检查更新");
            } catch(Exception error) {
                UpdateEvidence.Record(store.BaseRoot,null,"check-update","failed",error);
                if(disposed)return;
                if(update!=null&&update.available)update=null;
                button.Tag=null;
                ShowUpdateCheckResult(error is GitHubRateLimitException?error.Message:"无法检查更新");
                UpdateCaption("检查更新");
            } finally {
                checkingUpdates=false;
                if(!disposed)button.IsEnabled=true;
            }
        }
        async Task<bool> ChoosePath(bool force) {
            try {
                var path=force?null:managed?Instances.SavedPath(store.Root):Platform.Discover(store);
                if(!Platform.ValidPath(path)) {
                    path=PickProgram();
                    if(path==null)return false;
                }
                if(!Platform.ValidPath(path))throw new InvalidOperationException("请选择 Wuwa Tappo 安装目录中的 WuwaTappo.exe。");
                var previous=Instances.SavedPath(store.Root);
                var changed=previous==null||Instances.Key(previous)!=Instances.Key(path);
                if(managed&&changed&&Instances.PathTaken(install,store,path))
                    throw new InvalidOperationException("所选桌宠已由现有实例使用。");
                await PreparePathChange(path);
                var baseRoot=managed?install.Root:AppDomain.CurrentDomain.BaseDirectory;
                if(managed) {
                    if(changed)Instances.ReplacePath(install,store,path);
                } else using(Instances.LockBindings(baseRoot)) {
                    var other=Path.Combine(baseRoot,"runtime","instances",Instances.Key(path),"config.local.json");
                    if(store.InstanceId==null&&File.Exists(other))throw new InvalidOperationException("此桌宠已有独立实例。");
                    Platform.SavePath(store,path);
                }
                if(changed)feedbackExports.Remove(store.Root);
                if(managed)Activate(store);else SetPath(path);
                if(changed) {startupError=null;active.alerts.startFailed=false;}
                if(force&&(previous==null||Instances.Key(previous)!=Instances.Key(path))) {
                    try {store.Log("program-selected");}
                    catch {SetNotice("程序位置已保存，但活动记录写入失败。");}
                }
                Refresh();return true;
            } catch(Exception error) {SetNotice(error.Message);Refresh();return false;}
        }
        internal async Task PreparePathChange(string path) {
            var previous=Instances.SavedPath(store.Root);
            if(previous!=null&&Instances.Key(previous)==Instances.Key(path))return;
            if(Busy||(!managed&&store.InstanceId!=null)||store.Exists("pending.json"))throw new InvalidOperationException("请先停止运行并核对待确认操作，再更换程序位置。");
            var status=ReadStatus();
            if(Alive(status)) {
                DateTimeOffset at;
                if(!status.paused||!status.manuallyPaused||!DateTimeOffset.TryParse(status.at,out at)||(DateTimeOffset.FromUnixTimeMilliseconds(ReadClock())-at).TotalSeconds>45)throw new InvalidOperationException("请先停止运行，等待状态确认后再更换程序位置。");
                await Act("stop-background");
                if(Alive(ReadStatus()))throw new InvalidOperationException("旧后台尚未退出，请稍后再更换程序位置。");
            }
        }
        void RestoreSelection() {
            selecting=true;
            try {
                SetParameter("ReserveTarget",savedTarget);
                SetParameter("ClickerRate",savedRate);
            } finally {selecting=false;}
        }
        void SetParameter(string name,int value) {
            var editor=E<ComboBox>(name);
            editor.SelectedItem=editor.Items.Cast<ComboBoxItem>().FirstOrDefault(item=>(int)item.Tag==value);
            editor.Text=value.ToString("N0",System.Globalization.CultureInfo.InvariantCulture);
        }
        void CommitParameterEditing() {
            var focused=Keyboard.FocusedElement as DependencyObject;
            if(focused!=null&&(E<ComboBox>("ReserveTarget").IsAncestorOf(focused)||E<ComboBox>("ClickerRate").IsAncestorOf(focused)))
                SaveParameters();
        }
        void BindParameters(string name) {
            var editor=E<ComboBox>(name);
            editor.SelectionChanged+=(s,e)=>{if(e.Source==editor&&editor.SelectedItem!=null)SaveParameters(editor);};
            editor.IsKeyboardFocusWithinChanged+=(s,e)=>{if(!editor.IsKeyboardFocusWithin&&!editor.IsDropDownOpen)SaveParameters();};
            editor.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Enter&&!editor.IsDropDownOpen) {SaveParameters();e.Handled=true;}};
        }
        static bool ReadParameter(ComboBox editor,ComboBox selected,out int value) {
            if(editor==selected&&editor.SelectedItem is ComboBoxItem) {
                value=(int)((ComboBoxItem)editor.SelectedItem).Tag;
                return true;
            }
            return int.TryParse(editor.Text,System.Globalization.NumberStyles.AllowThousands,
                System.Globalization.CultureInfo.InvariantCulture,out value);
        }
        internal void SaveParameters(ComboBox selected=null) {
            if(selecting||unconfigured)return;
            int target,rate;
            var targetEditor=E<ComboBox>("ReserveTarget");var rateEditor=E<ComboBox>("ClickerRate");
            bool targetValid=ReadParameter(targetEditor,selected,out target)&&Preference.ValidBruteTarget(target);
            bool rateValid=ReadParameter(rateEditor,selected,out rate)&&Preference.ValidBruteRate(rate);
            if(!targetValid||!rateValid) {
                RestoreSelection();
                ShowParameterError(targetValid?rateEditor:targetEditor,targetValid?"请输入 1–2,000 的整数。":"请输入 1,000–99,999,999 的整数。");
                return;
            }
            if(target==savedTarget&&rate==savedRate&&!active.invalidReplenishment)return;
            bool saved=false;
            try {
                Preference preference=null;
                try {preference=store.Read<Preference>("preferences.json");}
                catch(ArgumentException) {} catch(InvalidOperationException) {}
                preference=preference??new Preference();
                preference.mode=Preference.UnifiedMode;preference.reserveTarget=target;preference.clickerRate=rate;preference.autoRun=autoRun;
                store.Write("preferences.json",preference);
                var oldTarget=savedTarget;var oldRate=savedRate;
                savedTarget=target;savedRate=rate;active.invalidReplenishment=false;saved=true;
                if(oldTarget!=target)store.Log("reserve-target-selected",new {target=target});
                if(oldRate!=rate)store.Log("clicker-rate-selected",new {rate=rate});
            } catch(Exception error) {SetNotice(saved?"参数已保存，但活动记录写入失败。":"参数保存失败："+error.Message);}
            RestoreSelection();Refresh();
        }
        void ShowParameterError(ComboBox editor,string message) {
            message=UiText.Get(message);
            AutomationProperties.SetHelpText(editor,message);
            if(!editor.IsVisible)return;
            var tip=new ToolTip {Content=message,Background=theme.Brush("White"),Foreground=theme.Brush("#302C28"),
                BorderBrush=theme.Brush("#DDD7CE"),PlacementTarget=editor,Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom,StaysOpen=true};
            tip.IsOpen=true;
            var dismiss=new DispatcherTimer {Interval=TimeSpan.FromSeconds(4)};
            dismiss.Tick+=(s,e)=>{dismiss.Stop();tip.IsOpen=false;AutomationProperties.SetHelpText(editor,"");};
            dismiss.Start();
        }
        bool Alive(Status status) {return WorkerOwnership.MayBeRunning(store,status,InspectIdentity);}
        static string PauseAction(Status status,bool pending) {return status!=null&&(pending||status.recovering?status.manuallyPaused:status.paused)?"resume":"pause";}
        internal static void PrepareStart(RuntimeStore store) {
            using(WorkerOwnership.Acquire(store)) WorkerOwnership.CheckReservation(store);
        }
        public Task Act(string action,string pendingHash=null) {return Act(active,action,pendingHash,false);}
        async Task Act(InstanceView target,string action,string pendingHash,bool useSavedPath) {
            if(action=="start") {
                if(startupInProgress||commandDepth!=0)return;
                startupInProgress=true;
                try {await ActCore(target,action,pendingHash,useSavedPath);}
                finally {startupInProgress=false;if(!disposed)Refresh();}
                return;
            }
            commandDepth++;
            try {await ActCore(target,action,pendingHash,useSavedPath);}
            finally {commandDepth--;if(!disposed)RefreshTray();TryOpenAlert();}
        }
        internal Action<ProcessStartInfo> LaunchWorker=info=>{
            using(var process=Process.Start(info))
                if(process==null)throw new InvalidOperationException("后台未启动。");
        };
        async Task ActCore(InstanceView target,string action,string pendingHash,bool useSavedPath) {
            var targetStore=target.store;
            if(managed&&Instances.SavedPath(targetStore.Root)==null&&!targetStore.Exists("pending.json"))
                throw new InvalidOperationException("请先选择桌宠程序。");
            if(UpdateInstaller.Requested(AppDomain.CurrentDomain.BaseDirectory))throw new InvalidOperationException("助手正在退出以安装更新，请稍候。");
            if(target.busy) return;
            if(DispatchOverride!=null) {DispatchOverride(action);return;}
            if(action=="start") {
                if(useSavedPath) {
                    if(!Platform.ValidPath(Instances.SavedPath(targetStore.Root)))throw new InvalidOperationException("请先选择桌宠程序。");
                } else {
                    commandDepth++;
                    try {if(!await ChoosePath(false))return;}
                    finally {commandDepth--;TryOpenAlert();}
                }
                target.startupError=null;
                target.alerts.startFailed=false;
            }
            var readTarget=StatusReader(target);
            var session=target.diagnostics;
            string commandId=Guid.NewGuid().ToString();
            target.busyAction=action;target.busyCommandId=commandId;target.startupElevation=false;
            target.busy=true;SetNotice(target,null);Refresh();var requested=DateTimeOffset.UtcNow;
            var commandStarted=RuntimeStore.Now;string commandResult="completed";
            string targetSession=null;
            var diagnosticCommand=new Command {id=commandId,action=action,pendingHash=pendingHash};
            session.Command("command-requested",diagnosticCommand);
            try {
                if(action=="reset"&&!WorkerOwnership.MayBeRunning(targetStore,readTarget(),InspectIdentity)) {
                    using(WorkerOwnership.Acquire(targetStore)) {
                        WorkerOwnership.CheckReservation(targetStore);
                        var pending=targetStore.Read<Journal>("pending.json");
                        if(pending!=null&&pending.ReviewBlocked(readTarget(),false))
                            throw new InvalidOperationException(Journal.ReviewAccountHint);
                        var archive=targetStore.ResolvePending(pendingHash);
                        SetNotice(target,archive==null?"合成结果已确认":"记录已保留，请点击启动后台。",true);
                    }
                    return;
                }
                if(action=="start") {
                    PrepareStart(targetStore);
                    var info=new ProcessStartInfo(Platform.Executable,"--worker"+Instances.Arguments(targetStore)) {WorkingDirectory=targetStore.Root,UseShellExecute=true,WindowStyle=ProcessWindowStyle.Hidden};
                    if(!Platform.Administrator) {info.Verb="runas";target.startupElevation=true;}
                    LaunchWorker(info);
                } else {
                    WorkerOwnership.BindControl(targetStore,readTarget(),diagnosticCommand,InspectIdentity);
                    targetSession=diagnosticCommand.targetSession;
                    if(action=="resume"&&targetStore.Exists("pending.json")) throw new InvalidOperationException("存在结果未确认的操作，已阻止恢复。");
                    targetStore.Write("control.json",diagnosticCommand);
                    session.Command("command-sent",diagnosticCommand);
                }
                var until=RuntimeStore.Now+(action=="start"?75000:ControlTimeoutMs);
                string displayedResumeStage=null;
                while(RuntimeStore.Now<until) {
                    await Task.Delay(300);var status=readTarget();
                    if(action=="start") {
                        var launcher=targetStore.Read<LauncherStatus>("launcher-status.json");DateTimeOffset failed;
                        if(launcher!=null&&launcher.error!=null&&DateTimeOffset.TryParse(launcher.failedAt,out failed)&&failed>=requested)
                            throw new InvalidOperationException(launcher.error);
                    }
                    DateTimeOffset at;
                    if(status==null||!DateTimeOffset.TryParse(status.at,out at)||at<requested) continue;
                    if(targetSession!=null&&(status.identity==null||status.identity.session!=targetSession||status.commandId!=commandId))continue;
                    if(action=="resume"&&status.commandId==commandId&&status.retrying&&status.message!=displayedResumeStage) {
                        displayedResumeStage=status.message;
                        Refresh();
                    }
                    if((action=="reset"||action=="recheck")&&status.resetCommandId==commandId) {
                        if(status.resetError!=null) throw new InvalidOperationException(status.resetError);
                        return;
                    }
                    if((action=="start"||action=="pause"&&status.manuallyPaused||action=="resume"&&!status.paused&&!status.retrying)&&
                        WorkerOwnership.MayBeRunning(targetStore,status,InspectIdentity)) {
                        if(action=="start")target.alerts.liveSession=AlertTracker.Session(status);
                        return;
                    }
                    if((action=="stop"||action=="stop-background"||action=="disconnect")&&!status.running) {
                        if(!WorkerOwnership.Exited(WorkerOwnership.Inspect(targetStore,status,InspectIdentity))) continue;
                        if(action=="disconnect"&&!status.automationDisconnected) throw new InvalidOperationException("自动化停止尚未确认。");
                        if(action=="stop"&&!status.petClosed&&!status.stoppedWithoutClose) throw new InvalidOperationException(status.fault??"后台已停止，但桌宠关闭尚未确认。");
                        SetNotice(target,null);
                        return;
                    }
                    if(action=="start"&&!status.running&&status.fault!=null) throw new InvalidOperationException(status.fault);
                }
                throw new TimeoutException(TimeoutMessage(action,target.startupElevation));
            } catch(Exception error) {
                commandResult="failed";
                session.Command("command-failed",diagnosticCommand,error.GetType().Name);
                if(error is TimeoutException) {
                    session.CaptureControlTimeout(commandId);
                    target.unconfirmedCommand=commandId;target.unconfirmedAction=action;target.unconfirmedSession=targetSession;
                }
                SetActionFailure(target,action,error);throw;
            }
            finally {
                session.Record("command-wait-ended",action,commandId,commandResult,elapsed:Math.Max(0,RuntimeStore.Now-commandStarted));
                target.busy=false;target.busyCommandId=null;
                if(!disposed)Refresh();
            }
        }
        Task UserAction(string action) {return UserActionFor(active,action,false);}
        async Task UserActionFor(InstanceView target,string action,bool useSavedPath,bool automatic=false) {
            try {await Act(target,action,null,useSavedPath);}
            catch(Exception error) {
                SetActionFailure(target,action,error);
                if(automatic&&!(error is TimeoutException))target.alerts.startFailed=true;
                try {target.store.Log("panel-action-failed",new {action=action,errorType=error.GetType().Name,message=error.Message});} catch { }
                if(!disposed)Refresh();
            }
        }
        void SetActionFailure(InstanceView view,string action,Exception error) {
            var systemError=error as Win32Exception;
            var message=systemError!=null&&systemError.NativeErrorCode==1223?"用户取消了系统权限确认。":error.Message;
            if(action=="start"&&!(error is TimeoutException))view.startupError=message;
            SetNotice(view,message,operationFailure:true);
        }
        internal async Task ResetPending() {
            if(Busy) return;
            try {
                var status=ReadStatus();
                if(!store.Exists("pending.json")) {SetNotice("当前没有待确认操作。",true);return;}
                var alive=Alive(status);
                if(alive&&(!status.paused||status.fault==null||status.recovering&&status.recoveryStage=="synthesis-receipt"))
                    throw new InvalidOperationException("操作仍在确认中，请等待完成后再处理。");
                var hash=store.PendingHash();
                var journal=ReadPendingGuidance();
                if(journal==null)throw new InvalidOperationException(PendingReadError);
                if(journal.ReviewBlocked(status,alive))throw new InvalidOperationException(Journal.ReviewAccountHint);
                var entry=managed?Instances.Managed(install).FirstOrDefault(item=>item.id==(store.InstanceId??"")):null;
                var confirmed=ConfirmReset!=null?ConfirmReset():ConfirmationDialog.ForPending(Window,journal,entry==null?"":entry.DisplayName,!alive).Show()==ConfirmationChoice.Primary;
                if(confirmed) await Act("reset",hash);
            } catch(Exception error) {SetNotice(error.Message);}
            finally {Refresh();}
        }
        public async Task Exit() {
            if(Busy||commandDepth!=0||choosingInstance||startingInstances||startupInProgress||exiting) {SetNotice("正在处理操作，请等待完成后退出。");Show();return;}
            var previous=store;
            exiting=true;
            try {
                if(managed) {
                    foreach(var target in ManagedStores().ToArray()) {
                        Activate(target);
                        if(Alive(ReadStatus()))await Act("disconnect");
                    }
                } else if(Alive(ReadStatus())) await Act("disconnect");
                AllowExit=true;Window.Close();if(Application.Current!=null) Application.Current.Shutdown();
            } catch(Exception error) {
                if(managed)Activate(previous);
                SetNotice("退出未完成："+error.Message,operationFailure:true);Refresh();Show();
            } finally {exiting=false;}
        }
        public void Refresh() {Refresh(false);}
        internal void RefreshWithAlerts() {Refresh(true);}
        void Refresh(bool checkAlerts) {
            InstanceRuntime current=null;
            try {RefreshPanel(out current);}
            finally {RefreshTray(current,checkAlerts);}
        }
        void RefreshPanel(out InstanceRuntime current) {
            current=null;
            RefreshStartup();
            if(notice!=null&&noticeUntil>0&&ReadClock()>=noticeUntil)SetNotice(null);
            try {
                if(E<FrameworkElement>("SettingsPage").Visibility==Visibility.Visible)
                    RefreshAutoUpgradeSynthesis();
                if(managed&&unconfigured) {RefreshUnconfigured();return;}
                E<Button>("ExportDiagnosticsButton").IsEnabled=!ExportBusy();
                E<CheckBox>("AutoRunCheckBox").IsEnabled=true;
                E<TextBox>("LogSearch").IsEnabled=true;
                E<FrameworkElement>("FullParameters").Visibility=Visibility.Visible;
                E<FrameworkElement>("MiniSettingsCard").Visibility=Visibility.Visible;
                Status s;
                try {s=ReadStatus();}
                catch {RefreshTotal();throw;}
                var runtime=current=InspectInstance(active,s);
                var identity=runtime.identity;
                var exited=WorkerOwnership.Exited(identity);
                var alive=runtime.alive;
                var canStart=runtime.canStart;
                var stale=runtime.stale;
                var unknown=runtime.unknown;
                var history=s!=null&&(!alive||stale||unknown||exited);
                if(alive&&!history)startupError=null;
                var state=s==null?null:s.state;
                lastDisplayedStatus=s;
                UpdateClaimSync(s,runtime.pending&&!history&&!runtime.pathUnavailable);
                RefreshTotal();
                if(unconfirmedCommand!=null&&s!=null) {
                    var sameSession=unconfirmedSession==null||s.identity!=null&&s.identity.session==unconfirmedSession;
                    var acknowledged=s.commandId==unconfirmedCommand&&
                        (unconfirmedAction=="pause"?s.manuallyPaused:unconfirmedAction=="resume"?!s.paused&&!s.retrying:unconfirmedAction=="reset"?s.resetCommandId==unconfirmedCommand:true);
                    if(exited&&sameSession||!history&&identity=="matched"&&(!sameSession||acknowledged)) {
                        unconfirmedCommand=null;unconfirmedAction=null;unconfirmedSession=null;SetNotice(null);
                    }
                }
                var pending=runtime.pending;
                var canConfirm=runtime.NeedsReview;
                var journal=canConfirm?runtime.Review:null;
                var blockedReview=journal!=null&&journal.ReviewBlocked(s,alive);
                if(blockedReview)canConfirm=false;
                // Fold only known journal notices into the guidance. Preserve independent failures.
                var pendingNotice=canConfirm&&s!=null&&s.fault!=null&&s.fault==Worker.PendingMessage(journal);
                var missingProof=journal!=null&&journal.action!=null&&(journal.action.kind=="claim"||journal.action.kind=="claim-pair")&&
                    s!=null&&s.fault=="缺少原始领取证据。请核对桌宠结果，再确认并继续。";
                var timedOut=journal!=null&&journal.review!=null&&journal.review.held;
                E<Button>("RecheckButton").Visibility=canConfirm&&timedOut&&alive&&s.recoveryStage=="verification-timeout"?
                    Visibility.Visible:Visibility.Collapsed;
                pendingNotice|=missingProof||timedOut&&s!=null&&s.fault=="长时间未能确认宝箱领取结果。";
                if(canConfirm)ShowPendingGuidance(journal,missingProof,!alive&&!unknown&&s!=null&&!s.running);
                var pathUnavailable=runtime.pathUnavailable;
                if(noticeActionFailure&&unconfirmedCommand==null&&!history&&s!=null&&s.at!=noticeStatusAt&&!pending&&s.fault==null&&!s.readRetryAt.HasValue&&!s.paused)SetNotice(null);
                string label=runtime.phase,color="#EAE7E1",message="",detail="";
                var connectionNeedsUserAction=runtime.connectionNeedsUserAction;
                var connectionHint=runtime.connectionHint;
                if(alive) {
                    color=label=="运行中"?"#E2EFDD":"#FFF0D1";
                    if(label=="运行中"&&(s.message=="等待桌宠同步点击数"||s.message=="等待桌宠同步已消耗次数"||
                        s.message=="等待桌宠上报点击数"||s.message=="无法读取领取保护记录，稍后自动重试"))message=s.message;
                    if(label=="等待登录") {message="请在桌宠中登录";detail="登录后会自动继续。";}
                    if(label=="等待重试") {
                        var seconds=Math.Max(0,(long)Math.Ceiling((s.readRetryAt.Value-ReadClock())/1000.0));
                        var query=s.readRetryStage=="query"&&s.connectionFailure==null?s.readRetryQueryMessage:null;
                        message=query??Connection.RetryMessage(s.readRetryStage,s.connectionFailure);
                        detail=query!=null?UiText.Format("约 {0} 秒后自动重试",seconds):
                            UiText.Format("{0}；约 {1} 秒后重试。",UiText.Display(s.readRetryError??"暂时无法获取桌宠信息"),seconds);
                    }
                    if(label=="处理中") {message="正在核对上次操作结果";detail=s.manuallyPaused?"已停止运行，核对完成后仍保持停止。":s.paused?"核对完成后会自动继续。":"";}
                    if(label=="需处理"&&s.fault!=null) {color="#F8E0D8";message=pending?"":"后台已暂停";detail=pendingNotice?"":PendingFaultText(s.fault);}
                    if(label=="检查中") {
                        message=active.claimSyncReceipts.Length>0?"奖励已到账，正在等待账号同步":"正在核对上次操作结果";
                        detail=s.readRetryStage=="account"&&s.fault!=null?PendingFaultText(s.fault):"";
                        if(s.manuallyPaused)detail=(UiText.Display(detail)+" "+UiText.Get("已停止运行，检查后也不会自动继续。")).Trim();
                    }
                    if(connectionHint!=null||label=="等待连接") {
                        if(pending||s.manuallyPaused||s.fault!=null||s.recovering)detail=UiText.Display(connectionHint)+" "+UiText.Display(detail);
                        else {message=s.connectionFailure=="incompatible"?"暂不支持当前桌宠版本":s.connectionFailure=="main-not-ready"?"正在等待桌宠启动":label=="等待激活"?"等待在桌宠中激活当前设备":label=="等待更新"?"正在等待桌宠更新完成":"正在重新连接桌宠";detail=connectionHint??"";}
                    }
                    if(stale) {message="后台响应异常";detail=UiText.Format("{0}，当前显示的是上次记录。请等待状态更新或导出日志。",StatusAge(s));}
                } else if(s!=null&&s.fault!=null&&!pendingNotice) {label="启动或运行失败";color="#F8E0D8";message="后台已停止";detail=PendingFaultText(s.fault);}
                else if(pending) {label="需处理";color="#FFF0D1";message="";detail="";}
                else if(s!=null&&s.running) {message="无法确认后台状态";detail="当前显示上次记录。请勿重复启动；请导出日志。";}
                if(exited&&s!=null&&s.running&&canStart) {
                    label="已退出";color="#EAE7E1";message=pending?"":"后台已退出";
                    detail=UiText.Get("当前显示上次运行记录。")+" "+UiText.Get(pending?"如需排查，可导出日志。":"如需继续，请点击“启动后台”；如需分析原因，请导出日志。");
                    if(!pendingNotice&&!string.IsNullOrWhiteSpace(s.fault))detail=UiText.Format("上次错误：{0}",UiText.Display(PendingFaultText(s.fault)))+"\n"+detail;
                } else if(unknown) {
                    label="状态未知";color="#FFF0D1";message="无法确认后台状态";detail=UiText.Format("{0}，当前显示上次记录。请勿重复启动；请导出日志。",StatusAge(s));
                }
                if(alive&&!stale&&s.pauseSavePending) {
                    label="已停止";color="#FFF0D1";message=Worker.PauseSaveMessage;detail="";
                }
                if(blockedReview&&!unknown) {
                    label="需处理";color="#F8E0D8";message=Journal.ReviewAccountHint;detail="";
                }
                bool showStartupError=!Busy&&!alive&&startupError!=null;
                if(showStartupError) {label="启动失败";color="#F8E0D8";message="后台启动失败";detail=startupError;}
                if(alive&&s.connected==false&&detail==message) detail="连接后自动继续。";
                if(unconfirmedCommand!=null&&!Busy&&!showStartupError) {label="结果未确认";color="#FFF0D1";message="操作结果尚未确认";detail=TimeoutMessage(unconfirmedAction,startupElevation);}
                if(Busy) {
                    label="处理中";message="正在处理，请稍候";
                    detail=busyAction=="start"&&startupElevation?"如出现管理员确认窗口，请处理后等待后台确认。":"正在等待后台确认操作结果。";
                    if(busyAction=="resume") {
                        message="正在恢复运行…";
                        detail=s!=null&&s.commandId==busyCommandId&&s.retrying&&!string.IsNullOrWhiteSpace(s.message)
                            ?s.message:"正在等待后台接收恢复指令。";
                    }
                }
                if(pathUnavailable&&!pending&&!Busy&&!unknown&&!showStartupError&&unconfirmedCommand==null) {
                    label="程序不可用";color="#FFF0D1";message="找不到已配置的桌宠程序";detail="请选择可用的桌宠程序。";
                }
                Text("StatusLabel",label);E<Border>("StatusPill").Background=theme.Brush(color);
                var operationalIssue=pending||stale||s!=null&&s.fault!=null||
                    alive&&(s.recovering||s.readRetryAt.HasValue||connectionHint!=null);
                var statusNeedsAttention=operationalIssue||alive&&(s.paused||s.manuallyPaused);
                if(statusNeedsAttention&&noticeIsSuccess) SetNotice(null);
                var displayedDetail=Busy||showStartupError||unknown||exited||stale||unconfirmedCommand!=null||!noticeActionFailure?detail:notice??detail;
                runAction=runtime.action;
                E<Button>("StartButton").Content=UiText.Get(runAction=="pause"?"停止运行":"启动后台");
                E<Button>("StartButton").Tag=runAction;
                E<Button>("StartButton").IsEnabled=CanRunInstance(active,s,runtime);
                if(pathUnavailable&&!pending&&!Busy&&!unknown) {
                    runAction="choose";
                    E<Button>("StartButton").Content=UiText.Get("选择程序");
                    E<Button>("StartButton").Tag=runAction;
                    E<Button>("StartButton").IsEnabled=true;
                }
                E<Button>("BrowseAppButton").IsEnabled=!Busy&&!pending&&(managed||Instances.Arguments(store)=="")&&(!alive||!stale&&s.paused&&s.manuallyPaused);
                E<Button>("ResetPendingButton").Visibility=canConfirm?Visibility.Visible:Visibility.Collapsed;
                E<Button>("ResetPendingButton").IsEnabled=canConfirm&&journal!=null&&!Busy;
                ShowRunDetails(message,displayedDetail);
                bool waitingForLogin=label=="等待登录";
                var waiting=waitingForLogin||pending&&!canConfirm||alive&&(s.recovering||s.readRetryAt.HasValue||connectionHint!=null);
                var alert=canConfirm||blockedReview||alive&&s.pauseSavePending||showStartupError||stale||unknown||exited||s!=null&&s.fault!=null||connectionNeedsUserAction||
                    unconfirmedCommand!=null||noticeActionFailure;
                PresentMiniStatus(label,message,waitingForLogin&&!alert?detail:displayedDetail,Busy,waiting,alert,canConfirm);
                Text("AvailableValue",state==null||!state.available.HasValue?"—":state.available.Value.ToString("N0"));
                Text("ClaimsValue",s==null?"—":s.claimsThisRun.ToString("N0"));
                var snapshotCurrent=alive&&!history&&s.connected!=false;
                var balanceHistory=history||s!=null&&s.connected==false||state!=null&&state.time>0&&(ReadClock()-state.time>45000||state.time>ReadClock());
                HistoricalNumbers(s,history,balanceHistory);
                var clock=s==null?null:s.chestTimes;
                bool valid=clock!=null&&clock.updatedAt.HasValue&&clock.left.HasValue&&clock.right.HasValue&&clock.error==null&&ReadClock()-clock.updatedAt>=0&&ReadClock()-clock.updatedAt<=90000;
                var chestAt=clock!=null&&clock.updatedAt.HasValue?DateTimeOffset.FromUnixTimeMilliseconds(clock.updatedAt.Value).ToString("o"):s==null?null:s.at;
                Text("SnapshotLabel",history||s!=null&&s.connected==false?"上次记录 "+RecordTime(chestAt):!alive?"启动后同步":clock!=null&&clock.error!=null?"宝箱时间查询失败":valid?"上次同步 "+DateTimeOffset.FromUnixTimeMilliseconds(clock.updatedAt.Value).ToLocalTime().ToString("HH:mm:ss"):"等待接口同步");
                Chest("Left","left",s,snapshotCurrent,valid);Chest("Right","right",s,snapshotCurrent,valid);
                Activity(s,identity);
            } catch(Exception) {
                UpdateClaimSync(null,false);
                Text("StatusLabel","状态未知");ShowRunDetails("无法确认后台状态","暂时无法读取运行记录。请勿重复启动；请导出日志。");
                PresentMiniStatus("状态未知",E<TextBlock>("MainMessage").Text,E<TextBlock>("DetailMessage").Text,false,false,true,
                    E<Button>("ResetPendingButton").Visibility==Visibility.Visible);
                HistoricalNumbers(lastDisplayedStatus,true);Text("SnapshotLabel","上次记录 "+RecordTime(lastDisplayedStatus==null?null:lastDisplayedStatus.at));
                Chest("Left","left",lastDisplayedStatus,false,false);Chest("Right","right",lastDisplayedStatus,false,false);
                E<Button>("StartButton").IsEnabled=false;
                E<Button>("ResetPendingButton").IsEnabled=false;
            }
        }
        void Chest(string prefix,string side,Status s,bool alive,bool valid) {
            var state=s==null?null:s.state;double progress=0;string text=s==null?"--:--":!s.running?"未连接":s.connected==false?"连接已断开":!alive?"状态未更新":state==null?"等待首次读取":"等待同步";
            if(alive&&state!=null&&!state.loggedIn) text="等待登录";
            if(alive&&state!=null&&state.loggedIn) {
                if(!valid) text="等待同步";
                else {
                    var target=side=="left"?s.chestTimes.left:s.chestTimes.right;var remaining=Math.Max(0,(long)Math.Ceiling((target.Value-ReadClock())/1000.0));
                    if(remaining>0) {text=(remaining/60).ToString("00")+":"+(remaining%60).ToString("00");progress=Math.Max(0,Math.Min(1,1-remaining/1800.0));}
                    else {text=state.Button(side)?"已就绪":"冷却已结束";progress=1;}
                }
            }
            var time=E<TextBlock>(prefix+"Time");
            bool showPlaceholder=mini&&(!alive||state==null||!state.loggedIn||!valid);
            time.Text=showPlaceholder?"--:--":UiText.Display(text);
            var isCountdown=text.Contains(":")||showPlaceholder;
            time.FontFamily=mini||!isCountdown?Window.FontFamily:new FontFamily("Bahnschrift");
            time.FontSize=mini?13:isCountdown?20:13;
            time.Foreground=(Brush)Window.Resources[mini||!isCountdown?"Muted":"Ink"];
            time.ToolTip=showPlaceholder&&text!="--:--"?UiText.Display(text):null;
            E<Border>(prefix+"Fill").Width=Math.Max(0,E<Border>(prefix+"Track").ActualWidth*progress);
        }
        void ShowRunDetails(string message,string detail) {
            var heading=E<TextBlock>("MainMessage");
            var explanation=E<TextBlock>("DetailMessage");
            heading.Text=UiText.Display(message);
            explanation.Text=UiText.Display(detail);
            heading.Visibility=string.IsNullOrWhiteSpace(message)?Visibility.Collapsed:Visibility.Visible;
            explanation.Visibility=string.IsNullOrWhiteSpace(detail)?Visibility.Collapsed:Visibility.Visible;
            E<StackPanel>("RunDetails").Visibility=heading.Visibility==Visibility.Visible||explanation.Visibility==Visibility.Visible?
                Visibility.Visible:Visibility.Collapsed;
        }
        const string PendingReadError="暂时无法读取待确认记录，请稍后重试。如仍无法读取，请导出日志。";
        Journal ReadPendingGuidance() {return ReadPendingGuidance(store);}
        static Journal ReadPendingGuidance(RuntimeStore target) {
            try {return target.Read<Journal>("pending.json");}
            catch(IOException) {} catch(UnauthorizedAccessException) {} catch(ArgumentException) {} catch(InvalidOperationException) {}
            catch(FormatException) {} catch(OverflowException) {} catch(InvalidCastException) {}
            return null;
        }
        void ShowPendingGuidance(Journal journal,bool missingProof,bool stopped) {
            E<TextBlock>("PendingTime").Visibility=Visibility.Collapsed;
            E<TextBlock>("PendingConsequence").Visibility=journal==null?Visibility.Collapsed:Visibility.Visible;
            if(journal==null) {
                E<TextBlock>("PendingContext").Visibility=Visibility.Collapsed;
                Text("PendingInstruction",PendingReadError);
                return;
            }
            var action=journal.action;
            var kind=action==null?null:action.kind;
            var instruction="上次操作尚未确认，请在桌宠中核对结果。";
            var consequence="确认后会保留原记录，不会重发上次操作。";
            if(kind=="claim"||kind=="claim-pair") {
                instruction=journal.review!=null&&journal.review.held?"核对超时，请检查桌宠中的奖励是否到账。":missingProof?"领取记录不完整，请核对奖励是否到账。":"请检查桌宠中的奖励是否到账。";
                consequence="确认后会保留原记录，不会重复领取。";
            } else if(kind=="boost") {
                instruction="请检查桌宠中的可用次数。";
                consequence="确认后会保留原记录，不会重复补充。";
            } else if(SynthesisPlan.IsPendingKind(kind)) {
                instruction="请查看上次合成后桌宠中的物品变化。";
            }
            var time=ConfirmationDialog.PendingTime(journal);
            if(stopped)time+=(time==""?"":" · ")+UiText.Get("后台已停止");
            Text("PendingTime",time);
            E<TextBlock>("PendingTime").Visibility=time.Length==0?Visibility.Collapsed:Visibility.Visible;
            Text("PendingContext",UiText.Format("{0}结果待确认",ConfirmationDialog.PendingSubject(journal)));
            E<TextBlock>("PendingContext").Visibility=Visibility.Visible;
            Text("PendingInstruction",instruction);
            Text("PendingConsequence",consequence);
        }
        static string PendingFaultText(string fault) {
            if(fault=="缺少原始领取证据。请核对桌宠结果，再确认并继续。")return "缺少原始领取证据。";
            return fault.Replace("；可核对桌宠后点击“确认并继续”。","。")
                .Replace("；核对桌宠后点击“确认并继续”。","。");
        }
        void Activity(Status status,string identity) {
            active.activityIdentity=identity;
            if(ReadActivityInBackground) {
                if(!active.activityReading&&activityLog.NeedsRead())ReadActivity(active);
            } else activityLog.Refresh();
            ShowActivity(status,identity);
        }
        async void ReadActivity(InstanceView view) {
            view.activityReading=true;
            ActivityLog.ReadResult snapshot;
            try {snapshot=await Task.Run(()=>view.activityLog.Read()).ConfigureAwait(false);}
            catch(Exception) {snapshot=new ActivityLog.ReadResult {error="运行记录暂时无法读取，请稍后重试。"};}
            try {
                await Window.Dispatcher.InvokeAsync(()=>{
                    view.activityReading=false;
                    if(!disposed&&view.activityLog.Publish(snapshot)&&ReferenceEquals(view,active)) {
                        if(view.needsLegacyReceipt)RefreshTotal();
                        ShowActivity(view.lastDisplayedStatus,view.activityIdentity);
                    }
                },DispatcherPriority.Background);
            } catch(OperationCanceledException) {
                // The window dispatcher is shutting down.
            }
        }
        void ShowActivity(Status status,string identity) {
            ApplyActivitySync();
            var readNotice=E<TextBlock>("LogReadNotice");
            readNotice.Visibility=activityLog.ReadError==null?Visibility.Collapsed:Visibility.Visible;
            if((string)E<ListBox>("Navigation").SelectedValue=="ActivityPage") {
                if(!ReferenceEquals(displayedLogs,activityLog.Recent)||!ReferenceEquals(LogList.ItemsSource,active.visibleLogs)||
                    active.logQuery!=E<TextBox>("LogSearch").Text.Trim()||active.logLanguage!=UiText.Language)
                    ShowLogEntries();
                return;
            }
            var entries=activityLog.OverviewRows.ToList();
            DateTimeOffset at;
            if(status!=null) {
                if(!DateTimeOffset.TryParse(status.at,out at))at=DateTimeOffset.FromUnixTimeMilliseconds(ReadClock());
                if(status.running&&WorkerOwnership.Exited(identity)) {
                    entries.Add(new ActivityRecord {at=at,message=string.IsNullOrWhiteSpace(status.fault)?"后台已退出，未记录原因（时间为最后状态时间）":"后台已退出，上次错误："+status.fault,error=true});
                } else if(!status.running&&string.IsNullOrWhiteSpace(status.fault)&&(status.petClosed||status.stoppedWithoutClose))entries.Add(new ActivityRecord {at=at,message=status.petClosed?"后台和桌宠已关闭":"后台已停止，未关闭桌宠"});
            }
            if(activityLog.ReadError!=null)entries.Insert(0,new ActivityRecord {at=DateTimeOffset.FromUnixTimeMilliseconds(ReadClock()),message="运行记录暂时无法读取，请稍后重试。",error=true});
            var shown=ActivityLog.Overview(entries.OrderByDescending(entry=>entry.at)).Take(ActivityLog.OverviewLimit).ToArray();
            var list=E<ItemsControl>("ActivityRecords");
            var current=list.ItemsSource as ActivityRecord[];
            if(current==null||current.Length!=shown.Length||current.Where((entry,index)=>entry.at!=shown[index].at||entry.Message!=shown[index].Message||entry.Marker!=shown[index].Marker).Any())
                list.ItemsSource=shown;
            E<FrameworkElement>("ActivityEmpty").Visibility=shown.Length==0?Visibility.Visible:Visibility.Collapsed;
        }
        public void Render(string path) {Render(path,(int)Window.Width,(int)Window.Height);}
        public void Render(string path,int width,int height) {
            var surface=E<Border>("RootSurface");Refresh();surface.Measure(new Size(width,height));surface.Arrange(new Rect(0,0,width,height));surface.UpdateLayout();Refresh();surface.UpdateLayout();
            var image=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);image.Render(surface);
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(image));
            using(var stream=File.Create(path)) encoder.Save(stream);
        }
        public void Dispose() {
            if(disposed)return;
            disposed=true;remoteCancellation.Cancel();remoteCancellation.Dispose();
            if(timer!=null)timer.Stop();
            AllowExit=true;
            try {Window.Close();}
            finally {DisposeResources();}
        }
        void DisposeResources() {
            if(updaterProcess!=null){updaterProcess.Dispose();updaterProcess=null;}
            foreach(var view in views.Values)view.diagnostics.Dispose();
            if(releaseNotesDialog!=null)releaseNotesDialog.Window.Close();
            if(releaseNotes!=null){releaseNotes.Dispose();releaseNotes=null;}
            if(timer!=null) timer.Stop();DisposeTray();
            if(showEvent!=null) showEvent.Dispose();if(ownsMutex) {mutex.ReleaseMutex();ownsMutex=false;}if(mutex!=null) mutex.Dispose();
        }
    }
}
