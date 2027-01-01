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
using Object = UnityEngine.Object;

// Explicit diagnostic only. All experiments are confined to Play mode.
[InitializeOnLoad]
public static class NocturneHudPointerDiagnostic
{
    const string Request="ArtSource/Game/hud-pointer-diagnostic.request";
    const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
    static int phase;
    static double next;
    static NocturneMobileControls hud;
    [Serializable] public class Report { public string error; public List<string> observations=new List<string>(); }
    static Report report=new Report();
    static NocturneHudPointerDiagnostic() { EditorApplication.update+=Tick; }
    static object Field(object o,string name) { return o.GetType().GetField(name,Flags).GetValue(o); }
    static void Tick()
    {
        if(!File.Exists(Request)||EditorApplication.isCompiling||EditorApplication.isUpdating) return;
        try
        {
            if(!EditorApplication.isPlayingOrWillChangePlaymode) { EditorApplication.isPlaying=true; return; }
            if(!EditorApplication.isPlaying||EditorApplication.timeSinceStartup<next||!Utilities.IsValid(Networking.LocalPlayer)) return;
            if(phase==0) { phase++; next=EditorApplication.timeSinceStartup+4; return; }
            if(phase==1)
            {
                var lobby=Object.FindObjectOfType<NocturneLobbyController>(); hud=lobby.golf.mobile;
                lobby.GetComponent<UdonBehaviour>().SendCustomEvent("EnterGame");
                phase++; next=EditorApplication.timeSinceStartup+3; return;
            }
            Diagnose(); Finish();
        }
        catch(Exception e) { report.error=e.ToString(); Finish(); }
    }
    static void Finish()
    {
        File.WriteAllText("ArtSource/Game/hud-pointer-diagnostic.json",JsonUtility.ToJson(report,true));
        File.Delete(Request); EditorApplication.isPlaying=false;
    }
    sealed class ProbeRay : IClientSimRayProvider
    {
        public Ray ray;
        public Ray GetRay() { return ray; }
    }
    static void Diagnose()
    {
        var modules=Resources.FindObjectsOfTypeAll<ClientSimInputModule>().Where(m=>m.gameObject.scene.IsValid()).ToArray();
        report.observations.Add("Input modules: "+string.Join(";",modules.Select(m=>m.name+" active="+m.gameObject.activeInHierarchy+" enabled="+m.enabled)));
        var module=modules.First();
        var input=Field(module,"_baseInput");
        var camera=(Camera)Field(input,"_playerCamera");
        var playerRay=Resources.FindObjectsOfTypeAll<ClientSimPlayerRaycaster>().First(m=>m.gameObject.scene.IsValid());
        var canvas=hud.screenHud.GetComponent<Canvas>();
        report.observations.Add("HUD active="+hud.screenHud.activeInHierarchy+", mode="+canvas.renderMode+", layer="+hud.screenHud.layer+", player="+Networking.LocalPlayer.GetPosition());
        foreach(var c in hud.screenHud.GetComponents<BoxCollider>()) report.observations.Add("Collider local size="+c.size+", center="+c.center+", bounds="+c.bounds);
        // Hide only simulator's own menus for the probe, just as closing its menu does.
        foreach(var c in Object.FindObjectsOfType<Canvas>().Where(c=>c.transform.root.name.Contains("ClientSim"))) c.gameObject.SetActive(false);
        Canvas.ForceUpdateCanvases(); Physics.SyncTransforms();
        foreach(var target in new GameObject[]{hud.lockButton.gameObject,hud.shootButton.gameObject,hud.powerSlider.gameObject})
        {
            var rect=target.GetComponent<RectTransform>();
            var point=RectTransformUtility.WorldToScreenPoint(null,rect.TransformPoint(rect.rect.center));
            var data=new PointerEventData(module.GetComponent<EventSystem>()){position=point};
            var hits=new List<RaycastResult>(); module.GetComponent<EventSystem>().RaycastAll(data,hits);
            var result=hits.FirstOrDefault(h=>h.gameObject.transform.IsChildOf(target.transform));
            var ray=new ProbeRay{ray=camera.ScreenPointToRay(point)};
            var physical=new ClientSimRaycaster(ray,(IClientSimInteractiveLayerProvider)Field(playerRay,"_interactiveLayerProvider"),(IClientSimInteractManager)Field(playerRay,"_interactManager")).CheckForInteracts();
            var evt=new ClientSimRaycastHitResultsEvent{handType=VRC.Udon.Common.HandType.RIGHT,raycastResults=physical};
            input.GetType().GetMethod("OnRaycastHit",Flags).Invoke(input,new object[]{evt});
            bool accepted=(bool)module.GetType().GetMethod("ShouldUseRaycastResult",Flags).Invoke(module,new object[]{result});
            report.observations.Add(target.name+": interactable="+target.GetComponent<Selectable>().IsInteractable()+", screen="+point+", graphic="+(result.gameObject==null?"NONE":result.gameObject.name)+", physics="+(physical.hitObject==null?"NONE":physical.hitObject.name)+", UIShape="+(physical.uiShape!=null)+", acceptedByClientSim="+accepted+", UI world point="+result.worldPosition);
        }
    }
}
