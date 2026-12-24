using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
namespace PagatiDive {
sealed class Model {
    internal string Name,Id,KeyName,ModelId,Url,SessionKey="";
    internal bool Optional,RememberKey=true;
    internal Model(string name,string id,string key,string model,string endpoint="",bool optional=false) {
        Name=name;Id=id;KeyName=key;ModelId=model;Url=endpoint;Optional=optional;
    }
    string EnvKey {
        get{
            if(KeyName==""||Id=="openai-compatible")return "";
            string userKey=Environment.GetEnvironmentVariable(KeyName,EnvironmentVariableTarget.User);
            if(!String.IsNullOrWhiteSpace(userKey))return userKey.Trim();
            return (Environment.GetEnvironmentVariable(KeyName)??"").Trim();
        }
    }
    internal string Key {
        get{
            if(KeyName=="")return "";
            if(SessionKey!="")return SessionKey;
            // A custom server never inherits a key that belongs to another host.
            return EnvKey;
        }
    }
    public override string ToString(){return Name;}
    internal bool Direct {get{return Id=="local";}}
    internal string Label{get{return Direct?"Offline commands":Name+"  ·  "+ModelId+(Url==""?"":"\n"+Url);}}
    internal string Spec{get{return Direct?"fake:demo":Id+":"+ModelId;}}
    internal bool Ready{get{return Direct||Optional||Key!="";}}
    internal static Model[] Options(){return new[]{
        new Model("OpenRouter","openrouter","OPENROUTER_API_KEY","anthropic/claude-haiku-5.5"),
        new Model("Local commands","local","",""),
        new Model("OpenAI · GPT","openai","OPENAI_API_KEY","gpt-6-luna"),
        new Model("Anthropic · Claude","anthropic","ANTHROPIC_API_KEY","claude-haiku-5-5"),
        new Model("Google · Gemini","gemini","GEMINI_API_KEY","gemini-3.5-flash"),
        new Model("Ollama","ollama","OLLAMA_API_KEY","qwen3-vl:8b","http://localhost:11434/v1",true),
        new Model("LM Studio","lmstudio","OPENAI_COMPATIBLE_API_KEY","local-model","http://localhost:1234/v1",true),
        new Model("vLLM","vllm","OPENAI_COMPATIBLE_API_KEY","your-model","http://localhost:8000/v1",true),
        new Model("OpenAI-compatible","openai-compatible","OPENAI_COMPATIBLE_API_KEY","your-model","http://localhost:8000/v1",true),
        new Model("Vercel AI Gateway","vercel","AI_GATEWAY_API_KEY","anthropic/claude-haiku-5.5"),
        new Model("DeepSeek","deepseek","DEEPSEEK_API_KEY","deepseek-v4-pro")
    };}
    internal static bool ValidUrl(string value,bool onlyLocal){
        Uri u;
        if(!Uri.TryCreate(value,UriKind.Absolute,out u)||!String.IsNullOrEmpty(u.UserInfo)||u.Query!=""||u.Fragment!=""||value.Contains("\\")||value.Any(Char.IsWhiteSpace))return false;
        bool loop=new[]{"127.0.0.1","localhost","[::1]"}.Contains(u.Host.ToLowerInvariant());
        if(onlyLocal&&!loop)return false;
        return u.Scheme=="https" || (u.Scheme=="http"&&loop);
    }
    internal bool Edit(Window owner){
        if(Direct){MessageBox.Show(owner,"Use short direct commands like “open Notepad”, “scroll down” and “type hello”. For screen understanding, select a vision model.","Local commands");return false;}
        var window=new Window{Owner=owner,Title="PagatiDive  /  Model settings",Width=510,SizeToContent=SizeToContent.Height,
            MaxHeight=SystemParameters.WorkArea.Height-20,WindowStartupLocation=WindowStartupLocation.CenterOwner,Resources=owner.Resources,Background=new SolidColorBrush(Color.FromRgb(14,18,27)),FontFamily=new FontFamily("Segoe UI"),FontSize=13.5};
        var panel=new StackPanel{Margin=new Thickness(26)};
        window.Content=new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        Action<string,int> label=(t,size)=>panel.Children.Add(new TextBlock{FontSize=size,Text=t,Foreground=new SolidColorBrush(Color.FromRgb(226,232,240)),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,6)});
        label(Name,22);
        label("Use the model ID exactly as listed by the provider. Choose a vision model for screen tasks. API usage may be billed separately.",12);
        var fieldBrush=new SolidColorBrush(Color.FromRgb(226,232,240));
        var fieldMargin=new Thickness(0,8,0,6);
        var name=new TextBox{Style=(Style)owner.Resources["Field"],Text=ModelId,Padding=new Thickness(8),MaxLength=180};
        UiA11y.AddLabeledField(panel,owner.Resources,"_Model ID",name,"Use the model ID exactly as listed by the provider.",fieldBrush,13,fieldMargin);
        var host=new TextBox{Style=(Style)owner.Resources["Field"],Text=Url,Padding=new Thickness(8)};
        if(Url!="")UiA11y.AddLabeledField(panel,owner.Resources,Id=="openai-compatible"?"_Base URL · HTTPS or localhost":"_Local server URL",host,Id=="openai-compatible"?"HTTPS or loopback base URL without credentials or query parameters.":"Loopback server URL.",fieldBrush,13,fieldMargin);
        string envKey=EnvKey;
        string keyHint;
        if(SessionKey!=""){
            keyHint="A saved/session key is loaded. Leave blank to keep it. ";
            if(envKey!="")keyHint+="Note: "+KeyName+" is also set in Windows and will be used if you forget this saved key. ";
        }else if(envKey!=""){
            keyHint="Using API key from Windows environment variable "+KeyName+". Leave blank to keep it, or enter a new key to override it here. ";
        }else{
            keyHint="";
        }
        keyHint+=(Id=="openai-compatible"?"Use only a server you trust.":"You can also set "+KeyName+" in Windows.");
        var secret=new PasswordBox{Padding=new Thickness(8),MaxLength=2048};
        UiA11y.AddLabeledField(panel,owner.Resources,"_API key"+(Optional?" (optional)":""),secret,keyHint,fieldBrush,13,fieldMargin);
        label(keyHint,12);
        var save=new CheckBox{Content="Remember key securely on this PC (Windows DPAPI)",IsChecked=RememberKey,Margin=new Thickness(0,6,0,4)};
        panel.Children.Add(save);
        var clear=new CheckBox{Content="Forget saved key for this provider"+(envKey!=""?" (does not remove "+KeyName+")":""),Margin=new Thickness(0,5,0,6)};
        if(SessionKey!="")panel.Children.Add(clear);
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,14,0,0)};
        var cancel=new Button{Content="Cancel",Padding=new Thickness(16,11,16,11),Margin=new Thickness(0,0,10,0),IsCancel=true};
        var done=new Button{Content="Save settings",FontWeight=FontWeights.SemiBold,Background=new SolidColorBrush(Color.FromRgb(56,189,248)),Foreground=new SolidColorBrush(Color.FromRgb(6,18,30)),
                Padding=new Thickness(16,11,16,11),IsDefault=true};
        buttons.Children.Add(cancel);
        buttons.Children.Add(done);
        panel.Children.Add(buttons);
        done.Click+=(o,e)=>{
            string n=name.Text.Trim(),u=host.Text.Trim().TrimEnd('/');
            string enteredKey=secret.Password.Trim();
            if(!Regex.IsMatch(n,@"^[a-zA-Z0-9_][a-zA-Z0-9_./:@+\-]{0,179}$")||n.Contains("..")||n.StartsWith("sk-")||n=="your-model"){
                MessageBox.Show(window,"Enter a valid model ID. Keep your key in the API key field.");return;
            }
            if(Url!=""&&!ValidUrl(u,Id!="openai-compatible")){MessageBox.Show(window,"Use a loopback URL, or choose OpenAI-compatible for a custom HTTPS endpoint. Omit credentials and query parameters.");return;}
            if(u!=Url && Id!="openai-compatible" && Key!="" && enteredKey.Length==0){MessageBox.Show(window,"Select OpenAI-compatible to change the endpoint without reusing an existing key.");return;}
            if(clear.IsChecked==true && enteredKey.Length>0){
                MessageBox.Show(window,"Uncheck 'Forget saved key' to save the new API key, or leave the API key blank to forget it.");return;
            }
            RememberKey=save.IsChecked==true;
            if(clear.IsChecked==true)SessionKey="";
            else{
                if(u!=Url)SessionKey="";
                if(enteredKey.Length>0)SessionKey=enteredKey;
            }
            secret.Clear();ModelId=n;Url=u;window.DialogResult=true;
        };
        return window.ShowDialog()==true;
    }
}
}
