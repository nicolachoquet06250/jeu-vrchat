using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using VRC.SDKBase;
using VRC.SDK3.ClientSim;
using VRC.Udon;

// Tests the actual Udon VM, native station and Rigidbody shot; ClientSim does
// not implement custom avatar station animation, which is previewed separately.
[InitializeOnLoad]
public static class NocturnePuttStationVerification
{
    const string Request="ArtSource/Game/putt-station-test.request",Running="ArtSource/Game/putt-station-test.running";
    const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
    static bool ownsPlay;static int phase,before;static double next,deadline;
    static NocturneGolfController golf;static UdonBehaviour game,pose,match;static VRCPlayerApi player;static Vector3 cue;
    static Vector3 originalPosition;static Quaternion originalRotation;
    [Serializable]class Report{public bool success;public string error;public string scope="ClientSim: native station, Udon, real ball motion and simulated touch/VR flags. Humanoid animation is checked separately on SDK mannequin; real avatar and multi-client test still required.";public List<string> checks=new List<string>();public List<string> errors=new List<string>();}
    static Report report=new Report();
    static NocturnePuttStationVerification()
    {
        ownsPlay=File.Exists(Running);deadline=EditorApplication.timeSinceStartup+100;EditorApplication.update+=Tick;
        Application.logMessageReceived+=(s,stack,type)=>{if(ownsPlay&&File.Exists(Request)&&(type==LogType.Error||type==LogType.Exception))report.errors.Add(s);};
    }
    static T Read<T>(UdonBehaviour b,string name){return(T)b.GetProgramVariable(name);}
    static void Check(bool ok,string text){if(!ok)throw new Exception(text);report.checks.Add(text);}
    static bool Seated(){return player.GetClientSimPlayer().GetStationHandler().InStation();}
    static void Aim()
    {
        game.SetProgramVariable("directionLocked",true);game.SetProgramVariable("aimDirection",new Vector3(-1,0,.25f).normalized);
        game.SetProgramVariable("lockBallPosition",golf.balls[0].position);game.SetProgramVariable("nextShotTime",Time.time-1);
        cue=golf.balls[0].position;before=Read<int>(game,"shotCount");
    }
    static void ResetRound(){match.SendCustomEvent("_RequestNextRack");golf.lobby.GetComponent<UdonBehaviour>().SendCustomEvent("EnterGame");}
    static void Tick()
    {
        if(!File.Exists(Request)||EditorApplication.isCompiling||EditorApplication.isUpdating)return;
        try
        {
            if(!ownsPlay)
            {
                if(EditorApplication.isPlayingOrWillChangePlaymode)throw new Exception("Existing Play session left untouched");
                if(UnityEngine.SceneManagement.SceneManager.GetActiveScene().path!=NocturneGameBuilder.ScenePath)throw new Exception("Unexpected scene");
                ownsPlay=true;File.WriteAllText(Running,"Owned temporary station verification");deadline=EditorApplication.timeSinceStartup+100;EditorApplication.isPlaying=true;return;
            }
            if(EditorApplication.timeSinceStartup>deadline)throw new TimeoutException("Phase "+phase);
            if(!EditorApplication.isPlaying||!Utilities.IsValid(Networking.LocalPlayer)||EditorApplication.timeSinceStartup<next)return;
            player=Networking.LocalPlayer;next=EditorApplication.timeSinceStartup+1;
            switch(phase)
            {
                case 0:next+=3;break;
                case 1:
                    golf=UnityEngine.Object.FindObjectOfType<NocturneGolfController>();game=golf.GetComponent<UdonBehaviour>();pose=golf.puttStation.GetComponent<UdonBehaviour>();match=golf.match.GetComponent<UdonBehaviour>();
                    Resources.FindObjectsOfTypeAll<ClientSimMenu>().First(m=>m.gameObject.scene.IsValid()).CloseMenu();
                    golf.lobby.GetComponent<UdonBehaviour>().SendCustomEvent("EnterGame");next+=1;break;
                case 2:Pickup();break;
                case 3:
                    Aim();originalPosition=player.GetPosition();originalRotation=player.GetRotation();game.SendCustomEvent("ShootDesktop");
                    Check(Read<bool>(pose,"busy")&&Read<bool>(pose,"cameraActive")&&!Seated(),"Third-person camera activates before entering the native station");
                    Check(golf.puttStation.shotCamera.enabled&&golf.puttStation.shotScreen.activeSelf,"Local camera and fullscreen view are enabled");
                    Vector3 cameraHeading=Vector3.ProjectOnPlane(golf.puttStation.shotCamera.transform.forward,Vector3.up).normalized;
                    Check(Vector3.Dot(cameraHeading,Read<Vector3>(pose,"shotDirection"))>.9999f,"Camera looks along the locked shot trajectory");
                    Check(Vector3.Dot(golf.puttStation.shotCamera.transform.position-cue,Read<Vector3>(pose,"shotDirection"))<0,"Camera is behind the cue, looking toward the target");
                    Check(Read<int>(game,"shotCount")==before,"Ball is not fired on button press before preparation");
                    next=EditorApplication.timeSinceStartup+.35;break;
                case 4:
                    Check(Read<bool>(pose,"entered")&&Seated(),"Desktop preparation enters the native station after the camera");
                    CaptureView();
                    Check(NocturnePuttClientSimPreview.Showing,"Editor-only station animation preview is active");
                    Check(Vector3.Distance(player.GetBonePosition(HumanBodyBones.LeftHand),player.GetBonePosition(HumanBodyBones.RightHand))<.15f,"ClientSim editor preview brings both hands together into the putting grip");
                    Check(Read<int>(game,"shotCount")==before&&Vector3.Distance(cue,golf.balls[0].position)<.005f,"Preparation holds the cue stationary");
                    Vector3 facing=cue-player.GetPosition();facing.y=0;
                    Check(Vector3.Dot(player.GetRotation()*Vector3.forward,facing.normalized)>.99f,"Avatar faces the cue ball");
                    Check(Mathf.Abs(Vector3.Dot(player.GetRotation()*Vector3.right,Read<Vector3>(pose,"shotDirection")))>.99f,"Avatar stance is aligned sideways to the locked shot");
                    Check(!player.GetClientSimPlayer().GetStationHandler().CanPlayerMove(0),"Native station immobilizes the player during preparation");
                    var desktopClub=golf.lobby.putters.First(p=>p.activeSelf).GetComponent<NocturnePutter>();
                    desktopClub.pickup.Drop();
                    Check(Read<bool>(pose,"busy")&&Read<bool>(game,"directionLocked"),"A client-side native pickup drop during station entry must not cancel the accepted shot");
                    game.SetProgramVariable("directionLocked",false);game.SetProgramVariable("aimDirection",Vector3.right);
                    game.SendCustomEvent("ShootDesktop");next=EditorApplication.timeSinceStartup+1.55;break;
                case 5:
                    Check(Read<int>(game,"shotCount")==before+1&&Vector3.Distance(cue,golf.balls[0].position)>.02f,"Exactly one real shot occurs at animation contact");
                    game.SendCustomEvent("SubmitPreparedShot");Check(Read<int>(game,"shotCount")==before+1,"Repeated contact submission cannot fire twice");
                    Check(Vector3.Dot(Read<Vector3>(game,"lastShotDirection"),Read<Vector3>(pose,"shotDirection"))>.999f,"Shot preserves the previously locked trajectory");
                    next=EditorApplication.timeSinceStartup+1;break;
                case 6:
                    Check(!Seated()&&!Read<bool>(pose,"busy")&&player.GetClientSimPlayer().GetStationHandler().CanPlayerMove(1),"Animation completion releases the station and restores movement");
                    Check(!golf.puttStation.shotCamera.enabled&&!golf.puttStation.shotScreen.activeSelf&&!Read<bool>(pose,"cameraActive"),"Completion restores the original view and disables camera rendering");
                    Check(Vector3.Distance(player.GetPosition(),originalPosition)<.025f,"Completion returns the player to the original position");
                    Check(Quaternion.Angle(player.GetRotation(),originalRotation)<.1f,"Completion returns the player to the original orientation");
                    ResetRound();next+=1;break;
                case 7:
                    var touchClub=golf.lobby.putters.First(p=>p.activeSelf).GetComponent<NocturnePutter>();var touch=touchClub.GetComponent<UdonBehaviour>();
                    touch.SendCustomEvent("ReleasePutter");touchClub.gameObject.SetActive(false);touch.SendCustomEvent("RecallIntoHand");
                    golf.mobile.GetComponent<UdonBehaviour>().SetProgramVariable("touchInput",true);break;
                case 8:
                    var recalled=golf.lobby.putters.First(p=>p.activeSelf).GetComponent<NocturnePutter>().GetComponent<UdonBehaviour>();
                    recalled.RunInputEvent("_inputGrab",new VRC.Udon.Common.UdonInputEventArgs(false,VRC.Udon.Common.HandType.RIGHT));
                    Check(Read<bool>(recalled,"scriptedHeld"),"Touch/click release before Shoot preserves the recalled putter");
                    // Exercise recovery of the reverse reference on the touch
                    // route, through actual Udon program variables and events.
                    pose.SetProgramVariable("golf",null);
                    pose.SetProgramVariable("station",null);
                    pose.SetProgramVariable("returnPoint",null);
                    foreach(string field in new[]{"shotCamera","shotScreen","shotImage","normalController","reverseController","swing"})pose.SetProgramVariable(field,null);
                    golf.puttStation.station.stationExitPlayerLocation=null;
                    Aim();originalPosition=player.GetPosition();originalRotation=player.GetRotation();golf.mobile.GetComponent<UdonBehaviour>().SendCustomEvent("_Shoot");
                    Check(pose.GetProgramVariable("golf")==game,"Touch shot restores the station controller reference before PlayPutt");
                    Check(pose.GetProgramVariable("station")==golf.puttStation.GetComponent<VRC.SDK3.Components.VRCStation>(),"Touch shot recovers the missing station reference from the local component");
                    Check(pose.GetProgramVariable("returnPoint")==golf.puttStation.transform.Find("Original_Player_Pose"),"Touch shot recovers the missing return point from the local child");
                    Check(golf.puttStation.station.stationExitPlayerLocation==golf.puttStation.transform.Find("Original_Player_Pose"),"Recovered return point is assigned to the native station exit");
                    foreach(string field in new[]{"shotCamera","shotScreen","shotImage","normalController","reverseController"})
                        Check(pose.GetProgramVariable(field)!=null,"Touch shot recovers missing presentation field: "+field);
                    Check(golf.puttStation.station.animatorController==Read<RuntimeAnimatorController>(pose,"normalController"),"Recovered humanoid controller is assigned to the native station");
                    Check(Read<bool>(pose,"cameraActive")&&Read<bool>(pose,"busy"),"Touch shoot button uses the same third-person preparation");
                    recalled.RunInputEvent("_inputGrab",new VRC.Udon.Common.UdonInputEventArgs(false,VRC.Udon.Common.HandType.RIGHT));recalled.RunEvent("_onDrop");
                    Check(Read<bool>(pose,"busy")&&Read<bool>(recalled,"scriptedHeld"),"Touch release/native drop after Shoot preserve the accepted animation");next+=2.1;break;
                case 9:
                    Check(Read<int>(game,"shotCount")==before+1&&!Seated(),"Touch shot fires once and restores control");
                    var restored=golf.lobby.putters.First(p=>p.activeSelf).GetComponent<NocturnePutter>().GetComponent<UdonBehaviour>();
                    Check(Read<bool>(restored,"scriptedHeld")&&!Read<bool>(restored,"animationHeld")&&!Read<bool>(restored,"droppedWaiting"),"Touch putter remains equipped after the animation and does not start disappearing");
                    Check(Vector3.Distance(player.GetPosition(),originalPosition)<.025f&&Quaternion.Angle(player.GetRotation(),originalRotation)<.1f,"Touch shot restores the original player position and orientation");
                    golf.mobile.GetComponent<UdonBehaviour>().SetProgramVariable("touchInput",false);ResetRound();next+=1;break;
                case 10:Pickup();break;
                case 11:
                    Aim();game.SendCustomEvent("ShootDesktop");Check(Read<bool>(pose,"busy"),"Cancellation scenario starts before station entry");
                    var cancelledClub=golf.lobby.putters.First(p=>p.activeSelf).GetComponent<UdonBehaviour>();
                    cancelledClub.RunInputEvent("_inputDrop",new VRC.Udon.Common.UdonInputEventArgs(true,VRC.Udon.Common.HandType.RIGHT));next+=.7;break;
                case 12:
                    Check(!Seated()&&!Read<bool>(pose,"busy")&&Read<int>(game,"shotCount")==before,"Cancelled preparation releases control and never fires late");
                    Check(!golf.puttStation.shotCamera.enabled&&!golf.puttStation.shotScreen.activeSelf,"Cancellation also restores the view");
                    Pickup();Aim();game.SendCustomEvent("ShootDesktop");Check(Read<bool>(pose,"busy"),"Spectator cancellation starts from an actual pending shot");golf.lobby.GetComponent<UdonBehaviour>().SendCustomEvent("WatchGame");next+=.7;break;
                case 13:
                    Check(!Seated()&&!Read<bool>(pose,"busy")&&Read<int>(game,"shotCount")==before,"Switching to spectator cancels the pending shot and releases control");
                    ResetRound();next+=1;break;
                case 14:Pickup();typeof(ClientSimPlayer).GetProperty("IsUserVR").SetValue(player.GetClientSimPlayer(),true);break;
                case 15:
                    Aim();
                    var club=golf.lobby.putters.First(p=>p.activeSelf).GetComponent<NocturnePutter>();
                    var clubProgram=club.GetComponent<UdonBehaviour>();var oldHead=club.head.localPosition;
                    try
                    {
                        club.head.position=cue;
                        clubProgram.SetProgramVariable("sampling",true);clubProgram.SetProgramVariable("armedAt",Time.time-1);
                        clubProgram.SetProgramVariable("previousTime",Time.time-.02f);
                        clubProgram.SetProgramVariable("previousHead",cue-Read<Vector3>(game,"aimDirection")*.02f);
                        clubProgram.SendCustomEvent("SampleStroke");
                    }
                    finally{club.head.localPosition=oldHead;}
                    Check(!Read<bool>(pose,"busy")&&!Seated()&&!golf.puttStation.shotCamera.enabled&&!golf.puttStation.shotScreen.activeSelf,"VR bypasses both the animation station and camera entirely");break;
                case 16:
                    Check(Read<int>(game,"shotCount")==before+1,"VR retains direct physical shot routing");
                    typeof(ClientSimPlayer).GetProperty("IsUserVR").SetValue(player.GetClientSimPlayer(),false);
                    Check(report.errors.Count==0,"No runtime errors");report.success=true;Finish();return;
            }
            phase++;
        }
        catch(Exception e){report.error=e.ToString();Finish();}
    }
    static void Pickup()
    {
        var club=golf.lobby.putters.First(p=>p.activeSelf).GetComponent<NocturnePutter>();
        if(club.pickup.IsHeld)return;
        var hand=Resources.FindObjectsOfTypeAll<ClientSimPlayerHand>().First(h=>h.gameObject.scene.IsValid()&&h.GetType().GetField("_player",Flags).GetValue(h)!=null&&h.GetType().GetField("handType",Flags).GetValue(h).ToString()=="RIGHT");
        hand.GetType().GetMethod("Pickup",Flags).Invoke(hand,new object[]{club.GetComponent<ClientSimPickupHelper>()});
    }
    static void CaptureView()
    {
        var camera=golf.puttStation.shotCamera;camera.Render();var before=RenderTexture.active;RenderTexture.active=camera.targetTexture;
        var picture=new Texture2D(camera.targetTexture.width,camera.targetTexture.height,TextureFormat.RGB24,false);
        picture.ReadPixels(new Rect(0,0,picture.width,picture.height),0,0);picture.Apply();
        File.WriteAllBytes("ArtSource/Game/putt-third-person-clientsim.png",picture.EncodeToPNG());
        RenderTexture.active=before;UnityEngine.Object.DestroyImmediate(picture);
    }
    static void Finish()
    {File.WriteAllText("ArtSource/Game/putt-station-test.json",JsonUtility.ToJson(report,true));File.Delete(Request);if(File.Exists(Running))File.Delete(Running);if(ownsPlay)EditorApplication.isPlaying=false;ownsPlay=false;}
}
