using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Forms=System.Windows.Forms;

namespace Tappo {
    internal sealed partial class Panel {
        sealed class InstanceRuntime {
            internal InstanceView target;
            internal Status status;
            internal string identity,action,phase,connectionHint;
            internal bool countsAsRunning,connectionNeedsUserAction;
            internal System.Windows.Media.SolidColorBrush Dot {
                get {
                    if(!alive&&!unknown||unconfigured)return System.Windows.Media.Brushes.Gray;
                    return phase=="运行中"&&!target.busy?System.Windows.Media.Brushes.SeaGreen:System.Windows.Media.Brushes.Peru;
                }
            }
            internal bool alive,canStart,stale,unknown,pending,pathUnavailable,unconfigured;
            internal bool NeedsReview {get{return pending&&(!alive||!stale&&!status.pauseSavePending&&status.paused&&status.fault!=null&&!status.recovering);}}
            Journal review;
            bool reviewRead;
            internal Journal Review {
                get {
                    if(!reviewRead) {review=ReadPendingGuidance(target.store);reviewRead=true;}
                    return review;
                }
            }
        }

        sealed class TrayInstance {
            internal readonly string id;
            internal readonly Forms.ToolStripSeparator separator=new Forms.ToolStripSeparator();
            internal readonly TrayStatusItem status=new TrayStatusItem {Enabled=false};
            internal readonly Forms.ToolStripMenuItem run=new Forms.ToolStripMenuItem();
            internal readonly Forms.ToolStripMenuItem autoRun=new Forms.ToolStripMenuItem();
            internal string action;
            internal TrayInstance(string id) {this.id=id;}
            internal Forms.ToolStripItem[] Items {get{return new Forms.ToolStripItem[]{separator,status,run,autoRun};}}
        }

        readonly List<TrayInstance> trayInstances=new List<TrayInstance>();
        Forms.NotifyIcon tray;
        Forms.ContextMenuStrip menu;
        Forms.ToolStripMenuItem trayOpen,trayExit;
        Forms.ToolStripSeparator trayGlobalSeparator;
        Icon icon,unreadIcon;
        string unreadIconColor;
        internal Forms.ToolStripMenuItem TrayStartup {get;private set;}
        internal Forms.ToolStripMenuItem TrayAutoRun {get{var item=CurrentTrayInstance();return item==null?null:item.autoRun;}}
        internal Forms.ToolStripMenuItem TrayRun {get{var item=CurrentTrayInstance();return item==null?null:item.run;}}

        TrayInstance CurrentTrayInstance() {
            return trayInstances.FirstOrDefault(item=>item.id==(store.InstanceId??""));
        }

        Func<Status> StatusReader(InstanceView target) {
            if(ReferenceEquals(target,active))return ReadStatus;
            return ()=>target.store.ReadWorkerStatus("status.json");
        }

        InstanceRuntime InspectInstance(InstanceView target,Status status) {
            var targetStore=target.store;
            var identity=PresentationIdentity(target,status);
            bool exited=WorkerOwnership.Exited(identity);
            bool alive=status!=null&&status.running&&!exited;
            bool canStart=!alive&&WorkerOwnership.CanStart(targetStore);
            DateTimeOffset at;
            bool stale=alive&&(verifyIdentity&&status.identity==null||!target.diagnostics.StatusBelongs(status)||
                !DateTimeOffset.TryParse(status.at,out at)||(DateTimeOffset.FromUnixTimeMilliseconds(ReadClock())-at).TotalSeconds>45);
            bool pending=targetStore.Exists("pending.json");
            var path=managed?Instances.SavedPath(targetStore.Root):null;
            var runtime=new InstanceRuntime {target=target,status=status,identity=identity,alive=alive,canStart=canStart,stale=stale,pending=pending,
                unknown=status!=null&&identity!="matched"&&!exited||!alive&&!canStart,
                action=alive?PauseAction(status,pending):"start",
                pathUnavailable=managed&&verifyIdentity&&!alive&&!Platform.ValidPath(path),
                unconfigured=managed&&path==null&&!pending};
            if(alive)runtime.connectionHint=Connection.Hint(status,ReadClock(),out runtime.connectionNeedsUserAction);
            runtime.phase=RuntimePhase(runtime);
            return runtime;
        }

