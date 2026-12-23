using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace PagatiDive {
internal sealed partial class Run {
    // Time comes from a monotonic clock. The driver may have seconds of PCM
    // left to play after Gemini's last packet or turnComplete message.
    internal sealed class EchoGuard {
        bool queued;
        long reopen;
        internal void Playing(){queued=true;}
        internal bool Blocked(long now,bool busy){
            if(busy)return true;
            if(queued){queued=false;reopen=now+720;}
            return now<reopen;
        }
    }
    static long Millis {get{return (long)(Stopwatch.GetTimestamp()*(1000.0/Stopwatch.Frequency));}}
    readonly EchoGuard echo=new EchoGuard();
    int captureGeneration;
    internal volatile bool HoldMode,FullDuplex;
    internal volatile bool Holding,Editing,MicReady;
    internal bool PlaybackActive {
        get{lock(soundLock)return echo.Blocked(Millis,playback!=null&&playback.Playing);}
    }
    bool CaptureAllowed {
        get{return IsLive&&LiveMic&&Sharing&&!stopped&&!paused&&!Reviewing&&!Editing&&!Muted&&(!HoldMode||Holding)&&(FullDuplex||!PlaybackActive);}
    }
    internal void DropCapture(){
        Interlocked.Increment(ref captureGeneration);MicReady=false;Level=0;
    }
    internal void SetHold(bool pressed){
        Holding=pressed;if(!pressed)DropCapture();
    }
    internal void SetFullDuplex(bool enabled){
        FullDuplex=enabled;
        if(!enabled){
            lock(soundLock){
                if(playback!=null&&playback.Playing){echo.Playing();DropCapture();}
            }
        }
    }
    // Only local input starts an interaction. Provider transcripts, frames
    // and tool replies cannot open a turn on their own.
    readonly object turnLock=new object();
    string userWords="";
    long expires,voiceLast,voiceAtAnswer,utteranceStartGap;
    int voicedFrames,bargeFrames,drawAttempts;
    bool typingTurn,drew,marksOff,answered,awaitingPostAction;
    // Live multi-step continuation state (guarded by turnLock).
    const int MaxAutoContinues=20;
    string activeGoal="",lastVoiceGoalParsed="";
    bool activeGoalMultiStep,autoContinuePending,toolActionSentThisTurn,anyToolCallThisTurn,autoContinueMode,userBargedIn;
    int autoContinueCount,noActionContinueStreak;
    long autoContinueReadyAt,autoContinueSinceMs;
    readonly List<string> liveCompletedSteps=new List<string>();
    internal bool MarksOff {get{lock(turnLock)return marksOff;}}
    internal bool AutoContinuePending {get{lock(turnLock)return autoContinuePending;}}
    internal int AutoContinueCount {get{lock(turnLock)return autoContinueCount;}}
    internal bool AllowToolWhileContinuing {get{lock(turnLock)return autoContinuePending||autoContinueMode;}}
    void CancelAutoContinueLocked(){
        autoContinuePending=false;
        autoContinueReadyAt=0;
        autoContinueSinceMs=0;
        toolActionSentThisTurn=false;
        anyToolCallThisTurn=false;
        noActionContinueStreak=0;
        activeGoalMultiStep=false;
        autoContinueMode=false;
        activeGoal="";
        liveCompletedSteps.Clear();
    }
    internal void CancelAutoContinue(){
        lock(turnLock){
            userBargedIn=true;
            CancelAutoContinueLocked();
        }
    }
    static bool IsLiveBlockerReply(string reply){
        if(String.IsNullOrWhiteSpace(reply))return false;
        return Regex.IsMatch(reply,@"(?i)\b(?:which (?:one|contact|chat|account|person|file)|multiple (?:contacts|matches|chats|results)|please confirm|could not find|couldn['’]?t find|cannot find|not logged in|sign in|log in|enter (?:your |the )?password|purchase|payment|checkout|confirm (?:deletion|deleting|delete)|permanently delete|blocked|permission denied|ambiguous)\b");
    }
    static bool IsLiveGoalCompleteReply(string reply){
        if(String.IsNullOrWhiteSpace(reply))return false;
        return Regex.IsMatch(reply,@"(?i)\b(?:message (?:has been |was )?sent|sent (?:the message|your message|""[^""]{1,60}""|'[^']{1,60}')|successfully sent|download (?:has )?started|started downloading|successfully downloaded|now playing|started playing|all steps? (?:are )?complete[d]?|task (?:is )?complete[d]?|finished (?:sending|playing|downloading|the task))\b");
    }
    void RecordLiveHelperTool(){
        lock(turnLock){
            anyToolCallThisTurn=true;
            if(!activeGoalMultiStep&&activeGoal.Length>0){
                var steps=DecomposeGoal(activeGoal);
                if(steps.Count>=2){
                    activeGoalMultiStep=true;
                    if(Memory!=null&&Memory.PlanStepCount==0)Memory.SetChecklist(steps);
                }
            }
            if(activeGoalMultiStep||(Memory!=null&&Memory.HasPendingPlanSteps))toolActionSentThisTurn=true;
        }
    }
    void UpdateGoalStateLocked(string words,bool clearIfSingle=false){
        string clean=(words??"").Trim();
        if(clean.Length==0)return;
        activeGoal=clean;
        if(IsContinuationPhrase(clean)&&Memory!=null&&Memory.HasPendingPlanSteps){
            activeGoalMultiStep=true;
            return;
        }
        var steps=DecomposeGoal(clean);
        activeGoalMultiStep=steps.Count>=2;
        if(Memory!=null&&!autoContinueMode){
            if(activeGoalMultiStep)Memory.SetChecklist(steps);
            else if(clearIfSingle)Memory.ClearPlan();
        }
    }
    void RecordLiveToolAction(string summary,string kind,string detail){
        RecordLiveToolAction(summary,kind,detail,"");
    }
    void RecordLiveToolAction(string summary,string kind,string detail,string openNote){
        string clean=SessionMemory.Redact((summary??"").Replace('\r',' ').Replace('\n',' ').Trim());
        if(clean.Length>120)clean=clean.Substring(0,119)+"…";
        lock(turnLock){
            toolActionSentThisTurn=true;
            if(clean.Length>0){
                liveCompletedSteps.Add(clean);
                if(liveCompletedSteps.Count>8)liveCompletedSteps.RemoveAt(0);
            }
            if(!activeGoalMultiStep&&activeGoal.Length>0){
                var steps=DecomposeGoal(activeGoal);
                if(steps.Count>=2){
                    activeGoalMultiStep=true;
                    if(Memory!=null&&Memory.PlanStepCount==0)Memory.SetChecklist(steps);
                }
            }
        }
        if(Memory!=null&&Memory.PlanStepCount>0){
            if(kind=="open"){
                Memory.MarkPlanStepDone("open");
                if(!String.IsNullOrEmpty(openNote)&&openNote.IndexOf("Opened & focused",StringComparison.OrdinalIgnoreCase)>=0)
                    Memory.MarkPlanStepDone("focus");
            }
            else if(kind=="focus_window")Memory.MarkPlanStepDone("focus");
            else if(kind=="click"||kind=="double click"){
                Memory.MarkPlanStepDone("focus");
            }
            else if(kind=="press"&&Regex.IsMatch(detail??"",@"(?i)enter|return")){
                Memory.MarkPlanStepDone("focus");
                var pending=Memory.PendingPlanSteps();
                bool msgPending=pending.Any(p=>p.IndexOf("message",StringComparison.OrdinalIgnoreCase)>=0||p.IndexOf("type",StringComparison.OrdinalIgnoreCase)>=0);
                bool searchPending=pending.Any(p=>p.IndexOf("search",StringComparison.OrdinalIgnoreCase)>=0);
                if(!searchPending&&!msgPending)Memory.MarkPlanStepDone("send");
            }else if(kind=="type"&&!String.IsNullOrEmpty(detail)){
                Memory.MarkPlanStepDone("focus");
                var pending=Memory.PendingPlanSteps();
                bool searchPending=pending.Any(p=>p.IndexOf("search",StringComparison.OrdinalIgnoreCase)>=0);
                bool isMsg=Regex.IsMatch(summary??"",@"(?i)\b(?:message|reply|chat box)\b");
                if(searchPending&&!isMsg){
                    Memory.MarkPlanStepDone("search");
                }else{
                    if(!Memory.MarkPlanStepDone("message"))Memory.MarkPlanStepDone("type");
                    if((detail.EndsWith("\n")||detail.EndsWith("\r"))&&!searchPending)Memory.MarkPlanStepDone("send");
                }
            }
        }
    }
    bool MaybeScheduleAutoContinue(string lastAssistant){
        if(!LiveControl||paused||stopped)return false;
        lock(turnLock){
            if(userBargedIn||autoContinueCount>=MaxAutoContinues)return false;
            if(IsLiveBlockerReply(lastAssistant))return false;
            if(!activeGoalMultiStep&&activeGoal.Length>0){
                var steps=DecomposeGoal(activeGoal);
                if(steps.Count>=2){
                    activeGoalMultiStep=true;
                    if(Memory!=null&&Memory.PlanStepCount==0)Memory.SetChecklist(steps);
                }
            }
            bool hasMemPending=Memory!=null&&Memory.HasPendingPlanSteps;
            bool hasWork=hasMemPending||activeGoalMultiStep;
            if(!hasWork)return false;
            if(!hasMemPending&&IsLiveGoalCompleteReply(lastAssistant))return false;
            if(hasMemPending&&IsLiveGoalCompleteReply(lastAssistant)&&liveCompletedSteps.Count>=2)return false;
            if(toolActionSentThisTurn||anyToolCallThisTurn){
                noActionContinueStreak=0;
            }else{
                // Keep nudging up to 2 times if Gemini only talked without calling desktop/helper tools.
                if(noActionContinueStreak>=2)return false;
                noActionContinueStreak++;
            }
            long now=Millis;
            toolActionSentThisTurn=false;
            anyToolCallThisTurn=false;
            autoContinuePending=true;
            autoContinueSinceMs=now;
            autoContinueReadyAt=now+500;
            awaitingPostAction=false;
            return true;
        }
    }
    string BuildAutoContinueNudgeLocked(){
        var sb=new StringBuilder();
        if(noActionContinueStreak>0){
            sb.Append("You have not executed the next required step yet. Call the desktop tool now to continue (do not just talk), or clearly state the exact blocker.");
        }else{
            sb.Append("Continue the active request based on the latest screen frame.");
        }
        if(activeGoal.Length>0)sb.Append(" Goal: ").Append(activeGoal.Length>240?activeGoal.Substring(0,240):activeGoal).Append(".");
        if(liveCompletedSteps.Count>0){
            sb.Append(" Completed so far: ").Append(String.Join("; ",liveCompletedSteps.ToArray())).Append(".");
        }
        if(Memory!=null){
            var pending=Memory.PendingPlanSteps();
            if(pending.Count>0){
                int take=Math.Min(pending.Count,6);
                sb.Append(" Remaining steps: ");
                for(int i=0;i<take;i++){
                    if(i>0)sb.Append(" | ");
                    sb.Append(pending[i]);
                }
                sb.Append(".");
            }
        }
        sb.Append(" Execute the next required step now, or confirm completion if everything requested is visibly done.");
        return SessionMemory.Redact(sb.ToString());
    }
    bool TryTakeAutoContinue(long lastFrameSent,out string nudge){
        nudge="";
        if(!LiveControl||paused||stopped)return false;
        long now=Millis;
        lock(turnLock){
            if(!autoContinuePending||userBargedIn||autoContinueCount>=MaxAutoContinues)return false;
            if(now<autoContinueReadyAt)return false;
            // Prefer waiting for a fresh frame pushed after the last turn completed, bounded at 1500ms.
            if(lastFrameSent<autoContinueSinceMs&&now-autoContinueSinceMs<1500)return false;
            nudge=BuildAutoContinueNudgeLocked();
            autoContinuePending=false;
            return nudge.Length>0;
        }
    }
    void BeginAutoContinueTurn(string nudge){
        lock(turnLock){
            Interlocked.Increment(ref revision);
            userWords=nudge;typingTurn=true;autoContinueMode=true;
            answered=false;awaitingPostAction=false;toolActionSentThisTurn=false;
            drew=true;drawAttempts=0;bargeFrames=0;
            autoContinueCount++;
            expires=Millis+35000;
        }
    }
    void EndTurnSoft(){
        lock(turnLock){
            userWords="";expires=0;voicedFrames=0;bargeFrames=0;voiceLast=0;voiceAtAnswer=0;
            utteranceStartGap=0;drew=true;typingTurn=false;autoContinueMode=false;
            answered=false;awaitingPostAction=false;
        }
    }
    internal void ToggleMarks(){
        lock(turnLock){marksOff=!marksOff;if(marksOff)drew=true;}
    }
    internal void SuppressMarks(){lock(turnLock)drew=true;}
    void BeginTurn(string words,bool typed){
        Interlocked.Increment(ref revision);
        userWords=words;typingTurn=typed;answered=false;awaitingPostAction=false;
        drew=false;drawAttempts=0;bargeFrames=0;
        if(!typed)lastVoiceGoalParsed="";
        expires=Millis+30000;
    }
    struct TurnSnapshot {
        internal int Revision,VoicedFrames,BargeFrames,DrawAttempts;
        internal string UserWords;
        internal long Expires,VoiceLast,VoiceAtAnswer,UtteranceStartGap;
        internal bool TypingTurn,Drew,Answered,AwaitingPostAction;
    }
    TurnSnapshot SnapshotTurn(){
        lock(turnLock){
            return new TurnSnapshot{
                Revision=Volatile.Read(ref revision),UserWords=userWords,Expires=expires,
                VoiceLast=voiceLast,VoiceAtAnswer=voiceAtAnswer,UtteranceStartGap=utteranceStartGap,
                VoicedFrames=voicedFrames,BargeFrames=bargeFrames,DrawAttempts=drawAttempts,
                TypingTurn=typingTurn,Drew=drew,Answered=answered,AwaitingPostAction=awaitingPostAction
            };
        }
    }
    void RestoreTurn(TurnSnapshot snap){
        lock(turnLock){
            Interlocked.Exchange(ref revision,snap.Revision);
            userWords=snap.UserWords;expires=snap.Expires;voiceLast=snap.VoiceLast;
            voiceAtAnswer=snap.VoiceAtAnswer;utteranceStartGap=snap.UtteranceStartGap;
            voicedFrames=snap.VoicedFrames;bargeFrames=snap.BargeFrames;drawAttempts=snap.DrawAttempts;
            typingTurn=snap.TypingTurn;drew=snap.Drew;answered=snap.Answered;awaitingPostAction=snap.AwaitingPostAction;
        }
    }
    void TextRequest(string words){
        if(String.IsNullOrWhiteSpace(words))return;
        string clean=words.Trim();
        lock(turnLock){
            userBargedIn=false;
            autoContinueMode=false;
            autoContinueCount=0;
            autoContinuePending=false;
            autoContinueReadyAt=0;
            autoContinueSinceMs=0;
            toolActionSentThisTurn=false;
            anyToolCallThisTurn=false;
            noActionContinueStreak=0;
            liveCompletedSteps.Clear();
            BeginTurn(clean,true);
            voiceLast=0;voicedFrames=0;utteranceStartGap=long.MaxValue;
            if(LiveControl)UpdateGoalStateLocked(clean,true);
            else{activeGoal="";activeGoalMultiStep=false;}
        }
    }
    void EndTurn(){
        lock(turnLock){
            userWords="";expires=0;voicedFrames=0;bargeFrames=0;voiceLast=0;voiceAtAnswer=0;
            utteranceStartGap=0;drew=true;typingTurn=false;autoContinueMode=false;
            answered=false;awaitingPostAction=false;toolActionSentThisTurn=false;
        }
    }
    void RefreshTurnForDesktopAction(){
        lock(turnLock){
            if(expires>0){expires=Millis+45000;awaitingPostAction=true;}
        }
    }
    bool ConsumePostActionHold(){
        long now=Millis;
        lock(turnLock){
            if(!awaitingPostAction||expires<=now)return false;
            awaitingPostAction=false;
            answered=false;
            expires=now+45000;
            return true;
        }
    }
    bool HandleInterrupted(){
        long now=Millis;
        lock(turnLock){
            userBargedIn=true;
            CancelAutoContinueLocked();
            // Preserve a newer un-answered voice turn opened during barge-in.
            if(!typingTurn&&!answered&&expires>now&&voiceLast>0&&now-voiceLast<3500){
                answered=false;
                return false;
            }
        }
        Interlocked.Increment(ref revision);
        EndTurn();
        return true;
    }
    void HeardSamples(byte[] pcm){
        long energy=0;
        for(int i=0;i+1<pcm.Length;i+=2){
            int sample=BitConverter.ToInt16(pcm,i);
            energy+=(long)sample*sample;
        }
        int samples=pcm.Length/2;
        long now=Millis;
        lock(turnLock){
            if(samples<1||energy<samples*180L*180L){voicedFrames=0;bargeFrames=0;return;}
            bool strong=energy>=samples*420L*420L;
            if(strong)bargeFrames++;else bargeFrames=0;
            if(voicedFrames==0||now-voiceLast>280){
                voicedFrames=0;
                utteranceStartGap=voiceLast==0?long.MaxValue:now-voiceLast;
            }
            voiceLast=now;
            // Two voiced 50 ms packets open a fresh turn; a single click cannot arm a mark.
            if(++voicedFrames<2)return;
            if(expires<=now){
                // Do not let low-level room noise or speaker tail cancel a pending multi-step continuation.
                if(autoContinuePending&&(!strong||bargeFrames<3))return;
                userBargedIn=true;
                CancelAutoContinueLocked();
                autoContinueCount=0;
                BeginTurn("",false);
                expires=now+16000;
                return;
            }
            if(typingTurn){
                // Never let low-energy noise or echo cancel an active typed request.
                if(strong&&bargeFrames>=3){
                    userBargedIn=true;
                    CancelAutoContinueLocked();
                    autoContinueCount=0;
                    BeginTurn("",false);
                    expires=now+16000;
                }
                return;
            }
            if(answered&&now-voiceAtAnswer>400&&utteranceStartGap>=700){
                userBargedIn=true;
                CancelAutoContinueLocked();
                autoContinueCount=0;
                BeginTurn("",false);
            }
            if(!typingTurn)expires=now+16000;
        }
    }
    bool InputWords(string words){
        lock(turnLock){
            long now=Millis;
            if(typingTurn||expires<=now||voiceLast==0||Muted||(!FullDuplex&&answered&&now-voiceLast>3500))return false;
            if(userWords.Length<3000)userWords+=words;
            if(userWords.Length>3200)userWords=userWords.Substring(userWords.Length-3200);
            if(LiveControl){
                userBargedIn=false;
                string trimmed=userWords.Trim();
                if(trimmed.Length>0&&!String.Equals(trimmed,lastVoiceGoalParsed,StringComparison.Ordinal)){
                    bool wasFresh=lastVoiceGoalParsed.Length==0;
                    lastVoiceGoalParsed=trimmed;
                    if(wasFresh)liveCompletedSteps.Clear();
                    if(!IsContinuationPhrase(trimmed)){
                        autoContinueCount=wasFresh?0:autoContinueCount;
                        UpdateGoalStateLocked(trimmed,true);
                    }else if(Memory!=null&&Memory.HasPendingPlanSteps){
                        activeGoal=trimmed;
                        activeGoalMultiStep=true;
                    }
                }
            }
            return true;
        }
    }
    string CurrentUserWords(){
        lock(turnLock)return userWords.Trim();
    }
    bool HasRequest {get{lock(turnLock)return expires>Millis;}}
    bool NamedRequest {get{lock(turnLock)return expires>Millis&&!String.IsNullOrWhiteSpace(userWords);}}
    bool AcceptResponse(){
        lock(turnLock){
            long now=Millis;
            if(expires<=now)return false;
            if(!answered)voiceAtAnswer=now;
            answered=true;expires=now+25000;return true;
        }
    }
    static bool WantsMarks(string input){
        if(String.IsNullOrWhiteSpace(input))return false;
        // Clause-scoped mark negation so "Find the Clear button", "Don't stop, highlight that",
        // and "काम नहीं कर रहा, दिखाओ" stay enabled while "Do not draw a circle" stays blocked.
        if(Regex.IsMatch(input,@"(?i)\b(?:don['’]?t|do not|never|without|avoid|disable|stop|no)\s+(?:\w+\s+){0,2}(?:draw\w*|mark\w*|show\w*|circle\w*|point\w*|highlight\w*|annotat\w*|arrow\w*|box\w*|overlay\w*|marker\w*|underline\w*)\b|\b(?:clear|hide|remove)\s+(?:all\s+|the\s+)?(?:marks?|drawings?|overlay|annotations?|highlights?)\b|\b(?:mat|nahi|na)\s+(?:dikh\w*|draw\w*|mark\w*|circle\w*|highlight\w*|lagao)\b|\b(?:dikh\w*|draw\w*|mark\w*|circle\w*|highlight\w*)\s+(?:mat|nahi)\b|(?:मत|नहीं|न)\s*(?:दिखा\w*|निशान|घेरा|मार्क\w*|हाइलाइट|ड्रा|खींच\w*|बना\w*)|(?:दिखा\w*|निशान|घेरा|मार्क\w*|हाइलाइट)\s*(?:मत|नहीं)"))return false;
        return Regex.IsMatch(input,@"(?i)\b(?:where(?:'s|\s+is)?|tell me where|show me|show us|find|locate|point (?:at|to|out|it out)|highlight|draw|circle(?: it)?|mark(?:er| it)?|outline|underline|annotate|sketch|put an arrow|(?:write|type) (?:beside|inside|next to|on screen)|explain .{0,30}(?:on screen|beside|inside|marker|drawing|typing|highlight)|dikh(?:a|ao|ana)|kaha[n]?|batao kaha[n]?|likh(?:o|kar)?|samjha.{0,20}(?:marker|draw|mark|likh))\b|दिखा|कहाँ|कहां|बताओ\s*कहाँ|निशान|घेरा|मार्क|हाइलाइट|मार्कर|लिखकर");
    }
    string RequestedLabel(){
        string words;
        lock(turnLock)words=userWords.Trim();
        if(words.Length==0)return null;
        string direct=App.ControlName(words);
        if(direct!=null)return direct;
        string cleaned=Regex.Replace(words,@"(?i)^(?:please|kindly|hey dive|ok|okay|can you|could you|would you|just)\s+","").Trim();
        cleaned=Regex.Replace(cleaned,@"(?i)^(?:please|just)\s+","").Trim();
        var m=Regex.Match(cleaned,@"(?i)^(?:find|highlight|show me|locate|where(?:'s|\s+is)|point (?:at|to)|mark(?:er)?|circle|outline|underline|explain)(?:\s+(?:the|a|an|my))?\s+(.{1,60}?)(?:\s+(?:button|control|menu|tab|icon|field|box))?(?:\s+(?:on screen|with a marker|in yellow))?[.?!]?$");
        if(!m.Success)return null;
        string s=m.Groups[1].Value.Trim(' ','"');
        if(s.Length==0||s.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries).Length>5)return null;
        if(Regex.IsMatch(s,@"(?i)^(?:this|that|it|here|briefly|clearly|again)$"))return null;
        return s;
    }
    bool CanMark(int v){
        lock(turnLock)return v==Volatile.Read(ref revision)&&expires>Millis&&!marksOff&&!drew&&WantsMarks(userWords);
    }
    bool TryDraw(int v){
        lock(turnLock){
            if(!CanMark(v)||paused||stopped)return false;
            drew=true;return true;
        }
    }
    internal void PauseStream(bool value){
        paused=value;DropCapture();
        if(value){
            Holding=false;Interlocked.Increment(ref revision);CancelAutoContinue();EndTurn();Silence();
            int dropped=0;
            string unused;
            while(Incoming.TryDequeue(out unused))dropped++;
            if(dropped>0&&Subtitle!=null)Subtitle("Paused  ·  Cleared "+dropped+" queued follow-up"+(dropped==1?"":"s")+".");
        }
    }
}
}
