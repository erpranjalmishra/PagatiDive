using System;
using System.Drawing;
using System.IO;
using System.Linq;
namespace PagatiDive {
internal sealed partial class Run {
    internal static void TestGeometry(){
        var edges=new[]{new Rectangle(2796,0,84,1800),new Rectangle(0,0,72,1800),new Rectangle(0,0,2880,58),new Rectangle(0,1720,2880,80)};
        if(String.Join(",",edges.Select(r=>DockEdge(r,2880,1800)))!="right,left,top,bottom")throw new Exception("Taskbar edges");
        foreach(var size in new[]{1080,1440,1800,2160,2880,3840}){
            foreach(double dpi in new[]{1,1.25,1.5,1.75,2}){
                foreach(int pos in new[]{0,1,304,size/2,size-1}){
                    double dip=(double)size/dpi*(pos/(double)size);
                    if(Math.Abs((int)Math.Round(dip*dpi)-pos)>0||Math.Abs(Pixel(Scale(pos,size),size)-pos)>2)throw new Exception("Pixel mapping failed");
                }
            }
        }
        if(!StartLabel("Windows icon")||!StartLabel("Start button")||!StartLabel("Start menu")||StartLabel("start recording")||
           StripBar("Chrome on the taskbar")!="Chrome"||StripBar("taskbar Edge")!="Edge")throw new Exception("Taskbar phrase parsing");
        var actual=StartBox();
        if(!actual.IsEmpty){
            var run=new Run(x=>{}){area=ScreenBounds};
            var click=Direct("click Windows icon");
            run.Align(click,GetForegroundWindow(),true);
            var guess=Step.Parse("{\"action\":\"point\",\"x\":22,\"y\":980,\"text\":\"Start button\"}");
            run.Align(guess,GetForegroundWindow(),false);
            var hit=Center(actual);
            if(click.Exact!=hit||guess.Exact!=hit||!RectOf(Tray).Contains(hit))throw new Exception("Start did not resolve to the measured button");
            File.AppendAllText("geometry.txt","\nMeasured Start button "+actual+"  ·  corrected lower-left model guess and named click to "+hit+" without sending input.");
            var probe=new Step{Kind="click",Label="Start"};
            run.Target=new WindowRef(System.Diagnostics.Process.GetCurrentProcess());
            bool rejected=false;
            try{run.Align(probe,GetForegroundWindow(),true);}catch{rejected=true;}
            if(!rejected)throw new Exception("Single-window scope expanded");
        }
        foreach(string chord in new[]{"Ctrl+Shift+S","Alt+F4","F12","F24","Ctrl+Alt+Left","Win+E","Ctrl Shift Tab","Windows key","Alt Tab","Control plus C","Ctrl++","Shift+Delete","Ctrl+Home","Win+Shift+S","Alt+Enter","Volume Up","Print Screen","Ctrl+K","Win+R","Ctrl+Backspace","Ctrl+Page Down","Shift+F10","Ctrl+;","Alt+Space","Ctrl+O","Ctrl+X","Ctrl+Shift+Escape","Ctrl+Alt+Shift+F1"}){
            var keys=Combo(chord);
            if(keys.Length%2!=0||keys.Length<2)throw new Exception("Missing key "+chord);
            for(int i=0;i<keys.Length/2;i++)if(keys[i].key!=keys[keys.Length-1-i].key||(keys[keys.Length-1-i].keyFlags&2)==0)throw new Exception("Invalid key up "+chord);
        }
        var point=Direct("click pixel 2838 304");
        if(point.Exact!=new Point(2838,304)||Direct("right click 55 65").Y!=650||Direct("click 120 30")!=null||Direct("Ctrl+Shift+T").Kind!="press")throw new Exception("Pointer or key syntax");
        var inputs=TextPackets("Hi \u0928\u092e\u0938\u094d\u0924\u0947\n\t\uD83D\uDC4B");
        if(inputs.Length!=26||inputs[18].key!=13||inputs[20].key!=9||inputs[22].scan!=0xd83d)throw new Exception("Unicode text input");
    }
}
}
