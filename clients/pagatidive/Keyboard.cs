using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Forms = System.Windows.Forms;

namespace PagatiDive {
internal sealed partial class Run {
    [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code,uint how);
    [DllImport("user32.dll")] static extern short GetKeyState(int key);
    [DllImport("user32.dll")] static extern IntPtr GetKeyboardLayout(uint threadId);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern short VkKeyScan(char c);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern short VkKeyScanEx(char c,IntPtr hkl);
    [DllImport("imm32.dll")] static extern IntPtr ImmGetContext(IntPtr hWnd);
    [DllImport("imm32.dll")] static extern bool ImmReleaseContext(IntPtr hWnd,IntPtr hIMC);
    [DllImport("imm32.dll",CharSet=CharSet.Unicode)] static extern int ImmGetCompositionStringW(IntPtr hIMC,uint dwIndex,byte[] lpBuf,uint dwBufLen);
    [DllImport("imm32.dll")] static extern IntPtr ImmGetDefaultIMEWnd(IntPtr hWnd);

    const uint GCS_COMPSTR=8;
    const int VK_SHIFT=0x10,VK_CONTROL=0x11,VK_MENU=0x12,VK_LWIN=0x5B,VK_RWIN=0x5C;
    const int VK_CAPITAL=0x14,VK_NUMLOCK=0x90;

    static readonly object modLock=new object();
    static readonly HashSet<ushort> activeSentModifiers=new HashSet<ushort>();
    static volatile IntPtr calibrationDialogHwnd=IntPtr.Zero;

    static readonly Dictionary<string,ushort> Named=new Dictionary<string,ushort>{
        {"shift",16},{"ctrl",17},{"alt",18},{"win",91},{"capslock",20},{"numlock",144},{"scrolllock",145},
        {"left",37},{"right",39},{"up",38},{"down",40},{"space",32},{"pageup",33},{"pagedown",34},
        {"home",36},{"end",35},{"enter",13},{"tab",9},{"escape",27},{"backspace",8},{"delete",46},{"insert",45},
        {"printscreen",44},{"pause",19},{"menu",93},{"plus",187},{"minus",189},{"equal",187},{"comma",188},{"period",190},
        {"slash",191},{"backslash",220},{"semicolon",186},{"quote",222},{"grave",192},{"leftbracket",219},{"rightbracket",221},
        {"volumeup",175},{"volumedown",174},{"mute",173},{"playpause",179},{"nexttrack",176},{"previoustrack",177},
        {"browserback",166},{"browserforward",167},{"browserrefresh",168},{"multiply",106},{"add",107},{"subtract",109},{"decimal",110},{"divide",111}
    };
    static readonly Dictionary<string,string> Words=new Dictionary<string,string>{
        {"control","ctrl"},{"windows","win"},{"windows logo","win"},{"windows key","win"},{"start key","win"},
        {"option","alt"},{"command","win"},{"return","enter"},{"esc","escape"},{"del","delete"},{"ins","insert"},
        {"pgdn","pagedown"},{"pgup","pageup"},{"spacebar","space"},{"prtsc","printscreen"},{"back space","backspace"},
        {"page up","pageup"},{"page down","pagedown"},{"print screen","printscreen"},{"caps lock","capslock"},
        {"left arrow","left"},{"right arrow","right"},{"up arrow","up"},{"down arrow","down"},
        {"arrow left","left"},{"arrow right","right"},{"arrow up","up"},{"arrow down","down"},
        {"volume up","volumeup"},{"volume down","volumedown"},{"play pause","playpause"},
        {"plus sign","plus"},{"equals","equal"},{"one","1"},{"two","2"},{"three","3"},{"four","4"},
        {"five","5"},{"six","6"},{"seven","7"},{"eight","8"},{"nine","9"},{"zero","0"}
    };

    static bool IsModifierVk(ushort vk){
        return vk==VK_SHIFT||vk==VK_CONTROL||vk==VK_MENU||vk==VK_LWIN||vk==VK_RWIN||
               (vk>=0xA0&&vk<=0xA5);
    }
    static void MarkModifierDown(ushort vk){
        if(!IsModifierVk(vk))return;
        lock(modLock){activeSentModifiers.Add(vk);}
    }
    static void MarkModifierUp(ushort vk){
        if(!IsModifierVk(vk))return;
        lock(modLock){activeSentModifiers.Remove(vk);}
    }
    internal static bool IsCapsLockOn(){return (GetKeyState(VK_CAPITAL)&1)!=0;}
    internal static bool IsNumLockOn(){return (GetKeyState(VK_NUMLOCK)&1)!=0;}
    internal static string GetLockKeySummary(){
        return "CapsLock="+(IsCapsLockOn()?"ON":"OFF")+", NumLock="+(IsNumLockOn()?"ON":"OFF");
    }
    internal static int ReleaseStuckModifiers(){
        ushort[] pending;
        lock(modLock){
            if(activeSentModifiers.Count==0)return 0;
            pending=activeSentModifiers.ToArray();
        }
        int released=0;
        int sz=Marshal.SizeOf(typeof(Input));
        for(int i=0;i<pending.Length;i++){
            ushort vk=pending[i];
            if((GetAsyncKeyState(vk)&0x8000)!=0){
                uint sent=SendInput(1,new[]{KeyPacket(vk,true)},sz);
                if(sent==1)released++;
            }
            lock(modLock){activeSentModifiers.Remove(vk);}
        }
        return released;
    }

    internal static IntPtr LayoutForWindow(IntPtr h){
        if(h!=IntPtr.Zero){
            uint pid;
            uint tid=GetWindowThreadProcessId(h,out pid);
            if(tid!=0){
                IntPtr layout=GetKeyboardLayout(tid);
                if(layout!=IntPtr.Zero)return layout;
            }
        }
        return GetKeyboardLayout(0);
    }
    internal static IntPtr ForegroundLayout(){
        return LayoutForWindow(GetForegroundWindow());
    }
    static string LayoutDisplayName(IntPtr hkl){
        long raw=hkl.ToInt64();
        int langId=(int)(raw&0xFFFF);
        string hex="0x"+raw.ToString("X8");
        try{
            var ci=new CultureInfo(langId);
            return ci.Name+" ("+ci.EnglishName+") ["+hex+"]";
        }catch(Exception){
            return hex;
        }
    }
    static string WindowTitleText(IntPtr h){
        if(h==IntPtr.Zero)return "";
        try{
            int len=GetWindowTextLength(h);
            if(len<=0)return "";
            var sb=new StringBuilder(Math.Min(len+1,512));
            GetWindowText(h,sb,sb.Capacity);
            return sb.ToString();
        }catch(Exception){return "";}
    }

