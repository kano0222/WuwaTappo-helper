using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Forms=System.Windows.Forms;

namespace Tappo {
    internal sealed partial class Panel {
        internal const string LayoutFile="window-layout.json";
        internal sealed class WindowPlacement {
            public string monitor;
            public double left,top,width;
            public double? height;
            public bool maximized;

            internal Point Origin(System.Drawing.Rectangle area,DpiScale dpi) {
                return new Point(area.Left+Math.Round(left*dpi.DpiScaleX),area.Top+Math.Round(top*dpi.DpiScaleY));
            }

            internal bool Valid(bool compact) {
                return !string.IsNullOrWhiteSpace(monitor)&&monitor.Length<=128&&
                    Math.Abs(left)<=100000&&Math.Abs(top)<=100000&&width>0&&width<=100000&&
                    (compact||height>0&&height<=100000);
            }
        }
        internal sealed class WindowLayout {
            public WindowPlacement full,mini;
        }

        WindowLayout layout;
        Size defaultFullSize;
        bool applyingLayout,layoutDirty,fitScheduled,movingWindow;
        WindowPlacement Placement {get{return mini?layout.mini:layout.full;}}

        void BindWindowLayout() {
            defaultFullSize=fullSize;
            try {layout=install.Read<WindowLayout>(LayoutFile);}
            catch(Exception) {layout=null;}
            if(layout==null)layout=new WindowLayout();
            if(layout.full!=null&&!layout.full.Valid(false))layout.full=null;
            if(layout.mini!=null&&!layout.mini.Valid(true))layout.mini=null;
            // SizeToContent uses the initial width during the first native layout pass.
            if(layout.mini!=null)miniWidth=Math.Min(layout.mini.width,SystemParameters.VirtualScreenWidth);
            if(layout.full!=null) {
                fullSize=new Size(Math.Min(layout.full.width,SystemParameters.VirtualScreenWidth),
                    Math.Min(layout.full.height.Value,SystemParameters.VirtualScreenHeight));
                Window.Width=fullSize.Width;
                Window.Height=fullSize.Height;
            }
            E<Button>("ResetWindowLayout").Click+=(s,e)=>ResetWindowLayout();
            Window.Loaded+=(s,e)=>{
                if(Placement==null)return;
                Window.WindowStartupLocation=WindowStartupLocation.Manual;
                RestoreOnShow();
            };
            Window.StateChanged+=(s,e)=>RememberWindowState();
            Window.SizeChanged+=(s,e)=>{
                if(mini&&e.HeightChanged&&!applyingLayout&&Window.IsLoaded&&Window.IsVisible)
                    Window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(FitCurrentMonitor));
            };
        }

        // Only native move/resize completion commits bounds. Content changes, monitor
        // fallback and programmatic view switches must not replace user preferences.
        void RememberWindowBounds(IntPtr handle) {
            NativeRect rect;
            if(disposed||applyingLayout||!Window.IsVisible||Window.WindowState!=WindowState.Normal||
                !GetWindowRect(handle,out rect)||rect.right<=rect.left||rect.bottom<=rect.top)return;
            var screen=Forms.Screen.FromHandle(handle);
            var area=screen.WorkingArea;
            var dpi=VisualTreeHelper.GetDpi(Window);
            var bounds=new WindowPlacement {
                monitor=screen.DeviceName,left=(rect.left-area.Left)/dpi.DpiScaleX,top=(rect.top-area.Top)/dpi.DpiScaleY,
                width=(rect.right-rect.left)/dpi.DpiScaleX
            };
            if(mini)layout.mini=bounds;
            else {
                bounds.height=(rect.bottom-rect.top)/dpi.DpiScaleY;
                layout.full=bounds;
            }
            layoutDirty=true;
            SaveWindowLayout();
        }

