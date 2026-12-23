using System;
using System.Diagnostics;
using NativeVoice=Windows.Media.SpeechRecognition;
using System.Threading;
using System.Linq;
using System.Collections.Generic;
using System.Speech.Recognition;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using System.Text.RegularExpressions;

namespace PagatiDive {
partial class App {
    bool wake, capturing, checking, useWinRT, webDictation;
    int desktopVoiceFailures;
    NativeVoice.SpeechRecognizer native;
    CancellationTokenSource nativeStop;
    Task nativeCleanup=Task.FromResult(0);
    DispatcherTimer tick;
    readonly List<Rectangle> bars=new List<Rectangle>();
    int audio;
    Window badge;
    string trigger="Hey Dive";
    static readonly string[] Simple={"Open Notepad","Open Calculator","Open Paint","Open File Explorer","Open Chrome","Open Edge","Scroll up","Scroll down","Double click","Click","Right click","Cancel","Stop listening","Show grid","Clear marks","Point to the center","Next tab","Previous tab","Switch app","New tab","Zoom in","Zoom out","Page down","Page up","Undo","Select all","Find","Copy","Paste","Press enter","Press tab","Go back","Go forward","Find Settings","Find Search","Find Save","Find Share","Find Print","Find File","Find Help","Find Windows icon","Find Start","Click Start","Click Windows icon","Click match one","Press Windows key","Press control C","Press control V","Press control A","Press control S","Press control Z","Press Alt Tab","Press Windows E","Press escape","What is on my screen","Where is search","Summarize this screen","Explain this window","Show me where to click","Open Word","Open Excel","Open PowerPoint"};
    static async Task<string> VoiceAvailability(){
        string info="";
        try{info="Desktop grammar engines "+SpeechRecognitionEngine.InstalledRecognizers().Count;}catch(Exception e){info=e.Message;}
        try{info+="; WinRT grammars "+String.Join(", ",NativeVoice.SpeechRecognizer.SupportedGrammarLanguages.Select(l=>l.LanguageTag));}
        catch(Exception e){info+="; "+e.Message;}
        try{
            var lang=NativeVoice.SpeechRecognizer.SupportedGrammarLanguages.First(l=>l.LanguageTag.StartsWith("en-"));
            using(var r=new NativeVoice.SpeechRecognizer(lang)){
                r.Constraints.Add(new NativeVoice.SpeechRecognitionListConstraint(Simple,"test"));
                var result=await r.CompileConstraintsAsync().AsTask();
                info+="; WinRT grammar test "+result.Status;
            }
        }catch(Exception e){info+="; WinRT grammar "+e.Message;}
        return info;
    }
    void Waveform(){
        var pane=Find<Canvas>("Wave");
        for(int i=0;i<64;i++){
            double x=10+i*4.75;
            var bar=new Rectangle{RadiusX=1.3,RadiusY=1.3,Width=2.6,Fill=(Brush)new BrushConverter().ConvertFrom(x<105?"#22D3EE":x<205?"#38BDF8":"#818CF8")};
            Canvas.SetLeft(bar,x);pane.Children.Add(bar);bars.Add(bar);
        }
        var clock=Stopwatch.StartNew();
        Action refresh=()=>{
            double t=clock.Elapsed.TotalSeconds;
            int level=Volatile.Read(ref audio);
            int i=0;
            foreach(var bar in bars){
                double x=Canvas.GetLeft(bar),f=Math.Max(0,1-Math.Abs(x-152)/155);
                double h=3+Math.Pow(Math.Sin(i++*.39+t*2.8),2)*(9+f*45)*(0.35+Math.Pow(Math.Cos(x*.051+t*1.5),2))*(capturing?1+level/48.0:.82);
                bar.Height=Math.Min(h,120);Canvas.SetTop(bar,61-bar.Height/2);bar.Opacity=.25+f*.74;
            }
            Find<Ellipse>("Pulse").Opacity=capturing?.82+.17*Math.Sin(t*7):.48+.12*Math.Sin(t*2.8);
        };
        refresh();tick=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(55)};
        tick.Tick+=(o,e)=>{if(w.IsVisible&&w.WindowState!=WindowState.Minimized&&Find<FrameworkElement>("Welcome").IsVisible)refresh();};
        if(!testing)tick.Start();
    }
    void ShowVoice(string state,string title,string help){
        Find<FrameworkElement>("Report").Visibility=Visibility.Collapsed;
        Find<FrameworkElement>("Welcome").Visibility=Visibility.Visible;
        T("VoiceState").Text=state;T("HeroTitle").Text=title;T("HeroHelp").Text=help;
    }
    void ResetVoice(){
        T("VoiceState").Text=webDictation?(wake?"VOICE   /   ON · ONLINE DICTATION":"ONLINE DICTATION   /   MIC OFF"):wake?"VOICE   /   ON":"VOICE   /   OFF";
        T("HeroTitle").Text=wake?"Say “Hey Dive”":"What can I help with?";
        T("HeroHelp").Text=wake?"Pause for the tone, then speak. Say “Stop listening” to mute.":"Type a request or use the microphone.";
        B("Wake").Content=wake?"Hey Dive on":"Enable Hey Dive";
        B("Wake").Background=(Brush)new BrushConverter().ConvertFrom(wake?"#0284C7":"#1E2538");
        B("Wake").Foreground=(Brush)new BrushConverter().ConvertFrom(wake?"#FFFFFF":"#CBE7FF");
        T("MicText").Text="Speak";
        if(current==null&&!capturing&&!checking)Status("Ready","#38BDF8");
    }
    void EndVoice(){
        var previous=speech;speech=null;capturing=false;Volatile.Write(ref audio,0);
        var stop=nativeStop;nativeStop=null;
        var prevNative=native;native=null;
        if(prevNative!=null){
            try{
                var stopping=prevNative.StopRecognitionAsync().AsTask();
                nativeCleanup=stopping.ContinueWith(t=>{var ignored=t.Exception;},TaskScheduler.Default);
            }catch(Exception){}
        }
        if(stop!=null)try{stop.Cancel();}catch(ObjectDisposedException){}
        if(previous!=null){try{previous.RecognizeAsyncCancel();previous.Dispose();}catch(Exception){}}
        if(!closed){ResetVoice();EndPulse();}
    }
    void VoiceSettings(){
        if(current!=null)return;
        EndVoice();
        string note="Standard voice uses English recognition on this PC. When free dictation is unavailable, the offline grammar supports common requests such as Open Notepad, Click and Scroll down.\n\nEnable Windows online dictation for free-form English tasks this session? Microsoft may receive command audio. This requires Windows online speech recognition. The wake phrase and stop commands stay local.\n\nYes enables online task dictation. No uses local recognition. Cancel leaves the setting unchanged.";
        var decision=MessageBox.Show(w,note,"PagatiDive · Voice settings",MessageBoxButton.YesNoCancel,MessageBoxImage.Question,MessageBoxResult.Cancel);
        if(decision!=MessageBoxResult.Cancel)webDictation=decision==MessageBoxResult.Yes;
        T("Hint").Text=webDictation?"Windows online dictation enabled":"Local voice selected";
        B("VoiceOptions").ToolTip=webDictation?"Voice settings · Online dictation":"Voice settings · Local voice";
        ResetVoice();Resume();
    }
    void OnWake(){
        if(current!=null)return;
        if(wake){wake=false;EndVoice();return;}
        EndVoice();
        wake=true;Listen(0);
    }
    void Voice(){
        if(current!=null)return;
        if(capturing){EndVoice();if(wake)Listen(0);return;}
        EndVoice();Listen(1);
    }
    void Resume(){
        if(!closed && wake && speech==null && native==null && current==null && !checking)Listen(0);
    }
    // 0 waits for the wake phrase. 1 captures a command. 2 confirms a short allowlisted local action.
    // 3 listens for the stop phrase during a task. No speech can approve the safety gate.
    void Heard(int phase,string said,double conf){
        if(phase==3){
            if(current!=null&&wake&&conf>=.65&&said.Equals(trigger,StringComparison.OrdinalIgnoreCase)){Steer(true);return;}
            if(current!=null&&wake){
                if(conf>=.65 && said!=""){current.Stop();}
                else Listen(3);
            }else Resume();
            return;
        }
        if(conf>=.63&&said.Equals("Stop listening",StringComparison.OrdinalIgnoreCase)){wake=false;ResetVoice();return;}
        if(phase==0){
            if(conf>=.63&&said.Equals(trigger,StringComparison.OrdinalIgnoreCase)){
                RestoreMain();
                Listen(1);
            }else Resume();
            return;
        }
        if(phase==2){
            if(conf>=.75&&said.Equals("Run task",StringComparison.OrdinalIgnoreCase)&&taskToConfirm==prompt.Text)Submit(true);
            else {T("Hint").Text="Voice request canceled";Resume();}
            return;
        }
        if(conf<.4||said==""||said.Equals("cancel",StringComparison.OrdinalIgnoreCase)){
            T("Hint").Text="No clear command. Try again.";Resume();return;
        }
        prompt.Text=said;prompt.CaretIndex=said.Length;
        if(!wake){T("Hint").Text="Voice captured · press Enter to run";prompt.Focus();return;}
        T("Hint").Text="Running voice command";
        if(HandleMark(said)){Resume();return;}
        Submit(true);
    }
    void ShowListening(int phase){
        capturing=phase==1||phase==2;
        if(capturing)ShowPulse(phase==2?taskToConfirm:"Listening…",phase==2?"Say Run task or Cancel":webDictation?"Online dictation":"Voice command");
        else EndPulse();
        ResetVoice();
        if(useWinRT && wake)T("VoiceState").Text=webDictation?"VOICE   /   ONLINE DICTATION":"VOICE   /   COMMANDS";
        if(phase==1){
            ShowVoice("VOICE   /   LISTENING","Listening…",webDictation?"Online dictation · Command audio may go to Microsoft.":useWinRT?"Try “Open Notepad”, “Click” or “Scroll down”. Type longer requests.":"Say your task now. Pause when you’re done.");
            T("MicText").Text="Stop mic";
            Status("Listening","#22D3EE");
        }
        if(phase==2){ShowVoice("VOICE   /   CHECK COMMAND",taskToConfirm,"Say “Run task” to use Drive locally on your primary screen, or “Cancel”.");T("MicText").Text="Cancel";}
    }
    async void NativeListen(int phase,string[] words){
        var stop=new CancellationTokenSource();nativeStop=stop;
        NativeVoice.SpeechRecognizer rec=null;
        try{
            var priorCleanup=nativeCleanup;
            if(priorCleanup!=null&&!priorCleanup.IsCompleted){
                try{await Task.WhenAny(priorCleanup,Task.Delay(600,stop.Token));}catch(Exception){}
            }
            if(stop.IsCancellationRequested||closed)return;
            var language=NativeVoice.SpeechRecognizer.SupportedGrammarLanguages.FirstOrDefault(l=>l.LanguageTag.StartsWith("en-"));
            if(language==null)throw new Exception("Install a Windows English speech pack.");
            rec=new NativeVoice.SpeechRecognizer(language);native=rec;
            if(phase==1&&webDictation)rec.Constraints.Add(new NativeVoice.SpeechRecognitionTopicConstraint(NativeVoice.SpeechRecognitionScenario.Dictation,"task"));
            else rec.Constraints.Add(new NativeVoice.SpeechRecognitionListConstraint(words,"PagatiDive"));
            var compiled=await rec.CompileConstraintsAsync().AsTask(stop.Token);
            if(compiled.Status!=NativeVoice.SpeechRecognitionResultStatus.Success)throw new Exception("The Windows command grammar is unavailable.");
            if(stop.IsCancellationRequested)return;
            rec.Timeouts.InitialSilenceTimeout=TimeSpan.FromSeconds(phase==0||phase==3?25:10);
            ShowListening(phase);
            if(phase==1&&wake)System.Media.SystemSounds.Asterisk.Play();
            var result=await rec.RecognizeAsync().AsTask(stop.Token);
            if(closed||native!=rec||stop.IsCancellationRequested)return;
            var state=result.Status.ToString();
            if(state!="Success" && state!="InitialSilenceTimeout" && state!="BabbleTimeout" && state!="NoMatch")throw new Exception("Speech service returned "+state);
            string text=state=="Success"?result.Text.Trim():"";
            double confidence=result.Confidence.ToString()=="High"?.95:result.Confidence.ToString()=="Medium"?.72:0;
            native=null;nativeStop=null;rec.Dispose();rec=null;
            capturing=false;EndPulse();ResetVoice();Heard(phase,text,confidence);
        }catch(OperationCanceledException){}
        catch(Exception e){
            if(!stop.IsCancellationRequested&&!closed){
                if(phase==1 && webDictation){webDictation=false;B("VoiceOptions").ToolTip="Voice settings · Local voice";}
                wake=false;if(native==rec)native=null;if(nativeStop==stop)nativeStop=null;capturing=false;EndPulse();ResetVoice();
                if(phase!=3)Report("Voice unavailable",e.Message+"\nCheck Windows microphone access, the default input device and the English speech pack. You can still type.");
            }
        }finally{
            if(rec!=null){
                try{var ignoreStop=rec.StopRecognitionAsync().AsTask().ContinueWith(t=>{var ignored=t.Exception;try{rec.Dispose();}catch(Exception){}},TaskScheduler.Default);}
                catch(Exception){try{rec.Dispose();}catch(Exception){}}
            }
            if(nativeStop==stop)nativeStop=null;
            stop.Dispose();
        }
    }
    void Listen(int phase){
        if(closed||speech!=null||native!=null||nativeStop!=null)return;
        string[] words=phase==0?new[]{trigger,"Stop listening"}:phase==2?new[]{"Run task","Cancel","Stop listening"}:phase==3?new[]{"Stop Dive","Stop task",trigger}:Simple;
        if(useWinRT||webDictation&&phase==1){NativeListen(phase,words);return;}
        try {
            var info=SpeechRecognitionEngine.InstalledRecognizers().FirstOrDefault(r=>r.Culture.TwoLetterISOLanguageName=="en");
            if(info==null)throw new Exception("Windows desktop speech unavailable");
            var sr=new SpeechRecognitionEngine(info);speech=sr;
            var phrase=new GrammarBuilder{Culture=info.Culture};phrase.Append(new Choices(words));
            sr.LoadGrammar(new Grammar(phrase){Name="commands",Priority=8});
            if(phase==1)sr.LoadGrammar(new DictationGrammar());
            sr.InitialSilenceTimeout=TimeSpan.FromSeconds(phase==0||phase==3?0:10);
            sr.SetInputToDefaultAudioDevice();
            sr.AudioLevelUpdated+=(o,a)=>Volatile.Write(ref audio,a.AudioLevel);
            sr.RecognizeCompleted+=(o,e)=>w.Dispatcher.BeginInvoke(new Action(()=>{
                if(closed||sr!=speech)return;
                string said=e.Error==null&&!e.Cancelled&&e.Result!=null?e.Result.Text.Trim():"";
                double conf=said.Length==0?0:e.Result.Confidence;
                EndVoice();
                if(e.Error!=null){
                    if(++desktopVoiceFailures>=2)useWinRT=true;
                    NativeListen(phase,words);return;
                }
                desktopVoiceFailures=0;
                Heard(phase,said,conf);
            }));
            ShowListening(phase);
            if(phase==1&&wake)System.Media.SystemSounds.Asterisk.Play();
            sr.RecognizeAsync(RecognizeMode.Single);
        }catch(Exception){
            EndVoice();
            if(++desktopVoiceFailures>=2)useWinRT=true;
            NativeListen(phase,words);
        }
    }
    static bool SimpleVoiceTask(string s){
        return Regex.IsMatch(s,@"^(open (notepad|calculator|paint|file explorer|chrome|edge)|scroll (up|down))$",RegexOptions.IgnoreCase);
    }
    string taskToConfirm="";
}
}