    internal static bool DetectChatMultilineApp(string processName,string title){
        string proc=(processName??"").Trim();
        string ttl=(title??"").Trim();
        if(proc.Length>0&&Regex.IsMatch(proc,@"(?i)^(?:whatsapp|whatsapp\.root|slack|teams|ms-teams|discord|discordcanary|discordptb|telegram|unigram|signal|messenger|fbmessenger|skype|mattermost|zulip|element|rocket\.?chat|wechat|weixin|viber|line)$"))
            return true;
        if(ttl.Length>0&&Regex.IsMatch(ttl,@"(?i)\b(?:whatsapp|slack|microsoft teams|teams\.microsoft\.com|teams\.live\.com|discord|telegram|signal|messenger|google chat|mattermost|zulip|chatgpt|claude)\b"))
            return true;
        return false;
    }
    internal static bool IsAdaptivePaceApp(string processName,string className){
        string proc=(processName??"").Trim();
        string cls=(className??"").Trim();
        if(cls.Length>0&&Regex.IsMatch(cls,@"(?i)(?:Chrome_WidgetWin_1|Chrome_RenderWidgetHostHWND|ApplicationFrameWindow|WebView2)"))
            return true;
        if(proc.Length>0&&Regex.IsMatch(proc,@"(?i)^(?:msedge|chrome|chromium|brave|vivaldi|opera|arc|whatsapp|whatsapp\.root|discord|discordcanary|discordptb|code|slack|teams|ms-teams|telegram|unigram|signal|electron|webview2|spotify|obsidian|notion)$"))
            return true;
        return false;
    }
    internal static bool ShouldUseClipboardFallback(string text){
        if(String.IsNullOrEmpty(text))return false;
        if(text.Length>80||text.IndexOf('\n')>=0||text.IndexOf('\r')>=0)return true;
        for(int i=0;i<text.Length;i++){
            char c=text[i];
            if(char.IsSurrogate(c)||c>'\u024F')return true;
        }
        return false;
    }
    internal static bool IsSensitiveTextForClipboard(string text){
        if(String.IsNullOrEmpty(text))return false;
        return !String.Equals(SessionMemory.Redact(text),text,StringComparison.Ordinal);
    }
    static bool IsAllAscii(string text){
        for(int i=0;i<text.Length;i++){
            if(text[i]>'\u007F')return false;
        }
        return true;
    }

    internal static bool IsImeComposing(IntPtr h){
        if(h==IntPtr.Zero)return false;
        try{
            IntPtr target=Focused(h);
            if(target==IntPtr.Zero)target=h;
            IntPtr himc=ImmGetContext(target);
            if(himc!=IntPtr.Zero){
                try{
                    int len=ImmGetCompositionStringW(himc,GCS_COMPSTR,null,0);
                    return len>0;
                }finally{
                    ImmReleaseContext(target,himc);
                }
            }
            IntPtr imeWnd=ImmGetDefaultIMEWnd(target);
            if(imeWnd!=IntPtr.Zero){
                IntPtr himc2=ImmGetContext(imeWnd);
                if(himc2!=IntPtr.Zero){
                    try{
                        int len=ImmGetCompositionStringW(himc2,GCS_COMPSTR,null,0);
                        return len>0;
                    }finally{
                        ImmReleaseContext(imeWnd,himc2);
                    }
                }
            }
            return false;
        }catch(DllNotFoundException){return false;}
        catch(EntryPointNotFoundException){return false;}
        catch(Exception){return false;}
    }
    internal static bool WaitImeIdle(IntPtr h,int timeoutMs){
        if(h==IntPtr.Zero)return true;
        if(timeoutMs<=0)return !IsImeComposing(h);
        var sw=Stopwatch.StartNew();
        while(IsImeComposing(h)){
            if(sw.ElapsedMilliseconds>=timeoutMs)return false;
            Thread.Sleep(20);
        }
        return true;
    }

