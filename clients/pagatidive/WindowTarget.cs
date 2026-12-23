using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace PagatiDive {
internal sealed partial class Run {
    delegate bool EnumWindowsProc(IntPtr h,IntPtr lParam);
    [DllImport("user32.dll",SetLastError=true)] static extern bool PrintWindow(IntPtr window,IntPtr dc,uint options);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h,out Bounds r);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc callback,IntPtr lParam);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h,uint cmd);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h,StringBuilder text,int max);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowTextLength(IntPtr h);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h,int attr,out int value,int size);
    [StructLayout(LayoutKind.Sequential)] struct Bounds{public int Left,Top,Right,Bottom;}
    internal sealed class WindowRef {
        internal IntPtr Handle;
        internal int ProcessId;
        internal string Name;
        internal string Title;
        internal WindowRef(Process p){
            Handle=p.MainWindowHandle;ProcessId=p.Id;Name=p.ProcessName;Title="";
        }
        internal WindowRef(IntPtr handle,int processId,string name,string title=""){
            Handle=handle;ProcessId=processId;Name=name??"";Title=title??"";
        }
        public override string ToString(){
            if(String.IsNullOrWhiteSpace(Title))return Name+"  ·  "+ProcessId;
            string t=Title.Length>36?Title.Substring(0,35)+"…":Title;
            return Name+"  ·  "+t+"  ·  "+ProcessId;
        }
        internal Rectangle Area(){
            uint id;GetWindowThreadProcessId(Handle,out id);
            Bounds r;
            if(id!=ProcessId||AppName(Handle)!=Name||Mine(Handle)||!IsWindowVisible(Handle)||IsIconic(Handle)||!GetWindowRect(Handle,out r))
                throw new Exception("Restore the selected window and refresh the app list. No desktop fallback was used.");
            var rect=Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom);
            var vb=VirtualBounds;
            if(rect.Width<40||rect.Height<35||rect.Width>16384||rect.Height>16384||rect.Left<vb.Left-32||rect.Top<vb.Top-32||rect.Right>vb.Right+32||rect.Bottom>vb.Bottom+32)
                throw new Exception("Move the selected window fully onto a connected display.");
            return rect;
        }
        internal void Paint(Graphics g,Rectangle expected,uint options=2){
            if(Area()!=expected)throw new Exception("Window moved before capture.");
            var dc=g.GetHdc();
            try{
                if(!PrintWindow(Handle,dc,options)&&(options==0||!PrintWindow(Handle,dc,0)))throw new Exception("This window could not be captured. No desktop fallback was used.");
            }finally{g.ReleaseHdc(dc);}
            if(Area()!=expected)throw new Exception("Window changed during capture. Frame discarded.");
        }
    }
    internal static List<WindowRef> ListWindows(){
        var found=new List<WindowRef>();
        var seen=new HashSet<IntPtr>();
        EnumWindows((h,lParam)=>{
            try{
                if(h==IntPtr.Zero||seen.Contains(h)||!IsWindowVisible(h)||Mine(h))return true;
                int ex=GetWindowLong(h,-20);
                bool appWindow=(ex&0x00040000)!=0;
                if((ex&0x00000080)!=0&&!appWindow)return true; // WS_EX_TOOLWINDOW
                if(GetWindow(h,4)!=IntPtr.Zero&&!appWindow)return true; // GW_OWNER
                int len=GetWindowTextLength(h);
                if(len<=0)return true;
                string cls=ControlClass(h);
                if(cls=="Progman"||cls=="WorkerW"||cls=="Shell_TrayWnd"||cls=="Shell_SecondaryTrayWnd")return true;
                try{
                    int cloaked=0;
                    if(DwmGetWindowAttribute(h,14,out cloaked,4)==0&&cloaked!=0)return true;
                }catch(EntryPointNotFoundException){}catch(DllNotFoundException){}
                if(!IsIconic(h)){
                    var r=RectOf(h);
                    if(r.Width<50||r.Height<40)return true;
                }
                uint pid;GetWindowThreadProcessId(h,out pid);
                if(pid==0)return true;
                string name=AppName(h);
                if(String.IsNullOrEmpty(name)||name.StartsWith("PagatiDive",StringComparison.OrdinalIgnoreCase))return true;
                if(String.Equals(name,"ShellExperienceHost",StringComparison.OrdinalIgnoreCase)||String.Equals(name,"TextInputHost",StringComparison.OrdinalIgnoreCase))return true;
                var sb=new StringBuilder(len+1);
                GetWindowText(h,sb,sb.Capacity);
                string title=sb.ToString().Trim();
                if(title.Length==0)return true;
                seen.Add(h);
                found.Add(new WindowRef(h,(int)pid,name,title));
            }catch(Exception){}
            return true;
        },IntPtr.Zero);
        return found.OrderBy(k=>k.Name,StringComparer.OrdinalIgnoreCase).ThenBy(k=>k.Title,StringComparer.OrdinalIgnoreCase).ToList();
    }
    internal WindowRef Target;
    internal Rectangle area;
    Rectangle CurrentArea(){return Target==null?TargetMonitorBounds():Target.Area();}
    void SameWindow(){
        if(Target!=null&&Target.Handle!=GetForegroundWindow())throw new Exception("The selected window lost focus. Restore it before continuing.");
        var now=CurrentArea();
        if(now!=area)area=now;
    }
    Point At(int x,int y){
        Point pt;
        NormToScreenPoint(x,y,area,false,out pt);
        return pt;
    }
    static int Clamp1000(int v){return Math.Max(0,Math.Min(1000,v));}
    static int RebaseCoord(int norm,int regionStart,int regionSize,int deskOrigin,int deskSize){
        double world=regionStart+norm*Math.Max(0,regionSize)/1000.0;
        return Clamp1000((int)Math.Round((world-deskOrigin)*1000.0/deskSize));
    }
    internal static void Rebase(Step a,Rectangle region,int desktopWidth,int desktopHeight){
        Rebase(a,region,desktopWidth,desktopHeight,new Rectangle(0,0,desktopWidth,desktopHeight));
    }
    internal static void Rebase(Step a,Rectangle region,int desktopWidth,int desktopHeight,Rectangle virtualDesktop){
        if(!a.Visual)return;
        int vx=virtualDesktop.Width>0&&virtualDesktop.Height>0?virtualDesktop.X:0;
        int vy=virtualDesktop.Width>0&&virtualDesktop.Height>0?virtualDesktop.Y:0;
        int vw=virtualDesktop.Width>0&&virtualDesktop.Height>0?virtualDesktop.Width:desktopWidth;
        int vh=virtualDesktop.Width>0&&virtualDesktop.Height>0?virtualDesktop.Height:desktopHeight;
        if(vw<=0||vh<=0)return;
        if(a.Ink!=null)a.Ink=a.Ink.Select(p=>new Point(RebaseCoord(p.X,region.X,region.Width,vx,vw),RebaseCoord(p.Y,region.Y,region.Height,vy,vh))).ToList();
        if(a.X>=0)a.X=RebaseCoord(a.X,region.X,region.Width,vx,vw);
        if(a.Y>=0)a.Y=RebaseCoord(a.Y,region.Y,region.Height,vy,vh);
        if(a.U>=0&&a.V>=0){
            a.U=RebaseCoord(a.U,region.X,region.Width,vx,vw);
            a.V=RebaseCoord(a.V,region.Y,region.Height,vy,vh);
        }
    }
    static readonly SemaphoreSlim shotGate=new SemaphoreSlim(1);
    static string Shot(bool test,WindowRef target,Rectangle bounds){
        if(target==null)return Capture(test,null,bounds.IsEmpty?TargetMonitorBounds():bounds);
        if(!shotGate.Wait(0))throw new Exception("Previous window capture is still hanging. Try again shortly.");
        var read=Task.Run(()=>{try{return Capture(test,target,bounds);}finally{shotGate.Release();}});
        if(Task.WaitAny(new Task[]{read},4500)==-1)throw new Exception("Window capture timed out. No image was shared.");
        return read.GetAwaiter().GetResult();
    }
    public static string CheckCapture(WindowRef target){
        try{return Shot(true,target,target==null?TargetMonitorBounds():target.Area());}
        catch(Exception e){return "Capture unavailable. "+e.Message;}
    }
}
}
