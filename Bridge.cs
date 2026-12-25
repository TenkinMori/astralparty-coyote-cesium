using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
namespace AstralCoyote {
internal sealed partial class Bridge:IDisposable {
 readonly string key="/"+Guid.NewGuid().ToString("N")+"/";
 readonly Socket server=new Socket(AddressFamily.InterNetwork,SocketType.Stream,ProtocolType.Tcp);
 readonly string dir;
 readonly object gate=new object();
 string client;string host;volatile bool closed;
 int hp,gold,level,seq,session,last,stamp,kind,amount;bool active;
 readonly Meter meter;
 public Bridge(string folder,Meter display=null){dir=folder;meter=display??new Meter(folder);}
 static int Now=>Environment.TickCount;
 public void Idle(){lock(gate){if(active){session++;meter.Reset();}active=false;last=Now;kind=0;}}
 public void Sample(bool reset,int h,int g,int l){
  lock(gate){
   int now=Now;
   if(reset||!active||unchecked(now-last)>1200){session++;kind=0;meter.Reset();}
   else{
    int k=0,n=0;
    if(hp>0&&h<=0){k=2;n=1;}
    else if(hp<=0&&h>0){k=3;n=h;}
    else if(h<hp){k=1;n=hp-h;}
    else if(l>level){k=4;n=l-level;}
    else if(g<gold){k=5;n=gold-g;}
    else if(h>hp){k=6;n=h-hp;}
    else if(g>gold){k=7;n=g-gold;}
    if(k>0){kind=k;amount=n;seq++;stamp=now;occurred=DateTime.UtcNow;meter.Event(k,n);}
   }
   active=true;last=now;hp=h;gold=g;level=l;
  }
 }
 string Status(){lock(gate){
  int now=Now;
  return string.Join(",",new[]{session,seq,active?1:0,kind,amount,unchecked(now-stamp),unchecked(now-last)});
 }}
 public string Start(){
  server.Bind(new IPEndPoint(IPAddress.Loopback,0));server.Listen(6);
  host="127.0.0.1:"+((IPEndPoint)server.LocalEndPoint).Port;
  new Thread(Run){IsBackground=true}.Start();return "http://"+host+key;
 }
 void Run(){
  try{while(!closed)using(var c=server.Accept()){try{Handle(c);}catch(Exception){}}}
  catch(Exception){}finally{Dispose();}
 }
 internal static bool Valid(string s){
  var a=s.Split(',');if(a.Length!=24&&a.Length!=42)return false;
  int width=a.Length==24?4:6;
  for(int i=0;i<a.Length;i++){
   if(!int.TryParse(a[i],out int x)||x<0||x.ToString()!=a[i])return false;
   int j=i%width;
   if(j==0?x>2:j==1?x<1||x>9999:j==2?x<1||x>10:j==3?x<5||x>120:j==4?x>9999||(x!=0&&x<int.Parse(a[i-3])):!Meter.Duration(x))return false;
  }return true;
 }
 void Handle(Socket c){
  c.ReceiveTimeout=500;c.SendTimeout=500;
  var buf=new byte[8192];int n=0;string request="";
  while(n<buf.Length){
   int read=c.Receive(buf,n,buf.Length-n,SocketFlags.None);
   if(read<=0)return;
   n+=read;request=Encoding.ASCII.GetString(buf,0,n);
   if(request.Contains("\r\n\r\n"))break;
  }
  int end=request.IndexOf("\r\n\r\n",StringComparison.Ordinal);
  if(end<0)return;
  var lines=request.Substring(0,end).Split(new[]{"\r\n"},StringSplitOptions.None);
  string origin=null,authority=null,header=null;
  foreach(var line in lines){
   int i=line.IndexOf(':');if(i<1)continue;
   string value=line.Substring(i+1).Trim();
   switch(line.Substring(0,i).ToLowerInvariant()){
    case "host":authority=value;break;
    case "origin":origin=value;break;
    case "x-link":header=value;break;
   }
  }
  var p=lines[0].Split(' ');
  if(p.Length==3&&authority==host&&p[1].StartsWith(key,StringComparison.Ordinal)){
   string route=p[1].Substring(key.Length);

   string path=Path.Combine(dir,"rules.txt");
   if(p[0]=="GET"&&route==""){
    client=Guid.NewGuid().ToString("N");
    string saved=File.Exists(path)?File.ReadAllText(path).Trim():"";
    Reply(c,"200 OK",Encoding.UTF8.GetBytes(File.ReadAllText(Path.Combine(dir,"panel.html")).Replace("__SAVED__",Valid(saved)?saved:"").Replace("__CLIENT__",client)));return;
   }
   if(p[0]=="POST"&&client!=null&&header==client&&origin=="http://"+host&&!closed){
    if(route.StartsWith("hub/",StringComparison.Ordinal)){Reply(c,"200 OK",Encoding.UTF8.GetBytes(Gateway(route)),true);return;}
    if(route=="state"||route=="state/1"||route=="state/2"){meter.Browser(route=="state/1",route=="state/2");Reply(c,"200 OK",Encoding.ASCII.GetBytes(Status()));return;}
    if(route.StartsWith("meter/",StringComparison.Ordinal)){
     var a=route.Split('/');
     int duration=100;
     if((a.Length==3||(a.Length==4&&int.TryParse(a[3],out duration)&&Meter.Duration(duration)))&&int.TryParse(a[1],out int ch)&&int.TryParse(a[2],out int v)){
      if(ch==0&&v==0)meter.Reset();else meter.Pulse(ch,v,duration);
      Reply(c,"200 OK",new byte[0]);return;
     }
    }
    if(route.StartsWith("save/",StringComparison.Ordinal)&&Valid(route.Substring(5))){
     File.WriteAllText(path,route.Substring(5));meter.Load(route.Substring(5));Reply(c,"200 OK",new byte[0]);return;
    }
   }
  }
  Reply(c,"404 Not Found",new byte[0]);
 }
 static void Reply(Socket c,string status,byte[] body,bool plain=false){
  var h=Encoding.ASCII.GetBytes("HTTP/1.1 "+status+"\r\nContent-Type: "+(plain?"text/plain":"text/html")+"; charset=utf-8\r\nContent-Length: "+body.Length+"\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nX-Frame-Options: DENY\r\nContent-Security-Policy: default-src 'none'; img-src data:; script-src 'unsafe-inline'; form-action 'none'; style-src 'unsafe-inline'; connect-src 'self'; frame-ancestors 'none'; base-uri 'none'\r\nConnection: close\r\n\r\n");
  Send(c,h);Send(c,body);
 }
 static void Send(Socket c,byte[] b){
  for(int i=0;i<b.Length;){int count=c.Send(b,i,b.Length-i,SocketFlags.None);if(count<=0)throw new SocketException();i+=count;}
 }
 public void Dispose(){closed=true;try{server.Close();}catch{}}
}
}
