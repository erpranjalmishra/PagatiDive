using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Controls;
using System.Windows.Shapes;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using System.Diagnostics;

namespace PagatiDive {
partial class App {
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h,int id,uint mod,uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h,int id);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int k);
    [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr h,uint flags);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h,int index);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h,int index,int flags);
    IntPtr handle,previous;
    Window art;
    TextBlock live;
    DispatcherTimer monitor;
    bool compact,steer,dictate,esc;
    string inlineRedirect;
    DateTime lastEsc=DateTime.MinValue;
    readonly List<string> memory=new List<string>();
    string lastRequest="",recipient="";
    string Identity {get{return selected.Id+"|"+selected.ModelId+"|"+selected.Url;}}
    string Instructions {get{return Find<TextBox>("Rules").Text.Trim();}}
    bool Remember {get{return Find<CheckBox>("Remember").IsChecked==true;}}
    string History {get{return Remember&&recipient==Identity?String.Join("\n",memory.ToArray()):"";}}
    void Forget(){
        memory.Clear();lastRequest="";recipient="";
        sessionMemory.Clear();
        if(!testing)sessionMemory.Save();
    }
    void RememberStep(string task,string result,bool partial=false){
        if(!Remember||testing)return;
        string cleanTask=StripRedirectPrefix(task);
        string cleanResult=SessionMemory.Redact(result??"");
        if(partial&&!cleanResult.StartsWith("(Stopped/partial)",StringComparison.Ordinal))
            cleanResult="(Stopped/partial) "+cleanResult;
        sessionMemory.AddTurn(cleanTask,cleanResult);
        sessionMemory.Save();
        if(local)return;
        if(recipient!=Identity){memory.Clear();recipient=Identity;}
        memory.Add("Request: "+cleanTask.Substring(0,Math.Min(cleanTask.Length,850))+"\nResult: "+cleanResult.Substring(0,Math.Min(900,cleanResult.Length)));
        if(memory.Count>8)memory.RemoveAt(0);
    }
    internal static Rect MonitorBoundsDip(Run.MonitorInfoEx mon){
        double scale=mon.DpiScale>0?mon.DpiScale:1.0;
        return new Rect(mon.Bounds.X/scale,mon.Bounds.Y/scale,mon.Bounds.Width/scale,mon.Bounds.Height/scale);
    }
    internal static Rect MonitorWorkAreaDip(Run.MonitorInfoEx mon){
        double scale=mon.DpiScale>0?mon.DpiScale:1.0;
        return new Rect(mon.WorkArea.X/scale,mon.WorkArea.Y/scale,mon.WorkArea.Width/scale,mon.WorkArea.Height/scale);
    }
    internal Run.MonitorInfoEx ActiveMonitor(){
        if(Run.ActiveMonitorIndex>=0)return Run.TargetMonitorInfo();
        if(w!=null){
            try{
                var h=new WindowInteropHelper(w).Handle;
                if(h!=IntPtr.Zero)return Run.MonitorForWindow(h);
            }catch(Exception){}
        }
        return Run.TargetMonitorInfo();
    }
    internal Rect ActiveWorkAreaDip(Window anchor=null){
        Run.MonitorInfoEx mon;
        if(anchor!=null){
            try{
                var h=new WindowInteropHelper(anchor).Handle;
                mon=h!=IntPtr.Zero?Run.MonitorForWindow(h):ActiveMonitor();
            }catch(Exception){mon=ActiveMonitor();}
        }else mon=ActiveMonitor();
        return MonitorWorkAreaDip(mon);
    }
    void PositionWindowOnMonitor(Window win,Run.MonitorInfoEx mon,double dipLeft,double dipTop){
        if(win==null)return;
        double scale=mon.DpiScale>0?mon.DpiScale:1.0;
        win.Left=dipLeft;
        win.Top=dipTop;
        if(!mon.IsPrimary){
            try{
                var h=new WindowInteropHelper(win).Handle;
                if(h!=IntPtr.Zero){
                    int px=(int)Math.Round(dipLeft*scale);
                    int py=(int)Math.Round(dipTop*scale);
                    SetWindowPos(h,HWND_TOPMOST,px,py,0,0,SWP_NOSIZE|SWP_NOACTIVATE);
                }
            }catch(Exception){}
        }
    }
    void Settings(bool show){
        bool wasVisible=Find<UIElement>("Options").IsVisible;
        Find<FrameworkElement>("Primary").Visibility=show?Visibility.Collapsed:Visibility.Visible;
        Find<FrameworkElement>("Options").Visibility=show?Visibility.Visible:Visibility.Collapsed;
        if(show){w.Top=ActiveWorkAreaDip(w).Top+8;Apps();}
        else if(wasVisible)SaveConfig();
        Fit();
    }
    void Fit(){
        if(!w.IsLoaded)return;
        w.UpdateLayout();
        var area=ActiveWorkAreaDip(w);
        w.Top=Math.Max(area.Top,Math.Min(w.Top,area.Bottom-w.ActualHeight));
        w.Left=Math.Max(area.Left,Math.Min(w.Left,area.Right-w.ActualWidth));
    }
    void BindShortcut(){
        if(testing||handle==IntPtr.Zero)return;
        UnregisterHotKey(handle,72);
        int k=Find<ComboBox>("Shortcut").SelectedIndex;
        bool ok=k==3||RegisterHotKey(handle,72,k==0?0x4006u:0x4003u,k==2?0x44u:0x20u);
        T("KeyInfo").Text=ok?(k==3?"Hotkey disabled. Use the taskbar.":"Press the shortcut during a task to stop and redirect it."):"Shortcut in use. Select another or use the taskbar.";
    }
    IntPtr Hotkey(IntPtr h,int msg,IntPtr wp,IntPtr lp,ref bool used){
        if(msg==0x312&&wp.ToInt32()==72){
            used=true;
            if(current!=null){Steer(false);return IntPtr.Zero;}
            if(!w.IsEnabled||checking)return IntPtr.Zero;
            if(w.IsActive)w.WindowState=WindowState.Minimized;
            else {RestoreMain();ShowIntro();}
        }
        return IntPtr.Zero;
    }
    void UpdateCompactButton(){
        var btn=B("Compact");
        if(btn==null)return;
        string label=compact?"Expanded view":"Compact view";
        btn.Content=compact?"\uE70D":"\uE70E";
        btn.ToolTip=label;
        UiA11y.NameControl(btn,label);
    }
    void ToggleCompact(){
        compact=!compact;
        Find<FrameworkElement>("Extras").Visibility=compact?Visibility.Collapsed:Visibility.Visible;
        if(!capturing)Find<FrameworkElement>("Welcome").Visibility=!compact&&!Find<FrameworkElement>("Report").IsVisible?Visibility.Visible:Visibility.Collapsed;
        UpdateCompactButton();
        Settings(false);
        SaveConfig();
    }
    void Attach(){
        var area=ActiveWorkAreaDip(w);
        SetupPulse();
        w.Left=area.Left+(area.Width-w.Width)/2;w.Top=area.Top+12;
        Find<FrameworkElement>("Drag").MouseLeftButtonDown+=(s,e)=>{if(!e.Handled){w.DragMove();Fit();}};
        w.SizeChanged+=(s,e)=>{if(w.WindowState==WindowState.Normal)Fit();};
        B("Min").Click+=(s,e)=>w.WindowState=WindowState.Minimized;
        B("Quit").Click+=(s,e)=>{
            if(!testing&&tray!=null&&(Keyboard.Modifiers&ModifierKeys.Shift)==0){SaveConfig();w.Hide();}
            else{reallyQuit=true;w.Close();}
        };
        B("Settings").Click+=(s,e)=>Settings(!Find<UIElement>("Options").IsVisible);
        B("Choose").Click+=(s,e)=>{Settings(true);engine.Focus();engine.IsDropDownOpen=true;};
        B("Back").Click+=(s,e)=>Settings(false);
        B("Done").Click+=(s,e)=>Settings(false);
        B("Erase").Click+=(s,e)=>ClearArt();
        B("Compact").Click+=(s,e)=>ToggleCompact();
        var speed=Find<ComboBox>("Speed");speed.ItemsSource=new[]{"Deliberate","Balanced","Fast"};speed.SelectedIndex=2;
        speed.SelectionChanged+=(s,e)=>SaveConfig();
        var keys=Find<ComboBox>("Shortcut");keys.ItemsSource=new[]{"Ctrl + Shift + Space","Ctrl + Alt + Space","Ctrl + Alt + D","Disabled"};keys.SelectedIndex=0;
        keys.SelectionChanged+=(s,e)=>{BindShortcut();SaveConfig();};
        Find<CheckBox>("Remember").Checked+=(s,e)=>SaveConfig();
        Find<CheckBox>("Remember").Unchecked+=(s,e)=>{if(!loadingConfig){Forget();SaveConfig();}};
        w.SourceInitialized+=(s,e)=>{
            handle=new WindowInteropHelper(w).Handle;
            if(!testing){HwndSource.FromHwnd(handle).AddHook(Hotkey);BindShortcut();}
        };
        monitor=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(35)};
        monitor.Tick+=(s,e)=>{
            var h=Run.GetForegroundWindow();
            if(current==null&&h!=IntPtr.Zero&&!Run.Mine(h))previous=h;
            bool down=GetAsyncKeyState(27)<0;
            if(down&&!esc){
                var now=DateTime.UtcNow;
                if((now-lastEsc).TotalSeconds<1){
                    if(current!=null){current.Stop();}
                    ClearArt();
                }
                lastEsc=now;
            }
            esc=down;
        };
        if(!testing)monitor.Start();
        w.Closed+=(s,e)=>{monitor.Stop();if(!testing)UnregisterHotKey(handle,72);ClearArt();};
    }
    void Steer(bool voice){
        if(current==null||checking)return;
        if(current.IsLive){current.Stop();return;}
        steer=true;dictate=voice;current.Stop();
    }
    static Brush ColorOf(string value){return (Brush)new BrushConverter().ConvertFrom(value);}
    void RedirectDialog(){
        if(current==null||checking)return;
        var r=current;
        bool wasPaused=r.paused;
        if(!wasPaused)r.paused=true;
        if(live!=null)live.Text="Paused for redirect…";
        var row=new DockPanel();
        var field=new TextBox{Style=(Style)w.Resources["Field"],MinWidth=300,MaxLength=3500,FontSize=13.5,VerticalContentAlignment=VerticalAlignment.Center};
        UiA11y.NameControl(field,"Redirect instructions","Enter updated instructions to redirect the active task and press Enter.");
        var send=new Button{Content="Send  ↑",Margin=new Thickness(7,0,0,0),Padding=new Thickness(13,6,13,6),FontSize=12.5,Background=ColorOf("#38BDF8"),Foreground=ColorOf("#06121E"),IsDefault=true};
        var cancel=new Button{Content="Cancel",Margin=new Thickness(6,0,0,0),Padding=new Thickness(12,6,12,6),FontSize=12.5,IsCancel=true};
        DockPanel.SetDock(cancel,Dock.Right);row.Children.Add(cancel);
        DockPanel.SetDock(send,Dock.Right);row.Children.Add(send);
        row.Children.Add(field);
        var dlgBorder=new Border{
            Background=ColorOf("#F50D121D"),BorderBrush=ColorOf("#5438BDF8"),BorderThickness=new Thickness(1),
            Padding=new Thickness(12),CornerRadius=new CornerRadius(20),Child=row,
            Effect=new System.Windows.Media.Effects.DropShadowEffect{Color=Colors.Black,BlurRadius=20,ShadowDepth=6,Opacity=0.58}
        };
        var dlg=new Window{Title="Redirect PagatiDive",Topmost=true,Resources=w.Resources,Owner=null,
            WindowStyle=WindowStyle.None,AllowsTransparency=true,Background=Brushes.Transparent,
            ResizeMode=ResizeMode.NoResize,SizeToContent=SizeToContent.WidthAndHeight,
            WindowStartupLocation=WindowStartupLocation.Manual,
            Content=dlgBorder};
        dlg.SourceInitialized+=(s,e)=>SetWindowDisplayAffinity(new WindowInteropHelper(dlg).Handle,0x11);
        dlg.Loaded+=(s,e)=>{
            var wa=ActiveWorkAreaDip(badge??w);
            double desiredTop=badge!=null?badge.Top+badge.ActualHeight+8:wa.Top+72;
            dlg.Left=Math.Max(wa.Left+8,Math.Min(wa.Right-dlg.ActualWidth-8,wa.Left+(wa.Width-dlg.ActualWidth)/2));
            dlg.Top=Math.Max(wa.Top+6,Math.Min(wa.Bottom-dlg.ActualHeight-8,desiredTop));
            field.Focus();
        };
        send.Click+=(s,e)=>dlg.DialogResult=true;
        bool submitted=false;
        try{
            if(dlg.ShowDialog()==true&&field.Text.Trim()!=""&&current==r&&!r.stopped){
                submitted=true;
                inlineRedirect=field.Text.Trim();
                Steer(false);
            }
        }finally{
            if(!submitted&&current==r&&!r.stopped&&!wasPaused){
                r.paused=false;
                if(live!=null)live.Text="Resuming…";
            }
        }
    }
    void Mini(string label){
        var p=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        string o1=label=="Guide"?"#A78BFA":"#38BDF8";
        string o2=label=="Guide"?"#2DD4BF":"#6366F1";
        string rim=label=="Guide"?"#48A78BFA":"#4038BDF8";
        var orb=new System.Windows.Shapes.Ellipse{Width=18,Height=18,Margin=new Thickness(6,0,8,0),VerticalAlignment=VerticalAlignment.Center};
        var og=new RadialGradientBrush{GradientOrigin=new Point(0.32,0.28),Center=new Point(0.46,0.46),RadiusX=0.62,RadiusY=0.62};
        og.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#F0F9FF"),0));
        og.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(o1),0.44));
        og.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(o2),1));
        orb.Fill=og;
        orb.Effect=new System.Windows.Media.Effects.DropShadowEffect{Color=(Color)ColorConverter.ConvertFromString(o1),BlurRadius=8,ShadowDepth=0,Opacity=0.78};
        p.Children.Add(orb);
        live=new TextBlock{Text=label,Foreground=Brushes.White,FontSize=12.5,FontWeight=FontWeights.SemiBold,MaxWidth=220,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,12,0)};
        p.Children.Add(live);
        var shell=new Border{
            Background=ColorOf("#F40B0F18"),BorderBrush=ColorOf(rim),BorderThickness=new Thickness(1),
            CornerRadius=new CornerRadius(22),Padding=new Thickness(8,6,8,6),Child=p,
            Effect=new System.Windows.Media.Effects.DropShadowEffect{Color=Colors.Black,BlurRadius=16,ShadowDepth=4,Opacity=0.5}
        };
        badge=new Window{Title="PagatiDive active",ShowActivated=false,ShowInTaskbar=false,WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,Topmost=true,SizeToContent=SizeToContent.WidthAndHeight,Background=Brushes.Transparent,AllowsTransparency=true,Content=shell,Top=10,Left=20};
        badge.Resources=w.Resources;
        orb.MouseLeftButtonDown+=(s,e)=>{if(badge!=null)badge.DragMove();};
        live.MouseLeftButtonDown+=(s,e)=>{if(badge!=null)badge.DragMove();};
        if(label=="Drive"){
            var pause=new Button{Content="Pause",Focusable=false,Padding=new Thickness(10,5,10,5),FontSize=12,Background=ColorOf("#1E2434")};
            pause.Click+=(s,e)=>{
                if(current==null)return;current.paused=!current.paused;
                pause.Content=current.paused?"Resume":"Pause";
                live.Text=current.paused?"Paused":"Resuming…";
            };
            p.Children.Add(pause);
        }
        foreach(string c in new[]{"Edit","Speak","Stop"}){
            var b=new Button{Content=c,Focusable=false,Padding=new Thickness(10,5,10,5),FontSize=12,
                Background=ColorOf(c=="Stop"?"#E11D48":"#1E2434"),
                Foreground=Brushes.White,Margin=new Thickness(4,0,0,0)};
            b.Click+=(s,e)=>{
                if(current==null)return;
                if(c=="Stop")current.Stop();
                else if(c=="Edit")RedirectDialog();
                else Steer(true);
            };
            p.Children.Add(b);
        }
        badge.SourceInitialized+=(s,e)=>{
            var h=new WindowInteropHelper(badge).Handle;
            SetWindowLong(h,-20,GetWindowLong(h,-20)|0x08000000|0x00000080);
            SetWindowDisplayAffinity(h,0x11);
        };
        badge.Closing+=(s,e)=>{if(current!=null)current.Stop();};
        badge.Show();
        badge.UpdateLayout();
        Run.MonitorInfoEx mon=Run.ActiveMonitorIndex>=0?Run.TargetMonitorInfo():(previous!=IntPtr.Zero&&!Run.Mine(previous)?Run.MonitorForWindow(previous):Run.TargetMonitorInfo());
        Rect wa=MonitorWorkAreaDip(mon);
        double left=wa.Left+(wa.Width-badge.ActualWidth)/2.0;
        double top=wa.Top+10;
        PositionWindowOnMonitor(badge,mon,Math.Max(wa.Left+4,Math.Min(wa.Right-badge.ActualWidth-4,left)),Math.Max(wa.Top+4,top));
        if(!testing)Appear(shell);
    }
    void UncoverPoint(System.Drawing.Point p){
        if(badge==null||!badge.IsVisible)return;
        if(Run.RectOf(new WindowInteropHelper(badge).Handle).Contains(p)){
            var mon=Run.MonitorAtPoint(p);
            var wa=MonitorWorkAreaDip(mon);
            int midY=mon.Bounds.Top+mon.Bounds.Height/2;
            double targetTop=p.Y<midY?Math.Max(wa.Top+4,wa.Bottom-badge.ActualHeight-8):wa.Top+8;
            double targetLeft=Math.Max(wa.Left+4,Math.Min(wa.Right-badge.ActualWidth-4,badge.Left));
            PositionWindowOnMonitor(badge,mon,targetLeft,targetTop);
            badge.UpdateLayout();
        }
    }
    void UpdateLive(string s){
        if(live==null||badge==null)return;
        live.Text=s;
        var pause=((StackPanel)((Border)badge.Content).Child).Children.OfType<Button>().FirstOrDefault(b=>b.Content.ToString()=="Pause"||b.Content.ToString()=="Resume");
        if(pause!=null&&current!=null)pause.Content=current.paused?"Resume":"Pause";
    }
    void ClearOverlaysOnly(){
        tracking++;lastMatches=null;
        if(art!=null){try{art.Close();}catch(Exception){}art=null;}
        if(w!=null&&!closed)B("Erase").Visibility=(userInkWindow!=null&&(penMode||userStrokes.Count>0))?Visibility.Visible:Visibility.Collapsed;
    }
    void ClearArt(){
        ClearOverlaysOnly();
        ClearUserInk();
        if(w!=null&&!closed)B("Erase").Visibility=Visibility.Collapsed;
    }
    bool HandleMark(string t){
        if(Mode=="background"||scope.SelectedItem is Run.WindowRef)return false;
        var a=Run.Direct(t);
        if(a==null||!(a.Visual||a.Kind=="grid"||a.Kind=="clear"))return false;
        Draw(a);prompt.Clear();Report("On screen",a.Kind=="clear"?"Annotations cleared.":"Use Clear marks or press Esc twice to dismiss.");return true;
    }
    void Draw(Run.Step a){
        if(a.Kind=="clear"){ClearArt();return;}DrawMany(new List<Run.Step>{a});
    }
    void DrawMany(List<Run.Step> marks){
        ClearOverlaysOnly();
        if(marks.Count==0)return;
        lastMatches=marks.Where(m=>!m.Region.IsEmpty).ToList();
        Run.MonitorInfoEx mon=Run.TargetMonitorInfo();
        var anchored=marks.FirstOrDefault(m=>!m.Region.IsEmpty||m.Exact.HasValue);
        if(anchored!=null){
            var pt=anchored.Exact.HasValue?anchored.Exact.Value:Run.Center(anchored.Region);
            mon=Run.MonitorAtPoint(pt);
        }
        Rect monDip=MonitorBoundsDip(mon);
        double width=Math.Max(100,monDip.Width),height=Math.Max(100,monDip.Height);
        var canvas=new Canvas{Width=width,Height=height};
        foreach(var mark in marks){
            var layer=Art(mark,width,height,mon.Bounds,mon.WorkArea);canvas.Children.Add(layer);
            if(SystemParameters.ClientAreaAnimation)layer.BeginAnimation(UIElement.OpacityProperty,new System.Windows.Media.Animation.DoubleAnimation(0,1,TimeSpan.FromMilliseconds(165)));
        }
        art=new Window{Width=width,Height=height,Top=monDip.Top,Left=monDip.Left,ShowActivated=false,AllowsTransparency=true,ShowInTaskbar=false,WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,Topmost=true,IsHitTestVisible=false,Background=Brushes.Transparent,Content=canvas};
        art.SourceInitialized+=(s,e)=>{
            var h=new WindowInteropHelper(art).Handle;
            if(h!=IntPtr.Zero){
                SetWindowLong(h,-20,GetWindowLong(h,-20)|0x08000020|0x00000080);
                SetWindowDisplayAffinity(h,0x11);
            }
        };
        art.Show();
        var artHandle=new WindowInteropHelper(art).Handle;
        if(mon.IsPrimary&&mon.Bounds.X==0&&mon.Bounds.Y==0)Run.FitArt(artHandle);
        else SetWindowPos(artHandle,HWND_TOPMOST,mon.Bounds.X,mon.Bounds.Y,mon.Bounds.Width,mon.Bounds.Height,SWP_NOACTIVATE);
        B("Erase").Visibility=Visibility.Visible;
    }
    static Brush AccentFor(string colorName,string fallback){
        switch((colorName??"").Trim().ToLowerInvariant()){
            case "yellow":case "marker":case "gold":return ColorOf("#FACC15");
            case "pink":case "magenta":return ColorOf("#F472B6");
            case "green":case "lime":return ColorOf("#4ADE80");
            case "red":case "rose":return ColorOf("#FB7185");
            case "orange":case "amber":return ColorOf("#FB923C");
            case "purple":case "violet":return ColorOf("#A78BFA");
            case "cyan":case "aqua":return ColorOf("#22D3EE");
            case "blue":return ColorOf("#38BDF8");
            default:return ColorOf(fallback);
        }
    }
    static Canvas Art(Run.Step a,double width,double height){
        return Art(a,width,height,Run.ScreenBounds,Run.ScreenBounds);
    }
    static Canvas Art(Run.Step a,double width,double height,System.Drawing.Rectangle monitorBounds,System.Drawing.Rectangle monitorWorkArea){
        var zone=new Canvas{Width=width,Height=height};
        var accent=AccentFor(a.ColorName,a.Kind=="marker"||a.Kind=="explain"?"#FACC15":"#38BDF8");
        var glowColor=accent is SolidColorBrush?((SolidColorBrush)accent).Color:(Color)ColorConverter.ConvertFromString("#38BDF8");
        var glow=new System.Windows.Media.Effects.DropShadowEffect{Color=glowColor,BlurRadius=12,ShadowDepth=0,Opacity=0.8};
        double bw=Math.Max(1.0,monitorBounds.Width),bh=Math.Max(1.0,monitorBounds.Height);
        double sx=width/bw,sy=height/bh;
        double waLeft=Math.Max(0,(monitorWorkArea.Left-monitorBounds.Left)*sx);
        double waTop=Math.Max(0,(monitorWorkArea.Top-monitorBounds.Top)*sy);
        double waRight=monitorWorkArea.Width>0?Math.Min(width,(monitorWorkArea.Right-monitorBounds.Left)*sx):width;
        double waBottom=monitorWorkArea.Height>0?Math.Min(height,(monitorWorkArea.Bottom-monitorBounds.Top)*sy):height;
        Action<UIElement,double,double> put=(element,l,t)=>{Canvas.SetLeft(element,l);Canvas.SetTop(element,t);zone.Children.Add(element);};
        Action<string,double,double,bool> tag=(label,l,t,aboveBox)=>{
            double maxCardH=Math.Max(120,Math.Min(Math.Max(120,waBottom-waTop-24),420));
            var block=new TextBlock{Text=label,Foreground=Brushes.White,FontSize=13,FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap,MaxWidth=310,MaxHeight=maxCardH-16};
            var frame=new Border{Background=ColorOf("#F00C1322"),CornerRadius=new CornerRadius(12),BorderBrush=accent,BorderThickness=new Thickness(1.2),Padding=new Thickness(11,6,11,6),Child=block,Effect=new System.Windows.Media.Effects.DropShadowEffect{Color=Colors.Black,BlurRadius=12,ShadowDepth=2,Opacity=0.5}};
            frame.Measure(new Size(340,maxCardH));
            double topPos=aboveBox?(t>frame.DesiredSize.Height+10?t-frame.DesiredSize.Height-6:t+8):t;
            put(frame,Math.Max(waLeft+6,Math.Min(waRight-frame.DesiredSize.Width-6,l)),Math.Max(waTop+6,Math.Min(waBottom-frame.DesiredSize.Height-6,topPos)));
        };
        Action<double,double,double,double> line=(x1,y1,x2,y2)=>put(new Line{X1=x1,Y1=y1,X2=x2,Y2=y2,Stroke=accent,StrokeThickness=3.5,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,Effect=glow},0,0);
        double x=width*a.X/1000,y=height*a.Y/1000,u=width*a.U/1000,v=height*a.V/1000;
        if(a.Exact.HasValue){x=(a.Exact.Value.X-monitorBounds.X)*sx;y=(a.Exact.Value.Y-monitorBounds.Y)*sy;}
        if(a.EndPoint.HasValue){u=(a.EndPoint.Value.X-monitorBounds.X)*sx;v=(a.EndPoint.Value.Y-monitorBounds.Y)*sy;}
        if(!a.Region.IsEmpty&&(a.Kind=="box"||a.Kind=="marker"||a.Kind=="explain")){
            x=(a.Region.Left-monitorBounds.X)*sx;y=(a.Region.Top-monitorBounds.Y)*sy;u=(a.Region.Right-monitorBounds.X)*sx;v=(a.Region.Bottom-monitorBounds.Y)*sy;
        }
        if(a.Kind=="grid"){
            for(int j=1;j<10;j++){
                double l=width*j/10,t=height*j/10;
                put(new Rectangle{Width=1,Height=height,Fill=accent,Opacity=.5},l,0);
                put(new Rectangle{Width=width,Height=1,Fill=accent,Opacity=.5},0,t);
                tag((j*10)+"%",l,0,false);tag((j*10)+"%",0,t,false);
            }
        }else if(a.Kind=="marker"){
            if(a.Ink!=null&&a.Ink.Count>=2){
                var hi=new Polyline{Stroke=accent,Opacity=0.52,StrokeThickness=15,StrokeLineJoin=PenLineJoin.Round,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round};
                foreach(var pt in a.Ink)hi.Points.Add(new Point(pt.X*width/1000,pt.Y*height/1000));
                put(hi,0,0);
                var core=new Polyline{Stroke=accent,Opacity=0.92,StrokeThickness=3,StrokeLineJoin=PenLineJoin.Round,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round};
                foreach(var pt in a.Ink)core.Points.Add(new Point(pt.X*width/1000,pt.Y*height/1000));
                put(core,0,0);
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
            if(a.Text!=""){
                double maxCardH=Math.Max(120,Math.Min(height-24,480));
                var cardTxt=new TextBlock{Text=a.Text,Foreground=Brushes.White,FontSize=13,TextWrapping=TextWrapping.Wrap,MaxWidth=290,LineHeight=18,MaxHeight=maxCardH-36};
                var header=new TextBlock{Text="EXPLANATION",Foreground=accent,FontSize=10,FontWeight=FontWeights.Bold,Margin=new Thickness(0,0,0,3)};
                var body=new StackPanel();body.Children.Add(header);body.Children.Add(cardTxt);
                var card=new Border{
                    Background=ColorOf("#F40C121E"),CornerRadius=new CornerRadius(14),
                    BorderBrush=accent,BorderThickness=new Thickness(1.5),Padding=new Thickness(13,9,13,10),
                    Child=body,Effect=new System.Windows.Media.Effects.DropShadowEffect{Color=Colors.Black,BlurRadius=16,ShadowDepth=3,Opacity=0.6}
                };
                card.Measure(new Size(320,maxCardH));
                double cw=card.DesiredSize.Width,ch=card.DesiredSize.Height;
                double cx=rightEdge+22;
                if(cx+cw>waRight-10)cx=Math.Max(waLeft+10,leftEdge-cw-22);
                double cy=Math.Max(waTop+10,Math.Min(waBottom-ch-10,anchorY-ch/2));
                if(cx>=rightEdge)line(rightEdge,anchorY,cx,cy+ch/2);
                else if(cx+cw<=leftEdge)line(leftEdge,anchorY,cx+cw,cy+ch/2);
                put(card,cx,cy);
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
                var pulse=new System.Windows.Media.Animation.DoubleAnimation(0.92,1.18,TimeSpan.FromMilliseconds(850)){AutoReverse=true,RepeatBehavior=System.Windows.Media.Animation.RepeatBehavior.Forever};
                sc.BeginAnimation(ScaleTransform.ScaleXProperty,pulse);
                sc.BeginAnimation(ScaleTransform.ScaleYProperty,pulse);
            }
        }
        if(a.Kind=="ink"&&a.Ink!=null){
            var path=new Polyline{Stroke=accent,StrokeThickness=4,StrokeLineJoin=PenLineJoin.Round,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,Effect=glow};
            foreach(var pt in a.Ink)path.Points.Add(new Point(pt.X*width/1000,pt.Y*height/1000));
            put(path,0,0);
        }
        if(a.Text!=""){
            if(a.Kind=="box"||a.Kind=="marker"){
                double topY=Math.Min(y,v);
                double botY=Math.Max(y,v);
                double maxCardH=Math.Max(120,Math.Min(height-28,420));
                var block=new TextBlock{Text=a.Text,Foreground=Brushes.White,FontSize=13,FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap,MaxWidth=310,MaxHeight=maxCardH-16};
                var frame=new Border{Background=ColorOf("#F00C1322"),CornerRadius=new CornerRadius(12),BorderBrush=accent,BorderThickness=new Thickness(1.2),Padding=new Thickness(11,6,11,6),Child=block,Effect=new System.Windows.Media.Effects.DropShadowEffect{Color=Colors.Black,BlurRadius=12,ShadowDepth=2,Opacity=0.5}};
                frame.Measure(new Size(340,maxCardH));
                double ty=topY>frame.DesiredSize.Height+10?topY-frame.DesiredSize.Height-6:botY+8;
                put(frame,Math.Max(waLeft+6,Math.Min(waRight-frame.DesiredSize.Width-6,Math.Min(x,u))),Math.Max(waTop+6,Math.Min(waBottom-frame.DesiredSize.Height-6,ty)));
            }else{
                tag(a.Text,x+28,y+24,false);
            }
        }
        return zone;
    }
}
}
