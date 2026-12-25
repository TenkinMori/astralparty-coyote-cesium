using System;
using System.IO;
namespace AstralCoyote {
internal sealed class Meter {
 readonly object sync=new object();
 int[] rules=new int[42],next=new int[7],amp=new int[2],at=new int[2],duration=new int[2];
 int global,lastWeb;bool hasWeb,live,hub,limited;bool[] used=new bool[7];
 static int Now=>Environment.TickCount;
 public Meter(string folder){try{string p=Path.Combine(folder,"rules.txt");if(File.Exists(p))Load(File.ReadAllText(p).Trim());}catch{}}
 public void Load(string text){if(!Bridge.Valid(text))return;
  var a=Array.ConvertAll(text.Split(','),int.Parse);
  if(a.Length==24){var updated=new int[42];for(int i=0;i<6;i++){Array.Copy(a,i*4,updated,i*6,4);updated[i*6+5]=100;}a=updated;}
  lock(sync)rules=a;}
 public void Reset(){lock(sync){limited=false;Array.Clear(used,0,7);Array.Clear(amp,0,2);}}
 public void Browser(bool armed,bool gateway=false){lock(sync){hub=gateway;lastWeb=Now;hasWeb=true;live=armed;}}
 bool Connected=>hasWeb&&unchecked((uint)(Now-lastWeb))<2300;
 public void Event(int kind,int n){
  lock(sync){
   if(Connected)return;
   int i=kind-1,p=i*6,ch=rules[p],t=Now;
   if(ch==0||n<rules[p+1]||(rules[p+4]>0&&n>rules[p+4])||(limited&&unchecked(t-global)<0)||(used[i]&&unchecked(t-next[i])<0))return;
   global=unchecked(t+5000);limited=true;used[i]=true;next[i]=unchecked(t+rules[p+3]*1000);
   Pulse(ch,rules[p+2],rules[p+5]);
  }
 }
 internal static bool Duration(int ms)=>ms==100||ms==500||ms==1000||ms==2000;
 public void Pulse(int ch,int v,int ms=100){if(ch<1||ch>2||v<1||v>10)return;lock(sync){duration[ch-1]=ms;amp[ch-1]=v;at[ch-1]=Now;}}
 public bool IsHub{get{lock(sync)return Connected&&hub;}}
 public bool IsLive{get{lock(sync)return Connected&&live;}}
 public int Read(int i,out int peak){lock(sync){uint age=unchecked((uint)(Now-at[i]));peak=age<duration[i]+2100?amp[i]:0;return age<duration[i]?amp[i]:0;}}
}
}
