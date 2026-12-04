using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Tappo {
    internal sealed class Backdrop {
        internal readonly FrameworkElement Anchor;
        internal readonly BitmapSource Image;
        internal Backdrop(FrameworkElement anchor,BitmapSource image) {Anchor=anchor;Image=image;}
    }

    public sealed class FrostedBorder : Border {
        static readonly DependencyProperty BackdropProperty=DependencyProperty.RegisterAttached("Backdrop",typeof(Backdrop),
            typeof(FrostedBorder),new FrameworkPropertyMetadata(null,FrameworkPropertyMetadataOptions.Inherits,(value,args)=>{
                var border=value as FrostedBorder;
                if(border==null)return;
                if(args.OldValue!=null)border.LayoutUpdated-=border.OnLayoutUpdated;
                if(args.NewValue!=null)border.LayoutUpdated+=border.OnLayoutUpdated;
                border.InvalidateVisual();
            }));
        internal static void SetBackdrop(DependencyObject target,Backdrop value) {target.SetValue(BackdropProperty,value);}
        Rect lastArea=Rect.Empty;

        void OnLayoutUpdated(object sender,EventArgs args) {
            if(Area((Backdrop)GetValue(BackdropProperty))!=lastArea)InvalidateVisual();
        }
        Rect Area(Backdrop backdrop) {
            if(backdrop==null||backdrop.Anchor.RenderSize.Width<=0||backdrop.Anchor.RenderSize.Height<=0)return Rect.Empty;
            var size=backdrop.Anchor.RenderSize;
            var origin=backdrop.Anchor.TranslatePoint(new Point(),this);
            var scale=Math.Max(size.Width/backdrop.Image.PixelWidth,size.Height/backdrop.Image.PixelHeight);
            var width=backdrop.Image.PixelWidth*scale;
            var height=backdrop.Image.PixelHeight*scale;
            return new Rect(origin.X+(size.Width-width)/2,origin.Y+(size.Height-height)/2,width,height);
        }
        protected override void OnRender(DrawingContext drawing) {
            var backdrop=(Backdrop)GetValue(BackdropProperty);
            lastArea=Area(backdrop);
            if(!lastArea.IsEmpty&&ActualWidth>0&&ActualHeight>0) {
                drawing.PushClip(CreateClip());
                drawing.DrawImage(backdrop.Image,lastArea);
                drawing.Pop();
            }
            base.OnRender(drawing);
        }
        Geometry CreateClip() {
            var w=ActualWidth;var h=ActualHeight;var max=Math.Min(w,h)/2;
            var tl=Math.Min(max,CornerRadius.TopLeft);var tr=Math.Min(max,CornerRadius.TopRight);
            var br=Math.Min(max,CornerRadius.BottomRight);var bl=Math.Min(max,CornerRadius.BottomLeft);
            if(tl==tr&&tl==br&&tl==bl)return new RectangleGeometry(new Rect(0,0,w,h),tl,tl);
            var geometry=new StreamGeometry();
            using(var path=geometry.Open()) {
                path.BeginFigure(new Point(tl,0),true,true);
                path.LineTo(new Point(w-tr,0),true,false);Corner(path,new Point(w,tr),tr);
                path.LineTo(new Point(w,h-br),true,false);Corner(path,new Point(w-br,h),br);
                path.LineTo(new Point(bl,h),true,false);Corner(path,new Point(0,h-bl),bl);
                path.LineTo(new Point(0,tl),true,false);Corner(path,new Point(tl,0),tl);
            }
            return geometry;
        }
        static void Corner(StreamGeometryContext path,Point point,double radius) {
            if(radius>0)path.ArcTo(point,new Size(radius,radius),0,false,SweepDirection.Clockwise,true,false);
            else path.LineTo(point,true,false);
        }
    }

    internal sealed class Wallpaper {
        internal readonly BitmapSource Original,Blurred;
        Wallpaper(BitmapSource original,BitmapSource blurred) {Original=original;Blurred=blurred;}
        internal static Wallpaper Read(string path) {
            var original=BackgroundImage.Read(path);
            if(original==null)return null;
            // A reduced raster is computed once per selected file, independently of theme and viewport.
            var scale=Math.Min(1,384.0/Math.Max(original.PixelWidth,original.PixelHeight));
            var small=new TransformedBitmap(original,new ScaleTransform(Math.Max(scale,1.0/original.PixelWidth),
                Math.Max(scale,1.0/original.PixelHeight)));
            var pixels=new FormatConvertedBitmap(small,PixelFormats.Pbgra32,null,0);
            var width=pixels.PixelWidth;var height=pixels.PixelHeight;var stride=width*4;
            var first=new byte[stride*height];var second=new byte[first.Length];
            pixels.CopyPixels(first,stride,0);
            int radius=Math.Max(1,(int)Math.Round(Math.Max(width,height)*0.022));
            for(int pass=0;pass<3;pass++) {
                Blur(first,second,height,width,stride,4,radius);
                Blur(second,first,width,height,4,stride,radius);
            }
            var blurred=BitmapSource.Create(width,height,96,96,PixelFormats.Pbgra32,null,first,stride);
            blurred.Freeze();
            return new Wallpaper(original,blurred);
        }
        static void Blur(byte[] input,byte[] output,int lines,int length,int lineStep,int pixelStep,int radius) {
            int divisor=2*radius+1;
            for(int line=0;line<lines;line++)for(int channel=0;channel<4;channel++) {
                int offset=line*lineStep+channel,sum=0;
                for(int i=-radius;i<=radius;i++)sum+=input[offset+Math.Max(0,Math.Min(length-1,i))*pixelStep];
                for(int i=0;i<length;i++) {
                    output[offset+i*pixelStep]=(byte)(sum/divisor);
                    sum+=input[offset+Math.Min(length-1,i+radius+1)*pixelStep]-input[offset+Math.Max(0,i-radius)*pixelStep];
                }
            }
        }
    }
}