    static Input KeyPacket(ushort vk,bool up){
        uint ext=(vk>=33&&vk<=40||vk==45||vk==46||vk==44||vk==91||vk==93||vk==111||vk==144||vk>=166&&vk<=179)?1u:0u;
        return new Input{type=1,key=vk,scan=(ushort)MapVirtualKey(vk,0),keyFlags=ext|(up?2u:0u)};
    }
    static Input[] Combo(string input){
        return Combo(input,ForegroundLayout());
    }
    static Input[] Combo(string input,IntPtr hkl){
        string text=input.Trim().ToLowerInvariant();
        if(text.Length>110||text.Length==0)throw new Exception("Enter one shortcut at a time.");
        text=Regex.Replace(text,@"^(?:press|hit|send keys?|shortcut|hotkey)\s+(?:the\s+)?","").Trim();
        text=Regex.Replace(text,@"\s+keys?$","").Trim();
        text=Regex.Replace(text,@"\b(?:f)\s+(\d{1,2})\b","f$1");
        foreach(var entry in Words.OrderByDescending(pair=>pair.Key.Length))
            text=Regex.Replace(text,@"\b"+Regex.Escape(entry.Key)+@"\b",entry.Value);
        text=Regex.Replace(text,@"\s+plus\s+|\s*\+\s*","+");
        text=Regex.Replace(text,@"(?<=\w)-(?=\w)","+");
        text=Regex.Replace(text,@"\s+","+");
        text=Regex.Replace(text,@"^(?:win|windows)\+key$","win");
        if(text=="+")text="plus";else if(text.EndsWith("++"))text=text.Substring(0,text.Length-1)+"plus";
        var parts=text.Split('+');
        var keys=new List<ushort>();
        foreach(var token in parts){
            ushort vk;
            if(Named.TryGetValue(token,out vk)){}
            else if(Regex.IsMatch(token,@"^[a-z0-9]$"))vk=(ushort)char.ToUpperInvariant(token[0]);
            else if(Regex.IsMatch(token,@"^f(?:[1-9]|1\d|2[0-4])$"))vk=(ushort)(111+int.Parse(token.Substring(1)));
            else if(Regex.IsMatch(token,@"^(?:num|numpad)[0-9]$"))vk=(ushort)(96+token.Last()-'0');
            else if(token.Length==1&&!Char.IsControl(token[0])){
                short c=hkl!=IntPtr.Zero?VkKeyScanEx(token[0],hkl):VkKeyScan(token[0]);
                if(c==-1)throw new Exception("Unrecognized key for the active keyboard layout.");
                if((c&0x100)!=0&&!keys.Contains((ushort)16))keys.Add(16);
                if((c&0x600)!=0)throw new Exception("Use explicit keyboard modifiers for this symbol.");
                vk=(ushort)(c&255);
            }else throw new Exception("Unrecognized key. Try Ctrl+Shift+S, Alt+Tab, Win+E or F5.");
            if(keys.Contains(vk)||keys.Any(k=>k!=16&&k!=17&&k!=18&&k!=91))
                throw new Exception("Use one key with its modifiers, such as Ctrl+Shift+T.");
            keys.Add(vk);
        }
        if(keys.Contains((ushort)17)&&keys.Contains((ushort)18)&&keys.Contains((ushort)46))throw new Exception("Windows reserves Ctrl+Alt+Delete for physical input.");
        return keys.Select(x=>KeyPacket(x,false)).Concat(keys.AsEnumerable().Reverse().Select(x=>KeyPacket(x,true))).ToArray();
    }
    static bool SwitchesWindow(Input[] chord){
        return chord.Any(k=>k.key==91||k.key==93)||
            (chord.Any(k=>k.key==18)&&chord.Any(k=>k.key==9||k.key==27||k.key==115))||
            chord.Any(k=>k.key==17)&&chord.Any(k=>k.key==27);
    }
    static void SendChord(Input[] chord){
        int sz=Marshal.SizeOf(typeof(Input));
        if(chord.Length>=2&&chord.Length%2==0){
            int half=chord.Length/2;
            bool ordered=true;
            for(int i=0;i<half;i++)if((chord[i].keyFlags&2)!=0){ordered=false;break;}
            for(int i=half;i<chord.Length;i++)if((chord[i].keyFlags&2)==0){ordered=false;break;}
            if(ordered){
                int downSent=0;
                var downs=chord.Take(half).ToArray();
                try{
                    for(int i=0;i<downs.Length;i++)MarkModifierDown(downs[i].key);
                    downSent=(int)SendInput((uint)downs.Length,downs,sz);
                    if(downSent!=downs.Length){
                        int error=Marshal.GetLastWin32Error();
                        throw new Exception("Windows blocked this shortcut (code "+error+"). Run PagatiDive normally from File Explorer on your unlocked desktop and focus a non-elevated app.");
                    }
                    Thread.Sleep(18);
                    var ups=chord.Skip(half).ToArray();
                    int upSent=(int)SendInput((uint)ups.Length,ups,sz);
                    if(upSent!=ups.Length){
                        int error=Marshal.GetLastWin32Error();
                        throw new Exception("Windows blocked releasing this shortcut (code "+error+"). Run PagatiDive normally from File Explorer on your unlocked desktop and focus a non-elevated app.");
                    }
                    for(int i=0;i<ups.Length;i++)MarkModifierUp(ups[i].key);
                    downSent=0;
                    return;
                }finally{
                    for(int i=downSent-1;i>=0;i--){
                        SendInput(1,new[]{KeyPacket(chord[i].key,true)},sz);
                        MarkModifierUp(chord[i].key);
                    }
                    for(int i=downSent;i<downs.Length;i++)MarkModifierUp(downs[i].key);
                }
            }
        }
        int count=(int)SendInput((uint)chord.Length,chord,sz);
        if(count==chord.Length)return;
        int err=Marshal.GetLastWin32Error();
        for(int i=Math.Min(count,chord.Length/2)-1;i>=0;i--){
            if((chord[i].keyFlags&2)==0)SendInput(1,new[]{KeyPacket(chord[i].key,true)},sz);
        }
        throw new Exception("Windows blocked this shortcut (code "+err+"). Run PagatiDive normally from File Explorer on your unlocked desktop and focus a non-elevated app.");
    }
    static void ValidText(string value){
        if(String.IsNullOrEmpty(value)||value.Length>3500)throw new Exception("Type 1 to 3,500 characters.");
        for(int i=0;i<value.Length;i++){
            char c=value[i];
            if(char.IsHighSurrogate(c)&&i+1<value.Length&&char.IsLowSurrogate(value[i+1])){i++;continue;}
            if(char.IsSurrogate(c)||char.IsControl(c)&&c!='\n'&&c!='\r'&&c!='\t'||
               c>='\u202a'&&c<='\u202e'||c>='\u2066'&&c<='\u2069')
                throw new Exception("Remove unsupported control characters from the requested text.");
        }
    }
    static Input[] TextPackets(string text){
        var pack=new List<Input>();
        foreach(char c in text){
            if(c=='\n'||c=='\t'){
                ushort key=(ushort)(c=='\n'?13:9);
                pack.Add(KeyPacket(key,false));pack.Add(KeyPacket(key,true));
            }else{
                pack.Add(new Input{type=1,scan=c,keyFlags=4});
                pack.Add(new Input{type=1,scan=c,keyFlags=6});
            }
        }
        return pack.ToArray();
    }
    static Input[] CharPackets(char c){
        return CharPackets(c,ForegroundLayout(),IsCapsLockOn());
    }
    static Input[] CharPackets(char c,IntPtr hkl,bool capsLock){
        if(c=='\n')return new[]{KeyPacket(13,false),KeyPacket(13,true)};
        if(c=='\t')return new[]{KeyPacket(9,false),KeyPacket(9,true)};
        // Use KEYEVENTF_UNICODE when CapsLock is active or for punctuation/symbols
        // so non-US layouts and toggled CapsLock never invert case or swap characters.
        bool safeAscii=!capsLock&&((c>='a'&&c<='z')||(c>='A'&&c<='Z')||(c>='0'&&c<='9')||c==' ');
        if(safeAscii){
            short mapped=hkl!=IntPtr.Zero?VkKeyScanEx(c,hkl):VkKeyScan(c);
            if(mapped!=-1&&(mapped&0x600)==0){
                ushort vk=(ushort)(mapped&0xFF);
                bool shift=(mapped&0x100)!=0;
                if(shift)return new[]{KeyPacket(16,false),KeyPacket(vk,false),KeyPacket(vk,true),KeyPacket(16,true)};
                return new[]{KeyPacket(vk,false),KeyPacket(vk,true)};
            }
        }
        return new[]{new Input{type=1,scan=c,keyFlags=4},new Input{type=1,scan=c,keyFlags=6}};
    }

