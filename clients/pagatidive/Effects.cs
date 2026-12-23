using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace PagatiDive {
partial class App {
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hWnd,IntPtr hWndInsertAfter,int X,int Y,int cx,int cy,uint uFlags);
    [DllImport("user32.dll",EntryPoint="GetSystemMetrics")] static extern int EffectGetSystemMetrics(int nIndex);
    [DllImport("user32.dll",EntryPoint="GetWindowRect")] static extern bool EffectGetWindowRect(IntPtr hWnd,out EffectNativeRect rect);
    [DllImport("user32.dll",EntryPoint="IsWindow")] static extern bool EffectIsWindow(IntPtr hWnd);
    [DllImport("user32.dll",EntryPoint="IsWindowVisible")] static extern bool EffectIsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll",EntryPoint="IsIconic")] static extern bool EffectIsIconic(IntPtr hWnd);
    [DllImport("user32.dll",EntryPoint="GetWindowThreadProcessId")] static extern uint EffectGetWindowThreadProcessId(IntPtr hWnd,out uint pid);
    [DllImport("user32.dll",EntryPoint="GetDpiForWindow")] static extern uint EffectGetDpiForWindow(IntPtr hWnd);
    [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint eventMin,uint eventMax,IntPtr hmodWinEventProc,WinEventDelegate lpfnWinEventProc,uint idProcess,uint idThread,uint dwFlags);
    [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hWinEventHook);
    [DllImport("user32.dll",SetLastError=true)] static extern IntPtr SetWindowsHookEx(int idHook,LowLevelMouseProc lpfn,IntPtr hMod,uint dwThreadId);
    [DllImport("user32.dll",SetLastError=true)] static extern bool UnhookWindowsHookEx(IntPtr hhk);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hhk,int nCode,IntPtr wParam,IntPtr lParam);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern IntPtr GetModuleHandle(string lpModuleName);

    [StructLayout(LayoutKind.Sequential)] struct EffectNativeRect { public int Left,Top,Right,Bottom; }
    delegate void WinEventDelegate(IntPtr hWinEventHook,uint eventType,IntPtr hwnd,int idObject,int idChild,uint dwEventThread,uint dwmsEventTime);
    delegate IntPtr LowLevelMouseProc(int nCode,IntPtr wParam,IntPtr lParam);

    static readonly IntPtr HWND_TOPMOST=new IntPtr(-1);
    const uint SWP_NOMOVE=0x0002,SWP_NOSIZE=0x0001,SWP_NOZORDER=0x0004,SWP_NOACTIVATE=0x0010,SWP_FRAMECHANGED=0x0020;
    const uint EVENT_OBJECT_LOCATIONCHANGE=0x800B,WINEVENT_OUTOFCONTEXT=0x0000;
    const int OBJID_WINDOW=0,WH_MOUSE_LL=14,WM_MOUSEWHEEL=0x020A,WM_MOUSEHWHEEL=0x020E;
    const int MaxSimultaneousMarks=8;

    static readonly string[] MarkerColors=new[]{"#FACC15","#22D3EE","#F472B6","#4ADE80","#FB7185"};
    static readonly string[] MarkerNames=new[]{"Yellow","Cyan","Pink","Green","Red"};

    Window glowWindow,rippleWindow,userInkWindow,markerPalette,stepPillWindow;
    Border glowFrame,glowHalo;
    Canvas glowCanvas;
    System.Drawing.Rectangle glowBounds,rippleBounds,artOverlayBounds,userInkBounds;
    double glowDpiX=1.0,glowDpiY=1.0,rippleDpiX=1.0,rippleDpiY=1.0,artDpiX=1.0,artDpiY=1.0,userInkDpiX=1.0,userInkDpiY=1.0;
    Run.WindowRef glowTarget;
    DispatcherTimer rippleClear,glowTracker,targetTracker;
    int rippleId;

    // Auto-clear / re-anchor tracking state
    IntPtr trackedTargetHwnd;
    System.Drawing.Rectangle trackedTargetRect;
    TranslateTransform marksLayerTransform;
    double marksOffsetDipX,marksOffsetDipY;
    int marksShiftPxX,marksShiftPxY;
    IntPtr locEventHook,wheelHook;
    WinEventDelegate locEventCallback;
    LowLevelMouseProc wheelHookCallback;
    volatile bool targetLocationDirty,targetScrolledDirty;

    // Live step progress capsule / pill state
    string stepProgressText="";
    Action stepOnPause,stepOnStop,stepOnUndo;
    TextBlock stepPillLabel;
    Ellipse stepPillDot;
    Button stepPillPauseBtn,stepPillStopBtn,stepPillUndoBtn;
    TextBlock streamStepLabel;
    Ellipse streamStepDot;

    internal IntPtr TrackedTargetHandle { get { return trackedTargetHwnd; } }
    internal System.Drawing.Rectangle TrackedTargetRect { get { return trackedTargetRect; } }
    internal int LastMarkShiftX { get { return marksShiftPxX; } }
    internal int LastMarkShiftY { get { return marksShiftPxY; } }

    // True virtual desktop bounding box in physical pixels (supports negative origins & mixed DPI).
    internal static System.Drawing.Rectangle VirtualDesktopBounds(){
        int vx=EffectGetSystemMetrics(76);
        int vy=EffectGetSystemMetrics(77);
        int vw=EffectGetSystemMetrics(78);
        int vh=EffectGetSystemMetrics(79);
        if(vw>0&&vh>0)return new System.Drawing.Rectangle(vx,vy,vw,vh);
        try{
            var screens=Forms.Screen.AllScreens;
            if(screens!=null&&screens.Length>0){
                var u=screens[0].Bounds;
                for(int i=1;i<screens.Length;i++)u=System.Drawing.Rectangle.Union(u,screens[i].Bounds);
                if(u.Width>0&&u.Height>0)return u;
            }
        }catch(Exception){}
        return new System.Drawing.Rectangle(0,0,Math.Max(1,Run.Width),Math.Max(1,Run.Height));
    }

    internal static Forms.Screen MonitorForPoint(System.Drawing.Point px){
        try{return Forms.Screen.FromPoint(px);}catch(Exception){return Forms.Screen.PrimaryScreen;}
    }

    internal static Forms.Screen MonitorForWindow(Window win){
        try{
            if(win!=null){
                var h=new WindowInteropHelper(win).Handle;
                if(h!=IntPtr.Zero)return Forms.Screen.FromHandle(h);
            }
        }catch(Exception){}
        return Forms.Screen.PrimaryScreen;
    }

    static void GetOverlayDpiScale(Window win,out double dpiX,out double dpiY){
        dpiX=1.0;dpiY=1.0;
        if(win==null)return;
        try{
            var source=PresentationSource.FromVisual(win);
            if(source!=null&&source.CompositionTarget!=null){
                var m=source.CompositionTarget.TransformToDevice;
                if(m.M11>0.2&&m.M22>0.2){dpiX=m.M11;dpiY=m.M22;return;}
            }
        }catch(Exception){}
        try{
            var d=VisualTreeHelper.GetDpi(win);
            if(d.DpiScaleX>0.2&&d.DpiScaleY>0.2){dpiX=d.DpiScaleX;dpiY=d.DpiScaleY;return;}
        }catch(Exception){}
        try{
            var h=new WindowInteropHelper(win).Handle;
            if(h!=IntPtr.Zero){
                uint dpi=EffectGetDpiForWindow(h);
                if(dpi>=48){dpiX=dpi/96.0;dpiY=dpi/96.0;return;}
            }
        }catch(EntryPointNotFoundException){}
        catch(DllNotFoundException){}
        catch(Exception){}
    }

    internal static Point PhysicalToOverlayDip(double px,double py,System.Drawing.Rectangle overlayBounds,double dpiX,double dpiY){
        double sx=dpiX>0.2?dpiX:1.0;
        double sy=dpiY>0.2?dpiY:1.0;
        return new Point((px-overlayBounds.X)/sx,(py-overlayBounds.Y)/sy);
    }

    internal static Rect PhysicalRectToOverlayDip(System.Drawing.Rectangle r,System.Drawing.Rectangle overlayBounds,double dpiX,double dpiY){
        double sx=dpiX>0.2?dpiX:1.0;
        double sy=dpiY>0.2?dpiY:1.0;
        return new Rect((r.Left-overlayBounds.X)/sx,(r.Top-overlayBounds.Y)/sy,r.Width/sx,r.Height/sy);
    }

    // Clamp any card/pill safely inside the monitor's WorkingArea (respecting left/right/top/bottom taskbar).
    internal static Rect ClampRectToMonitor(Rect cardRect,System.Drawing.Rectangle monitorWorkAreaPx,System.Drawing.Rectangle overlayBounds,double dpiX,double dpiY,double marginDip){
        var wa=PhysicalRectToOverlayDip(monitorWorkAreaPx,overlayBounds,dpiX,dpiY);
        double minX=wa.Left+marginDip;
        double minY=wa.Top+marginDip;
        double maxX=Math.Max(minX,wa.Right-cardRect.Width-marginDip);
        double maxY=Math.Max(minY,wa.Bottom-cardRect.Height-marginDip);
        double x=Math.Max(minX,Math.Min(maxX,cardRect.X));
        double y=Math.Max(minY,Math.Min(maxY,cardRect.Y));
        return new Rect(x,y,cardRect.Width,cardRect.Height);
    }

    static System.Drawing.Rectangle FitOverlayToVirtualDesktop(Window win,Canvas canvas,out double dpiX,out double dpiY){
        var vd=VirtualDesktopBounds();
        var h=new WindowInteropHelper(win).Handle;
        if(h!=IntPtr.Zero){
            SetWindowPos(h,HWND_TOPMOST,vd.X,vd.Y,vd.Width,vd.Height,SWP_NOACTIVATE);
        }
        GetOverlayDpiScale(win,out dpiX,out dpiY);
        double dipW=Math.Max(1.0,vd.Width/dpiX);
        double dipH=Math.Max(1.0,vd.Height/dpiY);
        if(Math.Abs(win.Width-dipW)>0.5)win.Width=dipW;
        if(Math.Abs(win.Height-dipH)>0.5)win.Height=dipH;
        if(canvas!=null){
            canvas.Width=dipW;
            canvas.Height=dipH;
        }
        if(h!=IntPtr.Zero){
            EffectNativeRect r;
            if(EffectGetWindowRect(h,out r)){
                if(Math.Abs(r.Left-vd.X)>1||Math.Abs(r.Top-vd.Y)>1||Math.Abs((r.Right-r.Left)-vd.Width)>1||Math.Abs((r.Bottom-r.Top)-vd.Height)>1){
                    SetWindowPos(h,HWND_TOPMOST,vd.X,vd.Y,vd.Width,vd.Height,SWP_NOACTIVATE);
                }
            }
        }
        return vd;
    }

    static Window CreateOverlayWindow(Canvas content){
        var vd=VirtualDesktopBounds();
        var win=new Window{
            Width=Math.Max(1,vd.Width),Height=Math.Max(1,vd.Height),
            Left=vd.X,Top=vd.Y,
            WindowStartupLocation=WindowStartupLocation.Manual,
            ShowActivated=false,AllowsTransparency=true,ShowInTaskbar=false,
            WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,
            Topmost=true,IsHitTestVisible=false,Background=Brushes.Transparent,
            Content=content
        };
        win.SourceInitialized+=(s,e)=>{
            var h=new WindowInteropHelper(win).Handle;
            if(h!=IntPtr.Zero){
                SetWindowLong(h,-20,GetWindowLong(h,-20)|0x08000020|0x00000080);
                SetWindowDisplayAffinity(h,0x11);
            }
        };
        return win;
    }

    void KeepRippleOnTop(){
        if(rippleWindow==null)return;
        var rh=new WindowInteropHelper(rippleWindow).Handle;
        if(rh!=IntPtr.Zero)SetWindowPos(rh,HWND_TOPMOST,0,0,0,0,SWP_NOMOVE|SWP_NOSIZE|SWP_NOACTIVATE);
    }

    static void ApplyGlowRect(Border frame,Border halo,Rect dipRect,double radius,bool clampToCanvas,double cw,double ch){
        double l=dipRect.Left,t=dipRect.Top,w=dipRect.Width,h=dipRect.Height;
        if(clampToCanvas){
            double r=Math.Min(cw,l+w),b=Math.Min(ch,t+h);
            l=Math.Max(0,l);t=Math.Max(0,t);
            w=Math.Max(20,r-l);h=Math.Max(20,b-t);
        }
        frame.Width=w;frame.Height=h;frame.CornerRadius=new CornerRadius(radius);
        halo.Width=w;halo.Height=h;halo.CornerRadius=new CornerRadius(radius+2);
        Canvas.SetLeft(frame,l);Canvas.SetTop(frame,t);
        Canvas.SetLeft(halo,l);Canvas.SetTop(halo,t);
        frame.Visibility=Visibility.Visible;
        halo.Visibility=Visibility.Visible;
    }

    void UpdateGlowBounds(){
        if(glowWindow==null||glowFrame==null||glowHalo==null||glowTarget==null)return;
        try{
            var r=glowTarget.Area();
            var dip=PhysicalRectToOverlayDip(r,glowBounds,glowDpiX,glowDpiY);
            ApplyGlowRect(glowFrame,glowHalo,dip,10,true,glowWindow.Width,glowWindow.Height);
        }catch(Exception){
            glowFrame.Visibility=Visibility.Collapsed;
            glowHalo.Visibility=Visibility.Collapsed;
        }
    }

    // Ambient click-through glow border spanning every connected monitor (or tracking a selected window),
    // excluded from screen capture so the AI never sees its own overlay.
    void ShowGlow(string mode,Run.WindowRef target=null){
        if(testing||closed)return;
        HideGlow();
        string c1=mode=="live"?"#22D3EE":mode=="guide"?"#A78BFA":"#38BDF8";
        string c2=mode=="live"?"#3B82F6":mode=="guide"?"#2DD4BF":"#6366F1";
        string c3=mode=="live"?"#0EA5E9":mode=="guide"?"#818CF8":"#818CF8";
        var grad=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(1,1)};
        grad.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(c1),0));
        grad.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(c2),0.5));
        grad.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(c3),0.82));
        grad.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(c1),1));

        glowCanvas=new Canvas();
        glowTarget=target;
        glowWindow=CreateOverlayWindow(glowCanvas);
        glowWindow.Show();
        glowBounds=FitOverlayToVirtualDesktop(glowWindow,glowCanvas,out glowDpiX,out glowDpiY);

        var animTargets=new List<Tuple<UIElement,UIElement>>();
        if(glowTarget!=null){
            glowFrame=new Border{BorderThickness=new Thickness(3),BorderBrush=grad,CornerRadius=new CornerRadius(10),Background=Brushes.Transparent};
            glowHalo=new Border{BorderThickness=new Thickness(13),BorderBrush=grad,Opacity=0.20,Background=Brushes.Transparent,Effect=new System.Windows.Media.Effects.BlurEffect{Radius=26}};
            glowCanvas.Children.Add(glowHalo);
            glowCanvas.Children.Add(glowFrame);
            UpdateGlowBounds();
            animTargets.Add(Tuple.Create<UIElement,UIElement>(glowFrame,glowHalo));
            if(glowTracker==null){
                glowTracker=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(220)};
                glowTracker.Tick+=(s,e)=>{
                    var vdNow=VirtualDesktopBounds();
                    if(glowWindow!=null&&vdNow!=glowBounds){
                        glowBounds=FitOverlayToVirtualDesktop(glowWindow,glowCanvas,out glowDpiX,out glowDpiY);
                    }
                    UpdateGlowBounds();
                };
            }
            glowTracker.Start();
        }else{
            var screens=Forms.Screen.AllScreens;
            if(screens==null||screens.Length==0){
                var f=new Border{BorderThickness=new Thickness(3),BorderBrush=grad,CornerRadius=new CornerRadius(0),Background=Brushes.Transparent};
                var hl=new Border{BorderThickness=new Thickness(13),BorderBrush=grad,Opacity=0.20,Background=Brushes.Transparent,Effect=new System.Windows.Media.Effects.BlurEffect{Radius=26}};
                ApplyGlowRect(f,hl,new Rect(0,0,glowWindow.Width,glowWindow.Height),0,false,glowWindow.Width,glowWindow.Height);
                glowCanvas.Children.Add(hl);glowCanvas.Children.Add(f);
                glowFrame=f;glowHalo=hl;
                animTargets.Add(Tuple.Create<UIElement,UIElement>(f,hl));
            }else{
                for(int i=0;i<screens.Length;i++){
                    var dip=PhysicalRectToOverlayDip(screens[i].Bounds,glowBounds,glowDpiX,glowDpiY);
                    var f=new Border{BorderThickness=new Thickness(3),BorderBrush=grad,CornerRadius=new CornerRadius(0),Background=Brushes.Transparent};
                    var hl=new Border{BorderThickness=new Thickness(13),BorderBrush=grad,Opacity=0.20,Background=Brushes.Transparent,Effect=new System.Windows.Media.Effects.BlurEffect{Radius=26}};
                    ApplyGlowRect(f,hl,dip,0,false,glowWindow.Width,glowWindow.Height);
                    glowCanvas.Children.Add(hl);glowCanvas.Children.Add(f);
                    if(i==0){glowFrame=f;glowHalo=hl;}
                    animTargets.Add(Tuple.Create<UIElement,UIElement>(f,hl));
                }
            }
        }
        if(SystemParameters.ClientAreaAnimation){
            var pulse=new DoubleAnimation(0.48,0.92,TimeSpan.FromMilliseconds(1450)){
                AutoReverse=true,RepeatBehavior=RepeatBehavior.Forever,
                EasingFunction=new SineEase{EasingMode=EasingMode.EaseInOut}
            };
            var haloPulse=new DoubleAnimation(0.11,0.30,TimeSpan.FromMilliseconds(1450)){
                AutoReverse=true,RepeatBehavior=RepeatBehavior.Forever,
                EasingFunction=new SineEase{EasingMode=EasingMode.EaseInOut}
            };
            foreach(var pair in animTargets){
                pair.Item1.BeginAnimation(UIElement.OpacityProperty,pulse);
                pair.Item2.BeginAnimation(UIElement.OpacityProperty,haloPulse);
            }
        }
    }

    void HideGlow(){
        if(glowTracker!=null)glowTracker.Stop();
        glowTarget=null;glowFrame=null;glowHalo=null;glowCanvas=null;
        if(glowWindow!=null){try{glowWindow.Close();}catch(Exception){}glowWindow=null;}
    }

    static string RippleVerb(Run.Step step,string kind){
        if(kind=="double click"||kind=="right click"||kind=="click")return kind;
        if(kind.StartsWith("scroll"))return "scroll";
        if(kind.Contains("drag")||step.Pair)return "drag";
        return kind==""?"click":kind;
    }

    // Transient glowing click / double click / right click / drag / scroll ripple + monitor-safe pill badge.
    void ShowRipple(Run.Step step,System.Drawing.Point p,System.Drawing.Point? q){
        if(testing||closed||step==null)return;
        int id=++rippleId;
        if(rippleClear!=null)rippleClear.Stop();
        var canvas=new Canvas();
        if(rippleWindow==null){
            rippleWindow=CreateOverlayWindow(canvas);
            rippleWindow.Show();
        }else{
            rippleWindow.Content=canvas;
        }
        rippleBounds=FitOverlayToVirtualDesktop(rippleWindow,canvas,out rippleDpiX,out rippleDpiY);
        var ptDip=PhysicalToOverlayDip(p.X,p.Y,rippleBounds,rippleDpiX,rippleDpiY);
        double x=ptDip.X,y=ptDip.Y;

        string rawKind=(step.Kind??"click").Trim().ToLowerInvariant();
        string verb=RippleVerb(step,rawKind);
        string accentHex=verb=="right click"?"#A78BFA":verb=="double click"?"#818CF8":verb=="scroll"?"#22D3EE":verb=="drag"?"#2DD4BF":"#38BDF8";
        var accentColor=(Color)ColorConverter.ConvertFromString(accentHex);
        var accent=new SolidColorBrush(accentColor);
        var softFill=new SolidColorBrush(Color.FromArgb(34,accentColor.R,accentColor.G,accentColor.B));
        var badgeBorder=new SolidColorBrush(Color.FromArgb(118,accentColor.R,accentColor.G,accentColor.B));

        var outer=new Ellipse{Width=46,Height=46,Stroke=accent,StrokeThickness=2.3,Fill=softFill,RenderTransformOrigin=new Point(0.5,0.5)};
        var outerScale=new ScaleTransform(0.42,0.42);
        outer.RenderTransform=outerScale;
        Canvas.SetLeft(outer,x-23);Canvas.SetTop(outer,y-23);
        canvas.Children.Add(outer);

        var inner=new Ellipse{Width=28,Height=28,Stroke=accent,StrokeThickness=1.6,Opacity=0.78,RenderTransformOrigin=new Point(0.5,0.5)};
        var innerScale=new ScaleTransform(0.55,0.55);
        inner.RenderTransform=innerScale;
        Canvas.SetLeft(inner,x-14);Canvas.SetTop(inner,y-14);
        canvas.Children.Add(inner);

        var core=new Ellipse{
            Width=9,Height=9,Fill=Brushes.White,
            Effect=new System.Windows.Media.Effects.DropShadowEffect{Color=accentColor,BlurRadius=10,ShadowDepth=0,Opacity=0.92}
        };
        Canvas.SetLeft(core,x-4.5);Canvas.SetTop(core,y-4.5);
        canvas.Children.Add(core);

        if(verb=="scroll"){
            bool up=rawKind.Contains("up");
            var chevron=new Polyline{
                Stroke=accent,StrokeThickness=2.4,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,StrokeLineJoin=PenLineJoin.Round
            };
            double cy=up?y-22:y+22;
            double dy=up?5:-5;
            chevron.Points.Add(new Point(x-6,cy+dy));
            chevron.Points.Add(new Point(x,cy));
            chevron.Points.Add(new Point(x+6,cy+dy));
            canvas.Children.Add(chevron);
        }

        if(q.HasValue&&step.Pair){
            var qDip=PhysicalToOverlayDip(q.Value.X,q.Value.Y,rippleBounds,rippleDpiX,rippleDpiY);
            double u=qDip.X,v=qDip.Y;
            var trail=new Line{X1=x,Y1=y,X2=u,Y2=v,Stroke=accent,StrokeThickness=3,StrokeDashArray=new DoubleCollection{4,3},Opacity=0.88,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round};
            canvas.Children.Add(trail);
            var dest=new Ellipse{Width=20,Height=20,Stroke=accent,StrokeThickness=2.5,Fill=softFill};
            Canvas.SetLeft(dest,u-10);Canvas.SetTop(dest,v-10);
            canvas.Children.Add(dest);
            double ang=Math.Atan2(v-y,u-x);
            var head=new Polyline{Stroke=accent,StrokeThickness=2.5,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,StrokeLineJoin=PenLineJoin.Round};
            head.Points.Add(new Point(u-10*Math.Cos(ang-0.55),v-10*Math.Sin(ang-0.55)));
            head.Points.Add(new Point(u,v));
            head.Points.Add(new Point(u-10*Math.Cos(ang+0.55),v-10*Math.Sin(ang+0.55)));
            canvas.Children.Add(head);
        }

        string detailText=!String.IsNullOrWhiteSpace(step.Label)?step.Label.Trim():(verb=="scroll"&&rawKind.Contains("up")?"up":verb=="scroll"&&rawKind.Contains("down")?"down":"");
        string caption=detailText!=""?verb+" · "+detailText:verb;
        var row=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        row.Children.Add(new Ellipse{Width=6,Height=6,Fill=accent,Margin=new Thickness(0,0,6,0),VerticalAlignment=VerticalAlignment.Center});
        row.Children.Add(new TextBlock{Text=caption,Foreground=Brushes.White,FontSize=11.5,FontWeight=FontWeights.SemiBold,TextTrimming=TextTrimming.CharacterEllipsis,MaxWidth=228});
        var pill=new Border{
            Background=ColorOf("#EE0B101B"),BorderBrush=badgeBorder,BorderThickness=new Thickness(1),
            CornerRadius=new CornerRadius(12),Padding=new Thickness(9,4,10,4),Child=row,
            Effect=new System.Windows.Media.Effects.DropShadowEffect{Color=Colors.Black,BlurRadius=12,ShadowDepth=3,Opacity=0.5}
        };
        pill.Measure(new Size(270,40));
        double pw=pill.DesiredSize.Width,ph=pill.DesiredSize.Height;
        var monWaPx=MonitorForPoint(p).WorkingArea;
        var monWa=PhysicalRectToOverlayDip(monWaPx,rippleBounds,rippleDpiX,rippleDpiY);
        double safe=12;
        double px=x+20+pw+safe<=monWa.Right?x+20:x-20-pw;
        double py=y+20+ph+safe<=monWa.Bottom?y+20:y-20-ph;
        var clamped=ClampRectToMonitor(new Rect(px,py,pw,ph),monWaPx,rippleBounds,rippleDpiX,rippleDpiY,safe);
        Canvas.SetLeft(pill,clamped.X);Canvas.SetTop(pill,clamped.Y);
        canvas.Children.Add(pill);

        rippleWindow.Content=canvas;
        KeepRippleOnTop();
        if(SystemParameters.ClientAreaAnimation){
            var ease=new CubicEase{EasingMode=EasingMode.EaseOut};
            outerScale.BeginAnimation(ScaleTransform.ScaleXProperty,new DoubleAnimation(0.42,1.72,TimeSpan.FromMilliseconds(520)){EasingFunction=ease});
            outerScale.BeginAnimation(ScaleTransform.ScaleYProperty,new DoubleAnimation(0.42,1.72,TimeSpan.FromMilliseconds(520)){EasingFunction=ease});
            outer.BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(0.95,0.0,TimeSpan.FromMilliseconds(560)){EasingFunction=ease});
            innerScale.BeginAnimation(ScaleTransform.ScaleXProperty,new DoubleAnimation(0.55,1.28,TimeSpan.FromMilliseconds(420)){BeginTime=TimeSpan.FromMilliseconds(60),EasingFunction=ease});
            innerScale.BeginAnimation(ScaleTransform.ScaleYProperty,new DoubleAnimation(0.55,1.28,TimeSpan.FromMilliseconds(420)){BeginTime=TimeSpan.FromMilliseconds(60),EasingFunction=ease});
            inner.BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(0.85,0.0,TimeSpan.FromMilliseconds(480)){BeginTime=TimeSpan.FromMilliseconds(60),EasingFunction=ease});
            canvas.BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(1.0,0.0,TimeSpan.FromMilliseconds(700)){BeginTime=TimeSpan.FromMilliseconds(180)});
        }
        if(rippleClear==null){
            rippleClear=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(920)};
            rippleClear.Tick+=(s,e)=>{
                if(rippleClear.Tag is int&&(int)rippleClear.Tag!=rippleId)return;
                rippleClear.Stop();
                if(rippleWindow!=null){try{rippleWindow.Close();}catch(Exception){}rippleWindow=null;}
            };
        }
        rippleClear.Tag=id;
        rippleClear.Start();
    }

    void HideRipple(){
        ++rippleId;
        if(rippleClear!=null)rippleClear.Stop();
        if(rippleWindow!=null){try{rippleWindow.Close();}catch(Exception){}rippleWindow=null;}
    }

    // Virtual-desktop-aware multi-mark builder (supports up to 8 simultaneous marks:
    // marker + arrow + box + explain + ink + point + grid) with per-monitor DPI conversion,
    // monitor taskbar-safe explain-card clamping, and card anti-overlap.
    internal Canvas BuildVirtualMarkCanvas(List<Run.Step> marks,System.Drawing.Rectangle overlayBounds,double dpiX,double dpiY,System.Drawing.Rectangle? sourceBounds,out TranslateTransform layerTransform){
        double canvasW=Math.Max(1.0,overlayBounds.Width/(dpiX>0.2?dpiX:1.0));
        double canvasH=Math.Max(1.0,overlayBounds.Height/(dpiY>0.2?dpiY:1.0));
        var root=new Canvas{Width=canvasW,Height=canvasH,IsHitTestVisible=false};
        layerTransform=new TranslateTransform(0,0);
        var layer=new Canvas{Width=canvasW,Height=canvasH,RenderTransform=layerTransform,IsHitTestVisible=false};
        root.Children.Add(layer);
        if(marks==null||marks.Count==0)return root;

        var src=sourceBounds.HasValue&&sourceBounds.Value.Width>0&&sourceBounds.Value.Height>0
            ?sourceBounds.Value
            :new System.Drawing.Rectangle(0,0,Math.Max(1,Run.Width),Math.Max(1,Run.Height));
        var batch=marks.Where(m=>m!=null).Take(MaxSimultaneousMarks).ToList();
        // Draw geometry/highlights first, explain cards on top so cards never obscure target geometry.
        var ordered=batch.Where(m=>m.Kind!="explain").Concat(batch.Where(m=>m.Kind=="explain")).ToList();
        var placedExplainRects=new List<Rect>();

        foreach(var a in ordered){
            var part=BuildSingleVirtualMark(a,overlayBounds,dpiX,dpiY,src,placedExplainRects);
            if(part!=null){
                if(SystemParameters.ClientAreaAnimation){
                    part.BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(0,1,TimeSpan.FromMilliseconds(165)));
                }
                layer.Children.Add(part);
            }
        }
        return root;
    }

    static Canvas BuildSingleVirtualMark(Run.Step a,System.Drawing.Rectangle overlayBounds,double dpiX,double dpiY,System.Drawing.Rectangle src,List<Rect> placedExplainRects){
        double sx=dpiX>0.2?dpiX:1.0;
        double sy=dpiY>0.2?dpiY:1.0;
        double canvasW=Math.Max(1.0,overlayBounds.Width/sx);
        double canvasH=Math.Max(1.0,overlayBounds.Height/sy);
        var zone=new Canvas{Width=canvasW,Height=canvasH,IsHitTestVisible=false};
        var accent=AccentFor(a.ColorName,a.Kind=="marker"||a.Kind=="explain"?"#FACC15":"#38BDF8");
        var glowColor=accent is SolidColorBrush?((SolidColorBrush)accent).Color:(Color)ColorConverter.ConvertFromString("#38BDF8");
        var glow=new System.Windows.Media.Effects.DropShadowEffect{Color=glowColor,BlurRadius=12,ShadowDepth=0,Opacity=0.8};
        Action<UIElement,double,double> put=(element,l,t)=>{Canvas.SetLeft(element,l);Canvas.SetTop(element,t);zone.Children.Add(element);};
        Action<double,double,double,double> line=(x1,y1,x2,y2)=>put(new Line{X1=x1,Y1=y1,X2=x2,Y2=y2,Stroke=accent,StrokeThickness=3.5,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,Effect=glow},0,0);

        Func<double,double,Point> normToDip=(nx,ny)=>{
            double px=src.X+src.Width*nx/1000.0;
            double py=src.Y+src.Height*ny/1000.0;
            return PhysicalToOverlayDip(px,py,overlayBounds,sx,sy);
        };
        Func<Point,System.Drawing.Point> dipToPhys=dip=>new System.Drawing.Point(
            (int)Math.Round(overlayBounds.X+dip.X*sx),
            (int)Math.Round(overlayBounds.Y+dip.Y*sy));

        var pDip=normToDip(a.X,a.Y);
        var qDip=normToDip(a.U,a.V);
        if(a.Exact.HasValue)pDip=PhysicalToOverlayDip(a.Exact.Value.X,a.Exact.Value.Y,overlayBounds,sx,sy);
        if(a.EndPoint.HasValue)qDip=PhysicalToOverlayDip(a.EndPoint.Value.X,a.EndPoint.Value.Y,overlayBounds,sx,sy);
        if(!a.Region.IsEmpty&&(a.Kind=="box"||a.Kind=="marker"||a.Kind=="explain")){
            var rDip=PhysicalRectToOverlayDip(a.Region,overlayBounds,sx,sy);
            pDip=new Point(rDip.Left,rDip.Top);
            qDip=new Point(rDip.Right,rDip.Bottom);
        }
        double x=pDip.X,y=pDip.Y,u=qDip.X,v=qDip.Y;

        Action<string,double,double,bool,System.Drawing.Point> tag=(label,l,t,aboveBox,anchorPx)=>{
            var monWaPx=MonitorForPoint(anchorPx).WorkingArea;
            var monWa=PhysicalRectToOverlayDip(monWaPx,overlayBounds,sx,sy);
            double maxCardH=Math.Max(100,Math.Min(monWa.Height-28,420));
            double maxCardW=Math.Max(140,Math.Min(monWa.Width-28,310));
            var block=new TextBlock{Text=label,Foreground=Brushes.White,FontSize=13,FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap,MaxWidth=maxCardW,MaxHeight=maxCardH-16};
            var frame=new Border{Background=ColorOf("#F00C1322"),CornerRadius=new CornerRadius(12),BorderBrush=accent,BorderThickness=new Thickness(1.2),Padding=new Thickness(11,6,11,6),Child=block,Effect=new System.Windows.Media.Effects.DropShadowEffect{Color=Colors.Black,BlurRadius=12,ShadowDepth=2,Opacity=0.5}};
            frame.Measure(new Size(maxCardW+30,maxCardH));
            double fw=frame.DesiredSize.Width,fh=frame.DesiredSize.Height;
            double topPos=aboveBox?(t-fh-6>=monWa.Top+8?t-fh-6:t+8):t;
            var clamped=ClampRectToMonitor(new Rect(l,topPos,fw,fh),monWaPx,overlayBounds,sx,sy,8);
            put(frame,clamped.X,clamped.Y);
        };

        if(a.Kind=="grid"){
            var srcDip=PhysicalRectToOverlayDip(src,overlayBounds,sx,sy);
            for(int j=1;j<10;j++){
                double l=srcDip.Left+srcDip.Width*j/10.0;
                double t=srcDip.Top+srcDip.Height*j/10.0;
                put(new Rectangle{Width=1,Height=srcDip.Height,Fill=accent,Opacity=.5},l,srcDip.Top);
                put(new Rectangle{Width=srcDip.Width,Height=1,Fill=accent,Opacity=.5},srcDip.Left,t);
                var ap=dipToPhys(new Point(l,srcDip.Top+6));
                tag((j*10)+"%",l,srcDip.Top+6,false,ap);
                var ap2=dipToPhys(new Point(srcDip.Left+6,t));
                tag((j*10)+"%",srcDip.Left+6,t,false,ap2);
            }
            return zone;
        }else if(a.Kind=="marker"){
            if(a.Ink!=null&&a.Ink.Count>=2){
                var hi=new Polyline{Stroke=accent,Opacity=0.52,StrokeThickness=15,StrokeLineJoin=PenLineJoin.Round,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round};
                var core=new Polyline{Stroke=accent,Opacity=0.92,StrokeThickness=3,StrokeLineJoin=PenLineJoin.Round,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round};
                foreach(var pt in a.Ink){
                    var d=normToDip(pt.X,pt.Y);
                    hi.Points.Add(d);core.Points.Add(d);
                }
                put(hi,0,0);put(core,0,0);
            }else{
                double rx=Math.Min(x,u),ry=Math.Min(y,v),rw=Math.Max(14,Math.Abs(u-x)),rh=Math.Max(10,Math.Abs(v-y));
                var fillBrush=new SolidColorBrush(Color.FromArgb(72,glowColor.R,glowColor.G,glowColor.B));
                put(new Rectangle{Width=rw,Height=rh,RadiusX=8,RadiusY=8,Fill=fillBrush,Stroke=accent,StrokeThickness=2.5,Effect=glow},rx,ry);
            }
        }else if(a.Kind=="explain"){
            bool hasBox=a.U>=0&&a.V>=0&&(Math.Abs(u-x)>8||Math.Abs(v-y)>8);
            double leftEdge,rightEdge,anchorY;
            if(hasBox){
                double rx=Math.Min(x,u),ry=Math.Min(y,v),rw=Math.Abs(u-x),rh=Math.Abs(v-y);
                var fillBrush=new SolidColorBrush(Color.FromArgb(46,glowColor.R,glowColor.G,glowColor.B));
                put(new Rectangle{Width=rw,Height=rh,RadiusX=10,RadiusY=10,Fill=fillBrush,Stroke=accent,StrokeThickness=3,Effect=glow},rx,ry);
                leftEdge=rx;rightEdge=rx+rw;anchorY=ry+rh/2;
            }else{
                put(new Ellipse{Width=34,Height=34,Stroke=accent,StrokeThickness=3,Fill=new SolidColorBrush(Color.FromArgb(52,glowColor.R,glowColor.G,glowColor.B)),Effect=glow},x-17,y-17);
                leftEdge=x-17;rightEdge=x+17;anchorY=y;
            }
            if(!String.IsNullOrEmpty(a.Text)){
                var anchorPx=dipToPhys(new Point((leftEdge+rightEdge)/2.0,anchorY));
                var monWaPx=MonitorForPoint(anchorPx).WorkingArea;
                var monWa=PhysicalRectToOverlayDip(monWaPx,overlayBounds,sx,sy);
                double maxCardH=Math.Max(110,Math.Min(monWa.Height-24,480));
                double maxCardW=Math.Max(160,Math.Min(monWa.Width-24,290));
                var cardTxt=new TextBlock{Text=a.Text,Foreground=Brushes.White,FontSize=13,TextWrapping=TextWrapping.Wrap,MaxWidth=maxCardW,LineHeight=18,MaxHeight=maxCardH-36};
                var header=new TextBlock{Text="EXPLANATION",Foreground=accent,FontSize=10,FontWeight=FontWeights.Bold,Margin=new Thickness(0,0,0,3)};
                var body=new StackPanel();body.Children.Add(header);body.Children.Add(cardTxt);
                var card=new Border{
                    Background=ColorOf("#F40C121E"),CornerRadius=new CornerRadius(14),
                    BorderBrush=accent,BorderThickness=new Thickness(1.5),Padding=new Thickness(13,9,13,10),
                    Child=body,Effect=new System.Windows.Media.Effects.DropShadowEffect{Color=Colors.Black,BlurRadius=16,ShadowDepth=3,Opacity=0.6}
                };
                card.Measure(new Size(maxCardW+30,maxCardH));
                double cw=card.DesiredSize.Width,ch=card.DesiredSize.Height;
                double cx=rightEdge+22;
                if(cx+cw>monWa.Right-10)cx=leftEdge-cw-22;
                double cy=anchorY-ch/2.0;
                var cardRect=ClampRectToMonitor(new Rect(cx,cy,cw,ch),monWaPx,overlayBounds,sx,sy,10);
                // Avoid stacking multiple explain cards on top of each other within the same batch.
                if(placedExplainRects!=null){
                    for(int attempt=0;attempt<6;attempt++){
                        bool overlaps=false;
                        foreach(var prev in placedExplainRects){
                            if(cardRect.IntersectsWith(prev)){overlaps=true;break;}
                        }
                        if(!overlaps)break;
                        double nextY=cardRect.Y+cardRect.Height+8;
                        if(nextY+cardRect.Height>monWa.Bottom-10)nextY=Math.Max(monWa.Top+10,cardRect.Y-cardRect.Height-8);
                        cardRect=ClampRectToMonitor(new Rect(cardRect.X,nextY,cw,ch),monWaPx,overlayBounds,sx,sy,10);
                    }
                    placedExplainRects.Add(cardRect);
                }
                if(cardRect.Left>=rightEdge)line(rightEdge,anchorY,cardRect.Left,cardRect.Top+cardRect.Height/2.0);
                else if(cardRect.Right<=leftEdge)line(leftEdge,anchorY,cardRect.Right,cardRect.Top+cardRect.Height/2.0);
                put(card,cardRect.X,cardRect.Y);
            }
            return zone;
        }else if(a.Kind=="box"){
            put(new Rectangle{Width=Math.Abs(u-x),Height=Math.Abs(v-y),RadiusX=10,RadiusY=10,Stroke=accent,StrokeThickness=3.5,Fill=new SolidColorBrush(Color.FromArgb(30,glowColor.R,glowColor.G,glowColor.B)),Effect=glow},Math.Min(x,u),Math.Min(y,v));
        }else if(a.Kind=="arrow"){
            double d=Math.Atan2(v-y,u-x);line(x,y,u,v);
            foreach(double r in new[]{d-.48,d+.48})line(u,v,u-22*Math.Cos(r),v-22*Math.Sin(r));
        }else if(a.Kind=="point"){
            var ring=new Ellipse{Width=52,Height=52,Stroke=accent,StrokeThickness=3.5,Fill=new SolidColorBrush(Color.FromArgb(34,glowColor.R,glowColor.G,glowColor.B)),Effect=glow,RenderTransformOrigin=new Point(0.5,0.5)};
            var sc=new ScaleTransform(1,1);ring.RenderTransform=sc;
            put(ring,x-26,y-26);
            put(new Ellipse{Width=12,Height=12,Fill=Brushes.White,Effect=glow},x-6,y-6);
            if(SystemParameters.ClientAreaAnimation){
                var pulse=new DoubleAnimation(0.92,1.18,TimeSpan.FromMilliseconds(850)){AutoReverse=true,RepeatBehavior=RepeatBehavior.Forever};
                sc.BeginAnimation(ScaleTransform.ScaleXProperty,pulse);
                sc.BeginAnimation(ScaleTransform.ScaleYProperty,pulse);
            }
        }
        if(a.Kind=="ink"&&a.Ink!=null){
            var path=new Polyline{Stroke=accent,StrokeThickness=4,StrokeLineJoin=PenLineJoin.Round,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,Effect=glow};
            foreach(var pt in a.Ink)path.Points.Add(normToDip(pt.X,pt.Y));
            put(path,0,0);
        }
        if(!String.IsNullOrEmpty(a.Text)){
            if(a.Kind=="box"||a.Kind=="marker"){
                double topY=Math.Min(y,v),botY=Math.Max(y,v);
                var ap=dipToPhys(new Point(Math.Min(x,u),topY));
                var monWaPx=MonitorForPoint(ap).WorkingArea;
                var monWa=PhysicalRectToOverlayDip(monWaPx,overlayBounds,sx,sy);
                double maxCardH=Math.Max(100,Math.Min(monWa.Height-28,420));
                double maxCardW=Math.Max(140,Math.Min(monWa.Width-28,310));
                var block=new TextBlock{Text=a.Text,Foreground=Brushes.White,FontSize=13,FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap,MaxWidth=maxCardW,MaxHeight=maxCardH-16};
                var frame=new Border{Background=ColorOf("#F00C1322"),CornerRadius=new CornerRadius(12),BorderBrush=accent,BorderThickness=new Thickness(1.2),Padding=new Thickness(11,6,11,6),Child=block,Effect=new System.Windows.Media.Effects.DropShadowEffect{Color=Colors.Black,BlurRadius=12,ShadowDepth=2,Opacity=0.5}};
                frame.Measure(new Size(maxCardW+30,maxCardH));
                double ty=topY-frame.DesiredSize.Height-6>=monWa.Top+8?topY-frame.DesiredSize.Height-6:botY+8;
                var clamped=ClampRectToMonitor(new Rect(Math.Min(x,u),ty,frame.DesiredSize.Width,frame.DesiredSize.Height),monWaPx,overlayBounds,sx,sy,8);
                put(frame,clamped.X,clamped.Y);
            }else{
                var ap=dipToPhys(new Point(x,y));
                tag(a.Text,x+28,y+24,false,ap);
            }
        }
        return zone;
    }

    internal void DrawMarksVirtual(List<Run.Step> marks){
        DrawMarksVirtual(marks,IntPtr.Zero,null);
    }

    internal void DrawMarksVirtual(List<Run.Step> marks,IntPtr targetHwnd,System.Drawing.Rectangle? sourceBounds){
        StopTargetTracking();
        ClearOverlaysOnly();
        if(marks==null||marks.Count==0)return;
        lastMatches=marks.Where(m=>m!=null&&!m.Region.IsEmpty).ToList();
        var placeholder=new Canvas();
        art=CreateOverlayWindow(placeholder);
        art.Show();
        artOverlayBounds=FitOverlayToVirtualDesktop(art,placeholder,out artDpiX,out artDpiY);
        TranslateTransform layerTransform;
        var canvas=BuildVirtualMarkCanvas(marks,artOverlayBounds,artDpiX,artDpiY,sourceBounds,out layerTransform);
        marksLayerTransform=layerTransform;
        marksOffsetDipX=0;marksOffsetDipY=0;marksShiftPxX=0;marksShiftPxY=0;
        art.Content=canvas;
        KeepRippleOnTop();
        if(w!=null&&!closed)B("Erase").Visibility=Visibility.Visible;
        if(targetHwnd!=IntPtr.Zero&&!Run.Mine(targetHwnd))TrackTargetWindow(targetHwnd);
    }

    // ---- Auto-clear / re-anchor tracker ----
    void OnLocationChangeEvent(IntPtr hook,uint eventType,IntPtr hwnd,int idObject,int idChild,uint threadId,uint timeMs){
        if(idObject!=OBJID_WINDOW||idChild!=0||hwnd!=trackedTargetHwnd||hwnd==IntPtr.Zero)return;
        targetLocationDirty=true;
    }

    IntPtr OnMouseWheelHook(int nCode,IntPtr wParam,IntPtr lParam){
        if(nCode>=0&&trackedTargetHwnd!=IntPtr.Zero){
            int msg=wParam.ToInt32();
            if(msg==WM_MOUSEWHEEL||msg==WM_MOUSEHWHEEL){
                int px=Marshal.ReadInt32(lParam,0);
                int py=Marshal.ReadInt32(lParam,4);
                if(trackedTargetRect.Contains(px,py))targetScrolledDirty=true;
            }
        }
        return CallNextHookEx(wheelHook,nCode,wParam,lParam);
    }

    internal void TrackTargetWindow(IntPtr hwnd){
        StopTargetTracking();
        marksOffsetDipX=0;marksOffsetDipY=0;marksShiftPxX=0;marksShiftPxY=0;
        if(hwnd==IntPtr.Zero||Run.Mine(hwnd))return;
        EffectNativeRect r;
        if(!EffectIsWindow(hwnd)||!EffectGetWindowRect(hwnd,out r))return;
        var rect=System.Drawing.Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom);
        if(rect.Width<16||rect.Height<16)return;
        trackedTargetHwnd=hwnd;
        trackedTargetRect=rect;
        if(testing||closed)return;

        uint pid;
        uint tid=EffectGetWindowThreadProcessId(hwnd,out pid);
        if(locEventCallback==null)locEventCallback=new WinEventDelegate(OnLocationChangeEvent);
        try{
            locEventHook=SetWinEventHook(EVENT_OBJECT_LOCATIONCHANGE,EVENT_OBJECT_LOCATIONCHANGE,IntPtr.Zero,locEventCallback,pid,tid,WINEVENT_OUTOFCONTEXT);
        }catch(Exception){locEventHook=IntPtr.Zero;}

        if(wheelHookCallback==null)wheelHookCallback=new LowLevelMouseProc(OnMouseWheelHook);
        try{
            using(var proc=System.Diagnostics.Process.GetCurrentProcess())
            using(var mod=proc.MainModule){
                wheelHook=SetWindowsHookEx(WH_MOUSE_LL,wheelHookCallback,GetModuleHandle(mod!=null?mod.ModuleName:null),0);
            }
        }catch(Exception){wheelHook=IntPtr.Zero;}

        if(targetTracker==null){
            targetTracker=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(180)};
            targetTracker.Tick+=(s,e)=>PollTrackedTarget();
        }
        targetTracker.Start();
    }

    internal void StopTargetTracking(){
        if(targetTracker!=null)targetTracker.Stop();
        if(locEventHook!=IntPtr.Zero){try{UnhookWinEvent(locEventHook);}catch(Exception){}locEventHook=IntPtr.Zero;}
        if(wheelHook!=IntPtr.Zero){try{UnhookWindowsHookEx(wheelHook);}catch(Exception){}wheelHook=IntPtr.Zero;}
        trackedTargetHwnd=IntPtr.Zero;
        trackedTargetRect=System.Drawing.Rectangle.Empty;
        marksLayerTransform=null;
        targetLocationDirty=false;
        targetScrolledDirty=false;
    }

    // Returns true if marks were cleared, false if kept or smoothly shifted.
    internal bool ClearMarksIfTargetChanged(IntPtr fg,System.Drawing.Rectangle currentRect){
        if(trackedTargetHwnd==IntPtr.Zero)return false;
        if(fg==IntPtr.Zero||(fg!=trackedTargetHwnd&&!Run.Mine(fg))){
            StopTargetTracking();
            if(art!=null)ClearOverlaysOnly();
            return true;
        }
        if(currentRect.IsEmpty||currentRect.Width<16||currentRect.Height<16){
            StopTargetTracking();
            if(art!=null)ClearOverlaysOnly();
            return true;
        }
        int dw=Math.Abs(currentRect.Width-trackedTargetRect.Width);
        int dh=Math.Abs(currentRect.Height-trackedTargetRect.Height);
        if(dw>4||dh>4){
            StopTargetTracking();
            if(art!=null)ClearOverlaysOnly();
            return true;
        }
        int dx=currentRect.Left-trackedTargetRect.Left;
        int dy=currentRect.Top-trackedTargetRect.Top;
        if(Math.Abs(dx)>4||Math.Abs(dy)>4){
            double sx=artDpiX>0.2?artDpiX:1.0;
            double sy=artDpiY>0.2?artDpiY:1.0;
            marksShiftPxX+=dx;
            marksShiftPxY+=dy;
            marksOffsetDipX+=dx/sx;
            marksOffsetDipY+=dy/sy;
            trackedTargetRect=currentRect;
            if(marksLayerTransform!=null){
                marksLayerTransform.X=marksOffsetDipX;
                marksLayerTransform.Y=marksOffsetDipY;
            }
            if(lastMatches!=null){
                foreach(var m in lastMatches){
                    if(!m.Region.IsEmpty){
                        var mr=m.Region;
                        mr.Offset(dx,dy);
                        m.Region=mr;
                    }
                    if(m.Exact.HasValue){
                        var ep=m.Exact.Value;
                        m.Exact=new System.Drawing.Point(ep.X+dx,ep.Y+dy);
                    }
                    if(m.EndPoint.HasValue){
                        var qp=m.EndPoint.Value;
                        m.EndPoint=new System.Drawing.Point(qp.X+dx,qp.Y+dy);
                    }
                }
            }
        }
        return false;
    }

    void PollTrackedTarget(){
        if(closed||art==null||trackedTargetHwnd==IntPtr.Zero){StopTargetTracking();return;}
        if(targetScrolledDirty){
            targetScrolledDirty=false;
            StopTargetTracking();
            ClearOverlaysOnly();
            return;
        }
        if(!EffectIsWindow(trackedTargetHwnd)||!EffectIsWindowVisible(trackedTargetHwnd)||EffectIsIconic(trackedTargetHwnd)){
            StopTargetTracking();
            ClearOverlaysOnly();
            return;
        }
        var fg=Run.GetForegroundWindow();
        if(!targetLocationDirty&&locEventHook!=IntPtr.Zero){
            if(fg==IntPtr.Zero||(fg!=trackedTargetHwnd&&!Run.Mine(fg))){
                ClearMarksIfTargetChanged(fg,System.Drawing.Rectangle.Empty);
            }
            return;
        }
        targetLocationDirty=false;
        EffectNativeRect r;
        var rect=EffectGetWindowRect(trackedTargetHwnd,out r)?System.Drawing.Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom):System.Drawing.Rectangle.Empty;
        ClearMarksIfTargetChanged(fg,rect);
    }

    // ---- Step progress pill / live action capsule ----
    internal void SetStepProgress(string text){
        SetStepProgress(text,stepOnPause,stepOnStop,stepOnUndo);
    }

    internal void SetStepProgress(string text,Action onPause,Action onStop,Action onUndo){
        stepProgressText=text??"";
        stepOnPause=onPause;
        stepOnStop=onStop;
        stepOnUndo=onUndo;

        if(inPulse&&w!=null&&!closed){
            var sub=T("CapSub");
            if(sub!=null&&stepProgressText!="")sub.Text=stepProgressText;
        }
        if(streamStepLabel!=null){
            streamStepLabel.Text=stepProgressText;
            streamStepLabel.Visibility=stepProgressText!=""?Visibility.Visible:Visibility.Collapsed;
            if(streamStepDot!=null)streamStepDot.Visibility=stepStepVisibility(stepProgressText);
            if(stepPillWindow!=null){try{stepPillWindow.Close();}catch(Exception){}stepPillWindow=null;}
            return;
        }
        if(String.IsNullOrWhiteSpace(stepProgressText)||testing||closed){
            HideStepProgress();
            return;
        }
        EnsureStepPillWindow();
        if(stepPillLabel!=null)stepPillLabel.Text=stepProgressText;
        if(stepPillPauseBtn!=null)stepPillPauseBtn.Visibility=stepOnPause!=null?Visibility.Visible:Visibility.Collapsed;
        if(stepPillUndoBtn!=null)stepPillUndoBtn.Visibility=stepOnUndo!=null?Visibility.Visible:Visibility.Collapsed;
        if(stepPillStopBtn!=null)stepPillStopBtn.Visibility=stepOnStop!=null?Visibility.Visible:Visibility.Collapsed;
        PositionStepPillWindow();
    }

    static Visibility stepStepVisibility(string text){
        return String.IsNullOrWhiteSpace(text)?Visibility.Collapsed:Visibility.Visible;
    }

    void EnsureStepPillWindow(){
        if(stepPillWindow!=null)return;
        var row=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        stepPillDot=new Ellipse{
            Width=8,Height=8,Fill=ColorOf("#38BDF8"),Margin=new Thickness(2,0,8,0),VerticalAlignment=VerticalAlignment.Center,
            Effect=new System.Windows.Media.Effects.DropShadowEffect{Color=(Color)ColorConverter.ConvertFromString("#38BDF8"),BlurRadius=8,ShadowDepth=0,Opacity=0.85}
        };
        row.Children.Add(stepPillDot);
        stepPillLabel=new TextBlock{
            Foreground=Brushes.White,FontSize=12,FontWeight=FontWeights.SemiBold,
            MaxWidth=320,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center,
            Margin=new Thickness(0,0,8,0)
        };
        row.Children.Add(stepPillLabel);

        stepPillPauseBtn=new Button{
            Content="Pause",Focusable=false,Padding=new Thickness(9,4,9,4),FontSize=11,
            Background=ColorOf("#1E2434"),Foreground=ColorOf("#E2E8F0"),Margin=new Thickness(3,0,0,0)
        };
        stepPillPauseBtn.Click+=(s,e)=>{if(stepOnPause!=null)stepOnPause();};
        row.Children.Add(stepPillPauseBtn);

        stepPillUndoBtn=new Button{
            Content="Undo",Focusable=false,Padding=new Thickness(9,4,9,4),FontSize=11,
            Background=ColorOf("#1E2434"),Foreground=ColorOf("#CBE7FF"),Margin=new Thickness(4,0,0,0)
        };
        stepPillUndoBtn.Click+=(s,e)=>{if(stepOnUndo!=null)stepOnUndo();};
        row.Children.Add(stepPillUndoBtn);

        stepPillStopBtn=new Button{
            Content="Stop",Focusable=false,Padding=new Thickness(9,4,9,4),FontSize=11,
            Background=ColorOf("#E11D48"),Foreground=Brushes.White,Margin=new Thickness(4,0,0,0)
        };
        stepPillStopBtn.Click+=(s,e)=>{if(stepOnStop!=null)stepOnStop();};
        row.Children.Add(stepPillStopBtn);

        var shell=new Border{
            Background=ColorOf("#F40B0F18"),BorderBrush=ColorOf("#4838BDF8"),BorderThickness=new Thickness(1),
            CornerRadius=new CornerRadius(20),Padding=new Thickness(10,5,10,5),Child=row,
            Effect=new System.Windows.Media.Effects.DropShadowEffect{Color=Colors.Black,BlurRadius=16,ShadowDepth=4,Opacity=0.52}
        };
        shell.MouseLeftButtonDown+=(s,e)=>{if(!e.Handled&&stepPillWindow!=null)try{stepPillWindow.DragMove();}catch(Exception){}};
        stepPillWindow=new Window{
            Title="PagatiDive progress",ShowActivated=false,ShowInTaskbar=false,
            WindowStyle=WindowStyle.None,AllowsTransparency=true,ResizeMode=ResizeMode.NoResize,
            Topmost=true,SizeToContent=SizeToContent.WidthAndHeight,Background=Brushes.Transparent,
            Content=shell
        };
        if(w!=null)stepPillWindow.Resources=w.Resources;
        stepPillWindow.SourceInitialized+=(s,e)=>{
            var h=new WindowInteropHelper(stepPillWindow).Handle;
            if(h!=IntPtr.Zero){
                SetWindowLong(h,-20,GetWindowLong(h,-20)|0x08000000|0x00000080);
                SetWindowDisplayAffinity(h,0x11);
            }
        };
        stepPillWindow.Show();
        if(SystemParameters.ClientAreaAnimation){
            var pulse=new DoubleAnimation(0.45,1.0,TimeSpan.FromMilliseconds(950)){
                AutoReverse=true,RepeatBehavior=RepeatBehavior.Forever
            };
            stepPillDot.BeginAnimation(UIElement.OpacityProperty,pulse);
        }
    }

    void PositionStepPillWindow(){
        if(stepPillWindow==null)return;
        stepPillWindow.UpdateLayout();
        var mon=MonitorForWindow(w);
        double dx,dy;
        GetOverlayDpiScale(stepPillWindow,out dx,out dy);
        var waPx=mon.WorkingArea;
        double waL=waPx.Left/dx,waT=waPx.Top/dy,waW=waPx.Width/dx,waH=waPx.Height/dy;
        double pw=stepPillWindow.ActualWidth,ph=stepPillWindow.ActualHeight;
        stepPillWindow.Left=Math.Max(waL+8,Math.Min(waL+waW-pw-8,waL+(waW-pw)/2.0));
        stepPillWindow.Top=Math.Max(waT+6,Math.Min(waT+waH-ph-8,waT+8));
    }

    void HideStepProgress(){
        stepProgressText="";
        stepPillLabel=null;stepPillDot=null;
        stepPillPauseBtn=null;stepPillStopBtn=null;stepPillUndoBtn=null;
        if(stepPillWindow!=null){
            var p=stepPillWindow;
            stepPillWindow=null;
            try{p.Close();}catch(Exception){}
        }
    }

    // ---- Freehand user marker layer (multi-monitor virtual desktop) ----
    bool penMode;
    bool markerVisibleToAi=true;
    string activeMarkerColor="#FACC15";
    double markerPaletteLeft=double.NaN,markerPaletteTop=double.NaN;
    Polyline activeStroke;
    Canvas userInkCanvas;
    readonly List<Polyline> userStrokes=new List<Polyline>();
    Border[] markerDotRings;
    Button markerUndoBtn,markerEyeBtn;
    Action<bool> syncPenButton;

    void SyncPenUI(bool on){
        if(w!=null&&!closed){
            var btn=Find<Button>("PenBtn");
            if(btn!=null){
                btn.Content=on?"Done pen":"Marker";
                btn.Background=ColorOf(on?"#A16207":"#1E2230");
                btn.Foreground=ColorOf(on?"#FEF9C3":"#EDF1F7");
            }
        }
        if(syncPenButton!=null)syncPenButton(on);
    }

    void ApplyFrameStyle(IntPtr h,int exStyle){
        if(h==IntPtr.Zero)return;
        SetWindowLong(h,-20,exStyle);
        SetWindowPos(h,IntPtr.Zero,0,0,0,0,SWP_NOMOVE|SWP_NOSIZE|SWP_NOZORDER|SWP_NOACTIVATE|SWP_FRAMECHANGED);
    }

    void ApplyUserInkCaptureAffinity(){
        if(userInkWindow==null)return;
        var h=new WindowInteropHelper(userInkWindow).Handle;
        if(h!=IntPtr.Zero)SetWindowDisplayAffinity(h,markerVisibleToAi?0x00u:0x11u);
    }

    void SyncMarkerDotRings(){
        if(markerDotRings==null)return;
        for(int i=0;i<markerDotRings.Length&&i<MarkerColors.Length;i++){
            bool active=String.Equals(MarkerColors[i],activeMarkerColor,StringComparison.OrdinalIgnoreCase);
            markerDotRings[i].BorderBrush=active?Brushes.White:ColorOf("#20FFFFFF");
            markerDotRings[i].Background=active?ColorOf("#24FFFFFF"):Brushes.Transparent;
        }
    }

    void SyncMarkerPaletteState(){
        if(markerUndoBtn!=null){
            markerUndoBtn.IsEnabled=userStrokes.Count>0;
            markerUndoBtn.ToolTip=userStrokes.Count>0?"Undo last stroke ("+userStrokes.Count+")":"No strokes to undo";
        }
        if(markerEyeBtn!=null){
            var row=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
            row.Children.Add(new TextBlock{
                FontFamily=new FontFamily("Segoe MDL2 Assets"),
                Text=markerVisibleToAi?"\uE7B3":"\uED1A",
                FontSize=12,Margin=new Thickness(0,0,5,0),VerticalAlignment=VerticalAlignment.Center
            });
            row.Children.Add(new TextBlock{
                Text=markerVisibleToAi?"AI sees":"Hidden",
                FontSize=11.5,VerticalAlignment=VerticalAlignment.Center
            });
            markerEyeBtn.Content=row;
            markerEyeBtn.Background=ColorOf(markerVisibleToAi?"#173248":"#1E2230");
            markerEyeBtn.Foreground=ColorOf(markerVisibleToAi?"#7DD3FC":"#94A3B8");
            markerEyeBtn.ToolTip=markerVisibleToAi
                ?"ON: Gemini Live & AI vision can see your marker strokes. Click to hide from capture."
                :"OFF: Hidden from AI vision & screen capture. Click to show drawings to AI.";
        }
    }

    void ClampMarkerPalette(){
        if(markerPalette==null||!markerPalette.IsVisible)return;
        markerPalette.UpdateLayout();
        double dx,dy;
        GetOverlayDpiScale(markerPalette,out dx,out dy);
        double pw=markerPalette.ActualWidth,ph=markerPalette.ActualHeight;
        Forms.Screen mon;
        if(!double.IsNaN(markerPaletteLeft)&&!double.IsNaN(markerPaletteTop)){
            var centerPx=new System.Drawing.Point((int)Math.Round((markerPaletteLeft+pw/2.0)*dx),(int)Math.Round((markerPaletteTop+ph/2.0)*dy));
            mon=MonitorForPoint(centerPx);
        }else{
            mon=MonitorForWindow(w);
        }
        var waPx=mon.WorkingArea;
        double waL=waPx.Left/dx,waT=waPx.Top/dy,waR=waPx.Right/dx,waB=waPx.Bottom/dy;
        double left=double.IsNaN(markerPaletteLeft)?waL+(waR-waL-pw)/2.0:markerPaletteLeft;
        double top=double.IsNaN(markerPaletteTop)?waB-ph-26:markerPaletteTop;
        markerPalette.Left=Math.Max(waL+8,Math.Min(Math.Max(waL+8,waR-pw-8),left));
        markerPalette.Top=Math.Max(waT+8,Math.Min(Math.Max(waT+8,waB-ph-8),top));
    }

    void UndoUserStroke(){
        if(userStrokes.Count==0)return;
        int idx=userStrokes.Count-1;
        var last=userStrokes[idx];
        userStrokes.RemoveAt(idx);
        if(userInkCanvas!=null)userInkCanvas.Children.Remove(last);
        if(activeStroke==last)activeStroke=null;
        SyncMarkerPaletteState();
        if(w!=null&&!closed)B("Erase").Visibility=(art!=null||userStrokes.Count>0||penMode)?Visibility.Visible:Visibility.Collapsed;
    }

    void HideMarkerPalette(){
        markerDotRings=null;
        markerUndoBtn=null;
        markerEyeBtn=null;
        if(markerPalette!=null){
            var p=markerPalette;
            markerPalette=null;
            try{p.Close();}catch(Exception){}
        }
    }

    void ShowMarkerPalette(){
        if(testing||closed)return;
        if(markerPalette!=null){
            SyncMarkerDotRings();
            SyncMarkerPaletteState();
            ClampMarkerPalette();
            var existing=new WindowInteropHelper(markerPalette).Handle;
            if(existing!=IntPtr.Zero)SetWindowPos(existing,HWND_TOPMOST,0,0,0,0,SWP_NOMOVE|SWP_NOSIZE|SWP_NOACTIVATE);
            return;
        }
        var row=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};

        var grip=new TextBlock{
            Text="\u22EE\u22EE",Foreground=ColorOf("#64748B"),FontSize=12.5,FontWeight=FontWeights.Bold,
            VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(2,0,8,0),Cursor=Cursors.SizeAll,
            ToolTip="Drag marker palette"
        };
        row.Children.Add(grip);

        markerDotRings=new Border[MarkerColors.Length];
        for(int i=0;i<MarkerColors.Length;i++){
            string hex=MarkerColors[i];
            string name=MarkerNames[i];
            var col=(Color)ColorConverter.ConvertFromString(hex);
            var dot=new Ellipse{
                Width=15,Height=15,Fill=new SolidColorBrush(col),
                Effect=new System.Windows.Media.Effects.DropShadowEffect{Color=col,BlurRadius=9,ShadowDepth=0,Opacity=0.82}
            };
            var ring=new Border{
                Width=26,Height=26,CornerRadius=new CornerRadius(13),BorderThickness=new Thickness(2),
                Margin=new Thickness(2,0,2,0),Cursor=Cursors.Hand,Background=Brushes.Transparent,
                Child=dot,ToolTip=name+" marker"
            };
            int captured=i;
            ring.MouseEnter+=(s,e)=>{
                if(!String.Equals(MarkerColors[captured],activeMarkerColor,StringComparison.OrdinalIgnoreCase))
                    ring.BorderBrush=ColorOf("#88FFFFFF");
            };
            ring.MouseLeave+=(s,e)=>SyncMarkerDotRings();
            ring.MouseLeftButtonDown+=(s,e)=>{
                e.Handled=true;
                activeMarkerColor=hex;
                SyncMarkerDotRings();
            };
            markerDotRings[i]=ring;
            row.Children.Add(ring);
        }

        row.Children.Add(new Border{Width=1,Height=20,Background=ColorOf("#28FFFFFF"),Margin=new Thickness(9,0,6,0),VerticalAlignment=VerticalAlignment.Center});

        markerUndoBtn=new Button{
            Content="Undo",Focusable=false,Padding=new Thickness(10,5,10,5),FontSize=11.5,
            Background=ColorOf("#1E2434"),Foreground=ColorOf("#E2E8F0"),Margin=new Thickness(3,0,0,0)
        };
        markerUndoBtn.Click+=(s,e)=>UndoUserStroke();
        row.Children.Add(markerUndoBtn);

        var clearBtn=new Button{
            Content="Clear",Focusable=false,Padding=new Thickness(10,5,10,5),FontSize=11.5,
            Background=ColorOf("#1E2434"),Foreground=ColorOf("#FDA4AF"),Margin=new Thickness(4,0,0,0),
            ToolTip="Clear all marker strokes"
        };
        clearBtn.Click+=(s,e)=>ClearUserInk();
        row.Children.Add(clearBtn);

        markerEyeBtn=new Button{
            Focusable=false,Padding=new Thickness(10,5,10,5),FontSize=11.5,Margin=new Thickness(4,0,0,0)
        };
        markerEyeBtn.Click+=(s,e)=>{
            markerVisibleToAi=!markerVisibleToAi;
            ApplyUserInkCaptureAffinity();
            SyncMarkerPaletteState();
        };
        row.Children.Add(markerEyeBtn);

        var askBtn=new Button{
            Content="Ask AI",Focusable=false,Padding=new Thickness(11,5,11,5),FontSize=11.5,
            Background=ColorOf("#1D4ED8"),Foreground=Brushes.White,Margin=new Thickness(6,0,0,0),
            ToolTip="Show your marker circles to AI and ask about them"
        };
        askBtn.Click+=(s,e)=>{
            markerVisibleToAi=true;
            ApplyUserInkCaptureAffinity();
            if(penMode)ToggleMarkerPen();
            string q="Explain what I marked with the marker and draw clear notes beside it.";
            if(current!=null&&current.IsLive&&current.Sharing){
                current.Incoming.Enqueue(q);
            }else if(current==null){
                if(String.IsNullOrWhiteSpace(prompt.Text))prompt.Text=q;
                RestoreMain();
                prompt.SelectAll();
            }
        };
        row.Children.Add(askBtn);

        var doneBtn=new Button{
            Content="Done",Focusable=false,Padding=new Thickness(12,5,12,5),FontSize=11.5,
            Background=ColorOf("#38BDF8"),Foreground=ColorOf("#06121E"),Margin=new Thickness(6,0,0,0),
            ToolTip="Finish drawing and keep marks visible"
        };
        doneBtn.Click+=(s,e)=>{if(penMode)ToggleMarkerPen();};
        row.Children.Add(doneBtn);

        var shell=new Border{
            Background=ColorOf("#F40B0F18"),BorderBrush=ColorOf("#4438BDF8"),BorderThickness=new Thickness(1),
            CornerRadius=new CornerRadius(22),Padding=new Thickness(10,7,10,7),Child=row,
            Effect=new System.Windows.Media.Effects.DropShadowEffect{Color=Colors.Black,BlurRadius=18,ShadowDepth=5,Opacity=0.58}
        };
        shell.MouseLeftButtonDown+=(s,e)=>{
            if(e.Handled||markerPalette==null||e.ButtonState!=MouseButtonState.Pressed)return;
            try{
                markerPalette.DragMove();
                markerPaletteLeft=markerPalette.Left;
                markerPaletteTop=markerPalette.Top;
                ClampMarkerPalette();
            }catch(Exception){}
        };

        markerPalette=new Window{
            Title="Marker palette",ShowActivated=false,ShowInTaskbar=false,
            WindowStyle=WindowStyle.None,AllowsTransparency=true,ResizeMode=ResizeMode.NoResize,
            Topmost=true,SizeToContent=SizeToContent.WidthAndHeight,Background=Brushes.Transparent,
            Content=shell
        };
        if(w!=null)markerPalette.Resources=w.Resources;
        markerPalette.SourceInitialized+=(s,e)=>{
            var h=new WindowInteropHelper(markerPalette).Handle;
            if(h!=IntPtr.Zero){
                SetWindowLong(h,-20,GetWindowLong(h,-20)|0x08000000|0x00000080);
                SetWindowDisplayAffinity(h,0x11);
            }
        };
        markerPalette.Loaded+=(s,e)=>{
            ClampMarkerPalette();
            var h=new WindowInteropHelper(markerPalette).Handle;
            if(h!=IntPtr.Zero)SetWindowPos(h,HWND_TOPMOST,0,0,0,0,SWP_NOMOVE|SWP_NOSIZE|SWP_NOACTIVATE);
        };
        SyncMarkerDotRings();
        SyncMarkerPaletteState();
        markerPalette.Show();
        if(!testing)Appear(shell);
    }

    void DetachPenHandlers(){
        if(userInkCanvas==null)return;
        userInkCanvas.MouseLeftButtonDown-=PenDown;
        userInkCanvas.MouseMove-=PenMove;
        userInkCanvas.MouseLeftButtonUp-=PenUp;
        if(userInkCanvas.IsMouseCaptured)userInkCanvas.ReleaseMouseCapture();
        activeStroke=null;
    }

    void ClearUserInk(){
        penMode=false;
        DetachPenHandlers();
        HideMarkerPalette();
        userStrokes.Clear();
        userInkCanvas=null;
        if(userInkWindow!=null){try{userInkWindow.Close();}catch(Exception){}userInkWindow=null;}
        if(w!=null&&!closed)B("Erase").Visibility=art!=null?Visibility.Visible:Visibility.Collapsed;
        SyncPenUI(false);
    }

    // Separate dedicated window/layer spanning every connected monitor for user freehand marker strokes
    // so AI DrawMany/DrawMarksVirtual/Follow never erase them.
    bool ToggleMarkerPen(){
        if(penMode){
            penMode=false;
            DetachPenHandlers();
            HideMarkerPalette();
            if(userInkCanvas!=null)userInkCanvas.Background=Brushes.Transparent;
            if(userInkWindow!=null){
                userInkWindow.IsHitTestVisible=false;
                userInkWindow.Cursor=Cursors.Arrow;
                userInkWindow.Background=Brushes.Transparent;
                var h=new WindowInteropHelper(userInkWindow).Handle;
                ApplyFrameStyle(h,GetWindowLong(h,-20)|0x08000020|0x00000080);
                ApplyUserInkCaptureAffinity();
            }
            SyncPenUI(false);
            return false;
        }
        penMode=true;
        var vd=VirtualDesktopBounds();
        if(userInkWindow==null){
            userInkCanvas=new Canvas{Background=ColorOf("#01000000")};
            userInkWindow=new Window{
                Width=Math.Max(1,vd.Width),Height=Math.Max(1,vd.Height),Left=vd.X,Top=vd.Y,
                WindowStartupLocation=WindowStartupLocation.Manual,
                ShowActivated=false,AllowsTransparency=true,ShowInTaskbar=false,
                WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,
                Topmost=true,IsHitTestVisible=true,Background=ColorOf("#01000000"),
                Content=userInkCanvas,Cursor=Cursors.Pen
            };
            userInkWindow.SourceInitialized+=(s,e)=>{
                var h=new WindowInteropHelper(userInkWindow).Handle;
                if(h!=IntPtr.Zero){
                    ApplyFrameStyle(h,GetWindowLong(h,-20)|0x08000000|0x00000080);
                    ApplyUserInkCaptureAffinity();
                }
            };
            userInkWindow.Show();
            userInkBounds=FitOverlayToVirtualDesktop(userInkWindow,userInkCanvas,out userInkDpiX,out userInkDpiY);
            ApplyUserInkCaptureAffinity();
        }else{
            if(userInkCanvas!=null)userInkCanvas.Background=ColorOf("#01000000");
            userInkWindow.Background=ColorOf("#01000000");
            userInkWindow.IsHitTestVisible=true;
            userInkWindow.Cursor=Cursors.Pen;
            var h=new WindowInteropHelper(userInkWindow).Handle;
            ApplyFrameStyle(h,(GetWindowLong(h,-20)&~0x20)|0x08000000|0x00000080);
            userInkBounds=FitOverlayToVirtualDesktop(userInkWindow,userInkCanvas,out userInkDpiX,out userInkDpiY);
            ApplyUserInkCaptureAffinity();
        }
        if(userInkCanvas!=null){
            userInkCanvas.MouseLeftButtonDown-=PenDown;userInkCanvas.MouseLeftButtonDown+=PenDown;
            userInkCanvas.MouseMove-=PenMove;userInkCanvas.MouseMove+=PenMove;
            userInkCanvas.MouseLeftButtonUp-=PenUp;userInkCanvas.MouseLeftButtonUp+=PenUp;
        }
        if(w!=null&&!closed)B("Erase").Visibility=Visibility.Visible;
        ShowMarkerPalette();
        SyncPenUI(true);
        return true;
    }

    void PenDown(object s,MouseButtonEventArgs e){
        if(!penMode||userInkCanvas==null)return;
        var pt=e.GetPosition(userInkCanvas);
        activeStroke=new Polyline{
            Stroke=ColorOf(activeMarkerColor),Opacity=0.64,StrokeThickness=11,
            StrokeLineJoin=PenLineJoin.Round,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round
        };
        activeStroke.Points.Add(pt);
        userInkCanvas.Children.Add(activeStroke);
        userStrokes.Add(activeStroke);
        userInkCanvas.CaptureMouse();
        SyncMarkerPaletteState();
    }

    void PenMove(object s,MouseEventArgs e){
        if(!penMode||activeStroke==null||userInkCanvas==null||e.LeftButton!=MouseButtonState.Pressed)return;
        activeStroke.Points.Add(e.GetPosition(userInkCanvas));
    }

    void PenUp(object s,MouseButtonEventArgs e){
        if(activeStroke!=null&&activeStroke.Points.Count==1){
            var pt=activeStroke.Points[0];
            activeStroke.Points.Add(new Point(pt.X+0.5,pt.Y+0.5));
        }
        activeStroke=null;
        if(userInkCanvas!=null&&userInkCanvas.IsMouseCaptured)userInkCanvas.ReleaseMouseCapture();
        SyncMarkerPaletteState();
    }

    void HideAllEffects(){
        StopTargetTracking();
        HideStepProgress();
        ClearUserInk();
        HideGlow();
        HideRipple();
    }
}
}
