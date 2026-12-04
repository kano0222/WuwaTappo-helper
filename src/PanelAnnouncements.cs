using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Forms=System.Windows.Forms;

namespace Tappo {
    internal sealed partial class Panel {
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
        }

        bool SaveAnnouncements(IEnumerable<string> read,IEnumerable<string> notified) {
            try {
                install.Write(Announcements.StateFile,new AnnouncementState {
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
            if(disposed)return;
            announcements=result;
            RenderAnnouncements();
            var fresh=result.Select(item=>item.id)
                .Where(id=>!readAnnouncements.Contains(id)&&!notifiedAnnouncements.Contains(id)).ToArray();
            if(tray==null||fresh.Length==0||!SaveAnnouncements(readAnnouncements,notifiedAnnouncements.Concat(fresh)))return;
            notifiedAnnouncements.UnionWith(fresh);
            tray.ShowBalloonTip(5000,UiText.Get("有未读公告"),UiText.Get("打开全局设置查看公告。"),Forms.ToolTipIcon.Info);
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
            E<ItemsControl>("AnnouncementItems").ItemsSource=announcements.Select(item=>item.Text(appearance.language)).ToArray();
            RefreshAnnouncementIndicators();
        }
    }
}
