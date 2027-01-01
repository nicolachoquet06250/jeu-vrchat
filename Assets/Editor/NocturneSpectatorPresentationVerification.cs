using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using VRC.SDKBase;
using VRC.SDK3.ClientSim;
using VRC.Udon;

[InitializeOnLoad]
public static class NocturneSpectatorPresentationVerification
{
    const string Request="ArtSource/Game/spectator-presentation-test.request",Running="ArtSource/Game/spectator-presentation-test.running";
    static bool ownsPlay;static int phase;static double next,deadline;
    static NocturneGolfController golf;static UdonBehaviour lobby;
    static Material[][] materials;static Vector3[] scales,positions;
    [Serializable] class Report{public bool success;public string error;public string scope="ClientSim Udon and local UI pointer-click events, actual renderer/collider bounds, mode transitions and rack reset; not a multi-client or hardware test.";public List<string> checks=new List<string>();public List<string> errors=new List<string>();}
    static Report report=new Report();
    static NocturneSpectatorPresentationVerification()
    {
        ownsPlay=File.Exists(Running);deadline=EditorApplication.timeSinceStartup+100;EditorApplication.update+=Tick;
        Application.logMessageReceived+=(text,stack,type)=>{if(ownsPlay&&File.Exists(Request)&&(type==LogType.Error||type==LogType.Exception))report.errors.Add(text);};
    }
    static void Check(bool ok,string message){if(!ok)throw new Exception(message);report.checks.Add(message);}
    static void Tick()
    {
        if(!File.Exists(Request)||EditorApplication.isCompiling||EditorApplication.isUpdating)return;
        try
        {
            if(!ownsPlay)
            {
                if(EditorApplication.isPlayingOrWillChangePlaymode)throw new Exception("Existing Play session left untouched");
                if(UnityEngine.SceneManagement.SceneManager.GetActiveScene().path!=NocturneGameBuilder.ScenePath)throw new Exception("Unexpected scene");
                ownsPlay=true;File.WriteAllText(Running,"Owned temporary spectator test");deadline=EditorApplication.timeSinceStartup+100;EditorApplication.isPlaying=true;return;
            }
            if(EditorApplication.timeSinceStartup>deadline)throw new TimeoutException("Phase "+phase);
            if(!EditorApplication.isPlaying||!Utilities.IsValid(Networking.LocalPlayer)||EditorApplication.timeSinceStartup<next)return;
            next=EditorApplication.timeSinceStartup+1;
            switch(phase)
            {
                case 0:next+=3;break;
                case 1:
                    golf=UnityEngine.Object.FindObjectOfType<NocturneGolfController>();lobby=golf.lobby.GetComponent<UdonBehaviour>();
                    Resources.FindObjectsOfTypeAll<ClientSimMenu>().First(m=>m.gameObject.scene.IsValid()).CloseMenu();
                    materials=golf.vr.ballVisuals.Select(v=>v.GetComponent<Renderer>().sharedMaterials).ToArray();
                    scales=golf.balls.Select(b=>b.transform.localScale).ToArray();
                    Check(golf.lobby.welcomeButtons.Length==5&&golf.lobby.welcomeButtons.All(b=>b.IsInteractable()),"All five welcome buttons enabled initially");
                    lobby.SendCustomEvent("EnterGame");next+=2;break;
                case 2:
                    CheckBalls(false);CheckRack();
                    positions=golf.balls.Select(b=>b.position).ToArray();
                    lobby.SendCustomEvent("WatchGame");next+=1;break;
                case 3:
                    CheckBalls(true);CheckRack();
                    Check(!golf.lobby.changePutterUI.activeSelf,"Change-putter UI hidden for spectator");
                    var canvas=golf.lobby.welcomeButtons[0].GetComponentInParent<Canvas>();
                    Check(canvas.gameObject.activeInHierarchy&&canvas.enabled,"Welcome canvas remains visible");
                    int selected=(int)lobby.GetProgramVariable("selectedIndex");
                    foreach(var button in golf.lobby.welcomeButtons)
                    {
                        Check(!button.IsInteractable(),button.name+" disabled in spectator mode");
                        ExecuteEvents.Execute(button.gameObject,new PointerEventData(EventSystem.current){button=PointerEventData.InputButton.Left},ExecuteEvents.pointerClickHandler);
                    }
                    Check((bool)lobby.GetProgramVariable("spectating")&&(int)lobby.GetProgramVariable("selectedIndex")==selected,"Pointer clicks on disabled welcome buttons cannot change mode or putter");
                    for(int i=0;i<16;i++)Check(Vector3.Distance(golf.balls[i].position,positions[i])<.004f,"Spectator view does not move physical ball "+i);
                    var join=UnityEngine.Object.FindObjectsOfType<Button>().First(b=>b.name.StartsWith("Spectator_EnterGame"));
                    Check(join.IsInteractable(),"Spectator join command remains available");
                    ExecuteEvents.Execute(join.gameObject,new PointerEventData(EventSystem.current){button=PointerEventData.InputButton.Left},ExecuteEvents.pointerClickHandler);next+=2;break;
                case 4:
                    Check((bool)lobby.GetProgramVariable("inGame")&&!(bool)lobby.GetProgramVariable("spectating"),"Dedicated spectator button rejoins game");
                    CheckRestored();CheckBalls(false);
                    // Native ball rolling must not make the enlarged visual orbit its body.
                    golf.balls[5].interpolation=RigidbodyInterpolation.None;
                    golf.balls[5].rotation=Quaternion.Euler(53,71,29);golf.balls[5].transform.rotation=golf.balls[5].rotation;
                    lobby.SendCustomEvent("WatchGame");break;
                case 5:
                    CheckBalls(true);
                    golf.match.GetComponent<UdonBehaviour>().SetProgramVariable("shotInProgress",true);
                    golf.match.GetComponent<UdonBehaviour>().SetProgramVariable("shotStartTime",Time.time);
                    next=EditorApplication.timeSinceStartup+.35;
                    break;
                case 6:
                    CheckBalls(true,false);
                    golf.match.GetComponent<UdonBehaviour>().SetProgramVariable("shotInProgress",false);
                    lobby.SendCustomEvent("ReturnToLobby");break;
                case 7:
                    CheckRestored();CheckBalls(false);
                    Check(!(bool)lobby.GetProgramVariable("spectating")&&!(bool)lobby.GetProgramVariable("inGame"),"Return to lobby clears spectator mode");
                    // Exercise the real new-game request and its serialized recovery homes.
                    lobby.SendCustomEvent("EnterGame");next+=1;break;
                case 8:golf.match.GetComponent<UdonBehaviour>().SendCustomEvent("_RequestNextRack");next+=1;break;
                case 9:
                    CheckRack();for(int i=1;i<16;i++)Check(Vector3.Distance(golf.balls[i].position,golf.ballHomes[i].position)<.01f,"New game uses spaced home "+i);
                    Check(report.errors.Count==0,"No runtime errors");report.success=true;Finish();return;
            }
            phase++;
        }
        catch(Exception e){report.error=e.ToString();Finish();}
    }
    static void CheckRestored()
    {
        Check(golf.lobby.changePutterUI.activeSelf,"Change-putter UI restored after spectator mode");
        Check(golf.lobby.welcomeButtons.All(b=>b.IsInteractable()),"All welcome buttons restored after spectator mode");
    }
    static void CheckBalls(bool spectator,bool racked=true)
    {
        float diameter=spectator?.3429f:.0854f;
        Vector3 center=Vector3.zero;
        float nearest=float.MaxValue;
        for(int i=1;i<16;i++)
        {
            center+=golf.ballHomes[i].position;
            for(int j=i+1;j<16;j++)nearest=Mathf.Min(nearest,Vector3.Distance(golf.ballHomes[i].position,golf.ballHomes[j].position));
        }
        center/=15;
        for(int i=0;i<16;i++)
        {
            var v=golf.vr.ballVisuals[i];var renderer=v.GetComponent<Renderer>();var ball=golf.balls[i];var collider=ball.GetComponent<SphereCollider>();
            float actual=v.GetComponent<MeshFilter>().sharedMesh.bounds.size.x*Mathf.Abs(v.lossyScale.x);
            Check(Mathf.Abs(actual-diameter)<.0002f,(spectator?"Spectator":"Game/lobby")+" visual diameter correct: "+i);
            Check(Mathf.Abs(collider.radius-.02135f)<.00001f&&ball.transform.localScale==scales[i],"Physical sphere unchanged: "+i);
            Vector3 expected=ball.position+Vector3.up*(diameter*.5f-.02135f);
            if(spectator&&racked&&i>0)
            {
                Vector3 offset=(golf.ballHomes[i].position-center)*(.36f/nearest-1f);offset.y=0;expected+=offset;
            }
            Check(Vector3.Distance(renderer.bounds.center,expected)<.004f,"Visual centered and resting on cloth: "+i);
            Check(renderer.sharedMaterials.SequenceEqual(materials[i]),"Original textures retained: "+i);
        }
    }
    static void CheckRack()
    {
        float min=float.MaxValue;
        for(int i=1;i<16;i++)for(int j=i+1;j<16;j++)min=Mathf.Min(min,Vector3.Distance(golf.balls[i].position,golf.balls[j].position));
        Check(min>=.0899f&&min<.0902f,"Compact physical rack: 90 mm centers and 4.6 mm between gameplay visual surfaces (spacing="+min+")");
        if((bool)lobby.GetProgramVariable("spectating"))
        {
            float visualMin=float.MaxValue;
            for(int i=1;i<16;i++)for(int j=i+1;j<16;j++)
                visualMin=Mathf.Min(visualMin,Vector3.Distance(golf.vr.ballVisuals[i].GetComponent<Renderer>().bounds.center,golf.vr.ballVisuals[j].GetComponent<Renderer>().bounds.center));
            Check(visualMin>=.359f,"Spectator resting rack stays visually separated without moving colliders");
        }
    }
    static void Finish()
    {
        File.WriteAllText("ArtSource/Game/spectator-presentation-test.json",JsonUtility.ToJson(report,true));File.Delete(Request);if(File.Exists(Running))File.Delete(Running);
        if(ownsPlay)EditorApplication.isPlaying=false;ownsPlay=false;
    }
}
