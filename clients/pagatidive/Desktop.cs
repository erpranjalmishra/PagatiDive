using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
namespace PagatiDive {
internal sealed partial class Run {
    [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] internal static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out uint id);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int i);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out Point pos);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x,int y);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point p);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h,uint flags);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref Last v);
    [DllImport("user32.dll",SetLastError=true)] static extern uint SendInput(uint count,Input[] inputs,int size);
    [DllImport("user32.dll")] static extern bool GetClipCursor(out Bounds rect);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Point pt,uint flags);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hwnd,uint flags);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool GetMonitorInfo(IntPtr hMonitor,ref NativeMonitorInfo info);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll",SetLastError=true)] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr ctx);
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    [DllImport("shcore.dll")] static extern int SetProcessDpiAwareness(int value);
    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr hMonitor,int dpiType,out uint dpiX,out uint dpiY);
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]struct NativeMonitorInfo{
        internal int cbSize;
        internal Bounds rcMonitor;
        internal Bounds rcWork;
        internal uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)]internal string szDevice;
    }
    const uint MOUSEEVENTF_MOVE=0x0001,MOUSEEVENTF_LEFTDOWN=0x0002,MOUSEEVENTF_LEFTUP=0x0004,
               MOUSEEVENTF_RIGHTDOWN=0x0008,MOUSEEVENTF_RIGHTUP=0x0010,MOUSEEVENTF_MIDDLEDOWN=0x0020,
               MOUSEEVENTF_MIDDLEUP=0x0040,MOUSEEVENTF_WHEEL=0x0800,
               MOUSEEVENTF_VIRTUALDESK=0x4000,MOUSEEVENTF_ABSOLUTE=0x8000;
    const uint MONITOR_DEFAULTTONEAREST=2,MONITOR_DEFAULTTOPRIMARY=1;
    const int SM_XVIRTUALSCREEN=76,SM_YVIRTUALSCREEN=77,SM_CXVIRTUALSCREEN=78,SM_CYVIRTUALSCREEN=79;
    static bool threadDpiApiAvailable=true;
    static readonly object calLock=new object();
    static readonly Dictionary<string,MonitorCalibration> monitorOffsets=new Dictionary<string,MonitorCalibration>(StringComparer.OrdinalIgnoreCase);
    internal static int ActiveMonitorIndex=-1;
    internal sealed class MonitorCalibration{
        internal string DeviceName="";
        internal int OffsetX;
        internal int OffsetY;
        internal double DpiScale=1.0;
        internal double LastErrorPx;
        internal string FormatValue(){
            return OffsetX.ToString(System.Globalization.CultureInfo.InvariantCulture)+","+
                   OffsetY.ToString(System.Globalization.CultureInfo.InvariantCulture)+","+
                   DpiScale.ToString("0.###",System.Globalization.CultureInfo.InvariantCulture)+","+
                   LastErrorPx.ToString("0.##",System.Globalization.CultureInfo.InvariantCulture);
        }
        internal static MonitorCalibration Parse(string deviceName,string raw){
            if(String.IsNullOrWhiteSpace(raw))return null;
            var parts=raw.Split(',');
            int dx=0,dy=0;double dpi=1.0,err=0.0;
            if(parts.Length>=2){
                int.TryParse(parts[0].Trim(),System.Globalization.NumberStyles.Integer,System.Globalization.CultureInfo.InvariantCulture,out dx);
                int.TryParse(parts[1].Trim(),System.Globalization.NumberStyles.Integer,System.Globalization.CultureInfo.InvariantCulture,out dy);
            }
            if(parts.Length>=3)double.TryParse(parts[2].Trim(),System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out dpi);
            if(parts.Length>=4)double.TryParse(parts[3].Trim(),System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out err);
            dx=Math.Max(-64,Math.Min(64,dx));
            dy=Math.Max(-64,Math.Min(64,dy));
            if(dpi<0.5||dpi>5.0)dpi=1.0;
            return new MonitorCalibration{DeviceName=deviceName??"",OffsetX=dx,OffsetY=dy,DpiScale=dpi,LastErrorPx=Math.Max(0,err)};
        }
    }
    internal struct MonitorInfoEx{
        internal int Index;
        internal string DeviceName;
        internal Rectangle Bounds;
        internal Rectangle WorkArea;
        internal uint DpiX;
        internal uint DpiY;
        internal double DpiScale;
        internal bool IsPrimary;
        internal string TaskbarEdge;
        public override string ToString(){
            string tag=IsPrimary?" (Primary)":"";
            return "Display "+(Index+1)+tag+" · "+Bounds.Width+"x"+Bounds.Height+" @ "+Math.Round(DpiScale*100)+"%";
        }
    }
    internal static string EnsurePerMonitorDpiV2(){
        string mode="default";
        try{
            if(SetProcessDpiAwarenessContext(new IntPtr(-4)))mode="pmv2";
            else{
                int err=Marshal.GetLastWin32Error();
                if(err==5)mode="already-set";
            }
        }catch(EntryPointNotFoundException){threadDpiApiAvailable=false;}
        catch(DllNotFoundException){threadDpiApiAvailable=false;}
        if(mode=="default"){
            try{
                int hr=SetProcessDpiAwareness(2);
                if(hr==0)mode="pmv1";
                else if(hr==unchecked((int)0x80070005))mode="already-set";
            }catch(EntryPointNotFoundException){}
            catch(DllNotFoundException){}
        }
        if(mode=="default"){
            try{if(SetProcessDPIAware())mode="system";}
            catch(EntryPointNotFoundException){}
            catch(DllNotFoundException){}
        }
        EnsureThreadDpiV2();
        try{AppContext.SetSwitch("Switch.System.Windows.DoNotScaleForDpiChanges",false);}catch(Exception){}
        return mode;
    }
    static void EnsureThreadDpiV2(){
        if(!threadDpiApiAvailable)return;
        try{SetThreadDpiAwarenessContext(new IntPtr(-4));}
        catch(EntryPointNotFoundException){threadDpiApiAvailable=false;}
        catch(DllNotFoundException){threadDpiApiAvailable=false;}
    }
    internal static double GetWindowDpiScale(IntPtr hwnd){
        EnsureThreadDpiV2();
        if(hwnd!=IntPtr.Zero){
            try{
                uint wd=GetDpiForWindow(hwnd);
                if(wd>=48&&wd<=480)return wd/96.0;
            }catch(EntryPointNotFoundException){}
            catch(DllNotFoundException){}
            try{
                IntPtr hm=MonitorFromWindow(hwnd,MONITOR_DEFAULTTONEAREST);
                uint dx,dy;
                if(hm!=IntPtr.Zero&&GetDpiForMonitor(hm,0,out dx,out dy)==0&&dx>=48&&dx<=480)return dx/96.0;
            }catch(EntryPointNotFoundException){}
            catch(DllNotFoundException){}
        }
        try{
            uint sd=GetDpiForSystem();
            if(sd>=48&&sd<=480)return sd/96.0;
        }catch(EntryPointNotFoundException){}
        catch(DllNotFoundException){}
        return 1.0;
    }
    static string ComputeTaskbarEdge(Rectangle bounds,Rectangle workArea,bool isPrimary){
        int leftGap=workArea.Left-bounds.Left;
        int rightGap=bounds.Right-workArea.Right;
        int topGap=workArea.Top-bounds.Top;
        int bottomGap=bounds.Bottom-workArea.Bottom;
        int best=Math.Max(Math.Max(leftGap,rightGap),Math.Max(topGap,bottomGap));
        if(best>0){
            if(best==rightGap)return "right";
            if(best==leftGap)return "left";
            if(best==topGap)return "top";
            return "bottom";
        }
        if(isPrimary){
            var t=RectOf(Tray);
            if(!t.IsEmpty){
                var rel=new Rectangle(t.X-bounds.X,t.Y-bounds.Y,t.Width,t.Height);
                return DockEdge(rel,bounds.Width,bounds.Height);
            }
        }
        return "none";
    }
    static MonitorInfoEx BuildMonitorInfo(IntPtr hm,int index,System.Windows.Forms.Screen fallback){
        var info=new MonitorInfoEx{
            Index=index,
            DeviceName=fallback!=null?(fallback.DeviceName??""):"",
            Bounds=fallback!=null?fallback.Bounds:new Rectangle(0,0,Width,Height),
            WorkArea=fallback!=null?fallback.WorkingArea:new Rectangle(0,0,Width,Height),
            DpiX=96,DpiY=96,DpiScale=1.0,
            IsPrimary=fallback!=null&&fallback.Primary
        };
        if(hm!=IntPtr.Zero){
            var mi=new NativeMonitorInfo{cbSize=Marshal.SizeOf(typeof(NativeMonitorInfo)),szDevice=""};
            try{
                if(GetMonitorInfo(hm,ref mi)){
                    info.Bounds=Rectangle.FromLTRB(mi.rcMonitor.Left,mi.rcMonitor.Top,mi.rcMonitor.Right,mi.rcMonitor.Bottom);
                    info.WorkArea=Rectangle.FromLTRB(mi.rcWork.Left,mi.rcWork.Top,mi.rcWork.Right,mi.rcWork.Bottom);
                    info.IsPrimary=(mi.dwFlags&1u)!=0;
                    if(!String.IsNullOrEmpty(mi.szDevice))info.DeviceName=mi.szDevice;
                }
            }catch(Exception){}
            try{
                uint dx,dy;
                if(GetDpiForMonitor(hm,0,out dx,out dy)==0&&dx>=48&&dx<=480){
                    info.DpiX=dx;info.DpiY=dy;info.DpiScale=dx/96.0;
                }
            }catch(EntryPointNotFoundException){}
            catch(DllNotFoundException){}
        }
        if(info.DpiX==96&&info.DpiScale==1.0){
            try{
                uint sd=GetDpiForSystem();
                if(sd>=48&&sd<=480&&info.IsPrimary){info.DpiX=sd;info.DpiY=sd;info.DpiScale=sd/96.0;}
            }catch(Exception){}
        }
        info.TaskbarEdge=ComputeTaskbarEdge(info.Bounds,info.WorkArea,info.IsPrimary);
        return info;
    }
    internal static List<MonitorInfoEx> ListMonitors(){
        EnsureThreadDpiV2();
        var list=new List<MonitorInfoEx>();
        try{
            var screens=System.Windows.Forms.Screen.AllScreens;
            for(int i=0;i<screens.Length;i++){
                var sc=screens[i];
                var center=new Point(sc.Bounds.Left+sc.Bounds.Width/2,sc.Bounds.Top+sc.Bounds.Height/2);
                IntPtr hm=MonitorFromPoint(center,MONITOR_DEFAULTTONEAREST);
                list.Add(BuildMonitorInfo(hm,i,sc));
            }
        }catch(Exception){}
        if(list.Count==0){
            IntPtr hm=MonitorFromPoint(new Point(0,0),MONITOR_DEFAULTTOPRIMARY);
            list.Add(BuildMonitorInfo(hm,0,null));
        }
        return list;
    }
    internal static MonitorInfoEx MonitorAtPoint(Point pt){
        EnsureThreadDpiV2();
        var all=ListMonitors();
        foreach(var m in all)if(m.Bounds.Contains(pt))return m;
        IntPtr hm=MonitorFromPoint(pt,MONITOR_DEFAULTTONEAREST);
        if(hm!=IntPtr.Zero){
            var info=BuildMonitorInfo(hm,0,null);
            foreach(var m in all)if(String.Equals(m.DeviceName,info.DeviceName,StringComparison.OrdinalIgnoreCase))return m;
            return info;
        }
        return all.FirstOrDefault(m=>m.IsPrimary);
    }
    internal static MonitorInfoEx MonitorForWindow(IntPtr hwnd){
        EnsureThreadDpiV2();
        if(hwnd==IntPtr.Zero)return TargetMonitorInfo();
        IntPtr hm=MonitorFromWindow(hwnd,MONITOR_DEFAULTTONEAREST);
        var all=ListMonitors();
        if(hm!=IntPtr.Zero){
            var info=BuildMonitorInfo(hm,0,null);
            foreach(var m in all)if(String.Equals(m.DeviceName,info.DeviceName,StringComparison.OrdinalIgnoreCase))return m;
            return info;
        }
        return all.FirstOrDefault(m=>m.IsPrimary);
    }
    internal static MonitorInfoEx MonitorForDevice(string deviceName){
        var all=ListMonitors();
        if(!String.IsNullOrEmpty(deviceName)){
            foreach(var m in all)if(String.Equals(m.DeviceName,deviceName,StringComparison.OrdinalIgnoreCase))return m;
        }
        return all.FirstOrDefault(m=>m.IsPrimary);
    }
    internal static MonitorInfoEx TargetMonitorInfo(){
        var all=ListMonitors();
        if(ActiveMonitorIndex>=0&&ActiveMonitorIndex<all.Count)return all[ActiveMonitorIndex];
        try{
            var fg=GetForegroundWindow();
            if(fg!=IntPtr.Zero&&!Mine(fg)){
                IntPtr hm=MonitorFromWindow(fg,MONITOR_DEFAULTTONEAREST);
                if(hm!=IntPtr.Zero){
                    var info=BuildMonitorInfo(hm,0,null);
                    foreach(var m in all)if(String.Equals(m.DeviceName,info.DeviceName,StringComparison.OrdinalIgnoreCase))return m;
                }
            }
        }catch(Exception){}
        for(int i=0;i<all.Count;i++)if(all[i].IsPrimary)return all[i];
        return all[0];
    }
    internal static Rectangle TargetMonitorBounds(){return TargetMonitorInfo().Bounds;}
    internal static Rectangle ActiveMonitorWorkArea(){return TargetMonitorInfo().WorkArea;}
    internal static int VirtualX{get{EnsureThreadDpiV2();return GetSystemMetrics(SM_XVIRTUALSCREEN);}}
    internal static int VirtualY{get{EnsureThreadDpiV2();return GetSystemMetrics(SM_YVIRTUALSCREEN);}}
    internal static int VirtualWidth{get{EnsureThreadDpiV2();int w=GetSystemMetrics(SM_CXVIRTUALSCREEN);return w>0?w:Width;}}
    internal static int VirtualHeight{get{EnsureThreadDpiV2();int h=GetSystemMetrics(SM_CYVIRTUALSCREEN);return h>0?h:Height;}}
    internal static Rectangle VirtualBounds{get{return new Rectangle(VirtualX,VirtualY,VirtualWidth,VirtualHeight);}}
    internal static void SetMonitorCalibration(string deviceName,int dx,int dy,double dpiScale,double lastErrorPx){
        if(String.IsNullOrWhiteSpace(deviceName))return;
        dx=Math.Max(-64,Math.Min(64,dx));
        dy=Math.Max(-64,Math.Min(64,dy));
        if(dpiScale<0.5||dpiScale>5.0)dpiScale=1.0;
        lock(calLock){
            monitorOffsets[deviceName.Trim()]=new MonitorCalibration{
                DeviceName=deviceName.Trim(),OffsetX=dx,OffsetY=dy,DpiScale=dpiScale,LastErrorPx=Math.Max(0,lastErrorPx)
            };
        }
    }
    internal static MonitorCalibration GetMonitorCalibration(string deviceName){
        if(String.IsNullOrWhiteSpace(deviceName))return null;
        lock(calLock){
            MonitorCalibration cal;
            if(!monitorOffsets.TryGetValue(deviceName.Trim(),out cal)||cal==null)return null;
            return new MonitorCalibration{DeviceName=cal.DeviceName,OffsetX=cal.OffsetX,OffsetY=cal.OffsetY,DpiScale=cal.DpiScale,LastErrorPx=cal.LastErrorPx};
        }
    }
    internal static void ClearMonitorCalibrations(){lock(calLock){monitorOffsets.Clear();}}
    internal static Dictionary<string,string> ExportMonitorOffsets(){
        lock(calLock){
            var d=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach(var kv in monitorOffsets)if(kv.Value!=null)d[kv.Key]=kv.Value.FormatValue();
            return d;
        }
    }
    internal static void ImportMonitorOffsets(IDictionary<string,string> map){
        lock(calLock){
            monitorOffsets.Clear();
            if(map==null)return;
            foreach(var kv in map){
                if(String.IsNullOrWhiteSpace(kv.Key))continue;
                var cal=MonitorCalibration.Parse(kv.Key,kv.Value);
                if(cal!=null)monitorOffsets[kv.Key.Trim()]=cal;
            }
        }
    }
    internal static Point ApplyCalibrationOffset(Point pt){
        var mon=MonitorAtPoint(pt);
        var cal=GetMonitorCalibration(mon.DeviceName);
        if(cal==null||(cal.OffsetX==0&&cal.OffsetY==0))return pt;
        int nx=pt.X+cal.OffsetX;
        int ny=pt.Y+cal.OffsetY;
        if(mon.Bounds.Width>0&&mon.Bounds.Height>0){
            nx=Math.Max(mon.Bounds.Left,Math.Min(mon.Bounds.Right-1,nx));
            ny=Math.Max(mon.Bounds.Top,Math.Min(mon.Bounds.Bottom-1,ny));
        }
        return new Point(nx,ny);
    }
    internal static Point VirtualAbsolute(int x,int y,Rectangle virtualBounds){
        int vw=Math.Max(2,virtualBounds.Width),vh=Math.Max(2,virtualBounds.Height);
        int ax=Math.Max(0,Math.Min(65535,(int)Math.Round((x-virtualBounds.X)*65535.0/(vw-1))));
        int ay=Math.Max(0,Math.Min(65535,(int)Math.Round((y-virtualBounds.Y)*65535.0/(vh-1))));
        return new Point(ax,ay);
    }
    internal static Point VirtualAbsoluteToScreen(int ax,int ay,Rectangle virtualBounds){
        int vw=Math.Max(2,virtualBounds.Width),vh=Math.Max(2,virtualBounds.Height);
        int x=virtualBounds.X+(int)Math.Round(Math.Max(0,Math.Min(65535,ax))*(vw-1)/65535.0);
        int y=virtualBounds.Y+(int)Math.Round(Math.Max(0,Math.Min(65535,ay))*(vh-1)/65535.0);
        return new Point(x,y);
    }
    internal static void NormToScreenPoint(int nx,int ny,Rectangle region,out Point pt){
        NormToScreenPoint(nx,ny,region,false,out pt);
    }
    internal static void NormToScreenPoint(int nx,int ny,Rectangle region,bool applyOffset,out Point pt){
        if(region.Width<=0||region.Height<=0){pt=new Point(region.X,region.Y);return;}
        int cx=Math.Max(0,Math.Min(1000,nx));
        int cy=Math.Max(0,Math.Min(1000,ny));
        int px=region.X+(int)Math.Round(cx*Math.Max(0,region.Width-1)/1000.0);
        int py=region.Y+(int)Math.Round(cy*Math.Max(0,region.Height-1)/1000.0);
        px=Math.Max(region.Left,Math.Min(region.Right-1,px));
        py=Math.Max(region.Top,Math.Min(region.Bottom-1,py));
        pt=new Point(px,py);
        if(applyOffset)pt=ApplyCalibrationOffset(pt);
    }
    internal static Point ScreenToNormPoint(Point pt,Rectangle region){
        if(region.Width<=0||region.Height<=0)return new Point(0,0);
        int nx=Math.Max(0,Math.Min(1000,(int)Math.Round((pt.X-region.X)*1000.0/Math.Max(1,region.Width-1))));
        int ny=Math.Max(0,Math.Min(1000,(int)Math.Round((pt.Y-region.Y)*1000.0/Math.Max(1,region.Height-1))));
        return new Point(nx,ny);
    }
    internal static int MapNormRoundTrip(int x,int y,Rectangle region,double dpiScale,out Point mappedScreen,out Point mappedNorm){
        double scale=dpiScale>0?dpiScale:1.0;
        // Validate DIP round-trip (ensures zero drift from DPI virtualization) and 0..1000 norm round-trip.
        int dipErrX=Math.Abs((int)Math.Round(((x-region.X)/scale)*scale)-(x-region.X));
        int dipErrY=Math.Abs((int)Math.Round(((y-region.Y)/scale)*scale)-(y-region.Y));
        mappedNorm=ScreenToNormPoint(new Point(x,y),region);
        NormToScreenPoint(mappedNorm.X,mappedNorm.Y,region,false,out mappedScreen);
        int normErr=Math.Max(Math.Abs(mappedScreen.X-x),Math.Abs(mappedScreen.Y-y));
        return Math.Max(normErr,Math.Max(dipErrX,dipErrY));
    }
    static Point ClampToClipAndVirtual(Point pt){
        Rectangle vb=VirtualBounds;
        int x=Math.Max(vb.Left,Math.Min(vb.Right-1,pt.X));
        int y=Math.Max(vb.Top,Math.Min(vb.Bottom-1,pt.Y));
        try{
            Bounds clip;
            if(GetClipCursor(out clip)){
                var cr=Rectangle.FromLTRB(clip.Left,clip.Top,clip.Right,clip.Bottom);
                if(cr.Width>0&&cr.Height>0&&cr.IntersectsWith(vb)){
                    x=Math.Max(cr.Left,Math.Min(cr.Right-1,x));
                    y=Math.Max(cr.Top,Math.Min(cr.Bottom-1,y));
                }
            }
        }catch(Exception){}
        return new Point(x,y);
    }
    [StructLayout(LayoutKind.Sequential)]struct Last {internal uint size,time;}
    // x64 INPUT union. Keyboard and mouse packets both occupy 40 bytes.
    [StructLayout(LayoutKind.Explicit,Size=40)]struct Input{
        [FieldOffset(0)]internal uint type;
        [FieldOffset(8)]internal int dx;
        [FieldOffset(12)]internal int dy;
        [FieldOffset(8)]internal ushort key;
        [FieldOffset(10)]internal ushort scan;
        [FieldOffset(12)]internal uint keyFlags;
        [FieldOffset(16)]internal int delta;
        [FieldOffset(20)]internal uint mouseFlags;
    }
    static Input MouseMoveAbs(Point p){
        Rectangle vb=VirtualBounds;
        Point abs=VirtualAbsolute(p.X,p.Y,vb);
        return new Input{type=0,dx=abs.X,dy=abs.Y,mouseFlags=MOUSEEVENTF_MOVE|MOUSEEVENTF_ABSOLUTE|MOUSEEVENTF_VIRTUALDESK};
    }
    static Input MouseButtonAbs(Point p,uint buttonFlag){
        Rectangle vb=VirtualBounds;
        Point abs=VirtualAbsolute(p.X,p.Y,vb);
        return new Input{type=0,dx=abs.X,dy=abs.Y,mouseFlags=MOUSEEVENTF_MOVE|buttonFlag|MOUSEEVENTF_ABSOLUTE|MOUSEEVENTF_VIRTUALDESK};
    }
    static void Send(params Input[] a){
        EnsureThreadDpiV2();
        uint written=SendInput((uint)a.Length,a,Marshal.SizeOf(typeof(Input)));
        if(written!=(uint)a.Length)throw new Exception("Windows accepted "+written+"/"+a.Length+" input events (code "+Marshal.GetLastWin32Error()+"). Open PagatiDive normally from File Explorer and focus a non-elevated window on the unlocked desktop.");
    }
    internal static string AppName(IntPtr h){
        uint id;GetWindowThreadProcessId(h,out id);
        if(id==0)return "";
        try{using(var p=Process.GetProcessById((int)id))return p.ProcessName;}catch(Exception){return "";}
    }
    internal static bool Mine(IntPtr h){uint pid;GetWindowThreadProcessId(h,out pid);return pid==Process.GetCurrentProcess().Id;}
    internal static int Width{get{EnsureThreadDpiV2();return GetSystemMetrics(0);}}
    internal static int Height{get{EnsureThreadDpiV2();return GetSystemMetrics(1);}}
    static bool Blank(Bitmap bmp){
        int w=bmp.Width,h=bmp.Height;
        if(w<1||h<1)return true;
        var fmt=bmp.PixelFormat;
        int bpp=Image.GetPixelFormatSize(fmt)/8;
        if(bpp<3){
            int color=bmp.GetPixel(0,0).ToArgb();
            for(int x=0;x<30;x++)for(int y=0;y<24;y++)if(bmp.GetPixel(x*w/30,y*h/24).ToArgb()!=color)return false;
            return true;
        }
        var data=bmp.LockBits(new Rectangle(0,0,w,h),ImageLockMode.ReadOnly,fmt);
        try{
            int absStride=Math.Abs(data.Stride);
            byte[] first=new byte[bpp];
            Marshal.Copy(data.Scan0,first,0,bpp);
            byte b0=first[0],g0=first[1],r0=first[2],a0=bpp>=4?first[3]:(byte)255;
            byte[] row=new byte[absStride];
            for(int sy=0;sy<24;sy++){
                int y=sy*h/24;
                IntPtr line=IntPtr.Add(data.Scan0,data.Stride>0?y*data.Stride:(h-1-y)*absStride);
                Marshal.Copy(line,row,0,absStride);
                for(int sx=0;sx<30;sx++){
                    int idx=(sx*w/30)*bpp;
                    if(row[idx]!=b0||row[idx+1]!=g0||row[idx+2]!=r0||(bpp>=4&&row[idx+3]!=a0))return false;
                }
            }
            return true;
        }finally{bmp.UnlockBits(data);}
    }
    internal static Bitmap CaptureBitmap(WindowRef target,Rectangle bounds){
        EnsureThreadDpiV2();
        if(target==null&&bounds.IsEmpty)bounds=TargetMonitorBounds();
        int w=bounds.Width,h=bounds.Height;
        if(w<8||h<8)return null;
        var bmp=new Bitmap(w,h,PixelFormat.Format24bppRgb);
        try{
            using(var g=Graphics.FromImage(bmp)){
                if(target==null)g.CopyFromScreen(bounds.X,bounds.Y,0,0,bmp.Size,CopyPixelOperation.SourceCopy);
                else target.Paint(g,bounds);
            }
            if(target!=null&&Blank(bmp)){
                using(var g=Graphics.FromImage(bmp))target.Paint(g,bounds,0);
            }
            return bmp;
        }catch(Exception){
            bmp.Dispose();
            throw;
        }
    }
    static void DrawCoordRuler(Bitmap img){
        if(img==null||img.Width<240||img.Height<180)return;
        try{
            using(var g=Graphics.FromImage(img)){
                g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                int w=img.Width,h=img.Height;
                using(var barBrush=new SolidBrush(Color.FromArgb(145,8,12,20)))
                using(var tickPen=new Pen(Color.FromArgb(190,125,211,252),1f))
                using(var hairPen=new Pen(Color.FromArgb(38,56,189,248),1f))
                using(var textBrush=new SolidBrush(Color.FromArgb(225,224,242,254)))
                using(var font=new Font("Segoe UI",Math.Max(7f,Math.Min(9f,w/175f)),FontStyle.Bold)){
                    // Subtle 0..1000 border ticks on top and left rims (only on the AI JPEG copy).
                    g.FillRectangle(barBrush,0,0,w,14);
                    g.FillRectangle(barBrush,0,14,22,h-14);
                    for(int n=50;n<1000;n+=50){
                        int px=(int)Math.Round(n*(w-1)/1000.0);
                        int py=(int)Math.Round(n*(h-1)/1000.0);
                        bool major=n%100==0;
                        g.DrawLine(tickPen,px,0,px,major?7:4);
                        g.DrawLine(tickPen,0,py,major?7:4,py);
                        if(major){
                            string lbl=n.ToString();
                            if(px>26&&px<w-24)g.DrawString(lbl,font,textBrush,px-9,1);
                            if(py>18&&py<h-14)g.DrawString(lbl,font,textBrush,2,py-6);
                        }
                    }
                    // Faint + crosshairs at 250 / 500 / 750 for fast visual triangulation.
                    int[] marks=new[]{250,500,750};
                    for(int i=0;i<marks.Length;i++)for(int j=0;j<marks.Length;j++){
                        int cx=(int)Math.Round(marks[i]*(w-1)/1000.0);
                        int cy=(int)Math.Round(marks[j]*(h-1)/1000.0);
                        g.DrawLine(hairPen,cx-10,cy,cx+10,cy);
                        g.DrawLine(hairPen,cx,cy-10,cx,cy+10);
                    }
                }
            }
        }catch(Exception){}
    }
    string EncodeJpeg(Bitmap output,long quality){
        using(var buf=new MemoryStream()){
            var codec=ImageCodecInfo.GetImageEncoders().FirstOrDefault(c=>c.FormatID==ImageFormat.Jpeg.Guid);
            if(codec!=null){
                using(var ep=new EncoderParameters(1)){
                    ep.Param[0]=new EncoderParameter(System.Drawing.Imaging.Encoder.Quality,quality);
                    output.Save(buf,codec,ep);
                }
            }else output.Save(buf,ImageFormat.Jpeg);
            return Convert.ToBase64String(buf.ToArray());
        }
    }
    bool RefineClickWithZoomShot(string goal,Step a,Rectangle bounds){
        if(a==null||MockModel!=null||MockInput!=null||Selection==null||Selection.Direct)return false;
        if(a.Pair||a.X<0||!a.Region.IsEmpty)return false;
        if(!(a.Kind=="click"||a.Kind=="double click"||a.Kind=="right click"||a.Kind=="type"))return false;
        Point guess=a.Exact.HasValue?a.Exact.Value:At(a.X,a.Y);
        const int half=180;
        int left=Math.Max(bounds.Left,Math.Min(bounds.Right-half*2,guess.X-half));
        int top=Math.Max(bounds.Top,Math.Min(bounds.Bottom-half*2,guess.Y-half));
        int cw=Math.Min(half*2,bounds.Width),ch=Math.Min(half*2,bounds.Height);
        if(cw<80||ch<80)return false;
        var cropRect=new Rectangle(left,top,cw,ch);
        try{
            using(var crop=CaptureBitmap(Target,cropRect)){
                if(crop==null||Blank(crop))return false;
                DrawCoordRuler(crop);
                using(var g=Graphics.FromImage(crop))
                using(var red=new Pen(Color.FromArgb(220,244,63,94),2f)){
                    int gx=guess.X-cropRect.X,gy=guess.Y-cropRect.Y;
                    g.DrawEllipse(red,gx-8,gy-8,16,16);
                    g.DrawLine(red,gx-15,gy,gx+15,gy);
                    g.DrawLine(red,gx,gy-15,gx,gy+15);
                }
                string reply=NextZoomCrop(goal,String.IsNullOrWhiteSpace(a.Label)?(a.Why??a.Kind):a.Label,EncodeJpeg(crop,88L));
                if(String.IsNullOrWhiteSpace(reply))return false;
                var m=Regex.Match(reply,@"\{[^{}]*\}");
                if(!m.Success)return false;
                var map=Json().Deserialize<Dictionary<string,object>>(m.Value);
                if(map==null)return false;
                if(map.ContainsKey("same")&&Convert.ToString(map["same"]).Equals("true",StringComparison.OrdinalIgnoreCase))return false;
                object ox,oy;
                if(!map.TryGetValue("x",out ox)||!map.TryGetValue("y",out oy))return false;
                double rx,ry;
                if(!double.TryParse(Convert.ToString(ox,System.Globalization.CultureInfo.InvariantCulture),System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out rx))return false;
                if(!double.TryParse(Convert.ToString(oy,System.Globalization.CultureInfo.InvariantCulture),System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out ry))return false;
                if(rx<0||rx>1000||ry<0||ry>1000)return false;
                int nx=cropRect.X+(int)Math.Round(rx*(cropRect.Width-1)/1000.0);
                int ny=cropRect.Y+(int)Math.Round(ry*(cropRect.Height-1)/1000.0);
                var refined=new Point(Math.Max(bounds.Left,Math.Min(bounds.Right-1,nx)),Math.Max(bounds.Top,Math.Min(bounds.Bottom-1,ny)));
                if(Math.Abs(refined.X-guess.X)<=180&&Math.Abs(refined.Y-guess.Y)<=180){
                    a.Exact=refined;
                    return true;
                }
            }
        }catch(Exception){}
        return false;
    }
    static string Capture(bool test,WindowRef target,Rectangle bounds){
        EnsureThreadDpiV2();
        if(target==null&&bounds.IsEmpty)bounds=TargetMonitorBounds();
        int w=bounds.Width,h=bounds.Height;
        if(w<50||h<50)throw new Exception("No display detected.");
        using(var bmp=CaptureBitmap(target,bounds)){
            if(bmp==null||Blank(bmp))throw new Exception("The display looks blank. Check the unlocked desktop and try a different app.");
            if(test)return "Windows read "+w+" x "+h+" pixels. The frame was discarded locally.";
            double ratio=Math.Min(1.0,1600.0/Math.Max(w,h));
            int nw=Math.Max(1,(int)Math.Round(w*ratio)),nh=Math.Max(1,(int)Math.Round(h*ratio));
            Bitmap output=bmp;
            Bitmap scaled=null;
            try{
                if(nw!=w||nh!=h){
                    scaled=new Bitmap(nw,nh,PixelFormat.Format24bppRgb);
                    using(var g=Graphics.FromImage(scaled)){
                        g.InterpolationMode=System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                        g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.HighQuality;
                        g.PixelOffsetMode=System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                        g.CompositingQuality=System.Drawing.Drawing2D.CompositingQuality.HighQuality;
                        g.DrawImage(bmp,new Rectangle(0,0,nw,nh),new Rectangle(0,0,w,h),GraphicsUnit.Pixel);
                    }
                    output=scaled;
                }
                DrawCoordRuler(output);
                using(var buf=new MemoryStream()){
                    var codec=ImageCodecInfo.GetImageEncoders().FirstOrDefault(c=>c.FormatID==ImageFormat.Jpeg.Guid);
                    if(codec!=null){
                        using(var ep=new EncoderParameters(1)){
                            ep.Param[0]=new EncoderParameter(System.Drawing.Imaging.Encoder.Quality,82L);
                            output.Save(buf,codec,ep);
                        }
                    }else output.Save(buf,ImageFormat.Jpeg);
                    return Convert.ToBase64String(buf.ToArray());
                }
            }finally{if(scaled!=null)scaled.Dispose();}
        }
    }
    static string FirstExisting(params string[] candidates){
        return candidates.FirstOrDefault(c=>!String.IsNullOrEmpty(c)&&File.Exists(c));
    }
    static string DefaultBrowserPath(){
        try{
            using(var uc=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\https\UserChoice")){
                string progId=uc==null?null:uc.GetValue("ProgId") as string;
                if(String.IsNullOrWhiteSpace(progId))return null;
                using(var cmd=Microsoft.Win32.Registry.ClassesRoot.OpenSubKey(progId+@"\shell\open\command")){
                    string raw=cmd==null?null:cmd.GetValue("") as string;
                    if(String.IsNullOrWhiteSpace(raw))return null;
                    raw=raw.Trim();
                    string exe=null;
                    if(raw.StartsWith("\"")){
                        int end=raw.IndexOf('"',1);
                        if(end>1)exe=raw.Substring(1,end-1);
                    }else{
                        int sp=raw.IndexOf(' ');
                        exe=sp>0?raw.Substring(0,sp):raw;
                    }
                    if(!String.IsNullOrWhiteSpace(exe)&&File.Exists(exe)&&Regex.IsMatch(Path.GetFileName(exe),@"(?i)^(?:chrome|msedge|firefox|brave|vivaldi|opera|arc|waterfox|librewolf|chromium)\.exe$"))
                        return exe;
                }
            }
        }catch(Exception){}
        return null;
    }
    static ProcessStartInfo LaunchSpec(string name){
        string sys=Environment.SystemDirectory,win=Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        pf=Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),pf86=Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        roaming=Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var paths=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase){
            {"notepad",sys+@"\notepad.exe"},{"calculator",sys+@"\calc.exe"},{"paint",sys+@"\mspaint.exe"},
            {"file explorer",win+@"\explorer.exe"},{"explorer",win+@"\explorer.exe"},{"task manager",sys+@"\taskmgr.exe"},
            {"command prompt",sys+@"\cmd.exe"},{"cmd",sys+@"\cmd.exe"},{"powershell",sys+@"\WindowsPowerShell\v1.0\powershell.exe"},
            {"terminal",local+@"\Microsoft\WindowsApps\wt.exe"},{"windows terminal",local+@"\Microsoft\WindowsApps\wt.exe"},
            {"snipping tool",sys+@"\SnippingTool.exe"},{"control panel",sys+@"\control.exe"},
            {"edge",FirstExisting(pf86+@"\Microsoft\Edge\Application\msedge.exe",pf+@"\Microsoft\Edge\Application\msedge.exe")},
            {"chrome",FirstExisting(pf+@"\Google\Chrome\Application\chrome.exe",pf86+@"\Google\Chrome\Application\chrome.exe",local+@"\Google\Chrome\Application\chrome.exe")},
            {"firefox",FirstExisting(pf+@"\Mozilla Firefox\firefox.exe",pf86+@"\Mozilla Firefox\firefox.exe")},
            {"brave",FirstExisting(pf+@"\BraveSoftware\Brave-Browser\Application\brave.exe",local+@"\BraveSoftware\Brave-Browser\Application\brave.exe")},
            {"vivaldi",FirstExisting(local+@"\Vivaldi\Application\vivaldi.exe",pf+@"\Vivaldi\Application\vivaldi.exe")},
            {"arc",FirstExisting(local+@"\Arc\Arc.exe")},
            {"vs code",FirstExisting(local+@"\Programs\Microsoft VS Code\Code.exe",pf+@"\Microsoft VS Code\Code.exe",pf86+@"\Microsoft VS Code\Code.exe")},
            {"spotify",FirstExisting(roaming+@"\Spotify\Spotify.exe",local+@"\Microsoft\WindowsApps\Spotify.exe")},
            {"whatsapp",FirstExisting(local+@"\WhatsApp\WhatsApp.exe",local+@"\Microsoft\WindowsApps\WhatsApp.exe")},
            {"slack",FirstExisting(local+@"\slack\slack.exe")},
            {"telegram",FirstExisting(roaming+@"\Telegram Desktop\Telegram.exe")},
            {"teams",FirstExisting(local+@"\Microsoft\Teams\current\Teams.exe",local+@"\Microsoft\WindowsApps\ms-teams.exe")},
            {"word",pf+@"\Microsoft Office\root\Office16\WINWORD.EXE"},{"excel",pf+@"\Microsoft Office\root\Office16\EXCEL.EXE"},
            {"powerpoint",pf+@"\Microsoft Office\root\Office16\POWERPNT.EXE"}};
        var webAliases=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase){
            {"youtube music","https://music.youtube.com"},{"yt music","https://music.youtube.com"},
            {"youtube","https://www.youtube.com"},{"yt","https://www.youtube.com"},
            {"spotify","https://open.spotify.com"},{"gmail","https://mail.google.com"},
            {"whatsapp","https://web.whatsapp.com"},{"whatsapp web","https://web.whatsapp.com"},
            {"slack","https://app.slack.com"},{"discord","https://discord.com/app"},
            {"telegram","https://web.telegram.org"},{"teams","https://teams.microsoft.com"},
            {"google","https://www.google.com"},
            {"google forms","https://docs.google.com/forms"},{"forms","https://docs.google.com/forms"},
            {"google docs","https://docs.google.com/document"},{"docs","https://docs.google.com/document"},
            {"google sheets","https://docs.google.com/spreadsheets"},{"sheets","https://docs.google.com/spreadsheets"},
            {"google drive","https://drive.google.com"},{"drive","https://drive.google.com"}
        };
        string rawTrim=(name??"").Trim().TrimEnd('.');
        string k=Regex.Replace(rawTrim.ToLowerInvariant(),@"^(microsoft |google )|\.exe$","").Replace("visual studio code","vs code").Trim();
        if(k=="settings"||k=="windows settings"||k=="ms-settings:"){
            return new ProcessStartInfo("ms-settings:"){UseShellExecute=true};
        }
        string path,args="";
        if(new[]{"downloads","pictures","documents","desktop","music","videos"}.Contains(k)){
            string dir=SessionMemory.ResolveKnownPath(k);
            if(String.IsNullOrEmpty(dir)||!Directory.Exists(dir))throw new Exception("Folder unavailable.");
            path=paths["explorer"];args=Quote(dir);
        }else if(paths.TryGetValue(k,out path)&&!String.IsNullOrEmpty(path)&&File.Exists(path)){
        }else{
            string aliasUrl;
            if(webAliases.TryGetValue(k,out aliasUrl))name=aliasUrl;
            else name=rawTrim;
            if(!name.StartsWith("https://",StringComparison.OrdinalIgnoreCase)&&Regex.IsMatch(name,@"(?i)\.(exe|cmd|bat|msi|ps1|vbs|js|scr)$"))throw new Exception("Use a supported app name.");
            Uri u;
            if(name.Any(c=>Char.IsWhiteSpace(c)||Char.IsControl(c)||"\"\\<>".Contains(c))||
               !Uri.TryCreate(name.Contains("://")?name:"https://"+name,UriKind.Absolute,out u)||u.Scheme!="https"||u.UserInfo!=""||!u.Host.Contains(".")||u.Host.EndsWith("."))
                throw new Exception("Choose a supported app, folder or HTTPS website.");
            path=DefaultBrowserPath()??new[]{"chrome","edge","firefox","brave","vivaldi","arc"}.Select(b=>paths[b]).FirstOrDefault(p=>!String.IsNullOrEmpty(p)&&File.Exists(p));
            if(String.IsNullOrEmpty(path))throw new Exception("No supported web browser was found on this PC.");
            args=Quote(u.AbsoluteUri);
        }
        if(String.IsNullOrEmpty(path)||!File.Exists(path))throw new Exception("App unavailable in its usual installation folder.");
        var info=new ProcessStartInfo(path,args){UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(path)};
        foreach(string v in info.EnvironmentVariables.Keys.Cast<string>().ToArray())
            if(Regex.IsMatch(v,"(?i)KEY|TOKEN|SECRET|PASSWORD|FREEFALL|PAGATIDIVE"))info.EnvironmentVariables.Remove(v);
        return info;
    }
    uint LastInput(){Last a=new Last{size=8};if(!GetLastInputInfo(ref a))throw new Exception("Cannot check manual takeover.");return a.time;}
    internal volatile bool paused;
    internal SessionMemory Memory;
    internal Action<string> Activity;
    void WaitMs(int ms){while(ms>0){CheckStop();Thread.Sleep(Math.Min(30,ms));ms-=30;}CheckStop();}
    internal Action<Point> Uncover;
    internal Point? ReviewPoint;
    internal IntPtr ReturnTo;
    internal IntPtr ExpectedFocus;
    internal Step ChosenMatch;
    internal IntPtr LastDestination;
    static bool Blocked(string name){
        // Keep only Windows secure-desktop / credential UI processes blocked;
        // regular desktop apps and terminals are allowed (Windows still enforces UIPI).
        return Regex.IsMatch(name,@"(?i)^(consent|credentialuibroker|winlogon|logonui)$");
    }
    static bool ModifiersHeld(){
        return new[]{16,17,18,91,92,1,2}.Any(k=>GetAsyncKeyState(k)<0);
    }
    void WaitKeysReleased(int maxMs=650){
        int waited=0;
        while(ModifiersHeld()&&waited<maxMs){WaitMs(25);waited+=25;}
    }
    void Guard(IntPtr h,bool requireFocus=true,bool waitKeys=false){
        CheckStop();
        if(paused||Stale)throw new OperationCanceledException("Paused before input. Review the screen and retry.");
        if(requireFocus&&(GetForegroundWindow()!=h||Mine(h)||h==IntPtr.Zero))throw new Exception("The focused window changed. Focus the intended app and retry.");
        if(waitKeys)WaitKeysReleased();
        if(ModifiersHeld())throw new Exception("Release mouse buttons and modifier keys, then retry.");
    }
    static int Pixel(int n,int size){return (int)Math.Round(Math.Max(0,Math.Min(1000,n))*Math.Max(0,size-1)/1000.0);}
    static void CheckWindow(Point pt,IntPtr h){
        if(!VirtualBounds.Contains(pt))throw new Exception("The target is outside the connected displays.");
        var hit=WindowAt(pt);
        if(hit==IntPtr.Zero||Mine(hit)||hit!=h)throw new Exception("Another window covers this location. Reveal the target and retry.");
    }
    Point RecenterClick(Step a,IntPtr h,Rectangle scanBounds){
        if(a==null)return Point.Empty;
        Point initial=a.Exact.HasValue?a.Exact.Value:(a.X>=0?At(a.X,a.Y):Point.Empty);
        if(a.SkipSnap||MockInput!=null||MockModel!=null||initial.IsEmpty)return initial;
        if(!a.Region.IsEmpty)return Center(a.Region);
        string label=CleanLabel(!String.IsNullOrWhiteSpace(a.Label)?a.Label:a.AccessibleName);
        if(label.Length<2||label.Length>65)return initial;
        if(scanBounds.IsEmpty)scanBounds=area;
        int maxDx=Math.Min(90,Math.Max(36,(int)(scanBounds.Width*0.04)));
        int maxDy=Math.Min(65,Math.Max(28,(int)(scanBounds.Height*0.035)));
        Step uiaBest=null,ocrBest=null;
        try{
            var hits=ResolveFast(h,label,Target==null);
            if(hits.Count>0){
                var near=hits.Where(x=>
                    x.Region.Width<=scanBounds.Width*0.50&&x.Region.Height<=scanBounds.Height*0.22&&
                    (x.Region.Contains(initial)||(Math.Abs(Center(x.Region).X-initial.X)<=maxDx&&Math.Abs(Center(x.Region).Y-initial.Y)<=maxDy))
                ).ToList();
                if(near.Count>0)uiaBest=near.OrderBy(x=>x.Region.Contains(initial)?0:1).ThenBy(x=>Math.Pow(Center(x.Region).X-initial.X,2)+Math.Pow(Center(x.Region).Y-initial.Y,2)).First();
            }
        }catch(Exception){}
        try{
            if(uiaBest==null&&scanBounds.Width>=40&&scanBounds.Height>=30){
                ocrBest=OcrLocateCore(Target,scanBounds,label,initial);
                if(ocrBest!=null){
                    var oc=Center(ocrBest.Region);
                    bool huge=ocrBest.Region.Width>scanBounds.Width*0.50||ocrBest.Region.Height>scanBounds.Height*0.22;
                    if(huge||(!ocrBest.Region.Contains(initial)&&(Math.Abs(oc.X-initial.X)>maxDx||Math.Abs(oc.Y-initial.Y)>maxDy)))ocrBest=null;
                }
            }
        }catch(Exception){}
        // Prefer structural UIA bounding-box center over OCR when available.
        var chosen=uiaBest??ocrBest;
        if(chosen==null||chosen.Region.IsEmpty)return initial;
        Point c=Center(chosen.Region);
        if(!VirtualBounds.Contains(c))return initial;
        a.Region=chosen.Region;
        if(chosen.Anchor!=null)a.Anchor=chosen.Anchor;
        if(!String.IsNullOrEmpty(chosen.AccessibleName))a.AccessibleName=chosen.AccessibleName;
        a.Exact=c;
        return c;
    }
    static bool Near(Point a,Point b,int tolerance=4){
        return Math.Abs(a.X-b.X)<=tolerance&&Math.Abs(a.Y-b.Y)<=tolerance;
    }
    static readonly SemaphoreSlim anchorGate=new SemaphoreSlim(2);
    static void ValidateAnchor(Step a,Point pt){
        if(a.Anchor!=null){
            bool isPassword=false,ok=false;
            if(anchorGate.Wait(0)){
                try{
                    var check=Task.Run(()=>{
                        try{
                            var v=a.Anchor.Current;
                            bool pwd=v.IsPassword;
                            bool match=!v.IsOffscreen&&!pwd&&v.BoundingRectangle.Contains(pt.X,pt.Y)&&
                                String.Equals((v.Name??"").Replace("&","").Trim(),a.AccessibleName,StringComparison.OrdinalIgnoreCase);
                            return Tuple.Create(pwd,match);
                        }catch(Exception){return Tuple.Create(false,false);}
                        finally{anchorGate.Release();}
                    });
                    if(Task.WaitAny(new Task[]{check},1200)>=0){
                        var r=check.GetAwaiter().GetResult();
                        isPassword=r.Item1;ok=r.Item2;
                    }
                }catch(Exception){ok=false;}
            }
            if(isPassword)throw new Exception("Please enter credentials yourself.");
            if(!ok&&a.X<0)throw new Exception("The control moved or changed. Find it again before clicking.");
        }else if(!a.Region.IsEmpty&&StartLabel(a.Label)&&!StartBox().Contains(pt)&&a.X<0)throw new Exception("Start moved. Try the command again.");
    }
    internal Action<Step,Point,Point?> ActionVisual;
    bool GlideTo(Point target){
        EnsureThreadDpiV2();
        target=ClampToClipAndVirtual(target);
        Point start;
        if(!GetCursorPos(out start)){
            if(!SetCursorPos(target.X,target.Y))SendInput(1,new[]{MouseMoveAbs(target)},Marshal.SizeOf(typeof(Input)));
            Point check;return GetCursorPos(out check)&&Near(check,target,6);
        }
        double dist=Math.Sqrt(Math.Pow(target.X-start.X,2)+Math.Pow(target.Y-start.Y,2));
        if(dist>=18){
            int duration=Math.Min(210,Math.Max(65,Delay/2));
            int steps=Math.Max(6,Math.Min(12,(int)(duration/14)));
            for(int i=1;i<=steps;i++){
                if(stopped||paused||Stale)return false;
                double t=(double)i/steps;
                double e=1-Math.Pow(1-t,3);
                int nx=(int)Math.Round(start.X+(target.X-start.X)*e);
                int ny=(int)Math.Round(start.Y+(target.Y-start.Y)*e);
                var pt=ClampToClipAndVirtual(new Point(nx,ny));
                if(!SetCursorPos(pt.X,pt.Y))SendInput(1,new[]{MouseMoveAbs(pt)},Marshal.SizeOf(typeof(Input)));
                WaitMs(Math.Max(6,duration/steps));
            }
        }
        bool moved=SetCursorPos(target.X,target.Y);
        Point landed;
        if(!moved||!GetCursorPos(out landed)||!Near(landed,target,2)){
            SendInput(1,new[]{MouseMoveAbs(target)},Marshal.SizeOf(typeof(Input)));
            WaitMs(8);
            moved=GetCursorPos(out landed)&&Near(landed,target,6);
        }
        return moved;
    }
    void ClickAt(Step a,IntPtr destination,Point p){
        EnsureThreadDpiV2();
        uint expectedPid;GetWindowThreadProcessId(destination,out expectedPid);
        Point calibrated=ClampToClipAndVirtual(ApplyCalibrationOffset(p));
        if(calibrated!=p){
            var calHit=WindowAt(calibrated);
            uint calPid;GetWindowThreadProcessId(calHit,out calPid);
            if(calHit!=IntPtr.Zero&&!Mine(calHit)&&calPid==expectedPid)p=calibrated;
            else p=ClampToClipAndVirtual(p);
        }else p=ClampToClipAndVirtual(p);
        if(Uncover!=null)Uncover(p);
        if(Target==null){
            var liveDest=WindowAt(p);
            uint livePid;GetWindowThreadProcessId(liveDest,out livePid);
            if(liveDest!=IntPtr.Zero&&!Mine(liveDest)&&!Blocked(AppName(liveDest))&&livePid==expectedPid)destination=liveDest;
        }
        CheckWindow(p,destination);
        if(ActionVisual!=null)ActionVisual(a,p,null);
        if(!GlideTo(p)){
            if(stopped||paused||Stale)throw new OperationCanceledException("Paused before input.");
            if(StandardClick(a,destination,p)){WaitMs(80);LastDestination=GetForegroundWindow();return;}
            throw new Exception("Pointer unavailable.");
        }
        WaitMs(22);
        CheckStop();if(paused||Stale)throw new OperationCanceledException("Paused before input.");
        if(a.Kind=="move")return;
        if(a.Kind.StartsWith("scroll")){
            if(Target==null){
                var liveDest=WindowAt(p);
                uint livePid;GetWindowThreadProcessId(liveDest,out livePid);
                if(liveDest!=IntPtr.Zero&&!Mine(liveDest)&&!Blocked(AppName(liveDest))&&livePid==expectedPid)destination=liveDest;
            }
            CheckWindow(p,destination);
            Point spos;
            if(!GetCursorPos(out spos)||!Near(spos,p)){
                SendInput(1,new[]{MouseMoveAbs(p)},Marshal.SizeOf(typeof(Input)));WaitMs(15);
                if(!GetCursorPos(out spos)||!Near(spos,p))throw new Exception("Pointer moved. Scroll cancelled.");
            }
            Send(new Input{type=0,mouseFlags=MOUSEEVENTF_WHEEL,delta=a.Kind=="scroll up"?360:-360});
            WaitMs(60);LastDestination=GetForegroundWindow();
            return;
        }
        uint down=a.Kind=="right click"?MOUSEEVENTF_RIGHTDOWN:a.Kind=="middle click"?MOUSEEVENTF_MIDDLEDOWN:MOUSEEVENTF_LEFTDOWN;
        for(int i=0;i<(a.Kind=="double click"?2:1);i++){
            if(i>0)WaitMs(70);
            CheckStop();if(paused||Stale)throw new OperationCanceledException("Paused before input.");
            if(Target==null){
                var liveDest=WindowAt(p);
                uint livePid;GetWindowThreadProcessId(liveDest,out livePid);
                if(liveDest!=IntPtr.Zero&&!Mine(liveDest)&&!Blocked(AppName(liveDest))&&livePid==expectedPid)destination=liveDest;
            }
            CheckWindow(p,destination);
            Point pos;
            if(!GetCursorPos(out pos)||!Near(pos,p)){
                SendInput(1,new[]{MouseMoveAbs(p)},Marshal.SizeOf(typeof(Input)));WaitMs(15);
                if(!GetCursorPos(out pos)||!Near(pos,p)){
                    if(i==0&&StandardClick(a,destination,p)){WaitMs(80);LastDestination=GetForegroundWindow();return;}
                    throw new Exception("Pointer moved. Click cancelled.");
                }
            }
            try{
                Send(MouseButtonAbs(p,down));
                WaitMs(20);
                Send(MouseButtonAbs(p,down*2));
            }catch(OperationCanceledException){
                SendInput(1,new[]{MouseButtonAbs(p,down*2)},Marshal.SizeOf(typeof(Input)));
                throw;
            }catch(Exception){
                SendInput(1,new[]{MouseButtonAbs(p,down*2)},Marshal.SizeOf(typeof(Input)));
                if(i==0&&StandardClick(a,destination,p)){WaitMs(80);LastDestination=GetForegroundWindow();return;}
                throw;
            }
        }
    }
    void Apply(Step a,IntPtr h,bool ai){
        ProcessStartInfo info=a.Kind=="open"?LaunchSpec(a.Text):null;
        Input[] keys=a.Kind=="press"?Combo(a.Text):null;
        if(Target!=null&&(info!=null||keys!=null&&SwitchesWindow(keys)))throw new Exception("App switching and system shortcuts require Primary display.");
        if(a.Kind=="type")ValidText(a.Text);
        Point p=new Point(),q=new Point();
        bool simulated=MockInput!=null;
        if(!simulated&&!a.Pointer&&info==null&&(h==IntPtr.Zero||Mine(h))){
            var fg=GetForegroundWindow();
            if(fg!=IntPtr.Zero&&!Mine(fg))h=fg;
        }
        bool typeWithTarget=a.Kind=="type"&&(a.Exact.HasValue||a.X>=0||a.Label!="");
        IntPtr destination=h;
        if(!simulated&&(a.Pointer||typeWithTarget)){
            Align(a,h,!ai&&a.Label!="");
            if(a.Exact.HasValue)p=a.Exact.Value;
            else if(a.X>=0)p=At(a.X,a.Y);
            else if(a.Pointer){
                if(a.Label!="")throw new Exception("No precise control found.");
                if(Activity!=null)Activity("Point at the target now  ·  2s");WaitMs(2000);
                if(!GetCursorPos(out p))throw new Exception("Pointer unavailable.");
            }
            if(a.Exact.HasValue||a.X>=0){
                if(!a.Pair&&a.Region.IsEmpty&&(!String.IsNullOrWhiteSpace(a.Label)||!String.IsNullOrWhiteSpace(a.AccessibleName))){
                    Rectangle scan=area;
                    if(Target==null&&h!=IntPtr.Zero&&!Mine(h)){
                        var winRect=Rectangle.Intersect(RectOf(h),area);
                        if(winRect.Width>=40&&winRect.Height>=30)scan=winRect;
                    }
                    p=RecenterClick(a,h,scan);
                }
                if(a.Pair)q=a.EndPoint??At(a.U,a.V);
                Rectangle vb=VirtualBounds;
                if(!area.Contains(p)||!vb.Contains(p)||a.Pair&&(!area.Contains(q)||!vb.Contains(q)))
                    throw new Exception("Target outside the selected area.");
                if(Uncover!=null){Uncover(p);if(a.Pair)Uncover(q);}
                destination=WindowAt(p);
                if(Target!=null&&Target.Handle!=destination)throw new Exception("That point is outside the selected window. Choose Primary display to click other apps.");
                CheckWindow(p,destination);
                if(a.Pair){
                    if(Target!=null)CheckWindow(q,destination);
                    else{
                        var endHit=WindowAt(q);
                        if(endHit==IntPtr.Zero||Mine(endHit))throw new Exception("Another window covers the drag destination.");
                    }
                }
                ValidateAnchor(a,p);
            }else typeWithTarget=false;
        }
        string target=simulated?"Practice window":AppName(destination);
        bool globalShortcut=keys!=null&&SwitchesWindow(keys)&&Target==null;
        if(info==null&&!simulated&&!globalShortcut&&(String.IsNullOrEmpty(target)||Mine(destination)||Blocked(target)))
            throw new Exception("Choose a normal, unlocked app. PagatiDive cannot operate its own window or a protected Windows prompt.");
        if(!simulated&&info==null&&!a.Pointer&&!typeWithTarget&&Target!=null&&ExpectedFocus!=IntPtr.Zero&&ExpectedFocus!=h)
            throw new Exception("Windows did not restore the requested app. Activate it first, then retry.");
        uint pid=0;if(!simulated)GetWindowThreadProcessId(destination,out pid);
        var originalEdit=simulated||a.Pointer||typeWithTarget||info!=null||globalShortcut?IntPtr.Zero:Focused(h);
        ReturnTo=h;
        if(Confirm!=null&&(ai||a.Pointer||a.Kind=="press"||a.Kind=="type")){
            string d=a.Description;
            if((a.Pointer||typeWithTarget)&&!simulated){
                d=a.Kind+" at pixel "+p.X+", "+p.Y+(a.Pair?" to "+q.X+", "+q.Y:"")+
                    (a.Label!=""?"\nControl  ·  "+a.Label:"")+(a.Why==""?"":"\n"+a.Why);
                ReviewPoint=p;
            }
            if(a.Kind=="type"&&a.Text.IndexOfAny(new[]{'\n','\r','\t'})>=0)d="This includes Enter or Tab and may submit a form or change focus.\n\n"+d;
            try{
                if(!Confirm("Target window  ·  "+target+"\n\n"+d))throw new Exception("Action declined.");
            }finally{ReviewPoint=null;}
            if(!simulated)WaitMs(60);
        }
        CheckStop();if(Stale)throw new Exception("Control request cancelled.");if(simulated){MockInput(a);return;}
        SameWindow();
        if(info!=null){
            using(var child=Process.Start(info)){}return;
        }
        if(!globalShortcut){
            uint now;GetWindowThreadProcessId(destination,out now);
            if(pid==0||pid!=now)throw new Exception("The destination changed. Input cancelled.");
        }
        Guard(h,!globalShortcut&&!a.Pointer&&!typeWithTarget||Target!=null,true);
        if(a.Pointer){
            ValidateAnchor(a,p);
            if(a.Kind=="drag"){
                p=ClampToClipAndVirtual(p);
                q=ClampToClipAndVirtual(q);
                if(ActionVisual!=null)ActionVisual(a,p,q);
                if(!GlideTo(p))throw new Exception("Pointer unavailable.");
                WaitMs(20);
                CheckStop();
                if(paused||Stale)throw new OperationCanceledException("Drag interrupted before start.");
                CheckWindow(p,destination);
                Point cur;
                if(!GetCursorPos(out cur)||!Near(cur,p)){
                    Send(MouseMoveAbs(p));WaitMs(15);
                    if(!GetCursorPos(out cur)||!Near(cur,p))throw new Exception("Pointer moved. Drag cancelled.");
                }
                Point lastDrag=p;
                Send(MouseButtonAbs(p,MOUSEEVENTF_LEFTDOWN));
                try{
                    WaitMs(20);
                    Rectangle vbDrag=VirtualBounds;
                    for(int i=1;i<=24;i++){
                        WaitMs(Math.Max(6,Delay/30));CheckStop();
                        if(paused||Stale)throw new Exception("Drag interrupted.");
                        if(Target!=null&&GetForegroundWindow()!=Target.Handle)throw new Exception("Drag interrupted.");
                        var next=ClampToClipAndVirtual(new Point(p.X+(int)Math.Round((q.X-p.X)*i/24.0),p.Y+(int)Math.Round((q.Y-p.Y)*i/24.0)));
                        if(!vbDrag.Contains(next))throw new Exception("Drag interrupted.");
                        var hit=WindowAt(next);
                        if(Target!=null){
                            if(hit!=destination){
                                uint hitPid;GetWindowThreadProcessId(hit,out hitPid);
                                // Permit layered drag-preview ghosts owned by the same process.
                                if(hit==IntPtr.Zero||Mine(hit)||hitPid!=pid)throw new Exception("Drag interrupted.");
                            }
                        }else if(Mine(hit))throw new Exception("Drag interrupted.");
                        lastDrag=next;
                        Send(MouseMoveAbs(next));
                    }
                }finally{
                    SendInput(1,new[]{MouseButtonAbs(lastDrag,MOUSEEVENTF_LEFTUP)},Marshal.SizeOf(typeof(Input)));
                }
                WaitMs(80);LastDestination=GetForegroundWindow();
                return;
            }
            ClickAt(a,destination,p);
        }else if(keys!=null){if(!EditAction(h,originalEdit,a,keys))SendChord(keys);}
        else if(a.Kind=="type"){
            if(typeWithTarget){
                var focusClick=new Step{Kind="click",Exact=p,Label=a.Label,Anchor=a.Anchor,AccessibleName=a.AccessibleName,Region=a.Region,Why=a.Why};
                ClickAt(focusClick,destination,p);
                // Poll briefly (up to 320 ms) so SPA search boxes and modals settle focus without crossing PIDs.
                IntPtr settled=IntPtr.Zero;
                for(int w=0;w<8;w++){
                    WaitMs(40);
                    var fgNow=GetForegroundWindow();
                    if(fgNow!=IntPtr.Zero&&!Mine(fgNow)){
                        uint fgPid;GetWindowThreadProcessId(fgNow,out fgPid);
                        if(fgPid!=pid)throw new Exception("Focus switched to another app before typing. Text was not sent.");
                        settled=fgNow;
                        if(Focused(fgNow)!=IntPtr.Zero||w>=3)break;
                    }
                }
                if(settled==IntPtr.Zero){
                    var fgFinal=GetForegroundWindow();
                    if(fgFinal!=IntPtr.Zero&&!Mine(fgFinal)){
                        uint fgPid;GetWindowThreadProcessId(fgFinal,out fgPid);
                        if(fgPid!=pid)throw new Exception("Focus switched to another app before typing. Text was not sent.");
                        settled=fgFinal;
                    }
                }
                if(settled!=IntPtr.Zero)h=settled;
                originalEdit=Focused(h);
            }
            SmartTypeText(h,originalEdit,a,a.ReplaceExisting,a.ShiftEnter,false);
        }
        else throw new Exception("Unsupported action.");
        WaitMs(100);LastDestination=GetForegroundWindow();
    }
    static void AppendAction(ref string actions,string entry){
        actions+="\n"+entry;
        if(actions.Length>12000)actions="[earlier steps trimmed]\n"+actions.Substring(actions.Length-11500);
    }
    int DrawBatch(List<Step> batch,IntPtr h,bool fake){
        var drawn=new List<Step>();
        foreach(var mItem in batch){
            try{
                if(!fake)Align(mItem,h,false);
                if(mItem.Visual&&mItem.X<0&&!mItem.Exact.HasValue)continue;
                if(Target!=null&&mItem.Region.IsEmpty)Rebase(mItem,area,Width,Height);
                drawn.Add(mItem);
            }catch(Exception){}
        }
        if(drawn.Count==0)throw new Exception("None of the requested screen marks could be placed.");
        if(MarkMany!=null)MarkMany(drawn);
        else if(Mark!=null)Mark(drawn[0]);
        return drawn.Count;
    }
    static string CleanClause(string s){
        string t=Regex.Replace((s??"").Trim(),@"(?i)^(?:please|kindly|can you|could you|just)\s+","").Trim();
        t=t.TrimEnd('.','!','?');
        if(t.Length==0)return "";
        if(Char.IsLower(t[0]))t=Char.ToUpperInvariant(t[0])+t.Substring(1);
        return t.Length>120?t.Substring(0,120).TrimEnd():t;
    }
    static bool IsContinuationPhrase(string goal){
        return Regex.IsMatch((goal??"").Trim(),@"(?i)^(?:continue|keep going|go on|finish(?: it| this| the task)?|resume|carry on|next step|aage karo|baki karo|pura karo|jaari rakho)[.!]?$|^(?:आगे\s*करो|बाकी\s*करो|पूरा\s*करो|जारी\s*रखो)[.।!]?$");
    }
    internal static List<string> DecomposeGoal(string goal){
        var steps=new List<string>();
        string raw=(goal??"").Trim();
        if(raw.Length==0)return steps;
        string norm=Regex.Replace(raw,@"(?i)^(?:please|kindly|can you|could you|would you|just)\s+","").Trim().TrimEnd('.','?');
        if(norm.Length==0)return steps;
        // Messaging flows (e.g. "open WhatsApp and send 'hi' to Rahul").
        var msg1=Regex.Match(norm,@"(?i)^(?:open|launch|go to|switch to)\s+(whatsapp|telegram|slack|discord|teams|microsoft teams|signal|messenger)\s*(?:,|;|and|then|\s+&\s+)\s*(?:send|message|msg|text|dm|reply(?:\s+to)?|write)\s+(.+)$");
        var msg2=Regex.Match(norm,@"(?i)^(?:send|message|msg|text|dm)\s+(.+?)\s+(?:on|in|via|using)\s+(whatsapp|telegram|slack|discord|teams|microsoft teams|signal|messenger)$");
        if(msg1.Success||msg2.Success){
            string app=(msg1.Success?msg1.Groups[1].Value:msg2.Groups[2].Value).Trim();
            string rest=(msg1.Success?msg1.Groups[2].Value:msg2.Groups[1].Value).Trim();
            string appLabel=CleanClause(app);
            string contact="",message="";
            var quotedTo=Regex.Match(rest,@"(?i)^[""']([^""']+)[""']\s+to\s+(.+)$");
            var toSaying=Regex.Match(rest,@"(?i)^(?:to\s+)?(.+?)\s+(?:saying|message|text|:)\s*[""']?(.+?)[""']?$");
            var plainTo=Regex.Match(rest,@"(?i)^(.+?)\s+to\s+(.+)$");
            if(quotedTo.Success){message=quotedTo.Groups[1].Value.Trim();contact=quotedTo.Groups[2].Value.Trim();}
            else if(toSaying.Success){contact=toSaying.Groups[1].Value.Trim();message=toSaying.Groups[2].Value.Trim();}
            else if(plainTo.Success){message=plainTo.Groups[1].Value.Trim().Trim('"','\'');contact=plainTo.Groups[2].Value.Trim();}
            else{contact=rest.Trim('"','\'');}
            steps.Add("Open "+appLabel);
            steps.Add("Wait and focus "+appLabel);
            steps.Add(contact.Length>0?"Search contact "+contact:"Search contact");
            steps.Add(contact.Length>0?"Open chat with "+contact:"Open chat");
            steps.Add(message.Length>0?"Focus message box and type \""+message+"\"":"Focus message box and type message");
            steps.Add("Send message and verify sent");
            return steps;
        }
        // Media flows (e.g. "open yt music and play kesariya").
        var media=Regex.Match(norm,@"(?i)^(?:open|launch|go to|switch to)\s+(youtube music|yt music|youtube|yt|spotify)\s*(?:,|;|and|then|\s+&\s+)\s*(?:search(?:\s+for)?|play|listen to|watch|find)\s+(.+)$");
        if(media.Success){
            string app=CleanClause(media.Groups[1].Value);
            string query=media.Groups[2].Value.Trim().Trim('"','\'');
            steps.Add("Open "+app);
            steps.Add("Wait and focus "+app);
            steps.Add(query.Length>0?"Search for "+query:"Search");
            steps.Add("Select matching result");
            steps.Add("Play and verify playback");
            return steps;
        }
        // Generic multi-clause decomposition (English, Hindi & Hinglish).
        if(!HasMultiClause(norm))return steps;
        string[] rawParts=Regex.Split(norm,@"(?i)\s*(?:;|\s+&\s+|\s*->\s*|,\s+|\band then\b|\bthen\b|\band\b|\baur\b|\bphir\b|\bfir\b|\buske baad\b|और|फिर|उसके\s+बाद|[\r\n]+)\s*");
        var clauses=new List<string>();
        foreach(string part in rawParts){
            string c=CleanClause(part);
            if(c.Length>=2)clauses.Add(c);
        }
        if(clauses.Count<2)return steps;
        for(int i=0;i<clauses.Count&&steps.Count<10;i++){
            string c=clauses[i];
            steps.Add(c);
            var openM=Regex.Match(c,@"(?i)^(?:open|launch|start)\s+(.+)$");
            if(openM.Success&&i+1<clauses.Count&&steps.Count<10){
                string nextLower=clauses[i+1].ToLowerInvariant();
                if(!nextLower.StartsWith("wait")&&!nextLower.StartsWith("focus")){
                    steps.Add("Wait and focus "+openM.Groups[1].Value.Trim());
                }
            }
        }
        if(steps.Count<10&&!steps.Any(s=>Regex.IsMatch(s,@"(?i)\b(?:verify|check|confirm)\b"))){
            steps.Add("Verify completion");
        }
        return steps;
    }
    static bool IsGenuineStopReason(string text){
        if(String.IsNullOrWhiteSpace(text))return false;
        return Regex.IsMatch(text,@"(?i)\b(?:which (?:one|contact|chat|account|person|file)|multiple (?:contacts|matches|chats|results)|please confirm|could not find|couldn['’]?t find|cannot find|not logged in|sign in|log in|password|purchase|payment|checkout|confirm (?:deletion|deleting|delete)|permanently delete|blocked|permission denied|ambiguous|unavailable|not installed|error|failed)\b");
    }
    static bool HasChecklistWork(List<PlanItem> items){
        if(items==null)return false;
        for(int i=0;i<items.Count;i++){
            if(!items[i].Done)return true;
        }
        return false;
    }
    static List<string> PendingFromList(List<PlanItem> items){
        var list=new List<string>();
        if(items==null)return list;
        for(int i=0;i<items.Count;i++){
            if(!items[i].Done)list.Add(items[i].Text);
        }
        return list;
    }
    static string ProgressFromList(List<PlanItem> items){
        if(items==null||items.Count==0)return "";
        int done=0;string firstPending="";
        for(int i=0;i<items.Count;i++){
            if(items[i].Done)done++;
            else if(firstPending.Length==0)firstPending=items[i].Text;
        }
        if(done>=items.Count)return "Done "+items.Count+"/"+items.Count;
        string shortPending=firstPending.Length>64?firstPending.Substring(0,61).TrimEnd()+"...":firstPending;
        return "Step "+(done+1)+"/"+items.Count+" · "+shortPending;
    }
    static bool MarkChecklistMatch(List<PlanItem> items,string needle){
        if(items==null||String.IsNullOrWhiteSpace(needle))return false;
        for(int i=0;i<items.Count;i++){
            if(items[i].Done)continue;
            if(items[i].Text.IndexOf(needle,StringComparison.OrdinalIgnoreCase)>=0){
                items[i].Done=true;
                return true;
            }
        }
        return false;
    }
    static bool IsChecklistItemDone(List<PlanItem> items,string needle){
        if(items==null)return false;
        for(int i=0;i<items.Count;i++){
            if(items[i].Text.IndexOf(needle,StringComparison.OrdinalIgnoreCase)>=0&&items[i].Done)return true;
        }
        return false;
    }
    void AdvanceChecklist(List<PlanItem> local,bool syncMemory,Step a){
        AdvanceChecklist(local,syncMemory,a,"");
    }
    void AdvanceChecklist(List<PlanItem> local,bool syncMemory,Step a,string openNote){
        if(local==null||local.Count==0||a==null)return;
        string matched=null;
        string whyLower=(a.Why??"").ToLowerInvariant();
        string lblLower=(a.Label??"").ToLowerInvariant();
        if(a.Kind=="open"){
            matched="open";
            if(!String.IsNullOrEmpty(openNote)&&openNote.IndexOf("Opened & focused",StringComparison.OrdinalIgnoreCase)>=0){
                if(MarkChecklistMatch(local,"focus")&&syncMemory&&Memory!=null)Memory.MarkPlanStepDone("focus");
            }
        }
        else if(a.Kind=="focus_window")matched="focus";
        else if(a.Kind=="type"){
            if(MarkChecklistMatch(local,"focus")&&syncMemory&&Memory!=null)Memory.MarkPlanStepDone("focus");
            bool searchPending=!IsChecklistItemDone(local,"search");
            bool msgStep=lblLower.Contains("message")||whyLower.Contains("message")||whyLower.Contains("reply")||whyLower.Contains("chat box");
            if(searchPending&&!msgStep){
                matched="search";
            }else if(!IsChecklistItemDone(local,"type")||!IsChecklistItemDone(local,"message")){
                if(!MarkChecklistMatch(local,"message")){
                    MarkChecklistMatch(local,"type");
                }else{
                    if(syncMemory&&Memory!=null)Memory.MarkPlanStepDone("message");
                }
                if(syncMemory&&Memory!=null)Memory.MarkPlanStepDone("type");
                if(a.PressEnter&&(a.Text.EndsWith("\n")||a.Text.EndsWith("\r"))&&IsChecklistItemDone(local,"chat")){
                    if(MarkChecklistMatch(local,"send")&&syncMemory&&Memory!=null)Memory.MarkPlanStepDone("send");
                }
                return;
            }
        }else if(a.Kind=="click"||a.Kind=="double click"){
            if(MarkChecklistMatch(local,"focus")&&syncMemory&&Memory!=null)Memory.MarkPlanStepDone("focus");
            if(whyLower.Contains("send")||lblLower.Contains("send")||lblLower.Contains("submit"))matched="send";
            else if(whyLower.Contains("play")||lblLower.Contains("play"))matched="play";
            else if(IsChecklistItemDone(local,"search")&&!IsChecklistItemDone(local,"chat"))matched="chat";
            else if(IsChecklistItemDone(local,"search")&&!IsChecklistItemDone(local,"select"))matched="select";
            else if(lblLower.Contains("search")||whyLower.Contains("search"))return;
        }else if(a.Kind=="press"){
            if(MarkChecklistMatch(local,"focus")&&syncMemory&&Memory!=null)Memory.MarkPlanStepDone("focus");
            string keyLower=(a.Text??"").ToLowerInvariant();
            if(keyLower.Contains("enter")||keyLower.Contains("return")){
                if((IsChecklistItemDone(local,"message")||IsChecklistItemDone(local,"type")||whyLower.Contains("send"))&&!IsChecklistItemDone(local,"send"))matched="send";
                else if(IsChecklistItemDone(local,"select")&&!IsChecklistItemDone(local,"play"))matched="play";
            }
        }
        if(matched!=null){
            if(MarkChecklistMatch(local,matched)&&syncMemory&&Memory!=null){
                Memory.MarkPlanStepDone(matched);
            }
        }
    }
    static string OpenTargetQuery(string target){
        string raw=(target??"").Trim();
        if(raw.Length==0)return "";
        string lower=raw.ToLowerInvariant();
        if(lower.Contains("music.youtube.com"))return "youtube music";
        if(lower.Contains("youtube.com"))return "youtube";
        if(lower.Contains("spotify.com"))return "spotify";
        if(lower.Contains("docs.google.com/forms"))return "forms";
        if(lower.Contains("mail.google.com"))return "gmail";
        if(lower.StartsWith("https://")||lower.StartsWith("http://")){
            Uri u;
            if(Uri.TryCreate(raw,UriKind.Absolute,out u)){
                string host=Regex.Replace(u.Host,@"^www\.","");
                int dot=host.IndexOf('.');
                return dot>0?host.Substring(0,dot):host;
            }
        }
        return Regex.Replace(raw,@"\.exe$","",RegexOptions.IgnoreCase).Trim();
    }
    string PollOpenedWindow(string targetName,IntPtr fgBefore,HashSet<IntPtr> existingHandles,bool fake){
        if(fake)return "";
        string query=OpenTargetQuery(targetName);
        const int pollMs=250,maxWaitMs=9000;
        int elapsed=0,stable=0;
        IntPtr lastHandle=IntPtr.Zero;
        WindowRef matched=null;
        while(elapsed<maxWaitMs){
            WaitMs(pollMs);
            elapsed+=pollMs;
            var wins=ListWindows();
            WindowRef candidate=query.Length>0?MatchWindow(wins,query):null;
            if(candidate==null){
                for(int i=0;i<wins.Count;i++){
                    var w=wins[i];
                    if(w==null||Blocked(w.Name)||existingHandles.Contains(w.Handle))continue;
                    candidate=w;break;
                }
            }
            if(candidate==null){
                IntPtr fgNow=GetForegroundWindow();
                if(fgNow!=IntPtr.Zero&&fgNow!=fgBefore&&!Mine(fgNow)){
                    candidate=wins.FirstOrDefault(w=>w.Handle==fgNow);
                }
            }
            if(candidate!=null){
                if(candidate.Handle==lastHandle){
                    stable++;
                    matched=candidate;
                    if(stable>=2)break;
                }else{
                    lastHandle=candidate.Handle;
                    matched=candidate;
                    stable=1;
                }
            }else{
                lastHandle=IntPtr.Zero;
                matched=null;
                stable=0;
            }
        }
        if(matched==null)return " [no matching window detected within 9s]";
        bool focused=GetForegroundWindow()==matched.Handle;
        if(Target==null&&!Mine(matched.Handle)){
            if(IsIconic(matched.Handle)){ShowWindow(matched.Handle,9);WaitMs(120);}
            if(!focused){
                SetForegroundWindow(matched.Handle);
                WaitMs(100);
                focused=GetForegroundWindow()==matched.Handle;
            }
        }
        string titleSafe=SessionMemory.Redact(matched.Title??"");
        return " — "+(focused?"Opened & focused ":"Opened ")+matched.Name+(titleSafe.Length>0?" ("+titleSafe+")":"")+(focused?"":" [Windows kept current foreground]");
    }
    internal void Native(string goal,string mode){
        bool ai=!Selection.Direct;
        const int maxSteps=45,maxFocusRetries=5,maxCriticRetries=2;
        try{
            title="Working";bool fake=MockModel!=null;
            if(fake&&MockInput==null)throw new Exception("Test input sink missing.");
            string actions="",previous="";int repeats=0,waits=0,focusRetries=0,criticRetries=0,step=0,consecutiveActionErrs=0,totalActionErrs=0;
            bool lastNoVisualChange=false;
            var recent=new List<string>();
            var localChecklist=new List<PlanItem>();
            bool goalIsMultiStep=false;
            if(ai&&mode=="drive"){
                var decomposed=DecomposeGoal(goal);
                if(decomposed.Count>=2){
                    goalIsMultiStep=true;
                    for(int i=0;i<decomposed.Count;i++){
                        localChecklist.Add(new PlanItem{Text=decomposed[i],Done=false});
                    }
                    if(Memory!=null)Memory.SetChecklist(decomposed);
                    if(Activity!=null)Activity(ProgressFromList(localChecklist));
                }else if(IsContinuationPhrase(goal)&&Memory!=null&&Memory.HasPendingPlanSteps){
                    goalIsMultiStep=true;
                    localChecklist=Memory.GetPlanSteps();
                }else if(Memory!=null){
                    Memory.ClearPlan();
                }
            }
            while(step<maxSteps){
                CheckStop();
                if(paused&&Activity!=null)Activity("Paused  ·  Resume when ready");
                while(paused)WaitMs(60);
                area=CurrentArea();if(Target!=null)SameWindow();
                IntPtr h=GetForegroundWindow();
                Step a;
                if(ai){
                    string progress=goalIsMultiStep?(Memory!=null&&Memory.PlanStepCount>0?Memory.PlanProgressText():ProgressFromList(localChecklist)):"";
                    if(Activity!=null)Activity((progress.Length>0?progress+"  ·  ":"")+"Looking…  ·  "+(step+1)+"/"+maxSteps);
                    string img=fake?"":Shot(false,Target,area);if(!fake)SameWindow();
                    CheckStop();
                    try{a=Step.Parse(Next(goal,mode,actions,img));}
                    catch(LocationError){
                        CheckStop();
                        if(!fake&&(paused||GetForegroundWindow()!=h))throw;
                        // One format correction on the same image, before any user input.
                        a=Step.Parse(Next(goal,mode,actions+"\nPrevious proposal had no usable position. Nothing executed. Use the exact control name as target or provide complete x,y in 0..1000. Use done if unsure.",img));
                    }
                }else{
                    if(ChosenMatch!=null)a=ChosenMatch;
                    else if(HasMultiClause(goal))throw new Exception("This looks like a multi-step task. Select a vision model so PagatiDive can complete every step.");
                    else a=Direct(goal);
                    if(a==null)throw new Exception("Try Open Notepad, Scroll down, Type hello, New tab, Show grid or select a vision model for more.");
                }
                CheckStop();
                if(a.Checklist!=null&&a.Checklist.Count>0&&ai&&mode=="drive"){
                    int pendingNow=PendingFromList(localChecklist).Count;
                    if(localChecklist.Count==0||a.Checklist.Count>=pendingNow){
                        localChecklist.Clear();
                        for(int i=0;i<a.Checklist.Count;i++)localChecklist.Add(new PlanItem{Text=a.Checklist[i],Done=false});
                        goalIsMultiStep=localChecklist.Count>=2||goalIsMultiStep;
                        if(Memory!=null)Memory.SetChecklist(a.Checklist);
                    }
                }
                if(Memory!=null){
                    if(a.Remember!=null)foreach(var fact in a.Remember)Memory.AddFact(fact);
                    if(!String.IsNullOrWhiteSpace(a.Plan))Memory.SetPlan(a.Plan);
                }
                if(a.Batch!=null&&a.Batch.Count>0&&mode=="guide"){
                    if(!fake)SameWindow();
                    DrawBatch(a.Batch,h,fake);
                    Add(a.Text.Length>0?a.Text:"Explanation drawn on screen. Use Clear marks to dismiss.");
                    title="Guide";return;
                }
                if(a.Kind=="done"){
                    if(ai&&mode=="drive"&&goalIsMultiStep&&HasChecklistWork(localChecklist)&&criticRetries<maxCriticRetries&&!IsGenuineStopReason(a.Text)){
                        criticRetries++;
                        var pending=PendingFromList(localChecklist);
                        string pendingJoined=String.Join(" | ",pending.Take(6).ToArray());
                        string criticMsg="[CRITIC GATE "+criticRetries+"/"+maxCriticRetries+"] Early completion rejected: unfinished checklist steps remain ("+pendingJoined+"). Verify completion against the entire original goal and the current screenshot, then execute the next remaining step instead of stopping early.";
                        Add("Critic check "+criticRetries+"/"+maxCriticRetries+": "+pending.Count+" step"+(pending.Count==1?"":"s")+" still pending — continuing.");
                        AppendAction(ref actions,criticMsg);
                        step++;
                        continue;
                    }
                    if(ai&&mode=="drive"&&goalIsMultiStep&&!IsGenuineStopReason(a.Text)){
                        for(int i=0;i<localChecklist.Count;i++){
                            localChecklist[i].Done=true;
                            if(Memory!=null)Memory.MarkPlanStepDone(i);
                        }
                    }
                    Add(a.Text);title="Reply";return;
                }
                if(mode=="dry-run"){Add(a.Description);title="Preview only";return;}
                if(ai&&!fake){
                    if(paused)continue;
                    if(GetForegroundWindow()!=h&&a.Kind!="open"&&a.Kind!="list_files"&&a.Kind!="read_file"&&a.Kind!="list_windows"&&a.Kind!="focus_window"&&a.Kind!="ocr_screen"){
                        if(++focusRetries>maxFocusRetries)throw new Exception("The active window kept changing. Focus the target app and retry.");
                        WaitMs(220);continue;
                    }
                }
                focusRetries=0;
                if(a.Visual||a.Kind=="grid"||a.Kind=="clear"||a.Batch!=null){
                    if(!fake)SameWindow();
                    int drawnCount=1;
                    if(a.Batch!=null){
                        drawnCount=DrawBatch(a.Batch,h,fake);
                    }else{
                        if(!fake)Align(a,h,false);
                        if(a.Visual&&a.X<0&&!a.Exact.HasValue)throw new LocationError();
                        if(Target!=null&&a.Region.IsEmpty)Rebase(a,area,Width,Height);
                        if(Mark!=null)Mark(a);
                    }
                    bool moreDriveWork=ai&&mode=="drive"&&(HasChecklistWork(localChecklist)||(!String.IsNullOrWhiteSpace(a.Plan)&&!Regex.IsMatch(a.Plan,@"(?i)^(?:done|complete|completed|none)\b")));
                    if(moreDriveWork){
                        string markMsg="Drew "+drawnCount+" mark"+(drawnCount==1?"":"s");
                        Add(markMsg+(a.Text.Length>0?" — "+a.Text:""));
                        AppendAction(ref actions,markMsg+(a.Text.Length>0?" ("+SessionMemory.Redact(a.Text)+")":""));
                        step++;
                        continue;
                    }
                    Add(a.Text.Length>0?a.Text:a.Kind=="clear"?"Annotations cleared.":"Explanation drawn on screen. Use Clear marks to dismiss.");
                    title="Guide";return;
                }
                if(mode!="drive")throw new Exception("Guide blocked an input action. Try asking where to click.");
                if(a.Kind=="list_files"){
                    string entry;
                    try{
                        string resolved;List<string> files;
                        string listing=SessionMemory.ListFolderSafe(a.Text,out resolved,out files);
                        if(Memory!=null&&!String.IsNullOrEmpty(resolved))Memory.RecordFolder(resolved,files);
                        entry="Listed folder "+(String.IsNullOrEmpty(resolved)?a.Text:resolved)+" ("+(files==null?0:files.Count)+" items)";
                        Add(entry);
                        AppendAction(ref actions,entry+":\n"+listing);
                    }catch(Exception ex){
                        entry="Could not list folder "+a.Text+": "+Clean(ex.Message);
                        Add(entry);
                        AppendAction(ref actions,entry);
                    }
                    waits=0;step++;
                    if(!ai){title="Command sent";return;}
                    continue;
                }
                if(a.Kind=="read_file"){
                    string entry;
                    try{
                        string content=SessionMemory.Redact(SessionMemory.ReadTextSafe(a.Text));
                        bool refused=!content.StartsWith("File: ");
                        entry=refused?"Skipped file "+a.Text+" ("+content+")":"Read file "+a.Text+" ("+content.Length+" chars)";
                        Add(entry);
                        AppendAction(ref actions,refused?entry:entry+":\n"+content);
                    }catch(Exception ex){
                        entry="Could not read file "+a.Text+": "+Clean(ex.Message);
                        Add(entry);
                        AppendAction(ref actions,entry);
                    }
                    waits=0;step++;
                    if(!ai){title="Command sent";return;}
                    continue;
                }
                if(a.Kind=="list_windows"){
                    string entry;
                    try{
                        var wins=ListWindows();
                        var lines=new List<string>();
                        for(int i=0;i<wins.Count&&i<40;i++){
                            var wr=wins[i];
                            string titleSafe=SessionMemory.Redact(wr.Title??"");
                            lines.Add((i+1)+". "+wr.Name+(String.IsNullOrWhiteSpace(titleSafe)?"":" — "+titleSafe)+" [pid "+wr.ProcessId+"]");
                        }
                        entry="Listed "+wins.Count+" open window"+(wins.Count==1?"":"s");
                        Add(entry);
                        AppendAction(ref actions,wins.Count==0?entry+" (none found)":entry+":\n"+String.Join("\n",lines.ToArray()));
                    }catch(Exception ex){
                        entry="Could not list windows: "+Clean(ex.Message);
                        Add(entry);
                        AppendAction(ref actions,entry);
                    }
                    waits=0;step++;
                    if(!ai){title="Command sent";return;}
                    continue;
                }
                if(a.Kind=="focus_window"){
                    string entry;
                    try{
                        if(Target!=null)throw new Exception("App switching requires Primary display.");
                        var wins=ListWindows();
                        WindowRef best=MatchWindow(wins,a.Text);
                        if(best==null){
                            var names=wins.Take(12).Select(w=>w.Name+(String.IsNullOrWhiteSpace(w.Title)?"":" ("+SessionMemory.Redact(w.Title)+")")).ToArray();
                            entry="No open window matched '"+a.Text+"'"+(names.Length>0?". Open: "+String.Join(", ",names):".");
                            Add(entry);
                            AppendAction(ref actions,entry);
                        }else{
                            if(Confirm!=null&&!Confirm("Focus window  ·  "+best.Name+"\n\n"+(best.Title??"")))throw new Exception("Action declined.");
                            if(IsIconic(best.Handle)){ShowWindow(best.Handle,9);WaitMs(120);}
                            SetForegroundWindow(best.Handle);
                            WaitMs(100);
                            bool focused=GetForegroundWindow()==best.Handle;
                            string titleSafe=SessionMemory.Redact(best.Title??"");
                            entry=(focused?"Focused window ":"Requested focus on ")+best.Name+(String.IsNullOrWhiteSpace(titleSafe)?"":" — "+titleSafe)+(focused?"":" [Windows kept another window active]");
                            Add(entry);
                            AppendAction(ref actions,entry);
                            if(focused)AdvanceChecklist(localChecklist,Memory!=null,a);
                        }
                    }catch(Exception ex){
                        entry="Could not focus window "+a.Text+": "+Clean(ex.Message);
                        Add(entry);
                        AppendAction(ref actions,entry);
                    }
                    waits=0;step++;
                    if(!ai){title="Command sent";return;}
                    continue;
                }
                if(a.Kind=="ocr_screen"){
                    string entry;
                    try{
                        string ocrText="";
                        using(var bmp=CaptureBitmap(Target,area)){
                            if(bmp!=null&&!Blank(bmp))ocrText=DocsOcr.OcrBitmapText(bmp,6000);
                        }
                        ocrText=SessionMemory.Redact(ocrText);
                        if(String.IsNullOrWhiteSpace(ocrText)){
                            entry="OCR found no readable text on screen.";
                            Add(entry);
                            AppendAction(ref actions,entry);
                        }else{
                            entry="OCR read "+ocrText.Length+" chars from screen";
                            Add(entry);
                            AppendAction(ref actions,entry+":\n"+ocrText);
                        }
                    }catch(Exception ex){
                        entry="Could not OCR screen: "+Clean(ex.Message);
                        Add(entry);
                        AppendAction(ref actions,entry);
                    }
                    waits=0;step++;
                    if(!ai){title="Command sent";return;}
                    continue;
                }
                if(a.Kind=="wait"){
                    waits++;
                    Add("Waited ("+waits+")");
                    AppendAction(ref actions,"Waited 750ms (#"+waits+")");
                    if(waits>=8)throw new Exception("The screen stayed busy after repeated waits. Check the screen before retrying.");
                    step++;WaitMs(750);continue;
                }
                waits=0;
                string typeKey=a.Kind=="type"?("Typed "+a.Text.Length+" chars ["+a.Text.GetHashCode().ToString("X8")+"]"+(a.Label!=""?" into "+a.Label:"")+(a.X>=0?" at "+a.X/10.0+"%, "+a.Y/10.0+"%":"")):a.Description;
                bool repeatLenient=a.Kind.StartsWith("scroll")||(a.Kind=="press"&&Regex.IsMatch(a.Text,@"(?i)^(?:tab|shift\+tab|down|up|left|right|backspace|delete|page ?down|page ?up)$"));
                int maxRepeats=repeatLenient?6:4;
                if(typeKey==previous)repeats++;else repeats=1;
                if(repeats>maxRepeats)throw new Exception("The same action was repeated. Check the screen before retrying.");
                previous=typeKey;
                recent.Add(typeKey);
                if(recent.Count>12)recent.RemoveAt(0);
                if(recent.Count>=6){
                    int c=recent.Count;
                    string x=recent[c-2],y=recent[c-1];
                    if(x!=y&&recent[c-4]==x&&recent[c-3]==y&&recent[c-6]==x&&recent[c-5]==y)
                        throw new Exception("Actions started cycling back and forth. Check the screen before retrying.");
                }
                string stepAct=!String.IsNullOrWhiteSpace(a.Why)&&a.Why.Length<=36?a.Why:(a.Label!=""?a.Kind+" "+a.Label:a.Kind);
                string progressNow=goalIsMultiStep?ProgressFromList(localChecklist):"";
                if(Activity!=null)Activity(progressNow.Length>0?progressNow+"  ·  "+stepAct:stepAct);
                if(!fake)SameWindow();
                bool trackDiff=ai&&!fake&&a.Kind!="open";
                HashSet<IntPtr> openSnapshot=null;
                if(a.Kind=="open"&&!fake){
                    try{openSnapshot=new HashSet<IntPtr>(ListWindows().Select(w=>w.Handle));}
                    catch(Exception){openSnapshot=new HashSet<IntPtr>();}
                }
                Bitmap beforeBmp=null;
                string diffNote="";
                string openNote="";
                bool actionFailedRecoverably=false;
                bool zoomed=false;
                try{
                    if(ai&&!fake&&lastNoVisualChange&&(a.Kind=="click"||a.Kind=="double click"||a.Kind=="right click"||a.Kind=="type")){
                        if(a.X>=0){a.SkipSnap=true;}
                        zoomed=RefineClickWithZoomShot(goal,a,area);
                    }
                    if(trackDiff){
                        try{beforeBmp=CaptureBitmap(Target,area);}catch(Exception){beforeBmp=null;}
                    }
                    try{
                        Apply(a,h,ai);
                        consecutiveActionErrs=0;
                    }catch(OperationCanceledException){throw;}
                    catch(Exception applyEx){
                        string msg=Clean(applyEx.Message??"");
                        bool fatal=stopped||paused||Regex.IsMatch(msg,@"(?i)credentials|protected windows prompt|action declined|ctrl\+alt\+delete");
                        if(!ai||mode!="drive"||fatal||++consecutiveActionErrs>4||++totalActionErrs>8)throw;
                        actionFailedRecoverably=true;
                        lastNoVisualChange=true;
                        string errEntry="Action failed (no input sent): "+SessionMemory.Redact(msg)+" — retry using visible coordinates, ocr_screen, or focus_window.";
                        Add("Retrying after: "+msg);
                        AppendAction(ref actions,errEntry);
                    }
                    if(!actionFailedRecoverably){
                        if(a.Kind=="open"&&openSnapshot!=null){
                            openNote=PollOpenedWindow(a.Text,h,openSnapshot,fake);
                        }
                        if(trackDiff&&beforeBmp!=null){
                            WaitMs(140);
                            Bitmap afterBmp=null;
                            try{
                                Rectangle afterArea=Target==null?area:CurrentArea();
                                afterBmp=CaptureBitmap(Target,afterArea);
                                if(afterBmp!=null){
                                    double diff=DocsOcr.FrameDiffRatio(beforeBmp,afterBmp);
                                    if(diff<0.002&&a.Kind=="type"){
                                        IntPtr fgAfter=GetForegroundWindow();
                                        if(fgAfter!=IntPtr.Zero&&!Mine(fgAfter)&&!IsFocusedPasswordField(fgAfter)&&!IsSensitiveTextForClipboard(a.Text)){
                                            bool pasted=false;
                                            try{pasted=PasteTextWithRestore(a.Text,fgAfter,a.ReplaceExisting);}catch(Exception){}
                                            if(pasted){
                                                WaitMs(140);
                                                Bitmap retryBmp=null;
                                                try{
                                                    retryBmp=CaptureBitmap(Target,Target==null?area:CurrentArea());
                                                    if(retryBmp!=null){
                                                        double retryDiff=DocsOcr.FrameDiffRatio(beforeBmp,retryBmp);
                                                        lastNoVisualChange=retryDiff<0.002;
                                                        diffNote=retryDiff>=0.002
                                                            ?String.Format(System.Globalization.CultureInfo.InvariantCulture," [clipboard fallback succeeded; screen changed {0:0.0}%]",retryDiff*100.0)
                                                            :" [NO VISUAL CHANGE even after clipboard fallback — verify target/focus!]";
                                                    }
                                                }catch(Exception){}
                                                finally{if(retryBmp!=null)retryBmp.Dispose();}
                                            }
                                        }
                                    }
                                    if(diffNote.Length==0){
                                        lastNoVisualChange=diff<0.002;
                                        diffNote=diff<0.002
                                            ?" [NO VISUAL CHANGE — verify target/focus!]"
                                            :String.Format(System.Globalization.CultureInfo.InvariantCulture," [screen changed {0:0.0}%]",diff*100.0);
                                    }
                                }
                            }catch(Exception){}
                            finally{if(afterBmp!=null)afterBmp.Dispose();}
                        }else if(a.Kind=="open"){
                            lastNoVisualChange=false;
                        }
                    }
                }finally{
                    if(beforeBmp!=null)beforeBmp.Dispose();
                }
                if(actionFailedRecoverably){
                    ExpectedFocus=IntPtr.Zero;
                    step++;
                    WaitMs(220);
                    continue;
                }
                if(goalIsMultiStep)AdvanceChecklist(localChecklist,Memory!=null,a,openNote);
                Add((a.Kind=="type"?("Typed "+a.Text.Length+" chars"):a.Description)+(openNote.Length>0?openNote:""));
                ExpectedFocus=IntPtr.Zero;
                if(!ai){title="Command sent";return;}
                string safeSummary=a.Kind=="type"?("Typed "+a.Text.Length+" chars"+(a.Label!=""?" into "+a.Label:"")+(a.X>=0?" at "+a.X/10.0+"%, "+a.Y/10.0+"%":"")+(a.Why==""?"":" — "+SessionMemory.Redact(a.Why))):SessionMemory.Redact(a.Description);
                AppendAction(ref actions,safeSummary+(zoomed?" [zoom-refined]":"")+openNote+diffNote);
                step++;
                int settle=a.Kind=="open"?0:Math.Max(0,Delay-(trackDiff?140:0));
                if(settle>0)WaitMs(settle);
            }
            throw new Exception("Step limit reached. Review progress before continuing.");
        }catch(Exception e){failed=true;title=stopped?"Stopped":"Check task";Add(stopped?"The task was stopped.":Clean(e.Message));}
    }
    static WindowRef MatchWindow(List<WindowRef> wins,string query){
        if(wins==null||wins.Count==0||String.IsNullOrWhiteSpace(query))return null;
        string q=Regex.Replace(query.Trim().ToLowerInvariant(),@"\.exe$","");
        string[] tokens=Regex.Split(q,@"[\s\-_]+").Where(t=>t.Length>=2).ToArray();
        string alias=q=="vs code"||q=="vscode"||q=="visual studio code"?"code":(q=="file explorer"?"explorer":"");
        WindowRef best=null;
        int bestScore=0;
        for(int i=0;i<wins.Count;i++){
            var wr=wins[i];
            if(wr==null||Blocked(wr.Name))continue;
            string name=(wr.Name??"").ToLowerInvariant();
            string title=(wr.Title??"").ToLowerInvariant();
            int score=0;
            if(name==q)score=100;
            else if(title==q)score=95;
            else if(name.StartsWith(q,StringComparison.Ordinal))score=80;
            else if(title.StartsWith(q,StringComparison.Ordinal))score=75;
            else if(name.Contains(q))score=65;
            else if(title.Contains(q))score=60;
            else if(alias.Length>0&&name==alias)score=55;
            else if(tokens.Length>0){
                string combined=name+" "+title;
                int matched=0;
                for(int t=0;t<tokens.Length;t++){
                    if(combined.Contains(tokens[t]))matched++;
                }
                if(matched==tokens.Length)score=45+matched;
            }
            if(score>bestScore||(score==bestScore&&score>0&&best!=null&&IsIconic(best.Handle)&&!IsIconic(wr.Handle))){
                bestScore=score;
                best=wr;
            }
        }
        return best;
    }
}
}
