using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using VRC.SDKBase;
using VRC.SDK3.Platform;
using VRC.SDK3.Rendering;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class NocturneMobileControls : UdonSharpBehaviour
{
    // HUD visibility follows ScreenCamera FocusView and VR state.
    public NocturneGolfController golf;
    public GameObject screenHud;
    public RectTransform panel;
    public CanvasScaler scaler;
    public TextMeshProUGUI turnLabel, hintLabel, powerLabel, lockLabel;
    public Button lockButton, shootButton, leftButton, rightButton;
    public Slider powerSlider;
    public bool touchControls;
    public bool portrait;
    public bool flatControls;
    public Canvas hudCanvas;
    public CanvasGroup hudGroup;
    public Collider hudCollider;
    public RectTransform[] focusPanels, focusContents;
    public TextMeshProUGUI[] controlReminderTitles, controlReminderInstructions;
    private int controlReminderMode = -1;
    public bool focusActive;
    public bool hudVisible;
    private bool disabledForVR;
    private float focusStarted;
    private Vector2 focusResolution;
    private bool touchInput;
    private float nextRefresh;

    void Start()
    {
        touchInput = VRC.SDKBase.InputManager.GetLastUsedInputMethod() == VRCInputMethod.Touch;
        ApplyLayout(); RefreshMode();
    }
    public override void OnInputMethodChanged(VRCInputMethod inputMethod)
    {
        touchInput = inputMethod == VRCInputMethod.Touch;
        RefreshMode();
    }
    public override void OnScreenUpdate(ScreenUpdateData data)
    {
        if (data.resolution.x <= 0 || data.resolution.y <= 0) return;
        portrait = data.resolution.y > data.resolution.x;
        ApplyLayout();
    }
    private void ApplyLayout()
    {
        scaler.referenceResolution = portrait ? new Vector2(720,1280) : new Vector2(1280,720);
        panel.anchorMin = panel.anchorMax = new Vector2(.5f,0);
        panel.pivot = new Vector2(.5f,0);
        // Keep the native movement stick and action buttons free at the lower sides.
        panel.anchoredPosition = new Vector2(0,portrait?290:30);
    }
    private void RefreshMode()
    {
        VRCPlayerApi player = Networking.LocalPlayer;
        bool mobilePlatform = false;
#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
        // ClientSim runs on the editor's desktop even with Android/iOS selected
        // as the build target. Touch simulation still uses touchInput below.
        mobilePlatform = true;
#endif
        touchControls = Utilities.IsValid(player) && !player.IsUserInVR() && (mobilePlatform || touchInput);
        flatControls=Utilities.IsValid(player)&&!player.IsUserInVR();
        bool vr=Utilities.IsValid(player)&&player.IsUserInVR();
        UpdateControlReminders(vr,touchControls);
        focusActive=VRCCameraSettings.ScreenCamera!=null&&VRCCameraSettings.ScreenCamera.CameraMode==VRCCameraMode.FocusView;
        // The client owns Canvas.enabled while its menus are open. Never turn it
        // back on every frame: a CanvasGroup handles our gameplay/focus visibility.
        if(vr) { hudCanvas.enabled=false; disabledForVR=true; }
        else if(disabledForVR) { hudCanvas.enabled=true; disabledForVR=false; }
        bool show=flatControls&&golf.lobby.inGame&&!focusActive&&!(golf.puttStation!=null&&golf.puttStation.busy);
        if(golf.tablet!=null&&golf.tablet.isOpen)show=false;
        hudVisible=show&&hudCanvas.enabled;
        hudGroup.alpha=hudVisible?1:0; hudGroup.interactable=hudVisible; hudGroup.blocksRaycasts=hudVisible;
        hudCollider.enabled=hudVisible;
        if(screenHud.activeSelf==vr) screenHud.SetActive(!vr);
    }
    // These labels belong to each local client, including Android headsets.
    // VR takes priority over the underlying mobile build/input method.
    private void UpdateControlReminders(bool vr, bool mobile)
    {
        int mode=vr?1:mobile?2:0;
        if(mode==controlReminderMode||controlReminderTitles==null||controlReminderInstructions==null)return;
        controlReminderMode=mode;
        string title=mode==1?"VR / MANETTES":mode==2?"MOBILE / ÉCRAN TACTILE":"PC / CLAVIER + SOURIS";
        string instructions=mode==1?
            "Prenez le putter avec votre manette.\nGâchette du putter : verrouiller / libérer la direction.\nTouchez la blanche avec la tête du putter pour tirer.\nGâchette, main derrière la tête : ouvrir / fermer la tablette.\nOption tablette : tir à puissance, sans putter en main.":mode==2?
            "Touchez le putter pour le prendre ; visez avec la caméra.\nVERROUILLER : fixer la direction ; ±2° : ajuster.\nRéglez la puissance, puis touchez TIRER.\nTABLETTE : ouvrir les actions de jeu.\nTouchez les boutons de la tablette pour les utiliser.":
            "Cliquez sur le putter pour le prendre.\nE : verrouiller / libérer la direction.\nMaintenez F pour charger, relâchez pour tirer.\nT : ouvrir / fermer la tablette (raccourcis indiqués dedans).\nMaintenez Tab pour cliquer sur les boutons.";
        for(int i=0;i<controlReminderTitles.Length;i++)
            if(controlReminderTitles[i]!=null)controlReminderTitles[i].text=title;
        for(int i=0;i<controlReminderInstructions.Length;i++)
            if(controlReminderInstructions[i]!=null)controlReminderInstructions[i].text=instructions;
    }
    public bool CanUseHud() { return hudVisible&&flatControls&&hudCanvas.enabled&&!focusActive; }
    public void _ToggleLock() { if (CanUseHud()) golf.ToggleDirectionLock(); }
    public void _AimLeft() { Nudge(-2f); }
    public void _AimRight() { Nudge(2f); }
    private void Nudge(float degrees)
    {
        if (!CanUseHud() || !golf.IsReady() || (golf.puttStation!=null&&golf.puttStation.busy)) return;
        if (!golf.directionLocked) golf.ToggleDirectionLock();
        golf.aimDirection = Quaternion.AngleAxis(degrees,Vector3.up) * golf.aimDirection;
    }
    public void _SetPower()
    {
        if (CanUseHud() && golf.CanAct()) golf.power = Mathf.Clamp(powerSlider.value,.1f,1f);
        else powerSlider.SetValueWithoutNotify(golf.power);
    }
    public void _Shoot()
    {
        // A screen tap never re-aims at the button and never fires without an explicit lock.
        /*if (!CanUseHud() || !golf.directionLocked || !golf.IsReady()) return;
        golf.Strike(Mathf.Lerp(.35f,8f,golf.power));*/

        Debug.Log("[NOCTURNE] >>> _Shoot APPELÉ");

        Debug.Log(
            "[NOCTURNE] CanUseHud()= " + CanUseHud() + 
            " | directionLocked=" + golf.directionLocked +
            " | IsReady=" + golf.IsReady() +
            " | CanAct=" + golf.CanAct() +
            " | power=" + golf.power
        );

        if (!CanUseHud())
        {
            Debug.LogWarning("[NOCTURNE] Tir bloqué : CanUseHud() == false");
            return;
        }

        if (!golf.directionLocked)
        {
            Debug.LogWarning("[NOCTURNE] Tir bloqué : directionLocked == false");
            return;
        }

        if (!golf.IsReady())
        {
            Debug.LogWarning("[NOCTURNE] Tir bloqué : IsReady() == false");
            return;
        }

        float force = Mathf.Lerp(.35f, 8f, golf.power);

        Debug.Log("[NOCTURNE] >>> appel Strike(" + force + ")");

        golf.Strike(force);

        Debug.Log("[NOCTURNE] <<< Strike terminé");
    }
    void Update()
    {
        RefreshMode();
        UpdateFocusLayout();
        if (Time.time < nextRefresh) return;
        nextRefresh = Time.time + .1f;
        if (!hudVisible) return;
        bool ready = golf.IsReady();
        turnLabel.text = golf.match.turnStatus;
        if(golf.vr!=null&&Time.time<golf.vr.noticeUntil&&golf.match.currentPlayerId==Networking.LocalPlayer.playerId&&!golf.match.roundOver) turnLabel.text="À VOUS DE JOUER";
        lockButton.interactable = ready || golf.directionLocked; leftButton.interactable = rightButton.interactable = ready;
        shootButton.interactable = ready && golf.directionLocked && golf.ForwardAimValid();
        powerSlider.interactable = golf.CanAct();
        powerSlider.SetValueWithoutNotify(golf.power);
        powerLabel.text = "PUISSANCE  " + Mathf.RoundToInt(golf.power*100) + " %";
        lockLabel.text = golf.directionLocked ? "LIBÉRER" : "VERROUILLER";
        hintLabel.text = !golf.CanAct() ? (golf.match.roundOver?golf.match.roundStatus:"Attendez votre tour") :
            golf.heldPutter == null || !golf.heldPutter.IsEquipped() ? (touchControls?"Touchez votre putter pour le prendre":"Cliquez sur le putter • Tab : curseur • E/F : viser/tirer") :
            golf.match.cuePlacementMode>0 && (golf.tablet==null||!golf.tablet.isOpen) ? "Placement en cours • Rouvrez la tablette (T) pour confirmer" :
            golf.directionLocked && !golf.ForwardAimValid() ? "Départ : visée vers l'arrière interdite • Visez le triangle" :
            !ready ? "Approchez la blanche • Attendez l'arrêt des balles" :
            golf.match.cueForwardOnly ? "Départ : tirez vers le triangle • Verrouillez puis tirez" :
            golf.directionLocked ? "Direction fixée • Réglez la puissance, puis tirez" : touchControls ? "Visez avec la caméra, puis verrouillez" : "Tab : boutons • E : verrouiller • F : charger/tirer";
    }
    private bool wasFocused;
    private void UpdateFocusLayout()
    {
        if(focusPanels==null||focusContents==null) return;
        if(!focusActive)
        {
            if(wasFocused) for(int i=0;i<focusContents.Length;i++)
            { focusContents[i].localScale=Vector3.one; focusContents[i].anchoredPosition=Vector2.zero; }
            wasFocused=false; return;
        }
        var camera=VRCCameraSettings.ScreenCamera;
        Vector2 resolution=new Vector2(camera.PixelWidth,camera.PixelHeight);
        if(!wasFocused||resolution!=focusResolution) { focusStarted=Time.time; focusResolution=resolution; }
        wasFocused=true;
        // Fit during the entry transition, then leave the user's own pan/zoom alone.
        if(Time.time-focusStarted>1f) return;
        int selected=-1; float nearest=float.MaxValue;
        for(int i=0;i<focusPanels.Length;i++)
        {
            RectTransform root=focusPanels[i];
            Vector3 local=root.InverseTransformPoint(camera.Position);
            Vector3 direction=root.InverseTransformDirection(camera.Forward);
            if(local.z>=0||direction.z<.97f) continue;
            Vector3 center=local-direction*(local.z/direction.z);
            if(!root.rect.Contains(new Vector2(center.x,center.y))) continue;
            float distance=Vector3.Distance(camera.Position,root.TransformPoint(center));
            if(distance<nearest) { nearest=distance; selected=i; }
        }
        if(selected>=0) FitFocusPanel(selected,camera.Position,camera.Forward,camera.FieldOfView,camera.Aspect);
    }
    public void FitFocusPanel(int index,Vector3 position,Vector3 forward,float fieldOfView,float aspect)
    {
        RectTransform root=focusPanels[index]; RectTransform content=focusContents[index];
        Vector3 local=root.InverseTransformPoint(position);
        if(aspect<=0) return;
        // Focus View may report the camera on either side of the canvas
        // depending on its pivot. Use the absolute depth; the caller already
        // selected the canvas that the camera is looking at.
        float depth=Mathf.Max(.05f,Mathf.Abs(local.z));
        Vector3 center=new Vector3(local.x,local.y,0);
        Rect bounds=root.rect;
        float height=2f*depth*Mathf.Tan(fieldOfView*Mathf.Deg2Rad*.5f)*.86f;
        float width=height*aspect;
        // Keep every control inside both the viewport and the original UI collider.
        width=Mathf.Min(width,2f*Mathf.Min(center.x-bounds.xMin,bounds.xMax-center.x));
        height=Mathf.Min(height,2f*Mathf.Min(center.y-bounds.yMin,bounds.yMax-center.y));
        float scale=Mathf.Min(1f,Mathf.Min(width/bounds.width,height/bounds.height));
        if(scale<=0) return;
        content.localScale=Vector3.one*scale;
        content.anchoredPosition=new Vector2(center.x,center.y)-bounds.center*scale;
    }
}
