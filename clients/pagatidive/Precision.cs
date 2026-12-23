using System;
using System.Collections.Generic;
using System.Drawing;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
namespace PagatiDive {
internal sealed partial class Run {
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr FindWindow(string name,string title);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr h,IntPtr after,string name,string title);
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr ctx);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int width,int height,uint flags);
    [DllImport("user32.dll")] static extern uint GetDpiForSystem();
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr h,int cmd);
    internal static void RestorePanel(IntPtr h){ShowWindowAsync(h,4);}
    internal static void InitDpi(){
        EnsurePerMonitorDpiV2();
    }
    internal static void FitArt(IntPtr h){
        SetWindowPos(h,new IntPtr(-1),0,0,Width,Height,0x0010);
    }
    internal static Rectangle RectOf(IntPtr h){
        Bounds b;
        if(h==IntPtr.Zero||!GetWindowRect(h,out b))return Rectangle.Empty;
        return Rectangle.FromLTRB(b.Left,b.Top,b.Right,b.Bottom);
    }
    internal static Rectangle ScreenBounds {get{return new Rectangle(0,0,Width,Height);}}
    internal static IntPtr Tray {get{return FindWindow("Shell_TrayWnd",null);}}
    internal static string DockEdge(Rectangle r,int width,int height){
        if(r.Width<2||r.Height<2)return "unknown";
        return r.Height>r.Width?(r.Left+r.Width/2<width/2?"left":"right"):(r.Top+r.Height/2<height/2?"top":"bottom");
    }
    internal static Point Center(Rectangle r){return new Point(r.Left+r.Width/2,r.Top+r.Height/2);}
    internal static Rectangle StartBox(){
        IntPtr h=Tray;if(h==IntPtr.Zero||!IsWindowVisible(h))return Rectangle.Empty;
        var bar=Rectangle.Intersect(RectOf(h),ScreenBounds);
        IntPtr child=FindWindowEx(h,IntPtr.Zero,"Start",null);
        if(child==IntPtr.Zero)child=FindWindowEx(h,IntPtr.Zero,"Button","Start");
        if(child==IntPtr.Zero)return Rectangle.Empty;
        // Windows 11 can paint Start in a composition host, with a nonvisible
        // Start HWND retained solely to publish its live layout rectangle.
        if(!IsWindowVisible(child)){
            var bridge=FindWindowEx(h,IntPtr.Zero,"Windows.UI.Composition.DesktopWindowContentBridge",null);
            var apps=RectOf(FindWindowEx(h,IntPtr.Zero,"ReBarWindow32",null));
            var cell=RectOf(child);
            if(bridge==IntPtr.Zero||!IsWindowVisible(bridge)||!bar.Contains(Center(cell)))return Rectangle.Empty;
            if(!apps.IsEmpty&&cell.IntersectsWith(apps))return Rectangle.Empty;
        }
        var visible=Rectangle.Intersect(RectOf(child),bar);
        return visible.Width>=8&&visible.Height>=8?visible:Rectangle.Empty;
    }
    internal static string Geometry(){
        var t=RectOf(Tray);var start=StartBox();
        string s=Width+" x "+Height+" physical pixels, "+Math.Round(GetDpiForSystem()/96.0*100)+"% scaling";
        if(!t.IsEmpty)s+=". Taskbar on the "+DockEdge(t,Width,Height);
        if(!start.IsEmpty){var m=Center(start);s+=". Start center ("+m.X+", "+m.Y+")";}
        return s+".";
    }
    string LayoutHint(){
        if(Target!=null)return "Only a single window is shared. Never target the Windows taskbar.";
        var mon=TargetMonitorInfo();
        var r=RectOf(Tray);var b=StartBox();
        if(r.IsEmpty)return "Active display "+mon.Bounds.Width+"x"+mon.Bounds.Height+" @ "+Math.Round(mon.DpiScale*100)+"% DPI. Do not infer the position of Start or the taskbar from a standard layout.";
        bool trayOnMon=mon.Bounds.IntersectsWith(r);
        string edge=trayOnMon?mon.TaskbarEdge:DockEdge(r,Width,Height);
        string s="Active display "+mon.Bounds.Width+"x"+mon.Bounds.Height+" @ "+Math.Round(mon.DpiScale*100)+"% DPI. The Windows taskbar is on the "+edge+" edge.";
        if(trayOnMon&&!b.IsEmpty){
            var p=Center(b);
            s+=" Windows Start center in normalized x,y is ("+Scale(p.X-mon.Bounds.X,mon.Bounds.Width)+","+Scale(p.Y-mon.Bounds.Y,mon.Bounds.Height)+").";
        }
        return s;
    }
    internal static int Scale(int n,int size){return Math.Max(0,Math.Min(1000,(int)Math.Round(n*1000.0/Math.Max(1,size-1))));}
    internal static Step LocalBox(Rectangle box,string label,AutomationElement node=null){
        return new Step{Kind="box",Region=box,Anchor=node,Text=label,X=Scale(box.Left,Width),Y=Scale(box.Top,Height),
            U=Scale(box.Right-1,Width),V=Scale(box.Bottom-1,Height)};
    }
    internal static bool StartLabel(string name){
        return Regex.IsMatch(name??"",@"(?i)^(?:(?:the|my)\s+)?(?:(?:windows|win)(?:\s+(?:logo|start|start menu))?\s*(?:button|icon|key|symbol|logo)?|start(?:\s+menu)?(?:\s+(?:button|icon|logo))?)$");
    }
    internal static bool BarLabel(string name){
        string s=(name??"").Trim();
        if(s.Length==0)return false;
        if(StartLabel(s))return true;
        if(Regex.IsMatch(s,@"(?i)^(?:(?:the|my|windows)\s+)?(?:task ?bar|system tray|pinned apps?)$"))return true;
        if(Regex.IsMatch(s,@"(?i)\b(?:on|in|from|at)\s+(?:the\s+|my\s+)?(?:windows\s+)?(?:task ?bar|system tray|pinned apps?)\s*$"))return true;
        if(Regex.IsMatch(s,@"(?i)^(?:the\s+|my\s+)?(?:windows\s+)?(?:task ?bar|system tray|pinned apps?)\s+(?!settings?\b|behaviors?\b|alignment\b|auto|badge|corner|color|colour|size|height|width|position|option|preference|mode\b|automatically\b).+"))return true;
        if(Regex.IsMatch(s,@"(?i)^.{1,40}\s+(?:task ?bar|system tray)\s+(?:icon|button|app)$"))return true;
        return false;
    }
    internal static string StripBar(string label){
        var s=Regex.Replace(label,@"(?i)\s*(?:on|in|from|at)?\s*(?:the |my )?(?:windows )?(?:task ?bar|system tray|pinned apps?)\b"," ").Trim();
        s=Regex.Replace(s,@"(?i)^(?:(?:the|my|pinned)\s+)+|(?:\s+(?:app|icon|button))+$","").Trim();
        return s;
    }
    internal static List<Step> BarMatches(string label){
        IntPtr h=Tray;var rect=Rectangle.Intersect(RectOf(h),ScreenBounds);
        if(h==IntPtr.Zero||rect.Width<3||rect.Height<3)throw new Exception("Taskbar hidden. Reveal the taskbar and try again.");
        string s=StripBar(label);
        if(StartLabel(s)||StartLabel(label)){
            var start=StartBox();
            if(!start.IsEmpty)return new List<Step>{LocalBox(start,"Start")};
            s="Start";
        }
        if(s.Length==0)return new List<Step>{LocalBox(rect,"Taskbar")};
        var hits=App.MatchControls(h,s);
        if(s=="Start"){
            var exact=hits.Where(m=>String.Equals(m.AccessibleName,"Start",StringComparison.OrdinalIgnoreCase)||String.Equals(m.AccessibleName,"Start button",StringComparison.OrdinalIgnoreCase)).ToList();
            if(exact.Count>0)hits=exact;
        }
        return hits.Where(m=>rect.Contains(Center(m.Region))).ToList();
    }
    internal static List<Step> ResolveNames(IntPtr h,string name,bool desktop){
        if(BarLabel(name)){
            if(!desktop)throw new Exception("The taskbar is outside your selected window. Choose Primary display for taskbar commands.");
            return BarMatches(name);
        }
        List<Step> matches=new List<Step>();
        if(h!=IntPtr.Zero&&!Mine(h))matches=App.MatchControls(h,name);
        if(matches.Count==0&&desktop&&Tray!=IntPtr.Zero){
            try{matches=BarMatches(name+" on taskbar");}catch(Exception){matches=new List<Step>();}
        }
        return matches;
    }
    static readonly SemaphoreSlim searches=new SemaphoreSlim(2);
    internal static List<Step> ResolveFast(IntPtr h,string name,bool desktop){
        if(!searches.Wait(250))throw new Exception("Another window search is still running.");
        var task=Task.Run(()=>{try{return ResolveNames(h,name,desktop);}finally{searches.Release();}});
        if(Task.WaitAny(new Task[]{task},4500)==-1)throw new Exception("Window lookup timed out. Try again or use a pixel position.");
        return task.GetAwaiter().GetResult();
    }
    static IntPtr WindowAt(Point p){
        var hwnd=WindowFromPoint(p);
        return hwnd==IntPtr.Zero?IntPtr.Zero:GetAncestor(hwnd,2);
    }
    internal static string CleanLabel(string input){
        var s=(input??"").Trim().Trim('\'','"', '.', '!', '?');
        return Regex.Replace(s,@"(?i)^(?:\d+[.)]\s*|(?:please |now )?(?:click|press|tap|point to|select|locate|highlight|open|find|show me|mark)\s+(?:on\s+)?|(?:the|this|your)\s+)+","").Trim();
    }
    static string LabelFor(Step a){
        if(!String.IsNullOrWhiteSpace(a.Label))return CleanLabel(a.Label);
        if(a.Kind=="type"||a.Kind=="explain")return "";
        string text=CleanLabel(a.Text);
        if(BarLabel(text))return text;
        if(a.Kind=="point"||a.Kind=="box"||a.Kind.Contains("click")){
            if(text.Length>0&&text.Length<=65)return text;
        }
        if(a.X<0&&a.Kind.Contains("click")&&BarLabel(CleanLabel(a.Why)))return CleanLabel(a.Why);
        return "";
    }
    static bool DirectStart(string t){
        return StartLabel(CleanLabel(t))||Regex.IsMatch(t??"",@"(?i)\b(?:windows (?:start|icon|logo|button)|start (?:menu|button|icon))\b");
    }
    static Step OcrLocateCore(WindowRef target,Rectangle bounds,string label,Point? nearHint){
        if(String.IsNullOrWhiteSpace(label)||bounds.Width<8||bounds.Height<8)return null;
        try{
            using(var bmp=CaptureBitmap(target,bounds)){
                if(bmp==null||Blank(bmp))return null;
                Rectangle? localHint=null;
                if(nearHint.HasValue){
                    localHint=new Rectangle(nearHint.Value.X-bounds.X,nearHint.Value.Y-bounds.Y,1,1);
                }
                Rectangle hit=DocsOcr.FindTextOnBitmap(bmp,label,localHint);
                if(hit.IsEmpty||hit.Width<2||hit.Height<2)return null;
                var screenRect=new Rectangle(bounds.X+hit.X,bounds.Y+hit.Y,hit.Width,hit.Height);
                if(!ScreenBounds.Contains(Center(screenRect)))return null;
                var step=LocalBox(screenRect,label,null);
                step.AccessibleName=label;
                return step;
            }
        }catch(Exception){
            return null;
        }
    }
    internal static Step OcrLocate(IntPtr root,Rectangle bounds,string label,Point? nearHint){
        if(bounds.IsEmpty&&root!=IntPtr.Zero){
            bounds=Rectangle.Intersect(RectOf(root),ScreenBounds);
        }
        if(bounds.IsEmpty)bounds=ScreenBounds;
        return OcrLocateCore(null,bounds,label,nearHint);
    }
    void ApplyAligned(Step a,string label,Step best){
        a.Label=label;a.Region=best.Region;a.Anchor=best.Anchor;a.AccessibleName=best.AccessibleName;
        var center=Center(a.Region);
        if(a.Kind=="arrow")a.EndPoint=center;
        else a.Exact=center;
        if(a.Kind=="box"||a.Kind=="note"||a.Kind=="point"||a.Kind=="explain"||(a.Kind=="marker"&&a.Ink==null)){
            if(a.Kind=="note")a.Kind="box";
            a.X=best.X;a.Y=best.Y;a.U=best.U;a.V=best.V;
        }
    }
    Step TryOcrFallback(Step a,IntPtr root,string label,Point initial,bool require){
        if(MockInput!=null||MockModel!=null)return null;
        if(label.Length<2||label.Length>60)return null;
        if(a.Kind.Contains("type")&&a.X>=0)return null;
        Rectangle scanBounds=area;
        if(Target==null&&root!=IntPtr.Zero&&!Mine(root)){
            var winRect=Rectangle.Intersect(RectOf(root),area);
            if(winRect.Width>=40&&winRect.Height>=30)scanBounds=winRect;
        }
        Point? hint=a.X>=0?(Point?)initial:null;
        var ocr=OcrLocateCore(Target,scanBounds,label,hint);
        if(ocr==null)return null;
        var c=Center(ocr.Region);
        if(!area.Contains(c))return null;
        if(!require&&a.X>=0){
            if(c.X<initial.X-Math.Min(90,Math.Max(36,(int)(Width*0.04)))||c.X>initial.X+Math.Min(90,Math.Max(36,(int)(Width*0.04)))||
               c.Y<initial.Y-Math.Min(65,Math.Max(28,(int)(Height*0.035)))||c.Y>initial.Y+Math.Min(65,Math.Max(28,(int)(Height*0.035))))return null;
            if(ocr.Region.Width>area.Width*0.50||ocr.Region.Height>area.Height*0.22)return null;
        }
        return ocr;
    }
    internal void Align(Step a,IntPtr foreground,bool require){
        if(a.SkipSnap)return;
        if((!a.Pointer&&a.Kind!="type")||a.Kind=="ink"||a.Kind=="drag"||MockInput!=null||MockModel!=null||a.Exact.HasValue)return;
        if(a.Kind=="marker"&&(a.Ink!=null||a.X>=0))return;
        string label=LabelFor(a);
        if(a.Label==""&&a.Kind!="type"&&a.Kind!="explain"&&DirectStart(a.Text)&&!BarLabel(label))label="Start";
        if(label.Length==0){
            if(a.X<0&&a.Label!="")throw new LocationError();
            return;
        }
        bool taskbar=BarLabel(label);
        if(label.Length>100){if(require||a.X<0)throw new Exception("Use a shorter control name.");return;}
        if(taskbar&&DirectStart(label))label="Start";
        if(a.X<0)require=true;
        if(a.Kind=="note"&&!taskbar&&a.X>=0)return;
        var initial=a.Kind=="arrow"&&a.U>=0?At(a.U,a.V):a.X>=0?At(a.X,a.Y):Point.Empty;
        IntPtr root=Target!=null?Target.Handle:foreground;
        if(!require&&!taskbar&&a.X>=0&&Target==null){
            var hit=WindowAt(initial);
            if(hit!=IntPtr.Zero&&!Mine(hit))root=hit;
        }
        try{
            List<Step> choices=ResolveFast(root,label,Target==null);
            if(!taskbar&&Target==null&&!require&&a.X>=0){
                int maxDx=Math.Min(90,Math.Max(36,(int)(area.Width*0.04)));
                int maxDy=Math.Min(65,Math.Max(28,(int)(area.Height*0.035)));
                choices=choices.Where(x=>
                    x.Region.Width<=area.Width*0.50&&x.Region.Height<=area.Height*0.22&&
                    (x.Region.Contains(initial)||(Math.Abs(Center(x.Region).X-initial.X)<=maxDx&&Math.Abs(Center(x.Region).Y-initial.Y)<=maxDy))
                ).ToList();
            }
            if(choices.Count==0){
                if(!taskbar){
                    var ocr=TryOcrFallback(a,root,label,initial,require);
                    if(ocr!=null){
                        ApplyAligned(a,label,ocr);
                        return;
                    }
                }
                throw new Exception("No visible control named "+label+". Try its full label or an exact pixel position.");
            }
            if(choices.Count>1){
                if(!require&&a.X>=0){
                    var containing=choices.Where(x=>x.Region.Contains(initial)).ToList();
                    if(containing.Count==1)choices=containing;
                    else if(containing.Count>1){
                        var exactIn=containing.Where(x=>String.Equals(x.AccessibleName,label,StringComparison.OrdinalIgnoreCase)).ToList();
                        if(exactIn.Count==1)choices=exactIn;
                        else choices=new List<Step>{containing.OrderBy(x=>Math.Pow(Center(x.Region).X-initial.X,2)+Math.Pow(Center(x.Region).Y-initial.Y,2)).First()};
                    }
                }
                if(choices.Count>1){
                    var exact=choices.Where(x=>String.Equals(x.AccessibleName,label,StringComparison.OrdinalIgnoreCase)).ToList();
                    if(exact.Count==1)choices=exact;
                }
                if(choices.Count!=1)throw new Exception("Several controls match. Use Find "+label+" and then Click match 1 or another number.");
            }
            var best=choices[0];
            if(!area.Contains(Center(best.Region)))throw new Exception("The named target moved outside your selection.");
            ApplyAligned(a,label,best);
        }catch(Exception){
            if(!require&&!taskbar){
                var ocr=TryOcrFallback(a,root,label,initial,false);
                if(ocr!=null){
                    ApplyAligned(a,label,ocr);
                    return;
                }
            }
            if(require||(taskbar&&Target!=null)||a.X<0)throw;
        }
    }
}
}