        void RememberWindowState() {
            if(disposed||mini||applyingLayout||!Window.IsVisible||Window.WindowState==WindowState.Minimized)return;
            bool maximized=Window.WindowState==WindowState.Maximized;
            if(layout.full==null) {
                if(!maximized)return;
                var normal=Window.RestoreBounds;
                if(normal.IsEmpty)return;
                var screen=Forms.Screen.FromHandle(new WindowInteropHelper(Window).Handle);
                var dpi=VisualTreeHelper.GetDpi(Window);
                layout.full=new WindowPlacement {monitor=screen.DeviceName,width=normal.Width,height=normal.Height,
                    left=normal.Left-screen.WorkingArea.Left/dpi.DpiScaleX,top=normal.Top-screen.WorkingArea.Top/dpi.DpiScaleY};
            }
            if(layout.full.maximized==maximized)return;
            layout.full.maximized=maximized;
            layoutDirty=true;
            SaveWindowLayout();
        }

        void SaveWindowLayout() {
            if(!layoutDirty)return;
            try {install.Write(LayoutFile,layout);layoutDirty=false;}
            catch(Exception) {if(!disposed)SetNotice("窗口布局未能保存，请检查目录写入权限。");}
        }

        internal static int ClampCoordinate(int value,int start,int end,int length) {
            return Math.Max(start,Math.Min(value,end-length));
        }

        void RestoreOnShow() {
            if(disposed||applyingLayout||!Window.IsVisible)return;
            applyingLayout=true;
            try {
                if(Window.WindowState==WindowState.Minimized)
                    Window.WindowState=!mini&&layout.full!=null&&layout.full.maximized?WindowState.Maximized:WindowState.Normal;
                if(!RestoreWindowLayout())FitCurrentMonitor();
            } finally {applyingLayout=false;}
        }

        bool RestoreWindowLayout() {
            var saved=Placement;
            if(saved==null)return false;
            var screen=Forms.Screen.AllScreens.FirstOrDefault(item=>string.Equals(item.DeviceName,saved.monitor,StringComparison.OrdinalIgnoreCase));
            var fallback=screen==null;
            if(fallback)screen=Forms.Screen.PrimaryScreen;
            if(screen==null)return false;
            var area=screen.WorkingArea;
            var handle=new WindowInteropHelper(Window).Handle;
            if(handle==IntPtr.Zero||area.Width<=0||area.Height<=0)return false;
            var maximize=!mini&&saved.maximized;
            var sameScreen=Forms.Screen.FromHandle(handle).DeviceName==screen.DeviceName;
            if(Window.WindowState==WindowState.Maximized&&maximize&&sameScreen)return true;
            Window.WindowState=WindowState.Normal;
            // Move to the destination before converting work-area offsets to its pixel scale.
            if(!sameScreen)SetWindowPos(handle,IntPtr.Zero,area.Left,area.Top,0,0,0x0001|0x0004|0x0010);
            FitViewOnScreen(area,fallback?(Point?)AreaCenter(area):null,saved);
            if(maximize)Window.WindowState=WindowState.Maximized;
            return true;
        }

        static Point AreaCenter(System.Drawing.Rectangle area) {
            return new Point(area.Left+area.Width/2.0,area.Top+area.Height/2.0);
        }

        void ScheduleScreenFit() {
            if(fitScheduled||disposed)return;
            fitScheduled=true;
            Window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(()=>{
                fitScheduled=false;
                if(!movingWindow&&Window.WindowState!=WindowState.Minimized)RestoreOnShow();
            }));
        }

        void ResetWindowLayout() {
            var area=Forms.Screen.FromHandle(new WindowInteropHelper(Window).Handle).WorkingArea;
            layout=new WindowLayout();
            fullSize=defaultFullSize;
            miniWidth=DefaultMiniWidth;
            applyingLayout=true;
            try {
                Window.WindowState=WindowState.Normal;
                Window.Width=mini?miniWidth:fullSize.Width;
                if(!mini)Window.Height=fullSize.Height;
                FitViewOnScreen(area,AreaCenter(area));
            } finally {applyingLayout=false;}
            layoutDirty=true;
            SaveWindowLayout();
        }
    }
}
