using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;
using VRC.SDK3.ClientSim;
using VRC.Udon;
using VRC.Udon.Common;

[InitializeOnLoad]
public static class NocturneTabletVerification
{
    const string Request="ArtSource/Game/tablet-test.request",Running="ArtSource/Game/tablet-test.running";
    const BindingFlags Flags=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance;
    static bool owns;static int phase,before,originalTurn;static double next,deadline;static float dropTime;
    static NocturneTablet tablet;static NocturneGolfController golf;static NocturnePutter club;
    static UdonBehaviour tab,game,match,putter;static VRCPlayerApi player;static Vector3 cue;
    [Serializable]class Report{public bool success;public string error;public string scope="ClientSim Udon VM: actual keyboard action handlers, simulated VR tracking and touch. Physical key presses, actual headset/phone and multiplayer still require device testing.";public List<string> checks=new List<string>();public List<string> errors=new List<string>();}
    static Report report=new Report();
    static NocturneTabletVerification(){owns=File.Exists(Running);deadline=EditorApplication.timeSinceStartup+160;EditorApplication.update+=Tick;Application.logMessageReceived+=(s,st,t)=>{if(owns&&(t==LogType.Error||t==LogType.Exception))report.errors.Add(s);};}
    static T Read<T>(UdonBehaviour b,string field){return (T)b.GetProgramVariable(field);}
    static void Check(bool ok,string description){if(!ok)throw new Exception(description);report.checks.Add(description);}
    static void Pickup()
    {
        var hand=Resources.FindObjectsOfTypeAll<ClientSimPlayerHand>().First(h=>h.gameObject.scene.IsValid()&&h.GetType().GetField("_player",Flags).GetValue(h)!=null&&h.GetType().GetField("handType",Flags).GetValue(h).ToString()=="RIGHT");
        hand.GetType().GetMethod("Pickup",Flags).Invoke(hand,new object[]{club.GetComponent<ClientSimPickupHelper>()});
    }
    static void VR(bool active){typeof(ClientSimPlayer).GetProperty("IsUserVR").SetValue(player.GetClientSimPlayer(),active);}
    static void Gesture(bool behind,HandType hand)
    {
        var tracking=player.GetClientSimPlayer().GetTrackingProvider();
        var head=tracking.GetTrackingTransform(VRCPlayerApi.TrackingDataType.Head);
        var palm=tracking.GetTrackingTransform(hand==HandType.LEFT?VRCPlayerApi.TrackingDataType.LeftHand:VRCPlayerApi.TrackingDataType.RightHand);
        var pos=palm.position;var rot=palm.rotation;
        float scale=Mathf.Clamp(player.GetAvatarEyeHeightAsMeters()/1.6f,.4f,3f);
        try{palm.position=head.position+head.rotation*new Vector3(0,0,behind?-.2f:.25f)*scale;UdonManager.Instance.RunInputAction(UdonManager.UDON_INPUT_USE,new UdonInputEventArgs(true,hand));}
        finally{palm.SetPositionAndRotation(pos,rot);}
    }
    static void Tick()
    {
        if(!File.Exists(Request)||EditorApplication.isCompiling||EditorApplication.isUpdating)return;
        try
        {
            if(!owns){if(EditorApplication.isPlayingOrWillChangePlaymode)throw new Exception("Existing Play session left untouched");owns=true;File.WriteAllText(Running,"Owned tablet verification");deadline=EditorApplication.timeSinceStartup+160;EditorApplication.isPlaying=true;return;}
            if(EditorApplication.timeSinceStartup>deadline)throw new Exception("Timeout phase "+phase);
            if(!EditorApplication.isPlaying||!Utilities.IsValid(Networking.LocalPlayer)||EditorApplication.timeSinceStartup<next)return;
            player=Networking.LocalPlayer;next=EditorApplication.timeSinceStartup+1;
            switch(phase)
            {
                case 0:next+=3;break;
                case 1:
                    tablet=UnityEngine.Object.FindObjectOfType<NocturneTablet>();golf=tablet.golf;tab=tablet.GetComponent<UdonBehaviour>();game=golf.GetComponent<UdonBehaviour>();match=golf.match.GetComponent<UdonBehaviour>();
                    Resources.FindObjectsOfTypeAll<ClientSimMenu>().First(m=>m.gameObject.scene.IsValid()).CloseMenu();
                    golf.lobby.GetComponent<UdonBehaviour>().SendCustomEvent("EnterGame");next+=1;break;
                case 2:
                    club=golf.lobby.putters.First(p=>p.activeSelf).GetComponent<NocturnePutter>();putter=club.GetComponent<UdonBehaviour>();Pickup();
                    before=Read<int>(match,"gameNumber");tab.SendCustomEvent("KeyboardNewGame");
                    Check(Read<int>(match,"gameNumber")==before,"Keyboard actions are inactive while tablet is closed");
                    tab.SendCustomEvent("KeyboardToggle");
                    Check(Read<bool>(tab,"isOpen")&&tablet.panelRoot.activeInHierarchy,"T handler opens tablet without using the mouse");break;
                case 3:
                    Check(!Read<bool>(golf.mobile.GetComponent<UdonBehaviour>(),"hudVisible"),"Shot HUD hides while tablet is open");
                    Check(tablet.boards.All(b=>b.GetComponentsInChildren<Button>(true).Count(x=>x.gameObject.activeInHierarchy)==2&&b.GetComponentsInChildren<Button>(true).Where(x=>x.gameObject.activeInHierarchy).All(x=>x.name=="Previous_Page"||x.name=="Next_Page")),"Both scoreboards retain only their two pagination buttons");
                    Check(!tablet.panelRoot.transform.Find("Previous").gameObject.activeSelf&&!tablet.panelRoot.transform.Find("Next").gameObject.activeSelf,"Pagination buttons are absent from tablet");
                    Check(tablet.launcher.GetComponentInChildren<TMPro.TextMeshProUGUI>().text.Contains("[T]"),"Desktop launcher advertises the T shortcut");
                    tab.SendCustomEvent("KeyboardPlacement");break;
                case 4:
                    Check(Read<int>(match,"cuePlacementMode")>0&&tablet.placementPanel.activeInHierarchy,"Tablet reveals cue placement controls for the active player");
                    ScreenCapture.CaptureScreenshot("ArtSource/Game/tablet-preview.png");
                    cue=golf.balls[0].position;for(int i=0;i<8;i++)tab.SendCustomEvent("KeyboardRight");break;
                case 5:
                    Check(Vector3.Distance(cue,golf.balls[0].position)>.05f,"Right-arrow handler moves the actual cue Rigidbody");
                    tab.SendCustomEvent("KeyboardConfirm");break;
                case 6:
                    Check(Read<int>(match,"cuePlacementMode")==0,"Tablet confirmation completes cue placement");
                    tab.SendCustomEvent("KeyboardDrop");dropTime=Time.time;break;
                case 7:
                    Check(club.gameObject.activeSelf&&!club.pickup.IsHeld&&Read<bool>(putter,"droppedWaiting"),"Dropped putter stays visible during its five second delay");
                    tab.SendCustomEvent("KeyboardRecall");Check(!Read<bool>(putter,"scriptedHeld"),"Keyboard recall cannot bypass the disappearance delay");
                    Pickup();next+=5;break;
                case 8:
                    Check(club.gameObject.activeSelf&&club.pickup.IsHeld,"Picking the putter up again cancels its disappearance");
                    tab.SendCustomEvent("KeyboardDrop");dropTime=Time.time;
                    Check(!club.pickup.IsHeld&&Read<bool>(putter,"droppedWaiting"),"Keyboard drop starts the disappearance timer");
                    next=EditorApplication.timeSinceStartup+4;break;
                case 9:
                    Check(club.gameObject.activeSelf&&Time.time-dropTime<5,"Putter is still present before five seconds");next+=1.3;break;
                case 10:
                    if(Time.time-dropTime<5.2f){next=EditorApplication.timeSinceStartup+.3;return;}
                    Check(!club.gameObject.activeSelf&&Time.time-dropTime>=5,"Putter disappears after five seconds");
                    tab.SendCustomEvent("KeyboardRecall");
                    Check(club.gameObject.activeSelf&&Read<bool>(putter,"scriptedHeld"),"Recall button equips the selected putter immediately");
                    Check(!Read<bool>(tab,"isOpen"),"Recall closes tablet for gameplay");break;
                case 11:
                    game.SendCustomEvent("ToggleDirectionLock");Check(Read<bool>(game,"directionLocked"),"Recalled putter is recognized by gameplay and can lock aim");
                    game.SetProgramVariable("aimDirection",Vector3.left);before=Read<int>(game,"shotCount");game.SendCustomEvent("ShootDesktop");next+=3;break;
                case 12:
                    Check(Read<int>(game,"shotCount")==before+1,"Directly equipped putter can perform the complete animated shot");
                    UdonManager.Instance.RunInputAction(UdonManager.UDON_INPUT_DROP,new UdonInputEventArgs(true,HandType.RIGHT));
                    Check(!Read<bool>(putter,"scriptedHeld")&&Read<bool>(putter,"droppedWaiting"),"Native Drop input releases the directly equipped putter");
                    VR(true);putter.SendCustomEvent("ConfigureGrip");
                    Check(club.pickup.orientation==VRC_Pickup.PickupOrientation.Any&&club.pickup.ExactGrip==null,"VR grip is free with no ExactGrip alignment");
                    Check(club.pickup.AutoHold==VRC_Pickup.AutoHoldMode.No,"VR release follows the grip release rather than auto-hold");break;
                case 13:
                    tab.SendCustomEvent("KeyboardToggle");Check(!Read<bool>(tab,"isOpen"),"Desktop keyboard cannot toggle the tablet in VR");
                    Gesture(false,HandType.RIGHT);Check(!Read<bool>(tab,"isOpen"),"Trigger in front of the head does not open tablet");
                    Gesture(true,HandType.LEFT);Check(Read<bool>(tab,"isOpen")&&tablet.panelRoot.transform.parent==tablet.worldCanvas.transform,"Trigger behind the head opens the VR tablet");break;
                case 14:
                    Gesture(true,HandType.RIGHT);Check(!Read<bool>(tab,"isOpen"),"Opposite-hand trigger behind the head closes the VR tablet");
                    VR(false);putter.SendCustomEvent("ConfigureGrip");Check(club.pickup.orientation==VRC_Pickup.PickupOrientation.Grip&&club.pickup.ExactGrip==club.grip,"Flat pickup keeps its previous grip alignment");
                    golf.mobile.GetComponent<UdonBehaviour>().SetProgramVariable("touchInput",true);next+=1;break;
                case 15:
                    tab.SendCustomEvent("KeyboardToggle");Check(!Read<bool>(tab,"isOpen"),"Desktop keyboard cannot toggle the tablet in touch mode");
                    tablet.launcher.GetComponent<Button>().onClick.Invoke();
                    Check(Read<bool>(tab,"isOpen")&&tablet.panelRoot.transform.parent==tablet.flatCanvas.transform,"Touch uses the same tablet commands on the screen canvas");
                    originalTurn=Read<int>(match,"currentPlayerId");match.SetProgramVariable("currentPlayerId",-1);tab.SendCustomEvent("BeginPlacement");next+=1;break;
                case 16:
                    Check(Read<int>(match,"cuePlacementMode")==0,"Tablet cannot reposition the cue outside the player's turn");
                    golf.mobile.GetComponent<UdonBehaviour>().SetProgramVariable("touchInput",false);match.SetProgramVariable("currentPlayerId",originalTurn);break;
                case 17:
                    before=Read<int>(match,"gameNumber");tablet.flatCanvas.enabled=false;tab.SendCustomEvent("KeyboardNewGame");
                    Check(Read<int>(match,"gameNumber")==before,"Hidden canvas prevents keyboard commands when client menus suppress UI");
                    tablet.flatCanvas.enabled=true;tab.SendCustomEvent("KeyboardNewGame");break;
                case 18:
                    Check(Read<int>(match,"gameNumber")==before+1&&!Read<bool>(match,"shotInProgress"),"Keyboard new game reaches authoritative match reset");
                    tab.SendCustomEvent("KeyboardPlacement");break;
                case 19:
                    Check(Read<int>(match,"cuePlacementMode")>0,"Keyboard placement can start after resetting the game");
                    float initial=tablet.placementSlider.value;tab.SendCustomEvent("KeyboardLeft");Check(tablet.placementSlider.value<initial,"Left-arrow handler moves placement in the opposite direction");
                    tab.SendCustomEvent("KeyboardCancel");break;
                case 20:
                    Check(Read<int>(match,"cuePlacementMode")==0,"Backspace handler exits cue placement");
                    tab.SendCustomEvent("KeyboardNextTurn");break;
                case 21:
                    Check(Read<string>(match,"roundStatus").Contains("Tour attribué par le master"),"Master shortcut reaches the authoritative next-turn action");
                    // Exercise real pagination with multiple valid entries, restoring arrays in the same frame.
                    int[] ids=Read<int[]>(match,"playerIds");bool[] playing=Read<bool[]>(match,"playing");
                    int[] oldIds=(int[])ids.Clone();bool[] oldPlaying=(bool[])playing.Clone();
                    for(int i=0;i<ids.Length;i++){ids[i]=player.playerId;playing[i]=true;}
                    foreach(var board in tablet.boards)board.GetComponent<UdonBehaviour>().SetProgramVariable("page",0);
                    tab.SendCustomEvent("KeyboardNextPage");Check(tablet.boards.All(b=>Read<int>(b.GetComponent<UdonBehaviour>(),"page")==1),"Page Down advances both scoreboards");
                    tab.SendCustomEvent("KeyboardPreviousPage");Check(tablet.boards.All(b=>Read<int>(b.GetComponent<UdonBehaviour>(),"page")==0),"Page Up returns both scoreboards to their previous page");
                    foreach(var board in tablet.boards)
                    {
                        board.GetComponentsInChildren<Button>(true).First(b=>b.name=="Next_Page").onClick.Invoke();
                        Check(Read<int>(board.GetComponent<UdonBehaviour>(),"page")==1,board.name+": visible Next button still works");
                        board.GetComponentsInChildren<Button>(true).First(b=>b.name=="Previous_Page").onClick.Invoke();
                        Check(Read<int>(board.GetComponent<UdonBehaviour>(),"page")==0,board.name+": visible Previous button still works");
                    }
                    match.SetProgramVariable("playerIds",oldIds);match.SetProgramVariable("playing",oldPlaying);
                    tab.SendCustomEvent("KeyboardToggle");Check(!Read<bool>(tab,"isOpen"),"T handler closes tablet again");
                    Check(report.errors.Count==0,"No runtime errors");report.success=true;Finish();return;
            }
            phase++;
        }
        catch(Exception e){report.error=e.ToString();Finish();}
    }
    static void Finish(){File.WriteAllText("ArtSource/Game/tablet-test.json",JsonUtility.ToJson(report,true));File.Delete(Request);File.Delete(Running);if(owns)EditorApplication.isPlaying=false;owns=false;}
}
