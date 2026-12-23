using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;

namespace PagatiDive {
internal sealed partial class Run {
    // Integration fixture. Only a control we create here can supply the test image.
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h,int cmd);
    internal static string CheckWindowAndApi(){
        string jpeg;
        using(var button=new System.Windows.Forms.Form{Text="PagatiDive self test",ClientSize=new Size(220,96),FormBorderStyle=System.Windows.Forms.FormBorderStyle.None,ShowInTaskbar=false,StartPosition=System.Windows.Forms.FormStartPosition.Manual,Location=new Point(-8000,-8000),BackColor=Color.DarkSlateBlue})
        using(var bmp=new Bitmap(220,96))
        using(var buffer=new MemoryStream()){
            button.Controls.Add(new System.Windows.Forms.Button{Text="PagatiDive test button",Location=new Point(10,14),Size=new Size(180,60)});
            var h=button.Handle;button.Show();button.Refresh();button.Controls[0].Refresh();button.Update();
            using(var g=Graphics.FromImage(bmp)){
                IntPtr dc=g.GetHdc();
                try{if(!Mine(h))throw new Exception("Control mismatch");if(!PrintWindow(h,dc,2))throw new Exception("Test frame unavailable, Windows code "+System.Runtime.InteropServices.Marshal.GetLastWin32Error());}
                finally{g.ReleaseHdc(dc);}
            }
            if(Blank(bmp)){
                using(var g=Graphics.FromImage(bmp)){
                    IntPtr dc=g.GetHdc();
                    try{if(!PrintWindow(h,dc,0))throw new Exception("Standard window paint unavailable.");}
                    finally{g.ReleaseHdc(dc);}
                }
            }
            if(Blank(bmp))throw new Exception("Standard and full content tests returned uniform frames");
            bmp.Save(buffer,ImageFormat.Jpeg);
            if(buffer.Length<1300)throw new Exception("Synthetic frame blank. "+buffer.Length);
            jpeg=Convert.ToBase64String(buffer.ToArray());
        }
        var socket=new TcpListener(IPAddress.Loopback,0);
        socket.Start();
        try{
            string url="http://127.0.0.1:"+((IPEndPoint)socket.LocalEndpoint).Port+"/v1";
            var server=Task.Run(()=>{
                using(var client=socket.AcceptTcpClient())
                using(var stream=client.GetStream()){
                    stream.ReadTimeout=7000;
                    var header=new MemoryStream();
                    int tail=0;
                    while(header.Length<16384){
                        int v=stream.ReadByte();if(v<0)throw new IOException("Incomplete request");
                        header.WriteByte((byte)v);tail=(tail<<8)|v;if(tail==0x0d0a0d0a)break;
                    }
                    string headers=Encoding.ASCII.GetString(header.ToArray());
                    if(!headers.StartsWith("POST /v1/chat/completions ")||headers.Contains("Authorization:"))throw new Exception("Endpoint or key isolation check");
                    if(headers.Contains("100-continue")){
                        byte[] c=Encoding.ASCII.GetBytes("HTTP/1.1 100 Continue\r\n\r\n");stream.Write(c,0,c.Length);
                    }
                    int length=int.Parse(System.Text.RegularExpressions.Regex.Match(headers,@"(?i)content-length:\s*(\d+)").Groups[1].Value);
                    var data=new byte[length];
                    for(int i=0;i<length;){int n=stream.Read(data,i,length-i);if(n<=0)throw new IOException("Truncated request");i+=n;}
                    string json=Encoding.UTF8.GetString(data);
                    if(!json.Contains("image/jpeg;base64,")||!json.Contains("fixture-request"))throw new Exception("Missing synthetic image");
                    string body=Json().Serialize(new{choices=new[]{new{message=new{content="{\"action\":\"done\",\"text\":\"fixture-reply\"}"}}}});
                    var reply=Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nConnection: close\r\nContent-Type: application/json\r\nContent-Length: "+body.Length+"\r\n\r\n"+body);
                    stream.Write(reply,0,reply.Length);
                }
            });
            using(var fixture=new Run(s=>{})){
                fixture.Selection=new Model("Local fixture","openai-compatible","","test",url,true);
                var step=Step.Parse(fixture.Next("fixture-request","guide","",jpeg));
                if(step.Text!="fixture-reply")throw new Exception("Wrong local reply");
            }
            server.GetAwaiter().GetResult();
            if(Extract("{\"content\":[{\"type\":\"text\",\"text\":\"OK\"}]}",true)!="OK")throw new Exception("Anthropic response check");
        }finally{socket.Stop();}
        return jpeg;
    }
}
}
