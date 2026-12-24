using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Ellipse = System.Windows.Shapes.Ellipse;
using Line = System.Windows.Shapes.Line;
using Forms = System.Windows.Forms;
using Map = System.Collections.Generic.Dictionary<string,object>;

namespace PagatiDive {
partial class App {
    [DllImport("user32.dll")] static extern bool GetCursorPos(out System.Drawing.Point pos);
    Forms.NotifyIcon tray;
    Icon appIcon;
    Forms.ContextMenuStrip menu;
    bool reallyQuit;
    bool loadingConfig;
    string lastSavedConfigJson="";
    internal SessionMemory sessionMemory=new SessionMemory();

    static string ConfigPath {
        get{
            string dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"PagatiDive");
            Directory.CreateDirectory(dir);
            return Path.Combine(dir,"settings.json");
        }
    }

    static string ProtectSecret(string plain){
        if(String.IsNullOrEmpty(plain))return "";
        try{
            byte[] raw=Encoding.UTF8.GetBytes(plain);
            byte[] enc=ProtectedData.Protect(raw,Encoding.UTF8.GetBytes("PagatiDive-v5"),DataProtectionScope.CurrentUser);
            return Convert.ToBase64String(enc);
        }catch(Exception){return "";}
    }

    static string UnprotectSecret(string encoded){
        if(String.IsNullOrEmpty(encoded))return "";
        try{
            byte[] enc=Convert.FromBase64String(encoded);
            byte[] raw=ProtectedData.Unprotect(enc,Encoding.UTF8.GetBytes("PagatiDive-v5"),DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(raw);
        }catch(Exception){return "";}
    }

    internal void LoadSessionMemory(){
        if(testing)return;
        sessionMemory.Persist=Remember;
        if(Remember)sessionMemory.Load();
    }

    internal void SaveSessionMemory(){
        if(testing||loadingConfig)return;
        sessionMemory.Persist=Remember;
        if(Remember)sessionMemory.Save();
    }

    internal void ClearSessionMemory(){
        sessionMemory.Clear();
        if(testing)return;
        try{
            string memPath=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"PagatiDive","memory.json");
            if(File.Exists(memPath))File.Delete(memPath);
        }catch(Exception){}
    }

