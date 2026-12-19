using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Tappo {
    internal sealed class FeedbackDialog {
        // Retained by the panel for this instance only, including while the dialog is closed.
        internal sealed class ExportState {
            internal readonly object Origin=new object();
            internal Task<DiagnosticArchive> Job;
            internal bool Busy {get{return Job!=null&&!Job.IsCompleted;}}
        }
        // Only remember which binding wrote the ZIP, never read the user's clipboard.
        internal sealed class ClipboardState {
            [System.Runtime.InteropServices.DllImport("user32.dll")]
            static extern uint GetClipboardSequenceNumber();
            internal Func<uint> Sequence=GetClipboardSequenceNumber;
            internal Action<string> WriteFile=path=>Clipboard.SetFileDropList(new System.Collections.Specialized.StringCollection {path});
            internal Action<string> WriteLink=Clipboard.SetText;
            object source;
            uint sequence;
            internal void Copy(Target target,string path) {
                WriteFile(path);
                source=target.Export.Origin;
                sequence=Sequence();
            }
            internal bool HasZip {get{return source!=null&&sequence==Sequence();}}
            internal bool Other(Target target) {return HasZip&&source!=target.Export.Origin;}
            internal void CopyLink(string url) {WriteLink(url);source=null;}
        }
        internal sealed class Target {
            internal readonly RuntimeStore Store;
            internal readonly bool Configured;
            internal readonly ExportState Export;
            internal readonly string Warning;
            internal readonly string Id;
            readonly string caption,version,region;
            internal Target(string name,RuntimeStore store,bool unmanaged,ExportState export=null,string id=null,string warning=null) {
                Store=store;caption=name;Export=export??new ExportState();Warning=warning;
                Id=id??(store==null?null:store.InstanceId)??"";
                if(store==null) {Warning="无法访问此实例的目录，可直接反馈。";return;}
                string path;
                try {path=Instances.SavedPath(store.Root);}
                catch {path=null;Warning="实例配置读取失败，部分诊断信息可能不完整。";}
                Configured=unmanaged||path!=null||store.Exists("pending.json")||store.Exists("status.json")||
                    Warning!=null&&Directory.Exists(store.FilePath("diagnostics"));
                if(!Configured||string.IsNullOrEmpty(path))return;
                Snapshot state;
                try {
                    var status=store.ReadWorkerStatus("status.json");
                    if(status==null||status.identity==null||status.identity.instance!=(store.InstanceId??"primary")||
                        !DiagnosticSession.StatusBelongs(store,status,Instances.Key(store.Runtime)))return;
                    if(status.identity.target!=Instances.Key(path))return;
                    state=status.state;
                } catch {return;} // Damaged status must not block diagnostics.
                if(state==null)return;
                Version parsed;
                if(Version.TryParse(state.appVersion,out parsed))version=parsed.ToString();
                region=state.environment=="cn-cn-prod"?"国服":state.environment=="global-global-prod"?"国际服":null;
                if(region!=null)caption+=" · "+UiText.Get(region);
            }
            public override string ToString() {return caption;}
            internal string BugUrl() {
                var environment="Helper "+Updates.DisplayVersion+(version==null?"":" · Tappo "+version)+
                    (region==null?"":" · "+UiText.Get(region));
                return Updates.IssuesUrl+"/new?template=bug.yml&environment="+Uri.EscapeDataString(environment);
            }
        }

        readonly Window window;
        readonly ComboBox selector;
        readonly Func<RuntimeStore,DiagnosticSession> resolve;
        readonly Func<string> choose;
        readonly ClipboardState clipboard;
        readonly string directory;
        DiagnosticArchive file;
        bool closed,showPasteHint;
        Target Selected {get{return (Target)selector.SelectedItem;}}
        T Find<T>(string name) where T:FrameworkElement {return (T)window.FindName(name);}
        internal FeedbackDialog(Window owner,Target[] targets,string current,string directory,
            Func<RuntimeStore,DiagnosticSession> resolve,Action<string> open,Action<string> reveal,ClipboardState clipboard,Func<string> choose) {
            this.directory=directory;this.resolve=resolve;this.choose=choose;this.clipboard=clipboard;
            window=UiTheme.For(owner).ParseDialog(owner,"Dismiss",@"
<Window xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
        xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' Title='问题反馈'
        Width='452' SizeToContent='Height' ResizeMode='NoResize' WindowStartupLocation='CenterOwner'
        WindowStyle='None' AllowsTransparency='True' Background='Transparent' ShowInTaskbar='False'
        FontFamily='{DynamicResource UiFontFamily}' FontSize='{DynamicResource UiBodySize}' Foreground='{DynamicResource Ink}'>
  <Window.Resources>
    <Style TargetType='Button'>
      <Setter Property='Height' Value='32'/><Setter Property='Padding' Value='13,0'/>
      <Setter Property='Background' Value='White'/><Setter Property='Foreground' Value='{DynamicResource Ink}'/>
      <Setter Property='BorderBrush' Value='{DynamicResource AccentEdge}'/><Setter Property='BorderThickness' Value='1'/>
      <Setter Property='Cursor' Value='Hand'/>
"+UiTheme.DialogButtonTemplate+@"
      <Style.Triggers><Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='0.6'/></Trigger></Style.Triggers>
    </Style>
    <Style TargetType='TextBlock'>
      <Setter Property='TextWrapping' Value='Wrap'/>
    </Style>
  </Window.Resources>
  <Border Background='White' BorderBrush='#DDD7CE' BorderThickness='1' CornerRadius='16' Padding='20,15,20,18'>
    <StackPanel>
      <DockPanel x:Name='Grip' Background='Transparent'>
        <Button x:Name='Dismiss' DockPanel.Dock='Right' Content='×' Width='30' Height='30' Padding='0' Background='Transparent' BorderThickness='0' FontSize='20' AutomationProperties.Name='关闭弹窗'/>
        <TextBlock Text='问题反馈' FontSize='16' FontWeight='{DynamicResource UiHeadingWeight}' VerticalAlignment='Center'/>
      </DockPanel>
      <TextBlock x:Name='Guide' Margin='0,9,0,14' LineHeight='21'/>
      <Border Background='{DynamicResource FieldBackground}' CornerRadius='12' Padding='14'>
        <StackPanel>
          <DockPanel LastChildFill='False'>
            <ComboBox x:Name='Selector' DockPanel.Dock='Right' Width='198' Height='32' AutomationProperties.Name='反馈实例'/>
            <TextBlock x:Name='Heading' VerticalAlignment='Center' FontWeight='{DynamicResource UiHeadingWeight}'/>
          </DockPanel>
          <TextBlock x:Name='Summary' Margin='0,8,0,0' Foreground='{DynamicResource Muted}'/>
          <WrapPanel x:Name='Actions' Margin='0,10,0,0'>
            <Button x:Name='Generate'/>
            <Button x:Name='SaveAs' Content='另存并复制' Margin='7,0,0,0'/>
            <Button x:Name='Reveal' Content='打开位置' Margin='7,0,0,0'/>
            <Button x:Name='Copy' Content='再次复制' Margin='7,0,0,0' Background='{DynamicResource AccentFill}' Foreground='{DynamicResource AccentOnFill}'/>
          </WrapPanel>
          <TextBlock x:Name='ClipboardWarning' Text='上次复制的是另一个桌宠的日志，请勿直接粘贴。' Margin='0,10,0,0' Foreground='{DynamicResource AccentInk}' AutomationProperties.LiveSetting='Polite'/>
          <TextBlock x:Name='Notice' Margin='0,10,0,0' Foreground='{DynamicResource AccentInk}' AutomationProperties.LiveSetting='Polite'/>
        </StackPanel>
      </Border>
      <StackPanel x:Name='LinkFallback' Visibility='Collapsed' Margin='0,10,0,0'>
        <TextBlock x:Name='LinkHint' Text='无法打开浏览器，请复制链接后手动访问。' AutomationProperties.LiveSetting='Polite'/>
        <DockPanel Margin='0,6,0,0'>
          <Button x:Name='CopyLink' Content='复制链接' DockPanel.Dock='Right' Margin='8,0,0,0'/>
          <Border Background='{DynamicResource FieldBackground}' BorderBrush='{DynamicResource FieldBorder}' BorderThickness='1' CornerRadius='8' Padding='6,0'>
            <TextBox x:Name='LinkUrl' IsReadOnly='True' VerticalContentAlignment='Center' AutomationProperties.Name='反馈链接'
                     Background='Transparent' Foreground='{DynamicResource Ink}' BorderThickness='0'/>
          </Border>
        </DockPanel>
      </StackPanel>
      <TextBlock Text='日志不会自动上传。GitHub 内容公开，提交前请检查附件。' Foreground='{DynamicResource Muted}' Margin='0,12,0,17' LineHeight='19'/>
      <DockPanel LastChildFill='False'>
        <Button x:Name='Existing' Content='已有反馈 ↗' Background='Transparent' BorderThickness='0' Padding='0' Foreground='{DynamicResource AccentInk}'/>
        <StackPanel DockPanel.Dock='Right' Orientation='Horizontal'>
          <Button x:Name='Suggest' Content='提出建议 ↗' Margin='0,0,8,0'/>
          <Button x:Name='Report' Content='反馈问题 ↗' Background='{DynamicResource AccentFill}' Foreground='{DynamicResource AccentOnFill}'/>
        </StackPanel>
      </DockPanel>
    </StackPanel>
  </Border>
</Window>");
            window.Owner=owner;
            selector=Find<ComboBox>("Selector");
            selector.Style=(Style)owner.FindResource("ParameterSelect");
            selector.ItemsSource=targets;
            selector.Visibility=targets.Length>1?Visibility.Visible:Visibility.Collapsed;
            window.Closed+=(s,e)=>closed=true;
            selector.SelectionChanged+=async(s,e)=>{
                Find<StackPanel>("LinkFallback").Visibility=Visibility.Collapsed;
                await ShowExport();
            };
            window.Activated+=(s,e)=>UpdateClipboardHint();
            selector.SelectedItem=targets.FirstOrDefault(t=>t.Id==current)??targets.First();
            Find<DockPanel>("Grip").MouseLeftButtonDown+=(s,e)=>{if(e.LeftButton==MouseButtonState.Pressed)window.DragMove();};
            Find<Button>("Dismiss").Click+=(s,e)=>window.Close();
            window.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape&&!selector.IsDropDownOpen){e.Handled=true;window.Close();}};
            Find<Button>("Generate").Click+=async(s,e)=>await Generate(false);
            Find<Button>("SaveAs").Click+=async(s,e)=>await Generate(true);
            Find<Button>("Copy").Click+=(s,e)=>UseFile(CopyArchive);
            Find<Button>("Reveal").Click+=(s,e)=>UseFile(reveal);
            Find<Button>("CopyLink").Click+=(s,e)=>CopyLink();
            Find<Button>("Existing").Click+=(s,e)=>Open(open,Updates.IssuesUrl);
            Find<Button>("Report").Click+=(s,e)=>Open(open,Selected.BugUrl());
            Find<Button>("Suggest").Click+=(s,e)=>Open(open,Updates.IssuesUrl+"/new?template=feature.yml");
        }
        void Notice(string message) {
            var text=Find<TextBlock>("Notice");
            text.Text=message;
            text.Visibility=string.IsNullOrEmpty(message)?Visibility.Collapsed:Visibility.Visible;
        }
        void Refresh(bool failed=false) {
            Notice(Selected.Warning==null?null:UiText.Get(Selected.Warning));
            var busy=Selected.Export.Busy;
            var ready=file!=null;
            var configured=Selected.Configured;
            selector.IsEnabled=!busy;
            Find<Button>("CopyLink").IsEnabled=!busy;
            showPasteHint=false;
            UpdateClipboardHint();
            Find<TextBlock>("Heading").Text=UiText.Get(ready?"诊断日志已生成":"诊断日志");
            Find<TextBlock>("Guide").Text=UiText.Get(!configured?"可以直接反馈问题或提出建议。":ready?
                "可将日志拖入 GitHub 问题描述或评论。":"遇到运行异常？附上诊断日志有助于定位问题。");
            var summary=Find<TextBlock>("Summary");
            summary.Visibility=ready||!configured?Visibility.Visible:Visibility.Collapsed;
            summary.Text=ready?Path.GetFileName(file.FileName):UiText.Get("当前实例尚未配置，暂无可导出的日志。");
            Find<WrapPanel>("Actions").Visibility=configured?Visibility.Visible:Visibility.Collapsed;
            Find<Button>("Copy").Visibility=Find<Button>("Reveal").Visibility=ready?Visibility.Visible:Visibility.Collapsed;
            Find<Button>("SaveAs").Visibility=failed?Visibility.Visible:Visibility.Collapsed;
            var generate=Find<Button>("Generate");
            generate.IsEnabled=!busy;
            generate.Content=UiText.Get(busy?"正在生成…":failed?"重试并复制":ready?"重新生成并复制":"生成并复制");
        }
        internal static Microsoft.Win32.SaveFileDialog SaveDialog() {
            return new Microsoft.Win32.SaveFileDialog {Title=UiText.Get("导出日志"),
                Filter=UiText.Get("日志文件 (*.zip)|*.zip"),DefaultExt=".zip",
                FileName="Tappo-logs-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".zip",OverwritePrompt=true};
        }
        async Task Generate(bool saveAs) {
            if(Selected.Export.Busy||!Selected.Configured)return;
            try {
                var output=Path.Combine(directory,"Tappo-logs-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N").Substring(0,6)+".zip");
                if(saveAs) {
                    var dialog=SaveDialog();
                    output=choose!=null?choose():dialog.ShowDialog(window)==true?dialog.FileName:null;
                    if(string.IsNullOrEmpty(output))return;
                }
                var store=Selected.Store;
                var collector=resolve(store);
                var overwrite=saveAs&&File.Exists(output);
                Selected.Export.Job=Task.Run(()=>{
                    if(!saveAs)Directory.CreateDirectory(directory);
                    return collector!=null?collector.Export(output,overwrite):DiagnosticSession.ExportExisting(store,output,overwrite);
                });
                await ShowExport(true);
            } catch(Exception error) {Notice(UiText.Format("日志保存失败：{0}",error.Message));}
        }
        async Task ShowExport(bool copyAfterExport=false) {
            var target=Selected;
            var job=target.Export.Job;
            file=null;Refresh();
            if(job==null||!target.Configured)return;
            try {
                var output=await job;
                if(closed||target!=Selected||target.Export.Job!=job)return;
                if(output.Matches())file=output;
                else target.Export.Job=null;
                Refresh();
                if(file==null)Notice(UiText.Get("文件已更改或无法读取，请重新生成。"));
                else if(copyAfterExport)CopyArchive(file.FileName);
            } catch(Exception error) {
                if(closed||target!=Selected||target.Export.Job!=job)return;
                Refresh(true);
                Notice(UiText.Format("日志保存失败：{0}",error.Message));
            }
        }
        void UpdateClipboardHint() {
            Find<TextBlock>("ClipboardWarning").Visibility=clipboard.Other(Selected)?Visibility.Visible:Visibility.Collapsed;
            if(showPasteHint&&!clipboard.HasZip) {
                showPasteHint=false;
                Find<TextBlock>("Guide").Text=UiText.Get("可将日志拖入 GitHub 问题描述或评论。");
            }
        }
        void CopyArchive(string path) {
            var guide=Find<TextBlock>("Guide");
            try {
                clipboard.Copy(Selected,path);
                showPasteHint=true;
                guide.Text=UiText.Get("日志已复制，请在 GitHub 问题描述或评论中粘贴。");
                Find<TextBlock>("LinkHint").Text=UiText.Get("无法打开浏览器，请复制链接后手动访问。");
            } catch {
                showPasteHint=false;
                guide.Text=UiText.Get("复制失败，请打开位置后拖入文件。");
            }
            UpdateClipboardHint();
        }
        void UseFile(Action<string> action) {
            if(file==null||!file.Matches()) {
                Selected.Export.Job=null;file=null;Refresh();Notice(UiText.Get("文件已更改或无法读取，请重新生成。"));return;
            }
            try {action(file.FileName);}
            catch {Notice(UiText.Format("请手动打开：{0}",file.FileName));}
        }
        void Open(Action<string> open,string url) {
            var fallback=Find<StackPanel>("LinkFallback");
            try {open(url);fallback.Visibility=Visibility.Collapsed;}
            catch {
                Find<TextBox>("LinkUrl").Text=url;
                Find<TextBlock>("LinkHint").Text=UiText.Get("无法打开浏览器，请复制链接后手动访问。");
                fallback.Visibility=Visibility.Visible;
            }
        }
        void CopyLink() {
            var box=Find<TextBox>("LinkUrl");
            var hint=Find<TextBlock>("LinkHint");
            try {
                clipboard.CopyLink(box.Text);
                UpdateClipboardHint();
                hint.Text=UiText.Get("链接已复制，请在浏览器中打开。");
            } catch {
                hint.Text=UiText.Get("复制失败，请手动复制下方链接。");
                box.Focus();box.SelectAll();
            }
        }
        internal void Show() {
            var shade=(Border)window.Owner.FindName("ModalShade");
            var previous=shade.Visibility;
            shade.Visibility=Visibility.Visible;
            try {window.ShowDialog();}
            finally {shade.Visibility=previous;}
        }
    }
}
