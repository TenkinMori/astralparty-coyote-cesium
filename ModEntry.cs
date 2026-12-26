using System;
using System.IO;
using Core.Scene;
using GameLogic;
using Tools;
using UnityEngine;
using CesiumLoader.SDK;
using CesiumLoader.SDK.Mods;
using CesiumLoader.SDK.Manifests;
using CesiumLoader.SDK.Inputs;
[assembly:ModManifest("吉星派对/成人用品","0.9.2","TenkinMori","仅限成年人。F7 本地规则与蓝牙直连，F10 停用。",Permissions=ModPermission.ReadGameState|ModPermission.Input|ModPermission.UI|ModPermission.Network|ModPermission.FileSystem|ModPermission.FileWrite,SdkVersion="4.5.1",Platforms=ModPlatform.Windows)]
namespace AstralCoyote {
 public static class ModEntry {public static void Main()=>ModBase.Run(new Link(),10000,"AstralCoyote");}
 public sealed class Link:ModBase {
  public override string Name=>"吉星派对/成人用品";
  public override string Version=>"0.9.2";
  public override string Author=>"TenkinMori";
  public override string Description=>"F7 本地规则与蓝牙直连，F10 停用。默认不连接设备。";
  Bridge web; Meter meter; readonly Overlay hud=new Overlay(); bool paused,started; float retry; float next; BattlePlayerData self; RoomInfo room;
  public override void OnLoad(){Log.Info("F7 opens local rules / Bluetooth panel; F10 stops bridge");}
  public override void OnUnload(){Stop();hud.Hide();}
  void Stop(){paused=true;meter?.Reset();web?.Dispose();web=null;room=null;self=null;}
  void Open(bool browser){
   string path=SdkPath.GetModDirectory("AstralCoyote");
   meter=new Meter(path);paused=false;next=0;web=new Bridge(path,meter);
   if(browser)Application.OpenURL(web.Start());
  }
  public override void OnUpdate(){
   try{
    if(!started){started=true;Open(false);}
    if(Time.realtimeSinceStartup>=retry)try{hud.Tick(meter,paused);}catch(Exception err){retry=Time.realtimeSinceStartup+10;Log.Warn("Meter: "+err.Message);}
    if(InputService.IsKeyDown(KeyCode.F10)){Stop();return;}
    if(Application.isFocused&&InputService.IsKeyDown(KeyCode.F7)){
     Stop();
     Open(true);
    }
    if(web==null||Time.realtimeSinceStartup<next)return;
    next=Time.realtimeSinceStartup+.08f;
    var logic=SimpleSingletonProvider<GameLogicManager>.inst;
    var r=logic?.room?.curRoomInfo;
    var id=logic?.account?.GetPlayerID()??0;
    var p=r!=null&&id!=0&&SimpleSingletonProvider<Core.Scene.SceneManager>.inst.currentType.Value==SceneType.Battle&&
      !(logic.watch?.IsWatcher(id)??false)?logic.battle?.GetPlayerDataById(id):null;
    var prop=p?.player?.Property;
    if(prop==null||p.CharacterInst==null||prop.maxHP<=0){room=null;self=null;web.Idle();return;}
    web.Sample(room!=r||self!=p,prop.HP.Value,prop.gold.Value,prop.level.Value);
    room=r;self=p;
   }catch(Exception e){Stop();Log.Warn("Link stopped: "+e.Message);}
  }
 }
}