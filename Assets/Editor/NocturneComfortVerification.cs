using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using VRC.SDKBase;
using VRC.SDK3.ClientSim;
using VRC.SDK3.Rendering;
using VRC.Udon;
using Object=UnityEngine.Object;

// Exercise the Udon VM. ClientSim lacks native mobile focus and client menus;
// their documented camera mode / Canvas.enabled signals are injected explicitly.
[InitializeOnLoad]
public static class NocturneComfortVerification
{
    const string Request="ArtSource/Game/comfort-test.request";
    static int phase=-1;
    static double next,deadline;
    static NocturneMobileControls hud;
    static NocturneGolfController golf;
    static UdonBehaviour ui,match;
    static Func<VRCCameraMode> cameraMode;
    static FieldInfo ModeField { get { return typeof(VRCCameraSettings).GetField("GetCameraMode",BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance); } }
    static void SetMode(Func<VRCCameraMode> mode) { ModeField.SetValue(VRCCameraSettings.ScreenCamera,mode); }
    [Serializable] class Report { public bool success; public string error; public List<string> checks=new List<string>(); public List<string> errors=new List<string>(); public string scope="Udon VM + real Unity physics; focus mode and native menu Canvas suppression simulated (not a device test)."; }
    static Report report=new Report();
    static NocturneComfortVerification() { EditorApplication.update+=Tick; Application.logMessageReceived+=Log; }
    static void Log(string s,string stack,LogType type) { if(File.Exists(Request)&&(type==LogType.Error||type==LogType.Exception)) report.errors.Add(s); }
    static void Check(bool value,string description) { if(!value) throw new InvalidOperationException(description); report.checks.Add(description); }
    static T Value<T>(UdonBehaviour p,string key) { return (T)p.GetProgramVariable(key); }
    static void Tick()
    {
        if(!File.Exists(Request)||EditorApplication.isCompiling||EditorApplication.isUpdating) return;
        try
        {
            if(!EditorApplication.isPlayingOrWillChangePlaymode) { deadline=EditorApplication.timeSinceStartup+120; EditorApplication.isPlaying=true; return; }
            if(EditorApplication.timeSinceStartup>deadline&&deadline>0) throw new TimeoutException("Phase "+phase);
            if(!EditorApplication.isPlaying||EditorApplication.timeSinceStartup<next||!Utilities.IsValid(Networking.LocalPlayer)) return;
            next=EditorApplication.timeSinceStartup+.5;
            if(phase==-1) { phase=0; next=EditorApplication.timeSinceStartup+4; return; }
            if(phase==0)
            {
                hud=Object.FindObjectOfType<NocturneMobileControls>(); golf=hud.golf;
                ui=hud.GetComponent<UdonBehaviour>(); match=golf.match.GetComponent<UdonBehaviour>();
                cameraMode=(Func<VRCCameraMode>)ModeField.GetValue(VRCCameraSettings.ScreenCamera);
                golf.lobby.GetComponent<UdonBehaviour>().SendCustomEvent("EnterGame");
                next=EditorApplication.timeSinceStartup+3;
            }
            else if(phase==1)
            {
                Check(hud.screenHud.activeSelf&&hud.hudGroup.alpha==1,"Desktop gameplay HUD is visible: active="+hud.screenHud.activeSelf+", alpha="+hud.hudGroup.alpha+", canvas="+hud.hudCanvas.enabled+", inGame="+Value<bool>(golf.lobby.GetComponent<UdonBehaviour>(),"inGame"));
                Check(!golf.vr.ballLabels[0].gameObject.activeSelf&&!golf.vr.labelLeaders[0].enabled&&golf.vr.cueArrow.gameObject.activeSelf,"Cue uses arrow only, with no zero label or leader");
                hud.hudCanvas.enabled=false;
            }
            else if(phase==2)
            {
                Check(!hud.hudCanvas.enabled&&hud.hudGroup.alpha==0&&!hud.hudGroup.blocksRaycasts&&!hud.hudCollider.enabled,"Client menu suppression is respected without re-enabling Canvas or accepting clicks");
                float power=Value<float>(golf.GetComponent<UdonBehaviour>(),"power");
                hud.powerSlider.SetValueWithoutNotify(.9f); ui.SendCustomEvent("_SetPower");
                Check(Value<float>(golf.GetComponent<UdonBehaviour>(),"power")==power,"Hidden HUD rejects power changes");
                hud.hudCanvas.enabled=true;
            }
            else if(phase==3)
            {
                Check(hud.hudGroup.alpha==1&&hud.hudCollider.enabled,"HUD returns when client restores its canvas");
                SetMode(()=>VRCCameraMode.FocusView);
            }
            else if(phase==4)
            {
                Check(Value<bool>(ui,"focusActive")&&hud.hudGroup.alpha==0&&!hud.hudGroup.blocksRaycasts,"Native focus camera mode hides the HUD and its input");
                TestFocusFit();
                SetMode(()=>VRCCameraMode.Screen);
            }
            else if(phase==5)
            {
                Check(hud.hudGroup.alpha==1,"HUD returns after leaving focus");
                foreach(var c in hud.focusContents) Check(c.localScale==Vector3.one&&c.anchoredPosition==Vector2.zero,"Focus layout restores "+c.parent.name);
                typeof(ClientSimPlayer).GetProperty("IsUserVR").SetValue(Networking.LocalPlayer.GetClientSimPlayer(),true);
            }
            else if(phase==6)
            {
                Check(!hud.screenHud.activeSelf&&!hud.hudCanvas.enabled&&hud.hudGroup.alpha==0&&!hud.hudCollider.enabled,"VR completely disables player HUD, canvas and collision");
                hud.hudCanvas.enabled=true; // Simulate an external canvas re-enable.
            }
            else if(phase==7)
            {
                Check(!hud.screenHud.activeSelf&&!hud.hudCanvas.enabled,"VR gate survives external canvas re-enable");
                typeof(ClientSimPlayer).GetProperty("IsUserVR").SetValue(Networking.LocalPlayer.GetClientSimPlayer(),false);
            }
            else if(phase==8)
            {
                Check(hud.screenHud.activeSelf&&hud.hudGroup.alpha==1,"Returning to desktop restores HUD");
                TestTail();
                Check(report.errors.Count==0,"No runtime errors"); report.success=true; Finish(); return;
            }
            phase++;
        }
        catch(Exception e) { report.error=e.ToString(); Finish(); }
    }
    static void TestFocusFit()
    {
        var settings=VRCCameraSettings.ScreenCamera;
        var flags=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
        var target=typeof(VRCCameraSettings).GetField("_targetCamera",flags);
        var transformGetter=typeof(VRCCameraSettings).GetField("TransformGetter",flags);
        var originalCamera=target.GetValue(settings); var originalGetter=transformGetter.GetValue(settings);
        var cameraObject=new GameObject("Focus_Verification_Camera"); var camera=cameraObject.AddComponent<Camera>();
        camera.fieldOfView=60;
        try
        {
        target.SetValue(settings,camera); transformGetter.SetValue(settings,(Func<Transform>)(()=>camera.transform));
        foreach(float aspect in new[]{16f/9,9f/16})
        for(int i=0;i<hud.focusPanels.Length;i++)
        {
            var root=hud.focusPanels[i]; var content=hud.focusContents[i];
            Vector3 position=root.position-root.forward*.75f;
            camera.aspect=aspect; camera.transform.SetPositionAndRotation(position,root.rotation);
            // Call the same public fitting routine directly; ClientSim hard-codes
            // ScreenCamera.CameraMode=Screen and cannot emulate mobile Focus View.
            hud.FitFocusPanel(i,position,root.forward,60f,aspect);
            Check(content.localScale.x<1&&content.localScale.x>0,"Close-up fit scales down "+root.name+" aspect="+aspect);
            Vector3[] corners=new Vector3[4]; content.GetWorldCorners(corners);
            foreach(var corner in corners)
            {
                Vector3 view=Quaternion.Inverse(root.rotation)*(corner-position);
                float half=view.z*Mathf.Tan(30*Mathf.Deg2Rad);
                Check(Mathf.Abs(view.y)<half&&Mathf.Abs(view.x)<half*aspect,"Full panel fits inside focused viewport");
            }
        }
        }
        finally { target.SetValue(settings,originalCamera); transformGetter.SetValue(settings,originalGetter); Object.DestroyImmediate(cameraObject); }
    }
    static void SetTail(float travel,float launchSpeed,float currentSpeed)
    {
        var cue=golf.balls[0]; cue.position=new Vector3(0,golf.lobby.clothHeight+.022f,0);
        cue.WakeUp(); cue.velocity=Vector3.left*currentSpeed;
        match.SetProgramVariable("shotInProgress",true); match.SetProgramVariable("pocketMask",0);
        match.SetProgramVariable("shotSpeed",launchSpeed); match.SetProgramVariable("shotStartTime",Time.time-4);
        match.SetProgramVariable("cuePreviousPosition",cue.position); match.SetProgramVariable("cueTravel",travel);
        match.SetProgramVariable("cueTailUsed",false); match.SetProgramVariable("cueLastContact",Time.time-1);
    }
    static void TickTail() { match.RunEvent("_fixedUpdate"); }
    static void TestTail()
    {
        SetTail(5,6,.3f); TickTail();
        Check(Mathf.Abs(golf.balls[0].velocity.magnitude-.42f)<.001f&&Value<bool>(match,"cueTailUsed"),"Long shot gets +0.12 m/s along its current direction");
        TickTail(); Check(Mathf.Abs(golf.balls[0].velocity.magnitude-.42f)<.001f,"Tail boost only happens once");
        SetTail(1,6,.3f); TickTail(); Check(!Value<bool>(match,"cueTailUsed"),"Short travelled distance gets no boost");
        SetTail(5,2,.3f); TickTail(); Check(!Value<bool>(match,"cueTailUsed"),"Soft launch gets no boost");
        SetTail(5,6,0); TickTail(); Check(golf.balls[0].velocity==Vector3.zero,"Stopped cue never restarts");
        SetTail(5,6,.3f); match.SetProgramVariable("cueLastContact",Time.time); TickTail(); Check(!Value<bool>(match,"cueTailUsed"),"Recent collision prevents a boost");
        SetTail(5,6,.3f); match.SetProgramVariable("pocketMask",1); TickTail(); Check(!Value<bool>(match,"cueTailUsed"),"Pocketed cue gets no boost");
        SetTail(5,6,.3f); match.SetProgramVariable("shotInProgress",false); TickTail(); Check(!Value<bool>(match,"cueTailUsed"),"No boost outside a shot");
        match.SetProgramVariable("shotInProgress",false); golf.balls[0].velocity=Vector3.zero;
    }
    static void Finish()
    {
        if(cameraMode!=null&&VRCCameraSettings.ScreenCamera!=null) SetMode(cameraMode);
        File.WriteAllText("ArtSource/Game/comfort-test-report.json",JsonUtility.ToJson(report,true));
        File.Delete(Request); EditorApplication.isPlaying=false;
    }
}
