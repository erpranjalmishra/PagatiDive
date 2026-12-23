using System;
using System.Diagnostics;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace PagatiDive {
partial class App {
    DispatcherTimer pulseTimer;
    int pulseID;
    double oldTop;
    bool inPulse;
    static readonly Stopwatch beat=Stopwatch.StartNew();
    static void PrepareMeter(Canvas pane){
        for(int n=0;n<22;n++){
            var b=new Rectangle{RadiusX=1.6,RadiusY=1.6,Width=2.8,Fill=ColorOf(n<5?"#22D3EE":n<11?"#38BDF8":n<17?"#818CF8":"#A78BFA")};
            Canvas.SetLeft(b,2+4.38*n);pane.Children.Add(b);
        }
        Meter(pane,0);
    }
    static void Meter(Canvas pane,double strength){
        double now=beat.Elapsed.TotalSeconds;
        int j=0;
        foreach(Rectangle bar in pane.Children){
            double weight=Math.Sin(Math.PI*(j+1)/23);
            double v=Math.Abs(Math.Sin(j*.59-now*4.2)*Math.Cos(j*.24+now*3.02));
            bar.Height=3+weight*(8+Math.Min(1,strength)*29)*(.27+.73*v);
            bar.Opacity=.54+.46*weight;
            Canvas.SetTop(bar,(pane.Height-bar.Height)/2);j++;
        }
    }
    static void Appear(FrameworkElement shell){
        if(!SystemParameters.ClientAreaAnimation)return;
        var slide=new TranslateTransform();
        shell.RenderTransform=slide;
        var a=new DoubleAnimation(-18,0,TimeSpan.FromMilliseconds(340)){EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut}};
        slide.BeginAnimation(TranslateTransform.YProperty,a);
        shell.BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(.05,1,TimeSpan.FromMilliseconds(230)));
    }
    void SetupPulse(){
        var meter=Find<Canvas>("Meter");PrepareMeter(meter);
        var capDot=Find<Ellipse>("CapDot");
        pulseTimer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(32)};
        pulseTimer.Tick+=(s,e)=>{
            double strength=capturing?.45+Volatile.Read(ref audio)*.02:.44;
            Meter(meter,strength);
            if(capDot!=null){
                double t=beat.Elapsed.TotalSeconds;
                capDot.Opacity=0.72+0.28*Math.Abs(Math.Sin(t*2.4));
            }
        };
        B("MuteNow").Click+=(s,e)=>{wake=false;EndVoice();EndPulse();};
        var calMouse=Find<Button>("CalibrateMouseBtn");
        if(calMouse!=null)calMouse.Click+=(s,e)=>{EndVoice();try{CalibrateMouse();}finally{Resume();}};
        var calKb=Find<Button>("CalibrateKbBtn");
        if(calKb!=null)calKb.Click+=(s,e)=>{EndVoice();try{CalibrateKeyboard();}finally{Resume();}};
        Find<Border>("Capsule").MouseLeftButtonDown+=(s,e)=>{if(!capturing)EndPulse();};
        w.Closed+=(s,e)=>pulseTimer.Stop();
    }
    void ShowPulse(string title,string sub){
        ++pulseID;
        var cap=Find<Border>("Capsule");
        if(!inPulse){oldTop=w.Top;inPulse=true;}
        T("CapTitle").Text=title;T("CapSub").Text=sub;
        Find<Border>("MainShell").Visibility=Visibility.Collapsed;cap.Visibility=Visibility.Visible;
        var mon=MonitorForWindow(w);
        double dx=1.0,dy=1.0;GetOverlayDpiScale(w,out dx,out dy);
        w.Top=mon!=null?mon.WorkingArea.Top/dy:SystemParameters.WorkArea.Top;
        if(!testing){
            if(SystemParameters.ClientAreaAnimation){
                cap.BeginAnimation(FrameworkElement.WidthProperty,new DoubleAnimation(260,380,TimeSpan.FromMilliseconds(360)){EasingFunction=new QuinticEase{EasingMode=EasingMode.EaseOut}});
                Appear(cap);
            }
            pulseTimer.Start();
        }
    }
    void EndPulse(){
        ++pulseID;
        if(!inPulse)return;
        inPulse=false;pulseTimer.Stop();
        Find<Border>("Capsule").Visibility=Visibility.Collapsed;
        var shell=Find<Border>("MainShell");shell.Visibility=Visibility.Visible;
        w.Top=oldTop;
        if(!testing)Appear(shell);
    }
    async void ShowIntro(){
        if(testing||!SystemParameters.ClientAreaAnimation||current!=null||capturing||checking||prompt.Text.Length>0)return;
        ShowPulse("PagatiDive","Ready when you are");
        int id=pulseID;await Task.Delay(720);
        if(!closed&&id==pulseID){EndPulse();prompt.Focus();}
    }
    internal static string ControlName(string text){
        if(String.IsNullOrWhiteSpace(text))return null;
        var match=Regex.Match(text.Trim(),@"(?i)^(?:find|highlight|show me|locate|where is|point to|mark)\s+(?:the\s+)?(.{1,75}?)(?:\s+(?:button|control|menu|tab))?[.?!]?$");
        if(!match.Success)return null;
        var s=match.Groups[1].Value.Trim(' ','"');
        if(s.Length==0)return null;
        // Avoid hijacking natural multi-word filesystem/web requests as UIA label lookups.
        if(s.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries).Length>4)return null;
        if(Regex.IsMatch(s,@"(?i)\b(?:my|our|your|in|from|inside|under|and|then|to|about|how|why|best|files?|folders?|marks?|marksheets?|results?|documents?|emails?|pdfs?|photos?|songs?|videos?|desktop|downloads?)\b"))return null;
        return s;
    }
    // Keeps 3-arg signature; returns up to 25 candidates so Precision.cs can spatially rank before display.
    internal static List<Run.Step> MatchControls(IntPtr window,string term,bool fixture=false){
        // Keep UI Automation on an MTA worker. Never request values or password text.
        if(window==IntPtr.Zero||Run.Mine(window)!=fixture)throw new Exception("Switch to the app first and open PagatiDive with your shortcut.");
        AutomationElement root=AutomationElement.FromHandle(window);
        var hit=new List<Tuple<int,Run.Step>>();
        var cache=new CacheRequest();{
            cache.TreeScope=TreeScope.Element;
            cache.AutomationElementMode=AutomationElementMode.Full;
            cache.Add(AutomationElement.NameProperty);cache.Add(AutomationElement.BoundingRectangleProperty);
            cache.Add(AutomationElement.ControlTypeProperty);
            var types=new[]{ControlType.Button,ControlType.CheckBox,ControlType.RadioButton,ControlType.ComboBox,ControlType.Hyperlink,ControlType.MenuItem,ControlType.TabItem,ControlType.ListItem,ControlType.TreeItem,ControlType.Edit,ControlType.Text};
            var filter=new AndCondition(new PropertyCondition(AutomationElement.IsOffscreenProperty,false),new PropertyCondition(AutomationElement.IsPasswordProperty,false),
                new OrCondition(types.Select(t=>(System.Windows.Automation.Condition)new PropertyCondition(AutomationElement.ControlTypeProperty,t)).ToArray()));
            using(cache.Activate()){
                var matches=root.FindAll(TreeScope.Descendants,filter);
                foreach(AutomationElement element in matches){
                    string s=(element.Cached.Name??"").Replace("&","").Trim();
                    if(s.Length==0||s.Length>170)continue;
                    int start=s.IndexOf(term,StringComparison.OrdinalIgnoreCase);
                    if(start<0)continue;
                    var r=element.Cached.BoundingRectangle;
                    // Allow -16 overhang for maximized window frames.
                    if(r.IsEmpty||r.Width<3||r.Height<3||r.Left< -16||r.Top< -16||r.Right>Run.Width+16||r.Bottom>Run.Height+16)continue;
                    int l=Math.Max(0,(int)Math.Round(r.Left)),t=Math.Max(0,(int)Math.Round(r.Top));
                    int ri=Math.Min(Run.Width,(int)Math.Round(r.Right)),bo=Math.Min(Run.Height,(int)Math.Round(r.Bottom));
                    if(ri-l<3||bo-t<3)continue;
                    var step=Run.LocalBox(System.Drawing.Rectangle.FromLTRB(l,t,ri,bo),term,element);
                    step.AccessibleName=s;
                    if(hit.Any(x=>Math.Abs(x.Item2.X-step.X)<3&&Math.Abs(x.Item2.Y-step.Y)<3))continue;
                    int rank=(s.Length==term.Length?0:start==0?1:2)+(element.Cached.ControlType==ControlType.Text?1:0);
                    hit.Add(Tuple.Create(rank,step));
                }
            }
        }
        return hit.OrderBy(t=>t.Item1).Take(25).Select(t=>t.Item2).ToList();
    }
    int tracking;
    static Run.Step TrackPosition(Run.Step prior,string label){
        if(prior.Anchor==null){var boxes=Run.BarMatches(label==""?"taskbar":label);if(boxes.Count!=1)return null;boxes[0].Text=prior.Text;return boxes[0];}
        var node=prior.Anchor;
        var state=node.Current;
        if(state.IsOffscreen||state.IsPassword||(state.Name??"").Replace("&","").IndexOf(label,StringComparison.OrdinalIgnoreCase)<0)return null;
        var rect=state.BoundingRectangle;
        if(rect.IsEmpty||rect.Width<3||rect.Height<3||rect.Left< -16||rect.Top< -16||rect.Right>Run.Width+16||rect.Bottom>Run.Height+16)return null;
        int l=Math.Max(0,(int)Math.Round(rect.Left)),t=Math.Max(0,(int)Math.Round(rect.Top));
        int ri=Math.Min(Run.Width,(int)Math.Round(rect.Right)),bo=Math.Min(Run.Height,(int)Math.Round(rect.Bottom));
        if(ri-l<3||bo-t<3)return null;
        var step=Run.LocalBox(System.Drawing.Rectangle.FromLTRB(l,t,ri,bo),prior.Text,node);
        step.AccessibleName=prior.AccessibleName;return step;
    }
    async void Follow(IntPtr h,List<Run.Step> initial,string label){
        int id=++tracking;
        var latest=initial;
        while(id==tracking&&art!=null&&!closed){
            await Task.Delay(180);
            if(id!=tracking||closed||art==null)return;
            var now=Run.GetForegroundWindow();
            if(now!=h&&now!=handle&&h!=Run.Tray){ClearOverlaysOnly();return;}
            try{
                var prior=latest;
                var next=await Task.Run(()=>prior.Select(x=>TrackPosition(x,label)).Where(x=>x!=null).ToList());
                if(id!=tracking||art==null||closed)return;
                if(next.Count==0){ClearOverlaysOnly();return;}
                if(next.Count!=latest.Count||next.Where((t,i)=>t.Region!=latest[i].Region).Any()){
                    TranslateTransform layerTransform;
                    art.Content=BuildVirtualMarkCanvas(next,artOverlayBounds,artDpiX,artDpiY,null,out layerTransform);
                    marksLayerTransform=layerTransform;
                    marksOffsetDipX=0;marksOffsetDipY=0;marksShiftPxX=0;marksShiftPxY=0;
                    KeepRippleOnTop();
                    lastMatches=latest=next;
                }
            }catch(Exception){if(id==tracking)ClearOverlaysOnly();return;}
        }
    }
    volatile bool finding;
    int findingGen;
    long findingStarted;
    async Task<bool> LocateControl(string task){
        if(Mode=="background"||Mode=="dry-run")return false;
        string name=ControlName(task);if(name==null)return false;
        if(finding&&Stopwatch.GetTimestamp()-Interlocked.Read(ref findingStarted)<Stopwatch.Frequency*12){
            Report("Searching","The previous window is still responding. Try again shortly.");return true;
        }
        var target=scope.SelectedItem as Run.WindowRef;
        if(target==null&&scope.Text!=Full){Report("Choose a window","Select the window to search in Settings.");return true;}
        IntPtr h=target==null?previous:target.Handle;
        if(h==IntPtr.Zero&&Run.GetForegroundWindow()!=IntPtr.Zero&&!Run.Mine(Run.GetForegroundWindow()))h=Run.GetForegroundWindow();
        bool bar=Run.BarLabel(name);
        if(bar&&target!=null){Report("Window only","Choose Primary display to locate taskbar icons.");return true;}
        if(h==IntPtr.Zero&&!local&&!bar)return false;
        bool found=false;
        checking=true;Busy(true,true);ClearOverlaysOnly();Settings(false);
        try{
            if(target!=null)target.Area();
            if(h==IntPtr.Zero&&!bar)throw new Exception("Focus your app first, then press Ctrl + Shift + Space and try again.");
            w.WindowState=WindowState.Minimized;if(!bar)Run.SetForegroundWindow(h);await Task.Delay(160);
            if(!bar&&h!=Run.GetForegroundWindow())throw new Exception("Activate the window you want to search and try again.");
            var clock=Stopwatch.StartNew();
            int gen=Interlocked.Increment(ref findingGen);
            Interlocked.Exchange(ref findingStarted,Stopwatch.GetTimestamp());
            finding=true;
            var read=Task.Run(()=>Run.ResolveNames(h,name,target==null));
            var release=read.ContinueWith(t=>{var ignored=t.Exception;if(Volatile.Read(ref findingGen)==gen)finding=false;},TaskScheduler.Default);
            if(await Task.WhenAny(read,Task.Delay(2400))!=read)throw new Exception("The app took too long to share its controls.");
            var allMatches=await read;await release;
            var matches=allMatches.Take(4).ToList();
            bool usedOcr=false;
            if(matches.Count==0&&!bar&&name.Length>=2&&name.Length<=60){
                var ocrArea=target!=null?target.Area():Run.ScreenBounds;
                var ocrHit=await Task.Run(()=>Run.OcrLocate(h,ocrArea,name,null));
                if(ocrHit!=null&&!ocrHit.Region.IsEmpty){matches.Add(ocrHit);usedOcr=true;}
            }
            if(closed||(!bar&&h!=Run.GetForegroundWindow()))throw new Exception("The active window changed.");
            if(matches.Count==0)throw new Exception("No accessible label or OCR text matched. Try the exact visible words or choose a vision model.");
            int n=0;foreach(var step in matches)step.Text=(++n)+". "+name;
            DrawMarksVirtual(matches,usedOcr?h:IntPtr.Zero,target!=null?target.Area():Run.TargetMonitorBounds());
            found=true;prompt.Clear();
            Report(usedOcr?"Found with offline OCR":"Found on this PC",matches.Count+" match"+(n==1?"":"es")+"   ·   "+clock.ElapsedMilliseconds+" ms   ·   No screenshot sent.");
            lastMatches=matches;
            if(!usedOcr){
                var tray=Run.Tray;
                bool actualBar=bar||Run.RectOf(tray).Contains(Run.Center(matches[0].Region));
                Follow(actualBar?tray:h,matches,actualBar?Run.StripBar(name):name);
            }
        }catch(Exception ex){
            if((local||bar)&&!closed)Report("Local search",ex.Message);
        }finally{
            if(!closed){w.WindowState=WindowState.Normal;w.Activate();Busy(false,false);checking=false;}
        }
        if(found)AvoidMarks();
        return found||local||bar||closed;
    }
    List<Run.Step> lastMatches;
    void AvoidMarks(){
        if(lastMatches==null||lastMatches.Count==0)return;
        w.UpdateLayout();
        var r=lastMatches[0];
        var anchorPx=!r.Region.IsEmpty
            ?new System.Drawing.Point(r.Region.Left+r.Region.Width/2,r.Region.Top+r.Region.Height/2)
            :new System.Drawing.Point(Run.Width*r.X/1000,Run.Height*r.Y/1000);
        var mon=MonitorForPoint(anchorPx);
        var waPx=mon!=null?mon.WorkingArea:new System.Drawing.Rectangle(0,0,Math.Max(1,Run.Width),Math.Max(1,Run.Height));
        double dx=1.0,dy=1.0;GetOverlayDpiScale(w,out dx,out dy);
        double waTop=waPx.Top/dy,waBottom=waPx.Bottom/dy;
        double topDip=!r.Region.IsEmpty?r.Region.Top/dy:waTop+(r.Y*(waBottom-waTop)/1000.0);
        double botDip=!r.Region.IsEmpty?r.Region.Bottom/dy:waTop+(r.V*(waBottom-waTop)/1000.0);
        if(topDip<w.Top+w.ActualHeight&&botDip>w.Top){
            double mid=(waTop+waBottom)/2.0;
            w.Top=topDip<mid?Math.Max(waTop,waBottom-w.ActualHeight):waTop;
        }
    }
}
}
