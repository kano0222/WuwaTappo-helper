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
      <Setter Property='BorderBrush' Value='{DynamicResource AccentEdge}'/><Setter Property='BorderThickness' Value='1'/>
      <Setter Property='Padding' Value='18,0'/><Setter Property='Height' Value='32'/>
      <Setter Property='Cursor' Value='Hand'/><Setter Property='FocusVisualStyle' Value='{x:Null}'/>
"+UiTheme.DialogButtonTemplate+@"
    </Style>
  </Window.Resources>
  <Border Background='White' BorderBrush='#DDD7CE' BorderThickness='1' CornerRadius='16' Padding='20,15,20,18'>
    <Grid>
      <Grid.RowDefinitions><RowDefinition Height='Auto'/><RowDefinition Height='*'/><RowDefinition Height='Auto'/></Grid.RowDefinitions>
      <Grid x:Name='TitleGrip' Background='Transparent' Margin='0,0,0,14'>
        <Grid.ColumnDefinitions><ColumnDefinition Width='*'/><ColumnDefinition Width='Auto'/></Grid.ColumnDefinitions>
        <WrapPanel Margin='0,0,8,0' VerticalAlignment='Center'>
          <TextBlock x:Name='Heading' VerticalAlignment='Center' FontSize='17' FontWeight='{DynamicResource UiHeadingWeight}' TextWrapping='Wrap'/>
          <Border Background='#EAE7E1' Padding='8,2' CornerRadius='9' Margin='10,0,0,0' VerticalAlignment='Center' x:Name='BetaPill' Visibility='Collapsed'>
            <TextBlock x:Name='BetaNotice' Foreground='{DynamicResource Muted}' Text='公开测试版' FontSize='11'/>
          </Border>
        </WrapPanel>
        <Button x:Name='CloseButton' Grid.Column='1' Content='×' VerticalAlignment='Top' Width='30' Height='30' Padding='0' Background='Transparent' Foreground='{DynamicResource Ink}' BorderThickness='0' FontSize='20' AutomationProperties.Name='关闭更新内容'/>
      </Grid>
      <ScrollViewer x:Name='NotesScroll' Grid.Row='1'>
        <StackPanel x:Name='Entries' Margin='0,0,12,0'/>
      </ScrollViewer>
      <DockPanel Grid.Row='2' Margin='0,16,0,0'>
        <Button x:Name='DismissButton' DockPanel.Dock='Right' Content='知道了' MinWidth='104' VerticalAlignment='Center'/>
        <StackPanel Margin='0,0,12,0' VerticalAlignment='Center'>
          <Button x:Name='ExpandHistoryButton' Content='查看更早版本' HorizontalAlignment='Left' Height='32' Padding='10,0'
                  Background='#F7F6F2' BorderBrush='{DynamicResource AccentEdge}' Foreground='{DynamicResource Ink}'
                  Visibility='Collapsed'>
            <Button.Style>
              <Style TargetType='Button' BasedOn='{StaticResource {x:Type Button}}'>
                <Style.Triggers>
                  <Trigger Property='IsKeyboardFocused' Value='True'><Setter Property='BorderThickness' Value='2'/></Trigger>
                </Style.Triggers>
              </Style>
            </Button.Style>
          </Button>
        </StackPanel>
      </DockPanel>
    </Grid>
  </Border>
