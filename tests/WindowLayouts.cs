using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Forms=System.Windows.Forms;

namespace Tappo {
    internal static class WindowLayoutChecks {
        [DllImport("user32.dll",EntryPoint="SendMessageW")]
        static extern IntPtr SendMessage(IntPtr handle,int message,IntPtr wParam,IntPtr lParam);
        [DllImport("user32.dll")]
        static extern bool SetWindowPos(IntPtr handle,IntPtr after,int x,int y,int width,int height,uint flags);
        static int checks;
        static void Check(bool ok,string message) {checks++;if(!ok)throw new Exception("Layout: "+message);}
        static IntPtr Handle(Window window) {return new WindowInteropHelper(window).Handle;}
        static void Settle(Window window) {
            window.UpdateLayout();
            window.Dispatcher.Invoke(new Action(()=>{}),DispatcherPriority.ApplicationIdle);
            window.UpdateLayout();
        }
        static void Open(Window window) {
            window.ShowActivated=false;window.ShowInTaskbar=false;window.Opacity=0;
            window.Show();Settle(window);
            UiWait.Until(()=>window.IsLoaded,3,"Window not loaded");Settle(window);
        }
        static void Click(Panel panel,string name) {
            panel.E<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Settle(panel.Window);
        }
        static Point Origin(Window window) {return window.PointToScreen(new Point());}
        static void Place(Window window,Forms.Screen screen,int x,int y,double width) {
            var area=screen.WorkingArea;
            SendMessage(Handle(window),0x0231,IntPtr.Zero,IntPtr.Zero);
            SetWindowPos(Handle(window),IntPtr.Zero,area.Left+x,area.Top+y,0,0,0x15);
            Settle(window);
            var dpi=VisualTreeHelper.GetDpi(window);
            window.Width=Math.Min(width,area.Width/dpi.DpiScaleX);
            if(window.SizeToContent==SizeToContent.Manual)window.Height=Math.Min(window.Height,area.Height/dpi.DpiScaleY);
            Settle(window);
            var availableX=Math.Max(0,area.Width-(int)Math.Ceiling(window.ActualWidth*dpi.DpiScaleX));
            var availableY=Math.Max(0,area.Height-(int)Math.Ceiling(window.ActualHeight*dpi.DpiScaleY));
            SetWindowPos(Handle(window),IntPtr.Zero,area.Left+Math.Min(x,availableX),area.Top+Math.Min(y,availableY),0,0,0x15);
            Settle(window);
            SendMessage(Handle(window),0x0232,IntPtr.Zero,IntPtr.Zero);
            Settle(window);
        }
        static void Compare(Window window,Point expected,double width,string label) {
            var actual=Origin(window);
            Check((actual-expected).Length<=2&&Math.Abs(window.ActualWidth-width)<=1,
                label+" expected "+expected+" width "+width+", got "+actual+" width "+window.ActualWidth);
        }

