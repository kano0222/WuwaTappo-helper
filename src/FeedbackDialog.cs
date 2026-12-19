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
            internal Task<DiagnosticArchive> Job;
            internal bool Busy {get{return Job!=null&&!Job.IsCompleted;}}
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
                return Updates.IssuesUrl+"/new?template=bug.yml&helper="+Uri.EscapeDataString(Updates.DisplayVersion)+
                    (version==null?"":"&pet="+version)+(region==null?"":"&region="+Uri.EscapeDataString(region));
            }
        }

        readonly Window window;
        readonly ComboBox selector;
        readonly Func<RuntimeStore,DiagnosticSession> resolve;
        readonly Func<string> choose;
        readonly string directory;
        DiagnosticArchive file;
        bool closed;
        Target Selected {get{return (Target)selector.SelectedItem;}}
        T Find<T>(string name) where T:FrameworkElement {return (T)window.FindName(name);}
        internal FeedbackDialog(Window owner,Target[] targets,string current,string directory,
            Func<RuntimeStore,DiagnosticSession> resolve,Action<string> open,Action<string> reveal,Action<string> copy,Func<string> choose) {
            this.directory=directory;this.resolve=resolve;this.choose=choose;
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
          <TextBlock x:Name='Heading' FontWeight='{DynamicResource UiHeadingWeight}'/>
          <ComboBox x:Name='Selector' Height='32' Margin='0,10,0,0' AutomationProperties.Name='反馈实例'/>
          <TextBlock x:Name='Single' Margin='0,8,0,0'/>
          <TextBlock x:Name='Summary' Margin='0,9,0,0' Foreground='{DynamicResource Muted}'/>
          <WrapPanel x:Name='Actions' Margin='0,12,0,0'>
            <Button x:Name='Copy' Content='复制文件' Margin='0,0,7,0'/>
            <Button x:Name='Reveal' Content='打开位置' Margin='0,0,7,0'/>
            <Button x:Name='Generate' Background='{DynamicResource AccentFill}' Foreground='{DynamicResource AccentOnFill}'/>
            <Button x:Name='SaveAs' Content='另存为' Margin='7,0,0,0'/>
          </WrapPanel>
          <TextBlock x:Name='Notice' Margin='0,10,0,0' Foreground='{DynamicResource AccentInk}' AutomationProperties.LiveSetting='Polite'/>
        </StackPanel>
      </Border>
      <TextBlock Text='日志仅保存在本地，不会自动上传。GitHub 附件公开可见，发送前请检查内容。' Foreground='{DynamicResource Muted}' Margin='0,12,0,17' LineHeight='19'/>
      <StackPanel Orientation='Horizontal' HorizontalAlignment='Right'>
        <Button x:Name='Suggest' Content='提出建议 ↗' Margin='0,0,8,0'/>
        <Button x:Name='Report' Content='反馈问题 ↗' Background='{DynamicResource AccentFill}' Foreground='{DynamicResource AccentOnFill}'/>
      </StackPanel>
    </StackPanel>
  </Border>
</Window>");
            window.Owner=owner;
            selector=Find<ComboBox>("Selector");
            selector.Style=(Style)owner.FindResource("ParameterSelect");
            selector.ItemsSource=targets;
            selector.Visibility=targets.Length>1?Visibility.Visible:Visibility.Collapsed;
            Find<TextBlock>("Single").Visibility=targets.Length>1?Visibility.Collapsed:Visibility.Visible;
            window.Closed+=(s,e)=>closed=true;
            selector.SelectionChanged+=async(s,e)=>await ShowExport();
            selector.SelectedItem=targets.FirstOrDefault(t=>t.Id==current)??targets.First();
            Find<DockPanel>("Grip").MouseLeftButtonDown+=(s,e)=>{if(e.LeftButton==MouseButtonState.Pressed)window.DragMove();};
            Find<Button>("Dismiss").Click+=(s,e)=>window.Close();
            window.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape&&!selector.IsDropDownOpen){e.Handled=true;window.Close();}};
            Find<Button>("Generate").Click+=async(s,e)=>await Generate(false);
            Find<Button>("SaveAs").Click+=async(s,e)=>await Generate(true);
            Find<Button>("Copy").Click+=(s,e)=>UseFile(copy,true);
            Find<Button>("Reveal").Click+=(s,e)=>UseFile(reveal,false);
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
            Find<TextBlock>("Single").Text=Selected.ToString();
            Find<TextBlock>("Heading").Text=UiText.Get(ready?"诊断日志已生成":"诊断日志");
            Find<TextBlock>("Guide").Text=UiText.Get(!configured?"可以直接反馈问题或提出建议。":ready?
                "请将 ZIP 拖入问题正文或评论，说明发生时间、操作步骤和实际现象。":
                "遇到运行异常时，请先生成诊断日志，随问题描述一起发送。");
            Find<TextBlock>("Summary").Text=ready?Path.GetFileName(file.FileName):UiText.Get(configured?
                "包含助手版本、运行状态和近期诊断记录。":"当前实例尚未配置，暂无可导出的日志。");
            Find<WrapPanel>("Actions").Visibility=configured?Visibility.Visible:Visibility.Collapsed;
            Find<Button>("Copy").Visibility=Find<Button>("Reveal").Visibility=ready?Visibility.Visible:Visibility.Collapsed;
            Find<Button>("SaveAs").Visibility=failed?Visibility.Visible:Visibility.Collapsed;
            var generate=Find<Button>("Generate");
            generate.IsEnabled=!busy;
            generate.Content=UiText.Get(busy?"正在生成…":failed?"重试":ready?"重新生成":"生成诊断日志");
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
                await ShowExport();
            } catch(Exception error) {Notice(UiText.Format("日志保存失败：{0}",error.Message));}
        }
        async Task ShowExport() {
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
            } catch(Exception error) {
                if(closed||target!=Selected||target.Export.Job!=job)return;
                Refresh(true);
                Notice(UiText.Format("日志保存失败：{0}",error.Message));
            }
        }
        internal static void CopyFile(string path) {
            Clipboard.SetFileDropList(new System.Collections.Specialized.StringCollection {path});
        }
        void UseFile(Action<string> action,bool copy) {
            if(file==null||!file.Matches()) {
                Selected.Export.Job=null;file=null;Refresh();Notice(UiText.Get("文件已更改或无法读取，请重新生成。"));return;
            }
            try {action(file.FileName);Notice(copy?UiText.Get("已复制文件，可粘贴到支持附件的应用。"):null);}
            catch {Notice(copy?UiText.Get("复制失败，请打开位置后拖入文件。"):UiText.Format("请手动打开：{0}",file.FileName));}
        }
        void Open(Action<string> open,string url) {
            try {open(url);Notice(null);}
            catch {Notice(UiText.Format("无法打开浏览器，请手动访问 {0}",Updates.IssuesUrl));}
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