        static string RuntimePhase(InstanceRuntime r) {
            var s=r.status;
            if(r.unconfigured)return "未配置";
            if(r.unknown)return "状态未知";
            if(r.stale)return "响应异常";
            if(!r.alive) {
                if(s!=null&&s.running)return "已退出";
                if(r.pending)return "需处理";
                if(r.pathUnavailable)return "程序不可用";
                return r.target.startupError!=null||s!=null&&s.fault!=null?"启动或运行失败":"未运行";
            }
            if(s.pauseSavePending)return "已停止";
            // A pending operation inhibits new writes. Normal verification still counts as running.
            if(r.pending||s.recovering) {
                r.countsAsRunning=!s.manuallyPaused&&s.fault==null&&s.connected==true&&s.connectionFailure==null&&
                    !s.retrying&&s.state!=null&&s.state.loggedIn&&!s.state.locked;
                return s.recovering?"检查中":s.fault!=null?"需处理":"处理中";
            }
            if(s.fault!=null)return "需处理";
            if(s.manuallyPaused)return "已停止";
            if(r.connectionHint!=null||s.connected==false)
                return s.connectionFailure=="incompatible"?"需处理":s.connected!=false&&s.state!=null&&s.state.locked?(s.state.deviceSleeping?"等待激活":"等待更新"):"等待连接";
            if(s.paused)return "已暂停";
            if(s.readRetryAt.HasValue)return "等待重试";
            if(s.connected==true&&s.state!=null&&!s.state.loggedIn)return "等待登录";
            r.countsAsRunning=true;
            return "运行中";
        }

        bool CanRunInstance(InstanceView target,Status status,InstanceRuntime runtime) {
            return !target.busy&&!runtime.unconfigured&&!runtime.pathUnavailable&&
                (runtime.alive?(!runtime.pending||!status.manuallyPaused):runtime.canStart&&!startupInProgress)&&
                !(runtime.action=="resume"&&runtime.stale);
        }

        public void InitializeTray() {
            menu=new Forms.ContextMenuStrip();
            trayOpen=(Forms.ToolStripMenuItem)menu.Items.Add(UiText.Get("打开控制面板"),null,(s,e)=>Show());
            trayAnnouncements=(Forms.ToolStripMenuItem)menu.Items.Add(UiText.Get("查看公告"),null,(s,e)=>OpenAnnouncements());
            TrayUpdate=(Forms.ToolStripMenuItem)menu.Items.Add("",null,(s,e)=>OpenAnnouncements(true));
            trayGlobalSeparator=new Forms.ToolStripSeparator();
            menu.Items.Add(trayGlobalSeparator);
            TrayStartup=(Forms.ToolStripMenuItem)menu.Items.Add(UiText.Get("开机自启"),null,(s,e)=>SetStartup(!startupEnabled));
            trayExit=(Forms.ToolStripMenuItem)menu.Items.Add(UiText.Get("退出助手"),null,async(s,e)=>await Exit());
            menu.Opening+=(s,e)=>{RefreshStartup();RefreshTray();};
            using(var stream=System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("helper.ico"))
                icon=new Icon(stream,Forms.SystemInformation.SmallIconSize);
            tray=new Forms.NotifyIcon {Icon=icon,ContextMenuStrip=menu,Text=UiText.Get("Wuwa Tappo 助手"),Visible=true};
            tray.DoubleClick+=(s,e)=>Show();
            tray.BalloonTipClicked+=(s,e)=>FinishBalloon(true);
            tray.BalloonTipClosed+=(s,e)=>FinishBalloon(false);
            UpdateTrayAppearance();
            Refresh();
        }

        void UpdateTrayAppearance() {
            if(menu==null)return;
            trayOpen.Text=UiText.Get("打开控制面板");
            trayExit.Text=UiText.Get("退出助手");
            TrayStartup.Text=UiText.Get("开机自启");
            var palette=new TrayPalette(theme);
            menu.Renderer=new TrayRenderer(palette);
            menu.BackColor=palette.ToolStripDropDownBackground;
            menu.ForeColor=palette.Text;
            RefreshAnnouncementIndicators();
            RefreshTray();
        }

        Instances.ManagedEntry[] TrayEntries() {
            return managed?Instances.Managed(install):new[]{new Instances.ManagedEntry {id=store.InstanceId??"",name="桌宠 1",generatedName=true}};
        }

        InstanceView TrayTarget(string id) {
            var entry=TrayEntries().FirstOrDefault(item=>item.id==id);
            return entry==null?null:managed?GetView(entry.Open(install)):active;
        }

