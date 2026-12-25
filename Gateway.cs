using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Globalization;
namespace AstralCoyote {
internal sealed partial class Bridge {
 const string Source="astralparty";
#if MOCK_GATEWAY
 const int Port=43192;
#else
 const int Port=43002;
#endif
 readonly string run=Guid.NewGuid().ToString("N");
 static readonly string[] Keys={"player_hurt","player_death","player_revive","star_up","gold_loss","player_heal","gold_gain"};
 readonly int[] waits={5000,15000,10000,10000,5000,5000,5000};
 readonly int[] lastSent=new int[7];
 readonly bool[] sent=new bool[7];
 int configAt,accepted,anyAt;bool configured,any;
 DateTime occurred;
 static string Request(string path,string json,out int code){
  var req=(HttpWebRequest)WebRequest.Create("http://127.0.0.1:"+Port+path);
  req.Proxy=null;req.AllowAutoRedirect=false;req.KeepAlive=false;
  req.Timeout=650;req.ReadWriteTimeout=650;req.AllowWriteStreamBuffering=false;
  req.Method=json==null?"GET":"POST";req.Accept="application/json";
  if(json!=null){
   var bytes=Encoding.UTF8.GetBytes(json);req.ContentType="application/json";req.ContentLength=bytes.Length;
   using(var stream=req.GetRequestStream())stream.Write(bytes,0,bytes.Length);
  }
  HttpWebResponse response;
  try{response=(HttpWebResponse)req.GetResponse();}
  catch(WebException ex){response=ex.Response as HttpWebResponse;if(response==null)throw;}
  using(response){
   code=(int)response.StatusCode;
   if(code!=200||json!=null)return "";
   using(var reader=new StreamReader(response.GetResponseStream(),Encoding.UTF8)){
    char[] buf=new char[16385];int count=reader.ReadBlock(buf,0,buf.Length);
    if(count==buf.Length)throw new InvalidDataException();
    return new string(buf,0,count);
   }
  }
 }
 static bool SafeId(string v){
  if(v.Length<1||v.Length>128)return false;
  foreach(char c in v)if(!(c>='a'&&c<='z'||c>='A'&&c<='Z'||c>='0'&&c<='9'||c=='-'||c=='_'||c=='.'||c==':'))return false;
  return true;
 }
 string Gateway(string route){
  try{
   if(route=="hub/config"){
    configured=false;
    string body=Request("/v1/game-integrations/"+Source+"/adapter-config",null,out int status);
    configured=status==404||status==200;configAt=Now;
    return status+"\n"+body;
   }
   string[] a=route.Split('/');
   if(a.Length!=5||a[1]!="event"||!int.TryParse(a[2],out int s)||!int.TryParse(a[3],out int q)||!SafeId(a[4]))return "invalid";
   string payload;
   lock(gate){
    int t=Now,i=kind-1;
    if(!configured||unchecked((uint)(t-configAt))>6500||closed||!active||s!=session||q!=seq||accepted==q||i<0||unchecked((uint)(t-stamp))>1200||unchecked((uint)(t-last))>600)return "stale";
    accepted=q;
    if((any&&unchecked((uint)(t-anyAt))<5000)||(sent[i]&&unchecked((uint)(t-lastSent[i]))<waits[i]))return "cooldown";
    any=sent[i]=true;anyAt=lastSent[i]=t;
    payload="{\"source\":\""+Source+"\",\"eventKey\":\""+Source+"."+Keys[i]+"\",\"commandId\":\""+a[4]+"\",\"occurredAt\":\""+occurred.ToString("o",CultureInfo.InvariantCulture)+"\",\"sessionId\":\""+run+"-"+s+"\",\"eventId\":\""+run+"-"+q+"\",\"data\":{\"amount\":"+amount+"}}";
   }
   if(closed)return "stale";
   Request("/v1/events",payload,out int code);
   return code.ToString();
  }catch(Exception){configured=false;return "offline";}
 }
}
}
