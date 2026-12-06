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
        internal Func<CancellationToken,Task<Announcement[]>> AnnouncementCheck;
        Announcement[] announcements=new Announcement[0];
        readonly HashSet<string> readAnnouncements=new HashSet<string>(StringComparer.Ordinal);
        readonly HashSet<string> notifiedAnnouncements=new HashSet<string>(StringComparer.Ordinal);
        Forms.ToolStripMenuItem trayAnnouncements;
        long nextAnnouncementCheck;

        void BindAnnouncements() {
            try {
                var state=install.Read<AnnouncementState>(Announcements.StateFile);
                if(state!=null) {
                    readAnnouncements.UnionWith(state.read??new string[0]);
                    notifiedAnnouncements.UnionWith(state.notified??new string[0]);
                    if(state.active!=null)announcements=Announcements.ForVersion(state.active,Updates.CurrentVersion);
                }
            } catch(System.IO.IOException) {} catch(UnauthorizedAccessException) {} catch(ArgumentException) {} catch(InvalidOperationException) {}
            E<Button>("MiniAnnouncementButton").Click+=(s,e)=>OpenAnnouncements();
            E<Button>("ReadAnnouncements").Click+=(s,e)=>{
                var ids=announcements.Select(item=>item.id);
                if(SaveAnnouncements(readAnnouncements.Concat(ids),notifiedAnnouncements)) {
                    readAnnouncements.UnionWith(ids);
                    RenderAnnouncements();
                }
            };
            RenderAnnouncements();
        }

        bool SaveAnnouncements(IEnumerable<string> read,IEnumerable<string> notified) {
            try {
                install.Write(Announcements.StateFile,new AnnouncementState {
                    active=announcements,
                    read=read.Distinct(StringComparer.Ordinal).ToArray(),
                    notified=notified.Distinct(StringComparer.Ordinal).ToArray()
                });
                return true;
            } catch(System.IO.IOException) {return false;} catch(UnauthorizedAccessException) {return false;}
        }

        internal async Task CheckAnnouncements() {
            if(AnnouncementCheck==null||disposed||ReadClock()<nextAnnouncementCheck)return;
            nextAnnouncementCheck=ReadClock()+(long)TimeSpan.FromHours(6).TotalMilliseconds;
            Announcement[] result;
            try {result=await AnnouncementCheck(remoteCancellation.Token);}
            catch {return;}
            if(disposed||result==null)return;
            announcements=result;
            RenderAnnouncements();
            var fresh=result.Where(item=>tray!=null&&!readAnnouncements.Contains(item.id)&&!notifiedAnnouncements.Contains(item.id)).ToArray();
            var ids=fresh.Select(item=>item.id);
            if(!SaveAnnouncements(readAnnouncements,notifiedAnnouncements.Concat(ids))||fresh.Length==0)return;
            notifiedAnnouncements.UnionWith(ids);
            var message=fresh[0].Text(appearance.language);
            tray.BalloonTipTitle=message.title;
            tray.BalloonTipText=AnnouncementSummary(message.body);
            tray.BalloonTipIcon=Forms.ToolTipIcon.None;
            tray.ShowBalloonTip(5000);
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

        void OpenAnnouncements() {
            if(mini)ToggleView();
            if(mini)return;
            E<ListBox>("Navigation").SelectedValue="GlobalSettingsPage";
            E<ScrollViewer>("GlobalSettingsScroll").ScrollToTop();
            if(!Window.IsVisible||Window.WindowState==WindowState.Minimized)Show();
            else Window.Activate();
        }

        void RefreshAnnouncementIndicators() {
            bool unread=announcements.Any(item=>!readAnnouncements.Contains(item.id));
            var visibility=unread?Visibility.Visible:Visibility.Collapsed;
            E<FrameworkElement>("AnnouncementsBadge").Visibility=visibility;
            E<FrameworkElement>("TitleAnnouncementsBadge").Visibility=visibility;
            E<Button>("ReadAnnouncements").Visibility=visibility;
            E<Button>("MiniAnnouncementButton").Visibility=mini?visibility:Visibility.Collapsed;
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