        bool TrayCanRun(InstanceView target,Status status,InstanceRuntime runtime) {
            return commandDepth==0&&!startingInstances&&!choosingInstance&&!exiting&&CanRunInstance(target,status,runtime)&&
                (!managed||runtime.action!="start"||Platform.ValidPath(Instances.SavedPath(target.store.Root)));
        }

        async Task RunFromTray(TrayInstance item) {
            if(!item.run.Enabled)return;
            InstanceView target;
            try {
                target=TrayTarget(item.id);
                if(target==null)return;
                var status=StatusReader(target)();
                var runtime=InspectInstance(target,status);
                if(item.action!=runtime.action||!TrayCanRun(target,status,runtime)) {RefreshTray();return;}
            } catch(IOException) {RefreshTray();return;}
            catch(UnauthorizedAccessException) {RefreshTray();return;}
            catch(InvalidOperationException) {RefreshTray();return;}
            catch(ArgumentException) {RefreshTray();return;}
            await UserActionFor(target,item.action,managed);
        }

        void RefreshTray(InstanceRuntime current=null,bool checkAlerts=false) {
            if(disposed||tray==null&&!managed)return;
            Instances.ManagedEntry[] entries;
            try {entries=TrayEntries();}
            catch(IOException) {entries=Array.Empty<Instances.ManagedEntry>();}
            catch(UnauthorizedAccessException) {entries=Array.Empty<Instances.ManagedEntry>();}
            catch(InvalidOperationException) {entries=Array.Empty<Instances.ManagedEntry>();}
            catch(ArgumentException) {entries=Array.Empty<Instances.ManagedEntry>();}
            if(tray!=null&&!trayInstances.Select(item=>item.id).SequenceEqual(entries.Select(entry=>entry.id))) {
                foreach(var item in trayInstances.SelectMany(group=>group.Items))item.Dispose();
                trayInstances.Clear();
                foreach(var entry in entries) {
                    var item=new TrayInstance(entry.id);
                    item.run.Click+=async(s,e)=>await RunFromTray(item);
                    item.autoRun.Click+=(s,e)=>{
                        if(!item.autoRun.Enabled||choosingInstance||exiting)return;
                        var target=TrayTarget(item.id);
                        if(target!=null)SetAutoRun(target,!target.autoRun);
                    };
                    foreach(var control in item.Items)menu.Items.Insert(menu.Items.IndexOf(trayGlobalSeparator),control);
                    trayInstances.Add(item);
                }
            }
            var alerts=checkAlerts&&tray!=null&&!exiting&&!AllowExit?new List<InstanceRuntime>():null;
            int running=0;
            string label="后台：状态读取失败";
            for(int index=0;index<entries.Length;index++) {
                var entry=entries[index];
                var item=tray==null?null:trayInstances[index];
                if(item!=null) {
                    item.run.Enabled=item.autoRun.Enabled=false;
                    item.autoRun.Text=UiText.Get("自动运行");
                    item.autoRun.Checked=false;
                    item.action="start";
                }
                label="后台：状态读取失败";
                var dot=System.Windows.Media.Brushes.Peru;
                try {
                    var target=managed?GetView(entry.Open(install)):active;
                    var runtime=current!=null&&current.target==target?current:InspectInstance(target,StatusReader(target)());
                    if(alerts!=null)alerts.Add(runtime);
                    dot=runtime.Dot;
                    label=target.busy?"处理中":runtime.phase;
                    if(!target.busy&&runtime.countsAsRunning) {
                        running++;
                        if(runtime.phase=="检查中")label="运行中 · 检查中";
                        if(runtime.phase=="处理中")label="运行中 · 处理中";
                    }
                    if(item!=null) {
                        item.action=runtime.action;
                        item.run.Enabled=TrayCanRun(target,runtime.status,runtime);
                        item.autoRun.Enabled=!runtime.unconfigured&&!choosingInstance&&!exiting;
                        item.autoRun.Checked=target.autoRun;
                    }
                } catch(IOException) {} catch(UnauthorizedAccessException) {} catch(InvalidOperationException) {} catch(ArgumentException) {}
                if(managed)E<System.Windows.Shapes.Ellipse>(index==0?"FirstInstanceDot":"SecondInstanceDot").Fill=dot;
                if(item==null)continue;
                item.status.SetDot(Color.FromArgb(dot.Color.R,dot.Color.G,dot.Color.B));
                item.status.Text=entry.DisplayName.Replace("&","&&")+" · "+UiText.Get(label);
                item.run.Text=UiText.Get(item.action=="pause"?"停止运行":item.action=="resume"?"恢复运行":"启动后台");
            }
            if(tray==null)return;
            var summary=entries.Length==2?UiText.Format("{0}/{1} 运行中",running,entries.Length):UiText.Get(label);
            var caption=UiText.Get("Wuwa Tappo 助手")+" · "+summary;
            tray.Text=caption.Substring(0,Math.Min(63,caption.Length));
            if(alerts!=null)CheckAlerts(alerts,entries);
        }

