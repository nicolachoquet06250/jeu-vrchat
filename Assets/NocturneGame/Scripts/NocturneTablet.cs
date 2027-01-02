using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using VRC.SDKBase;
using VRC.SDK3.Rendering;
using VRC.Udon.Common;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class NocturneTablet : UdonSharpBehaviour
{
    public NocturneGolfController golf;
    public NocturneMatchState match;
    public NocturneScoreboard[] boards;
    public Canvas tabletCanvas,launcherCanvas;
    public Canvas flatCanvas,worldCanvas;
    public Collider flatCollider,worldCollider;
    public CanvasScaler tabletScaler,launcherScaler;
    public RectTransform tabletPanel;
    public GameObject panelRoot,launcher,placementPanel;
    public Collider tabletCollider;
    public TextMeshProUGUI turnLabel,placementLabel,recallLabel,helpLabel;
    public TextMeshProUGUI ballLabelsLabel;
    public Button placementButton,recallButton,dropButton,masterButton;
    public Slider placementSlider;
    public TextMeshProUGUI[] shortcutLabels;
    public string[] normalCaptions,keyboardCaptions;
    public bool isOpen;
    public bool vrChargeMode;
    public GameObject vrModeControl,vrShotPanel;
    public TextMeshProUGUI vrModeLabel,vrPowerLabel;
    public Button vrLockButton,vrChargeButton;
    public Slider vrPowerMeter;
    public TextMeshProUGUI powerBadgeLabel;
    public Image powerFill;
    public bool vrCharging;
    public GameObject vrChargeHud;
    public Image vrChargeHudFill;
    public TextMeshProUGUI vrChargeHudLabel;
    private float vrChargeStart;
    private VRCPlayerApi player;
    private float nextToggle,nextMove,nextRefresh;
    private Vector3 lastPlayerPosition;
    private bool moveQueued,wasPlacing,previousVR;
    private float queuedValue;
    private float nextKeyMove;
    private bool keyboardLabels,labelsReady;

    private bool DesktopKeyboard()
    {
#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
        return false;
#else
        return Utilities.IsValid(Networking.LocalPlayer)&&!Networking.LocalPlayer.IsUserInVR()&&
            (golf.mobile==null||!golf.mobile.touchControls);
#endif
    }
    private bool KeyboardAvailable()
    {
        // VRChat also suppresses Udon Input.GetKey while its menus/text entry have focus.
        return DesktopKeyboard()&&launcherCanvas.enabled&&(!isOpen||flatCanvas.enabled)&&
            !(golf.puttStation!=null&&golf.puttStation.busy);
    }
    private bool KeyboardAction(){return isOpen&&KeyboardAvailable();}
    public void KeyboardToggle(){if(KeyboardAvailable())Toggle();}
    public void KeyboardNewGame(){if(KeyboardAction())NewGame();}
    public void KeyboardPlacement(){if(KeyboardAction()&&placementButton.interactable)BeginPlacement();}
    public void KeyboardRecall(){if(KeyboardAction()&&recallButton.interactable)Recall();}
    public void KeyboardDrop(){if(KeyboardAction()&&dropButton.interactable)Drop();}
    public void KeyboardNextTurn(){if(KeyboardAction()&&masterButton.gameObject.activeInHierarchy&&masterButton.interactable)NextTurn();}
    public void KeyboardBallLabels(){if(KeyboardAction())ToggleBallLabels();}
    public void KeyboardPreviousPage(){if(KeyboardAction())PreviousPage();}
    public void KeyboardNextPage(){if(KeyboardAction())NextPage();}
    public void KeyboardConfirm(){if(KeyboardAction())ConfirmPlacement();}
    public void KeyboardCancel(){if(KeyboardAction())CancelPlacement();}
    public void KeyboardLeft(){MoveWithKeyboard(-1f);}
    public void KeyboardRight(){MoveWithKeyboard(1f);}
    private void MoveWithKeyboard(float direction)
    {
        if(!KeyboardAction()||!OwnPlacement())return;
        float step=(Input.GetKey(KeyCode.LeftShift)||Input.GetKey(KeyCode.RightShift))?.003f:.015f;
        placementSlider.SetValueWithoutNotify(Mathf.Clamp01(placementSlider.value+direction*step));
        SetPlacement();
    }
    private void PollKeyboard()
    {
        if(!KeyboardAvailable())return;
        if(Input.GetKeyDown(KeyCode.T)){KeyboardToggle();return;}
        if(!isOpen)return;
        if(Input.GetKeyDown(KeyCode.Alpha1)||Input.GetKeyDown(KeyCode.Keypad1)){KeyboardNewGame();return;}
        if(Input.GetKeyDown(KeyCode.Alpha2)||Input.GetKeyDown(KeyCode.Keypad2))KeyboardPlacement();
        if(Input.GetKeyDown(KeyCode.Alpha3)||Input.GetKeyDown(KeyCode.Keypad3)){KeyboardRecall();return;}
        if(Input.GetKeyDown(KeyCode.Alpha4)||Input.GetKeyDown(KeyCode.Keypad4))KeyboardDrop();
        if(Input.GetKeyDown(KeyCode.Alpha5)||Input.GetKeyDown(KeyCode.Keypad5))KeyboardNextTurn();
        if(Input.GetKeyDown(KeyCode.Alpha6)||Input.GetKeyDown(KeyCode.Keypad6))KeyboardBallLabels();
        if(Input.GetKeyDown(KeyCode.PageUp))KeyboardPreviousPage();
        if(Input.GetKeyDown(KeyCode.PageDown))KeyboardNextPage();
        if(Input.GetKeyDown(KeyCode.Return)||Input.GetKeyDown(KeyCode.KeypadEnter)){KeyboardConfirm();return;}
        if(Input.GetKeyDown(KeyCode.Backspace)){KeyboardCancel();return;}
        bool pressed=Input.GetKeyDown(KeyCode.LeftArrow)||Input.GetKeyDown(KeyCode.RightArrow);
        if(pressed||Time.time>=nextKeyMove)
        {
            if(Input.GetKey(KeyCode.LeftArrow))KeyboardLeft();
            else if(Input.GetKey(KeyCode.RightArrow))KeyboardRight();
            nextKeyMove=Time.time+(pressed?.25f:.05f);
        }
    }

    void Start(){player=Networking.LocalPlayer;golf.tablet=this;Close();UpdateChargeHud();}
    public bool HandBehindHead(int hand)
    {
        var local=Networking.LocalPlayer;
        if(!Utilities.IsValid(local)||!local.IsUserInVR())return false;
        var head=local.GetTrackingData(VRCPlayerApi.TrackingDataType.Head);
        var palm=local.GetTrackingData(hand==0?VRCPlayerApi.TrackingDataType.LeftHand:VRCPlayerApi.TrackingDataType.RightHand);
        float scale=Mathf.Clamp(local.GetAvatarEyeHeightAsMeters()/1.6f,.4f,3f);
        Vector3 delta=Quaternion.Inverse(head.rotation)*(palm.position-head.position)/scale;
        return delta.z<-.07f&&delta.z>-.55f&&Mathf.Abs(delta.x)<.42f&&delta.y>-.25f&&delta.y<.4f;
    }
    public override void InputUse(bool value,UdonInputEventArgs args)
    {
        if(value&&HandBehindHead(args.handType==HandType.LEFT?0:1)){Toggle();return;}
        if(isOpen||!golf.VRChargeMode())return;
        if(args.handType==HandType.LEFT){if(value)LockVRShot();return;}
        if(value)BeginVRCharge();else ReleaseVRCharge();
    }
    public void ToggleVRChargeMode()
    {
        if(!Utilities.IsValid(Networking.LocalPlayer)||!Networking.LocalPlayer.IsUserInVR())return;
        CancelVRCharge();vrChargeMode=!vrChargeMode;
        if(golf.heldPutter!=null)golf.heldPutter.ReleasePutter();
        golf.directionLocked=false;Refresh();
    }
    public void LockVRShot(){CancelVRCharge();if(golf.VRChargeMode())golf.ToggleDirectionLock();Refresh();}
    public void BeginVRCharge()
    {
        if(vrCharging||!golf.VRChargeMode()||!golf.directionLocked||!golf.ForwardAimValid()||!golf.IsReady())return;
        vrCharging=true;vrChargeStart=Time.time;golf.power=.1f;UpdateChargeHud();
    }
    private void UpdateChargeHud()
    {
        if(vrChargeHud==null)return;
        bool show=vrCharging&&golf.VRChargeMode();
        vrChargeHud.SetActive(show);
        if(!show)return;
        var local=Networking.LocalPlayer;
        if(Utilities.IsValid(local))
        {
            var head=local.GetTrackingData(VRCPlayerApi.TrackingDataType.Head);
            float scale=Mathf.Clamp(local.GetAvatarEyeHeightAsMeters()/1.6f,.4f,3f);
            vrChargeHud.transform.SetPositionAndRotation(
                head.position+head.rotation*new Vector3(0,-.21f,.6f)*scale,head.rotation);
            vrChargeHud.transform.localScale=Vector3.one*(.001f*scale);
        }
        float shown=Mathf.Clamp01(golf.power);
        if(vrChargeHudFill!=null)
        {
            ((RectTransform)vrChargeHudFill.transform).anchorMax=new Vector2(shown,1f);
            vrChargeHudFill.color=shown<.5f?Color.Lerp(new Color(.18f,.90f,.66f),new Color(1f,.88f,.30f),shown*2f):Color.Lerp(new Color(1f,.88f,.30f),new Color(1f,.35f,.30f),(shown-.5f)*2f);
        }
        if(vrChargeHudLabel!=null)vrChargeHudLabel.text=Mathf.RoundToInt(shown*100)+" %";
    }
    public void ReleaseVRCharge()
    {
        if(!vrCharging)return;
        golf.power=Mathf.Clamp01(.1f+(Time.time-vrChargeStart)/1.6f);vrCharging=false;UpdateChargeHud();
        if(golf.VRChargeMode()&&golf.directionLocked&&golf.IsReady()&&golf.ForwardAimValid())golf.Strike(Mathf.Lerp(.35f,8f,golf.power));
    }
    public void CancelVRCharge(){vrCharging=false;UpdateChargeHud();}
    public void Toggle()
    {
        if(Time.time<nextToggle)return;
        if(isOpen){nextToggle=Time.time+.4f;Close();return;}
        player=Networking.LocalPlayer;
        // A refused open (putt animation running) must not consume the
        // cooldown and swallow the next legitimate toggle.
        if(!Utilities.IsValid(player)||(golf.puttStation!=null&&golf.puttStation.busy))return;
        nextToggle=Time.time+.4f;
        bool vr=player.IsUserInVR();previousVR=vr;
        tabletCanvas=vr?worldCanvas:flatCanvas;
        tabletCollider=vr?worldCollider:flatCollider;
        // World UI must not use layer 5: VRChat excludes it from controller rays
        // while its own menu is closed. Restore UI for the screen-space panel.
        worldCanvas.gameObject.layer=0;
        foreach(var child in tabletPanel.GetComponentsInChildren<Transform>(true))child.gameObject.layer=vr?0:5;
        flatCollider.enabled=false;worldCollider.enabled=false;
        tabletPanel.SetParent(tabletCanvas.transform,false);
        tabletPanel.localScale=Vector3.one;tabletPanel.anchoredPosition=Vector2.zero;
        if(vr)
        {
            var head=player.GetTrackingData(VRCPlayerApi.TrackingDataType.Head);
            Vector3 forward=head.rotation*Vector3.forward;forward.y=0;
            if(forward.sqrMagnitude<.01f)forward=player.GetRotation()*Vector3.forward;
            Quaternion facing=Quaternion.LookRotation(forward.normalized);
            float scale=Mathf.Clamp(player.GetAvatarEyeHeightAsMeters()/1.6f,.4f,3f);
            tabletCanvas.transform.SetPositionAndRotation(head.position+facing*new Vector3(0,-.18f,.55f)*scale,facing);
            tabletCanvas.transform.localScale=Vector3.one*(.001f*scale);
            ((RectTransform)tabletCanvas.transform).sizeDelta=tabletPanel.sizeDelta;
        }
        else {tabletCanvas.transform.localScale=Vector3.one;ApplyFlatLayout();}
        lastPlayerPosition=player.GetPosition();isOpen=true;panelRoot.SetActive(true);tabletCollider.enabled=true;
        Refresh();
    }
    public void Close(){CancelVRCharge();isOpen=false;panelRoot.SetActive(false);flatCollider.enabled=false;worldCollider.enabled=false;}
    private void ApplyFlatLayout()
    {
        bool portrait=VRCCameraSettings.ScreenCamera!=null&&VRCCameraSettings.ScreenCamera.Aspect<1f;
        tabletScaler.referenceResolution=portrait?new Vector2(720,1280):new Vector2(1280,1000);
        launcherScaler.referenceResolution=tabletScaler.referenceResolution;
    }
    public void NewGame(){match._RequestNextRack();}
    public void NextTurn(){if(match.LocalHasOwnerRights())match._RequestForceNextTurn();}
    public void PreviousPage(){foreach(var board in boards)board._PreviousPage();}
    public void NextPage(){foreach(var board in boards)board._NextPage();}
    public void BeginPlacement(){match._RequestVRPlacement();}
    public void ToggleBallLabels(){golf.vr.ToggleBallLabels();Refresh();}
    public void SetPlacement()
    {
        if(!OwnPlacement())return;
        queuedValue=placementSlider.value;moveQueued=true;
    }
    private bool OwnPlacement()
    {return Utilities.IsValid(Networking.LocalPlayer)&&match.cuePlacementMode>0&&match.cuePlacementOwner==Networking.LocalPlayer.playerId;}
    public void ConfirmPlacement(){if(OwnPlacement()){moveQueued=false;match._FinishVRPlacement(placementSlider.value);}}
    public void CancelPlacement(){if(OwnPlacement()){moveQueued=false;match._CancelVRPlacement();}}
    public void Recall()
    {
        if(!golf.lobby.inGame||golf.lobby.spectating)return;
        var club=golf.lobby.putters[golf.lobby.selectedIndex].GetComponent<NocturnePutter>();
        if(club.gameObject.activeSelf)return;
        club.RecallIntoHand();if(club.IsEquipped())Close();
    }
    public void Drop()
    {if(golf.heldPutter!=null)golf.heldPutter.ReleasePutter();Refresh();}
    private void Refresh()
    {
        if(!Utilities.IsValid(player))return;
        bool keyboard=DesktopKeyboard();
        if(vrModeControl!=null)vrModeControl.SetActive(player.IsUserInVR());
        if(vrShotPanel!=null)vrShotPanel.SetActive(golf.VRChargeMode());
        if(vrModeLabel!=null)vrModeLabel.text=vrChargeMode?"Tir VR : bouton à charge":"Tir VR : putter manuel";
        if(vrLockButton!=null){vrLockButton.interactable=golf.IsReady()||golf.directionLocked;vrLockButton.GetComponentInChildren<TextMeshProUGUI>().text=golf.directionLocked?"Déverrouiller la visée":"Verrouiller la visée";}
        if(vrChargeButton!=null)vrChargeButton.interactable=golf.VRChargeMode()&&golf.IsReady()&&golf.directionLocked&&golf.ForwardAimValid();
        if(vrPowerMeter!=null)vrPowerMeter.SetValueWithoutNotify(vrCharging?golf.power:0f);
        float shownPower=vrCharging?golf.power:0f;
        if(powerBadgeLabel!=null)powerBadgeLabel.text="PUISSANCE "+Mathf.RoundToInt(shownPower*100)+" %";
        if(powerFill!=null)powerFill.color=shownPower<.5f?Color.Lerp(new Color(.18f,.90f,.66f),new Color(1f,.88f,.30f),shownPower*2f):Color.Lerp(new Color(1f,.88f,.30f),new Color(1f,.35f,.30f),(shownPower-.5f)*2f);
        if(vrPowerLabel!=null)vrPowerLabel.text=vrCharging?"PUISSANCE "+Mathf.RoundToInt(golf.power*100)+" % — relâcher pour tirer, auto à 100 %":"MAINTENIR POUR CHARGER";
        if(ballLabelsLabel!=null)ballLabelsLabel.text=(keyboard?"[6] ":"")+
            (golf.vr.showBallLabels?"Masquer les étiquettes des boules":"Afficher les étiquettes des boules");
        if(!labelsReady||keyboardLabels!=keyboard)
        {
            for(int i=0;i<shortcutLabels.Length;i++)shortcutLabels[i].text=keyboard?keyboardCaptions[i]:normalCaptions[i];
            keyboardLabels=keyboard;labelsReady=true;
        }
        turnLabel.text=match.turnStatus;
        bool own=match.CanShoot(player.playerId)&&golf.lobby.inGame;
        bool placing=OwnPlacement();
        placementButton.interactable=own&&!match.shotInProgress&&!placing&&match.GetCuePlacementMode()>0;
        placementPanel.SetActive(placing);
        if(placing)
        {
            if(!wasPlacing){queuedValue=match.GetCuePlacementValue();placementSlider.SetValueWithoutNotify(queuedValue);}
            placementLabel.text=match.cuePlacementMode==1?"LIGNE DE DÉPART • vers le triangle":"ÉLOIGNER DE LA BANDE • 5 à 50 cm";
            if(keyboard)placementLabel.text+="\n← / → : déplacer • Maj : précision";
        }
        wasPlacing=placing;if(!placing)moveQueued=false;
        masterButton.gameObject.SetActive(match.HasOwnerRights(player));
        masterButton.interactable=!match.shotInProgress&&!match.roundOver;
        var club=golf.lobby.putters[golf.lobby.selectedIndex].GetComponent<NocturnePutter>();
        bool available=golf.lobby.inGame&&!golf.lobby.spectating&&!club.gameObject.activeSelf;
        recallButton.interactable=available;
        recallLabel.color=available?new Color(.92f,1f,.96f):new Color(.55f,.65f,.62f);
        recallLabel.text=club.droppedWaiting?"Disponible dans "+Mathf.CeilToInt(Mathf.Max(0,club.disappearAt-Time.time))+" s":"Récupérer le putter";
        if(keyboard)recallLabel.text="[3] "+recallLabel.text;
        dropButton.interactable=golf.heldPutter!=null&&golf.heldPutter.IsEquipped();
        helpLabel.text=player.IsUserInVR()?"Gâchette derrière la tête : ouvrir / fermer\nPrise libre • Relâchez le grip pour poser le putter":"Fermez la tablette pour viser et tirer.\nLe putter posé disparaît après 5 secondes.";
        if(keyboard)helpLabel.text="[T] Fermer • Raccourcis actifs tablette ouverte\nTablette fermée : E verrouiller • F charger / tirer";
        if(golf.VRChargeMode())helpLabel.text="Tablette fermée : gâchette gauche = verrouiller\nGâchette droite : maintenir, relâcher pour tirer (auto à 100 %)";
    }
    void Update()
    {
        if(!Utilities.IsValid(player))player=Networking.LocalPlayer;
        if(!Utilities.IsValid(player))return;
        bool vr=player.IsUserInVR();launcher.SetActive(!vr);
        if(vrCharging)
        {
            if(!golf.VRChargeMode()||!golf.IsReady()||!golf.directionLocked||!golf.ForwardAimValid())CancelVRCharge();
            else
            {
                golf.power=Mathf.Clamp01(.1f+(Time.time-vrChargeStart)/1.6f);
                if(golf.power>=1f)
                {
                    // Full charge: fire automatically, no release needed.
                    // vrCharging=false first so the later trigger/button
                    // release is a no-op and cannot fire a second shot.
                    vrCharging=false;UpdateChargeHud();
                    golf.Strike(Mathf.Lerp(.35f,8f,1f));
                }
                else UpdateChargeHud();
            }
        }
        if(!vr)ApplyFlatLayout();
        if(isOpen&&(vr!=previousVR||(golf.puttStation!=null&&golf.puttStation.busy)))Close();
        PollKeyboard();
        if(isOpen&&vr){Vector3 position=player.GetPosition();tabletCanvas.transform.position+=position-lastPlayerPosition;lastPlayerPosition=position;}
        if(moveQueued&&OwnPlacement()&&Time.time>=nextMove){match._MoveVRCue(queuedValue);moveQueued=false;nextMove=Time.time+.13f;}
        if(Time.time>=nextRefresh){nextRefresh=Time.time+.1f;Refresh();}
    }
}