    sealed class ClipboardBackup : IDisposable {
        internal bool WasEmpty=true;
        readonly List<KeyValuePair<string,object>> items=new List<KeyValuePair<string,object>>();
        readonly List<IDisposable> owned=new List<IDisposable>();
        internal static ClipboardBackup Capture(){
            var backup=new ClipboardBackup();
            for(int attempt=0;attempt<4;attempt++){
                try{
                    Forms.IDataObject data=Forms.Clipboard.GetDataObject();
                    if(data==null){backup.WasEmpty=true;return backup;}
                    string[] formats=data.GetFormats(false);
                    if(formats==null||formats.Length==0){backup.WasEmpty=true;return backup;}
                    for(int i=0;i<formats.Length;i++){
                        string fmt=formats[i];
                        if(String.IsNullOrEmpty(fmt))continue;
                        try{
                            object val=data.GetData(fmt,false);
                            if(val==null)continue;
                            if(fmt==Forms.DataFormats.FileDrop){
                                var arr=val as string[];
                                if(arr!=null){
                                    backup.items.Add(new KeyValuePair<string,object>(fmt,(string[])arr.Clone()));
                                    continue;
                                }
                                var sc=val as StringCollection;
                                if(sc!=null){
                                    var copy=new string[sc.Count];
                                    sc.CopyTo(copy,0);
                                    backup.items.Add(new KeyValuePair<string,object>(fmt,copy));
                                    continue;
                                }
                            }else if(val is System.Drawing.Image){
                                var bmp=new Bitmap((System.Drawing.Image)val);
                                backup.owned.Add(bmp);
                                backup.items.Add(new KeyValuePair<string,object>(fmt,bmp));
                                continue;
                            }else if(val is string){
                                backup.items.Add(new KeyValuePair<string,object>(fmt,(string)val));
                                continue;
                            }else if(val is MemoryStream){
                                var ms=(MemoryStream)val;
                                backup.items.Add(new KeyValuePair<string,object>(fmt,ms.ToArray()));
                                continue;
                            }else if(val is byte[]){
                                backup.items.Add(new KeyValuePair<string,object>(fmt,(byte[])((byte[])val).Clone()));
                                continue;
                            }
                        }catch(Exception){}
                    }
                    backup.WasEmpty=backup.items.Count==0;
                    return backup;
                }catch(ExternalException){
                    if(attempt==3)throw;
                    Thread.Sleep(25);
                }
            }
            return backup;
        }
        internal void Restore(){
            for(int attempt=0;attempt<4;attempt++){
                try{
                    if(WasEmpty||items.Count==0){
                        Forms.Clipboard.Clear();
                        return;
                    }
                    var restored=new Forms.DataObject();
                    for(int i=0;i<items.Count;i++){
                        var kv=items[i];
                        if(kv.Value is byte[])
                            restored.SetData(kv.Key,false,new MemoryStream((byte[])kv.Value));
                        else
                            restored.SetData(kv.Key,false,kv.Value);
                    }
                    Forms.Clipboard.SetDataObject(restored,true,4,25);
                    return;
                }catch(ExternalException){
                    if(attempt==3)throw;
                    Thread.Sleep(25);
                }
            }
        }
        public void Dispose(){
            for(int i=0;i<owned.Count;i++){
                try{owned[i].Dispose();}catch(Exception){}
            }
            owned.Clear();
        }
    }

    static bool RunOnSta(Action action,int timeoutMs){
        if(Thread.CurrentThread.GetApartmentState()==ApartmentState.STA){
            action();
            return true;
        }
        Exception error=null;
        var thread=new Thread(delegate(){
            try{action();}
            catch(Exception ex){error=ex;}
        });
        thread.IsBackground=true;
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        if(!thread.Join(timeoutMs))return false;
        if(error!=null)throw error;
        return true;
    }

    static void SetTemporaryClipboardText(string text){
        var data=new Forms.DataObject();
        data.SetData(Forms.DataFormats.UnicodeText,true,text);
        data.SetData(Forms.DataFormats.Text,true,text);
        // Prevent transient paste text from polluting Win+V clipboard history or cloud clipboard.
        data.SetData("ExcludeClipboardContentFromMonitorProcessing",false,new MemoryStream(BitConverter.GetBytes(1)));
        data.SetData("CanIncludeInClipboardHistory",false,new MemoryStream(BitConverter.GetBytes(0)));
        data.SetData("CanUploadToCloudClipboard",false,new MemoryStream(BitConverter.GetBytes(0)));
        Forms.Clipboard.SetDataObject(data,true,4,25);
    }

    internal bool PasteTextWithRestore(string text,IntPtr h){
        return PasteTextWithRestoreCore(text,h,false,false);
    }
    internal bool PasteTextWithRestore(string text,IntPtr h,bool replaceExisting){
        return PasteTextWithRestoreCore(text,h,replaceExisting,false);
    }
    bool PasteTextWithRestoreCore(string text,IntPtr h,bool replaceExisting,bool allowSelf){
        ValidText(text);
        CheckStop();
        if(paused||Stale)throw new OperationCanceledException("Paused before input.");
        if(IsSensitiveTextForClipboard(text))return false;
        if(IsFocusedPasswordField(h))throw new Exception("Please enter credentials yourself.");
        IntPtr fg=GetForegroundWindow();
        if(fg==IntPtr.Zero||(!allowSelf&&Mine(fg))||(allowSelf&&Mine(fg)&&fg!=calibrationDialogHwnd))
            throw new Exception("The target window lost focus before paste.");
        uint targetPid=0;
        if(h!=IntPtr.Zero)GetWindowThreadProcessId(h,out targetPid);
        if(h!=IntPtr.Zero&&fg!=h){
            uint fgPid;GetWindowThreadProcessId(fg,out fgPid);
            if(targetPid==0||fgPid!=targetPid)throw new Exception("The focused window changed before paste.");
        }
        string normalized=text.Replace("\r\n","\n").Replace('\r','\n');
        bool hasTrailingEnter=normalized.EndsWith("\n");
        string body=hasTrailingEnter?normalized.Substring(0,normalized.Length-1):normalized;
        string clipBody=body.Replace("\n","\r\n");

        ClipboardBackup backup=null;
        bool backupOk=false;
        try{
            backupOk=RunOnSta(delegate(){backup=ClipboardBackup.Capture();},2000);
        }catch(Exception){return false;}
        if(!backupOk||backup==null)return false;

        try{
            if(clipBody.Length>0){
                bool setOk=false;
                try{setOk=RunOnSta(delegate(){SetTemporaryClipboardText(clipBody);},2000);}
                catch(Exception){return false;}
                if(!setOk)return false;
            }
            CheckStop();
            if(paused||Stale)throw new OperationCanceledException("Paused before paste.");
            fg=GetForegroundWindow();
            if(fg==IntPtr.Zero||(!allowSelf&&Mine(fg))||(allowSelf&&Mine(fg)&&fg!=calibrationDialogHwnd))
                throw new Exception("The target window lost focus before paste.");
            IntPtr hkl=LayoutForWindow(fg);
            WaitImeIdle(fg,250);
            if(replaceExisting){
                SendChord(Combo("Ctrl+A",hkl));
                WaitMs(40);
                Send(KeyPacket(8,false),KeyPacket(8,true));
                WaitMs(25);
            }
            if(clipBody.Length>0){
                SendChord(Combo("Ctrl+V",hkl));
                WaitMs(180);
            }
            if(hasTrailingEnter){
                CheckStop();
                if(paused||Stale)throw new OperationCanceledException("Paused before Enter.");
                WaitImeIdle(fg,180);
                Send(KeyPacket(13,false),KeyPacket(13,true));
                WaitMs(60);
            }
            return true;
        }finally{
            try{RunOnSta(delegate(){backup.Restore();},2500);}catch(Exception){}
            backup.Dispose();
            ReleaseStuckModifiers();
        }
    }

