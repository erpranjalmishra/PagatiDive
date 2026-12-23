using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Linq;
using System.Diagnostics;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace PagatiDive {
internal sealed partial class Run {
    // In-memory provider fixture. The real message encoder, fragmentation reader and tool dispatcher run unchanged.
    sealed class ScriptedSocket : WebSocket {
        public ConcurrentQueue<string> Sent=new ConcurrentQueue<string>();
        public ConcurrentQueue<string> Replies=new ConcurrentQueue<string>();
        byte[] current;int offset;
        bool aborted;
        public override WebSocketCloseStatus? CloseStatus{get{return null;}}
        public override string CloseStatusDescription{get{return "";}}
        public override WebSocketState State{get{return aborted?WebSocketState.Aborted:WebSocketState.Open;}}
        public override string SubProtocol{get{return null;}}
        public override void Abort(){aborted=true;}
        public override void Dispose(){Abort();}
        public override Task CloseAsync(WebSocketCloseStatus c,string d,CancellationToken t){Abort();return Task.FromResult(0);}
        public override Task CloseOutputAsync(WebSocketCloseStatus c,string d,CancellationToken t){return CloseAsync(c,d,t);}
        public override Task SendAsync(ArraySegment<byte> b,WebSocketMessageType type,bool last,CancellationToken t){
            t.ThrowIfCancellationRequested();Sent.Enqueue(Encoding.UTF8.GetString(b.Array,b.Offset,b.Count));return Task.FromResult(0);
        }
        public override async Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> b,CancellationToken t){
            if(current==null){
                string msg;
                while(!Replies.TryDequeue(out msg))await Task.Delay(5,t);
                current=Encoding.UTF8.GetBytes(msg);offset=0;
            }
            int n=Math.Min(17,current.Length-offset);
            Array.Copy(current,offset,b.Array,b.Offset,n);offset+=n;
            bool last=offset==current.Length;
            if(last)current=null;
            return new WebSocketReceiveResult(n,WebSocketMessageType.Text,last);
        }
    }
    static Map Packet(object data){return Json().Deserialize<Map>(Json().Serialize(data));}
    static void ExpectLocationError(string example){
        try{Step.Parse(example);}catch(LocationError){return;}
        throw new Exception("Unverified location accepted "+example);
    }
    static void CheckLocations(){
        foreach(string command in new[]{"click","point","box","arrow","double click","right click"}){
            var named=Step.Parse(Json().Serialize(new{action=command,target="Start",x=30}));
            if(named.Label!="Start"||named.X!=-1||named.Y!=-1)throw new Exception("Incomplete named control");
            if(!StartBox().IsEmpty){
                var resolver=new Run(x=>{}){area=ScreenBounds};
                resolver.Align(named,GetForegroundWindow(),true);
                if(named.Region!=StartBox()||named.Exact!=Center(StartBox()))throw new Exception("Failed to resolve Start");
            }
        }
        var byText=Step.Parse("{\"action\":\"box\",\"text\":\"Windows icon\"}");
        if(byText.Label!="Windows icon"||byText.X!=-1)throw new Exception("Missing target from label");
        var point=Step.Parse("{\"action\":\"point\",\"position\":{\"x\":\"45%\",\"y\":\"173.0\"}}");
        var box=Step.Parse("{\"action\":\"box\",\"box_2d\":[120,240,380,610]}");
        var norm=Step.Parse("{\"action\":\"point\",\"x\":0.63,\"y\":0.48}");
        var simple=Step.Parse("{\"action\":\"box\",\"x\":333,\"y\":40}");
        if(point.X!=450||point.Y!=173||box.X!=240||box.Y!=120||box.U!=610||box.V!=380||norm.X!=630||norm.Y!=480||simple.Kind!="point")
            throw new Exception("Position formats");
        foreach(var example in new[]{"{\"action\":\"click\"}","{\"action\":\"click\",\"x\":10}","{\"action\":\"drag\",\"target\":\"Save\",\"x\":30,\"y\":20}","{\"action\":\"click\",\"x\":1100,\"y\":0}","{\"action\":\"move\",\"x\":\"-1\",\"y\":0}","{\"action\":\"click\",\"x\":true,\"y\":20}","{\"action\":\"click\",\"x\":\"NaN\",\"y\":20}","{\"action\":\"ink\",\"points\":[{\"x\":2,\"y\":15},{\"x\":4}]}"})ExpectLocationError(example);
        int attempts=0;int applied=0;bool marked=false;
        var loop=new Run(s=>{}){Selection=Model.Options()[0],MockInput=a=>applied++,Mark=a=>marked=true,
            MockModel=(s,q)=>++attempts==1?"{\"action\":\"click\"}":"{\"action\":\"point\",\"x\":450,\"y\":280}"};
        loop.Native("show me where","guide");
        if(loop.failed||attempts!=2||applied!=0||!marked)throw new Exception("Bounded recovery");
    }
    static async Task CheckEcho(){
        var guard=new EchoGuard();
        if(guard.Blocked(0,false))throw new Exception("Initial mic");
        guard.Playing();
        if(!guard.Blocked(10,true)||!guard.Blocked(5010,true)||!guard.Blocked(5060,false)||!guard.Blocked(5779,false)||guard.Blocked(5781,false))
            throw new Exception("Speaker queue and tail");
        var channel=new ScriptedSocket();
        var r=new Run(s=>{}){IsLive=true,Sharing=true,LiveMic=true,LiveSound=true,link=channel,area=ScreenBounds};
        int played=0;int drawn=0;
        r.TestPlayback=data=>played++;r.PaintMarks=marks=>drawn+=marks.Count;
        var answer=Packet(new{modelTurn=new{parts=new[]{new{inlineData=new{mimeType="audio/pcm;rate=24000",data="AQABAA=="}}}},outputTranscription=new{text="Show me the Start button"}});
        var highlight=Packet(new{name="illustrate",args=new{marks=new[]{new{action="point",x=12,y=18}}}});
        var token=r.finish.Token;
        var pcm=Enumerable.Repeat((byte)6,1600).ToArray();
        r.lastFrame=Stopwatch.GetTimestamp();
        r.Content(answer);
        r.Content(Packet(new{inputTranscription=new{text="Draw an arrow"}}));
        r.Tool(highlight,r.revision);
        if(drawn!=0||played!=0||r.HasRequest)throw new Exception("Unsolicited turn accepted");
        await r.SendVoice(new byte[1600],0,token);await r.SendVoice(new byte[1600],0,token);
        if(r.HasRequest)throw new Exception("Silent turn");
        await r.SendVoice(pcm,0,token);await r.SendVoice(pcm,0,token);
        r.Content(answer);
        if(played!=0||r.PlaybackActive)throw new Exception("Room noise triggered playback");
        r.Content(Packet(new{inputTranscription=new{text="What time is it?"}}));
        if(played!=1)throw new Exception("Delayed user transcript dropped audio");
        r.Tool(highlight,r.revision);
        if(drawn!=0||!r.NamedRequest)throw new Exception("Unrequested drawing");
        // A microphone send waiting behind a video frame must be rechecked.
        await r.writes.WaitAsync(token);
        var pending=r.SendVoice(pcm,r.captureGeneration,token);
        r.Content(answer);r.writes.Release();await pending;
        r.Content(Packet(new{turnComplete=true}));
        int count=channel.Sent.Count;
        if(count!=4||played!=2||r.CaptureAllowed||r.HasRequest)throw new Exception("Audio feedback guard");
        await r.SendVoice(pcm,r.captureGeneration,token);
        r.Content(answer);r.Tool(highlight,r.revision);
        if(channel.Sent.Count!=count||played!=2||drawn!=0)throw new Exception("Loop on speaker tail");
        await Task.Delay(810);
        if(!r.CaptureAllowed)throw new Exception("Mic did not reopen");
        await r.SendVoice(pcm,0,token);
        if(channel.Sent.Count!=count)throw new Exception("Old microphone buffer was replayed");
        r.HoldMode=true;
        if(r.CaptureAllowed)throw new Exception("Push to talk opened early");
        r.SetHold(true);
        if(!r.CaptureAllowed)throw new Exception("Hold to talk");
        r.SetHold(false);
        if(r.CaptureAllowed)throw new Exception("Hold to talk did not stop");
        r.TextRequest("Where is Start?");
        r.Tool(highlight,r.revision);r.Tool(highlight,r.revision);
        if(drawn!=1)throw new Exception("Repeated drawings");
        r.TextRequest("Do not draw, just tell me where it is");r.Tool(highlight,r.revision);
        r.TextRequest("Highlight File");r.SuppressMarks();r.Tool(highlight,r.revision);
        r.ToggleMarks();r.TextRequest("Find the button");r.Tool(highlight,r.revision);r.ToggleMarks();
        if(drawn!=1)throw new Exception("Clear or marks disabled");
        r.PauseStream(true);r.PauseStream(false);r.Content(answer);
        if(r.HasRequest||played!=2)throw new Exception("Pause reset");
        r.HoldMode=false;
        await r.SendVoice(pcm,r.captureGeneration,token);await r.SendVoice(pcm,r.captureGeneration,token);
        r.Content(Packet(new{inputTranscription=new{text="Highlight the menu"}}));
        r.Tool(highlight,r.revision);r.Tool(highlight,r.revision);
        if(drawn!=2)throw new Exception("Spoken marks");
        r.Content(Packet(new{turnComplete=true}));
        r.Content(answer);r.Tool(highlight,r.revision);
        if(drawn!=2||played!=2)throw new Exception("Completed turn was reused");
        if(!WantsMarks("विंडोज़ आइकन कहाँ है")||!WantsMarks("Start button dikhao")||WantsMarks("Explain this briefly")||WantsMarks("Do not draw a circle"))throw new Exception("Drawing intent");
        if(!StartBox().IsEmpty){
            r.TextRequest("Find Windows icon");
            var missing=Packet(new{name="illustrate",args=new{marks=new[]{new{action="box"}}}});
            r.lastFrame=Stopwatch.GetTimestamp();
            r.Tool(missing,r.revision);
            if(drawn!=3)throw new Exception("Live named fallback");
        }
        r.Stop();
    }
    internal static async Task CheckStreamAsync(string fixture){
        var channel=new ScriptedSocket();
        var r=new Run(s=>{}){IsLive=true,link=channel,area=new System.Drawing.Rectangle(0,0,Width,Height)};
        CheckLocations();await CheckEcho();
        r.finish.CancelAfter(5500);
        var token=r.finish.Token;
        await r.Push(r.SetupMessage(),token);
        var setup=channel.Sent.First();
        if(!setup.Contains("\"proactiveVideo\":false")||!setup.Contains("START_SENSITIVITY_LOW")||!setup.Contains("illustrate")||setup.Contains("\"name\":\"desktop\""))throw new Exception("Live guide schema");
        channel.Replies.Enqueue("{\"setupComplete\":{}}");
        if(!(await r.ReadPacket(token)).ContainsKey("setupComplete"))throw new Exception("Handshake");
        List<Step> marks=null;string caption="";
        r.PaintMarks=m=>marks=m;r.Subtitle=t=>caption=t;
        var receive=r.Receive(token);
        var frames=r.Frames("Show me the File menu",token,fixture);
        await r.Push(Mic(new byte[1600]),token,true);
        channel.Replies.Enqueue("{\"serverContent\":{\"outputTranscription\":{\"text\":\"Find this\"}}}");
        channel.Replies.Enqueue("{\"toolCall\":{\"functionCalls\":[{\"name\":\"illustrate\",\"id\":\"A1\",\"args\":{\"marks\":[{\"action\":\"point\"},{\"action\":\"box\",\"x\":30,\"y\":20,\"x2\":180,\"y2\":190,\"text\":\"File\"},{\"action\":\"ink\",\"points\":[{\"x\":25,\"y\":100},{\"x\":110,\"y\":128}]}]}}]}}");
        while(!channel.Sent.Any(x=>x.Contains("\"toolResponse\""))||r.FrameNumber<2){
            if(receive.IsFaulted)await receive;if(frames.IsFaulted)await frames;await Task.Delay(30,token);
        }
        if(marks==null||marks.Count!=2||marks[1].Ink.Count!=2||caption!="Find this")throw new Exception("Streaming overlay");
        if(!channel.Sent.Any(x=>x.Contains("audio/pcm;rate=16000"))||channel.Sent.Count(x=>x.Contains("image/jpeg"))!=2)throw new Exception("Live frame count");
        int applied=0;r.MockInput=a=>applied++;r.Confirm=q=>true;
        if(r.Tool(new Map{{"name","desktop"},{"args",new Map{{"action","open"},{"text","Notepad"}}}},r.revision)!="Control disabled"||applied!=0)throw new Exception("Guide action isolation");
        r.paused=true;
        int before=channel.Sent.Count;
        await r.Push(Mic(new byte[1600]),token,true);
        await Task.Delay(1100,token);
        if(channel.Sent.Count!=before)throw new Exception("Pause failed");
        r.Stop();
        try{await Task.WhenAll(receive,frames);}catch(OperationCanceledException){}
        if(channel.State!=WebSocketState.Aborted)throw new Exception("Stop failed");
    }
}
}
