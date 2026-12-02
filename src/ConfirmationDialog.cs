using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;

namespace Tappo {
    internal enum ConfirmationChoice {Cancel,Primary}
    internal sealed class ConfirmationDialog {
        public readonly Window Window;
        internal readonly Button PrimaryButton,SecondaryButton;
        ConfirmationChoice choice;
        Func<bool> accept;

        internal static ConfirmationDialog ForRemoval(Window owner,string name) {
            var dialog=new ConfirmationDialog(owner,"删除实例","确定删除「"+name+"」及其历史数据？","删除");
            var warmRed=(System.Windows.Media.Brush)new System.Windows.Media.BrushConverter().ConvertFromString("#A54E3D");
            dialog.PrimaryButton.Background=dialog.PrimaryButton.BorderBrush=warmRed;
            dialog.PrimaryButton.Foreground=System.Windows.Media.Brushes.White;
            return dialog;
        }
        internal static string RenameInstance(Window owner,string name) {
            var dialog=new ConfirmationDialog(owner,"重命名实例","","保存");
            var field=(TextBox)dialog.Window.FindName("Input");
            field.Visibility=Visibility.Visible;
            field.Text=name;
            ((TextBlock)dialog.Window.FindName("Message")).Visibility=Visibility.Collapsed;
            dialog.Window.ContentRendered+=(s,e)=>{field.Focus();field.SelectAll();};
            field.PreviewKeyDown+=(s,e)=>{
                if(e.Key==Key.Enter) {e.Handled=true;dialog.PrimaryButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}
            };
            return dialog.Show()==ConfirmationChoice.Primary?field.Text:null;
        }
        internal static ConfirmationDialog ForAddition(Window owner,string name,string path,Func<Window,string> browse,Action<string,string> create) {
            var dialog=new ConfirmationDialog(owner,"添加实例","","添加实例");
            dialog.Window.Resources["RoundedFieldFrame"]=owner.FindResource("RoundedFieldFrame");
            dialog.Window.Resources["PathPickerAction"]=owner.FindResource("PathPickerAction");
            var nameInput=(TextBox)dialog.Window.FindName("NewInstanceName");
            var pathInput=(TextBox)dialog.Window.FindName("NewInstancePath");
            var error=(TextBlock)dialog.Window.FindName("AdditionError");
            nameInput.Text=name;
            pathInput.Text=path??"";
            ((TextBlock)dialog.Window.FindName("Message")).Visibility=Visibility.Collapsed;
            ((StackPanel)dialog.Window.FindName("AdditionForm")).Visibility=Visibility.Visible;
            ((Button)dialog.Window.FindName("BrowseProgram")).Click+=(s,e)=>{
                var selected=browse(dialog.Window);
                if(selected!=null)pathInput.Text=selected;
            };
            dialog.accept=()=>{
                try {create(nameInput.Text,pathInput.Text.Trim());return true;}
                catch(InvalidOperationException problem) {error.Text=problem.Message;}
                catch(ArgumentException) {error.Text="请选择已安装的 WuwaTappo.exe。";}
                catch(System.IO.IOException problem) {error.Text="无法保存实例："+problem.Message;}
                catch(UnauthorizedAccessException) {error.Text="无法保存实例，请检查助手目录的写入权限。";}
                error.Visibility=Visibility.Visible;
                return false;
            };
            return dialog;
        }
        internal static ConfirmationDialog ForPending(Window owner) {
            return new ConfirmationDialog(owner,"确认并继续",
                "已核对桌宠，要继续运行吗？\n上次操作不会重发，记录会保留。后台未运行时，请再点击启动后台。","确认并继续");
        }
        ConfirmationDialog(Window owner,string title,string message,string primary) {
            Window=(Window)XamlReader.Parse(@"
<Window xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
        xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
        Width='388' SizeToContent='Height' ResizeMode='NoResize'
        WindowStyle='None' AllowsTransparency='True' Background='Transparent' ShowInTaskbar='False'
        FontFamily='Microsoft YaHei UI' FontSize='13' Foreground='#302C28'>
  <Window.Resources>
    <Style TargetType='Button'>
      <Setter Property='Background' Value='White'/><Setter Property='Foreground' Value='#4D443B'/>
      <Setter Property='BorderBrush' Value='#E6E0D8'/><Setter Property='BorderThickness' Value='1'/>
      <Setter Property='Height' Value='32'/><Setter Property='Padding' Value='13,0'/>
      <Setter Property='FontWeight' Value='SemiBold'/><Setter Property='Cursor' Value='Hand'/>
      <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
      <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
        <Border x:Name='Surface' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}'
                BorderThickness='{TemplateBinding BorderThickness}' CornerRadius='8' Padding='{TemplateBinding Padding}'>
          <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>
        </Border>
        <ControlTemplate.Triggers>
          <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Surface' Property='Opacity' Value='0.85'/></Trigger>
          <Trigger Property='IsPressed' Value='True'><Setter TargetName='Surface' Property='Opacity' Value='0.65'/></Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate></Setter.Value></Setter>
    </Style>
  </Window.Resources>
  <Border Background='#F7F6F2' BorderBrush='#DDD7CE' BorderThickness='1' CornerRadius='13' Padding='17,12,17,16'>
    <StackPanel>
      <DockPanel x:Name='TitleGrip' Background='Transparent'>
        <Button x:Name='CancelButton' DockPanel.Dock='Right' Content='×' Width='24' Height='24' Padding='0' Background='Transparent' BorderThickness='0' FontSize='17' FontWeight='Normal' AutomationProperties.Name='关闭弹窗'/>
        <TextBlock x:Name='Heading' FontSize='16' FontWeight='SemiBold' VerticalAlignment='Center'/>
      </DockPanel>
      <TextBlock x:Name='Message' Foreground='#655A4E' TextWrapping='Wrap' LineHeight='20' Margin='0,7,0,13'/>
      <TextBox x:Name='Input' Visibility='Collapsed' Height='32' Margin='0,7,0,13' MaxLength='24'
               Padding='8,0' VerticalContentAlignment='Center' AutomationProperties.Name='实例名称'/>
      <StackPanel x:Name='AdditionForm' Margin='0,9,0,13' Visibility='Collapsed'>
        <TextBlock Text='实例名称' Margin='0,0,0,4'/>
        <Border x:Name='AdditionNameFrame' Height='32' Style='{DynamicResource RoundedFieldFrame}'>
          <TextBox x:Name='NewInstanceName' BorderThickness='0' Background='Transparent' Padding='0'
                   MaxLength='24' VerticalContentAlignment='Center' AutomationProperties.Name='实例名称'/>
        </Border>
        <TextBlock Text='桌宠程序路径' Margin='0,10,0,4'/>
        <Border x:Name='AdditionPathFrame' Height='32' Style='{DynamicResource RoundedFieldFrame}'>
          <DockPanel>
            <Button x:Name='BrowseProgram' DockPanel.Dock='Right' Content='选择…' VerticalAlignment='Center'
                    Margin='6,0,0,0' Style='{DynamicResource PathPickerAction}' AutomationProperties.Name='选择桌宠程序'/>
            <TextBox x:Name='NewInstancePath' BorderThickness='0' Background='Transparent' Padding='0'
                     FontSize='12' VerticalContentAlignment='Center' AutomationProperties.Name='桌宠程序路径'/>
          </DockPanel>
        </Border>
        <TextBlock x:Name='AdditionError' Visibility='Collapsed' Margin='0,6,0,0' Foreground='#A35243' TextWrapping='Wrap'/>
      </StackPanel>
      <StackPanel Orientation='Horizontal' HorizontalAlignment='Right'>
        <Button x:Name='SecondaryButton'/>
        <Button x:Name='PrimaryButton' Margin='8,0,0,0' Background='#EDB65E' BorderBrush='#EDB65E' Foreground='#382917'/>
      </StackPanel>
    </StackPanel>
  </Border>
</Window>");
            Window.WindowStartupLocation=owner==null?WindowStartupLocation.CenterScreen:WindowStartupLocation.CenterOwner;
            if(owner!=null)Window.Owner=owner;
            Window.Title=title;
            ((TextBlock)Window.FindName("Heading")).Text=title;
            ((TextBlock)Window.FindName("Message")).Text=message;
            PrimaryButton=(Button)Window.FindName("PrimaryButton");
            PrimaryButton.Content=primary;
            SecondaryButton=(Button)Window.FindName("SecondaryButton");
            SecondaryButton.Content="取消";
            ((Button)Window.FindName("CancelButton")).Click+=(s,e)=>Window.Close();
            ((DockPanel)Window.FindName("TitleGrip")).MouseLeftButtonDown+=(s,e)=>{if(e.LeftButton==MouseButtonState.Pressed)Window.DragMove();};
            PrimaryButton.Click+=(s,e)=>{
                if(accept!=null&&!accept())return;
                choice=ConfirmationChoice.Primary;Window.Close();
            };
            SecondaryButton.Click+=(s,e)=>Window.Close();
            Window.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape){e.Handled=true;Window.Close();}};
        }
        public ConfirmationChoice Show() {
            var shade=Window.Owner==null?null:Window.Owner.FindName("ModalShade") as Border;
            var previous=shade==null?Visibility.Collapsed:shade.Visibility;
            if(shade!=null)shade.Visibility=Visibility.Visible;
            try {Window.ShowDialog();return choice;}
            finally {if(shade!=null)shade.Visibility=previous;}
        }
    }
}
