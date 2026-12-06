using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Tappo {
    internal sealed class ReleaseNotesDialog {
        public readonly Window Window;
        readonly string version;
        ReleaseNote[] notes;
        string remoteStatus;
        bool manual;
        bool historyExpanded;
        public ReleaseNotesDialog(Window owner,string version,ReleaseNote[] notes,bool manual=false) {
            this.version=version;
            this.notes=(ReleaseNote[])notes.Clone();
            this.manual=manual;
            var theme=UiTheme.For(owner);
            Window=theme.Parse(@"
<Window xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
        xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
        Width='480' SizeToContent='Height' MinWidth='360'
        WindowStyle='None' AllowsTransparency='True' Background='Transparent' ShowInTaskbar='False'
        ResizeMode='CanResizeWithGrip' FontFamily='{DynamicResource UiFontFamily}' FontSize='{DynamicResource UiBodySize}' Foreground='#302C28'>
  <Window.Resources>
    <Style TargetType='Button'>
      <Setter Property='Background' Value='{DynamicResource AccentFill}'/><Setter Property='Foreground' Value='{DynamicResource AccentOnFill}'/>
      <Setter Property='BorderBrush' Value='{DynamicResource AccentFill}'/><Setter Property='BorderThickness' Value='1'/>
      <Setter Property='Padding' Value='18,0'/><Setter Property='Height' Value='40'/>
      <Setter Property='Cursor' Value='Hand'/><Setter Property='FocusVisualStyle' Value='{x:Null}'/>
      <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
        <Border x:Name='Surface' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}'
                BorderThickness='{TemplateBinding BorderThickness}' CornerRadius='10' Padding='{TemplateBinding Padding}'>
          <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>
        </Border>
        <ControlTemplate.Triggers>
          <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Surface' Property='Opacity' Value='0.85'/></Trigger>
          <Trigger Property='IsPressed' Value='True'><Setter TargetName='Surface' Property='Opacity' Value='0.65'/></Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate></Setter.Value></Setter>
    </Style>
  </Window.Resources>
  <Border Background='#F7F6F2' BorderBrush='#DDD7CE' BorderThickness='1' CornerRadius='18' Padding='24,16,24,24'>
    <Grid>
      <Grid.RowDefinitions><RowDefinition Height='Auto'/><RowDefinition Height='*'/><RowDefinition Height='Auto'/></Grid.RowDefinitions>
      <Grid x:Name='TitleGrip' Background='Transparent' Margin='0,0,0,14'>
        <Grid.ColumnDefinitions><ColumnDefinition Width='*'/><ColumnDefinition Width='Auto'/></Grid.ColumnDefinitions>
        <StackPanel Margin='0,0,8,0' VerticalAlignment='Center'>
          <TextBlock x:Name='Heading' FontSize='21' FontWeight='{DynamicResource UiHeadingWeight}' TextWrapping='Wrap'/>
          <TextBlock x:Name='BetaNotice' Foreground='{DynamicResource Muted}' Text='这是公开测试版。' Margin='0,5,0,0' TextWrapping='Wrap' Visibility='Collapsed'/>
        </StackPanel>
        <Button x:Name='CloseButton' Grid.Column='1' Content='×' VerticalAlignment='Top' Width='30' Height='30' Padding='0' Background='Transparent' Foreground='{DynamicResource Ink}' BorderThickness='0' FontSize='20' AutomationProperties.Name='关闭更新内容'/>
      </Grid>
      <ScrollViewer x:Name='NotesScroll' Grid.Row='1'>
        <StackPanel x:Name='Entries'/>
      </ScrollViewer>
      <DockPanel Grid.Row='2' Margin='0,20,0,0'>
        <Button x:Name='DismissButton' DockPanel.Dock='Right' Content='知道了' Width='112' VerticalAlignment='Center'/>
        <StackPanel Margin='0,0,12,0' VerticalAlignment='Center'>
          <Button x:Name='ExpandHistoryButton' Content='查看更早版本' HorizontalAlignment='Left' Height='32' Padding='10,0'
                  Background='{DynamicResource AccentTint}' BorderBrush='{DynamicResource AccentOutline}' Foreground='{DynamicResource AccentInk}'
                  Visibility='Collapsed'>
            <Button.Style>
              <Style TargetType='Button' BasedOn='{StaticResource {x:Type Button}}'>
                <Style.Triggers>
                  <Trigger Property='IsKeyboardFocused' Value='True'><Setter Property='BorderThickness' Value='2'/></Trigger>
                </Style.Triggers>
              </Style>
            </Button.Style>
          </Button>
          <TextBlock x:Name='RemoteStatus' TextWrapping='Wrap' Foreground='{DynamicResource Muted}' Visibility='Collapsed'/>
        </StackPanel>
      </DockPanel>
    </Grid>
  </Border>
</Window>");
            Window.MaxHeight=Math.Min(560,SystemParameters.WorkArea.Height-40);
            Window.WindowStartupLocation=WindowStartupLocation.CenterOwner;
            Window.Owner=owner;
            Window.Resources[typeof(System.Windows.Controls.Primitives.ScrollBar)]=owner.FindResource(typeof(System.Windows.Controls.Primitives.ScrollBar));
            ((ScrollViewer)Window.FindName("NotesScroll")).Style=(Style)owner.FindResource("RecordScroll");
            if(version.Contains("-beta."))((TextBlock)Window.FindName("BetaNotice")).Visibility=Visibility.Visible;
            theme.Localize(Window,()=>{
                SetRemoteStatus(remoteStatus);
                RenderNotes();
            });
            ((Button)Window.FindName("CloseButton")).Click+=(s,e)=>Window.Close();
            ((Button)Window.FindName("DismissButton")).Click+=(s,e)=>Window.Close();
            var expand=(Button)Window.FindName("ExpandHistoryButton");
            expand.Click+=(s,e)=>{
                var scroll=(ScrollViewer)Window.FindName("NotesScroll");
                var offset=scroll.VerticalOffset;
                var focused=expand.IsKeyboardFocused;
                historyExpanded=true;
                RenderNotes();
                scroll.ScrollToVerticalOffset(offset);
                if(focused)scroll.Focus();
            };
            ((Grid)Window.FindName("TitleGrip")).MouseLeftButtonDown+=(s,e)=>{if(e.LeftButton==MouseButtonState.Pressed)Window.DragMove();};
        }
        bool English {get{return string.Equals(Window.Language.IetfLanguageTag,"en-US",StringComparison.OrdinalIgnoreCase);}}
        internal void SetRemoteStatus(string status) {
            remoteStatus=status;
            var label=(TextBlock)Window.FindName("RemoteStatus");
            label.Text=UiText.Display(status);
            label.Visibility=string.IsNullOrEmpty(status)?Visibility.Collapsed:Visibility.Visible;
        }
        static string Body(ReleaseNote note,bool english) {return english&&!string.IsNullOrWhiteSpace(note.bodyEn)?note.bodyEn:note.body;}
        static IEnumerable<string> Lines(ReleaseNote note,bool english) {
            return Body(note,english).Split('\n').Select(line=>line.Trim()).Where(line=>line.Length>0);
        }
        void RenderNotes() {
            Window.Title=((TextBlock)Window.FindName("Heading")).Text=manual?UiText.Get("更新内容"):UiText.Format("v{0} 更新内容",version);
            var visible=manual&&!historyExpanded?notes.Where(note=>!note.version.Contains("-beta.")).Take(3).ToArray():notes;
            ((Button)Window.FindName("ExpandHistoryButton")).Visibility=visible.Length<notes.Length?Visibility.Visible:Visibility.Collapsed;
            RenderEntries((StackPanel)Window.FindName("Entries"),manual?null:version,visible,English);
        }
        internal void ShowHistory(ReleaseNote[] history,Func<ReleaseNote,ReleaseNote> withCache) {
            if(manual)return;
            manual=true;
            if(notes.Length!=history.Length)
                notes=history.Select(entry=>Array.Find(notes,current=>current.version==entry.version)??withCache(entry)).ToArray();
            RenderNotes();
        }
        internal void Update(ReleaseNote note) {
            var index=Array.FindIndex(notes,item=>item.version==note.version);
            if(index<0)return;
            var english=English;
            var changed=!Lines(notes[index],english).SequenceEqual(Lines(note,english));
            notes[index]=note;
            if(!changed)return;
            var scroll=(ScrollViewer)Window.FindName("NotesScroll");
            var offset=scroll.VerticalOffset;
            RenderNotes();
            scroll.ScrollToVerticalOffset(offset);
        }
        static void RenderEntries(StackPanel entries,string version,ReleaseNote[] notes,bool english) {
            entries.Children.Clear();
            foreach(var note in notes) {
                if(note.version!=version)AddHeading(entries,"v"+note.version,15,16);
                foreach(var line in Lines(note,english)) {
                    if(line.StartsWith("### ",StringComparison.Ordinal)) {
                        AddHeading(entries,line.Substring(4),14,entries.Children.Count==0?0:8);
                    } else if(line.StartsWith("- ",StringComparison.Ordinal)) {
                        var row=new DockPanel {Margin=new Thickness(0,0,0,5)};
                        var bullet=new TextBlock {Text="•",Width=15};
                        bullet.SetResourceReference(TextBlock.ForegroundProperty,"AccentFocus");
                        row.Children.Add(bullet);
                        row.Children.Add(new TextBlock {Text=line.Substring(2),TextWrapping=TextWrapping.Wrap,LineHeight=21});
                        entries.Children.Add(row);
                    } else {
                        entries.Children.Add(new TextBlock {Text=line,TextWrapping=TextWrapping.Wrap,LineHeight=21,Margin=new Thickness(0,0,0,5)});
                    }
                }
            }
        }
        static void AddHeading(StackPanel entries,string text,int size,int top) {
            var heading=new TextBlock {Text=text,FontSize=size,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,top,0,6)};
            heading.SetResourceReference(TextBlock.FontWeightProperty,"UiHeadingWeight");
            entries.Children.Add(heading);
        }
    }
}