    void LoadConfig(){
        if(testing){sessionMemory.Persist=false;return;}
        loadingConfig=true;
        try{
            if(!File.Exists(ConfigPath)){LoadSessionMemory();return;}
            string raw=File.ReadAllText(ConfigPath,Encoding.UTF8);
            var json=new JavaScriptSerializer();
            var d=json.Deserialize<Map>(raw);
            if(d==null){LoadSessionMemory();return;}
            object v;
            if(d.TryGetValue("speedIndex",out v)&&v is int){int i=(int)v;if(i>=0&&i<=2)Find<System.Windows.Controls.ComboBox>("Speed").SelectedIndex=i;}
            if(d.TryGetValue("shortcutIndex",out v)&&v is int){int i=(int)v;if(i>=0&&i<=3)Find<System.Windows.Controls.ComboBox>("Shortcut").SelectedIndex=i;}
            if(d.TryGetValue("remember",out v)&&v is bool)Find<System.Windows.Controls.CheckBox>("Remember").IsChecked=(bool)v;
            if(d.TryGetValue("rules",out v)&&v is string)Find<System.Windows.Controls.TextBox>("Rules").Text=(string)v;
            if(d.TryGetValue("sendMic",out v)&&v is bool)sendMic=(bool)v;
            if(d.TryGetValue("playVoice",out v)&&v is bool)playVoice=(bool)v;
            if(d.TryGetValue("holdMic",out v)&&v is bool)holdMic=(bool)v;
            if(d.TryGetValue("fullDuplex",out v)&&v is bool)fullDuplex=(bool)v;
            if(d.TryGetValue("liveModel",out v)&&v is string&&!String.IsNullOrWhiteSpace((string)v))liveModel=((string)v).Trim();
            if(d.TryGetValue("webDictation",out v)&&v is bool)webDictation=(bool)v;
            if(d.TryGetValue("monitorIndex",out v)&&v is int){
                int mi=(int)v;
                int count=Run.ListMonitors().Count;
                Run.ActiveMonitorIndex=(mi>=-1&&mi<count)?mi:-1;
            }
            if(d.TryGetValue("perMonitorOffsets",out v)&&v is Map){
                var offsets=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
                foreach(var kv in (Map)v){
                    if(!String.IsNullOrWhiteSpace(kv.Key)&&kv.Value is string)offsets[kv.Key]=(string)kv.Value;
                }
                Run.ImportMonitorOffsets(offsets);
            }
            if(d.TryGetValue("compact",out v)&&v is bool&&(bool)v){
                compact=true;
                Find<FrameworkElement>("Extras").Visibility=Visibility.Collapsed;
                Find<FrameworkElement>("Welcome").Visibility=Visibility.Collapsed;
                UpdateCompactButton();
            }
            if(d.TryGetValue("mode",out v)&&v is string){
                string m=(string)v;
                if(m=="guide")Find<System.Windows.Controls.RadioButton>("Guide").IsChecked=true;
                else if(m=="dry-run")Find<System.Windows.Controls.RadioButton>("Preview").IsChecked=true;
                else if(m=="background")Find<System.Windows.Controls.RadioButton>("Act").IsChecked=true;
                else Find<System.Windows.Controls.RadioButton>("Drive").IsChecked=true;
            }
            if(d.TryGetValue("models",out v)&&v is System.Collections.IEnumerable){
                foreach(var entry in ((System.Collections.IEnumerable)v).OfType<Map>()){
                    object idObj;if(!entry.TryGetValue("id",out idObj)||!(idObj is string))continue;
                    var m=models.FirstOrDefault(x=>x.Id==(string)idObj);
                    if(m==null)continue;
                    object mv;
                    if(entry.TryGetValue("rememberKey",out mv)&&mv is bool)m.RememberKey=(bool)mv;
                    if(entry.TryGetValue("modelId",out mv)&&mv is string&&!String.IsNullOrWhiteSpace((string)mv))m.ModelId=(string)mv;
                    if(entry.TryGetValue("url",out mv)&&mv is string&&m.Url!=""&&Model.ValidUrl((string)mv,m.Id!="openai-compatible"))m.Url=(string)mv;
                    if(m.RememberKey&&entry.TryGetValue("secret",out mv)&&mv is string){
                        string dec=UnprotectSecret((string)mv);
                        if(dec!="")m.SessionKey=dec;
                    }
                }
            }
            if(d.TryGetValue("providerId",out v)&&v is string){
                var pick=models.FirstOrDefault(x=>x.Id==(string)v);
                if(pick!=null)engine.SelectedItem=pick;
            }
            lastSavedConfigJson=raw;
        }catch(Exception){
        }finally{
            loadingConfig=false;
        }
        LoadSessionMemory();
    }

    void SaveConfig(){
        if(testing||loadingConfig)return;
        string tmp=null;
        try{
            var savedModels=new List<object>();
            foreach(var m in models){
                if(m.Direct)continue;
                savedModels.Add(new Map{
                    {"id",m.Id},{"modelId",m.ModelId},{"url",m.Url},{"rememberKey",m.RememberKey},
                    {"secret",m.RememberKey&&m.SessionKey!=""?ProtectSecret(m.SessionKey):""}
                });
            }
            var data=new Map{
                {"providerId",selected.Id},
                {"speedIndex",Find<System.Windows.Controls.ComboBox>("Speed").SelectedIndex},
                {"shortcutIndex",Find<System.Windows.Controls.ComboBox>("Shortcut").SelectedIndex},
                {"mode",Mode},
                {"remember",Remember},
                {"rules",Instructions},
                {"sendMic",sendMic},
                {"playVoice",playVoice},
                {"holdMic",holdMic},
                {"fullDuplex",fullDuplex},
                {"liveModel",liveModel},
                {"webDictation",webDictation},
                {"monitorIndex",Run.ActiveMonitorIndex},
                {"perMonitorOffsets",Run.ExportMonitorOffsets()},
                {"compact",compact},
                {"models",savedModels}
            };
            string json=new JavaScriptSerializer().Serialize(data);
            if(json!=lastSavedConfigJson){
                string path=ConfigPath;
                string dir=Path.GetDirectoryName(path);
                tmp=Path.Combine(dir,"settings.json.tmp."+Guid.NewGuid().ToString("N"));
                File.WriteAllText(tmp,json,Encoding.UTF8);
                if(File.Exists(path)){
                    try{File.Replace(tmp,path,null,true);tmp=null;}
                    catch(PlatformNotSupportedException){File.Delete(path);File.Move(tmp,path);tmp=null;}
                    catch(IOException){File.Delete(path);File.Move(tmp,path);tmp=null;}
                }else{
                    File.Move(tmp,path);
                    tmp=null;
                }
                lastSavedConfigJson=json;
            }
            SaveSessionMemory();
        }catch(Exception){
        }finally{
            if(tmp!=null){
                try{if(File.Exists(tmp))File.Delete(tmp);}catch(Exception){}
            }
        }
    }

