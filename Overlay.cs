using FairyGUI;
using UnityEngine;
namespace AstralCoyote {
internal sealed class Overlay {
 GComponent panel;
 GTextField mode;
 readonly GTextField[] hold=new GTextField[2],labels=new GTextField[2];
 readonly GGraph[] bars=new GGraph[2],marks=new GGraph[2];
 readonly int[] previous={-1,-1},peaks={-1,-1};
 readonly Color[] colors={new Color(.4f,.95f,.81f),new Color(.8f,.65f,1f)};
 GGraph Box(float x,float y,float w,float h,Color c){
  var b=new GGraph();b.touchable=false;b.DrawRect(w,h,0,c,c);b.SetXY(x,y);panel.AddChild(b);return b;
 }
 GTextField Label(float x,float y,int size,Color c){
  var l=new GTextField();l.touchable=false;l.autoSize=AutoSizeType.Both;
  var f=l.textFormat;f.size=size;f.color=c;l.textFormat=f;l.SetXY(x,y);panel.AddChild(l);return l;
 }
 public void Hide(){if(panel!=null&&!panel.isDisposed)panel.Dispose();panel=null;}
 public void Tick(Meter meter,bool paused){
  var root=GRoot.inst;if(root==null||root.isDisposed||root.width<300)return;
  if(panel==null||panel.isDisposed||panel.parent!=root){
   Hide();panel=new GComponent();panel.name="AstralCoyote.Meter";panel.touchable=false;panel.opaque=false;
   panel.SetSize(254,86);panel.sortingOrder=20000;root.AddChild(panel);
   Box(0,0,254,86,new Color(.055f,.075f,.14f,.85f));
   Label(209,5,13,new Color(.78f,.8f,.87f)).text="峰值";
   mode=Label(11,4,15,new Color(.85f,.88f,.98f));
   for(int i=0;i<2;i++){
    int y=30+i*25;
    labels[i]=Label(11,y-4,16,colors[i]);hold[i]=Label(210,y-3,13,colors[i]);
    Box(80,y+5,125,7,new Color(.22f,.25f,.36f));
    bars[i]=Box(80,y+5,125,7,colors[i]);marks[i]=Box(80,y+2,2,13,colors[i]);
    previous[i]=peaks[i]=-1;
   }
  }
  panel.SetXY(14,Mathf.Round(root.height*.42f));
  string title=paused?"强度  ·  已停止":meter.IsHub?"Hub · 规则预览":meter.IsLive?"强度  ·  蓝牙发送":"强度";
  if(mode.text!=title)mode.text=title;
  for(int i=0;i<2;i++){
   int v=meter.Read(i,out int peak);
   if(previous[i]==v&&peaks[i]==peak)continue;
   previous[i]=v;peaks[i]=peak;
   labels[i].text=(i==0?"A  ":"B  ")+v;
   bars[i].visible=v>0;if(v>0)bars[i].scaleX=v/200f;
   hold[i].text=peak>0?peak.ToString():"";marks[i].visible=peak>0;marks[i].x=79+peak*125f/200f;
  }
 }
}
}
