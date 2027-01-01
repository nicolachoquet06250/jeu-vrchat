using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using VRC.SDKBase;
using VRC.SDK3.ClientSim;
using VRC.Udon;

// Opt-in investigation of the real buttons, native ray filters and persistent
// click events in ClientSim. Temporary Play session only; no scene save.
[InitializeOnLoad]
public static class NocturneBoardClickVerification
{
    const string Request="ArtSource/Game/board-click-test.request", Running="ArtSource/Game/board-click-test.running";
    const BindingFlags Flags=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
    static bool ownsPlay;
    static int phase, index;
    static double next, deadline;
    static NocturneGolfController golf;
    static UdonBehaviour match;
    static Button[] buttons;
    static int beforeGame;
    [Serializable] class Report { public bool success; public string error; public List<string> observations=new List<string>(); }
    static Report report=new Report();
    static NocturneBoardClickVerification()
    {
        ownsPlay=File.Exists(Running); deadline=EditorApplication.timeSinceStartup+120;
        EditorApplication.update+=Tick;
    }
    static object Field(object o,string name) { return o.GetType().GetField(name,Flags).GetValue(o); }
    static T Value<T>(string key) { return (T)match.GetProgramVariable(key); }
    static void Tick()
    {
        if(!File.Exists(Request)||EditorApplication.isCompiling||EditorApplication.isUpdating) return;
        try
        {
            if(!ownsPlay)
            {
                if(EditorApplication.isPlayingOrWillChangePlaymode) throw new Exception("Existing Play session left untouched");
                ownsPlay=true; File.WriteAllText(Running,"Temporary button verification"); EditorApplication.isPlaying=true; return;
            }
            if(EditorApplication.timeSinceStartup>deadline) throw new TimeoutException("Board click phase "+phase);
            if(!EditorApplication.isPlaying||!Utilities.IsValid(Networking.LocalPlayer)||EditorApplication.timeSinceStartup<next) return;
            if(phase==0) { phase++; next=EditorApplication.timeSinceStartup+4; return; }
            if(phase==1)
            {
                golf=UnityEngine.Object.FindObjectOfType<NocturneGolfController>(); match=golf.match.GetComponent<UdonBehaviour>();
                var menu=Resources.FindObjectsOfTypeAll<ClientSimMenu>().First(m=>m.gameObject.scene.IsValid());
                menu.CloseMenu();
                golf.lobby.GetComponent<UdonBehaviour>().SendCustomEvent("EnterGame");
                buttons=UnityEngine.Object.FindObjectsOfType<NocturneScoreboard>().SelectMany(b=>new[]{b.newGameButton,golf.vr.recoverButtons.First(r=>r.transform.IsChildOf(b.transform))}).ToArray();
                phase++; next=EditorApplication.timeSinceStartup+3; return;
            }
            if(phase==2)
            {
                if(index>=buttons.Length) { report.success=true; Finish(); return; }
                beforeGame=Value<int>("gameNumber");
                report.observations.Add("BEFORE click: game="+Value<int>("gameNumber")+" placement="+Value<int>("cuePlacementMode")+" ownTurn="+(Value<int>("currentPlayerId")==Networking.LocalPlayer.playerId));
                Diagnose(buttons[index]);
                phase++; next=EditorApplication.timeSinceStartup+1; return;
            }
            report.observations.Add("AFTER click: game="+Value<int>("gameNumber")+" placement="+Value<int>("cuePlacementMode"));
            if(buttons[index].name=="Next_Rack" && Value<int>("gameNumber")!=beforeGame+1) throw new Exception("Native click failed to start a new game");
            if(buttons[index].name=="Reposition_Cue" && Value<int>("cuePlacementMode")!=1) throw new Exception("Native click failed to begin cue placement");
            var board=buttons[index].GetComponentInParent<NocturneScoreboard>();
            NocturneScoreboardLayoutUpdate.Validate(board);
            report.observations.Add("PASS: all footer controls remain separate and inside "+board.name+" after runtime refresh");
            NocturneScoreboardLayoutUpdate.Preview(board,buttons[index].name=="Next_Rack"?"runtime_normal":"runtime_placement");
            index++; phase=2;
        }
        catch(Exception e) { report.error=e.ToString(); Finish(); }
    }
    sealed class ProbeRay:IClientSimRayProvider { public Ray ray; public Ray GetRay(){return ray;} }
    static void Diagnose(Button button)
    {
        var module=Resources.FindObjectsOfTypeAll<ClientSimInputModule>().First(m=>m.gameObject.scene.IsValid());
        var input=Field(module,"_baseInput"); var camera=(Camera)Field(input,"_playerCamera");
        var playerRay=Resources.FindObjectsOfTypeAll<ClientSimPlayerRaycaster>().First(m=>m.gameObject.scene.IsValid());
        var canvas=button.GetComponentInParent<Canvas>(); var shape=button.GetComponentInParent<VRC_UiShape>();
        var rect=button.GetComponent<RectTransform>(); var center=rect.TransformPoint(rect.rect.center);
        report.observations.Add("BUTTON "+canvas.name+"/"+button.name+" active="+button.gameObject.activeInHierarchy+" interactable="+button.IsInteractable()+" shape="+(shape==null?"NONE":shape.name)+" canvas="+canvas.renderMode+" position="+center.ToString("F3"));
        for(int i=0;i<button.onClick.GetPersistentEventCount();i++)
        {
            var so=new SerializedObject(button); var call=so.FindProperty("m_OnClick.m_PersistentCalls.m_Calls").GetArrayElementAtIndex(i);
            report.observations.Add("LISTENER "+button.onClick.GetPersistentTarget(i)+" / "+button.onClick.GetPersistentMethodName(i)+" / "+call.FindPropertyRelative("m_Arguments.m_StringArgument").stringValue+" / "+button.onClick.GetPersistentListenerState(i));
        }
        foreach(var collider in shape.GetComponents<Collider>()) report.observations.Add("COLLIDER "+collider.GetType().Name+" enabled="+collider.enabled+" trigger="+collider.isTrigger+" layer="+collider.gameObject.layer+" bounds="+collider.bounds.ToString("F3")+" centerDistance="+Vector3.Distance(collider.ClosestPoint(center),center));
        Vector3 oldPosition=camera.transform.position; Quaternion oldRotation=camera.transform.rotation;
        try
        {
            foreach(float distance in new[]{1f,3f})
            {
                camera.transform.SetPositionAndRotation(center-canvas.transform.forward*distance,canvas.transform.rotation);
                Canvas.ForceUpdateCanvases(); Physics.SyncTransforms();
                var point=RectTransformUtility.WorldToScreenPoint(camera,center);
                var eventSystem=module.GetComponent<EventSystem>(); var data=new PointerEventData(eventSystem){position=point};
                var hits=new List<RaycastResult>(); eventSystem.RaycastAll(data,hits);
                var result=hits.FirstOrDefault(h=>h.gameObject.transform.IsChildOf(button.transform));
                var provider=new ProbeRay{ray=camera.ScreenPointToRay(point)};
                int mask=((IClientSimInteractiveLayerProvider)Field(playerRay,"_interactiveLayerProvider")).GetInteractiveLayers();
                report.observations.Add("PHYSICS mask="+mask+" queriesHitTriggers="+Physics.queriesHitTriggers+" ray="+provider.ray+" hits="+string.Join(";",Physics.RaycastAll(provider.ray,100,~0,QueryTriggerInteraction.Collide).OrderBy(h=>h.distance).Take(8).Select(h=>h.collider.name+" layer="+h.collider.gameObject.layer+" d="+h.distance+" trigger="+h.collider.isTrigger)));
                var physical=new ClientSimRaycaster(provider,(IClientSimInteractiveLayerProvider)Field(playerRay,"_interactiveLayerProvider"),(IClientSimInteractManager)Field(playerRay,"_interactManager")).CheckForInteracts();
                input.GetType().GetMethod("OnRaycastHit",Flags).Invoke(input,new object[]{new ClientSimRaycastHitResultsEvent{handType=VRC.Udon.Common.HandType.RIGHT,raycastResults=physical}});
                bool accepted=(bool)module.GetType().GetMethod("ShouldUseRaycastResult",Flags).Invoke(module,new object[]{result});
                report.observations.Add("RAY d="+distance+" camera="+camera.name+" eventCamera="+canvas.worldCamera+" firstGraphic="+(hits.Count==0?"NONE":hits[0].gameObject.name)+" buttonGraphic="+(result.gameObject==null?"NONE":result.gameObject.name)+" physics="+(physical.hitObject==null?"NONE":physical.hitObject.name)+" UIShape="+(physical.uiShape!=null)+" nativeAccepted="+accepted);
                if(!accepted || hits.Count==0 || !hits[0].gameObject.transform.IsChildOf(button.transform)) throw new Exception("Native pointer cannot reach "+button.name+" at "+distance+" m");
                if(distance==3f)
                {
                    // Use ClientSim's actual input module (raycast filter,
                    // mouse-down/up, then persistent onClick), not Button.Invoke.
                    var use=input.GetType().GetMethod("InputUse",Flags);
                    use.Invoke(input,new object[]{true,VRC.Udon.Common.HandType.RIGHT}); module.Process();
                    use.Invoke(input,new object[]{false,VRC.Udon.Common.HandType.RIGHT}); module.Process();
                }
            }
        }
        finally { camera.transform.SetPositionAndRotation(oldPosition,oldRotation); }
    }
    static void Finish()
    {
        File.WriteAllText("ArtSource/Game/board-click-test.json",JsonUtility.ToJson(report,true)); File.Delete(Request); if(File.Exists(Running))File.Delete(Running);
        if(ownsPlay) EditorApplication.isPlaying=false; ownsPlay=false;
    }
}
