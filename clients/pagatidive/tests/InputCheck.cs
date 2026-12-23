// Standalone integration harness for PagatiDive.exe. Only the two temporary
// test windows created here may receive the fixed test actions.
using System;
using System.IO;
using System.Diagnostics;
using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
class InputCheck {
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out Point p);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x,int y);
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr ctx);
    const BindingFlags All=BindingFlags.NonPublic|BindingFlags.Public|BindingFlags.Static|BindingFlags.Instance;
    static void Pad(string dir){
        var pad=new Form{Text="PagatiDive input check",TopMost=true,StartPosition=FormStartPosition.Manual,Location=new Point(300,260),ClientSize=new Size(600,260)};
        var other=new Form{Text="Second test window",TopMost=true,StartPosition=FormStartPosition.Manual,Location=new Point(300,570),ClientSize=new Size(600,170)};
        var edit=new TextBox{Multiline=true,AcceptsTab=true,Bounds=new Rectangle(24,20,510,98)};
        var button=new Button{Text="Sample button",Bounds=new Rectangle(24,152,275,56)};
        var second=new Button{Text="Other test button",Bounds=new Rectangle(24,26,275,60)};
        pad.Controls.Add(edit);pad.Controls.Add(button);other.Controls.Add(second);
        Action<string> log=t=>File.AppendAllText(Path.Combine(dir,"events.txt"),t+"\n");
        button.Click+=(s,e)=>log("button");second.Click+=(s,e)=>log("other");
        edit.TextChanged+=(s,e)=>{if(edit.Text=="Replaced")log("replace");if(edit.Text=="Hello 123 \u0928\u092e\u0938\u094d\u0924\u0947")log("unicode");};
        edit.KeyDown+=(s,e)=>{if(e.Control&&e.KeyCode==Keys.A)log("ctrl+a");if(e.KeyCode==Keys.F6)log("F6");};
        pad.Shown+=(s,e)=>{
            other.Show();pad.Activate();edit.Focus();
            var p=button.PointToScreen(new Point(110,30));var q=second.PointToScreen(new Point(110,25));
            File.WriteAllText(Path.Combine(dir,"test-target.txt"),pad.Handle+" "+other.Handle+" "+p.X+" "+p.Y+" "+q.X+" "+q.Y);
        };
        var timer=new System.Windows.Forms.Timer{Interval=250};int count=0;
        timer.Tick+=(s,e)=>{if(File.Exists(Path.Combine(dir,"done"))||++count>75){timer.Stop();other.Close();pad.Close();}};
        timer.Start();Application.Run(pad);
    }
    static IntPtr first,secondWindow;
    static void Main(string[] args){
        SetProcessDpiAwarenessContext(new IntPtr(-4));
        if(args.Length==2&&args[0]=="pad"){Pad(args[1]);return;}
        string dir=Path.Combine(Environment.CurrentDirectory,"check-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string exe=Path.Combine(Environment.CurrentDirectory,"PagatiDive.exe");
        var original=GetForegroundWindow();
        Point old;GetCursorPos(out old);
        var child=Process.Start(new ProcessStartInfo(Application.ExecutablePath,"pad \""+dir+"\""){UseShellExecute=false});
        try{
            var target=Path.Combine(dir,"test-target.txt");
            for(int i=0;i<80&&!File.Exists(target);i++)Thread.Sleep(50);
            Thread.Sleep(270);
            var data=File.ReadAllText(target).Split(' ');
            first=new IntPtr(long.Parse(data[0]));secondWindow=new IntPtr(long.Parse(data[1]));
            SetForegroundWindow(first);Thread.Sleep(250);
            var asm=Assembly.LoadFrom(exe);
            var run=asm.GetType("PagatiDive.Run");
            var models=(Array)asm.GetType("PagatiDive.Model").GetMethod("Options",All).Invoke(null,null);
            foreach(var command in new[]{"Type Hello 123 \u0928\u092e\u0938\u094d\u0924\u0947", "Press Ctrl+A","Type Replaced","Click Sample button","Click pixel "+data[2]+" "+data[3],"Click pixel "+data[4]+" "+data[5]}){
                if(first!=GetForegroundWindow()||child.HasExited)throw new Exception("Fixture not in foreground. Stopped without further input.");
                var r=Activator.CreateInstance(run,All,null,new object[]{new Action<string>(s=>Console.WriteLine(s))},null);
                run.GetField("Selection",All).SetValue(r,models.GetValue(1));
                run.GetField("ExpectedFocus",All).SetValue(r,first);
                run.GetField("Confirm",All).SetValue(r,new Func<string,bool>(q=>q.Contains("InputCheck")&&GetForegroundWindow()==first&&!child.HasExited));
                run.GetMethod("Native",All).Invoke(r,new object[]{command,"drive"});
                if((bool)run.GetField("failed",All).GetValue(r))throw new Exception("Operation failed in practice pad.");
                Thread.Sleep(125);
            }
            var events=File.ReadAllText(Path.Combine(dir,"events.txt"));
            Console.WriteLine(events);
            foreach(string signal in new[]{"unicode","replace","button","other"})
                if(!events.Contains(signal+"\n"))throw new Exception("Missing "+signal);
            Console.WriteLine("PASS: Unicode, Ctrl+A, selection replacement, focused and second-window clicks");
        }catch(Exception e){Console.WriteLine(e.ToString());Environment.ExitCode=1;}
        finally{
            var h=GetForegroundWindow();
            if(!child.HasExited&&(h==first||h==secondWindow)){
                SetCursorPos(old.X,old.Y);SetForegroundWindow(original);
            }
            File.WriteAllText(Path.Combine(dir,"done"),"");child.WaitForExit(3000);
        }
    }
}