    internal void TypeText(string text,IntPtr h){
        TypeTextCore(text,h,false,false,false,false);
    }
    internal void TypeText(string text,IntPtr h,bool replaceExisting,bool shiftEnterForNewline,bool allowClipboardFallback){
        TypeTextCore(text,h,replaceExisting,shiftEnterForNewline,allowClipboardFallback,false);
    }
    void TypeTextCore(string text,IntPtr h,bool replaceExisting,bool shiftEnterForNewline,bool allowClipboardFallback,bool allowSelf){
        ValidText(text);
        text=text.Replace("\r\n","\n").Replace('\r','\n');
        if(allowClipboardFallback&&IsFocusedPasswordField(h))
            throw new Exception("Please enter credentials yourself.");
        if(allowClipboardFallback&&ShouldUseClipboardFallback(text)&&!IsSensitiveTextForClipboard(text)){
            if(PasteTextWithRestoreCore(text,h,replaceExisting,allowSelf))return;
        }
        uint targetPid=0;
        if(h!=IntPtr.Zero)GetWindowThreadProcessId(h,out targetPid);
        IntPtr lastFg=h!=IntPtr.Zero?h:GetForegroundWindow();
        IntPtr lastMonitor=lastFg!=IntPtr.Zero?MonitorFromWindow(lastFg,MONITOR_DEFAULTTONEAREST):IntPtr.Zero;
        IntPtr hkl=LayoutForWindow(lastFg);
        string procName=lastFg!=IntPtr.Zero?AppName(lastFg):"";
        string clsName=lastFg!=IntPtr.Zero?ControlClass(lastFg):"";
        bool adaptiveApp=IsAdaptivePaceApp(procName,clsName);
        bool shortAscii=text.Length<=24&&IsAllAscii(text);
        int pace=adaptiveApp
            ?(shortAscii?Math.Max(8,Math.Min(12,Delay/22)):Math.Max(10,Math.Min(22,Delay/18)))
            :(shortAscii?Math.Max(5,Math.Min(12,Delay/24)):Math.Max(6,Math.Min(18,Delay/18)));
        int sz=Marshal.SizeOf(typeof(Input));
        try{
            WaitImeIdle(lastFg,250);
            if(replaceExisting){
                CheckStop();
                if(paused||Stale)throw new OperationCanceledException("Paused before input.");
                IntPtr fgR=GetForegroundWindow();
                if(fgR==IntPtr.Zero||(!allowSelf&&Mine(fgR))||(allowSelf&&Mine(fgR)&&fgR!=calibrationDialogHwnd))
                    throw new Exception("The target window lost focus before replacing text.");
                SendChord(Combo("Ctrl+A",hkl));
                WaitMs(40);
                CheckStop();
                if(paused||Stale)throw new OperationCanceledException("Paused before input.");
                Send(KeyPacket(8,false),KeyPacket(8,true));
                WaitMs(25);
            }
            for(int i=0;i<text.Length;i++){
                CheckStop();
                if(paused||Stale)throw new OperationCanceledException("Paused before input.");
                var fg=GetForegroundWindow();
                if(fg==IntPtr.Zero||(!allowSelf&&Mine(fg))||(allowSelf&&Mine(fg)&&fg!=calibrationDialogHwnd))
                    throw new Exception("The target window lost focus while typing.");
                if(h!=IntPtr.Zero&&fg!=h){
                    uint fgPid;
                    GetWindowThreadProcessId(fg,out fgPid);
                    if(targetPid==0||fgPid!=targetPid)
                        throw new Exception("The focused window changed while typing. Remaining text was not sent.");
                }
                IntPtr mon=MonitorFromWindow(fg,MONITOR_DEFAULTTONEAREST);
                if(fg!=lastFg||mon!=lastMonitor){
                    hkl=LayoutForWindow(fg);
                    lastFg=fg;
                    lastMonitor=mon;
                    procName=AppName(fg);
                    clsName=ControlClass(fg);
                    adaptiveApp=IsAdaptivePaceApp(procName,clsName);
                    pace=adaptiveApp
                        ?(shortAscii?Math.Max(8,Math.Min(12,Delay/22)):Math.Max(10,Math.Min(22,Delay/18)))
                        :(shortAscii?Math.Max(5,Math.Min(12,Delay/24)):Math.Max(6,Math.Min(18,Delay/18)));
                }
                char c=text[i];
                if(Char.IsHighSurrogate(c)&&i+1<text.Length&&Char.IsLowSurrogate(text[i+1])){
                    WaitImeIdle(lastFg,200);
                    Send(TextPackets(text.Substring(i,2)));
                    i++;
                    if(i+1<text.Length)WaitMs(adaptiveApp?Math.Max(pace,18):pace);
                    continue;
                }
                if(c=='\n'){
                    WaitImeIdle(lastFg,200);
                    bool embedded=i+1<text.Length;
                    if(shiftEnterForNewline&&embedded){
                        SendChord(new[]{KeyPacket(VK_SHIFT,false),KeyPacket(13,false),KeyPacket(13,true),KeyPacket(VK_SHIFT,true)});
                        WaitMs(55);
                    }else{
                        Send(KeyPacket(13,false),KeyPacket(13,true));
                        WaitMs(60);
                    }
                    continue;
                }
                if(c>'\u007F')WaitImeIdle(lastFg,200);
                bool caps=IsCapsLockOn();
                var pkts=CharPackets(c,hkl,caps);
                bool hasShiftDown=false;
                for(int p=0;p<pkts.Length;p++){
                    if(pkts[p].key==VK_SHIFT&&(pkts[p].keyFlags&2)==0){hasShiftDown=true;break;}
                }
                bool ok=false;
                try{
                    if(hasShiftDown)MarkModifierDown(VK_SHIFT);
                    Send(pkts);
                    ok=true;
                    if(hasShiftDown)MarkModifierUp(VK_SHIFT);
                }finally{
                    if(!ok&&hasShiftDown){
                        SendInput(1,new[]{KeyPacket(VK_SHIFT,true)},sz);
                        MarkModifierUp(VK_SHIFT);
                    }
                }
                if(i+1<text.Length)WaitMs(c>'\u007F'&&adaptiveApp?Math.Max(pace,16):pace);
            }
        }finally{
            ReleaseStuckModifiers();
        }
    }

