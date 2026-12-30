using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Forms=System.Windows.Forms;

namespace Tappo {
    internal sealed partial class Panel {
        sealed class AnnouncementLine {
            public string Marker {get;set;}
            public string Text {get;set;}
            public bool ParagraphBreak {get;set;}
        }
        static readonly Regex AnnouncementListItem=new Regex(@"^([-+*]|\d+[.)])\s+(.+)$");
        internal Func<CancellationToken,Task<AnnouncementFeed>> AnnouncementCheck;
        string latestVersion;
        string rejectedVersion;
        long rejectedUntil;
        static readonly long HintBackoff=(long)TimeSpan.FromDays(1).TotalMilliseconds;
        internal Forms.ToolStripMenuItem TrayUpdate;
        Announcement[] announcements=new Announcement[0];
        readonly HashSet<string> readAnnouncements=new HashSet<string>(StringComparer.Ordinal);
        readonly HashSet<string> notifiedAnnouncements=new HashSet<string>(StringComparer.Ordinal);
        Forms.ToolStripMenuItem trayAnnouncements;
        long nextAnnouncementCheck;
        bool announcementWaiting;

        void BindAnnouncements() {
            try {
                var state=install.Read<AnnouncementState>(Announcements.StateFile);
                if(state!=null) {
                    readAnnouncements.UnionWith(state.read??new string[0]);
                    notifiedAnnouncements.UnionWith(state.notified??new string[0]);
                    if(state.active!=null)announcements=Announcements.ForVersion(state.active,Updates.CurrentVersion);
                    rejectedVersion=state.rejectedVersion;
                    rejectedUntil=state.rejectedUntil;
                    latestVersion=FilterReleaseHint(Announcements.NewerRelease(state.latestVersion,Updates.DisplayVersion));
                }
            } catch(System.IO.IOException) {} catch(UnauthorizedAccessException) {} catch(ArgumentException) {} catch(InvalidOperationException) {}
            E<Button>("MiniAnnouncementButton").Click+=(s,e)=>OpenAnnouncements(!HasUnreadAnnouncements);
            E<Button>("ReadAnnouncements").Click+=(s,e)=>{
                var ids=announcements.Select(item=>item.id);
                if(SaveAnnouncements(readAnnouncements.Concat(ids),notifiedAnnouncements)) {
                    readAnnouncements.UnionWith(ids);
                    RenderAnnouncements();
                }
            };
            RenderAnnouncements();
        }

        string FilterReleaseHint(string version) {
            var now=ReadClock();
            if(rejectedUntil<=now||rejectedUntil>now+HintBackoff) {
                rejectedVersion=null;rejectedUntil=0;
            }
            return version==rejectedVersion?null:version;
        }

        ReleaseAsset failedPackage;
        bool CanUsePackage(UpdateInfo candidate) {
            // A feed can advertise a newer build, but cannot disprove a newer hint.
            if(candidate==null||!candidate.available||FilterReleaseHint(candidate.version)==null)return false;
            if(latestVersion!=null&&Updates.ParseVersion(candidate.version)<Updates.ParseVersion(latestVersion))return false;
            var asset=candidate.asset;
            return failedPackage==null||asset.browser_download_url!=failedPackage.browser_download_url||
                asset.size!=failedPackage.size||!string.Equals(asset.digest,failedPackage.digest,StringComparison.OrdinalIgnoreCase);
        }

        async Task<UpdateInfo> CheckPublishedUpdate(CancellationToken token) {
            if(AnnouncementCheck!=null) {
                AnnouncementFeed feed=null;
                try {feed=await AnnouncementCheck(token);}
                catch(Exception) { /* A failed feed read can still use Releases. */ }
                token.ThrowIfCancellationRequested();
                if(feed!=null&&CanUsePackage(feed.update))return feed.update;
            }
            return await UpdateCheck(token);
        }

        void RecordReleaseCheck(UpdateInfo result) {
            // Only an authoritative successful lookup can contradict a feed hint.
            if(result.available&&result.version==rejectedVersion) {
                rejectedVersion=null;rejectedUntil=0;
            }
            if(latestVersion!=null&&(!result.available||Updates.ParseVersion(result.version)<Updates.ParseVersion(latestVersion))) {
                rejectedVersion=latestVersion;
                rejectedUntil=ReadClock()+HintBackoff;
            }
            latestVersion=result.available?result.version:null;
            SaveAnnouncements(readAnnouncements,notifiedAnnouncements);
        }

        bool SaveAnnouncements(IEnumerable<string> read,IEnumerable<string> notified) {
            try {
                install.Write(Announcements.StateFile,new AnnouncementState {
                    active=announcements,latestVersion=latestVersion,
                    rejectedVersion=rejectedVersion,rejectedUntil=rejectedUntil,
                    read=read.Distinct(StringComparer.Ordinal).ToArray(),
                    notified=notified.Distinct(StringComparer.Ordinal).ToArray()
                });
                return true;
            } catch(System.IO.IOException) {return false;} catch(UnauthorizedAccessException) {return false;}
        }

