using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Interop;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using System.Threading.Tasks;
using System.Diagnostics;

namespace PagatiDive {
partial class App {
    bool sendMic=true,playVoice=true,holdMic,fullDuplex=true;
    string liveModel="models/gemini-live-1";
    bool ConfigLive(bool start){
        var google=models.First(x=>x.Id=="gemini");
        var target=scope.SelectedItem as Run.WindowRef;
        var box=new StackPanel{Margin=new Thickness(22,20,22,21)};
        var card=new Border{CornerRadius=new CornerRadius(22),BorderThickness=new Thickness(1),BorderBrush=ColorOf("#3838BDF8"),Background=ColorOf("#F40E121B"),Child=new ScrollViewer{Content=box,VerticalScrollBarVisibility=ScrollBarVisibility.Auto}};
        var panel=new Window{Title="PagatiDive Live",Width=468,MaxHeight=SystemParameters.WorkArea.Height-12,SizeToContent=SizeToContent.Height,
            WindowStartupLocation=WindowStartupLocation.CenterScreen,Topmost=true,Owner=w,Resources=w.Resources,Foreground=Brushes.White,FontSize=13.5,FontFamily=w.FontFamily,WindowStyle=WindowStyle.None,AllowsTransparency=true,ResizeMode=ResizeMode.NoResize,Background=Brushes.Transparent,Content=card};
        Action<string,int,string> add=(t,n,c)=>box.Children.Add(new TextBlock{Text=t,FontSize=n,FontWeight=n>16?FontWeights.SemiBold:FontWeights.Normal,Foreground=ColorOf(c),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,10)});
        string headerModel=liveModel.StartsWith("models/",StringComparison.OrdinalIgnoreCase)?liveModel.Substring(7):liveModel;
        add("LIVE    /    "+headerModel.ToUpperInvariant(),12,"#38BDF8");
        add(start?"Share a live view?":"Live voice and video",23,"#FFFFFF");
        add(start?"Google will receive a continuing stream of images from "+(target==null?"your entire primary display":target.ToString()+" only")+", your typed request and custom instructions. Close sensitive content first.":"Live uses Google's streaming API independently of the regular model picker. Use a Gemini API key with Live access.",14,"#CDD0DC");
        if(start&&prompt.Text.Trim().Length>0)add("Starting request   ·   "+prompt.Text.Trim(),14,"#E5EDFF");
        var key=new PasswordBox{Padding=new Thickness(8),MaxLength=2048};
        box.Children.Add(new LabeledField{
            LabelText="Gemini API key",
            HelpText=google.Key==""?"":"Gemini key loaded  ·  Leave blank to keep",
            LabelForeground=ColorOf("#E2E4ED"),
            Margin=new Thickness(0,0,0,10),
            TargetElement=key,
            Content=key
        });
        var modelBox=new TextBox{Style=(Style)w.Resources["Field"],Text=liveModel,MaxLength=128,Padding=new Thickness(8),ToolTip="Gemini Live model ID (default: models/gemini-live-1)"};
        box.Children.Add(new LabeledField{
            LabelText="Live Model ID",
            HelpText="Default: models/gemini-live-1",
            LabelForeground=ColorOf("#E2E4ED"),
            Margin=new Thickness(0,0,0,10),
            TargetElement=modelBox,
            Content=modelBox
        });
        Func<string,bool,CheckBox> toggle=(t,on)=>{
            var b=new CheckBox{Content=t,IsChecked=on,Margin=new Thickness(0,6,0,7)};
            box.Children.Add(b);return b;
        };
        var mic=toggle("Stream microphone audio to Google",sendMic);
        var duplex=toggle("Completely live mic (keep mic on while speaking)",fullDuplex);
        duplex.IsEnabled=sendMic&&!holdMic;
        var hold=toggle("Hold to talk instead of hands-free",holdMic);
        hold.IsEnabled=sendMic;
        mic.Checked+=(s,e)=>{hold.IsEnabled=true;duplex.IsEnabled=hold.IsChecked!=true;};
        mic.Unchecked+=(s,e)=>{hold.IsEnabled=false;duplex.IsEnabled=false;};
        hold.Checked+=(s,e)=>duplex.IsEnabled=false;
        hold.Unchecked+=(s,e)=>duplex.IsEnabled=mic.IsChecked==true;
        var sound=toggle("Play spoken replies with captions",playVoice);
        add("Full-duplex keeps your mic active while PagatiDive speaks so you can interrupt naturally (headphones recommended). Ask it to circle, highlight with a marker, or explain beside anything on screen.",13,"#93C5FD");
        var drive=toggle("Enable Live Drive for clicks, shortcuts and typing",Mode=="drive");
        drive.Visibility=start&&Mode=="drive"?Visibility.Visible:Visibility.Collapsed;
        add(start?"Use Marks on the Live bar to disable drawing. In Drive mode actions run automatically. Google may charge for usage, including while listening. Auto-reconnects seamlessly with context compression & memory; stops when you press Stop.":"Use headphones to reduce echo. Entered keys are saved encrypted for your Windows account (DPAPI) when Remember key is enabled. To forget a saved key use Model & API for Google Gemini.",13,"#AFB4C6");
        var error=new TextBlock{Foreground=ColorOf("#F69FA7"),TextWrapping=TextWrapping.Wrap};box.Children.Add(error);
        var row=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,6,0,0)};
        var cancel=new Button{Content="Cancel",IsCancel=true,IsDefault=true,Padding=new Thickness(17,9,17,9)};
        var ready=new Button{Content=start?"Start live sharing":"Save for session",Padding=cancel.Padding,Margin=new Thickness(8,0,0,0),Background=ColorOf("#38BDF8"),Foreground=ColorOf("#06121E")};
        row.Children.Add(cancel);row.Children.Add(ready);box.Children.Add(row);
        if(start){
            ready.Content=drive.IsChecked==true?"Start Live Drive":"Start Live Guide";
            drive.Checked+=(s,e)=>ready.Content="Start Live Drive";
            drive.Unchecked+=(s,e)=>ready.Content="Start Live Guide";
        }
        ready.Click+=(s,e)=>{
            if(key.Password.Trim()==""&&google.Key==""){error.Text="Enter a Gemini API key here or set GEMINI_API_KEY.";return;}
            if(key.Password.Trim()!="")google.SessionKey=key.Password.Trim();
            string chosenModel=modelBox.Text.Trim();
            if(chosenModel.Length==0)chosenModel="models/gemini-live-1";
            else if(!chosenModel.StartsWith("models/",StringComparison.OrdinalIgnoreCase))chosenModel="models/"+chosenModel;
            liveModel=chosenModel;
            key.Clear();sendMic=mic.IsChecked==true;holdMic=hold.IsChecked==true;playVoice=sound.IsChecked==true;fullDuplex=duplex.IsChecked==true&&!holdMic;
            armed=start&&Mode=="drive"&&drive.IsChecked==true;SaveConfig();panel.DialogResult=true;
        };
        return panel.ShowDialog()==true;
    }
    bool armed;
    DispatcherTimer ribbonTimer;
    TextBlock captions;
    ScrollViewer captionScroll;
    Window editor;
    void StreamText(Run r){
        if(editor!=null||!r.Sharing||r.paused)return;
        var p=new DockPanel();
        var field=new TextBox{Style=(Style)w.Resources["Field"],MinWidth=300,MaxLength=3500,FontSize=15};
        AutomationProperties.SetName(field,"Live follow-up message");
        var send=new Button{Content="Send",Margin=new Thickness(6,0,0,0),IsDefault=true};
        var cancel=new Button{Content="Cancel",Margin=send.Margin,IsCancel=true};
        DockPanel.SetDock(cancel,Dock.Right);p.Children.Add(cancel);DockPanel.SetDock(send,Dock.Right);p.Children.Add(send);p.Children.Add(field);
        var dlg=new Window{Title="Live follow-up",Topmost=true,Resources=w.Resources,Owner=badge,WindowStyle=WindowStyle.None,AllowsTransparency=true,Background=Brushes.Transparent,ResizeMode=ResizeMode.NoResize,SizeToContent=SizeToContent.WidthAndHeight,WindowStartupLocation=WindowStartupLocation.CenterScreen,Content=new Border{Background=ColorOf("#171820"),Padding=new Thickness(14),CornerRadius=new CornerRadius(22),Child=p}};
        dlg.SourceInitialized+=(s,e)=>SetWindowDisplayAffinity(new WindowInteropHelper(dlg).Handle,0x11);
        send.Click+=(s,e)=>dlg.DialogResult=true;dlg.Loaded+=(s,e)=>field.Focus();
        editor=dlg;r.Editing=true;r.DropCapture();
        try{if(dlg.ShowDialog()==true&&current==r&&!r.stopped&&field.Text.Trim()!="")r.Incoming.Enqueue(field.Text.Trim());}
        finally{editor=null;r.Editing=false;}
    }
    void ShowCaption(string text){
        if(captions==null)return;
        captions.Text=text.Length>420?"…"+text.Substring(text.Length-419):text;
        if(captionScroll!=null)captionScroll.ScrollToEnd();
    }
    void StreamBar(Run r){
        var stack=new StackPanel();
        var mon=MonitorForWindow(w);
        double monDx=1.0,monDy=1.0;
        if(w!=null)GetOverlayDpiScale(w,out monDx,out monDy);
        double monWaW=mon!=null?mon.WorkingArea.Width/monDx:SystemParameters.PrimaryScreenWidth;
        double monWaL=mon!=null?mon.WorkingArea.Left/monDx:0;
        double monWaT=mon!=null?mon.WorkingArea.Top/monDy:0;
        var row=new WrapPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center,MaxWidth=Math.Max(310,monWaW-48)};
        var meter=new Canvas{Width=88,Height=43,Margin=new Thickness(5,0,7,0)};PrepareMeter(meter);row.Children.Add(meter);
        var state=new TextBlock{Text="Connecting",VerticalAlignment=VerticalAlignment.Center,FontWeight=FontWeights.SemiBold,Foreground=ColorOf("#7DD3FC"),Width=104,FontSize=12};
        row.Children.Add(state);
        Func<string,string,Button> add=(text,tip)=>{
            var b=new Button{Content=text,ToolTip=tip,Margin=new Thickness(3,0,0,0),Padding=new Thickness(10,6,10,6),FontSize=12,VerticalAlignment=VerticalAlignment.Center,Focusable=false};
            row.Children.Add(b);return b;
        };
        if(r.LiveMic){
            if(r.HoldMode){
                var talk=add("Hold to talk","Keep pressed, wait for Listening, then speak. Release to send.");
                talk.Background=ColorOf("#0369A1");
                talk.PreviewMouseLeftButtonDown+=(s,e)=>{
                    e.Handled=true;
                    if(!r.Sharing){ShowCaption("Still connecting to Gemini Live…");return;}
                    if(r.paused){ShowCaption("Resume sharing to use Hold to talk.");return;}
                    if(r.Reviewing){ShowCaption("Wait for the current action to finish.");return;}
                    if(r.PlaybackActive){ShowCaption("Wait until the spoken reply finishes to hold to talk.");return;}
                    if(talk.CaptureMouse())r.SetHold(true);
                };
                talk.PreviewMouseLeftButtonUp+=(s,e)=>{e.Handled=true;talk.ReleaseMouseCapture();r.SetHold(false);};
                talk.LostMouseCapture+=(s,e)=>r.SetHold(false);
            }else{
                var mute=add("Mute","Mute or resume the microphone");
                mute.Click+=(s,e)=>{r.Muted=!r.Muted;if(r.Muted)r.DropCapture();mute.Content=r.Muted?"Unmute":"Mute";};
                var liveMic=add(r.FullDuplex?"Mic live":"Auto-mute","Keep microphone open even while PagatiDive speaks (barge-in; server sensitivity updates next session)");
                liveMic.Background=ColorOf(r.FullDuplex?"#0369A1":"#1E2434");
                liveMic.Click+=(s,e)=>{
                    r.SetFullDuplex(!r.FullDuplex);fullDuplex=r.FullDuplex;SaveConfig();
                    liveMic.Content=r.FullDuplex?"Mic live":"Auto-mute";
                    liveMic.Background=ColorOf(r.FullDuplex?"#0369A1":"#1E2434");
                };
            }
        }
        if(r.LiveSound){
            var sound=add("Quiet","Switch between captions and audio");
            sound.Click+=(s,e)=>{r.SoundOff=!r.SoundOff;r.Silence();sound.Content=r.SoundOff?"Sound":"Quiet";};
        }
        add("Type","Send a follow-up").Click+=(s,e)=>StreamText(r);
        var marks=add("Marks on","Allow drawings only when you ask. Click to turn off all marks.");
        marks.Click+=(s,e)=>{r.ToggleMarks();marks.Content=r.MarksOff?"Marks off":"Marks on";if(r.MarksOff)ClearArt();};
        var pen=add("Marker","Draw on screen with a glowing yellow marker");
        Action<bool> updatePen=on=>{pen.Content=on?"Done pen":"Marker";pen.Background=ColorOf(on?"#CA8A04":"#1E2434");};
        syncPenButton=updatePen;
        updatePen(penMode);
        pen.Click+=(s,e)=>updatePen(ToggleMarkerPen());
        var undo=add("Undo","Undo last marker stroke, or clear AI marks");
        undo.Click+=(s,e)=>{
            if(userStrokes.Count>0)UndoUserStroke();
            else{r.SuppressMarks();ClearOverlaysOnly();}
        };
        add("Clear","Remove drawings and prevent a redraw for this request").Click+=(s,e)=>{r.SuppressMarks();ClearArt();};
        var pause=add("Pause","Pause screen and microphone sharing");
        pause.Click+=(s,e)=>{
            r.PauseStream(!r.paused);
            pause.Content=r.paused?"Resume":"Pause";
            if(r.paused){ClearArt();SetStepProgress("Paused");}
            else SetStepProgress(r.Memory!=null?r.Memory.PlanProgressText():"");
        };
        var stop=add("Stop","Stop live sharing");stop.Click+=(s,e)=>r.Stop();stop.Background=ColorOf("#E11D48");
        stack.Children.Add(row);
        streamStepDot=new System.Windows.Shapes.Ellipse{
            Width=7,Height=7,Fill=ColorOf("#38BDF8"),Margin=new Thickness(0,0,6,0),VerticalAlignment=VerticalAlignment.Center,
            Visibility=Visibility.Collapsed,
            Effect=new System.Windows.Media.Effects.DropShadowEffect{Color=(Color)ColorConverter.ConvertFromString("#38BDF8"),BlurRadius=8,ShadowDepth=0,Opacity=0.82}
        };
        streamStepLabel=new TextBlock{
            Foreground=ColorOf("#7DD3FC"),FontSize=11.5,FontWeight=FontWeights.SemiBold,
            MaxWidth=520,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center,
            Visibility=Visibility.Collapsed
        };
        var stepRow=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(8,2,8,0)};
        stepRow.Children.Add(streamStepDot);
        stepRow.Children.Add(streamStepLabel);
        stack.Children.Add(stepRow);
        captions=new TextBlock{Foreground=Brushes.White,TextWrapping=TextWrapping.Wrap,MaxWidth=552,TextAlignment=TextAlignment.Center,FontSize=13.5,Text="Connecting to Gemini Live…"};
        captionScroll=new ScrollViewer{Content=captions,MaxHeight=76,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Margin=new Thickness(7,3,7,8)};
        stack.Children.Add(captionScroll);
        var frame=new Border{CornerRadius=new CornerRadius(0,0,22,22),BorderBrush=ColorOf("#3E38BDF8"),BorderThickness=new Thickness(1,0,1,1),Padding=new Thickness(12,4,12,5),Child=stack,Background=ColorOf("#F50A0D14")};
        badge=new Window{Title="PagatiDive Live",Resources=w.Resources,WindowStyle=WindowStyle.None,AllowsTransparency=true,ResizeMode=ResizeMode.NoResize,ShowActivated=false,Topmost=true,ShowInTaskbar=false,SizeToContent=SizeToContent.WidthAndHeight,Background=Brushes.Transparent,Content=frame,Top=monWaT,Left=monWaL};
        meter.MouseLeftButtonDown+=(s,e)=>{if(badge!=null)badge.DragMove();};
        badge.SourceInitialized+=(s,e)=>{var h=new WindowInteropHelper(badge).Handle;SetWindowLong(h,-20,GetWindowLong(h,-20)|0x08000000|0x00000080);SetWindowDisplayAffinity(h,0x11);};
        badge.Closing+=(s,e)=>{if(current==r)r.Stop();};
        badge.Closed+=(s,e)=>{if(ribbonTimer!=null)ribbonTimer.Stop();syncPenButton=null;streamStepLabel=null;streamStepDot=null;HideStepProgress();};
        if(testing)badge.Opacity=0;
        badge.Show();
        if(SystemParameters.ClientAreaAnimation&&!testing){
            var dotPulse=new System.Windows.Media.Animation.DoubleAnimation(0.42,1.0,TimeSpan.FromMilliseconds(950)){
                AutoReverse=true,RepeatBehavior=System.Windows.Media.Animation.RepeatBehavior.Forever
            };
            streamStepDot.BeginAnimation(UIElement.OpacityProperty,dotPulse);
        }
        double bDx=1.0,bDy=1.0;
        GetOverlayDpiScale(badge,out bDx,out bDy);
        double bWaL=mon!=null?mon.WorkingArea.Left/bDx:0;
        double bWaT=mon!=null?mon.WorkingArea.Top/bDy:0;
        double bWaW=mon!=null?mon.WorkingArea.Width/bDx:SystemParameters.PrimaryScreenWidth;
        badge.Top=bWaT;
        badge.Left=Math.Max(bWaL,(bWaL+(bWaW-badge.ActualWidth)/2));
        if(!testing)Appear(frame);
        bool first=true;string lastProg="";var timer=Stopwatch.StartNew();
        ribbonTimer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(45)};
        ribbonTimer.Tick+=(s,e)=>{
            Meter(meter,r.paused?0:r.Level);
            state.Text=r.stopped?"Closing":r.paused?"Paused":!r.Sharing?"Connecting":r.Reviewing?"Review action":
                r.PlaybackActive?"Speaking":r.Editing?"Typing":!r.LiveMic||r.Muted?"Mic off":r.MicReady?"Listening":r.HoldMode&&!r.Holding?"Hold to talk":"Opening mic";
            state.ToolTip=(r.LiveControl?"Live Drive  ":"Live Guide  ")+timer.Elapsed.ToString(@"mm\:ss");
            if(!r.paused&&!r.stopped&&r.Memory!=null){
                string prog=r.Memory.PlanProgressText();
                if(prog!=lastProg){lastProg=prog;SetStepProgress(prog);}
            }
            if(r.Sharing&&first){first=false;prompt.Clear();if(captions.Text.StartsWith("Connecting to Gemini Live"))ShowCaption((r.Target==null?"Primary display":"One window")+"  ·  "+(r.LiveControl?"Live Drive":"Guide only")+"  ·  "+(r.LiveMic?(r.HoldMode?"Hold to talk":"Hands-free"):"Mic off"));}
            if(r.stopped&&editor!=null)editor.Close();
        };
        if(!testing)ribbonTimer.Start();
    }
    async void StartLive(){
        if(current!=null||checking)return;
        wake=false;EndVoice();
        if(Mode=="background"||Mode=="dry-run"||scope.Text==Pick){Settings(false);Report("Choose Guide or Drive","Select a window or your primary display before starting a Live session.");return;}
        var window=scope.SelectedItem as Run.WindowRef;
        if(window==null&&scope.Text!=Full)return;
        var google=models.First(m=>m.Id=="gemini");
        if(google.Key==""){if(!ConfigLive(true))return;}
        else armed=Mode=="drive";
        string task=prompt.Text.Trim();
        var r=new Run(x=>{}){IsLive=true,Selection=google,Target=window,Memory=Remember?sessionMemory:null,Context=History,LiveModel=liveModel,LiveControl=armed,LiveMic=sendMic,LiveSound=playVoice,HoldMode=holdMic,FullDuplex=fullDuplex&&!holdMic,Rules=Instructions,Delay=new[]{700,300,110}[Find<ComboBox>("Speed").SelectedIndex]};
        current=r;
        r.Uncover=p=>w.Dispatcher.Invoke(()=>UncoverPoint(p));
        r.ActionVisual=(step,p,q)=>w.Dispatcher.BeginInvoke(new Action(()=>{if(!closed&&!r.stopped)ShowRipple(step,p,q);}));
        r.Activity=t=>w.Dispatcher.BeginInvoke(new Action(()=>{if(current==r&&!closed&&!r.stopped)SetStepProgress(t);}));
        try{
            r.Subtitle=t=>w.Dispatcher.BeginInvoke(new Action(()=>{if(current==r)ShowCaption(t);}));
            r.Confirm=q=>current==r&&!r.stopped&&!r.Stale;
            r.PaintMarks=marks=>w.Dispatcher.BeginInvoke(new Action(()=>{
                if(r==current&&!r.stopped&&!r.paused&&!r.MarksOff){
                    IntPtr trackHwnd=window!=null?window.Handle:Run.GetForegroundWindow();
                    if(Run.Mine(trackHwnd))trackHwnd=IntPtr.Zero;
                    System.Drawing.Rectangle srcBounds;
                    try{srcBounds=window!=null?window.Area():Run.TargetMonitorBounds();}
                    catch(Exception){srcBounds=new System.Drawing.Rectangle(0,0,Math.Max(1,Run.Width),Math.Max(1,Run.Height));}
                    DrawMarksVirtual(marks,trackHwnd,srcBounds);
                }
            }));
            Settings(false);ClearArt();Busy(true,false);w.WindowState=WindowState.Minimized;
            if(window!=null)Run.SetForegroundWindow(window.Handle);else if(previous!=IntPtr.Zero&&!Run.Mine(previous))Run.SetForegroundWindow(previous);
            ShowGlow("live",window);
            StreamBar(r);await Task.Delay(220);
            if(!r.stopped)await Task.Run(()=>r.StreamDesktop(task));
        }catch(Exception){r.failed=true;}
        finally{
            r.Stop();current=null;HideGlow();
            if(ribbonTimer!=null)ribbonTimer.Stop();
            syncPenButton=null;streamStepLabel=null;streamStepDot=null;
            HideStepProgress();
            if(editor!=null)editor.Close();if(badge!=null){badge.Close();badge=null;}
            ClearArt();
            string liveSummary=r.BuildLiveSummary();
            if(!String.IsNullOrWhiteSpace(liveSummary)&&Remember&&!testing){
                sessionMemory.AddTurn(task!=""?task:"Live session",liveSummary);
                sessionMemory.Save();
            }
            if(!closed){
                w.Show();w.WindowState=WindowState.Normal;w.Activate();Busy(false,false);
                Status("Ready","#38BDF8");
                Report(r.failed?"Live connection ended":"Sharing stopped",r.Summary.Length==0?"Live is off. Check your settings and retry.":r.Summary);
            }
        }
    }
}
}