    internal static string RunKeyboardSelfTest(){
        var sb=new StringBuilder();
        int passed=0,failed=0;
        Action<string,bool,string> record=delegate(string name,bool ok,string detail){
            if(ok)passed++;else failed++;
            sb.AppendLine((ok?"[PASS] ":"[FAIL] ")+name+(String.IsNullOrEmpty(detail)?"":" — "+detail));
        };

        IntPtr fg=GetForegroundWindow();
        IntPtr hkl=LayoutForWindow(fg);
        IntPtr mon=fg!=IntPtr.Zero?MonitorFromWindow(fg,MONITOR_DEFAULTTONEAREST):IntPtr.Zero;
        string proc=fg!=IntPtr.Zero?AppName(fg):"(none)";
        string cls=fg!=IntPtr.Zero?ControlClass(fg):"(none)";
        string ttl=WindowTitleText(fg);
        sb.AppendLine("PagatiDive Keyboard Self-Test");
        sb.AppendLine("Foreground: "+proc+" | Class: "+cls+(ttl.Length>0?" | Title: "+SessionMemory.Redact(ttl):""));
        sb.AppendLine("Layout: "+LayoutDisplayName(hkl)+" | Monitor: 0x"+mon.ToInt64().ToString("X"));
        sb.AppendLine("Locks: "+GetLockKeySummary()+" | IME composing: "+IsImeComposing(fg));
        sb.AppendLine("");

        try{
            var pkts=TextPackets("Hi \u0928\u092e\u0938\u094d\u0924\u0947\n\t\uD83D\uDC4B");
            bool ok=pkts.Length==26&&pkts[18].key==13&&pkts[20].key==9&&pkts[22].scan==0xd83d;
            record("TextPackets Unicode/Emoji contract",ok,"len="+pkts.Length);
        }catch(Exception ex){record("TextPackets Unicode/Emoji contract",false,ex.Message);}

        string[] chords=new[]{"Ctrl+A","Ctrl+C","Ctrl+V","Ctrl+Shift+S","Shift+Enter","Alt+Tab","Ctrl+;","Ctrl++"};
        foreach(string chord in chords){
            try{
                var keys=Combo(chord,hkl);
                bool balanced=keys.Length>=2&&keys.Length%2==0;
                if(balanced){
                    for(int i=0;i<keys.Length/2;i++){
                        if(keys[i].key!=keys[keys.Length-1-i].key||(keys[keys.Length-1-i].keyFlags&2)==0){balanced=false;break;}
                    }
                }
                record("Combo("+chord+")",balanced,"packets="+keys.Length);
            }catch(Exception ex){record("Combo("+chord+")",false,ex.Message);}
        }

        var capsLower=CharPackets('a',hkl,true);
        var capsUpper=CharPackets('A',hkl,true);
        record("CapsLock ON uses Unicode packets",(capsLower.Length==2&&(capsLower[0].keyFlags&4)!=0&&capsLower[0].scan=='a')&&(capsUpper.Length==2&&(capsUpper[0].keyFlags&4)!=0&&capsUpper[0].scan=='A'),"no case inversion");

        var hindi=CharPackets('\u0928',hkl,false);
        record("Hindi char packet",hindi.Length==2&&(hindi[0].keyFlags&4)!=0&&hindi[0].scan=='\u0928',"VK_PACKET");

        bool chatOk=DetectChatMultilineApp("WhatsApp","")&&DetectChatMultilineApp("Slack","")&&
            DetectChatMultilineApp("ms-teams","")&&DetectChatMultilineApp("Discord","")&&
            DetectChatMultilineApp("chrome","WhatsApp Web")&&!DetectChatMultilineApp("notepad","Untitled");
        record("DetectChatMultilineApp",chatOk,"chat apps true, notepad false");

        bool paceOk=IsAdaptivePaceApp("chrome","")&&IsAdaptivePaceApp("","Chrome_WidgetWin_1")&&
            IsAdaptivePaceApp("whatsapp","")&&!IsAdaptivePaceApp("notepad","Edit");
        record("IsAdaptivePaceApp",paceOk,"Electron/Chromium true, Notepad false");

        bool clipGate=ShouldUseClipboardFallback("hello") == false &&
            ShouldUseClipboardFallback(new string('a',85)) &&
            ShouldUseClipboardFallback("line1\nline2") &&
            ShouldUseClipboardFallback("Hi \u0928\u092e\u0938\u094d\u0924\u0947") &&
            ShouldUseClipboardFallback("Hi \uD83D\uDC4B");
        record("ShouldUseClipboardFallback",clipGate,"ASCII=false, long/multiline/Unicode/emoji=true");

        bool secretOk=IsSensitiveTextForClipboard("sk-1234567890abcdef")&&
            IsSensitiveTextForClipboard("Bearer abcdefghijklmno")&&
            !IsSensitiveTextForClipboard("hello world");
        record("Clipboard secret redaction guard",secretOk,"blocks tokens, allows plain text");

        try{
            bool idle=WaitImeIdle(fg,40);
            record("IME WaitImeIdle probe",true,"idle="+idle);
        }catch(Exception ex){record("IME WaitImeIdle probe",false,ex.Message);}

        record("ReleaseStuckModifiers safe no-op",ReleaseStuckModifiers()==0,"no PagatiDive-stuck modifiers");
        sb.AppendLine("");
        sb.AppendLine("Summary: "+passed+" passed, "+failed+" failed.");
        return sb.ToString();
    }

