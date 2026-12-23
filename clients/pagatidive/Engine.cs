using System;
using System.Collections.Generic;
using System.IO;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using System.Text.RegularExpressions;

namespace PagatiDive {
internal sealed partial class Run : IDisposable {
    readonly string root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"Freefall");
    readonly string folder=Path.Combine(Path.GetTempPath(),"PagatiDive-"+Guid.NewGuid().ToString("N"));
    readonly string token;
    readonly Action<string> progress;
    public Func<string,bool> Confirm;
    readonly object sync=new object();
    Process brain, client;
    string url, model;
    readonly StringBuilder log=new StringBuilder();
    readonly List<string> lines=new List<string>();
    public volatile bool stopped;
    public volatile bool failed;
    public string title="Connecting";
    internal Model Selection=Model.Options()[0];
    string Key { get{return Selection.Key;} }


    public Run(Action<string> update) {
        progress=update;
        byte[] bytes=new byte[32];
        using(var rng=RandomNumberGenerator.Create())rng.GetBytes(bytes);
        token=BitConverter.ToString(bytes).Replace("-","").ToLowerInvariant();
    }
    public string Details { get {lock(sync) return log.ToString();} }
    public string Summary { get {lock(sync) return String.Join("\n",lines.ToArray());} }
    void Add(string s) {
        if(String.IsNullOrWhiteSpace(s))return;
        lock(sync) {
            if(lines.Contains(s) || (s.StartsWith("error: ") && lines.Contains(s.Substring(7))))return;
            lines.Add(s);
        }
        progress(Summary);
    }
    static int FreePort(){
        for(int i=0;i<10;i++){
            var server=new TcpListener(IPAddress.Loopback,0);
            try {
                server.ExclusiveAddressUse=true;
                server.Start();
                int port=((IPEndPoint)server.LocalEndpoint).Port;
                if(port!=8765 && port!=18765)return port;
            } catch(SocketException){} finally {server.Stop();}
        }
        throw new Exception("No local port is available. Close other Freefall sessions and retry.");
    }
    // Quote one Windows argv entry. Tasks are never passed to cmd or PowerShell.
    static string Quote(string arg) {
        var b=new StringBuilder("\""); int n=0;
        foreach(char c in arg){
            if(c=='\\'){n++;continue;}
            if(c=='"')b.Append('\\',n*2+1);else b.Append('\\',n);
            b.Append(c);n=0;
        }
        return b.Append('\\',n*2).Append('"').ToString();
    }
    string Clean(string line){
        if(String.IsNullOrEmpty(line))return "";
        string s=String.IsNullOrEmpty(token)?line:line.Replace(token,"[private]");
        string k=Key;
        if(!String.IsNullOrEmpty(k)&&k.Length>=5)s=s.Replace(k,"[key]");
        return SessionMemory.Redact(s);
    }
    bool VerifyRecipient(string proof){
        switch(Selection.Id){
            case "openrouter":return proof.IndexOf("OpenRouter",StringComparison.OrdinalIgnoreCase)>=0;
            case "openai":return proof.IndexOf("OpenAI",StringComparison.OrdinalIgnoreCase)>=0;
            case "anthropic":return proof.IndexOf("Anthropic",StringComparison.OrdinalIgnoreCase)>=0;
            case "gemini":return proof.IndexOf("Google",StringComparison.OrdinalIgnoreCase)>=0||proof.IndexOf("Gemini",StringComparison.OrdinalIgnoreCase)>=0;
            case "deepseek":return proof.IndexOf("DeepSeek",StringComparison.OrdinalIgnoreCase)>=0;
            case "vercel":return proof.IndexOf("Vercel",StringComparison.OrdinalIgnoreCase)>=0;
            case "ollama":
            case "lmstudio":
            case "vllm":
                return proof.IndexOf("hosted services: none",StringComparison.OrdinalIgnoreCase)>=0||proof.IndexOf(Selection.Name,StringComparison.OrdinalIgnoreCase)>=0||proof.IndexOf(Selection.Id,StringComparison.OrdinalIgnoreCase)>=0;
            case "openai-compatible":
                if(proof.IndexOf("hosted services: none",StringComparison.OrdinalIgnoreCase)>=0)return true;
                Uri u;
                if(Uri.TryCreate(Selection.Url,UriKind.Absolute,out u)&&proof.IndexOf(u.Host,StringComparison.OrdinalIgnoreCase)>=0)return true;
                return proof.IndexOf("OpenAI-compatible",StringComparison.OrdinalIgnoreCase)>=0;
            default:
                return proof.IndexOf(Selection.Name,StringComparison.OrdinalIgnoreCase)>=0;
        }
    }
    void Record(string raw){
        if(raw==null)return;
        if(raw.StartsWith("PDASK:")){
            string[] a=raw.Split(':');
            if(a.Length!=3||!Regex.IsMatch(a[1],"^[a-f0-9]{32}$"))return;
            bool ok=false;
            try{
                string question=Encoding.UTF8.GetString(Convert.FromBase64String(a[2]));
                if(!stopped&&Confirm!=null)ok=Confirm(question);
                else if(!stopped)ok=true;
            }catch(Exception){ok=false;}
            try{
                lock(sync){
                    var proc=brain;
                    if(!stopped&&proc!=null&&!proc.HasExited){
                        proc.StandardInput.WriteLine((ok?"allow:":"deny:")+a[1]);
                        proc.StandardInput.Flush();
                    }
                }
            }catch(IOException){}catch(InvalidOperationException){}
            if(!ok)Add("Action declined.");
            return;
        }
        string line=Clean(raw);
        if(line.StartsWith("PD:")){
            try {
                var data=line.Substring(3).Split(':');
                if(data.Length!=2)return;
                if(data[0]=="error")failed=true;
                string txt=Clean(Encoding.UTF8.GetString(Convert.FromBase64String(data[1])));
                if(data[0]=="step" && (txt.StartsWith("done ") || txt.StartsWith("say ")))return;
                if(data[0]=="step" && txt.StartsWith("type ",StringComparison.OrdinalIgnoreCase))txt="Type text";
                if(data[0]=="step") {
                    txt=Regex.Replace(txt,@"^move (\d+) (\d+)$","Move to ($1, $2)");
                    txt=Regex.Replace(txt,@"^click (\d+) (\d+)$","Click at ($1, $2)");
                    txt=Regex.Replace(txt,@"^scroll \d+ \d+ 0 -\d+$","Scroll up");
                    txt=Regex.Replace(txt,@"^scroll \d+ \d+ 0 \d+$","Scroll down");
                }
                if(data[0]=="note" && txt.StartsWith("instant: "))return;
                Add((data[0]=="step"?"›  ":"")+txt);
            }catch(FormatException){}
            return;
        }
        lock(sync)if(log.Length<26000)log.AppendLine(line);
    }
    Process Start(string exe,string[] args,bool python,Action<string> read) {
        var info=new ProcessStartInfo(exe,String.Join(" ",args.Select(Quote))){
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,
            RedirectStandardInput=true,WorkingDirectory=folder,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
        var env=info.EnvironmentVariables;
        foreach(var name in env.Keys.Cast<string>().ToArray())
            if(name.StartsWith("FREEFALL_",StringComparison.OrdinalIgnoreCase)||name.EndsWith("_API_KEY",StringComparison.OrdinalIgnoreCase)||name.EndsWith("_BASE_URL",StringComparison.OrdinalIgnoreCase))env.Remove(name);
        env["PAGATIDIVE_REAL_HOME"]=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        env["USERPROFILE"]=folder;
        env["HOME"]=folder;
        env["XDG_CONFIG_HOME"]=folder;
        env["FREEFALL_OWNER_TOKEN"]=token;
        env["FREEFALL_OWNER_BRAIN"]=url;
        env["PAGATIDIVE_UI"]="1";
        env["PAGATIDIVE_INSTANT_ONLY"]=model=="local"?"1":"0";
        env["PAGATIDIVE_DESKTOP"]="0";
        if(python && model=="cloud"){
            if(Key!="")env[Selection.KeyName]=Key;
            if(Selection.Url!="")env["FREEFALL_"+Selection.Id.Replace("-","_").ToUpperInvariant()+"_BASE_URL"]=Selection.Url;
        }
        var proc=new Process{StartInfo=info};
        DataReceivedEventHandler collect=(o,e)=>{if(e.Data!=null)read(e.Data);};
        proc.OutputDataReceived+=collect;proc.ErrorDataReceived+=collect;
        lock(sync){
            CheckStop();
            proc.Start();
            if(python)brain=proc;else client=proc;
        }
        if(!python)proc.StandardInput.Close();
        proc.BeginOutputReadLine();proc.BeginErrorReadLine();
        return proc;
    }
    void CheckStop(){if(stopped)throw new OperationCanceledException();}
    string Connect(string exe,string[] flags,bool probe){
        var output=new StringBuilder();
        Process p=null;
        try{
            p=Start(exe,new[]{"--brain",url}.Concat(flags).ToArray(),false,s=>{
                lock(output)output.AppendLine(Clean(s));
                Record(s);
            });
            if(!p.WaitForExit(probe?12000:139000)){
                Kill(p);
                p.WaitForExit(2000);
                throw new Exception("The Windows client timed out. Try a shorter task.");
            }
            p.WaitForExit(2000);CheckStop();
            string all;
            lock(output)all=output.ToString();
            if(probe && (p.ExitCode!=0 || !all.Contains("brain verified:") || !all.Contains("no screen sent")))
                throw new Exception("The private connection failed. No screen was shared. "+all);
            if(!probe) {
                foreach(string s in all.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries)){
                    if(s.StartsWith("say: "))Add(s.Substring(5));
                    if(s.StartsWith("error:")||s.StartsWith("stopped:")||s.Contains("ok=false")||s.StartsWith("log:")&&s.Contains("denied")){
                        failed=true;Add(s);
                    }
                }
                if(p.ExitCode!=0){
                    failed=true;
                    if(Summary.Length==0)Add(all);
                }
            }
            return all;
        }finally{
            if(p!=null){
                lock(sync){if(ReferenceEquals(client,p))client=null;}
                try{if(!p.HasExited){Kill(p);p.WaitForExit(2000);}}catch(InvalidOperationException){}
                try{p.Dispose();}catch(InvalidOperationException){}
            }
        }
    }
    public void Execute(string engine,string mode,string scope,string task,bool simulated,bool probeOnly){
        if(!simulated&&!probeOnly&&scope==""){Native(task,mode);return;}
        model=engine;
        try {
            string py=Path.Combine(root,@"brain\python\python.exe");
            string win=Path.Combine(root,@"bin\freefall-windows.exe");
            if(!File.Exists(py)||!File.Exists(win))throw new Exception("Freefall for Windows is required. Install or repair the official x64 MSI, then retry.");
            Directory.CreateDirectory(folder);
            string zip=Path.Combine(folder,"engine.zip");
            using(var source=Assembly.GetExecutingAssembly().GetManifestResourceStream("brain.zip"))
            using(var dest=new FileStream(zip,FileMode.CreateNew,FileAccess.Write,FileShare.None))source.CopyTo(dest);
            string provider=model=="cloud"?Selection.Spec:"fake:demo";
            int port=FreePort();
            url="ws://127.0.0.1:"+port+"/v1/session";
            string code="import sys;sys.path.insert(0,sys.argv.pop(1));import freefall.cli as cli;assert cli.__file__.startswith(sys.path[0]);sys.exit(cli.main())";
            Start(py,new[]{"-I","-B","-u","-X","utf8","-c",code,zip,"serve","--host","127.0.0.1","--port",port.ToString(),"--provider",provider,"--decider","local","--only-named-hosted"},true,Record);
            var timer=Stopwatch.StartNew();
            string ctl=Path.Combine(folder,".freefall","control-"+port+".json");
            while(!File.Exists(ctl)){
                CheckStop();
                Process b;lock(sync)b=brain;
                if(b!=null&&b.HasExited){b.WaitForExit(2000);throw new Exception("Freefall could not start. "+Details.Trim().Split('\n').Last());}
                if(timer.Elapsed.TotalSeconds>40)throw new Exception("The engine did not start in 40 seconds. See Connection details.");
                Thread.Sleep(100);
            }
            var proof=Connect(win,new string[0],true);
            if(engine=="cloud" && !VerifyRecipient(proof))throw new Exception("Unexpected model recipient. Sharing cancelled.");
            if(engine!="cloud" && !proof.Contains("hosted services: none"))throw new Exception("Could not verify local-only processing.");
            if(probeOnly){title="Engine ready";Add("Windows client verified on local port "+port+". No screen sent.");return;}
            if(engine=="demo" && (!simulated||mode!="dry-run"))throw new Exception("The demo only uses a simulated desktop.");
            if(mode=="background" && scope=="")throw new Exception("Choose one open app for Background mode.");
            CheckStop();
            var args=new List<string>{"--mode",mode,"--seconds","120"};
            if(scope!=""){args.Add("--private");args.Add(scope);}
            if(simulated)args.Add("--fake");
            // Only reached after the per-run consent dialog. This is capture consent,
            // never approval for actions. Review requests are relayed separately.
            else args.Add("--yes");
            args.Add("--text");args.Add(task);
            progress(simulated?"Running on a simulated desktop…":"Connected. Waiting for the task result…");
            string result=Connect(win,args.ToArray(),false);
            if(!result.Contains("brain verified:"))failed=true;
            if(result.Contains("0x80070005") || result.Contains("Windows.Graphics.Capture")){
                failed=true;
                Add("Windows denied single-app capture. No full-screen fallback was used. To share the primary display explicitly, choose Preview or Drive with Primary display.");
            }
            if(result.Contains("first capture sent no frame")){failed=true;Add("No visible frame. Restore the selected window and try again.");}
            if(failed && result.Contains("402"))Add("Check your "+Selection.Name+" credits or choose Local commands.");
            if(failed && result.Contains("401"))Add(Selection.Name+" rejected the key. Update "+Selection.KeyName+" in Model & API or Windows.");
            if(Summary.Length==0)Add(failed?"Check Connection details for the error.":"The client completed the task without a text reply.");
            title=failed?"Task needs attention":simulated?"Simulation complete · No screen shared":mode=="dry-run"?"Preview complete · No actions taken":mode=="guide"?"Guide complete":"Background run finished";
        } catch(Exception e){
            failed=true;
            title=stopped?"Stopped":probeOnly?"Connection failed":"Could not finish";
            Add(stopped?"The session was stopped.":Clean(e.Message));
        } finally {Dispose();}
    }
    static void Kill(Process p) {
        if(p==null)return;
        try{if(!p.HasExited)p.Kill();}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
    }
    public void Stop(){
        if(IsLive){stopped=true;EndStream();return;}
        lock(sync){
            stopped=true;
            var active=request;if(active!=null)active.Abort();
            Kill(client);Kill(brain);
        }
    }
    public void Dispose(){
        Process c,b;
        lock(sync){c=client;b=brain;client=null;brain=null;}
        Kill(c);Kill(b);
        foreach(Process p in new[]{c,b})if(p!=null)try{p.WaitForExit(2000);p.Dispose();}catch(InvalidOperationException){}
        try {
            var path=new DirectoryInfo(folder);
            if(path.Exists && path.Parent.FullName.TrimEnd('\\')==Path.GetFullPath(Path.GetTempPath()).TrimEnd('\\') && Regex.IsMatch(path.Name,"^PagatiDive-[a-f0-9]{32}$") && (path.Attributes & FileAttributes.ReparsePoint)==0)path.Delete(true);
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
}
}
