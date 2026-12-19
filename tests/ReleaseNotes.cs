using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Tappo {
    internal static class ReleaseNotesChecks {
        static string HeadingText(TextBlock heading) {
            var first=heading.Inlines.FirstInline as System.Windows.Documents.Run;
            return first==null?heading.Text:first.Text;
        }
        sealed class FeedResponse : HttpMessageHandler {
            readonly HttpStatusCode status;
            readonly string json;
            internal Uri url;
            internal FeedResponse(HttpStatusCode status,string json) {this.status=status;this.json=json;}
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token) {
                url=request.RequestUri;
                return Task.FromResult(new HttpResponseMessage(status) {Content=new StringContent(json)});
            }
        }
        [DllImport("user32.dll")]
        static extern bool IsWindowVisible(IntPtr handle);
        [DllImport("user32.dll")]
        static extern IntPtr GetForegroundWindow();

        static int checks;
        static void Check(bool pass,string message) {checks++;if(!pass)throw new Exception(message);}
        static readonly ReleaseNote[] Notes={
            new ReleaseNote {version="0.2.0",body="- 新增自动运行。"},
            new ReleaseNote {version="0.2.1",body="- 修复部分电脑无法打开助手的问题。"},
            new ReleaseNote {version="0.2.2",body="- 自动领取增加安全余量。"},
            new ReleaseNote {version="0.2.3",body="- 自动运行成功后收进托盘。\n- 更新后显示更新内容。"}
        };
        public static int Run() {
            checks=0;
            Check(ReleaseNotes.Select(Notes,"0.2.3",null).Single().version=="0.2.3","first install displayed historical notes");
            Check(ReleaseNotes.Select(Notes,"0.2.3","invalid").Length==1,"invalid read state did not use current version");
            Check(ReleaseNotes.Select(Notes,"0.2.3","9999999999999999999999.2.3").Length==1&&ReleaseNotes.Select(Notes,"0.2.3","0.2.3-beta.9999999999999999999999").Length==1,"malformed read version prevented the notice");
            Check(ReleaseNotes.Select(Notes,"0.2.3","0.2.0").Single().version=="0.2.3","read state alone was mistaken for the installed version");
            Check(string.Join(",",ReleaseNotes.Select(Notes,"0.2.3",null,"0.2.0").Select(n=>n.version))=="0.2.3,0.2.2,0.2.1","upgrade without a read record lost the crossed versions");
            Check(ReleaseNotes.Select(Notes,"0.2.3","0.2.3").Length==0&&ReleaseNotes.Select(Notes,"0.2.2","0.2.3").Length==0,"same version or downgrade prompted again");
            Check(ReleaseNotes.Select(Notes,"0.2.4",null).Length==0&&ReleaseNotes.Select(Notes,"0.2.3.1-dev",null).Length==0,"missing or development release has misleading notes");
            var beta=Notes.Concat(new[]{new ReleaseNote {version="0.2.3-beta.1",body="- 测试内容"}}).ToArray();
            Check(ReleaseNotes.Select(beta,"0.2.3",null,"0.2.3-beta.1").Single().version=="0.2.3","beta to stable update ignored");
            Check(ReleaseNotes.Select(beta,"0.2.3","0.2.0","0.2.2").Single().version=="0.2.3","stable upgrade showed a beta or pre-upgrade history");
            Check(ReleaseNotes.Select(beta,"0.2.3-beta.1",null,"0.2.2").Single().version=="0.2.3-beta.1","beta upgrade filtered out the target beta");
            var embedded=ReleaseNotesFeed.Embedded;
            Check(embedded.Length>0&&embedded.Any(n=>n.version=="0.2.2"&&n.body.Contains("安全余量")),"embedded changelog missing release content");
            var currentBeta=embedded.Single(n=>n.version=="0.3.3-beta.1");
            Check(currentBeta.body.Contains("### 活动与收获")&&currentBeta.body.Contains("30 条活动和 20 条收获")&&
                currentBeta.bodyEn.Contains("### Activity and rewards")&&!currentBeta.body.Contains("Windows x64 ZIP")&&
                !currentBeta.body.Contains("测试重点"),"embedded notes lost categories or included publication guidance");
            var consolidated=ReleaseNotes.Select(embedded,"0.2.4",null);
            Check(consolidated.Length==1&&consolidated[0].body.Contains("自动运行")&&consolidated[0].body.Contains("更新内容窗口")&&consolidated[0].body.Contains("桌宠退出")&&!embedded.Any(n=>n.version=="0.2.3"),"first upgrade notice does not include the consolidated 0.2.4 changes");
            var root=Path.Combine(Path.GetTempPath(),"tappo-notes-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try {
                RemoteFeed(new RuntimeStore(Path.Combine(root,"remote")));
                RemoteWindow(new RuntimeStore(Path.Combine(root,"remote-window")));
                using(var first=ReleaseNotes.Open(root,"0.2.1",Notes)) {
                    Check(first!=null,"first notice unavailable");
                    Check(ReleaseNotes.Open(root,"0.2.1",Notes)==null,"concurrent panel duplicated notice");
                    Check(!File.Exists(Path.Combine(root,"runtime","release-notes-read.json")),"opening marked notes read");
                }
                using(var retry=ReleaseNotes.Open(root,"0.2.1",Notes)) {Check(retry!=null,"undismissed notice lost after restart");retry.MarkRead();}
                Check(ReleaseNotes.Open(root,"0.2.1",Notes)==null,"dismissed notice shown again");
                var store=new RuntimeStore(root);
                store.Write(ReleaseNotes.UpgradeFile,new ReleaseNotesUpgrade {from="0.2.1",to="0.2.3"});
                using(var skipped=ReleaseNotes.Open(root,"0.2.3",Notes))Check(skipped.Entries.Length==2,"persisted read state lost skipped versions");
                using(var history=ReleaseNotes.Open(root,"0.2.2",Notes.Reverse().ToArray(),manual:true)) {
                    Check(history.Entries.Select(n=>n.version).SequenceEqual(new[]{"0.2.2","0.2.1","0.2.0"}),"manual history is unsorted or includes a newer version");
                    history.MarkRead();
                }
                using(var history=ReleaseNotes.Open(root,"0.2.2",Notes,manual:true)) {
                    Check(history.Entries.Length==3,"manual history disappeared after it was read");
                    history.MarkRead();
                }
                store.Write("release-notes-read.json",new ReleaseNotesRead {version="0.2.1"});
                store.Write("preferences.json",new Preference {mode="clicker",autoRun=true});
                using(var panel=new Panel(store,true)) {
                    panel.InitializeTray();panel.Window.Show();
                    var status=new Status {running=true,pid=Process.GetCurrentProcess().Id,connected=true,at=DateTimeOffset.UtcNow.ToString("o")};
                    panel.ReadStatus=()=>status;
                    panel.ShowReleaseNotes("0.2.3",Notes);
                    panel.AutoRunOnOpen().GetAwaiter().GetResult();
                    Check(panel.ReleaseNotesWindow!=null&&panel.ReleaseNotesWindow.IsVisible&&panel.Window.IsVisible,"startup did not keep release notes visible");
                    var window=panel.ReleaseNotesWindow;
                    var entryLabels=((StackPanel)window.FindName("Entries")).Children.OfType<TextBlock>().Select(HeadingText).ToArray();
                    Check(window.Title=="v0.2.3 更新内容"&&entryLabels.SequenceEqual(new[]{"v0.2.2"}),"upgrade notes repeated the current heading or removed the older heading");
                    var shade=panel.E<Border>("NotesShade");
                    Check(!shade.IsHitTestVisible&&shade.IsVisible==window.IsActive,"release notes shade disagrees with activation");
                    var notesHandle=new WindowInteropHelper(panel.ReleaseNotesWindow).Handle;
                    panel.E<Button>("CloseButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(shade.Visibility==Visibility.Collapsed&&!panel.Window.IsVisible&&panel.ReleaseNotesWindow!=null&&!IsWindowVisible(notesHandle),"close-to-tray did not hide both windows");
                    Check(store.Read<ReleaseNotesRead>("release-notes-read.json").version=="0.2.1","close-to-tray marked release notes read");
                    panel.Show();
                    Check(shade.IsVisible==window.IsActive&&panel.Window.IsVisible&&IsWindowVisible(notesHandle),"tray restore lost unread release notes");
                    using(var second=new Panel(new RuntimeStore(Path.Combine(root,"instance"),"fixture",root),true)) {
                        second.Window.Show();second.ShowReleaseNotes("0.2.3",Notes);
                        Check(second.ReleaseNotesWindow==null,"instance showed duplicate notice");
                    }
                    ((Button)panel.ReleaseNotesWindow.FindName("DismissButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(shade.Visibility==Visibility.Collapsed&&panel.ReleaseNotesWindow==null&&panel.Window.IsVisible&&panel.Window.ShowInTaskbar,"dismissing release notes hid the panel");
                    Check(ReleaseNotes.Open(root,"0.2.3",Notes)==null,"dismissal did not persist read version");
                    panel.ShowReleaseNotes("0.2.3",Notes);Check(panel.ReleaseNotesWindow==null,"read notes reopened");
                }
                File.WriteAllText(Path.Combine(root,"runtime","release-notes-read.json"),"{corrupt");
                using(var corrupt=ReleaseNotes.Open(root,"0.2.3",Notes))Check(corrupt.Entries.Length==2,"damaged read state discarded the known upgrade range");
                File.Delete(Path.Combine(root,"runtime","release-notes-read.json"));
                using(var panel=new Panel(store,true)) {
                    panel.Window.Show();panel.ShowReleaseNotes("0.2.3",Notes);panel.AllowExit=true;panel.Window.Close();
                    Check(!File.Exists(Path.Combine(root,"runtime","release-notes-read.json")),"application exit marked unread notes read");
                }
                if(embedded.Any(n=>n.version==Updates.BuildVersion)) {
                    var upgrade=new RuntimeStore(Path.Combine(root,"startup"));
                    var previous=embedded.FirstOrDefault(n=>ReleaseNotes.Compare(n.version,Updates.BuildVersion)<0);
                    if(previous!=null)upgrade.Write("release-notes-read.json",new ReleaseNotesRead {version=previous.version});
                    using(var panel=new Panel(upgrade)) {
                        var pending=new TaskCompletionSource<string>();
                        panel.ReleaseNotesCheck=token=>pending.Task;
                        panel.AutoShowReleaseNotes=true;panel.Window.Show();
                        PumpNotes(panel.Window,()=>panel.ReleaseNotesWindow!=null);
                        var dialog=panel.ReleaseNotesWindow;
                        var ownerHandle=new WindowInteropHelper(panel.Window).Handle;
                        Check(dialog!=null&&dialog.IsVisible&&ReferenceEquals(dialog.Owner,panel.Window)&&IsWindowVisible(ownerHandle),
                            "release startup did not keep the owner and embedded notes visible");
                        Check(((Button)dialog.FindName("ExpandHistoryButton")).Visibility==Visibility.Collapsed,"startup notice offered manual history");
                        pending.SetResult(Section(Updates.BuildVersion,"### 启动说明已同步"));
                        var entries=(StackPanel)dialog.FindName("Entries");
                        PumpNotes(dialog,()=>entries.Children.Count==1&&((TextBlock)entries.Children[0]).Text=="启动说明已同步");
                        Check(entries.Children.Count==1&&((TextBlock)entries.Children[0]).Text=="启动说明已同步"&&
                            ReferenceEquals(dialog,panel.ReleaseNotesWindow)&&IsWindowVisible(ownerHandle),"startup refresh hid or replaced a window");
                        bool dialogWasForeground=GetForegroundWindow()==new WindowInteropHelper(dialog).Handle;
                        bool handedOff=false;
                        dialog.Closing+=(s,e)=>handedOff=GetForegroundWindow()==ownerHandle;
                        ((Button)dialog.FindName("DismissButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        Check(!dialogWasForeground||(handedOff&&GetForegroundWindow()==ownerHandle),
                            "startup popup did not keep its owner in the foreground after dismissal");
                        Check(panel.ReleaseNotesWindow==null&&panel.Window.IsVisible&&IsWindowVisible(ownerHandle)&&
                            upgrade.Read<ReleaseNotesRead>("release-notes-read.json").version==Updates.BuildVersion,
                            "startup dismissal hid the owner or failed to save the read version");
                        var manualRequests=0;
                        panel.ReadClock=()=>RuntimeStore.Now+5000;
                        // RemoteFeed.ReadBody returns an empty string for a response with no content.
                        panel.ReleaseNotesCheck=token=>{manualRequests++;return Task.FromResult(string.Empty);};
                        var notesButton=panel.E<Button>("ReleaseNotesButton");
                        notesButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        Check(notesButton.Visibility==Visibility.Visible&&panel.ReleaseNotesWindow!=null&&
                            panel.ReleaseNotesWindow.Title=="更新内容"&&manualRequests==1,
                            "About did not reopen or refresh the current release notes");
                        dialog=panel.ReleaseNotesWindow;
                        dialogWasForeground=GetForegroundWindow()==new WindowInteropHelper(dialog).Handle;
                        handedOff=false;
                        dialog.Closing+=(s,e)=>handedOff=GetForegroundWindow()==ownerHandle;
                        ((Button)dialog.FindName("CloseButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        Check(panel.ReleaseNotesWindow==null&&IsWindowVisible(ownerHandle)&&
                            (!dialogWasForeground||(handedOff&&GetForegroundWindow()==ownerHandle)),"manual dismissal did not return to the owner");
                        panel.AllowExit=true;panel.Window.Close();
                    }
                }
                var fresh=new RuntimeStore(Path.Combine(root,"first-install"));
                using(var panel=new Panel(fresh,true)) {
                    panel.Window.Show();panel.ShowReleaseNotes(currentBeta.version,embedded);
                    var window=panel.ReleaseNotesWindow;
                    var labels=((StackPanel)window.FindName("Entries")).Children.OfType<TextBlock>().Select(HeadingText).ToArray();
                    Check(window.Title=="v0.3.3-beta.1 更新内容"&&labels.First()=="面板与个性化"&&!labels.Any(label=>label.StartsWith("v0.")),
                        "first install repeated the current heading or included older releases");
                    ((Button)window.FindName("CloseButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(panel.ReleaseNotesWindow==null&&panel.Window.IsVisible&&
                        fresh.Read<ReleaseNotesRead>("release-notes-read.json").version==currentBeta.version,"top close did not preserve dismissal");

                    panel.ShowReleaseNotes("0.3.3-beta.2",embedded,manual:true);
                    window=panel.ReleaseNotesWindow;
                    var entries=(StackPanel)window.FindName("Entries");
                    Func<IEnumerable<string>> versions=()=>entries.Children.OfType<TextBlock>().Select(HeadingText)
                        .Where(label=>label.StartsWith("v0.",StringComparison.Ordinal));
                    var expand=(Button)window.FindName("ExpandHistoryButton");
                    Check(versions().SequenceEqual(new[]{"v0.3.3-beta.2","v0.3.2","v0.3.1"})&&expand.IsVisible,
                        "manual Beta notes did not put the current Beta before the two latest stable versions");
                    var focusKey=(DependencyPropertyKey)typeof(UIElement).GetField("IsKeyboardFocusedPropertyKey",
                        System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static).GetValue(null);
                    var focused=expand.GetValue(UIElement.IsKeyboardFocusedProperty);
                    try {
                        window.Tag="Tab";
                        expand.SetValue(focusKey,true);
                        PumpNotes(window);
                        var edge=(Border)expand.Template.FindName("Surface",expand);
                        Check(expand.FocusVisualStyle==null&&edge.BorderThickness==new Thickness(1)&&
                            edge.BorderBrush==window.FindResource("AccentFocus"),"release history focus should use a single thin edge");
                    } finally {expand.SetValue(focusKey,focused);window.Tag=null;}
                    expand.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(versions().Take(4).SequenceEqual(new[]{"v0.3.3-beta.2","v0.3.3-beta.1","v0.3.2","v0.3.1"})&&!expand.IsVisible,
                        "expanded Beta notes omitted eligible history or showed a newer stable version");
                    window.Close();
                }
                using(var panel=new Panel(new RuntimeStore(Path.Combine(root,"preview")),preview:true)) {
                    panel.Window.WindowStartupLocation=WindowStartupLocation.Manual;panel.Window.Left=-10000;panel.Window.Top=-10000;
                    panel.Window.Show();
                    Render(panel,ReleaseNotes.Select(Notes,"0.2.3","0.2.0","0.2.0"),currentBeta);
                }
                return checks;
            } finally {Directory.Delete(root,true);}
        }
        static string Section(string version,string body) {
            return "## ["+version+"] - 2026-01-01\n\n"+body+"\n";
        }
        static void RemoteFeed(RuntimeStore store) {
            const string current="0.2.3";
            const string beta="0.2.3-beta.1";
            const string future="0.2.4";
            var source=new ReleaseNotesFeed(store);
            var fallback=Notes.Single(item=>item.version==current);
            store.Write("release-notes-cache-0.2.2.json",new {version="0.2.2",body="旧缓存"});
            var legacy=source.WithCache(new ReleaseNote {version="0.2.2",date="2025-12-31",body="内嵌"});
            Check(legacy.date=="2025-12-31"&&legacy.body=="旧缓存","legacy cache lost date or revised body");
            var markdown=Section(current,"### 分类\r\n- 改进说明\r\n<!-- internal -->\r\n"+
                "<!-- release-only -->\r\n### 下载说明\r\n<!-- /release-only -->\r\n<!-- en\n### Category\n- Improved notes\n-->")+
                Section(beta,"- 测试版说明")+Section("0.2.2","- 修订历史")+Section(future,"- 未来版本");
            var remote=new FeedResponse(HttpStatusCode.OK,markdown);
            var pending=new TaskCompletionSource<string>();
            var requests=0;
            Func<CancellationToken,Task<string>> wait=token=>{requests++;return pending.Task;};
            var first=source.Refresh(current,wait,10000,CancellationToken.None);
            Check(ReferenceEquals(first,source.Refresh(current,wait,12001,CancellationToken.None))&&requests==1&&
                ReferenceEquals(source.WithCache(fallback),fallback),"in-flight request duplicated or displaced the embedded fallback");
            pending.SetResult(ReleaseNotesFeed.Check(remote,CancellationToken.None).GetAwaiter().GetResult());
            var notes=first.GetAwaiter().GetResult();
            var note=notes[current];
            Check(note.date=="2026-01-01"&&remote.url.AbsoluteUri==ReleaseNotesFeed.Url&&note.body=="### 分类\n- 改进说明"&&note.bodyEn=="### Category\n- Improved notes",
                "raw endpoint, language extraction or release-only filtering failed");
            Check(ReferenceEquals(first,source.Refresh(current,wait,11000,CancellationToken.None))&&requests==1,
                "rapid reopening issued a duplicate changelog request");

            var reopened=new ReleaseNotesFeed(store);
            Check(reopened.WithCache(fallback).body==note.body&&reopened.WithCache(notes[beta]).body=="- 测试版说明"&&
                reopened.WithCache(Notes[2]).body=="- 修订历史"&&ReferenceEquals(reopened.WithCache(Notes[0]),Notes[0])&&
                !store.Exists("release-notes-cache-"+future+".json"),"single changelog did not update the bounded history cache");

            var revisions=ReleaseNotesFeed.Parse(Section(current,"<!-- release-only -->\n- 应用内隐藏\n<!-- /release-only -->")+
                Section(beta,"- malformed\n<!-- en\n- missing close")+Section("0.2.2","- Valid history"));
            Check(!revisions.ContainsKey(current)&&!revisions.ContainsKey(beta)&&revisions.ContainsKey("0.2.2"),
                "empty or malformed sections displaced valid changelog history");
            var invalid=new[]{
                new FeedResponse(HttpStatusCode.NotFound,""),
                new FeedResponse(HttpStatusCode.OK,Section(current,"- First")+Section(current,"- Duplicate"))
            };
            for(int i=0;i<invalid.Length;i++) {
                var handler=invalid[i];
                var failed=source.Refresh(current,token=>ReleaseNotesFeed.Check(handler,token),
                    15000+i*3000,CancellationToken.None).GetAwaiter().GetResult();
                Check(failed==null&&reopened.WithCache(fallback).body==note.body,"failed changelog replaced the cache");
            }
            var offline=reopened.Refresh(current,token=>{throw new HttpRequestException("offline");},29000,CancellationToken.None);
            Check(offline.GetAwaiter().GetResult()==null&&reopened.WithCache(fallback).body==note.body&&
                reopened.Refresh(current+".1-dev",wait,29000,CancellationToken.None).GetAwaiter().GetResult()==null&&requests==1,
                "offline or development request changed the fallback");
        }
        static void RemoteWindow(RuntimeStore store) {
            long now=10000;
            var history=Notes.Concat(new[]{new ReleaseNote {version="0.2.2-beta.1",body="- Beta"},
                new ReleaseNote {version="0.2.4",body="- Future"}}).ToArray();
            store.Write("release-notes-cache-0.2.1.json",new ReleaseNote {version="0.2.1",body="### 历史缓存",bodyEn="### Cached history"});
            using(var panel=new Panel(store,preview:true)) {
                panel.ReadClock=()=>now;
                panel.Window.Show();
                var response=new TaskCompletionSource<string>();
                int requests=0;
                panel.ReleaseNotesCheck=token=>{requests++;return response.Task;};
                panel.ShowReleaseNotes("0.2.3",history);
                var window=panel.ReleaseNotesWindow;
                var entries=(StackPanel)window.FindName("Entries");
                Check(requests==1&&entries.Children.Count==2&&!store.Exists("release-notes-read.json"),
                    "pending request blocked initial display or marked notes read");
                var remote=Section("0.2.3","### 远程修订\n<!-- en\n### Remote revision\n-->")+
                    Section("0.2.1","### 历史更新\n<!-- en\n### Revised history\n-->")+
                    Section("0.2.0","### 更早的更新\n<!-- en\n### Older revision\n-->")+
                    Section("0.2.4","### Future revision");
                response.SetResult(remote);
                PumpNotes(window,()=>entries.Children.Count==1);
                Check(ReferenceEquals(window,panel.ReleaseNotesWindow)&&((TextBlock)entries.Children[0]).Text=="远程修订"&&
                    !store.Exists("release-notes-read.json"),"remote revisions opened a second window or marked it read");
                panel.E<ComboBox>("LanguageSelect").SelectedIndex=1;
                Check(((TextBlock)entries.Children[0]).Text=="Remote revision","language switch used stale embedded content");
                panel.ShowReleaseNotes("0.2.3",Notes,manual:true);
                var versionRow=(TextBlock)entries.Children[0];
                var date=versionRow.Inlines.LastInline as System.Windows.Documents.Run;
                Check(date!=null&&date.Text.Trim()=="2026-01-01","missing release date: "+versionRow.Text+" / "+(date==null?"null":date.Text));
                Check(window.Title=="Release notes"&&HeadingText((TextBlock)entries.Children[0])=="v0.2.3"&&((TextBlock)entries.Children[1]).Text=="Remote revision"&&
                    entries.Children.OfType<TextBlock>().Select(HeadingText).Intersect(new[]{"v0.2.1","Revised history"}).Count()==2,
                    "manual review did not expand the open startup window or lost the current remote text");
                var expand=(Button)window.FindName("ExpandHistoryButton");
                Func<IEnumerable<string>> headings=()=>entries.Children.OfType<TextBlock>().Select(HeadingText).Where(label=>label.StartsWith("v0."));
                Check(expand.IsVisible&&headings().SequenceEqual(new[]{"v0.2.3","v0.2.2","v0.2.1"}),"manual review did not start with three stable releases");
                expand.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(!expand.IsVisible&&headings().SequenceEqual(new[]{"v0.2.3","v0.2.2","v0.2.2-beta.1","v0.2.1","v0.2.0"})&&
                    entries.Children.OfType<TextBlock>().Any(row=>row.Text=="Older revision")&&requests==1,
                    "expansion missed synchronized history, showed a newer version or issued a network request");
                var englishRow=entries.Children[1];
                panel.ShowReleaseNotes("0.2.3",Notes,manual:true);
                PumpNotes(window);
                Check(ReferenceEquals(englishRow,entries.Children[1])&&requests==1,"identical notes rebuilt the live list or repeated the request");
                window.Close();

                panel.ShowReleaseNotes("0.2.3",Notes);
                Check(panel.ReleaseNotesWindow==null&&requests==1,"an already read revision auto-opened or queried GitHub");
                now+=3000;
                response=new TaskCompletionSource<string>();
                panel.ShowReleaseNotes("0.2.3",Notes,manual:true);
                window=panel.ReleaseNotesWindow;
                entries=(StackPanel)window.FindName("Entries");
                Check(requests==2&&window.Title=="Release notes"&&((TextBlock)entries.Children[1]).Text=="Remote revision","manual reopen did not display the cache and refresh");
                Check(((Button)window.FindName("ExpandHistoryButton")).IsVisible&&headings().Count()==3,"a new manual window did not reset to three versions");
                response.SetResult(Section("0.2.3","### 再次修订\n<!-- en\n### Revised again\n-->"));
                PumpNotes(window,()=>((TextBlock)entries.Children[1]).Text=="Revised again");
                Check(((TextBlock)entries.Children[1]).Text=="Revised again"&&
                    store.Read<ReleaseNotesRead>("release-notes-read.json").version=="0.2.3","manual refresh did not apply or changed the read version");
                window.Close();
                now+=3000;
                response=new TaskCompletionSource<string>();
                panel.ShowReleaseNotes("0.2.3",Notes,manual:true);
                panel.ReleaseNotesWindow.Close();
                response.SetResult(remote);
                var feed=new ReleaseNotesFeed(store);
                PumpNotes(panel.Window,()=>feed.WithCache(Notes.Last()).body=="### 远程修订");
                Check(panel.ReleaseNotesWindow==null&&feed.WithCache(Notes.Last()).body=="### 远程修订",
                    "a late remote response reopened the dismissed window or failed to refresh its cache");
                now+=3000;
                panel.ReleaseNotesCheck=token=>Task.FromException<string>(new HttpRequestException("offline"));
                panel.ShowReleaseNotes("0.2.3",Notes,manual:true);
                window=panel.ReleaseNotesWindow;
                entries=(StackPanel)window.FindName("Entries");
                PumpNotes(window);
                Check(((TextBlock)entries.Children[1]).Text=="Remote revision"&&
                    entries.Children.OfType<TextBlock>().Any(row=>row.Text=="Revised history")&&
                    entries.Children.OfType<DockPanel>().Any(row=>((TextBlock)row.Children[1]).Text=="自动领取增加安全余量。"),
                    "offline reopen did not preserve cached and embedded notes");
                window.Close();
                panel.ReleaseNotesCheck=null;
                panel.ShowReleaseNotes("0.2.2",Notes,manual:true);
                panel.ReleaseNotesWindow.Close();
                Check(store.Read<ReleaseNotesRead>("release-notes-read.json").version=="0.2.3","a manual review rolled the read version back");
            }
        }
        static void PumpNotes(Window window,Func<bool> arrived=null) {
            var deadline=DateTime.UtcNow.AddSeconds(3);
            do {
                window.Dispatcher.Invoke(new Action(()=>Thread.Sleep(5)),System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            } while(arrived!=null&&!arrived()&&DateTime.UtcNow<deadline);
        }
        static void Render(Panel panel,ReleaseNote[] notes,ReleaseNote beta) {
            var output=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"release-notes-preview");Directory.CreateDirectory(output);
            double singleHeight=0;
            foreach(var scenario in new[]{"single","multiple","long","narrow"}) {
                var longNotes=scenario=="long"||scenario=="narrow";
                var content=scenario=="single"?notes.Take(1).ToArray():longNotes?new[]{new ReleaseNote {version="0.2.3",body=string.Join("\n",Enumerable.Repeat("- 更新内容较多时保持底部按钮可见，并在内容区域滚动查看。",24))}}:notes;
                var dialog=new ReleaseNotesDialog(panel.Window,"0.2.3",content);
                dialog.Window.WindowStartupLocation=WindowStartupLocation.Manual;dialog.Window.Left=-10000;dialog.Window.Top=-10000;
                if(scenario=="narrow") {dialog.Window.SizeToContent=SizeToContent.Manual;dialog.Window.Width=360;dialog.Window.Height=360;}
                dialog.Window.Show();dialog.Window.UpdateLayout();
                var surface=(FrameworkElement)dialog.Window.Content;
                var size=new Size(surface.ActualWidth,surface.ActualHeight);
                var scroll=(ScrollViewer)dialog.Window.FindName("NotesScroll");
                var bar=(ScrollBar)scroll.Template.FindName("PART_VerticalScrollBar",scroll);
                Check(ReferenceEquals(scroll.Style,panel.Window.FindResource("RecordScroll"))&&bar.Width==8&&
                    ReferenceEquals(bar.Style,panel.Window.FindResource(typeof(ScrollBar))),"notes did not reuse the panel scrollbar");
                var button=(Button)dialog.Window.FindName("DismissButton");var position=button.TranslatePoint(new Point(),surface);
                Check(position.Y>=0&&position.Y+button.ActualHeight<=size.Height&&button.ActualWidth>=100,"dismiss button clipped at "+size);
                Check(scroll.ViewportHeight>0&&(scroll.ScrollableHeight>0)==(scenario=="long"||scenario=="narrow"),"notes scroll inaccessible at "+size);
                Check(dialog.Window.ActualHeight<=dialog.Window.MaxHeight,"notes window exceeded work area limit");
                if(scenario=="single") {singleHeight=size.Height;Check(size.Width==480&&singleHeight<360,"short notes did not shrink to content: "+size);}
                if(scenario=="multiple")Check(size.Height>singleHeight&&size.Height<560,"multiple notes did not grow to content");
                if(scroll.ScrollableHeight>0) {scroll.ScrollToEnd();surface.UpdateLayout();Check(scroll.VerticalOffset==scroll.ScrollableHeight,"last release cannot be reached by scrolling");}
                scroll.ScrollToHome();surface.UpdateLayout();
                var image=new RenderTargetBitmap((int)Math.Ceiling(size.Width),(int)Math.Ceiling(size.Height),96,96,PixelFormats.Pbgra32);image.Render(surface);
                var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(image));
                using(var file=File.Create(Path.Combine(output,"notes-"+scenario+".png")))encoder.Save(file);
                dialog.Window.Close();
            }
            var themes=panel.E<ComboBox>("ThemeSelect");
            var language=panel.E<ComboBox>("LanguageSelect");
            var preview=new ReleaseNotesDialog(panel.Window,beta.version,new[]{beta});
            preview.Window.Show();
            for(int index=0;index<themes.Items.Count;index++) {
                themes.SelectedIndex=index;
                for(int locale=0;locale<language.Items.Count;locale++) {
                    language.SelectedIndex=locale;preview.Window.UpdateLayout();
                    var english=locale==1;
                    var intro=(TextBlock)preview.Window.FindName("BetaNotice");
                    var entries=(StackPanel)preview.Window.FindName("Entries");
                    Check(intro.IsVisible&&intro.Text==(english?"Public beta":"公开测试版")&&
                        ((TextBlock)entries.Children[0]).Text==(english?"Panels and appearance":"面板与个性化")&&
                        preview.Window.Title==(english?"v0.3.3-beta.1 Release notes":"v0.3.3-beta.1 更新内容"),
                        "theme or language change did not reach the beta title and content");
                    var surface=(FrameworkElement)preview.Window.Content;
                    var image=new RenderTargetBitmap((int)Math.Ceiling(surface.ActualWidth),(int)Math.Ceiling(surface.ActualHeight),96,96,PixelFormats.Pbgra32);
                    image.Render(surface);
                    var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(image));
                    var theme=((ComboBoxItem)themes.Items[index]).Tag;
                    using(var file=File.Create(Path.Combine(output,"notes-beta-"+theme+(english?"-en":"-zh")+".png")))encoder.Save(file);
                }
            }
            preview.Window.Close();
            language.SelectedIndex=0;
        }
    }
}
