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

[InitializeOnLoad]
public static class NocturneTurnPutterVerification
{
    const string Request="ArtSource/Game/turn-putter-test.request",Running="ArtSource/Game/turn-putter-test.running";
    static bool owns;static int phase;static double next,deadline;
    static NocturneGolfController golf;static NocturnePutter club;static UdonBehaviour lobby,match,putter;static Vector3 drop;
    [Serializable]class Report{public bool success;public string error;public List<string> checks=new List<string>();public List<string> errors=new List<string>();}
    static Report report=new Report();
    static NocturneTurnPutterVerification(){owns=File.Exists(Running);deadline=EditorApplication.timeSinceStartup+90;EditorApplication.update+=Tick;Application.logMessageReceived+=(s,t,k)=>{if(owns&&(k==LogType.Error||k==LogType.Exception))report.errors.Add(s);};}
    static void Check(bool ok,string text){if(!ok)throw new Exception(text);report.checks.Add(text);}
    static bool Held(){return (bool)putter.GetProgramVariable("scriptedHeld")||club.pickup.IsHeld;}
    static void Recall(){lobby.SendCustomEvent("RecallOnLocalTurn");}
    static void Tick()
    {
        if(!File.Exists(Request)||EditorApplication.isCompiling||EditorApplication.isUpdating)return;
        try
        {
            if(!owns){if(EditorApplication.isPlayingOrWillChangePlaymode)throw new Exception("User Play untouched");owns=true;File.WriteAllText(Running,"Owned test");EditorApplication.isPlaying=true;return;}
            if(EditorApplication.timeSinceStartup>deadline)throw new Exception("Timeout "+phase);
            if(!EditorApplication.isPlaying||!Utilities.IsValid(Networking.LocalPlayer)||EditorApplication.timeSinceStartup<next)return;
            next=EditorApplication.timeSinceStartup+1;
            switch(phase)
            {
                case 0:next+=3;break;
                case 1:
                    golf=UnityEngine.Object.FindObjectOfType<NocturneGolfController>();lobby=golf.lobby.GetComponent<UdonBehaviour>();match=golf.match.GetComponent<UdonBehaviour>();
                    Resources.FindObjectsOfTypeAll<ClientSimMenu>().First(m=>m.gameObject.scene.IsValid()).CloseMenu();
                    lobby.SendCustomEvent("EnterGame");break;
                case 2:
                    club=golf.lobby.putters[(int)lobby.GetProgramVariable("selectedIndex")].GetComponent<NocturnePutter>();putter=club.GetComponent<UdonBehaviour>();
                    Check(Held(),"First local turn automatically equips selected putter");
                    foreach(var root in golf.lobby.putters)Check(root.GetComponent<Rigidbody>().isKinematic&&!root.GetComponent<Rigidbody>().useGravity&&root.GetComponentsInChildren<Collider>(true).All(c=>c.isTrigger),root.name+": no dynamic physics or solid collision");
                    putter.SendCustomEvent("ReleasePutter");drop=club.transform.position;Recall();Check(!Held(),"Dropping during same turn does not immediately recall it");break;
                case 3:
                    Check(Vector3.Distance(drop,club.transform.position)<.002f,"Released putter stays fixed without gravity");
                    match.SetProgramVariable("currentPlayerId",0);Recall();match.SetProgramVariable("currentPlayerId",Networking.LocalPlayer.playerId);Recall();
                    Check(Held(),"New turn recalls an active dropped putter before timeout");putter.SendCustomEvent("ReleasePutter");
                    const BindingFlags flags=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance;
                    var hand=Resources.FindObjectsOfTypeAll<ClientSimPlayerHand>().First(h=>h.gameObject.scene.IsValid()&&h.GetType().GetField("_player",flags).GetValue(h)!=null&&h.GetType().GetField("handType",flags).GetValue(h).ToString()=="RIGHT");
                    hand.GetType().GetMethod("Pickup",flags).Invoke(hand,new object[]{club.GetComponent<ClientSimPickupHelper>()});
                    Check(club.pickup.IsHeld&&club.GetComponent<Rigidbody>().isKinematic,"Native grab still works with physics disabled");club.pickup.Drop();next+=5;break;
                case 4:
                    Check(!club.gameObject.activeSelf,"Five-second disappearance remains functional");
                    match.SetProgramVariable("shotInProgress",true);Recall();Check(!club.gameObject.activeSelf,"No automatic recall during a moving shot");
                    match.SetProgramVariable("shotInProgress",false);Recall();Check(Held(),"Next playable shot restores a disappeared putter");
                    putter.SendCustomEvent("ReleasePutter");match.SetProgramVariable("roundOver",true);Recall();Check(!Held(),"No automatic recall after game over");
                    match.SetProgramVariable("roundOver",false);lobby.SetProgramVariable("spectating",true);Recall();Check(!Held(),"Spectators never receive turn equipment");
                    Check(report.errors.Count==0,"No runtime errors");report.success=true;Finish();return;
            }
            phase++;
        }catch(Exception e){report.error=e.ToString();Finish();}
    }
    static void Finish(){File.WriteAllText("ArtSource/Game/turn-putter-test.json",JsonUtility.ToJson(report,true));File.Delete(Request);File.Delete(Running);if(owns)EditorApplication.isPlaying=false;owns=false;}
}
