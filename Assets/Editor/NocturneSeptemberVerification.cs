using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using VRC.SDKBase;
using VRC.SDK3.ClientSim;
using VRC.Udon;

[InitializeOnLoad]
public static class NocturneSeptemberVerification
{
    const string Request="ArtSource/Game/september-test.request",Running="ArtSource/Game/september-test.running";
    static bool owns;static int phase,before;static double next,deadline;static NocturneGolfController golf;static UdonBehaviour game,match,tab;static Vector3 cue;
    [Serializable]class Report{public bool success;public string error;public List<string> checks=new List<string>();public List<string> errors=new List<string>();}
    static Report report=new Report();
    static NocturneSeptemberVerification(){owns=File.Exists(Running);deadline=EditorApplication.timeSinceStartup+150;EditorApplication.update+=Tick;Application.logMessageReceived+=(m,s,t)=>{if(owns&&(t==LogType.Error||t==LogType.Exception))report.errors.Add(m);};}
    static T Read<T>(UdonBehaviour b,string key){return (T)b.GetProgramVariable(key);}
    static void Check(bool value,string text){if(!value)throw new Exception(text);report.checks.Add(text);}
    static void Tick()
    {
        if(!File.Exists(Request)||EditorApplication.isCompiling||EditorApplication.isUpdating)return;
        try
        {
            if(!owns){if(EditorApplication.isPlayingOrWillChangePlaymode)throw new Exception("User Play session preserved");owns=true;File.WriteAllText(Running,"Owned test");EditorApplication.isPlaying=true;return;}
            if(EditorApplication.timeSinceStartup>deadline)throw new Exception("Timeout phase "+phase);
            if(!EditorApplication.isPlaying||!Utilities.IsValid(Networking.LocalPlayer)||EditorApplication.timeSinceStartup<next)return;
            next=EditorApplication.timeSinceStartup+1;
            switch(phase)
            {
                case 0:next+=3;break;
                case 1:
                    golf=UnityEngine.Object.FindObjectOfType<NocturneGolfController>();game=golf.GetComponent<UdonBehaviour>();match=golf.match.GetComponent<UdonBehaviour>();tab=golf.tablet.GetComponent<UdonBehaviour>();
                    Resources.FindObjectsOfTypeAll<ClientSimMenu>().First(m=>m.gameObject.scene.IsValid()).CloseMenu();
                    Check(!Read<bool>(tab,"vrChargeMode"),"VR charge mode defaults off");golf.lobby.GetComponent<UdonBehaviour>().SendCustomEvent("EnterGame");break;
                case 2:
                    Geometry();PhysicsChecks();AudioCheck();
                    match.SendCustomEvent("_RequestNextRack");next+=1;break;
                case 3:
                    typeof(ClientSimPlayer).GetProperty("IsUserVR").SetValue(Networking.LocalPlayer.GetClientSimPlayer(),true);
                    tab.SendCustomEvent("ToggleVRChargeMode");Check(Read<bool>(tab,"vrChargeMode"),"VR can enable charge mode");
                    foreach(var p in golf.lobby.putters)p.SetActive(false);game.SetProgramVariable("heldPutter",null);
                    Networking.LocalPlayer.TeleportTo(golf.balls[0].position+new Vector3(.5f,.02f,0),Quaternion.Euler(0,270,0));
                    game.SetProgramVariable("directionLocked",false);tab.SendCustomEvent("Toggle");break;
                case 4:
                    Pointer(true);Check(!Read<bool>(tab,"vrCharging"),"Charging without a locked trajectory is rejected");
                    golf.tablet.vrLockButton.onClick.Invoke();game.SetProgramVariable("aimDirection",Vector3.left);
                    Check(Read<bool>(game,"directionLocked"),"VR tablet locks aim without any held putter");
                    before=Read<int>(game,"shotCount");cue=golf.balls[0].position;Pointer(true);
                    Check(Read<bool>(tab,"vrCharging"),"Real tablet PointerDown begins charging");next=EditorApplication.timeSinceStartup+.7;break;
                case 5:
                    Check(Read<float>(game,"power")>.45f&&Read<int>(game,"shotCount")==before,"Holding increases power without firing");Pointer(false);break;
                case 6:
                    Check(Read<int>(game,"shotCount")==before+1&&Vector3.Distance(cue,golf.balls[0].position)>.03f,"PointerUp fires exactly one physical VR shot without putter");
                    Check(!Read<bool>(golf.puttStation.GetComponent<UdonBehaviour>(),"busy"),"VR charge bypasses flat/mobile animation");
                    tab.SendCustomEvent("ToggleVRChargeMode");typeof(ClientSimPlayer).GetProperty("IsUserVR").SetValue(Networking.LocalPlayer.GetClientSimPlayer(),false);tab.SendCustomEvent("ToggleVRChargeMode");
                    Check(!Read<bool>(tab,"vrChargeMode"),"Flat/touch cannot enable VR-only mode");
                    ClientSimMain.SpawnRemotePlayer("Queue B");ClientSimMain.SpawnRemotePlayer("Queue A");break;
                case 7:
                    Scores();Check(report.errors.Count==0,"No runtime errors");report.success=true;Finish();return;
            }
            phase++;
        }catch(Exception e){report.error=e.ToString();Finish();}
    }
    static void Pointer(bool down){var data=new PointerEventData(EventSystem.current);if(down)ExecuteEvents.Execute(golf.tablet.vrChargeButton.gameObject,data,ExecuteEvents.pointerDownHandler);else ExecuteEvents.Execute(golf.tablet.vrChargeButton.gameObject,data,ExecuteEvents.pointerUpHandler);}
    static void Geometry()
    {
        for(int i=0;i<16;i++)
        {
            var visual=golf.vr.ballVisuals[i];float extent=visual.GetComponent<MeshFilter>().sharedMesh.vertices.Max(p=>Vector3.Distance(visual.TransformPoint(p),golf.balls[i].position));
            float radius=golf.balls[i].GetComponent<SphereCollider>().radius;
            Check(Mathf.Abs(extent-radius)<.001f,"Ball "+i+": physical sphere encloses visible game ball (extent="+extent+", radius="+radius+")");
            for(int j=i+1;j<16;j++)Check(Vector3.Distance(golf.ballHomes[i].position,golf.ballHomes[j].position)>=radius*2,"Rack balls do not overlap: "+i+" / "+j);
        }
        foreach(float x in new[]{-3.81f,3.81f})
        {
            var hits=Physics.RaycastAll(new Vector3(x,golf.lobby.clothHeight+.03f,0),Vector3.down,.06f,1,QueryTriggerInteraction.Ignore);
            Check(hits.Length>0&&hits.All(h=>h.point.y<=golf.lobby.clothHeight+.0001f),"White spot at "+x+" has only flat cloth collision");
        }
        foreach(var obj in golf.lobby.putters)
        {
            var p=obj.GetComponent<NocturnePutter>();var udon=p.GetComponent<UdonBehaviour>();udon.SendCustomEvent("ReleasePutter");obj.SetActive(true);udon.SetProgramVariable("scriptedHeld",false);
            obj.transform.SetPositionAndRotation(new Vector3(0,golf.lobby.clothHeight+1.3f,0),Quaternion.identity);obj.GetComponent<Rigidbody>().position=obj.transform.position;obj.GetComponent<Rigidbody>().rotation=Quaternion.identity;
            udon.SendCustomEvent("UpdateTelescoping");float fraction=Read<float>(udon,"shaftFraction");float lowest=p.headSupportPoints.Min(v=>p.visual.TransformPoint(v+p.headBone.localPosition).y);
            Check(fraction>1f&&fraction<=2f&&Mathf.Abs(lowest-golf.lobby.clothHeight-.003f)<.001f,obj.name+": extends to cloth from rail-height grip");obj.SetActive(false);
        }
    }
    static void Stage()
    {
        match.SetProgramVariable("pocketMask",0);match.SetProgramVariable("preparingShot",false);match.SetProgramVariable("shotInProgress",true);match.SetProgramVariable("cueTailUsed",true);match.SetProgramVariable("roundOver",false);
        match.SetProgramVariable("shotStartTime",Time.time);match.SetProgramVariable("settledSince",-1f);match.SetProgramVariable("shotPockets",0);match.SetProgramVariable("offTableMask",0);match.SetProgramVariable("shooterId",Networking.LocalPlayer.playerId);match.SetProgramVariable("firstContact",1);
        match.SendCustomEvent("NotifyPutterContact");
        for(int i=0;i<16;i++){golf.ballSync[i].SetKinematic(false);golf.balls[i].velocity=Vector3.zero;golf.balls[i].angularVelocity=Vector3.zero;golf.balls[i].position=new Vector3(2+i*.12f,golf.lobby.clothHeight+golf.ballRadius,0);golf.balls[i].transform.position=golf.balls[i].position;}
        Physics.SyncTransforms();
    }
    static void Steps(int n){for(int i=0;i<n;i++){match.RunEvent("_fixedUpdate");game.RunEvent("_fixedUpdate");Physics.Simulate(Time.fixedDeltaTime);}}
    static void PhysicsChecks()
    {
        var original=Physics.simulationMode;Physics.simulationMode=SimulationMode.Script;
        try
        {
            foreach(float speed in new[]{.5f,2f,8f})foreach(float angle in new[]{-.2f,0f,.2f})
            {
                Stage();Steps(1);var ball=golf.balls[1];ball.position=new Vector3(-angle*.8f,golf.lobby.clothHeight+golf.ballRadius,2.8f);ball.transform.position=ball.position;ball.velocity=new Vector3(angle,0,1).normalized*speed;ball.WakeUp();Physics.SyncTransforms();
                // Slow approaches begin closer so normal rolling drag does not stop before the hole.
                if(speed<1){ball.position=new Vector3(-angle*.15f,golf.lobby.clothHeight+golf.ballRadius,3.2f);ball.transform.position=ball.position;Physics.SyncTransforms();}
                Steps(Mathf.CeilToInt(2f/Time.fixedDeltaTime));
                Check(ball.position.y<golf.lobby.clothHeight-.065f,"Pocket 05 accepts speed "+speed+" / angle "+angle+" position="+ball.position);
                match.RunEvent("_update");Check((Read<int>(match,"pocketMask")&2)!=0,"Pocket 05 pot is recorded by authority");
            }
            Stage();golf.balls[1].position=new Vector3(.7f,golf.lobby.clothHeight+golf.ballRadius,3.81f);golf.balls[1].velocity=Vector3.right;
            match.RunEvent("_fixedUpdate");Check(golf.balls[1].velocity.x>.9f,"A ball beside pocket 05 is not pulled into it");
            Stage();golf.balls[1].position=new Vector3(0,golf.lobby.clothHeight+.4f,3.81f);match.RunEvent("_fixedUpdate");Check(golf.balls[1].velocity.y==0,"A ball flying above pocket 05 is not captured");
        }finally{Physics.simulationMode=original;}
    }
    static void AudioCheck()
    {
        var vr=golf.vr.GetComponent<UdonBehaviour>();match.SetProgramVariable("currentPlayerId",Networking.LocalPlayer.playerId);match.SetProgramVariable("roundOver",false);vr.SetProgramVariable("seenTurn",-1);vr.RunEvent("_lateUpdate");
        Check(golf.vr.turnSound.isPlaying&&golf.vr.turnSound.spatialBlend==0&&!golf.vr.turnSound.loop,"Local turn notice plays a non-looping 2D sound");
        golf.vr.turnSound.Stop();vr.RunEvent("_lateUpdate");Check(!golf.vr.turnSound.isPlaying,"Same turn does not repeatedly play the notification");
    }
    static void Scores()
    {
        var players=new VRCPlayerApi[VRCPlayerApi.GetPlayerCount()];VRCPlayerApi.GetPlayers(players);var remote=players.Where(p=>Utilities.IsValid(p)&&!p.isLocal).ToArray();
        Check(remote.Length>=2,"Two simulated remote players available");var ids=new int[80];var playing=new bool[80];var order=new int[80];ids[0]=Networking.LocalPlayer.playerId;ids[1]=remote[0].playerId;ids[2]=remote[1].playerId;playing[0]=playing[1]=playing[2]=true;order[0]=20;order[1]=30;order[2]=10;
        match.SetProgramVariable("playerIds",ids);match.SetProgramVariable("playing",playing);match.SetProgramVariable("queueOrder",order);
        foreach(var board in golf.tablet.boards){board.GetComponent<UdonBehaviour>().SendCustomEvent("_Refresh");Check(board.names[0].text==remote[1].displayName&&board.names[1].text==Networking.LocalPlayer.displayName&&board.names[2].text==remote[0].displayName,"Scoreboard follows queue order, independent of roster slot");}
    }
    static void Finish(){File.WriteAllText("ArtSource/Game/september-test.json",JsonUtility.ToJson(report,true));File.Delete(Request);File.Delete(Running);if(owns)EditorApplication.isPlaying=false;owns=false;}
}