        internal static int Run(string root) {
            checks=0;
            var store=new RuntimeStore(root);
            var main=Forms.Screen.PrimaryScreen;
            var other=Forms.Screen.AllScreens.FirstOrDefault(item=>!item.Primary)??main;
            Point full,compact;
            double width,height,miniWidth;
            using(var panel=new Panel(store,true)) {
                var w=panel.Window;Open(w);
                Console.WriteLine("[layout] Full DPI "+VisualTreeHelper.GetDpi(w).PixelsPerInchX);
                Check(!store.Exists(Panel.LayoutFile),"opening saved a synthetic layout");
                w.Height=746;
                Place(w,main,38,27,846);
                full=Origin(w);width=w.ActualWidth;height=w.ActualHeight;
                Click(panel,"ViewModeButton");
                Place(w,other,84,62,416);
                compact=Origin(w);miniWidth=w.ActualWidth;
                var saved=store.Read<Panel.WindowLayout>(Panel.LayoutFile);
                Check(saved.full.monitor==main.DeviceName&&saved.mini.monitor==other.DeviceName&&
                    !saved.mini.height.HasValue&&Math.Abs(saved.full.height.Value-height)<=1,"independent bounds or Mini height");
                Console.WriteLine("[layout] "+saved.full.monitor+" "+full+" -> "+saved.mini.monitor+" "+compact+
                    " Mini DPI "+VisualTreeHelper.GetDpi(w).PixelsPerInchX);
                for(int i=0;i<3;i++) {
                    Click(panel,"MiniViewModeButton");Compare(w,full,width,"full round trip");
                    Click(panel,"ViewModeButton");Compare(w,compact,miniWidth,"Mini round trip");
                }
                w.WindowState=WindowState.Minimized;
            }
            string file=store.FilePath(Panel.LayoutFile);
            var original=RuntimeStore.ReadText(file);
            store.Write("silent-startup.json",true);
            using(var panel=new Panel(store,true)) {
                Check(panel.SilentStartup&&!panel.Window.IsVisible,"silent initialization");
            }
            Check(RuntimeStore.ReadText(file)==original,"hidden exit changed layout");
            using(var panel=new Panel(store,true)) {
                var w=panel.Window;Open(w);
                Compare(w,compact,miniWidth,"Mini restart");
                Check(w.SizeToContent==SizeToContent.Height&&w.WindowState==WindowState.Normal,"Mini restored fixed height or minimized");
                Click(panel,"MiniViewModeButton");Compare(w,full,width,"full restart");
                w.WindowState=WindowState.Maximized;Settle(w);
                Click(panel,"ViewModeButton");
                Check(w.WindowState==WindowState.Normal,"Mini inherited maximization");
                Click(panel,"MiniViewModeButton");
                Check(w.WindowState==WindowState.Maximized,"full lost maximization");
                w.ShowActivated=true;
                panel.RequestClose().GetAwaiter().GetResult();panel.Show();Settle(w);
                Check(w.WindowState==WindowState.Maximized,"tray lost maximization");
            }
            using(var panel=new Panel(store,true)) {
                var w=panel.Window;Open(w);
                Check(w.WindowState==WindowState.Maximized,"maximized restart");
                w.WindowState=WindowState.Normal;Settle(w);
                Compare(w,full,width,"unmaximize");
                Check(Math.Abs(w.ActualHeight-height)<=1,"normal height after maximize");
            }
            var layout=store.Read<Panel.WindowLayout>(Panel.LayoutFile);
            using(var panel=new Panel(store,true)) {
                Open(panel.Window);
                Compare(panel.Window,full,width,"normal full restart");
                Check(Math.Abs(panel.Window.ActualHeight-height)<=1,"normal full height after reopening");
            }
            layout.full.monitor="missing-screen";layout.full.width=30000;layout.full.height=20000;
            store.Write(Panel.LayoutFile,layout);original=RuntimeStore.ReadText(file);
            using(var panel=new Panel(store,true)) {
                var w=panel.Window;Open(w);
                var br=w.PointToScreen(new Point(w.ActualWidth,w.ActualHeight));
                var area=main.WorkingArea;
                Check(Origin(w).X>=area.Left-1&&Origin(w).Y>=area.Top-1&&br.X<=area.Right+1&&br.Y<=area.Bottom+1,
                    "missing monitor fallback out of range "+Origin(w)+" to "+br);
                Check(RuntimeStore.ReadText(file)==original,"fallback overwrote preferred bounds");
                Click(panel,"ResetWindowLayout");
                var reset=store.Read<Panel.WindowLayout>(Panel.LayoutFile);
                Check(reset.full==null&&reset.mini==null&&w.Width<=960&&w.Height<=780&&
                    store.Read<bool>("silent-startup.json"),"reset failed or altered other preferences");
                Click(panel,"ViewModeButton");
                Check(w.Width==480&&w.SizeToContent==SizeToContent.Height,"reset retained Mini width");
            }
            File.WriteAllText(file,"{invalid");
            using(var panel=new Panel(store,true)) {
                Open(panel.Window);
                Check(panel.Window.Width==480,"corrupt file prevented default layout");
            }
            Check(Panel.ClampCoordinate(-800,-1920,0,960)==-960&&Panel.ClampCoordinate(500,100,700,800)==100,"negative or small work area");
            var offset=new Panel.WindowPlacement {left=60,top=40};
            var work=new System.Drawing.Rectangle(-1920,50,1920,1030);
            Check(offset.Origin(work,new DpiScale(1.5,1.5))==new Point(-1830,110)&&
                offset.Origin(work,new DpiScale(1,1))==new Point(-1860,90),"monitor-relative DPI conversion");
            var unavailable=new RuntimeStore(Path.Combine(root,"unwritable"));
            Directory.CreateDirectory(unavailable.FilePath(Panel.LayoutFile));
            using(var panel=new Panel(unavailable,true)) {
                var w=panel.Window;Open(w);
                Place(w,main,32,32,810);
                Click(panel,"ViewModeButton");Click(panel,"MiniViewModeButton");
                Check(w.IsVisible&&w.WindowState==WindowState.Normal,"write failure blocked switching");
            }
            var firstMax=new RuntimeStore(Path.Combine(root,"first-max"));
            using(var panel=new Panel(firstMax,true)) {
                var w=panel.Window;Open(w);
                w.WindowState=WindowState.Maximized;Settle(w);
                w.WindowState=WindowState.Minimized;Settle(w);
                var entry=firstMax.Read<Panel.WindowLayout>(Panel.LayoutFile).full;
                Check(entry.maximized&&entry.Valid(false),"first maximize lost normal bounds when minimized");
            }
            return checks;
        }
    }
}