    internal static void OpenKeyboardCalibrationDialog(){
        Action show=delegate(){
            var win=new Window{
                Title="PagatiDive · Keyboard Calibration",
                Width=660,
                Height=540,
                WindowStartupLocation=WindowStartupLocation.CenterScreen,
                Background=new SolidColorBrush(System.Windows.Media.Color.FromRgb(16,19,28)),
                Foreground=new SolidColorBrush(System.Windows.Media.Color.FromRgb(230,236,248)),
                ResizeMode=ResizeMode.CanResize
            };
            if(System.Windows.Application.Current!=null&&System.Windows.Application.Current.MainWindow!=null&&System.Windows.Application.Current.MainWindow!=win&&System.Windows.Application.Current.MainWindow.IsVisible){
                win.Owner=System.Windows.Application.Current.MainWindow;
                win.WindowStartupLocation=WindowStartupLocation.CenterOwner;
            }
            var root=new Grid{Margin=new Thickness(18)};
            root.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            root.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            root.RowDefinitions.Add(new RowDefinition{Height=new GridLength(110)});
            root.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            root.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
            root.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});

            var heading=new TextBlock{
                Text="Keyboard & IME Calibration",
                FontSize=18,
                FontWeight=FontWeights.SemiBold,
                Margin=new Thickness(0,0,0,4)
            };
            var info=new TextBlock{
                Text="Active Layout: "+LayoutDisplayName(ForegroundLayout())+"  ·  "+GetLockKeySummary()+"  ·  IME: "+(IsImeComposing(GetForegroundWindow())?"composing":"idle"),
                FontSize=12,
                Foreground=new SolidColorBrush(System.Windows.Media.Color.FromRgb(148,163,184)),
                TextWrapping=TextWrapping.Wrap,
                Margin=new Thickness(0,0,0,10)
            };
            Grid.SetRow(heading,0);
            Grid.SetRow(info,1);
            root.Children.Add(heading);
            root.Children.Add(info);

            var testBox=new TextBox{
                AcceptsReturn=true,
                AcceptsTab=true,
                TextWrapping=TextWrapping.Wrap,
                VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                FontFamily=new System.Windows.Media.FontFamily("Segoe UI, Nirmala UI, Segoe UI Emoji"),
                FontSize=14,
                Padding=new Thickness(10),
                Background=new SolidColorBrush(System.Windows.Media.Color.FromRgb(27,32,48)),
                Foreground=new SolidColorBrush(System.Windows.Media.Color.FromRgb(241,245,249)),
                BorderBrush=new SolidColorBrush(System.Windows.Media.Color.FromRgb(51,65,85)),
                CaretBrush=new SolidColorBrush(System.Windows.Media.Color.FromRgb(56,189,248)),
                Margin=new Thickness(0,0,0,10)
            };
            UiA11y.NameControl(testBox,"Keyboard calibration test input","Type or run live input tests to verify keyboard layout, Unicode, and shortcuts.");
            Grid.SetRow(testBox,2);
            root.Children.Add(testBox);

            int enterSubmitCount=0;
            testBox.PreviewKeyDown+=delegate(object sender,KeyEventArgs e){
                if(e.Key==System.Windows.Input.Key.Enter&&(Keyboard.Modifiers&ModifierKeys.Shift)==0){
                    enterSubmitCount++;
                }
            };

