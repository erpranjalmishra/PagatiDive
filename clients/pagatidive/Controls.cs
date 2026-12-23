using System;
using System.Diagnostics;
using System.Drawing;
using System.Text;
using System.Text.RegularExpressions;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;

namespace PagatiDive {
internal sealed partial class Run {
    [StructLayout(LayoutKind.Sequential)] struct FocusInfo {
        public int size,flags;
        public IntPtr active,focus,capture,menu,move,caret;
        public Bounds rect;
    }
    [DllImport("user32.dll",SetLastError=true)] static extern bool GetGUIThreadInfo(uint thread,ref FocusInfo state);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h,StringBuilder name,int max);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h,int index);
    [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr h);
    [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern IntPtr SendMessageTimeout(IntPtr h,uint msg,IntPtr w,IntPtr l,uint flags,uint ms,out IntPtr result);
    static string ControlClass(IntPtr h){
        var name=new StringBuilder(256);if(h!=IntPtr.Zero)GetClassName(h,name,name.Capacity);
        return name.ToString();
    }
    static IntPtr Focused(IntPtr h){
        uint pid;
        var data=new FocusInfo{size=Marshal.SizeOf(typeof(FocusInfo))};
        var tid=GetWindowThreadProcessId(h,out pid);
        if(tid==0||!GetGUIThreadInfo(tid,ref data)||data.focus==IntPtr.Zero||GetAncestor(data.focus,2)!=h)return IntPtr.Zero;
        return data.focus;
    }
    static void StandardMessage(IntPtr h,uint msg,IntPtr w,IntPtr l){
        IntPtr ignored;
        if(SendMessageTimeout(h,msg,w,l,0x02,1200,out ignored)==IntPtr.Zero)
            throw new Exception("The control did not accept this edit (Windows code "+Marshal.GetLastWin32Error()+"). No automatic retry.");
    }
    static bool IsEdit(IntPtr h){
        return Regex.IsMatch(ControlClass(h),@"(?i)^(?:(?:WindowsForms\d+\.)?EDIT(?:\.|$)|RichEdit(?:20[AW]|50W|D2DPT|D2D|60W)?$)");
    }
    internal static bool IsChromiumRichEditor(IntPtr root,IntPtr focused){
        string rootCls=ControlClass(root);
        string focCls=focused!=IntPtr.Zero?ControlClass(focused):"";
        if(Regex.IsMatch(focCls,@"(?i)(?:Chrome_WidgetWin|Chrome_RenderWidgetHost|Intermediate D3D Window|WebView2|ApplicationFrameWindow|MozillaWindowClass)"))return true;
        if(Regex.IsMatch(rootCls,@"(?i)(?:Chrome_WidgetWin|Chrome_RenderWidgetHost|WebView2|ApplicationFrameWindow|MozillaWindowClass)"))return true;
        string proc=root!=IntPtr.Zero?AppName(root):"";
        if(Regex.IsMatch(proc,@"(?i)^(?:msedge|chrome|chromium|brave|vivaldi|opera|arc|firefox|whatsapp|whatsapp\.root|discord|discordcanary|discordptb|code|slack|teams|ms-teams|telegram|unigram|signal|electron|spotify|obsidian|notion)$"))return true;
        return false;
    }
    internal static bool IsFocusedPasswordField(IntPtr h){
        if(h!=IntPtr.Zero){
            IntPtr edit=Focused(h);
            if(edit!=IntPtr.Zero&&IsEdit(edit)&&(GetWindowLong(edit,-16)&0x20)!=0)return true;
        }
        uint expectedPid=0;
        if(h!=IntPtr.Zero)GetWindowThreadProcessId(h,out expectedPid);
        if(!pointProbes.Wait(0))return false;
        try{
            var probe=Task.Run(()=>{
                try{
                    var el=AutomationElement.FocusedElement;
                    if(el==null)return false;
                    var st=el.Current;
                    if(expectedPid!=0&&st.ProcessId!=expectedPid)return false;
                    return st.IsPassword;
                }catch(Exception){return false;}
                finally{pointProbes.Release();}
            });
            if(Task.WaitAny(new Task[]{probe},600)>=0)return probe.GetAwaiter().GetResult();
        }catch(Exception){}
        return false;
    }
    static string ReadEditText(IntPtr edit,int maxChars){
        IntPtr lenRes;
        if(SendMessageTimeout(edit,0x000E,IntPtr.Zero,IntPtr.Zero,0x02,600,out lenRes)==IntPtr.Zero)return null;
        int len=lenRes.ToInt32();
        if(len<0)return null;
        if(len==0)return "";
        int take=Math.Min(len+1,Math.Max(2,maxChars+1));
        IntPtr buf=Marshal.AllocHGlobal(take*2);
        try{
            IntPtr copied;
            if(SendMessageTimeout(edit,0x000D,new IntPtr(take),buf,0x02,600,out copied)==IntPtr.Zero)return null;
            return Marshal.PtrToStringUni(buf)??"";
        }finally{
            Marshal.FreeHGlobal(buf);
        }
    }
    static bool TryWin32SetText(IntPtr edit,int style,string winBody,bool replaceExisting){
        bool singleLine=(style&4)==0;
        if(singleLine&&winBody.Contains("\n"))return false;
        string before=ReadEditText(edit,Math.Max(256,winBody.Length+64));
        if(replaceExisting){
            IntPtr ignoredSel;
            if(SendMessageTimeout(edit,0x00B1,IntPtr.Zero,new IntPtr(-1),0x02,800,out ignoredSel)==IntPtr.Zero)return false;
        }
        IntPtr ptr=Marshal.StringToHGlobalUni(winBody);
        try{
            IntPtr ignored;
            if(SendMessageTimeout(edit,0x00C2,new IntPtr(1),ptr,0x02,1200,out ignored)==IntPtr.Zero){
                if(Marshal.GetLastWin32Error()==1460)throw new Exception("The text field stopped responding.");
                return false;
            }
            string after=ReadEditText(edit,Math.Max(256,winBody.Length+64));
            if(after==null)return true;
            if(replaceExisting){
                if(String.Equals(after,winBody,StringComparison.Ordinal))return true;
                IntPtr setRes;
                if(SendMessageTimeout(edit,0x000C,IntPtr.Zero,ptr,0x02,1200,out setRes)==IntPtr.Zero)return false;
                string afterSet=ReadEditText(edit,Math.Max(256,winBody.Length+64));
                return afterSet==null||String.Equals(afterSet,winBody,StringComparison.Ordinal);
            }
            if(winBody.Length==0)return true;
            if(before!=null&&String.Equals(after,before,StringComparison.Ordinal))return false;
            return true;
        }finally{
            Marshal.FreeHGlobal(ptr);
        }
    }
    // Returns 1 = applied, 0 = unavailable/unchanged (fall back to TypeText), -1 = password field.
    static int TryUiaValueSet(uint expectedPid,string body,bool replaceExisting){
        if(!pointProbes.Wait(0))return 0;
        try{
            var probe=Task.Run(()=>{
                try{
                    var el=AutomationElement.FocusedElement;
                    if(el==null)return 0;
                    var st=el.Current;
                    if(expectedPid!=0&&st.ProcessId!=expectedPid)return 0;
                    if(st.IsPassword)return -1;
                    if(st.IsOffscreen||!st.IsEnabled)return 0;
                    object patObj;
                    if(!el.TryGetCurrentPattern(ValuePattern.Pattern,out patObj))return 0;
                    var vp=(ValuePattern)patObj;
                    if(vp.Current.IsReadOnly)return 0;
                    string before=(vp.Current.Value??"").Replace("\r\n","\n").Replace('\r','\n');
                    if(!replaceExisting&&before.Length>0)return 0;
                    vp.SetValue(body);
                    string after=(vp.Current.Value??"").Replace("\r\n","\n").Replace('\r','\n');
                    if(String.Equals(after,body,StringComparison.Ordinal))return 1;
                    if(body.Length>0&&!String.Equals(after,before,StringComparison.Ordinal)&&after.Contains(body))return 1;
                    return 0;
                }catch(Exception){return 0;}
                finally{pointProbes.Release();}
            });
            if(Task.WaitAny(new Task[]{probe},800)>=0)return probe.GetAwaiter().GetResult();
        }catch(Exception){}
        return 0;
    }
    // Standard Windows editor controls support a selection-aware, Unicode
    // insertion operation. Use it before the keyboard path, without the clipboard.
    bool EditAction(IntPtr h,IntPtr original,Step step,Input[] chord){
        return EditAction(h,original,step,chord,false,false,false);
    }
    bool EditAction(IntPtr h,IntPtr original,Step step,Input[] chord,bool replaceExisting,bool shiftEnterForNewline,bool allowClipboardFallback){
        var edit=Focused(h);
        if(original!=IntPtr.Zero&&edit!=original)return false;
        if(chord!=null){
            if(edit==IntPtr.Zero||!IsEdit(edit))return false;
            if(!IsWindowEnabled(edit)||!IsWindowVisible(edit))return false;
            int cstyle=GetWindowLong(edit,-16);
            if((cstyle&0x20)!=0)throw new Exception("Please enter credentials yourself.");
            Guard(h,true,false);
            if(chord.Length==4&&chord[0].key==17&&(chord[1].keyFlags&2)==0){
                if(chord[1].key==65){StandardMessage(edit,0xB1,IntPtr.Zero,new IntPtr(-1));return true;}
                uint message;
                switch(chord[1].key){
                    case 67:message=0x301;break;
                    case 86:message=0x302;break;
                    case 88:message=0x300;break;
                    case 90:message=0x304;break;
                    default:return false;
                }
                StandardMessage(edit,message,IntPtr.Zero,IntPtr.Zero);return true;
            }
            return false;
        }
        if(edit!=IntPtr.Zero&&IsEdit(edit)&&(GetWindowLong(edit,-16)&0x20)!=0)
            throw new Exception("Please enter credentials yourself.");
        if(IsChromiumRichEditor(h,edit))return false;
        string value=step.Text.Replace("\r\n","\n").Replace('\r','\n');
        bool hasEnter=value.EndsWith("\n");
        string body=hasEnter?value.Substring(0,value.Length-1):value;
        bool hasEmbeddedNewline=body.Contains("\n");
        if(hasEmbeddedNewline&&shiftEnterForNewline)return false;
        if(edit!=IntPtr.Zero&&IsEdit(edit)){
            if(!IsWindowEnabled(edit)||!IsWindowVisible(edit))return false;
            int style=GetWindowLong(edit,-16);
            if((style&0x20)!=0)throw new Exception("Please enter credentials yourself.");
            Guard(h,true,false);
            if((style&0x800)!=0)return false;
            if((style&4)==0&&hasEmbeddedNewline)return false;
            if(body.Length>0||replaceExisting){
                if(!TryWin32SetText(edit,style,body.Replace("\n","\r\n"),replaceExisting))return false;
            }
            if(hasEnter){WaitMs(30);Guard(h,true,false);WaitImeIdle(h,200);Send(KeyPacket(13,false),KeyPacket(13,true));}
            return true;
        }
        // Native non-EDIT controls (e.g. WPF/WinUI): try UIA ValuePattern cleanly before TypeText.
        if(!hasEmbeddedNewline&&!IsChromiumRichEditor(h,IntPtr.Zero)){
            uint pid;GetWindowThreadProcessId(h,out pid);
            if(allowClipboardFallback&&IsFocusedPasswordField(h))
                throw new Exception("Please enter credentials yourself.");
            Guard(h,true,false);
            int uia=TryUiaValueSet(pid,body,replaceExisting);
            if(uia<0)throw new Exception("Please enter credentials yourself.");
            if(uia>0){
                if(hasEnter){WaitMs(30);Guard(h,true,false);WaitImeIdle(h,200);Send(KeyPacket(13,false),KeyPacket(13,true));}
                return true;
            }
        }
        return false;
    }
    internal void SmartTypeText(IntPtr h,IntPtr original,Step step,bool replaceExisting,bool shiftEnterForNewline,bool allowClipboardFallback){
        if(IsFocusedPasswordField(h)){
            allowClipboardFallback=false;
            IntPtr edit=h!=IntPtr.Zero?Focused(h):IntPtr.Zero;
            if(edit!=IntPtr.Zero&&IsEdit(edit)&&(GetWindowLong(edit,-16)&0x20)!=0)
                throw new Exception("Please enter credentials yourself.");
        }
        if(!EditAction(h,original,step,null,replaceExisting,shiftEnterForNewline,allowClipboardFallback))
            TypeText(step.Text,h,replaceExisting,shiftEnterForNewline,allowClipboardFallback);
    }
    static readonly SemaphoreSlim pointProbes=new SemaphoreSlim(1);
    static bool InvokableType(ControlType t){
        return t==ControlType.Button||t==ControlType.Hyperlink||t==ControlType.TabItem||
               t==ControlType.MenuItem||t==ControlType.CheckBox||t==ControlType.RadioButton;
    }
    static Action BuildInvokeAction(AutomationElement item,int expectedPid,Point p){
        var state=item.Current;
        if(state.IsPassword||state.IsOffscreen||!state.IsEnabled)return null;
        if(expectedPid!=0&&state.ProcessId!=expectedPid)return null;
        if(!InvokableType(state.ControlType))return null;
        if(!p.IsEmpty&&!state.BoundingRectangle.Contains(p.X,p.Y))return null;
        object pattern;
        if(item.TryGetCurrentPattern(InvokePattern.Pattern,out pattern)){
            var inv=(InvokePattern)pattern;
            return ()=>inv.Invoke();
        }
        if(state.ControlType==ControlType.CheckBox&&item.TryGetCurrentPattern(TogglePattern.Pattern,out pattern)){
            var tog=(TogglePattern)pattern;
            return ()=>tog.Toggle();
        }
        if((state.ControlType==ControlType.TabItem||state.ControlType==ControlType.RadioButton)&&item.TryGetCurrentPattern(SelectionItemPattern.Pattern,out pattern)){
            var sel=(SelectionItemPattern)pattern;
            return ()=>sel.Select();
        }
        return null;
    }
    bool StandardClick(Step a,IntPtr destination,Point p){
        if(a.Kind!="click")return false;
        IntPtr child=WindowFromPoint(p);
        if(child==IntPtr.Zero||GetAncestor(child,2)!=destination||!IsWindowVisible(child)||!IsWindowEnabled(child))return false;
        uint pid;GetWindowThreadProcessId(destination,out pid);
        // Gate UIA calls with a timeout and single-flight semaphore so hung COM trees cannot exhaust the ThreadPool.
        if(pointProbes.Wait(0)){
            try{
                var probe=Task.Run(()=>{
                    try{
                        if(a.Anchor!=null)return BuildInvokeAction(a.Anchor,0,Point.Empty);
                        var item=AutomationElement.FromPoint(new System.Windows.Point(p.X,p.Y));
                        return BuildInvokeAction(item,(int)pid,p);
                    }catch(Exception){return null;}
                    finally{pointProbes.Release();}
                });
                if(Task.WaitAny(new Task[]{probe},900)>=0){
                    var action=probe.GetAwaiter().GetResult();
                    if(action!=null){
                        try{
                            CheckStop();CheckWindow(p,destination);
                            if(Stale||paused)throw new OperationCanceledException("Click interrupted.");
                            action();return true;
                        }catch(OperationCanceledException){throw;}
                        catch(Exception){}
                    }
                }
            }catch(OperationCanceledException){throw;}
            catch(Exception){}
        }
        if(!Regex.IsMatch(ControlClass(child),@"(?i)^(?:WindowsForms\d+\.)?Button(?:\.|$)"))return false;
        IntPtr ignored;
        IntPtr res=SendMessageTimeout(child,0xF5,IntPtr.Zero,IntPtr.Zero,0x02,1200,out ignored);
        if(res!=IntPtr.Zero)return true;
        // Timeout (1460) on BM_CLICK commonly occurs when a button opens a synchronous modal dialog.
        return Marshal.GetLastWin32Error()==1460;
    }
}
}