        internal static Icon CreateTrayIcon(Bitmap bitmap) {
            var width=bitmap.Width;var height=bitmap.Height;
            var maskStride=((width+31)/32)*4;
            var colorLength=width*height*4;
            var mask=new byte[maskStride*height];
            using(var stream=new MemoryStream())
            using(var writer=new BinaryWriter(stream)) {
                writer.Write((ushort)0);writer.Write((ushort)1);writer.Write((ushort)1);
                writer.Write((byte)width);writer.Write((byte)height);
                writer.Write((ushort)0);writer.Write((ushort)1);writer.Write((ushort)32);
                writer.Write(40+colorLength+mask.Length);writer.Write(22);
                // A single 32-bit DIB frame. The header height includes the trailing one-bit AND mask.
                writer.Write(40);writer.Write(width);writer.Write(height*2);
                writer.Write((ushort)1);writer.Write((ushort)32);
                writer.Write(0);writer.Write(colorLength);
                for(int field=0;field<4;field++)writer.Write(0);
                for(int y=height-1;y>=0;y--)for(int x=0;x<width;x++) {
                    var pixel=bitmap.GetPixel(x,y);
                    writer.Write(pixel.ToArgb());
                    // Keep the ARGB edge; the binary mask must not discard the partially opaque artwork.
                    if(pixel.A<128)mask[(height-1-y)*maskStride+x/8]|=(byte)(0x80>>(x%8));
                }
                writer.Write(mask);
                writer.Flush();stream.Position=0;
                return new Icon(stream);
            }
        }

        internal static Bitmap ReadTrayIconPixels(Size size) {
            var source=ReadHelperIcon(size.Width);
            if(source.PixelWidth!=size.Width||source.PixelHeight!=size.Height)
                source=new System.Windows.Media.Imaging.TransformedBitmap(source,new System.Windows.Media.ScaleTransform(
                    (double)size.Width/source.PixelWidth,(double)size.Height/source.PixelHeight));
            var pixels=new System.Windows.Media.Imaging.FormatConvertedBitmap(source,System.Windows.Media.PixelFormats.Bgra32,null,0);
            var bitmap=new Bitmap(size.Width,size.Height,PixelFormat.Format32bppArgb);
            try {
                var data=bitmap.LockBits(new Rectangle(Point.Empty,size),ImageLockMode.WriteOnly,PixelFormat.Format32bppArgb);
                try {pixels.CopyPixels(System.Windows.Int32Rect.Empty,data.Scan0,data.Stride*size.Height,data.Stride);}
                finally {bitmap.UnlockBits(data);}
                return bitmap;
            } catch {bitmap.Dispose();throw;}
        }

        void RefreshTrayIcon(bool unread) {
            if(tray==null)return;
            if(!unread) {if(!ReferenceEquals(tray.Icon,icon))tray.Icon=icon;return;}
            var color=theme.AccentColor("AccentFocus");
            if(unreadIcon==null||unreadIconColor!=color) {
                Icon replacement;
                using(var bitmap=ReadTrayIconPixels(icon.Size)) {
                    using(var graphics=Graphics.FromImage(bitmap))
                    using(var fill=new SolidBrush(ColorTranslator.FromHtml(color))) {
                        graphics.SmoothingMode=SmoothingMode.AntiAlias;
                        float size=Math.Max(6,bitmap.Width*0.39f),inset=Math.Max(1,bitmap.Width/16f);
                        graphics.FillEllipse(Brushes.White,bitmap.Width-size,0,size,size);
                        graphics.FillEllipse(fill,bitmap.Width-size+inset,inset,size-2*inset,size-2*inset);
                    }
                    replacement=CreateTrayIcon(bitmap);
                }
                tray.Icon=replacement;
                if(unreadIcon!=null)unreadIcon.Dispose();
                unreadIcon=replacement;unreadIconColor=color;
            } else if(!ReferenceEquals(tray.Icon,unreadIcon))tray.Icon=unreadIcon;
        }