</Window>");
            Window.MaxHeight=Math.Min(560,SystemParameters.WorkArea.Height-40);
            Window.WindowStartupLocation=WindowStartupLocation.CenterOwner;
            Window.Owner=owner;
            // Release notes are modeless. Dim the owner only while the notes have focus.
            var shade=owner.FindName("NotesShade") as Border;
            if(shade!=null) {
                Window.Activated+=(s,e)=>shade.Visibility=Visibility.Visible;
                Window.Deactivated+=(s,e)=>shade.Visibility=Visibility.Collapsed;
                Window.IsVisibleChanged+=(s,e)=>{if(!Window.IsVisible)shade.Visibility=Visibility.Collapsed;};
                Window.Closed+=(s,e)=>shade.Visibility=Visibility.Collapsed;
            }
            Window.Resources[typeof(System.Windows.Controls.Primitives.ScrollBar)]=owner.FindResource(typeof(System.Windows.Controls.Primitives.ScrollBar));
            ((ScrollViewer)Window.FindName("NotesScroll")).Style=(Style)owner.FindResource("RecordScroll");
            if(version.Contains("-beta."))((Border)Window.FindName("BetaPill")).Visibility=Visibility.Visible;
            theme.Localize(Window,RenderNotes);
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
        static string Body(ReleaseNote note,bool english) {return english&&!string.IsNullOrWhiteSpace(note.bodyEn)?note.bodyEn:note.body;}
        static IEnumerable<string> Lines(ReleaseNote note,bool english) {
            return Body(note,english).Split('\n').Select(line=>line.Trim()).Where(line=>line.Length>0);
        }
        void RenderNotes() {
            Window.Title=((TextBlock)Window.FindName("Heading")).Text=manual?UiText.Get("更新内容"):UiText.Format("v{0} 更新内容",version);
            var visible=manual&&!historyExpanded?
                notes.Where(note=>note.version==version||!note.version.Contains("-beta.")).Take(3).ToArray():notes;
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
        internal void Update(Dictionary<string,ReleaseNote> revisions) {
            var english=English;
            bool changed=false;
            for(int index=0;index<notes.Length;index++) {
                ReleaseNote revision;
                if(!revisions.TryGetValue(notes[index].version,out revision))continue;
                changed|=notes[index].date!=revision.date||!Lines(notes[index],english).SequenceEqual(Lines(revision,english));
                notes[index]=revision;
            }
            if(!changed)return;
            var scroll=(ScrollViewer)Window.FindName("NotesScroll");
            var offset=scroll.VerticalOffset;
            RenderNotes();
            scroll.ScrollToVerticalOffset(offset);
        }
        static void RenderEntries(StackPanel entries,string version,ReleaseNote[] notes,bool english) {
            entries.Children.Clear();
            foreach(var note in notes) {
                if(note.version!=version) {
                    if(entries.Children.Count>0) {
                        var divider=new Border {Height=1,SnapsToDevicePixels=true,Margin=new Thickness(0,10,0,14)};
                        divider.SetResourceReference(Border.BackgroundProperty,"Line");
                        entries.Children.Add(divider);
                    }
                    var heading=AddHeading(entries,"v"+note.version,15,0);
                    heading.SetResourceReference(TextBlock.ForegroundProperty,"AccentInk");
                    if(!string.IsNullOrEmpty(note.date)) {
                        var date=new System.Windows.Documents.Run("   "+note.date) {FontSize=11,FontWeight=FontWeights.Normal};
                        date.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty,"Muted");
                        heading.Inlines.Add(date);
                    }
                }
                foreach(var line in Lines(note,english)) {
                    if(line.StartsWith("### ",StringComparison.Ordinal)) {
                        AddHeading(entries,line.Substring(4),14,entries.Children.Count==0?0:3);
                    } else if(line.StartsWith("- ",StringComparison.Ordinal)) {
                        var row=new DockPanel {Margin=new Thickness(0,0,0,8)};
                        var bullet=new TextBlock {Text="•",Width=15,LineHeight=21};
                        bullet.SetResourceReference(TextBlock.ForegroundProperty,"AccentFocus");
                        row.Children.Add(bullet);
                        row.Children.Add(new TextBlock {Text=line.Substring(2),TextWrapping=TextWrapping.Wrap,LineHeight=21});
                        entries.Children.Add(row);
                    } else {
                        entries.Children.Add(new TextBlock {Text=line,TextWrapping=TextWrapping.Wrap,LineHeight=21,Margin=new Thickness(0,0,0,8)});
                    }
                }
            }
        }
        static TextBlock AddHeading(StackPanel entries,string text,int size,int top) {
            var heading=new TextBlock {Text=text,FontSize=size,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,top,0,6)};
            heading.SetResourceReference(TextBlock.FontWeightProperty,"UiHeadingWeight");
            entries.Children.Add(heading);
            return heading;
        }
    }
}
