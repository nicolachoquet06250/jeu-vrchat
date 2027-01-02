using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using VRC.SDKBase;
using VRC.SDK3.Components;
using VRC.SDK3.Rendering;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class NocturneGolfController : UdonSharpBehaviour
{
    public NocturneLobbyController lobby;
    public NocturneMatchState match;
    public NocturneMobileControls mobile;
    public NocturneVRController vr;
    public NocturnePuttStation puttStation;
    public NocturneTablet tablet;
    public Rigidbody[] balls;
    public VRCObjectSync[] ballSync;
    public Transform[] ballHomes;
    public LineRenderer aimLine;
    public Transform controls;
    public GameObject desktopButtons;
    public Button[] actionButtons;
    public TextMeshProUGUI statusLabel;
    public TextMeshProUGUI powerLabel;
    public NocturnePutter heldPutter;
    public bool directionLocked;
    public Vector3 aimDirection = Vector3.left;
    public float power = .35f;
    public float ballRadius=.0427f;
    public bool VRChargeMode(){return tablet!=null&&tablet.vrChargeMode&&Utilities.IsValid(Networking.LocalPlayer)&&Networking.LocalPlayer.IsUserInVR();}
    public int shotCount;
    public Vector3 lastShotDirection;
    public float lastShotSpeed;
    private Vector3 lockBallPosition;
    private VRCPlayerApi player;
    private bool charging;
    private float chargeStart;
    public GameObject desktopChargeHud;
    public Image desktopChargeHudFill;
    public TextMeshProUGUI desktopChargeHudLabel;
    private void UpdateDesktopChargeHud()
    {
        if(desktopChargeHud==null)return;
        bool show=charging&&Utilities.IsValid(player)&&!player.IsUserInVR()&&
            (mobile==null||!mobile.touchControls);
        desktopChargeHud.SetActive(show);
        if(!show)return;
        float shown=Mathf.Clamp01(power);
        if(desktopChargeHudFill!=null)
        {
            ((RectTransform)desktopChargeHudFill.transform).anchorMax=new Vector2(shown,1f);
            desktopChargeHudFill.color=shown<.5f?Color.Lerp(new Color(.18f,.90f,.66f),new Color(1f,.88f,.30f),shown*2f):Color.Lerp(new Color(1f,.88f,.30f),new Color(1f,.35f,.30f),(shown-.5f)*2f);
        }
        if(desktopChargeHudLabel!=null)desktopChargeHudLabel.text=Mathf.RoundToInt(shown*100)+" %";
    }
    private float nextShotTime;
    private float nextStatusTime;
    private bool wasPlaying;
    private bool panelInitialized;
    private Vector3 panelBallPosition;

    void Start()
    {
        player = Networking.LocalPlayer;
        aimLine.enabled = false;
        controls.gameObject.SetActive(false);
    }

    public bool IsReady()
    {
        if (!Utilities.IsValid(player)) player = Networking.LocalPlayer;
        if (!Utilities.IsValid(player) || !lobby.inGame || (!VRChargeMode()&&(heldPutter == null || !heldPutter.IsEquipped()))) return false;
        return IsTableReady();
    }
    private bool IsTableReady()
    {
        if(!Utilities.IsValid(player))player=Networking.LocalPlayer;
        if(!Utilities.IsValid(player)||!lobby.inGame||lobby.spectating)return false;
        if (match != null && !match.CanShoot(player.playerId)) return false;
        if (match != null && match.cuePlacementMode>0) return false;
        if (Time.time < nextShotTime || balls[0].position.y < lobby.clothHeight - .04f) return false;
        Vector3 delta = player.GetPosition() - balls[0].position; delta.y = 0;
        if (delta.sqrMagnitude > 2.1f * 2.1f) return false;
        for (int i = 0; i < balls.Length; i++)
            if (balls[i].position.y >= lobby.clothHeight - .04f && balls[i].velocity.sqrMagnitude > .0025f) return false;
        return true;
    }

    public void ToggleDirectionLock()
    {
        if(puttStation!=null&&puttStation.busy)return;
        // Unlocking must always work, even after walking away from the cue:
        // otherwise a stale locked direction fires on return.
        if (!directionLocked && !IsReady()) return;
        if (!directionLocked) UpdateAim();
        directionLocked = !directionLocked;
        lockBallPosition = balls[0].position;
        RefreshStatus();
    }

    private void UpdateAim()
    {
        Vector3 forward = player.GetTrackingData(VRCPlayerApi.TrackingDataType.Head).rotation * Vector3.forward;
        if (mobile != null && mobile.touchControls && VRCCameraSettings.ScreenCamera != null)
            forward = VRCCameraSettings.ScreenCamera.Forward;
        forward.y = 0;
        if (forward.sqrMagnitude > .01f) aimDirection = forward.normalized;
    }

    public bool CanAct()
    { return lobby.inGame && Utilities.IsValid(Networking.LocalPlayer) && match != null && match.CanShoot(Networking.LocalPlayer.playerId); }
    public void MorePower() { if (!CanAct()) return; power = Mathf.Clamp(power + .1f, .1f, 1f); RefreshStatus(); }
    public void LessPower() { if (!CanAct()) return; power = Mathf.Clamp(power - .1f, .1f, 1f); RefreshStatus(); }

    public void ShootDesktop()
    {
        if (!Utilities.IsValid(player)) player = Networking.LocalPlayer;
        if (!Utilities.IsValid(player) || player.IsUserInVR() || !IsReady()) return;
        if (!directionLocked) return;
        Strike(Mathf.Lerp(.35f, 8f, power));
    }

    public bool ForwardAimValid()
    {
        Vector3 direction = aimDirection; direction.y = 0;
        if (!match.cueForwardOnly || ballHomes == null || ballHomes.Length == 0) return true;
        return direction.x * Mathf.Sign(-ballHomes[0].position.x) > .001f;
    }

    public void Strike(float speed)
    {
        if (!IsReady() || !directionLocked)
        {
            Debug.Log("[NOCTURNE] Tir bloqué : IsReady()=" + IsReady() + " | directionLocked=" + directionLocked);
            return;
        }

        if(!player.IsUserInVR() && puttStation!=null)
        {
              Debug.Log("[NOCTURNE] PuttStation detected, using PlayPutt instead of SubmitShot");
              // Use the controller which validated this shot, including when a
              // station's serialized reverse reference is missing or stale.
              puttStation.golf = this;
              puttStation.PlayPutt(speed);
            return;
        }

        Debug.Log("[NOCTURNE] PuttStation not detected, using SubmitShot");
        SubmitShot(aimDirection,speed);
    }

    public void SubmitPreparedShot()
    {
        // Revalidate turn, cue and physics, not pickup/input state which the
        // native station may change after the user already accepted the shot.
        if(puttStation==null||!puttStation.CanSubmitPreparedShot())return;
        if(!IsTableReady()){Debug.LogWarning("[PUTT] Contact rejected: turn, placement, distance or moving balls");return;}
        Vector3 direction=puttStation.shotDirection;direction.y=0;direction.Normalize();
        if(direction.sqrMagnitude<.5f||(match.cueForwardOnly&&direction.x*Mathf.Sign(-ballHomes[0].position.x)<=.001f))return;
        puttStation.shotSubmitted=true;nextShotTime=Time.time+.25f;
        Debug.Log("[PUTT] 20 submitting cached shot at animation contact");
        match._RequestShot(direction,Mathf.Clamp(puttStation.shotSpeed,.25f,8f));
    }

    private void SubmitShot(Vector3 requestedDirection,float speed)
    {
        if (!IsReady() || !directionLocked) return;
        Vector3 direction = requestedDirection; direction.y = 0; direction.Normalize();
        if(!ForwardAimValid()) { aimLine.enabled=false; return; }
        nextShotTime = Time.time + .25f;
        match._RequestShot(direction, Mathf.Clamp(speed,.25f,8f));
    }

    public void _AcceptNetworkShot()
    {
        lastShotDirection = match.shotDirection; lastShotSpeed = match.shotSpeed; shotCount++;
        directionLocked = false; charging = false; UpdateDesktopChargeHud(); nextShotTime = Time.time + .65f;
        if (heldPutter != null)
        {
            heldPutter.PlayStrokeFeedback();
            if (player.IsUserInVR()&&!heldPutter.scriptedHeld) player.PlayHapticEventInHand(heldPutter.pickup.currentHand, .06f, .4f, .6f);
        }
        RefreshStatus();
    }

    public void ResetLocalAim()
    {
        if(puttStation!=null)puttStation.StopPutt();
        directionLocked = false; charging = false; UpdateDesktopChargeHud(); heldPutter = null;
        aimLine.enabled = false; controls.gameObject.SetActive(false);
        panelInitialized = false;
    }

    // Recovery only replaces the white ball. Colored balls remain in their pockets.
    public void RecoverCueBall()
    {
        if(vr!=null) vr.BeginPlacement();
        directionLocked = false;
    }

    void Update()
    {
        if (!Utilities.IsValid(player)) player = Networking.LocalPlayer;
        if (!Utilities.IsValid(player)) return;
        if (!lobby.inGame)
        {
            if (wasPlaying) ResetLocalAim();
            charging=false;UpdateDesktopChargeHud();
            wasPlaying = false; return;
        }
        wasPlaying = true;
        bool equipped = VRChargeMode()||(heldPutter != null && heldPutter.IsEquipped());
        bool ready = IsReady();
        bool canAct = CanAct();
        if (!canAct) { directionLocked = false; charging = false; }
        bool preparing=puttStation!=null&&puttStation.busy;
        for (int i = 0; i < actionButtons.Length; i++) actionButtons[i].interactable = canAct&&!preparing;
        if (directionLocked && (!equipped || Vector3.Distance(lockBallPosition, balls[0].position) > .06f)) directionLocked = false;
        if (!directionLocked && ready) UpdateAim();
        bool vr = player.IsUserInVR();
        controls.gameObject.SetActive(false);
        desktopButtons.SetActive(!vr);
        // A stationary panel beside the ball remains clickable; it does not follow the user's gaze.
        if (Time.time >= nextStatusTime)
        {
            if (!panelInitialized || Vector3.Distance(panelBallPosition, balls[0].position) > .1f)
            {
                Vector3 side = Vector3.Cross(Vector3.up, aimDirection);
                controls.position = new Vector3(balls[0].position.x, lobby.clothHeight + .75f, balls[0].position.z) + side * .85f;
                panelBallPosition = balls[0].position; panelInitialized = true;
            }
            Vector3 facing = controls.position - player.GetPosition(); facing.y = 0;
            if (facing.sqrMagnitude > .01f) controls.rotation = Quaternion.LookRotation(facing, Vector3.up);
            nextStatusTime = Time.time + .15f;
            RefreshStatus();
        }
        aimLine.enabled = equipped && ready && (!match.cueForwardOnly || ForwardAimValid());
        if (aimLine.enabled)
        {
            Vector3 start = balls[0].position + Vector3.up * .01f;
            Vector3 end = start + aimDirection * 3f;
            aimLine.SetPosition(0, start); aimLine.SetPosition(1, end);
            aimLine.startColor = aimLine.endColor = directionLocked ? new Color(1f,.72f,.20f) : new Color(.2f,.95f,.7f);
        }
        if (preparing || vr || (tablet!=null&&tablet.isOpen) || (mobile != null && (mobile.touchControls||!mobile.CanUseHud()))) { charging=false; UpdateDesktopChargeHud(); return; }
        if (Input.GetKeyDown(KeyCode.E)) ToggleDirectionLock();
        if (Input.GetKeyDown(KeyCode.F) && ready && directionLocked) { charging = true; chargeStart = Time.time; power=.1f; }
        if (charging)
        {
            if (!ready || !directionLocked) { charging = false; UpdateDesktopChargeHud(); return; }
            power = Mathf.Clamp01(.1f + (Time.time - chargeStart) / 1.6f);
            if (power >= 1f)
            {
                // Full charge: fire automatically, no F release needed.
                // charging=false first so the later release is a no-op.
                charging = false; UpdateDesktopChargeHud(); ShootDesktop();
            }
            else if (Input.GetKeyUp(KeyCode.F)) { charging = false; UpdateDesktopChargeHud(); ShootDesktop(); }
            else UpdateDesktopChargeHud();
        }
        else UpdateDesktopChargeHud();
    }

    void FixedUpdate()
    {
        // Rolling resistance, independent of rendering frequency and applied only by the ball owner.
        for (int i = 0; i < balls.Length; i++)
        {
            Rigidbody ball = balls[i];
            if (!Networking.IsOwner(ball.gameObject) || ball.IsSleeping()) continue;
            if (ball.position.y < lobby.clothHeight - .04f) continue;
            Vector3 v = ball.velocity;
            if (Mathf.Abs(v.y) < .12f && ball.position.y < lobby.clothHeight + ballRadius+.008f)
            {
                Vector3 planar = new Vector3(v.x, 0, v.z);
                planar = Vector3.MoveTowards(planar, Vector3.zero, .38f * Time.fixedDeltaTime);
                ball.velocity = new Vector3(planar.x, v.y, planar.z);
                if (planar.sqrMagnitude < .0001f && Mathf.Abs(v.y) < .02f && Physics.Raycast(ball.position, Vector3.down, ballRadius+.01f, 1))
                { ball.angularVelocity = Vector3.zero; ball.Sleep(); }
            }
        }
    }

    private void RefreshStatus()
    {
        if (powerLabel != null) powerLabel.text = "PUISSANCE  " + Mathf.RoundToInt(power * 100f) + " %";
        if (statusLabel == null) return;
        if (match != null && Utilities.IsValid(player) && !match.CanShoot(player.playerId)) { statusLabel.text = match.roundOver ? match.roundStatus : match.turnStatus; return; }
        if (balls[0].position.y < lobby.clothHeight - .04f) { statusLabel.text = "Balle blanche empochée • Replacez-la"; return; }
        if (heldPutter == null || !heldPutter.IsEquipped()) { statusLabel.text = "Cliquez sur votre putter pour le prendre"; return; }
        if (!IsReady()) { statusLabel.text = "Attendez l'arrêt des balles • Restez près de la blanche"; return; }
        statusLabel.text = directionLocked ? "DIRECTION VERROUILLÉE • Prêt à tirer" : "Visez, puis verrouillez la direction";
    }
}
