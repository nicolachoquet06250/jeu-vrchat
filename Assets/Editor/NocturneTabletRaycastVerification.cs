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
using VRC.Udon;
using VRC.Udon.Common;

// Exercises the SDK raycast filter and native pointer-down/up path, not Button.onClick.Invoke.
[InitializeOnLoad]
public static class NocturneTabletRaycastVerification
{
    const string Request="ArtSource/Game/tablet-raycast-test.request",Running="ArtSource/Game/tablet-raycast-test.running";
    const BindingFlags Flags=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance;
    static bool owns;static int phase,beforeGame;static double next,deadline;
    static NocturneTablet tablet;static UdonBehaviour tab,match;static Vector3 cue;
    [Serializable]class Report
    {
        public bool success;public string error;
        public string scope="ClientSim native SDK layer filtering, physics raycasts, graphic raycasts and pointer clicks with simulated VR. Actual PC/standalone headsets not tested.";
        public List<string> checks=new List<string>();
    }
    static Report report=new Report();
    static NocturneTabletRaycastVerification(){owns=File.Exists(Running);deadline=EditorApplication.timeSinceStartup+150;EditorApplication.update+=Tick;}
    static object Field(object obj,string name){return obj.GetType().GetField(name,Flags).GetValue(obj);}
    static T Read<T>(UdonBehaviour obj,string name){return (T)obj.GetProgramVariable(name);}
    static void Check(bool value,string message){if(!value)throw new Exception(message);report.checks.Add(message);}
    static void VR(bool active){typeof(ClientSimPlayer).GetProperty("IsUserVR").SetValue(Networking.LocalPlayer.GetClientSimPlayer(),active);}
    static Button Button(string path){return tablet.panelRoot.transform.Find(path).GetComponent<Button>();}
    sealed class Probe:IClientSimRayProvider{public Ray ray;public Ray GetRay(){return ray;}}
    static void Pointer(RectTransform rect,Vector3 offset,HandType hand,bool click,bool reproduce=false,float x=0f)
    {
        var module=Resources.FindObjectsOfTypeAll<ClientSimInputModule>().First(m=>m.gameObject.scene.IsValid());
        var input=Field(module,"_baseInput");var camera=(Camera)Field(input,"_playerCamera");
        var playerRay=Resources.FindObjectsOfTypeAll<ClientSimPlayerRaycaster>().First(m=>m.gameObject.scene.IsValid());
        var canvas=tablet.worldCanvas;var center=rect.TransformPoint(rect.rect.center+Vector2.right*(rect.rect.width*x));
        var oldPos=camera.transform.position;var oldRot=camera.transform.rotation;
        try
        {
            Vector3 origin=center+canvas.transform.rotation*offset;
            camera.transform.SetPositionAndRotation(origin,Quaternion.LookRotation(center-origin,canvas.transform.up));
            Canvas.ForceUpdateCanvases();Physics.SyncTransforms();
            var provider=new Probe{ray=new Ray(origin,(center-origin).normalized)};
            var layers=(IClientSimInteractiveLayerProvider)Field(playerRay,"_interactiveLayerProvider");
            var caster=new ClientSimRaycaster(provider,layers,(IClientSimInteractManager)Field(playerRay,"_interactManager"));
            Check((layers.GetInteractiveLayers()&(1<<5))==0,"Native interaction mask excludes UI with the menu closed");
            if(reproduce)
            {
                canvas.gameObject.layer=5;Physics.SyncTransforms();
                try{Check(caster.CheckForInteracts().uiShape!=canvas.GetComponent<VRC_UiShape>(),"Old UI layer reproduces the missed tablet raycast");}
                finally{canvas.gameObject.layer=0;Physics.SyncTransforms();}
            }
            var physical=caster.CheckForInteracts();
            Check(physical.uiShape==canvas.GetComponent<VRC_UiShape>(),"Controller ray reaches tablet: "+rect.name+" / "+hand+" / "+offset);
            input.GetType().GetField("_lastHandUsed",Flags).SetValue(input,hand);
            input.GetType().GetMethod("OnRaycastHit",Flags).Invoke(input,new object[]{new ClientSimRaycastHitResultsEvent{handType=hand,raycastResults=physical}});
            var data=new PointerEventData(module.GetComponent<EventSystem>()){position=RectTransformUtility.WorldToScreenPoint(camera,center)};
            var hits=new List<RaycastResult>();module.GetComponent<EventSystem>().RaycastAll(data,hits);
            var hit=hits.FirstOrDefault();
            Check(hit.gameObject!=null&&hit.gameObject.transform.IsChildOf(rect),"First graphic is the intended control: "+rect.name);
            Check((bool)module.GetType().GetMethod("ShouldUseRaycastResult",Flags).Invoke(module,new object[]{hit}),"SDK accepts tablet pointer: "+rect.name);
            if(click)
            {
                var use=input.GetType().GetMethod("InputUse",Flags);
                use.Invoke(input,new object[]{true,hand});module.Process();
                use.Invoke(input,new object[]{false,hand});module.Process();
            }
        }
        finally{camera.transform.SetPositionAndRotation(oldPos,oldRot);}
    }
    static void Tick()
    {
        if(!File.Exists(Request)||EditorApplication.isCompiling||EditorApplication.isUpdating)return;
        try
        {
            if(!owns)
            {
                if(EditorApplication.isPlayingOrWillChangePlaymode)throw new Exception("Existing Play session left untouched");
                owns=true;File.WriteAllText(Running,"Owned raycast verification");deadline=EditorApplication.timeSinceStartup+150;EditorApplication.isPlaying=true;return;
            }
            if(EditorApplication.timeSinceStartup>deadline)throw new Exception("Timeout phase "+phase);
            if(!EditorApplication.isPlaying||!Utilities.IsValid(Networking.LocalPlayer)||EditorApplication.timeSinceStartup<next)return;
            next=EditorApplication.timeSinceStartup+1;
            switch(phase)
            {
                case 0:next+=3;break;
                case 1:
                    tablet=UnityEngine.Object.FindObjectOfType<NocturneTablet>();tab=tablet.GetComponent<UdonBehaviour>();match=tablet.match.GetComponent<UdonBehaviour>();
                    Resources.FindObjectsOfTypeAll<ClientSimMenu>().First(m=>m.gameObject.scene.IsValid()).CloseMenu();
                    tablet.golf.lobby.GetComponent<UdonBehaviour>().SendCustomEvent("EnterGame");VR(true);break;
                case 2:tab.SendCustomEvent("Toggle");break;
                case 3:
                    Check(Read<bool>(tab,"isOpen")&&tablet.worldCollider.enabled,"VR tablet opens with its collider enabled");
                    Check(tablet.tabletPanel.GetComponentsInChildren<Transform>(true).All(t=>t.gameObject.layer==0),"All VR tablet controls use Default, including hidden placement controls");
                    var labels=Button("Toggle_Ball_Labels");var vr=tablet.golf.vr.GetComponent<UdonBehaviour>();
                    bool shown=Read<bool>(vr,"showBallLabels");
                    Pointer((RectTransform)labels.transform,new Vector3(0,0,-.4f),HandType.RIGHT,true,true);
                    Check(Read<bool>(vr,"showBallLabels")!=shown,"Native right-hand click changes label visibility");
                    Pointer((RectTransform)labels.transform,new Vector3(-.25f,.1f,-.4f),HandType.LEFT,true);
                    Check(Read<bool>(vr,"showBallLabels")==shown,"Oblique left-hand click restores label visibility");
                    Pointer((RectTransform)labels.transform,new Vector3(.25f,-.1f,-.4f),HandType.RIGHT,false);
                    beforeGame=Read<int>(match,"gameNumber");Pointer((RectTransform)Button("New_Game").transform,new Vector3(0,0,-.4f),HandType.RIGHT,true);break;
                case 4:
                    Check(Read<int>(match,"gameNumber")==beforeGame+1,"Native tablet click starts a new game");
                    Pointer((RectTransform)tablet.placementButton.transform,new Vector3(0,0,-.4f),HandType.LEFT,true);break;
                case 5:
                    Check(Read<int>(match,"cuePlacementMode")>0&&tablet.placementPanel.activeInHierarchy,"Native click opens cue placement fields");
                    cue=tablet.golf.balls[0].position;
                    Pointer((RectTransform)tablet.placementSlider.transform,new Vector3(0,0,-.4f),HandType.RIGHT,true,false,.3f);break;
                case 6:
                    Check(Vector3.Distance(cue,tablet.golf.balls[0].position)>.001f,"Native slider pointer changes the actual cue position");
                    Pointer((RectTransform)Button("Placement/Confirm").transform,new Vector3(0,0,-.4f),HandType.RIGHT,true);break;
                case 7:
                    Check(Read<int>(match,"cuePlacementMode")==0,"Native click confirms cue placement");
                    Pointer((RectTransform)Button("Close").transform,new Vector3(0,0,-.4f),HandType.LEFT,true);
                    Check(!Read<bool>(tab,"isOpen")&&!tablet.worldCollider.enabled,"Native close click hides the panel and its raycast collider");VR(false);break;
                case 8:tab.SendCustomEvent("Toggle");break;
                case 9:
                    Check(tablet.tabletPanel.parent==tablet.flatCanvas.transform&&tablet.tabletPanel.GetComponentsInChildren<Transform>(true).All(t=>t.gameObject.layer==5),"Returning to flat restores screen-space UI layers");
                    Check(!tablet.worldCollider.enabled&&tablet.flatCollider.enabled,"Flat mode leaves the world collider disabled");report.success=true;Finish();return;
            }
            phase++;
        }
        catch(Exception e){report.error=e.ToString();Finish();}
    }
    static void Finish(){File.WriteAllText("ArtSource/Game/tablet-raycast-test.json",JsonUtility.ToJson(report,true));File.Delete(Request);File.Delete(Running);if(owns)EditorApplication.isPlaying=false;owns=false;}
}
