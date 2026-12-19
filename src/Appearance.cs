using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Tappo {
    internal sealed class AppearanceSettings {
        internal const string FileName="appearance.json";
        internal const string LilyTheme="Lily";
        public string theme,language,background;
        public int? opacity;
        public int? harvestPageSize;
        internal int HarvestPageSize {get {
            var value=harvestPageSize??20;
            if(value==100)return 50;
            return value==10||value==20||value==50?value:20;
        }}
        internal const int MinimumOpacity=82, DefaultOpacity=88;
        internal int Opacity {get{return Math.Max(MinimumOpacity,Math.Min(100,opacity??DefaultOpacity));}}
        internal AppearanceSettings Copy() {return (AppearanceSettings)MemberwiseClone();}
        internal static AppearanceSettings Read(RuntimeStore install) {return ReadFile(install.FilePath(FileName));}
        internal static AppearanceSettings ReadInstalled(string root) {return ReadFile(Path.Combine(root,"runtime",FileName));}
        static AppearanceSettings ReadFile(string path) {
            AppearanceSettings settings;
            try {settings=Json.Decode<AppearanceSettings>(RuntimeStore.ReadText(path))??new AppearanceSettings();}
            catch {settings=new AppearanceSettings();}
            if(settings.theme!="warm"&&settings.theme!="light"&&settings.theme!="dark"&&settings.theme!=LilyTheme)
                settings.theme=LilyTheme;
            if(settings.language!="en")settings.language="zh-Hans";
            return settings;
        }
    }

    internal sealed class UiTheme {
        internal static readonly string DialogButtonTemplate=DialogButtonStyle("AccentOutline","AccentFocus");
        internal static string DialogButtonStyle(string hover,string focus) {
            return @"
      <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
      <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
        <Border x:Name='Surface' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}'
                BorderThickness='{TemplateBinding BorderThickness}' CornerRadius='15' Padding='{TemplateBinding Padding}'>
          <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>
        </Border>
        <ControlTemplate.Triggers>
          <MultiDataTrigger>
            <MultiDataTrigger.Conditions>
              <Condition Binding='{Binding IsMouseOver, RelativeSource={RelativeSource Self}}' Value='True'/>
              <Condition Binding='{Binding IsActive, RelativeSource={RelativeSource AncestorType=Window}}' Value='True'/>
            </MultiDataTrigger.Conditions>
            <Setter TargetName='Surface' Property='BorderBrush' Value='{DynamicResource "+hover+@"}'/>
          </MultiDataTrigger>
          <MultiDataTrigger>
            <MultiDataTrigger.Conditions>
              <Condition Binding='{Binding IsKeyboardFocused, RelativeSource={RelativeSource Self}}' Value='True'/>
              <Condition Binding='{Binding Tag, RelativeSource={RelativeSource AncestorType=Window}}' Value='Tab'/>
            </MultiDataTrigger.Conditions>
            <Setter TargetName='Surface' Property='BorderBrush' Value='{DynamicResource "+focus+@"}'/>
          </MultiDataTrigger>
          <Trigger Property='IsPressed' Value='True'><Setter TargetName='Surface' Property='BorderBrush' Value='{DynamicResource "+focus+@"}'/></Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate></Setter.Value></Setter>";
        }
        string name,language;
        readonly ResourceDictionary resources=new ResourceDictionary();
        readonly HashSet<string> colors=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string,string> labels=new Dictionary<string,string>();
        static readonly string[] Aliases={"Ink","Muted","FieldBackground","FieldBorder","Line"};
        static readonly string[] AliasColors={"#302C28","#716557","#F7F6F2","#D5CCBF","#EAE5DE"};
        // Interaction colors are independent of the status and rarity colors in Palette.
        static readonly Dictionary<string,string[]> Accents=new Dictionary<string,string[]> {
            {"AccentTint",     new[]{"#F6E8D2","#DDE7F0","#344B61","#DFCEF3"}},
            {"AccentHover",    new[]{"#F1E2C9","#E9EFF5","#2D4052","#E5DBEF"}},
            {"AccentPressed",  new[]{"#E8D0AB","#CBDCE9","#415C74","#D8C8E7"}},
            {"AccentOutline",  new[]{"#E4C797","#8CA4B8","#64829D","#9272B5"}},
            {"AccentFocus",    new[]{"#B47832","#607C94","#95B0C9","#79549C"}},
            {"AccentInk",      new[]{"#6E481F","#314C64","#D0E3F6","#704876"}},
            {"AccentFill",     new[]{"#EDB65E","#45647E","#9EB7CF","#E4D2F5"}},
            {"AccentOnFill",   new[]{"#382917","#FFFFFF","#18232D","#593868"}},
            {"AccentEdge",     new[]{"#E4C797","#8CA4B8","#64829D","#CFB5E2"}},
            {"ToggleTrack",    new[]{"#EDB65E","#45647E","#9EB7CF","#8866AB"}},
            {"ToggleThumb",    new[]{"#FFFFFF","#FFFFFF","#C2CCDA","#FFFCFA"}},
            {"RemovalFill",    new[]{"#F2DFD9","#F4E3DF","#50313E","#FCE5E5"}},
            {"RemovalEdge",    new[]{"#DDB9A9","#CFA497","#97596D","#EAC1D3"}},
            {"RemovalInk",     new[]{"#874F45","#863F34","#FFC0D1","#903343"}},
            {"TabFill",        new[]{"#F6E8D2","#DDE7F0","#344B61","#EBE1F2"}},
            {"TabEdge",        new[]{"#E4C797","#8CA4B8","#64829D","#D8C7E3"}},
            {"AccentProgress", new[]{"#E9BD7D","#6887A0","#8EAAC3","#B69AD9"}}
        };
        const string BrushProperty=@"(?:Background|BorderBrush|Foreground|Fill|Stroke|CaretBrush|SelectionBrush)";
        const string BrushValue=@"(?:\#[0-9A-Fa-f]{8}|\#[0-9A-Fa-f]{6}|WhiteSmoke|White|Gray)";
        static readonly Regex DirectBrush=new Regex(@"(?<start>\b"+BrushProperty+@"\s*=\s*)(?<quote>[""'])(?<value>"+BrushValue+@")\k<quote>");
        static readonly Regex BrushSetter=new Regex(@"(?<start><Setter\b[^<>]*?\bProperty=[""']"+BrushProperty+@"[""'][^<>]*?\bValue=)(?<quote>[""'])(?<value>"+BrushValue+@")\k<quote>");
        internal event Action LanguageChanged;
        static readonly Dictionary<string,string[]> Palette=BuildPalette();
        static Dictionary<string,string[]> BuildPalette() {
            var result=new Dictionary<string,string[]>(StringComparer.OrdinalIgnoreCase);
            Action<string,string,string,string> add=(warm,light,dark,lily)=>{
                foreach(var color in warm.Split(' '))result.Add(color,new[]{light,dark,lily??color});
            };
            add("#302C28 #4D443B #655A4E #5F5549","#25272B","#ECEEF2","#483548");
            add("#716557 #786C60 #81796F #918678","#575D66","#B8BEC8","#756177");
            add("#938B81","#575D66","#B8BEC8","#81728C");
            add("#A59B8F","#636B75","#9FA8B6","#95869F");
            add("#F7F6F2","#EFF1F4","#191C21","#F6F1FA");
            add("White #FFFEFB #FFFEFC #F8F7F4 WhiteSmoke","#FFFFFF","#242830","#FFFCFA");
            add("#DDD7CE #DDD6CC #E6E0D8 #E7E0D6 #E7E1D7 #DDD4C7 #D6D0C7 #D5CEC3 #D5CCBF","#CFD4DB","#434A55","#E1D6EA");
            add("#D9D1C5 #C8BFB3 #C7BDAF #BFAF98","#BDC4CE","#626C78","#C3B2D0");
            add("#F7F3EC #F6F3EE #F5F1EB #F2EFE8 #F1EDE6 #F0EBE2 #EFEAE1 #ECE6DF","#E8EBF0","#2C323B","#EEE4F7");
            add("#EDE8E0 #EEE9E0 #EAE5DE #EAE7E1 #EBE6DE #E8E1D7 #E4DCD0","#E1E5EB","#353C46","#EADFEF");
            add("#E0D8CC","#D5DAE2","#49525E","#D8C8E7");
            add("#F6E8D2 #F1E2C9 #F4E9D8","#EBE5DB","#4A3A26","#F6E4EF");
            add("#FAECD9 #FFF0D1","#EBE5DB","#4A3A26",null);
            add("#E8D0AB #C8A976 #E4C797","#C5A782","#7E6240","#B69AD9");
            add("#DFC398","#C5A782","#7E6240",null);
            add("#55391F #6E481F #98652D","#70502F","#E8BB82","#79549C");
            add("#80572E","#70502F","#E8BB82",null);
            add("#382917","#30271A","#302416",null);
            add("#EDB65E #DFAD66 #D8A55D #D4A05A #CA9249 #BC8541 #E9BD7D","#B8A086","#C7975C","#B69AD9");
            add("#E7CFC5 #E4CBBE #ECD9CE #F0E0DA #F2DFD9 #F4EAE2 #F8E0D8","#F4E3DF","#503631",null);
            add("#DDB9A9 #CFA08E #BF8E7D","#CFA497","#80564F",null);
            add("#874F45 #934B39 #A35243 #A45C49","#914D41","#F2A995",null);
            add("#64906B #3E6950 #427349","#39744E","#9BCD9E",null);
            add("#E0EEE2 #E5EFE4 #E2EFDD","#DCECE2","#2A4634",null);
            add("#375F9C","#375F9C","#9CBCF1",null);
            add("#724B99","#724B99","#CDB2EF",null);
            add("#88602D #BB8955","#88602D","#EDBC83",null);
            add("#1F302C28","#1F25272B","#61000000","#1F392D43");
            add("Gray","#727983","#A1A9B7",null);
            return result;
        }
        internal static UiTheme For(Window owner) {
            var theme=owner==null?null:owner.TryFindResource(typeof(UiTheme)) as UiTheme;
            return theme??new UiTheme(AppearanceSettings.LilyTheme,UiText.Language);
        }
        internal UiTheme(string name,string language) {
            resources["UiFontFamily"]=new FontFamily("Microsoft YaHei UI, Microsoft YaHei, Global User Interface");
            resources["UiBodySize"]=13.0;
            resources["UiCaptionSize"]=12.0;
            resources["UiHeadingWeight"]=FontWeights.SemiBold;
            resources["UiLabelEmphasis"]=FontWeights.Medium;
            Apply(name,language);
        }
        internal string Map(string color) {
            string[] variants;
            if(!Palette.TryGetValue(color,out variants))return color;
            return name=="light"?variants[0]:name=="dark"?variants[1]:name==AppearanceSettings.LilyTheme?variants[2]:color;
        }
        static string BrushKey(string color) {return "Palette_"+color.TrimStart('#').ToUpperInvariant();}
        internal string AccentColor(string role) {return Accents[role][name=="light"?1:name=="dark"?2:name==AppearanceSettings.LilyTheme?3:0];}
        static SolidColorBrush SolidBrush(string color,double opacity) {
            var brush=new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)) {Opacity=opacity};
            brush.Freeze();return brush;
        }
        SolidColorBrush CreateBrush(string color,double opacity=1) {return SolidBrush(Map(color),opacity);}
        internal Brush Brush(string color) {
            var key=BrushKey(color);
            if(colors.Add(color))resources[key]=CreateBrush(color);
            return (Brush)resources[key];
        }
        internal void Attach(FrameworkElement element) {
            element.Resources.MergedDictionaries.Add(resources);
            element.Resources[typeof(UiTheme)]=this;
        }
        internal void ReferenceText(FrameworkElement element,DependencyProperty property,string text) {
            element.SetResourceReference(property,LabelKey(text));
        }
        string LabelKey(string text) {
            string key;
            if(!labels.TryGetValue(text,out key)) {
                key="Locale_"+labels.Count;
                labels.Add(text,key);
                resources[key]=UiText.Translate(text,language);
            }
            return key;
        }
        static string ReplaceValue(Match match,string key) {
            return match.Groups["start"].Value+match.Groups["quote"].Value+"{DynamicResource "+key+"}"+match.Groups["quote"].Value;
        }
        string BrushMarkup(Match match) {
            var color=match.Groups["value"].Value;
            Brush(color);
            return ReplaceValue(match,BrushKey(color));
        }
        internal Window ParseDialog(Window owner,string closeName,string markup) {
            var window=Parse(markup);
            var toolbar=owner==null?null:owner.TryFindResource("ToolbarButton") as Style;
            if(toolbar!=null) {
                var close=(Button)window.FindName(closeName);
                close.Style=toolbar;
                close.ClearValue(Control.BackgroundProperty);
            }
            return window;
        }
        internal Window Parse(string markup) {
            markup=DirectBrush.Replace(markup,BrushMarkup);
            markup=BrushSetter.Replace(markup,BrushMarkup);
            var window=(Window)XamlReader.Parse(UiText.Xaml(markup,LabelKey).Replace("__APP_ASSEMBLY__",typeof(FrostedBorder).Assembly.GetName().Name));
            Attach(window);
            // Only keyboard navigation requests a focus cue. Pointer input keeps logical focus.
            window.PreviewKeyDown+=(s,e)=>{
                if(e.Key==Key.Tab&&(Keyboard.Modifiers&~ModifierKeys.Shift)==ModifierKeys.None)window.Tag="Tab";
            };
            window.PreviewMouseDown+=(s,e)=>window.Tag=null;
            window.UseLayoutRounding=true;
            window.SnapsToDevicePixels=true;
            TextOptions.SetTextFormattingMode(window,TextFormattingMode.Display);
            window.SetResourceReference(FrameworkElement.LanguageProperty,"UiLanguage");
            return window;
        }
        bool background;
        int opacity=AppearanceSettings.DefaultOpacity;
        internal void SetMaterial(bool enabled,int value) {
            background=enabled;opacity=value;
            UpdateMaterial();
        }
        void UpdateMaterial() {
            double alpha=opacity/100.0;
            resources["CardMaterial"]=CreateBrush("White",background?alpha:1);
            resources["NavMaterial"]=CreateBrush("#F2EFE8",background?alpha:1);
            resources["ToolbarMaterial"]=background?CreateBrush("#F7F6F2",alpha):Brushes.Transparent;
            resources["PageLabelMaterial"]=background?CreateBrush("White",alpha):Brushes.Transparent;
            resources["WallpaperTitleHalo"]=background?new System.Windows.Media.Effects.DropShadowEffect {
                Color=(Color)ColorConverter.ConvertFromString(name=="dark"?"#191C21":"#FFFFFF"),
                ShadowDepth=0,BlurRadius=9,Opacity=1
            }:null;
        }
        internal void Apply(string theme,string nextLanguage) {
            if(theme!=name) {
                name=theme;
                foreach(var color in colors)resources[BrushKey(color)]=CreateBrush(color);
                for(int i=0;i<Aliases.Length;i++)resources[Aliases[i]]=Brush(AliasColors[i]);
                foreach(var role in Accents.Keys)resources[role]=SolidBrush(AccentColor(role),1);
                resources["LilyDecoration"]=name==AppearanceSettings.LilyTheme?Visibility.Visible:Visibility.Collapsed;
                UpdateMaterial();
            }
            if(language==nextLanguage)return;
            language=nextLanguage;
            resources["UiLanguage"]=XmlLanguage.GetLanguage(language=="en"?"en-US":"zh-CN");
            foreach(var label in labels)resources[label.Value]=UiText.Translate(label.Key,language);
            if(LanguageChanged!=null)LanguageChanged();
        }
        internal static void InvalidateViewMeasure(DependencyObject visual) {
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(visual);i++)
                InvalidateViewMeasure(VisualTreeHelper.GetChild(visual,i));
            var element=visual as UIElement;
            if(element!=null)element.InvalidateMeasure();
        }
        internal void Localize(Window window,Action refresh) {
            Action update=()=>{refresh();InvalidateViewMeasure(window);};
            LanguageChanged+=update;
            window.Closed+=(s,e)=>LanguageChanged-=update;
            update();
        }
    }

    internal static class BackgroundImage {
        internal static BitmapSource Read(string path) {
            const int sizeLimit=1600;
            try {
                if(string.IsNullOrWhiteSpace(path)||!Path.IsPathRooted(path))return null;
                using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)) {
                    if(stream.Length>40*1024*1024)return null;
                    var frames=BitmapDecoder.Create(stream,BitmapCreateOptions.DelayCreation,BitmapCacheOption.OnDemand).Frames;
                    if(frames.Count==0)return null;
                    var width=frames[0].PixelWidth;
                    var height=frames[0].PixelHeight;
                    if(width<=0||height<=0||(long)width*height>100000000)return null;
                    stream.Position=0;
                    var image=new BitmapImage();
                    image.BeginInit();
                    image.StreamSource=stream;image.CacheOption=BitmapCacheOption.OnLoad;
                    if(width>=height&&width>sizeLimit)image.DecodePixelWidth=sizeLimit;
                    if(height>width&&height>sizeLimit)image.DecodePixelHeight=sizeLimit;
                    image.EndInit();image.Freeze();
                    return image;
                }
            } catch(Exception) {return null;}
        }
    }
}