            var btnBar=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,0,0,10)};
            var runLiveBtn=new Button{
                Content="Run Live Input Tests",
                Padding=new Thickness(14,7,14,7),
                Margin=new Thickness(0,0,8,0),
                Background=new SolidColorBrush(System.Windows.Media.Color.FromRgb(14,165,233)),
                Foreground=System.Windows.Media.Brushes.White,
                BorderThickness=new Thickness(0),
                Cursor=Cursors.Hand
            };
            var selfTestBtn=new Button{
                Content="Run Self-Test Report",
                Padding=new Thickness(14,7,14,7),
                Margin=new Thickness(0,0,8,0),
                Background=new SolidColorBrush(System.Windows.Media.Color.FromRgb(30,41,59)),
                Foreground=new SolidColorBrush(System.Windows.Media.Color.FromRgb(226,232,240)),
                BorderBrush=new SolidColorBrush(System.Windows.Media.Color.FromRgb(71,85,105)),
                Cursor=Cursors.Hand
            };
            var clearBtn=new Button{
                Content="Clear Box",
                Padding=new Thickness(12,7,12,7),
                Background=new SolidColorBrush(System.Windows.Media.Color.FromRgb(30,41,59)),
                Foreground=new SolidColorBrush(System.Windows.Media.Color.FromRgb(226,232,240)),
                BorderBrush=new SolidColorBrush(System.Windows.Media.Color.FromRgb(71,85,105)),
                Cursor=Cursors.Hand
            };
            btnBar.Children.Add(runLiveBtn);
            btnBar.Children.Add(selfTestBtn);
            btnBar.Children.Add(clearBtn);
            Grid.SetRow(btnBar,3);
            root.Children.Add(btnBar);

            var logBox=new TextBox{
                IsReadOnly=true,
                TextWrapping=TextWrapping.Wrap,
                VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                FontFamily=new System.Windows.Media.FontFamily("Consolas"),
                FontSize=12,
                Padding=new Thickness(10),
                Background=new SolidColorBrush(System.Windows.Media.Color.FromRgb(11,14,22)),
                Foreground=new SolidColorBrush(System.Windows.Media.Color.FromRgb(203,213,225)),
                BorderBrush=new SolidColorBrush(System.Windows.Media.Color.FromRgb(39,48,66)),
                Text=RunKeyboardSelfTest()
            };
            UiA11y.NameControl(logBox,"Keyboard calibration log","Read-only keyboard calibration and self-test output.");
            Grid.SetRow(logBox,4);
            root.Children.Add(logBox);

            var footer=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,10,0,0)};
            var closeBtn=new Button{
                Content="Close",
                Padding=new Thickness(16,6,16,6),
                Background=new SolidColorBrush(System.Windows.Media.Color.FromRgb(30,41,59)),
                Foreground=System.Windows.Media.Brushes.White,
                BorderBrush=new SolidColorBrush(System.Windows.Media.Color.FromRgb(71,85,105)),
                Cursor=Cursors.Hand
            };
            closeBtn.Click+=delegate{win.Close();};
            footer.Children.Add(closeBtn);
            Grid.SetRow(footer,5);
            root.Children.Add(footer);

            clearBtn.Click+=delegate{testBox.Clear();enterSubmitCount=0;testBox.Focus();};
            selfTestBtn.Click+=delegate{
                info.Text="Active Layout: "+LayoutDisplayName(ForegroundLayout())+"  ·  "+GetLockKeySummary()+"  ·  IME: "+(IsImeComposing(GetForegroundWindow())?"composing":"idle");
                logBox.Text=RunKeyboardSelfTest();
            };

            bool running=false;
            runLiveBtn.Click+=delegate{
                if(running)return;
                running=true;
                runLiveBtn.IsEnabled=false;
                IntPtr hwnd=new WindowInteropHelper(win).Handle;
                logBox.Text="Running live SendInput tests inside the calibration box...\r\n";
                var runner=new Thread(delegate(){
                    var report=new StringBuilder();
                    int pass=0,fail=0;
                    Action<string,bool,string> rec=delegate(string label,bool ok,string detail){
                        if(ok)pass++;else fail++;
                        report.AppendLine((ok?"[PASS] ":"[FAIL] ")+label+(String.IsNullOrEmpty(detail)?"":" — "+detail));
                    };
                    calibrationDialogHwnd=hwnd;
                    try{
                        var r=new Run(delegate(string s){});
                        r.Delay=180;
                        Func<string> getText=delegate(){
                            string val="";
                            win.Dispatcher.Invoke(new Action(delegate(){val=testBox.Text??"";}));
                            return val.Replace("\r\n","\n").Replace('\r','\n');
                        };
                        Action<string> resetBox=delegate(string initial){
                            win.Dispatcher.Invoke(new Action(delegate(){
                                win.Activate();
                                testBox.Text=initial;
                                testBox.Focus();
                                testBox.CaretIndex=initial.Length;
                                enterSubmitCount=0;
                            }));
                            Thread.Sleep(70);
                        };

                        // 1. ASCII + punctuation
                        resetBox("");
                        string ascii="Hello, Skydive! 123 #@$%";
                        r.TypeTextCore(ascii,hwnd,false,false,false,true);
                        Thread.Sleep(70);
                        string got=getText();
                        rec("ASCII & punctuation",got==ascii,"got=\""+got+"\"");

                        // 2. Unicode / Hindi / Emoji
                        resetBox("");
                        string uni="Hi \u0928\u092e\u0938\u094d\u0924\u0947 \uD83D\uDC4B";
                        r.TypeTextCore(uni,hwnd,false,false,false,true);
                        Thread.Sleep(90);
                        got=getText();
                        rec("Unicode Hindi & emoji",got==uni,"got=\""+got+"\"");

                        // 3. replaceExisting
                        resetBox("old text here");
                        string repl="Replaced OK";
                        r.TypeTextCore(repl,hwnd,true,false,false,true);
                        Thread.Sleep(70);
                        got=getText();
                        rec("replaceExisting (Ctrl+A + Backspace)",got==repl,"got=\""+got+"\"");

                        // 4. Shift+Enter embedded newline (does not trigger Enter submit)
                        resetBox("");
                        r.TypeTextCore("Line 1\nLine 2",hwnd,false,true,false,true);
                        Thread.Sleep(80);
                        got=getText();
                        int submits1=0;
                        win.Dispatcher.Invoke(new Action(delegate(){submits1=enterSubmitCount;}));
                        rec("Shift+Enter multiline",got=="Line 1\nLine 2"&&submits1==0,"submits="+submits1);

                        // 5. Plain Enter triggers submit
                        resetBox("Send");
                        r.TypeTextCore("\n",hwnd,false,false,false,true);
                        Thread.Sleep(80);
                        int submits2=0;
                        win.Dispatcher.Invoke(new Action(delegate(){submits2=enterSubmitCount;}));
                        rec("Plain Enter submit",submits2==1,"submits="+submits2);

                        // 6. Tab
                        resetBox("");
                        r.TypeTextCore("A\tB",hwnd,false,false,false,true);
                        Thread.Sleep(70);
                        got=getText();
                        rec("Tab key",got=="A\tB","got=\""+got.Replace("\t","\\t")+"\"");

                        // 7. Ctrl+A shortcut on active HKL
                        resetBox("select me");
                        SendChord(Combo("Ctrl+A",LayoutForWindow(hwnd)));
                        Thread.Sleep(60);
                        int selLen=0;
                        win.Dispatcher.Invoke(new Action(delegate(){selLen=testBox.SelectionLength;}));
                        rec("Ctrl+A shortcut (active HKL)",selLen==9,"selected="+selLen);

                        // 8. Safe clipboard paste fallback + restore
                        resetBox("");
                        string pasteSample="Clipboard \u0928\u092e\u0938\u094d\u0924\u0947 \uD83D\uDC4B test";
                        bool pasted=r.PasteTextWithRestoreCore(pasteSample,hwnd,false,true);
                        Thread.Sleep(60);
                        got=getText();
                        rec("Clipboard paste fallback & restore",pasted&&got==pasteSample,"pasted="+pasted);
                    }catch(Exception ex){
                        rec("Live test execution",false,ex.Message);
                    }finally{
                        calibrationDialogHwnd=IntPtr.Zero;
                        ReleaseStuckModifiers();
                        report.AppendLine("");
                        report.AppendLine("Live summary: "+pass+" passed, "+fail+" failed.");
                        win.Dispatcher.BeginInvoke(new Action(delegate(){
                            logBox.Text=report.ToString();
                            runLiveBtn.IsEnabled=true;
                            running=false;
                            info.Text="Active Layout: "+LayoutDisplayName(ForegroundLayout())+"  ·  "+GetLockKeySummary()+"  ·  IME: "+(IsImeComposing(hwnd)?"composing":"idle");
                        }));
                    }
                });
                runner.IsBackground=true;
                runner.Start();
            };

            win.Content=root;
            win.ShowDialog();
        };

        if(System.Windows.Application.Current!=null&&System.Windows.Application.Current.Dispatcher!=null){
            if(System.Windows.Application.Current.Dispatcher.CheckAccess())show();
            else System.Windows.Application.Current.Dispatcher.Invoke(new Action(show));
        }else{
            RunOnSta(new Action(show),300000);
        }
    }
}
}
