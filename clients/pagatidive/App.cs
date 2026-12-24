using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Speech.Recognition;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Text.RegularExpressions;

[assembly:AssemblyTitle("PagatiDive")]
[assembly:AssemblyProduct("PagatiDive")]
[assembly:AssemblyVersion("5.1.0.0")]
namespace PagatiDive {
partial class App {
    readonly Model[] models=Model.Options();
    Model selected {get{return engine.SelectedItem as Model??models[1];}}
    Window w;
    Run current;
    Run.Step chosen;
    bool closed,testing,wasAct;
    string detail="Ready. Native Windows display capture, voice and control. Only Background uses Freefall.";
    SpeechRecognitionEngine speech;
    const string Full="Primary display · Windows";
    const string Pick="Choose an open app";
    T Find<T>(string id) where T:class{return w.FindName(id) as T;}
    Button B(string id){return Find<Button>(id);}
    TextBlock T(string id){return Find<TextBlock>(id);}
    TextBox prompt {get{return Find<TextBox>("TaskText");}}
    ComboBox scope {get{return Find<ComboBox>("Scope");}}
    ComboBox engine {get{return Find<ComboBox>("Engine");}}
    string Mode {get{return Find<RadioButton>("Drive").IsChecked==true?"drive":Find<RadioButton>("Act").IsChecked==true?"background":Find<RadioButton>("Guide").IsChecked==true?"guide":"dry-run";}}
    bool local {get{return engine.SelectedIndex==1;}}
    void Status(string label,string color){
        T("Status").Text=label;
        Find<System.Windows.Shapes.Ellipse>("Dot").Fill=(Brush)new BrushConverter().ConvertFrom(color);
        if(tray!=null)try{
            string tip="PagatiDive · "+label;
            tray.Text=tip.Length>63?tip.Substring(0,63):tip;
        }catch(Exception){}
    }
    void Report(string label,string text){
        Find<FrameworkElement>("Report").Visibility=Visibility.Visible;
        Find<FrameworkElement>("Welcome").Visibility=Visibility.Collapsed;
        T("Headline").Text=label;
        var box=Find<TextBox>("Result");box.Text=text;box.ScrollToEnd();
    }
    void Clear(){
        Find<FrameworkElement>("Report").Visibility=Visibility.Collapsed;
        Find<FrameworkElement>("Welcome").Visibility=compact?Visibility.Collapsed:Visibility.Visible;
        Forget();ClearArt();prompt.Clear();ResetVoice();prompt.Focus();
    }
    void Apps(){
        string prev=scope.Text;
        var windows=new List<Run.WindowRef>();
        var names=new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var excluded=new[]{"PagatiDive","ShellExperienceHost","TextInputHost"};
        foreach(var item in Run.ListWindows()){
            if(item==null||String.IsNullOrEmpty(item.Name))continue;
            if(item.Name.StartsWith("PagatiDive",StringComparison.OrdinalIgnoreCase)||excluded.Contains(item.Name,StringComparer.OrdinalIgnoreCase))continue;
            names.Add(item.Name);
            windows.Add(item);
        }
        scope.Items.Clear();
        if(Mode!="background")scope.Items.Add(Full);
        else scope.Items.Add(Pick);
        if(Mode=="background")foreach(string name in names)scope.Items.Add(name);
        else foreach(var item in windows.OrderBy(k=>k.Name))scope.Items.Add(item);
        scope.IsEnabled=true;
        var match=scope.Items.Cast<object>().FirstOrDefault(n=>n.ToString()==prev);
        scope.SelectedIndex=match==null?0:scope.Items.IndexOf(match);
        if(match==null&&prev!=""&&prev!=Full&&prev!=Pick&&Mode!="background"){
            scope.Items.Add(Pick);scope.SelectedItem=Pick;
        }
    }
    string Label {get{return Mode=="drive"?"Run  ↑":Mode=="background"?"Start  ↑":Mode=="guide"?"Ask  ↑":"Plan  ↑";}}
    void UpdateScopeLabels(){
        bool act=Mode=="background",drive=Mode=="drive";
        var item=scope.SelectedItem as Run.WindowRef;
        if(item!=null){
            T("Hint").Text="Window · "+item;
            T("Privacy").Text="One window selected. Keep it visible on the primary display.";
            return;
        }
        T("Privacy").Text=act?"Single-app mode requires Freefall. Choose an open app in Settings.":(drive?"Acts automatically on screen · Smooth cursor & live overlay. ":"No input sent · Guides & highlights on screen. ")+(local?"On device.":"Uses "+selected.Name+".");
        T("Hint").Text=local?"No API key needed":selected.ModelId+"   ·   "+(selected.Key!=""?"Key ready":selected.Optional?"Local server":"Key needed");
        if(!act&&scope.Text==Full&&local)T("Privacy").Text=Run.Geometry().Split(new[]{". Start center"},StringSplitOptions.None)[0].TrimEnd('.')+"  ·  On device";
    }
    void Options(){
        bool act=Mode=="background",guide=Mode=="guide",drive=Mode=="drive";
        if(current==null)B("Go").Content=Label;
        B("Choose").Content=selected.Name+"   ⌄";
        B("Eg1").Content=guide?(local?"Point to the center":"Where is search?"):act?"Scroll down":"Open Notepad";
        B("Eg2").Content=guide?(local?"Find Settings":"Explain this window"):act?"Type hello":local&&drive?"Press Ctrl+A":"Scroll down";
        B("Eg3").Content=act?"Scroll up":local?(guide?"Show grid":"Find Windows icon"):"Summarize this screen";
        bool openingSettings=act&&!wasAct;
        if(!openingSettings)Apps();
        if(act){wasAct=true;Settings(true);}
        else if(wasAct){wasAct=false;Settings(false);}
        UpdateScopeLabels();
    }
    void Busy(bool busy,bool probe){
        foreach(var id in new[]{"Options","Modes","Demo","Voice","VoiceOptions","Wake","Choose","Settings","Compact","Stream","Check","NewTask","Eg1","Eg2","Eg3"})Find<UIElement>(id).IsEnabled=!busy;
        prompt.IsReadOnly=busy;
        B("Go").IsEnabled=!probe||!busy;
        B("Go").Content=busy?(probe?"Connecting…":"Stop") : Label;
        B("Go").Background=(Brush)new BrushConverter().ConvertFrom(busy&&!probe?"#E11D48":"#38BDF8");
        B("Go").Foreground=(Brush)new BrushConverter().ConvertFrom(busy&&!probe?"#FFFFFF":"#06121E");
    }
    async Task Do(string model,string mode,string app,string task,bool sim,bool probe){
        if(current!=null)return;
        EndVoice();Busy(true,probe);ClearOverlaysOnly();
        Status(mode=="drive"?"Driving":mode=="guide"?"Guiding":"Running","#818CF8");
        Report(sim?"Offline demonstration":task,"Starting…");
        var run=new Run(s=>{if(!closed)w.Dispatcher.BeginInvoke(new Action(()=>{if(current!=null)Report(sim?"Simulated desktop":task,s);}));});
        current=run;
        bool full=!sim&&app=="";
        bool finished=false;
        try{
            run.Selection=model=="local"?models[1]:selected;
            run.Uncover=p=>w.Dispatcher.Invoke(()=>UncoverPoint(p));
            run.ActionVisual=(step,p,q)=>w.Dispatcher.BeginInvoke(new Action(()=>{if(!closed&&!run.stopped)ShowRipple(step,p,q);}));
            if(!sim&&model=="local")run.ChosenMatch=chosen;
            chosen=null;
            run.Delay=new[]{700,300,110}[Find<ComboBox>("Speed").SelectedIndex];
            if(full)run.Target=scope.SelectedItem as Run.WindowRef;
            if(!sim){run.Rules=Instructions;run.Context=History;run.Memory=Remember?sessionMemory:null;}
            run.Mark=a=>w.Dispatcher.Invoke(()=>{if(!run.stopped&&run==current)Draw(a);});
            run.MarkMany=ms=>w.Dispatcher.Invoke(()=>{if(!run.stopped&&run==current)DrawMany(ms);});
            run.Activity=t=>w.Dispatcher.BeginInvoke(new Action(()=>{if(current==run)UpdateLive(t);}));
            if(!sim&&(mode=="drive"||mode=="background"))run.Confirm=q=>!run.stopped&&!run.Stale;
            if(full){
                run.ExpectedFocus=run.Target!=null?run.Target.Handle:previous;
                w.WindowState=WindowState.Minimized;
                if(run.Target!=null)Run.SetForegroundWindow(run.Target.Handle);
                else if(previous!=IntPtr.Zero&&!Run.Mine(previous))Run.SetForegroundWindow(previous);
                ShowGlow(mode=="guide"?"guide":"drive",run.Target);
                Mini(mode=="drive"?"Drive":mode=="guide"?"Guide":"Preview");
                await Task.Delay(220);
            }
            if(wake&&!sim)Listen(3);
            if(sim)await Task.Run(()=>run.Native("open Notepad","dry-run"));
            else await Task.Run(()=>run.Execute(model,mode,app,task,false,false));
            finished=true;
        }catch(Exception ex){
            run.failed=true;
            if(!closed)Report("Task error",ex.Message);
        }finally{
            run.Stop();
            current=null;
            HideGlow();
            if(badge!=null){try{badge.Close();}catch(Exception){}badge=null;}
            if(!closed){
                EndVoice();
                bool keepApp=finished&&full&&mode=="drive"&&!run.failed&&!steer;
                if(full){
                    IntPtr dest=Run.GetForegroundWindow();
                    if(dest!=IntPtr.Zero&&!Run.Mine(dest))previous=dest;
                    if(keepApp)Run.RestorePanel(handle);
                    else {w.Show();w.WindowState=WindowState.Normal;w.Activate();}
                }
                detail=full?"Native Windows desktop session. No local server or Freefall installation required.":run.Details;
                Busy(false,false);
                Status(run.failed?(run.stopped?"Stopped":"Check task"):"Ready",run.failed?"#F59E0B":"#38BDF8");
                if(finished)Report(sim?"Demo  ·  No input sent":run.title,run.Summary);
                if(!sim&&run.Summary.Length>0)RememberStep(task,run.Summary,run.failed||steer);
                if(art!=null)AvoidMarks();
                if(!run.failed&&finished)prompt.Clear();
                if(!keepApp)prompt.Focus();
            }
        }
        if(closed)return;
        if(steer){
            steer=false;lastRequest=local||!full?"":StripRedirectPrefix(task);
            string pending=inlineRedirect;inlineRedirect=null;
            if(!String.IsNullOrWhiteSpace(pending)){
                prompt.Text=pending;
                Submit();
                return;
            }
            Report("Change direction","Stopped the previous task. Enter your updated request.");
            prompt.Clear();
            if(dictate){dictate=false;Listen(1);return;}
        }
        Resume();
    }
    static string StripRedirectPrefix(string task){
        const string marker="\nNew direction: ";
        if(task!=null&&task.StartsWith("Earlier interrupted request (do not repeat completed steps): ",StringComparison.Ordinal)){
            int idx=task.IndexOf(marker,StringComparison.Ordinal);
            if(idx>=0)return task.Substring(idx+marker.Length).Trim();
        }
        return task??"";
    }
    async void Submit(bool spoken=false){
        if(current!=null){current.Stop();return;}
        if(checking)return;
        EndVoice();
        try{await SubmitTask(spoken);}finally{Resume();}
    }
    async Task SubmitTask(bool spoken){
        string priorRedirect=lastRequest;
        lastRequest="";
        var task=prompt.Text.Trim();
        if(task.Length==0){prompt.Focus();T("Hint").Text="Enter a task first.";return;}
        if(HandleMark(task))return;
        var wordChoice=Regex.Match(task,@"(?i)^((?:right |double )?click) match (one|two|three|four)[.?!]?$");
        if(wordChoice.Success)task=wordChoice.Groups[1].Value+" match "+(Array.IndexOf(new[]{"one","two","three","four"},wordChoice.Groups[2].Value.ToLowerInvariant())+1);
        var choice=Regex.Match(task,@"(?i)^(click|right click|double click) (?:match|number) ([1-4])[.?!]?$");
        if(choice.Success){
            int i=int.Parse(choice.Groups[2].Value)-1;
            if(Mode!="drive"||lastMatches==null||i>=lastMatches.Count||lastMatches[i].Region.IsEmpty){Report("Find a control first","Use Find to mark a control, then choose Drive and type Click match 1.");return;}
            var a=lastMatches[i];chosen=new Run.Step{Kind=choice.Groups[1].Value.ToLowerInvariant(),Region=a.Region,Exact=Run.Center(a.Region),Anchor=a.Anchor,Label=a.Text.Substring(a.Text.IndexOf(' ')+1),AccessibleName=a.AccessibleName};
        }else chosen=null;
        if(await LocateControl(task))return;
        string app=scope.Text.Trim();
        var win=scope.SelectedItem as Run.WindowRef;
        if(win!=null){app="";try{win.Area();}catch(Exception e){Report("Window unavailable",e.Message);return;}}
        else if(app==Full)app="";
        if(app==Pick || (Mode=="background"&&app=="") || (app!=""&&!Regex.IsMatch(app,@"^[\p{L}\p{N}_ .+-]{1,128}$")) || (app=="" && scope.Text!=Full && win==null)){
            Report("Choose an app","Open the app, refresh the list, then select its name.");return;
        }
        var direct=Run.Direct(task);
        bool onDevice=app==""&&Mode=="drive"&&(chosen!=null||direct!=null&&(direct.Kind=="open"||direct.Kind=="press"||direct.Kind=="type"||direct.Pointer)&&!direct.Visual);
        if(!onDevice&&!selected.Ready){Report("API key needed","Choose Model & API to enter a "+selected.Name+" key, or select Local commands.");return;}
        if(!onDevice&&selected.ModelId=="your-model"){Report("Choose a model","Open Model & API to enter the model ID your server provides.");return;}
        if(app==""&&local&&Mode=="guide"){Report("Use an annotation or choose a model","Try Show grid or Point to the center. Select a vision model for other screen questions.");return;}
        if(app==""&&priorRedirect!=""&&!local&&!onDevice)task="Earlier interrupted request (do not repeat completed steps): "+StripRedirectPrefix(priorRedirect)+"\nNew direction: "+StripRedirectPrefix(task);
        if(app.StartsWith("PagatiDive",StringComparison.OrdinalIgnoreCase)){Report("Choose a different app","PagatiDive cannot act on its own controls.");return;}
        Settings(false);
        await Do(local||onDevice?"local":"cloud",Mode,app,task,false,false);
    }
    async void CaptureTest(){
        if(current!=null||checking)return;
        EndVoice();checking=true;
        try {
            var target=scope.SelectedItem as Run.WindowRef;
            if(Mode=="background"||scope.Text==Pick){Settings(false);Report("Select a native target","Choose Drive, Guide or Preview and select a window or the primary display in Settings.");return;}
            Busy(true,true);
            string result=await Task.Run(()=>Run.CheckCapture(target));
            Settings(false);Report("Capture check",result);
        }finally{checking=false;Busy(false,false);Resume();}
    }
    void Details(){
        var text=new TextBox{Text=Run.Geometry()+"\r\n"+(current==null?detail:current.Details)+"\r\n\r\nPowered by Freefall · MIT · 67d3757\r\n"+Read("LICENSE"),
            IsReadOnly=true,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Padding=new Thickness(15)};
        System.Windows.Automation.AutomationProperties.SetName(text,"Connection details");
        var popup=new Window{Title="PagatiDive · Connection details",Width=650,Height=400,Owner=w,WindowStartupLocation=WindowStartupLocation.CenterOwner,Content=text};
        A11yBehavior.Attach(popup);
        popup.ShowDialog();
    }
    static string Read(string name){using(var f=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream(name)))return f.ReadToEnd();}
    void Init(){
        w=(Window)XamlReader.Parse(Read("Main.xaml"));
        A11yBehavior.Attach(w);
        w.MaxHeight=SystemParameters.WorkArea.Height-8;
        w.Width=Math.Min(w.Width,SystemParameters.WorkArea.Width-8);
        engine.ItemsSource=models;
        engine.SelectedIndex=1;Attach();LoadConfig();ResetVoice();
        Waveform();
        engine.SelectionChanged+=(s,e)=>{
            Options();SaveConfig();
        };
        foreach(string id in new[]{"Preview","Act","Guide","Drive"})Find<RadioButton>(id).Checked+=(s,e)=>{Options();SaveConfig();};
        foreach(string id in new[]{"Eg1","Eg2","Eg3"})B(id).Click+=(s,e)=>{prompt.Text=((Button)s).Content.ToString();prompt.Focus();prompt.CaretIndex=prompt.Text.Length;};
        prompt.TextChanged+=(s,e)=>T("Placeholder").Visibility=prompt.Text.Length>0?Visibility.Hidden:Visibility.Visible;
        scope.SelectionChanged+=(s,e)=>UpdateScopeLabels();
        B("Go").Click+=(s,e)=>Submit();B("Refresh").Click+=(s,e)=>Apps();
        B("NewTask").Click+=(s,e)=>Clear();
        B("Stream").Click+=(s,e)=>StartLive();
        B("LivePrefs").Click+=(s,e)=>{EndVoice();try{if(ConfigLive(false))SaveConfig();}finally{Resume();}};
        B("MemoryBtn").Click+=(s,e)=>{EndVoice();try{EditMemory();}finally{Resume();}};
        B("Voice").Click+=(s,e)=>Voice();
        B("CopyResult").Click+=(s,e)=>{
            try{string txt=Find<TextBox>("Result").Text;if(!String.IsNullOrEmpty(txt))Clipboard.SetText(txt);T("Hint").Text="Copied result";}
            catch(Exception){}
        };
        B("ClearResult").Click+=(s,e)=>{
            Find<FrameworkElement>("Report").Visibility=Visibility.Collapsed;
            Find<FrameworkElement>("Welcome").Visibility=compact?Visibility.Collapsed:Visibility.Visible;
        };
        B("PenBtn").Click+=(s,e)=>ToggleMarkerPen();
        B("VoiceOptions").Click+=(s,e)=>{VoiceSettings();SaveConfig();};
        B("Wake").Click+=(s,e)=>OnWake();
        B("Config").Click+=(s,e)=>{
            EndVoice();
            try{
                string prevUrl=selected.Url;
                if(selected.Edit(w)){
                    if(!String.Equals(prevUrl,selected.Url,StringComparison.OrdinalIgnoreCase))Forget();
                    Options();SaveConfig();
                }
            }finally{Resume();}
        };
        B("Info").Click+=(s,e)=>{if(current==null)EndVoice();Details();Resume();};
        B("Check").Click+=(s,e)=>CaptureTest();
        B("Demo").Click+=async(s,e)=>{Settings(false);await Do("demo","dry-run","","hi",true,false);};
        w.PreviewKeyDown+=(s,e)=>{
            if(inPulse&&!capturing&&e.Key!=Key.Escape&&e.Key!=Key.LeftShift&&e.Key!=Key.RightShift&&e.Key!=Key.LeftCtrl&&e.Key!=Key.RightCtrl&&e.Key!=Key.LeftAlt&&e.Key!=Key.RightAlt){
                EndPulse();prompt.Focus();
            }
            if(e.Key==Key.Q && Keyboard.Modifiers==ModifierKeys.Control){e.Handled=true;reallyQuit=true;w.Close();return;}
            if(e.Key==Key.Enter && (Keyboard.Modifiers==ModifierKeys.Control||Keyboard.Modifiers==ModifierKeys.None&&prompt.IsKeyboardFocusWithin) && current==null && B("Go").IsEnabled){e.Handled=true;Submit();}
            if(e.Key==Key.Escape && current!=null)current.Stop();
            else if(e.Key==Key.Escape && (wake||capturing)){wake=false;EndVoice();}
        };
        w.Closing+=(s,e)=>{
            if(current!=null){reallyQuit=false;e.Cancel=true;current.Stop();return;}
            if(!testing&&!reallyQuit&&tray!=null&&(Keyboard.Modifiers&ModifierKeys.Shift)==0){
                e.Cancel=true;SaveConfig();w.Hide();return;
            }
            closed=true;SaveConfig();tick.Stop();EndVoice();HideAllEffects();DisposeTray();
        };
        Options();
        w.Loaded+=async(s,e)=>{
            SetupTray();
            Status("Ready","#38BDF8");prompt.Focus();
            if(testing)await Test();else ShowIntro();
        };
    }
    void Render(string file){
        w.UpdateLayout();
        var image=new RenderTargetBitmap((int)w.ActualWidth,(int)w.ActualHeight,96,96,PixelFormats.Pbgra32);
        image.Render((Visual)w.Content);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(image));
        using(var f=File.Create(file))encoder.Save(f);
    }
    async Task Test(){
        try{
            File.WriteAllText("geometry.txt",Run.Geometry());
            await Task.Run(()=>Run.TestGeometry());
            var fixture=Run.CheckWindowAndApi();
            await Task.Run(()=>Run.CheckStreamAsync(fixture));
            var labels=await Task.Run(()=>MatchControls(handle,"Local commands",true));
            if(labels.Count==0)throw new Exception("No local control found");
            var moved=await Task.Run(()=>TrackPosition(labels[0],"Local commands"));
            if(moved==null||moved.U<=moved.X)throw new Exception("Tracking failed");
            File.WriteAllText("labels.txt","Matching UI Automation elements in test window: "+labels.Count);
            var mapped=Run.Direct("Point to the center");Run.Rebase(mapped,new System.Drawing.Rectangle(200,100,400,300),1000,500);
            if(mapped.X!=400||mapped.Y!=500)throw new Exception("Window reference frame");
            if(ControlName("Find Settings")!="Settings"||ControlName("where is the save button?")!="save")throw new Exception("Control query");
            var unnamed=A11yBehavior.FindUnnamedFocusableControls(w);
            if(unnamed.Count>0)throw new Exception("Unnamed focusable controls: "+String.Join(", ",unnamed.ToArray()));
            var compactBtn=B("Compact");
            string initialCompactName=System.Windows.Automation.AutomationProperties.GetName(compactBtn);
            if(String.IsNullOrWhiteSpace(initialCompactName)||A11yBehavior.IsPuaGlyph(initialCompactName))throw new Exception("Compact button missing accessible name");
            object prevCompactContent=compactBtn.Content;
            compactBtn.Content="\uE70D";
            if(System.Windows.Automation.AutomationProperties.GetName(compactBtn)!="Expand view")throw new Exception("Compact button dynamic accessible name failed");
            compactBtn.Content=prevCompactContent;
            var syntheticPanel=new StackPanel();
            syntheticPanel.Children.Add(new TextBlock{Text="Choose target display and calibrate offsets across every monitor."});
            var syntheticInput=new TextBox();
            syntheticPanel.Children.Add(syntheticInput);
            A11yBehavior.ApplyToTree(syntheticPanel,null);
            if(System.Windows.Automation.AutomationProperties.GetLabeledBy(syntheticInput)!=null)throw new Exception("Multi-sentence description was misbound as LabeledBy");
            Render("home.png");ShowPulse("Listening…","Say a command");Render("notch.png");EndPulse();Settings(true);Render("settings.png");Settings(false);
            File.WriteAllText("speech-check.txt",await VoiceAvailability());
            if(!SimpleVoiceTask("Open Notepad")||SimpleVoiceTask("Open Notepad and send")||SimpleVoiceTask("Click"))throw new Exception("Voice scope check");
            if(!Model.ValidUrl("http://localhost:1234/v1",true)||Model.ValidUrl("https://somewhere.test/v1",true)||Model.ValidUrl("http://other.test",false))throw new Exception("Model URL check");
            Find<RadioButton>("Act").IsChecked=true;
            if(scope.Text==Full)throw new Exception("Scope restriction failed");
            Find<RadioButton>("Drive").IsChecked=true;
            if(scope.Text!=Full||!scope.IsEnabled)throw new Exception("Drive display selection");
            var trace=new List<string>();
            foreach(string t in new[]{"Open Notepad","Scroll down","Type hello","Press ctrl+f","Next tab","Zoom in","click","drag 20 30 to 60 80","Open Calculator","Open https://example.com"}){
                var run=new Run(s=>{}){Selection=models[1],MockInput=a=>trace.Add(a.Kind),Confirm=q=>true};
                run.Native(t,"drive");if(run.failed)throw new Exception(t+" "+run.Summary);
            }
            if(trace.Count!=10)throw new Exception("Dispatch incomplete");
            var reject=new Run(s=>{}){Selection=models[1],MockInput=a=>trace.Add(a.Kind),Confirm=q=>false};
            reject.Native("Click","drive");if(!reject.failed||trace.Count!=10)throw new Exception("Denial");
            foreach(string t in new[]{"press ctrl+alt+delete","open cmd.exe /c whoami","open file:///windows","just do something","click 120 30"}){
                var invalid=new Run(s=>{}){Selection=models[1],MockInput=a=>trace.Add(a.Kind),Confirm=q=>true};
                invalid.Native(t,"drive");if(!invalid.failed||trace.Count!=10)throw new Exception("Invalid command "+t);
            }
            foreach(string t in new[]{"Point to the center","Box 10 10 30 30","Arrow 10 20 50 50","Note Hey","Show grid","Marker 10 20 50 30 Hi","Explain 20 30 This is a field"}){
                if(Art(Run.Direct(t),600,400).Children.Count==0)throw new Exception("Missing artwork");
            }
            for(int i=0;i<5;i++){
                int n=0,count=0;bool seen=false,mark=false;
                var run=new Run(s=>{}){Selection=models[0],Context="previous",Rules="preference",
                  Confirm=q=>true,MockInput=a=>count++,Mark=a=>mark=true,Delay=1,
                  MockModel=(system,query)=>{
                    seen=query.Contains("previous")&&query.Contains("preference");
                    if(i==3)return "{\"action\":\"point\",\"x\":250,\"y\":390,\"text\":\"Here\"}";
                    if(i==4)return "{\"action\":\"click\",\"x\":2000,\"y\":0}";
                    return n++==0?"{\"action\":\"click\",\"x\":100,\"y\":200}":"{\"action\":\"done\",\"text\":\"Done\"}";
                  }};
                run.Native("test",i==0||i==4?"drive":i==2?"dry-run":"guide");
                if(count!=(i==0?1:0)||!seen||mark!=(i==3)||run.failed!=(i==1||i==4))throw new Exception("Vision routing "+i+" "+run.Summary);
            }
            var stop=new Run(s=>{}){Selection=models[1],MockInput=a=>trace.Add(a.Kind)};
            stop.Stop();stop.Native("Scroll down","drive");if(trace.Count!=10||!stop.failed)throw new Exception("Stop");
            await Do("demo","dry-run","","open Notepad",true,false);
            Render("demo.png");
            StreamBar(new Run(s=>{}){IsLive=true,LiveMic=true,LiveSound=true});
            badge.Close();badge=null;
            StreamBar(new Run(s=>{}){IsLive=true,LiveMic=true,LiveSound=true,HoldMode=true});
            badge.Close();badge=null;
            Clear();ShowVoice("VOICE   /   LISTENING","Listening…","Say a command, then pause.");
            Render("listening.png");
            File.WriteAllText("check.txt","PASS  playback guard, delayed speaker tail, stale mic frames, turn reset, hold to talk, requested drawing only, mixed marks, coordinates, one repair, UI Automation lookup and tracking, Live video cadence, audio packets, fragmented messages, multi-mark drawing, Guide isolation, pause and abort, PrintWindow test control, mock HTTP exchange, native commands, invalid targets, rejection, stop, voice routing, isolated scope, model endpoints, multi-turn mock, Guide, Preview, overlay, context, malformed coordinates");
        }catch(Exception e){File.WriteAllText("failure.txt",e.ToString());Environment.ExitCode=1;}
        w.Close();
    }
    [STAThread] static void Main(string[] args){
        System.Net.ServicePointManager.SecurityProtocol|=System.Net.SecurityProtocolType.Tls12;
        bool test=args.Contains("--self-test");
        try {
            Run.InitDpi();
            var application=new Application();
            var app=new App{testing=test};app.Init();
            if(test){app.w.ShowInTaskbar=false;app.w.Opacity=0;}
            application.Run(app.w);
        }catch(Exception e){
            if(test){File.WriteAllText("failure.txt",e.ToString());Environment.ExitCode=1;}
            else MessageBox.Show(e.Message,"PagatiDive");
        }
    }
}
}