    void RunTrayAction(Action action){
        if(closed||w==null)return;
        try{
            if(w.Dispatcher.HasShutdownStarted||w.Dispatcher.HasShutdownFinished)return;
            w.Dispatcher.BeginInvoke(new Action(()=>{
                if(closed)return;
                action();
            }));
        }catch(Exception){}
    }

    void SetupTray(){
        if(testing||tray!=null)return;
        try{
            using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream("plane.ico")){
                if(s!=null)appIcon=new Icon(s);
            }
            menu=new Forms.ContextMenuStrip();
            menu.Items.Add("Open PagatiDive",null,(s,e)=>RunTrayAction(()=>RestoreMain()));
            menu.Items.Add("Start / stop voice",null,(s,e)=>RunTrayAction(()=>{if(current==null){RestoreMain();Voice();}}));
            menu.Items.Add("Clear marks",null,(s,e)=>RunTrayAction(()=>ClearArt()));
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("Quit PagatiDive",null,(s,e)=>RunTrayAction(()=>{reallyQuit=true;w.Close();}));
            tray=new Forms.NotifyIcon{
                Icon=appIcon??SystemIcons.Application,
                Text="PagatiDive · Ready",
                ContextMenuStrip=menu,
                Visible=true
            };
            tray.DoubleClick+=(s,e)=>RunTrayAction(()=>RestoreMain());
        }catch(Exception){
            DisposeTray();
        }
    }

    void RestoreMain(){
        if(closed)return;
        w.Show();
        w.WindowState=WindowState.Normal;
        w.Activate();
        prompt.Focus();
    }

    void DisposeTray(){
        if(tray!=null){tray.Visible=false;tray.ContextMenuStrip=null;tray.Icon=null;tray.Dispose();tray=null;}
        if(menu!=null){menu.Dispose();menu=null;}
        if(appIcon!=null){appIcon.Dispose();appIcon=null;}
    }

    void EditMemory(){
        if(current!=null)return;
        var box=new System.Windows.Controls.StackPanel{Margin=new Thickness(22,18,22,18)};
        var card=new System.Windows.Controls.Border{
            CornerRadius=new CornerRadius(20),BorderThickness=new Thickness(1),
            BorderBrush=ColorOf("#3838BDF8"),Background=ColorOf("#F40E121B"),
            Child=new System.Windows.Controls.ScrollViewer{Content=box,VerticalScrollBarVisibility=System.Windows.Controls.ScrollBarVisibility.Auto}
        };
        var dlg=new Window{
            Title="PagatiDive · Memory & Context",Width=520,MaxHeight=SystemParameters.WorkArea.Height-40,SizeToContent=SizeToContent.Height,
            Owner=w,WindowStartupLocation=WindowStartupLocation.CenterOwner,Resources=w.Resources,
            Foreground=System.Windows.Media.Brushes.White,FontFamily=w.FontFamily,FontSize=13,
            Background=ColorOf("#0E121B"),Content=card
        };
        Action<string,string,int> heading=(t,c,sz)=>box.Children.Add(new System.Windows.Controls.TextBlock{
            Text=t,FontSize=sz,FontWeight=FontWeights.SemiBold,Foreground=ColorOf(c),Margin=new Thickness(0,sz>16?0:10,0,4),TextWrapping=TextWrapping.Wrap
        });
        heading("Memory & Context","#F8FAFC",19);
        heading("Facts saved here (such as folder paths, roll number, 10th/12th marks) are shared across Drive, Guide, and Live sessions.","#94A3B8",12);
        var planBox=new System.Windows.Controls.TextBox{Style=(Style)w.Resources["Field"],Text=sessionMemory.ActivePlan??"",MaxLength=600,TextWrapping=TextWrapping.Wrap,MinHeight=38};
        UiA11y.AddLabeledField(box,w.Resources,"_Active plan",planBox,"Current multi-step plan shared across sessions.",ColorOf("#7DD3FC"),13,new Thickness(0,10,0,4));
        var factsBox=new System.Windows.Controls.TextBox{Style=(Style)w.Resources["Field"],Text=String.Join("\r\n",sessionMemory.Facts.ToArray()),AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,MinHeight=110,MaxHeight=180,VerticalScrollBarVisibility=System.Windows.Controls.ScrollBarVisibility.Auto};
        UiA11y.AddLabeledField(box,w.Resources,"_Known facts (one per line)",factsBox,"Enter one remembered fact per line.",ColorOf("#7DD3FC"),13,new Thickness(0,10,0,4));
        string seen=(sessionMemory.VisitedFolders.Count==0?"(none yet)":String.Join("\r\n",sessionMemory.VisitedFolders.ToArray()))+
            (sessionMemory.ObservedFiles.Count==0?"":"\r\n\r\nFiles:\r\n"+String.Join("\r\n",sessionMemory.ObservedFiles.Take(40).ToArray()));
        var seenBox=new System.Windows.Controls.TextBox{Style=(Style)w.Resources["Field"],IsReadOnly=true,Text=seen,TextWrapping=TextWrapping.Wrap,MaxHeight=120,VerticalScrollBarVisibility=System.Windows.Controls.ScrollBarVisibility.Auto};
        UiA11y.AddLabeledField(box,w.Resources,"_Visited folders & files seen",seenBox,"Read-only list of folders and files observed in this session.",ColorOf("#7DD3FC"),13,new Thickness(0,10,0,4));
        var row=new System.Windows.Controls.StackPanel{Orientation=System.Windows.Controls.Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,14,0,0)};
        var clearAll=new System.Windows.Controls.Button{Content="Clear all",Background=ColorOf("#2A1B24"),Foreground=ColorOf("#FDA4AF"),Padding=new Thickness(13,7,13,7)};
        var cancel=new System.Windows.Controls.Button{Content="Cancel",IsCancel=true,Margin=new Thickness(8,0,0,0),Padding=new Thickness(13,7,13,7)};
        var save=new System.Windows.Controls.Button{Content="Save",IsDefault=true,Margin=new Thickness(8,0,0,0),Background=ColorOf("#38BDF8"),Foreground=ColorOf("#06121E"),Padding=new Thickness(16,7,16,7)};
        clearAll.Click+=(s,e)=>{ClearSessionMemory();planBox.Clear();factsBox.Clear();seenBox.Text="(cleared)";};
        save.Click+=(s,e)=>{
            sessionMemory.SetPlan(planBox.Text.Trim());
            sessionMemory.ReplaceFacts(factsBox.Text.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries));
            SaveSessionMemory();
            dlg.DialogResult=true;
        };
        row.Children.Add(clearAll);row.Children.Add(cancel);row.Children.Add(save);
        box.Children.Add(row);
        dlg.ShowDialog();
    }

    internal string CalibrationSummary(){
        var all=Run.ListMonitors();
        string monText=Run.ActiveMonitorIndex>=0&&Run.ActiveMonitorIndex<all.Count?"Display "+(Run.ActiveMonitorIndex+1):"Auto";
        int calCount=Run.ExportMonitorOffsets().Count;
        return monText+" · "+all.Count+" display(s), "+calCount+" calibrated";
    }

    static bool CalibrateSingleMonitor(Run.MonitorInfoEx mon,ResourceDictionary resources,out Run.MonitorCalibration result){
        result=null;
        double scale=mon.DpiScale>0?mon.DpiScale:1.0;
        double dipW=mon.Bounds.Width/scale,dipH=mon.Bounds.Height/scale;
        double waLeft=(mon.WorkArea.Left-mon.Bounds.Left)/scale;
        double waTop=(mon.WorkArea.Top-mon.Bounds.Top)/scale;
        double waW=mon.WorkArea.Width/scale,waH=mon.WorkArea.Height/scale;
        var targets=new[]{
            new System.Drawing.Point(mon.WorkArea.Left+(int)Math.Round(mon.WorkArea.Width*0.22),mon.WorkArea.Top+(int)Math.Round(mon.WorkArea.Height*0.28)),
            new System.Drawing.Point(mon.WorkArea.Left+(int)Math.Round(mon.WorkArea.Width*0.78),mon.WorkArea.Top+(int)Math.Round(mon.WorkArea.Height*0.28)),
            new System.Drawing.Point(mon.WorkArea.Left+(int)Math.Round(mon.WorkArea.Width*0.50),mon.WorkArea.Top+(int)Math.Round(mon.WorkArea.Height*0.72))
        };
        var errXs=new List<int>();
        var errYs=new List<int>();
        var canvas=new Canvas{Width=dipW,Height=dipH,Background=ColorOf("#CC070B14"),Cursor=Cursors.Cross};
        var status=new TextBlock{FontSize=13,Foreground=System.Windows.Media.Brushes.White,TextWrapping=TextWrapping.Wrap,TextAlignment=TextAlignment.Center};
        var sub=new TextBlock{FontSize=11.5,Foreground=ColorOf("#94A3B8"),Margin=new Thickness(0,4,0,10),TextAlignment=TextAlignment.Center};
        sub.Text=mon.DeviceName+" · "+mon.Bounds.Width+"x"+mon.Bounds.Height+" @ "+Math.Round(scale*100)+"% · Taskbar: "+mon.TaskbarEdge;
        var btnRow=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center};
        var resetBtn=new Button{Content="Reset offset",Padding=new Thickness(11,5,11,5),FontSize=12,Background=ColorOf("#1E2434")};
        var skipBtn=new Button{Content="Skip display",Padding=new Thickness(11,5,11,5),FontSize=12,Margin=new Thickness(8,0,0,0),Background=ColorOf("#2A1B24"),Foreground=ColorOf("#FDA4AF")};
        btnRow.Children.Add(resetBtn);btnRow.Children.Add(skipBtn);
        var cardStack=new StackPanel();cardStack.Children.Add(status);cardStack.Children.Add(sub);cardStack.Children.Add(btnRow);
        var card=new Border{
            Background=ColorOf("#EE0E121B"),BorderBrush=ColorOf("#5438BDF8"),BorderThickness=new Thickness(1),
            CornerRadius=new CornerRadius(18),Padding=new Thickness(20,14,20,14),Child=cardStack,MaxWidth=460
        };
        canvas.Children.Add(card);
        card.Measure(new System.Windows.Size(460,220));
        Canvas.SetLeft(card,waLeft+(waW-card.DesiredSize.Width)/2.0);
        Canvas.SetTop(card,waTop+(waH-card.DesiredSize.Height)/2.0);

        var marker=new Canvas{Width=52,Height=52,IsHitTestVisible=false};
        var ring=new Ellipse{Width=38,Height=38,Stroke=ColorOf("#38BDF8"),StrokeThickness=2.5};
        Canvas.SetLeft(ring,7);Canvas.SetTop(ring,7);
        var hLine=new Line{X1=0,Y1=26,X2=52,Y2=26,Stroke=ColorOf("#FACC15"),StrokeThickness=1.8};
        var vLine=new Line{X1=26,Y1=0,X2=26,Y2=52,Stroke=ColorOf("#FACC15"),StrokeThickness=1.8};
        var dot=new Ellipse{Width=6,Height=6,Fill=System.Windows.Media.Brushes.White};
        Canvas.SetLeft(dot,23);Canvas.SetTop(dot,23);
        marker.Children.Add(ring);marker.Children.Add(hLine);marker.Children.Add(vLine);marker.Children.Add(dot);
        canvas.Children.Add(marker);

        int idx=0;
        bool completed=false;
        bool resetRequested=false;
        var win=new Window{
            Title="PagatiDive · Mouse Calibration",Width=dipW,Height=dipH,
            Left=mon.Bounds.X/scale,Top=mon.Bounds.Y/scale,
            WindowStyle=WindowStyle.None,AllowsTransparency=true,ResizeMode=ResizeMode.NoResize,
            Topmost=true,Background=System.Windows.Media.Brushes.Transparent,Content=canvas,Resources=resources,ShowInTaskbar=false
        };
        Action placeTarget=()=>{
            var t=targets[idx];
            double tx=(t.X-mon.Bounds.X)/scale,ty=(t.Y-mon.Bounds.Y)/scale;
            Canvas.SetLeft(marker,tx-26);Canvas.SetTop(marker,ty-26);
            status.Text="Display "+(mon.Index+1)+" — Click the crosshair center ("+(idx+1)+"/"+targets.Length+"). Press Esc to cancel.";
        };
        placeTarget();
        win.SourceInitialized+=(s,e)=>{
            var h=new WindowInteropHelper(win).Handle;
            if(h!=IntPtr.Zero)SetWindowPos(h,HWND_TOPMOST,mon.Bounds.X,mon.Bounds.Y,mon.Bounds.Width,mon.Bounds.Height,0);
        };
        resetBtn.Click+=(s,e)=>{resetRequested=true;e.Handled=true;win.DialogResult=true;};
        skipBtn.Click+=(s,e)=>{e.Handled=true;win.DialogResult=false;};
        win.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape){e.Handled=true;win.DialogResult=false;}};
        canvas.MouseLeftButtonDown+=(s,e)=>{
            var src=e.OriginalSource as DependencyObject;
            while(src!=null){if(src is Button)return;src=VisualTreeHelper.GetParent(src);}
            System.Drawing.Point actual;
            if(!GetCursorPos(out actual))return;
            var expected=targets[idx];
            errXs.Add(expected.X-actual.X);
            errYs.Add(expected.Y-actual.Y);
            idx++;
            if(idx>=targets.Length){completed=true;win.DialogResult=true;}
            else placeTarget();
        };
        win.ShowDialog();
        if(resetRequested){
            result=new Run.MonitorCalibration{DeviceName=mon.DeviceName,OffsetX=0,OffsetY=0,DpiScale=scale,LastErrorPx=0};
            return true;
        }
        if(!completed||errXs.Count==0)return false;
        double avgX=errXs.Average();
        double avgY=errYs.Average();
        double avgErr=0;
        for(int i=0;i<errXs.Count;i++)avgErr+=Math.Sqrt(errXs[i]*errXs[i]+errYs[i]*errYs[i]);
        avgErr/=errXs.Count;
        // Snap tiny human click jitter to zero offset so accurate monitors stay exact.
        int dx=avgErr<=2.5?0:Math.Max(-64,Math.Min(64,(int)Math.Round(avgX)));
        int dy=avgErr<=2.5?0:Math.Max(-64,Math.Min(64,(int)Math.Round(avgY)));
        result=new Run.MonitorCalibration{DeviceName=mon.DeviceName,OffsetX=dx,OffsetY=dy,DpiScale=scale,LastErrorPx=avgErr};
        return true;
    }

    internal void CalibrateMouse(){
        if(current!=null)return;
        EndVoice();
        try{
            var monitors=Run.ListMonitors();
            var box=new StackPanel{Margin=new Thickness(22,18,22,18)};
            var card=new Border{
                CornerRadius=new CornerRadius(20),BorderThickness=new Thickness(1),
                BorderBrush=ColorOf("#3838BDF8"),Background=ColorOf("#F40E121B"),Child=box
            };
            var wa=ActiveWorkAreaDip(w);
            var dlg=new Window{
                Title="PagatiDive · Mouse & Screen Calibration",Width=480,MaxHeight=Math.Max(320,wa.Height-40),
                SizeToContent=SizeToContent.Height,Owner=w,WindowStartupLocation=WindowStartupLocation.CenterOwner,
                Resources=w.Resources,Foreground=System.Windows.Media.Brushes.White,FontFamily=w.FontFamily,FontSize=13,
                Background=ColorOf("#0E121B"),Content=card
            };
            box.Children.Add(new TextBlock{Text="Mouse & Screen Calibration",FontSize=19,FontWeight=FontWeights.SemiBold,Foreground=ColorOf("#F8FAFC")});
            box.Children.Add(new TextBlock{Text="Choose target display and calibrate crosshair offsets across every connected monitor.",FontSize=12,Foreground=ColorOf("#94A3B8"),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,4,0,12)});
            var monPicker=new ComboBox{Margin=new Thickness(0,0,0,10)};
            monPicker.Items.Add("Auto (active window display)");
            foreach(var m in monitors)monPicker.Items.Add(m.ToString());
            monPicker.SelectedIndex=Run.ActiveMonitorIndex>=0&&Run.ActiveMonitorIndex<monitors.Count?Run.ActiveMonitorIndex+1:0;
            UiA11y.AddLabeledField(box,w.Resources,"_Target display",monPicker,"Choose which display to target for capture and actions.",null,0,new Thickness(0,0,0,4));
            var summary=new TextBlock{FontSize=12,Foreground=ColorOf("#CBD5E1"),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,12)};
            Action refreshSummary=()=>{
                var lines=new List<string>();
                foreach(var m in monitors){
                    var cal=Run.GetMonitorCalibration(m.DeviceName);
                    string c=cal==null?"not calibrated":"offset ("+cal.OffsetX+", "+cal.OffsetY+") px · avg err "+cal.LastErrorPx.ToString("0.1")+" px";
                    lines.Add("Display "+(m.Index+1)+(m.IsPrimary?" (Primary)":"")+": "+m.Bounds.Width+"x"+m.Bounds.Height+" @ "+Math.Round(m.DpiScale*100)+"% · taskbar "+m.TaskbarEdge+" · "+c);
                }
                summary.Text=String.Join("\n",lines.ToArray());
            };
            refreshSummary();
            box.Children.Add(summary);
            var row=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
            var resetAll=new Button{Content="Reset all",Background=ColorOf("#2A1B24"),Foreground=ColorOf("#FDA4AF"),Padding=new Thickness(12,7,12,7)};
            var runBtn=new Button{Content="Run crosshairs",Margin=new Thickness(8,0,0,0),Background=ColorOf("#192D3E"),Foreground=ColorOf("#7DD3FC"),Padding=new Thickness(12,7,12,7)};
            var saveBtn=new Button{Content="Save",IsDefault=true,Margin=new Thickness(8,0,0,0),Background=ColorOf("#38BDF8"),Foreground=ColorOf("#06121E"),Padding=new Thickness(15,7,15,7)};
            resetAll.Click+=(s,e)=>{Run.ClearMonitorCalibrations();refreshSummary();};
            runBtn.Click+=(s,e)=>{
                dlg.Hide();
                try{
                    foreach(var m in monitors){
                        Run.MonitorCalibration cal;
                        if(CalibrateSingleMonitor(m,w.Resources,out cal)&&cal!=null)
                            Run.SetMonitorCalibration(cal.DeviceName,cal.OffsetX,cal.OffsetY,cal.DpiScale,cal.LastErrorPx);
                    }
                }finally{
                    dlg.Show();
                    refreshSummary();
                }
            };
            saveBtn.Click+=(s,e)=>{
                Run.ActiveMonitorIndex=monPicker.SelectedIndex-1;
                SaveConfig();
                dlg.DialogResult=true;
            };
            row.Children.Add(resetAll);row.Children.Add(runBtn);row.Children.Add(saveBtn);
            box.Children.Add(row);
            dlg.ShowDialog();
            UpdateScopeLabels();
        }finally{
            Resume();
        }
    }

    internal void CalibrateKeyboard(){
        if(current!=null)return;
        EndVoice();
        try{
            var flags=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static;
            MethodInfo mi=typeof(Run).GetMethod("OpenKeyboardCalibrationDialog",flags)
                ??typeof(Run).GetMethod("RunKeyboardCalibrationUI",flags);
            if(mi!=null){
                var parms=mi.GetParameters();
                object[] args=parms.Length==1&&parms[0].ParameterType==typeof(Window)?new object[]{w}:new object[0];
                mi.Invoke(null,args);
                return;
            }
            MethodInfo selfTest=typeof(Run).GetMethod("RunKeyboardSelfTest",flags);
            string report=selfTest!=null?Convert.ToString(selfTest.Invoke(null,null)):"Keyboard calibration helper is unavailable in this build.";
            var txt=new TextBox{Text=report,IsReadOnly=true,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Padding=new Thickness(14),Style=(Style)w.Resources["Field"]};
            UiA11y.NameControl(txt,"Keyboard calibration report","Read-only keyboard self-test report.");
            var popup=new Window{Title="PagatiDive · Keyboard Calibration",Width=520,Height=360,Owner=w,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=ColorOf("#0E121B"),Foreground=System.Windows.Media.Brushes.White,Content=txt,Resources=w.Resources};
            popup.ShowDialog();
        }catch(Exception ex){
            MessageBox.Show("Keyboard calibration could not start: "+ex.Message,"PagatiDive");
        }finally{
            Resume();
        }
    }
}
}
