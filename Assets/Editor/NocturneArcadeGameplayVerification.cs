using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using VRC.SDKBase;
using VRC.SDK3.ClientSim;
using VRC.SDK3.UdonNetworkCalling;
using VRC.Udon;

[InitializeOnLoad]
public static class NocturneArcadeGameplayVerification
{
    const string Request="ArtSource/Game/arcade-gameplay-test.request", Running="ArtSource/Game/arcade-gameplay-test.running";
    const BindingFlags Flags=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
    static bool ownsPlay; static int phase; static double next,deadline;
    static NocturneGolfController golf; static NocturneKonamiCode code;
    static UdonBehaviour match,arcade; static Vector3 expected,anchor;
    [Serializable] class Report { public bool success; public string error; public string scope="ClientSim Udon, native UI pointer filters, synthetic remote voice settings, real ball renderer/collider checks. No real headset, microphone playback or multi-client transport test."; public List<string> checks=new List<string>(); public List<string> errors=new List<string>(); }
    static Report report=new Report();
    static NocturneArcadeGameplayVerification()
    {
        ownsPlay=File.Exists(Running);deadline=EditorApplication.timeSinceStartup+150;EditorApplication.update+=Tick;
        Application.logMessageReceived+=(m,s,t)=>{if(ownsPlay&&File.Exists(Request)&&(t==LogType.Error||t==LogType.Exception))report.errors.Add(m);};
    }
    static T Get<T>(UdonBehaviour b,string name){return (T)b.GetProgramVariable(name);}
    static void Check(bool value,string message){if(!value)throw new Exception(message);report.checks.Add(message);}
    static void Rpc(UdonBehaviour program,string method,params object[] args)
    {
        var metadata=program.GetNetworkCallingMetadata(method);
        Action action=()=>{if(args.Length==0)program.RunEventAdvanced(method,canRunBeforeStart:true);else program.RunEventAdvanced<object>(method,false,true,(metadata.Parameters[0].Name,args[0]));};
        typeof(NetworkCalling).GetMethod("WithNetworkCallingContext",BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic,null,new[]{typeof(VRCPlayerApi),typeof(Action)},null).Invoke(null,new object[]{Networking.LocalPlayer,action});
    }
    static void Tick()
    {
        if(!File.Exists(Request)||EditorApplication.isCompiling||EditorApplication.isUpdating)return;
        try
        {
            if(!ownsPlay)
            {
                if(EditorApplication.isPlayingOrWillChangePlaymode)throw new Exception("Existing Play session left untouched");
                ownsPlay=true;File.WriteAllText(Running,"Owned temporary verification");EditorApplication.isPlaying=true;return;
            }
            if(EditorApplication.timeSinceStartup>deadline)throw new TimeoutException("Arcade phase "+phase);
            if(!EditorApplication.isPlaying||!Utilities.IsValid(Networking.LocalPlayer)||EditorApplication.timeSinceStartup<next)return;
            next=EditorApplication.timeSinceStartup+1;
            switch(phase)
            {
                case 0: next+=3;break;
                case 1:
                    golf=UnityEngine.Object.FindObjectOfType<NocturneGolfController>();match=golf.match.GetComponent<UdonBehaviour>();code=UnityEngine.Object.FindObjectOfType<NocturneKonamiCode>();arcade=code.GetComponent<UdonBehaviour>();
                    Resources.FindObjectsOfTypeAll<ClientSimMenu>().First(m=>m.gameObject.scene.IsValid()).CloseMenu();
                    golf.lobby.GetComponent<UdonBehaviour>().SendCustomEvent("EnterGame");ClientSimMain.SpawnRemotePlayer("Global_Voice_Test");next+=2;break;
                case 2:
                    var players=new VRCPlayerApi[VRCPlayerApi.GetPlayerCount()];VRCPlayerApi.GetPlayers(players);
                    var remote=players.First(p=>p.displayName=="Global_Voice_Test");var audio=remote.GetClientSimPlayer().audioData;
                    Check(audio.voiceDistanceNear==1000&&audio.voiceDistanceFar==10000&&!audio.voiceLowpass&&audio.voiceGain==15,"Late-joining remote voice is audible globally without extra gain or distance lowpass");
                    arcade.SendCustomEvent("B");arcade.SendCustomEvent("A");Check(!Get<bool>(arcade,"partyActive"),"Wrong/incomplete Konami code does not activate effects");
                    foreach(string step in new[]{"Up","Up","Down","Down","Left","Right","Left","Right","B","A"})arcade.SendCustomEvent(step);
                    break;
                case 3:
                    VerifyParty("PC keyboard handlers");Expire();
                    typeof(ClientSimPlayer).GetProperty("IsUserVR").SetValue(Networking.LocalPlayer.GetClientSimPlayer(),true);
                    break;
                case 4: ClickCode();break;
                case 5:
                    VerifyParty("VR wall buttons");Expire();typeof(ClientSimPlayer).GetProperty("IsUserVR").SetValue(Networking.LocalPlayer.GetClientSimPlayer(),false);
                    golf.mobile.GetComponent<UdonBehaviour>().SetProgramVariable("touchInput",true);break;
                case 6: ClickCode();break;
                case 7:
                    VerifyParty("Touch wall buttons");
                    arcade.SetProgramVariable("partyStartedAt",Networking.GetServerTimeInSeconds()-12);arcade.RunEvent("_onDeserialization");
                    Check(Get<bool>(arcade,"partyActive")&&code.status.text.Contains("18 s"),"Deserialization uses shared countdown instead of restarting the effect");
                    Expire();golf.mobile.GetComponent<UdonBehaviour>().SetProgramVariable("touchInput",false);
                    StageCue(new Vector3(2,golf.ballHomes[0].position.y,3.77f));
                    golf.vr.GetComponent<UdonBehaviour>().SendCustomEvent("BeginPlacement");break;
                case 8:
                    Check(Get<int>(match,"cuePlacementMode")==2,"Near-band cue enables perpendicular placement");
                    anchor=golf.balls[0].position;expected=new Vector3(anchor.x,golf.ballHomes[0].position.y,3.36f);
                    golf.vr.placementSliders[0].value=(.45f-.05f)/.45f;break;
                case 9:
                    CheckCue(expected,"Move away from band via actual slider");
                    golf.vr.GetComponent<UdonBehaviour>().SendCustomEvent("ConfirmPlacement");break;
                case 10:
                    Check(Get<int>(match,"cuePlacementMode")==0,"Confirm exits placement");CheckCue(expected,"Confirmed cue stays at new position");
                    StageCue(new Vector3(7.58f,golf.ballHomes[0].position.y,1));anchor=golf.balls[0].position;
                    Rpc(match,"BeginVRPlacement");break;
                case 11: Rpc(match,"MoveVRCue",1f);break;
                case 12:
                    CheckCue(new Vector3(7.12f,golf.ballHomes[0].position.y,1),"End-rail perpendicular move");Rpc(match,"CancelVRPlacement");break;
                case 13:
                    CheckCue(anchor,"Cancel restores collider, mesh and arrow together");Rpc(match,"RequestNextRack");break;
                case 14:
                    CheckCue(golf.ballHomes[0].position,"New game restores cue to home");
                    Check(golf.balls[0].interpolation==RigidbodyInterpolation.Interpolate,"Interpolation resumes after teleport");
                    Check(report.errors.Count==0,"No runtime errors");report.success=true;Finish();return;
            }
            phase++;
        }
        catch(Exception e){report.error=e.ToString();Finish();}
    }
    static void VerifyParty(string source)
    {
        Check(Get<bool>(arcade,"partyActive"),source+" activates networked Retro Fever");
        Check(code.discoLights.All(l=>l.intensity>0)&&code.celebration.All(p=>p.isEmitting),source+" has visible lighting and particles");
        Check(code.jingle.clip!=null&&code.jingle.isPlaying,source+" plays original chiptune");
    }
    static void Expire()
    {
        arcade.SetProgramVariable("partyStartedAt",Networking.GetServerTimeInSeconds()-31);arcade.RunEvent("_update");
        Check(!Get<bool>(arcade,"partyActive")&&code.discoLights.All(l=>l.intensity==0)&&code.celebration.All(p=>!p.isEmitting),"30-second mode ends automatically");
    }
    static void StageCue(Vector3 position)
    {
        foreach(var b in golf.balls){b.velocity=Vector3.zero;b.angularVelocity=Vector3.zero;b.Sleep();}
        match.SetProgramVariable("shotInProgress",false);match.SetProgramVariable("cuePlacementMode",0);match.SetProgramVariable("roundOver",false);match.SetProgramVariable("pocketMask",0);match.SetProgramVariable("currentPlayerId",Networking.LocalPlayer.playerId);
        var body=golf.balls[0];body.interpolation=RigidbodyInterpolation.None;body.position=position;body.transform.position=position;Physics.SyncTransforms();body.interpolation=RigidbodyInterpolation.Interpolate;
    }
    static void CheckCue(Vector3 target,string message)
    {
        var body=golf.balls[0];var visual=golf.vr.ballVisuals[0].GetComponent<Renderer>().bounds.center;
        var collider=body.GetComponent<SphereCollider>().bounds.center;var arrow=golf.vr.cueArrow.position;
        Check(Vector3.Distance(body.position,target)<.006f&&Vector3.Distance(body.transform.position,body.position)<.003f&&Vector3.Distance(collider,body.position)<.003f&&Vector3.Distance(visual,body.position+Vector3.up*.02135f)<.006f&&Mathf.Abs(arrow.x-target.x)<.003f&&Mathf.Abs(arrow.z-target.z)<.003f,message+" (body="+body.position.ToString("F4")+", visual="+visual.ToString("F4")+")");
    }
    sealed class RayProvider:IClientSimRayProvider{public Ray ray;public Ray GetRay(){return ray;}}
    static object Field(object o,string name){return o.GetType().GetField(name,Flags).GetValue(o);}
    static void ClickCode()
    {
        var module=Resources.FindObjectsOfTypeAll<ClientSimInputModule>().First(m=>m.gameObject.scene.IsValid());var input=Field(module,"_baseInput");var camera=(Camera)Field(input,"_playerCamera");
        var raycaster=Resources.FindObjectsOfTypeAll<ClientSimPlayerRaycaster>().First(m=>m.gameObject.scene.IsValid());
        var oldPos=camera.transform.position;var oldRot=camera.transform.rotation;
        try
        {
            for(int i=0;i<10;i++)
            {
                var button=code.transform.Find("Key_"+i).GetComponent<Button>();var rect=(RectTransform)button.transform;Vector3 center=rect.TransformPoint(rect.rect.center);
                camera.transform.SetPositionAndRotation(center-code.transform.forward*2.5f,code.transform.rotation);Canvas.ForceUpdateCanvases();Physics.SyncTransforms();
                var point=RectTransformUtility.WorldToScreenPoint(camera,center);var data=new PointerEventData(module.GetComponent<EventSystem>()){position=point};var hits=new List<RaycastResult>();module.GetComponent<EventSystem>().RaycastAll(data,hits);
                var provider=new RayProvider{ray=camera.ScreenPointToRay(point)};
                var physical=new ClientSimRaycaster(provider,(IClientSimInteractiveLayerProvider)Field(raycaster,"_interactiveLayerProvider"),(IClientSimInteractManager)Field(raycaster,"_interactManager")).CheckForInteracts();
                input.GetType().GetMethod("OnRaycastHit",Flags).Invoke(input,new object[]{new ClientSimRaycastHitResultsEvent{handType=VRC.Udon.Common.HandType.RIGHT,raycastResults=physical}});
                Check(hits.Count>0&&hits[0].gameObject.transform.IsChildOf(button.transform)&&(bool)module.GetType().GetMethod("ShouldUseRaycastResult",Flags).Invoke(module,new object[]{hits[0]}),"Konami key "+i+" reachable through native UI pointer");
                var use=input.GetType().GetMethod("InputUse",Flags);use.Invoke(input,new object[]{true,VRC.Udon.Common.HandType.RIGHT});module.Process();use.Invoke(input,new object[]{false,VRC.Udon.Common.HandType.RIGHT});module.Process();
            }
        }
        finally{camera.transform.SetPositionAndRotation(oldPos,oldRot);}
    }
    static void Finish()
    {
        File.WriteAllText("ArtSource/Game/arcade-gameplay-test.json",JsonUtility.ToJson(report,true));File.Delete(Request);if(File.Exists(Running))File.Delete(Running);if(ownsPlay)EditorApplication.isPlaying=false;ownsPlay=false;
    }
}
