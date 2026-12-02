using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Xml;

internal static class Preview {
    [STAThread]
    private static int Main(string[] args) {
        try {
            var app = new Application();
            var window = LoadWindow(args[0]);
            if (Array.IndexOf(args, "--harvest") >= 0) {
                ((TabControl)window.FindName("RecordTabs")).SelectedValue = "HarvestPage";
            }
            if (Array.IndexOf(args, "--logs") >= 0) {
                ((ListBox)window.FindName("Navigation")).SelectedValue = "ActivityPage";
            }
            if (Array.IndexOf(args, "--statistics") >= 0) {
                ((ListBox)window.FindName("Navigation")).SelectedValue = "HarvestPage";
            }
            if (Array.IndexOf(args, "--settings") >= 0) {
                ((ListBox)window.FindName("Navigation")).SelectedValue = "SettingsPage";
            }
            if (Array.IndexOf(args, "--alert") >= 0) {
                ((TextBlock)window.FindName("RunAlertText")).Text = "补充次数暂时失败，等待后台重试。\n宝箱进度保留上次同步结果。";
                ((FrameworkElement)window.FindName("RunAlert")).Visibility = Visibility.Visible;
            }

            if (args[1] == "--show") {
                ((FrameworkElement)window.FindName("TitleGrip")).MouseLeftButtonDown += (sender, e) => window.DragMove();
                ((Button)window.FindName("Minimize")).Click += (sender, e) => window.WindowState = WindowState.Minimized;
                ((Button)window.FindName("Close")).Click += (sender, e) => window.Close();
                return app.Run(window);
            }

            var surface = (FrameworkElement)window.Content;
            var size = new Size(window.Width, window.Height);
            surface.Measure(size);
            surface.Arrange(new Rect(size));
            surface.UpdateLayout();
            var bitmap = new RenderTargetBitmap((int)size.Width, (int)size.Height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(surface);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var output = File.Create(args[1])) encoder.Save(output);
            window.Close();
            return 0;
        } catch (Exception error) {
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    private static Window LoadWindow(string root) {
        var source = new XmlDocument();
        source.Load(Path.Combine(root, "src", "Panel.xaml"));
        var prototype = new XmlDocument();
        prototype.Load(Path.Combine(root, "preview", "full-panel", "Panel.xaml"));

        // Merge the original WPF resources without constructing the production panel.
        var namespaces = new XmlNamespaceManager(source.NameTable);
        namespaces.AddNamespace("wpf", source.DocumentElement.NamespaceURI);
        var productionResources = source.SelectSingleNode("/wpf:Window/wpf:Window.Resources", namespaces);
        var sharedResources = prototype.SelectSingleNode("//wpf:ResourceDictionary.MergedDictionaries/wpf:ResourceDictionary", namespaces);
        foreach (XmlNode resource in productionResources.ChildNodes) {
            sharedResources.AppendChild(prototype.ImportNode(resource, true));
        }

        var window = (Window)XamlReader.Parse(prototype.OuterXml);
        ((Image)window.FindName("AppIcon")).Source = BitmapFrame.Create(new Uri(Path.Combine(root, "assets", "helper.ico")));
        var boost = new SolidColorBrush(Color.FromRgb(0xC8, 0x92, 0x47));
        var claim = new SolidColorBrush(Color.FromRgb(0x64, 0x90, 0x6B));
        var status = new SolidColorBrush(Color.FromRgb(0xA5, 0x9B, 0x8F));
        ((ItemsControl)window.FindName("ActivityRecords")).ItemsSource = new[] {
            new Record("补充可用次数 +100", "12:31", boost),
            new Record("补充可用次数 +100", "12:27", boost),
            new Record("宝箱二领取已确认", "12:22", claim),
            new Record("宝箱一领取已确认", "12:10", claim),
            new Record("已重新连接桌宠", "11:58", status),
            new Record("已连接桌宠", "11:45", status),
            new Record("已启动后台", "11:45", status),
            new Record("已暂停后台", "11:39", status),
            new Record("宝箱二领取已确认", "11:37", claim),
            new Record("补充可用次数 +100", "11:31", boost),
            new Record("宝箱一领取已确认", "11:24", claim),
            new Record("补充可用次数 +100", "11:17", boost)
        };
        ConfigureRewards(window);
        ConfigureLog(window);
        ConfigureSettings(window);
        var navigation = (ListBox)window.FindName("Navigation");
        var instances = (ListBox)window.FindName("InstanceTabs");
        var international = (FrameworkElement)window.FindName("InternationalEmptyPage");
        Action showPage = () => {
            bool noPreviewData = (string)instances.SelectedValue == "global" && (string)navigation.SelectedValue != "SettingsPage";
            international.Visibility = noPreviewData ? Visibility.Visible : Visibility.Collapsed;
            foreach (ListBoxItem item in navigation.Items) {
                var page = (FrameworkElement)window.FindName((string)item.Tag);
                page.Visibility = item.IsSelected && !noPreviewData ? Visibility.Visible : Visibility.Collapsed;
            }
        };
        navigation.SelectionChanged += (sender, e) => showPage();
        instances.SelectionChanged += (sender, e) => showPage();
        var recordTabs = (TabControl)window.FindName("RecordTabs");
        recordTabs.SelectionChanged += (sender, e) => {
            var viewport = recordTabs.Template.FindName("RecordViewport", recordTabs) as ScrollViewer;
            if (viewport != null) viewport.ScrollToTop();
        };
        ((Button)window.FindName("RecordDetails")).Click += (sender, e) => {
            navigation.SelectedValue = recordTabs.SelectedValue;
            ((ListBoxItem)navigation.SelectedItem).Focus();
        };
        return window;
    }

    private static void ConfigureRewards(Window window) {
        var today = new DateTime(2026, 12, 1);
        var purple = new SolidColorBrush(Color.FromRgb(0x79, 0x44, 0x87));
        var blue = new SolidColorBrush(Color.FromRgb(0x3B, 0x64, 0x86));
        var neutral = new SolidColorBrush(Color.FromRgb(0x30, 0x2C, 0x28));
        var rewards = new[] {
            new Reward("角色", "秧秧 · 经典", today.AddHours(12).AddMinutes(22), purple),
            new Reward("装扮", "星星发夹", today.AddHours(12).AddMinutes(10), blue),
            new Reward("摆件", "小小声骸", today.AddHours(11).AddMinutes(37), neutral),
            new Reward("装扮", "蓝色缎带", today.AddHours(11).AddMinutes(24), neutral),
            new Reward("角色", "炽霞 · 经典", today.AddHours(11).AddMinutes(5), purple),
            new Reward("摆件", "折纸星星", today.AddHours(10).AddMinutes(52), neutral),
            new Reward("装扮", "暖色围巾", today.AddDays(-1).AddHours(20).AddMinutes(41), blue),
            new Reward("摆件", "迷你唱片", today.AddDays(-1).AddHours(20).AddMinutes(12), purple),
            new Reward("角色", "白芷 · 经典", today.AddDays(-2).AddHours(18).AddMinutes(26), blue),
            new Reward("摆件", "桌边小夜灯", today.AddDays(-8).AddHours(19).AddMinutes(6), neutral)
        }.OrderByDescending(reward => reward.AcquiredAt).ToArray();
        ((ItemsControl)window.FindName("HarvestRecords")).ItemsSource = rewards;
        ((TextBlock)window.FindName("TodayHarvestCount")).Text = rewards.Count(reward => reward.AcquiredAt.Date == today).ToString();
        var history = (ItemsControl)window.FindName("HarvestHistory");
        var viewport = (ScrollViewer)window.FindName("HarvestHistoryViewport");
        var period = (ComboBox)window.FindName("RewardPeriod");
        history.ItemsSource = rewards;
        period.SelectionChanged += (sender, e) => {
            int days = int.Parse((string)((ComboBoxItem)period.SelectedItem).Tag);
            history.ItemsSource = days == 0 ? rewards :
                rewards.Where(reward => reward.AcquiredAt >= today.AddDays(1 - days)).ToArray();
            viewport.ScrollToTop();
        };
    }

    private static void ConfigureLog(Window window) {
        var entries = new ObservableCollection<LogEntry>(new[] {
            new LogEntry("11:45:00", "INFO", "运行控制", "已启动国服后台。\n储备目标 2,000 次，补充速度 100 次/秒。"),
            new LogEntry("11:45:02", "INFO", "桌宠连接", "已连接桌宠主窗口。\n进程：WuwaTappo.exe，登录状态：已确认。"),
            new LogEntry("11:45:04", "INFO", "调度", "已读取两个宝箱的冷却时间。当前均未到领取时间，后台继续补充可用次数，并在冷却结束后重新检查领取条件。"),
            new LogEntry("11:46:12", "INFO", "次数补充", "可用次数达到储备目标，等待宝箱冷却结束。"),
            new LogEntry("11:58:08", "WARN", "桌宠连接", "桌宠连接暂时中断。当前轮询已暂停，等待重新连接。"),
            new LogEntry("11:58:14", "INFO", "桌宠连接", "连接已恢复，重新同步宝箱状态后继续运行。"),
            new LogEntry("12:10:00", "INFO", "宝箱一", "领取已确认。本次运行累计领取 1 个宝箱。"),
            new LogEntry("12:10:03", "INFO", "宝箱同步", "宝箱一进入新的冷却周期，宝箱二的可领取时间保持原记录。"),
            new LogEntry("12:22:52", "INFO", "宝箱二", "领取已确认。本次运行累计领取 2 个宝箱。"),
            new LogEntry("12:27:22", "INFO", "次数补充", "补充成功，可用次数增加 100 次。"),
            new LogEntry("12:30:52", "INFO", "调度", "当前余额低于储备目标，本轮继续补充次数。"),
            new LogEntry("12:31:01", "INFO", "次数补充", "补充成功，可用次数增加 100 次，当前可用 1,910 次。"),
            new LogEntry("12:31:36", "INFO", "宝箱同步", "已刷新冷却时间。宝箱一剩余 08:24，宝箱二剩余 21:16。")
        });
        var viewport = (ScrollViewer)window.FindName("LogViewport");
        var search = (TextBox)window.FindName("LogSearch");
        var follow = (Button)window.FindName("FollowLog");
        var view = CollectionViewSource.GetDefaultView(entries);
        view.Filter = item => item.ToString().IndexOf(search.Text.Trim(), StringComparison.OrdinalIgnoreCase) >= 0;
        ((ItemsControl)window.FindName("LogEntries")).ItemsSource = view;
        search.TextChanged += (sender, e) => {
            view.Refresh();
            viewport.ScrollToTop();
        };

        bool followLatest = true;
        follow.Click += (sender, e) => {
            followLatest = !followLatest;
            follow.Tag = followLatest ? null : "paused";
            follow.ToolTip = followLatest ? "暂停日志滚动" : "恢复日志滚动";
            if (followLatest) viewport.ScrollToEnd();
        };
        ((Button)window.FindName("LatestLog")).Click += (sender, e) => viewport.ScrollToEnd();
        ((Button)window.FindName("ExportLog")).Click += (sender, e) => {
            var dialog = new Microsoft.Win32.SaveFileDialog {
                Filter = "文本日志 (*.txt)|*.txt",
                FileName = "WuwaTappo-preview-log.txt"
            };
            if (dialog.ShowDialog(window) == true) {
                try {
                    File.WriteAllLines(dialog.FileName, entries.Select(entry => entry.ToString()));
                } catch (IOException error) {
                    MessageBox.Show(window, error.Message, "导出日志失败");
                } catch (UnauthorizedAccessException error) {
                    MessageBox.Show(window, error.Message, "导出日志失败");
                }
            }
        };

        // Playback adds sample rows only while the interactive log page is visible.
        var upcoming = new[] {
            new LogEntry("12:31:38", "INFO", "次数补充", "补充成功，可用次数增加 100 次。"),
            new LogEntry("12:31:40", "INFO", "调度", "已达到储备目标，等待宝箱冷却结束。"),
            new LogEntry("12:32:06", "INFO", "宝箱同步", "已更新两组宝箱的冷却时间。")
        };
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        var logPage = (FrameworkElement)window.FindName("ActivityPage");
        int next = 0;
        timer.Tick += (sender, e) => {
            entries.Add(upcoming[next++]);
            if (followLatest && string.IsNullOrWhiteSpace(search.Text)) viewport.ScrollToEnd();
            if (next == upcoming.Length) timer.Stop();
        };
        logPage.IsVisibleChanged += (sender, e) => {
            if (logPage.IsVisible && next < upcoming.Length) timer.Start();
            else timer.Stop();
        };
        window.Closed += (sender, e) => timer.Stop();
    }

    private static void ConfigureSettings(Window window) {
        var instances = (ListBox)window.FindName("InstanceTabs");
        var heading = (TextBlock)window.FindName("SettingsInstanceHeading");
        var path = (TextBlock)window.FindName("SettingsPath");
        var pathStatus = (TextBlock)window.FindName("SettingsPathStatus");
        var autoRun = (CheckBox)window.FindName("SettingsAutoRun");
        var paths = new[] { @"C:\WuwaTappo\WuwaTappo.exe", null };
        var autoRunEnabled = new[] { true, false };

        Action display = () => {
            int index = instances.SelectedIndex;
            var selectedPath = paths[index];
            var instance = (ListBoxItem)instances.SelectedItem;
            heading.Text = "实例设置 · " + instance.Content;
            path.Text = selectedPath ?? "尚未选择程序";
            path.ToolTip = selectedPath;
            pathStatus.Text = selectedPath == null ? "尚未配置" : "已配置";
            if (index == 1) instance.ToolTip = selectedPath == null ? "国际服尚未配置" : "国际服未运行";
            autoRun.IsChecked = autoRunEnabled[index];
        };
        instances.SelectionChanged += (sender, e) => display();
        autoRun.Click += (sender, e) => autoRunEnabled[instances.SelectedIndex] = autoRun.IsChecked == true;
        ((Button)window.FindName("ChooseSettingsPath")).Click += (sender, e) => {
            var dialog = new Microsoft.Win32.OpenFileDialog {
                Filter = "应用程序 (*.exe)|*.exe",
                RestoreDirectory = true
            };
            if (dialog.ShowDialog(window) == true) {
                paths[instances.SelectedIndex] = dialog.FileName;
                display();
            }
        };
        ((Button)window.FindName("CheckPreviewUpdate")).Click += (sender, e) => {
            var status = (TextBlock)window.FindName("PreviewUpdateStatus");
            status.Text = "预览未连接更新服务";
            status.Visibility = Visibility.Visible;
        };
        display();
    }

    private sealed class Record {
        public string Label { get; private set; }
        public string Time { get; private set; }
        public Brush Marker { get; private set; }

        public Record(string label, string time, Brush marker = null) {
            Label = label;
            Time = time;
            Marker = marker;
        }
    }

    private sealed class Reward {
        public string Type { get; private set; }
        public string Name { get; private set; }
        public DateTime AcquiredAt { get; private set; }
        public Brush NameColor { get; private set; }

        public Reward(string type, string name, DateTime acquiredAt, Brush nameColor) {
            Type = type;
            Name = name;
            AcquiredAt = acquiredAt;
            NameColor = nameColor;
        }
    }

    private sealed class LogEntry {
        public string Time { get; private set; }
        public string Level { get; private set; }
        public string Module { get; private set; }
        public string ModuleLabel { get { return "[" + Module + "]"; } }
        public string Message { get; private set; }

        public LogEntry(string time, string level, string module, string message) {
            Time = time;
            Level = level;
            Module = module;
            Message = message;
        }

        public override string ToString() {
            return Level + " " + Time + " " + ModuleLabel + " " + Message;
        }
    }
}
