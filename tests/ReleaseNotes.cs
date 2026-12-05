using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Tappo {
    internal static class ReleaseNotesChecks {
        [DllImport("user32.dll")]
        static extern bool IsWindowVisible(IntPtr handle);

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
            Check(string.Join(",",ReleaseNotes.Select(Notes,"0.2.3","0.2.0").Select(n=>n.version))=="0.2.3,0.2.2,0.2.1","skipped versions missing or incorrectly ordered");
            Check(ReleaseNotes.Select(Notes,"0.2.3","0.2.3").Length==0&&ReleaseNotes.Select(Notes,"0.2.2","0.2.3").Length==0,"same version or downgrade prompted again");
            Check(ReleaseNotes.Select(Notes,"0.2.4",null).Length==0&&ReleaseNotes.Select(Notes,"0.2.3.1-dev",null).Length==0,"missing or development release has misleading notes");
            var beta=Notes.Concat(new[]{new ReleaseNote {version="0.2.3-beta.1",body="- 测试内容"}}).ToArray();
            Check(ReleaseNotes.Select(beta,"0.2.3","0.2.3-beta.1").Single().version=="0.2.3","beta to stable update ignored");
            var embedded=Json.Decode<ReleaseNote[]>(Resources.Text("ReleaseNotes.json"));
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
                using(var first=ReleaseNotes.Open(root,"0.2.1",Notes)) {
                    Check(first!=null,"first notice unavailable");
                    Check(ReleaseNotes.Open(root,"0.2.1",Notes)==null,"concurrent panel duplicated notice");
                    Check(!File.Exists(Path.Combine(root,"runtime","release-notes-read.json")),"opening marked notes read");
                }
                using(var retry=ReleaseNotes.Open(root,"0.2.1",Notes)) {Check(retry!=null,"undismissed notice lost after restart");retry.MarkRead();}
                Check(ReleaseNotes.Open(root,"0.2.1",Notes)==null,"dismissed notice shown again");
                using(var skipped=ReleaseNotes.Open(root,"0.2.3",Notes))Check(skipped.Entries.Length==2,"persisted read state lost skipped versions");
                var store=new RuntimeStore(root);
                store.Write("preferences.json",new Preference {mode="clicker",autoRun=true});
                using(var panel=new Panel(store,true)) {
                    panel.InitializeTray();panel.Window.Show();
                    var status=new Status {running=true,pid=Process.GetCurrentProcess().Id,connected=true,at=DateTimeOffset.UtcNow.ToString("o")};
                    panel.ReadStatus=()=>status;
                    panel.ShowReleaseNotes("0.2.3",Notes);
                    panel.AutoRunOnOpen().GetAwaiter().GetResult();
                    Check(panel.ReleaseNotesWindow!=null&&panel.ReleaseNotesWindow.IsVisible&&panel.Window.IsVisible,"startup did not keep release notes visible");
                    var window=panel.ReleaseNotesWindow;
                    var entryLabels=((StackPanel)window.FindName("Entries")).Children.OfType<TextBlock>().Select(item=>item.Text).ToArray();
                    Check(window.Title=="v0.2.3 更新内容"&&entryLabels.SequenceEqual(new[]{"v0.2.2"}),"upgrade notes repeated the current heading or removed the older heading");
                    var notesHandle=new WindowInteropHelper(panel.ReleaseNotesWindow).Handle;
                    panel.E<Button>("CloseButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(!panel.Window.IsVisible&&panel.ReleaseNotesWindow!=null&&!IsWindowVisible(notesHandle),"close-to-tray did not hide both windows");
                    Check(store.Read<ReleaseNotesRead>("release-notes-read.json").version=="0.2.1","close-to-tray marked release notes read");
                    panel.Show();
                    Check(panel.Window.IsVisible&&IsWindowVisible(notesHandle),"tray restore lost unread release notes");
                    using(var second=new Panel(new RuntimeStore(Path.Combine(root,"instance"),"fixture",root),true)) {
                        second.Window.Show();second.ShowReleaseNotes("0.2.3",Notes);
                        Check(second.ReleaseNotesWindow==null,"instance showed duplicate notice");
                    }
                    ((Button)panel.ReleaseNotesWindow.FindName("DismissButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(panel.ReleaseNotesWindow==null&&panel.Window.IsVisible&&panel.Window.ShowInTaskbar,"dismissing release notes hid the panel");
                    Check(ReleaseNotes.Open(root,"0.2.3",Notes)==null,"dismissal did not persist read version");
                    panel.ShowReleaseNotes("0.2.3",Notes);Check(panel.ReleaseNotesWindow==null,"read notes reopened");
                }
                File.WriteAllText(Path.Combine(root,"runtime","release-notes-read.json"),"{corrupt");
                using(var corrupt=ReleaseNotes.Open(root,"0.2.3",Notes))Check(corrupt.Entries.Length==1,"damaged read state prevented the notice");
                File.Delete(Path.Combine(root,"runtime","release-notes-read.json"));
                using(var panel=new Panel(store,true)) {
                    panel.Window.Show();panel.ShowReleaseNotes("0.2.3",Notes);panel.AllowExit=true;panel.Window.Close();
                    Check(!File.Exists(Path.Combine(root,"runtime","release-notes-read.json")),"application exit marked unread notes read");
                }
                if(embedded.Any(n=>n.version==Updates.BuildVersion)) {
                    using(var panel=new Panel(new RuntimeStore(Path.Combine(root,"startup")))) {
                        panel.AutoShowReleaseNotes=true;panel.Window.Show();
                        panel.Window.Dispatcher.Invoke(new Action(()=>{}),System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                        Check(panel.ReleaseNotesWindow!=null&&panel.ReleaseNotesWindow.IsVisible,"release startup did not show embedded notes");
                        panel.AllowExit=true;panel.Window.Close();
                    }
                }
                var fresh=new RuntimeStore(Path.Combine(root,"first-install"));
                using(var panel=new Panel(fresh,true)) {
                    panel.Window.Show();panel.ShowReleaseNotes(currentBeta.version,embedded);
                    var window=panel.ReleaseNotesWindow;
                    var labels=((StackPanel)window.FindName("Entries")).Children.OfType<TextBlock>().Select(item=>item.Text).ToArray();
                    Check(window.Title=="v0.3.3-beta.1 更新内容"&&labels.First()=="面板与个性化"&&!labels.Any(label=>label.StartsWith("v0.")),
                        "first install repeated the current heading or included older releases");
                    ((Button)window.FindName("CloseButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(panel.ReleaseNotesWindow==null&&panel.Window.IsVisible&&
                        fresh.Read<ReleaseNotesRead>("release-notes-read.json").version==currentBeta.version,"top close did not preserve dismissal");
                }
                using(var panel=new Panel(new RuntimeStore(Path.Combine(root,"preview")),preview:true)) {
                    panel.Window.WindowStartupLocation=WindowStartupLocation.Manual;panel.Window.Left=-10000;panel.Window.Top=-10000;
                    panel.Window.Show();
                    Render(panel,ReleaseNotes.Select(Notes,"0.2.3","0.2.0"),currentBeta);
                }
                return checks;
            } finally {Directory.Delete(root,true);}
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
                    Check(intro.IsVisible&&intro.Text==(english?"This is a public beta.":"这是公开测试版。")&&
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