        void DisposeTray() {
            if(tray!=null) {tray.Visible=false;tray.Dispose();}
            if(menu!=null)menu.Dispose();
            if(unreadIcon!=null)unreadIcon.Dispose();
            if(icon!=null)icon.Dispose();
        }

        sealed class TrayStatusItem : Forms.ToolStripMenuItem {
            internal Color Dot {get;private set;}
            internal void SetDot(Color color) {
                if(Dot==color)return;
                Dot=color;
                Invalidate();
            }
        }

        sealed class TrayPalette : Forms.ProfessionalColorTable {
            readonly Color surface,line;
            internal readonly Color Text,Muted,Hover,Pressed,Check;
            internal TrayPalette(UiTheme theme) {
                UseSystemColors=false;
                surface=ColorTranslator.FromHtml(theme.Map("#FFFEFB"));
                line=ColorTranslator.FromHtml(theme.Map("#DDD7CE"));
                Text=ColorTranslator.FromHtml(theme.Map("#302C28"));
                Muted=ColorTranslator.FromHtml(theme.Map("#716557"));
                Hover=ColorTranslator.FromHtml(theme.AccentColor("AccentHover"));
                Pressed=ColorTranslator.FromHtml(theme.AccentColor("AccentPressed"));
                Check=ColorTranslator.FromHtml(theme.AccentColor("AccentFocus"));
            }
            public override Color ToolStripDropDownBackground {get{return surface;}}
            public override Color ImageMarginGradientBegin {get{return surface;}}
            public override Color ImageMarginGradientMiddle {get{return surface;}}
            public override Color ImageMarginGradientEnd {get{return surface;}}
            public override Color MenuBorder {get{return line;}}
            public override Color SeparatorLight {get{return surface;}}
            public override Color SeparatorDark {get{return line;}}
        }

        sealed class TrayRenderer : Forms.ToolStripProfessionalRenderer {
            readonly TrayPalette palette;
            internal TrayRenderer(TrayPalette palette):base(palette) {this.palette=palette;}

            static PointF GlyphCenter(Forms.ToolStripItemRenderEventArgs e,float scale) {
                return new PointF(e.ToolStrip.ImageScalingSize.Width/2f+2*scale,e.Item.Height/2f);
            }

            protected override void OnRenderMenuItemBackground(Forms.ToolStripItemRenderEventArgs e) {
                var status=e.Item as TrayStatusItem;
                if(status!=null) {
                    float scale=e.Graphics.DpiX/96f,diameter=7*scale;
                    var center=GlyphCenter(e,scale);
                    var smoothing=e.Graphics.SmoothingMode;
                    e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
                    using(var brush=new SolidBrush(status.Dot))
                        e.Graphics.FillEllipse(brush,center.X-diameter/2,center.Y-diameter/2,diameter,diameter);
                    e.Graphics.SmoothingMode=smoothing;
                } else if(e.Item.Enabled&&(e.Item.Selected||e.Item.Pressed)) {
                    using(var brush=new SolidBrush(e.Item.Pressed?palette.Pressed:palette.Hover))
                        e.Graphics.FillRectangle(brush,Rectangle.Inflate(new Rectangle(Point.Empty,e.Item.Size),-1,0));
                }
            }

            protected override void OnRenderItemCheck(Forms.ToolStripItemImageRenderEventArgs e) {
                float scale=e.Graphics.DpiX/96f;
                var center=GlyphCenter(e,scale);
                var smoothing=e.Graphics.SmoothingMode;
                e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
                using(var pen=new Pen(e.Item.Enabled?palette.Check:palette.Muted,1.5f*scale) {
                    StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round
                }) e.Graphics.DrawLines(pen,new[]{
                    new PointF(center.X-4*scale,center.Y),
                    new PointF(center.X-scale,center.Y+2.5f*scale),
                    new PointF(center.X+4*scale,center.Y-3*scale)
                });
                e.Graphics.SmoothingMode=smoothing;
            }

            protected override void OnRenderItemText(Forms.ToolStripItemTextRenderEventArgs e) {
                // The default renderer replaces the supplied color with system gray for disabled items.
                Forms.TextRenderer.DrawText(e.Graphics,e.Text,e.TextFont,e.TextRectangle,
                    e.Item.Enabled?palette.Text:palette.Muted,e.TextFormat);
            }
        }
    }
}
