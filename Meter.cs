using System;
using System.IO;
namespace AstralCoyote {
internal sealed class Meter {
 readonly object sync=new object();
 int[] rules=Defaults();
 readonly int[] next=new int[7],level=new int[2],at=new int[2],duration=new int[2];
 int global,lastWeb;bool hasWeb,live,hub,limited;readonly bool[] used=new bool[7];
 static int Now=>Environment.TickCount;
 internal static int[] Defaults()=>new[]{
  1000,30,
  1,1,10,2,1500,3000,0,
  1,1,30,0,5000,15000,0,
  0,1,10,0,2000,10000,0,
  0,1,10,0,2000,10000,0,
  1,1,5,1,1000,3000,0,
  0,1,5,0,1000,5000,0,
  0,1,5,0,1000,5000,0};
 public Meter(string folder){try{string p=Path.Combine(folder,"rules.txt");if(File.Exists(p))Load(File.ReadAllText(p).Trim());}catch{}}
 public void Load(string text){if(!Bridge.Valid(text))return;var a=Array.ConvertAll(text.Split(','),int.Parse);lock(sync)rules=a;}
 public void Reset(){lock(sync){limited=false;Array.Clear(used,0,7);Array.Clear(level,0,2);}}
 public void Browser(bool armed,bool gateway=false){lock(sync){hub=gateway;lastWeb=Now;hasWeb=true;live=armed;}}
 bool Connected=>hasWeb&&unchecked((uint)(Now-lastWeb))<2300;
 public void Event(int kind,int n){
  lock(sync){
   if(Connected)return;
   int i=kind-1,p=2+i*7,t=Now;
   int ch=rules[p],min=rules[p+1],strength=rules[p+2],per=rules[p+3],time=rules[p+4],cd=rules[p+5],max=rules[p+6];
   if(ch==0||n<min||(max>0&&n>max)||(limited&&unchecked(t-global)<0)||(used[i]&&unchecked(t-next[i])<0))return;
   long raw=(long)strength+(long)(n-1)*per;
   int v=(int)Math.Max(0,Math.Min(rules[1],raw));
   if(v<=0)return;
   global=unchecked(t+rules[0]);limited=true;used[i]=true;next[i]=unchecked(t+cd);
   Pulse(ch,v,time);
  }
 }
 internal static bool Duration(int ms)=>ms>=1&&ms<=30000;
 public void Pulse(int ch,int v,int ms=100){if(ch<1||ch>2||v<1||v>200||ms<1||ms>30000)return;lock(sync){duration[ch-1]=ms;level[ch-1]=v;at[ch-1]=Now;}}
 public bool IsHub{get{lock(sync)return Connected&&hub;}}
 public bool IsLive{get{lock(sync)return Connected&&live;}}
 public int Read(int i,out int peak){lock(sync){uint age=unchecked((uint)(Now-at[i]));peak=age<duration[i]+2100?level[i]:0;return age<duration[i]?level[i]:0;}}
}
}