        internal async Task CheckAnnouncements() {
            if(AnnouncementCheck==null||disposed||ReadClock()<nextAnnouncementCheck)return;
            nextAnnouncementCheck=ReadClock()+(long)TimeSpan.FromHours(6).TotalMilliseconds;
            AnnouncementFeed result;
            try {result=await AnnouncementCheck(remoteCancellation.Token);}
            catch {if(!disposed)NotifyAnnouncements();return;}
            if(disposed||result==null)return;
            announcements=result.active;
            if(!checkingUpdates&&!downloadingUpdate&&updateStage==null) {
                var hint=FilterReleaseHint(result.latestVersion);
                // An older feed (even one matching the installed version) is not a withdrawal.
                if(result.hintWithdrawn||hint!=null&&(latestVersion==null||Updates.ParseVersion(hint)>=Updates.ParseVersion(latestVersion))) {
                    latestVersion=hint;
                    ApplyUpdateHint();
                }
            }
            RenderAnnouncements();
            SaveAnnouncements(readAnnouncements,notifiedAnnouncements);
            NotifyAnnouncements();
        }

        void NotifyAnnouncements() {
            announcementWaiting=false;
            if(tray==null||disposed||AllowExit)return;
            var fresh=announcements.Where(item=>!readAnnouncements.Contains(item.id)&&!notifiedAnnouncements.Contains(item.id)).ToArray();
            if(fresh.Length==0)return;
            // Re-evaluate the current feed after the preceding balloon closes. Unsent IDs
            // remain eligible after a restart, a withdrawal or a read while queued is respected.
            if(balloonClick!=null) {announcementWaiting=true;return;}
            var message=fresh[0].Text(appearance.language);
            if(!ShowBalloon(message.title,AnnouncementSummary(message.body),()=>OpenAnnouncements()))return;
            notifiedAnnouncements.UnionWith(fresh.Select(item=>item.id));
            SaveAnnouncements(readAnnouncements,notifiedAnnouncements);
        }

        static IEnumerable<AnnouncementLine> AnnouncementLines(string body) {
            bool hasContent=false,paragraphBreak=false;
            foreach(var raw in body.Replace("\r\n","\n").Replace('\r','\n').Split('\n')) {
                var line=raw.Trim();
                if(line.Length==0) {paragraphBreak=hasContent;continue;}
                var item=AnnouncementListItem.Match(line);
                var marker=item.Groups[1].Value;
                if(marker=="-"||marker=="+"||marker=="*")marker="•";
                yield return new AnnouncementLine {Marker=marker,Text=item.Success?item.Groups[2].Value:line,ParagraphBreak=paragraphBreak};
                hasContent=true;paragraphBreak=false;
            }
        }

        internal static string AnnouncementSummary(string body) {
            var lines=AnnouncementLines(body).ToArray();
            var highlights=lines.Where(line=>line.Marker.Length>0).Take(2).ToArray();
            var preview=highlights.Length>0?highlights:lines.TakeWhile(line=>!line.ParagraphBreak);
            var summary=Regex.Replace(string.Join(" ",preview.Select(line=>line.Text)),@"\s+"," ");
            const int length=120;
            if(summary.Length<=length)return summary;
            var end=StringInfo.ParseCombiningCharacters(summary).LastOrDefault(index=>index<length);
            return summary.Substring(0,end).TrimEnd()+"…";
        }

        bool HasUnreadAnnouncements {get{return announcements.Any(item=>!readAnnouncements.Contains(item.id));}}
        void OpenAnnouncements(bool showUpdate=false) {
            pendingAlertTarget=null;
            if(mini)ToggleView();
            if(mini)return;
            E<ListBox>("Navigation").SelectedValue="GlobalSettingsPage";
            var scroll=E<ScrollViewer>("GlobalSettingsScroll");
            if(showUpdate)scroll.ScrollToBottom();
            else scroll.ScrollToTop();
            if(!Window.IsVisible||Window.WindowState==WindowState.Minimized)Show();
            else Window.Activate();
        }

        void RefreshAnnouncementIndicators() {
            bool unread=HasUnreadAnnouncements;
            var visibility=unread?Visibility.Visible:Visibility.Collapsed;
            var version=update!=null&&update.available?update.version:latestVersion;
            var caption=version==null?null:UiText.Format("发现新版 v{0}",version);
            var label=unread||caption==null?UiText.Get("有未读公告"):caption;
            var badge=unread||caption!=null?Visibility.Visible:Visibility.Collapsed;
            foreach(var name in new[]{"AnnouncementsBadge","TitleAnnouncementsBadge"}) {
                var dot=E<FrameworkElement>(name);
                dot.Visibility=badge;
                dot.ToolTip=label;
                System.Windows.Automation.AutomationProperties.SetName(dot,label);
            }
            E<Button>("ReadAnnouncements").Visibility=visibility;
            var shortcut=E<Button>("MiniAnnouncementButton");
            shortcut.Content=label;
            shortcut.Visibility=mini?badge:Visibility.Collapsed;
            if(TrayUpdate!=null) {
                TrayUpdate.Available=caption!=null;
                TrayUpdate.Text=caption??"";
            }
            if(trayAnnouncements!=null) {
                trayAnnouncements.Available=announcements.Length>0;
                trayAnnouncements.Text=UiText.Get(unread?"查看公告（未读）":"查看公告");
            }
            RefreshTrayIcon(unread);
        }

        void RenderAnnouncements() {
            E<FrameworkElement>("AnnouncementsCard").Visibility=announcements.Length>0?Visibility.Visible:Visibility.Collapsed;
            E<ItemsControl>("AnnouncementItems").ItemsSource=announcements.Select(item=>item.Text(appearance.language))
                .Select(text=>new {text.title,lines=AnnouncementLines(text.body).ToArray()}).ToArray();
            RefreshAnnouncementIndicators();
        }
    }
}
