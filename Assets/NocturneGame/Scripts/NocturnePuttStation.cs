using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.SDK3.Components;
using VRCStation=VRC.SDK3.Components.VRCStation;

// Adapted from the user's AnimationStation: locked shot -> stance -> contact -> exit.
// One station is sufficient because the match permits only one shooter at a time.
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class NocturnePuttStation : UdonSharpBehaviour
{
    public NocturneGolfController golf;
    public VRCStation station;
    public Transform returnPoint;
    public float distanceFromBall=.55f;
    public float contactTime=1.6f;
    public float animationDuration=2.5f;
    public Camera shotCamera;
    public GameObject shotScreen;
    public UnityEngine.UI.RawImage shotImage;
    public AnimationCurve swing;
    public RuntimeAnimatorController normalController, reverseController;
    [UdonSynced] public bool reverseStance;
    public bool cameraActive;
    private NocturnePutter club;
    private Vector3 visualPosition;
    private Quaternion visualRotation;
    private Vector3 headOffset;
    private int cameraFrame;
    [UdonSynced] public Vector3 stationPosition;
    [UdonSynced] public Quaternion stationRotation=Quaternion.identity;
    [UdonSynced] public int posePlayerId;
    [UdonSynced] public double leaseUntil;
    public bool busy, entered, contactSent;
    public bool shotSubmitted;
    public Vector3 shotDirection;
    public float shotSpeed;
    private Vector3 cueStart;
    private float requestedAt, enteredAt;
    private int gameNumber;
    private VRCPlayerApi player;
    private Vector3 originalPosition;
    private Quaternion originalRotation;

    void Start()
    {
        Debug.Log("[PUTT] Presentation reference recovery v3");
        if(ResolveStationReferences())ResolvePresentationReferences();
    }

    private bool ResolveStationReferences()
    {
        // Resolve on the actual client instance too: an Inspector reference
        // can be missing even though the station and its child still exist.
        if (!Utilities.IsValid(station))
        {
            station = GetComponent<VRCStation>();
            if (Utilities.IsValid(station)) Debug.Log("[PUTT] Recovered local VRCStation");
        }
        if (!Utilities.IsValid(returnPoint))
        {
            returnPoint = transform.Find("Original_Player_Pose");
            if (Utilities.IsValid(returnPoint)) Debug.Log("[PUTT] Recovered Original_Player_Pose");
        }
        if (!Utilities.IsValid(station))
        { Debug.LogError("[PUTT] Missing VRCStation component on " + gameObject.name); return false; }
        if (!Utilities.IsValid(returnPoint))
        { Debug.LogError("[PUTT] Missing Original_Player_Pose child on " + gameObject.name); return false; }
        station.stationEnterPlayerLocation = transform;
        station.stationExitPlayerLocation = returnPoint;
        return true;
    }

    private bool ResolvePresentationReferences()
    {
        if(!Utilities.IsValid(shotCamera))
        {
            Transform child=transform.Find("Putt_Third_Person_Camera");
            if(Utilities.IsValid(child))shotCamera=child.GetComponent<Camera>();
        }
        if(!Utilities.IsValid(shotScreen))
        {
            Transform child=transform.Find("Putt_Third_Person_Screen");
            if(Utilities.IsValid(child))shotScreen=child.gameObject;
        }
        if(!Utilities.IsValid(shotImage))
        {
            Transform child=transform.Find("Putt_Third_Person_Screen/Camera_View");
            if(Utilities.IsValid(child))shotImage=child.GetComponent<UnityEngine.UI.RawImage>();
        }
        // Keep native Animator references as well as Udon fields. Recover the
        // asset references before assigning anything to the actual station.
        if(!Utilities.IsValid(normalController))
        {
            Transform child=transform.Find("Putt_Controller_Normal");
            if(Utilities.IsValid(child))
            {
                Animator holder=child.GetComponent<Animator>();
                if(Utilities.IsValid(holder))normalController=holder.runtimeAnimatorController;
            }
        }
        if(!Utilities.IsValid(reverseController))
        {
            Transform child=transform.Find("Putt_Controller_Reverse");
            if(Utilities.IsValid(child))
            {
                Animator holder=child.GetComponent<Animator>();
                if(Utilities.IsValid(holder))reverseController=holder.runtimeAnimatorController;
            }
        }
        if(swing==null)Debug.Log("[PUTT] Using built-in swing timing");
        if(!Utilities.IsValid(normalController)||!Utilities.IsValid(reverseController))
        {Debug.LogError("[PUTT] Missing animation controller assets");return false;}
        if(!Utilities.IsValid(shotCamera)||!Utilities.IsValid(shotScreen)||!Utilities.IsValid(shotImage))
        {Debug.LogError("[PUTT] Missing camera/view objects in station hierarchy");return false;}
        if(!Utilities.IsValid(shotCamera.targetTexture))
        {Debug.LogError("[PUTT] Missing camera RenderTexture");return false;}
        shotImage.texture=shotCamera.targetTexture;
        return true;
    }

    public void PlayPutt(float speed)
    {
        Debug.Log("[PUTT] 01 ENTER");

        player = Networking.LocalPlayer;

        Debug.Log("[PUTT] 02 LocalPlayer");

        // Keep each guard separate: a device log must identify the failing
        // external Udon call, rather than stop at one compound expression.
        if (busy) { Debug.Log("[PUTT] BLOCKED: already preparing"); return; }
        if (!Utilities.IsValid(player)) { Debug.Log("[PUTT] BLOCKED: no local player"); return; }
        Debug.Log("[PUTT] 02a IsUserInVR");
        if (player.IsUserInVR()) { Debug.Log("[PUTT] BLOCKED: VR uses physical stroke"); return; }
        if (!Utilities.IsValid(golf)) { Debug.LogError("[PUTT] Invalid golf controller reference"); return; }
        if (!Utilities.IsValid(golf.lobby) || !Utilities.IsValid(golf.match)
            || golf.balls == null || golf.balls.Length == 0 || !Utilities.IsValid(golf.balls[0]))
        { Debug.LogError("[PUTT] Invalid lobby, match or cue reference"); return; }
        if (!ResolveStationReferences() || !ResolvePresentationReferences()) return;
        Debug.Log("[PUTT] 02b IsReady");
        if (!golf.IsReady()) { Debug.Log("[PUTT] BLOCKED: not ready"); return; }
        Debug.Log("[PUTT] 02c directionLocked");
        if (!golf.directionLocked) { Debug.Log("[PUTT] BLOCKED: aim not locked"); return; }
        Debug.Log("[PUTT] 02d ForwardAimValid");
        if (!golf.ForwardAimValid()) { Debug.Log("[PUTT] BLOCKED: backward opening shot"); return; }

        Debug.Log("[PUTT] 03 checks OK");

        if (
            posePlayerId != 0 &&
            posePlayerId != player.playerId &&
            leaseUntil > Networking.GetServerTimeInSeconds() &&
            Utilities.IsValid(VRCPlayerApi.GetPlayerById(posePlayerId))
        )
            return;

        Debug.Log("[PUTT] 04 lease OK");

        Vector3 direction = golf.aimDirection;
        direction.y = 0;

        if (direction.sqrMagnitude < .001f)
            return;

        direction.Normalize();

        Debug.Log("[PUTT] 05 direction OK");

        Vector3 side = Vector3.Cross(Vector3.up, direction);

        Vector3 position =
            golf.balls[0].position +
            side * distanceFromBall;

        bool reverse = !SafePosition(position);

        if (reverse)
            position =
                golf.balls[0].position -
                side * distanceFromBall;

        if (!SafePosition(position))
        {
            // Neither stance fits (cue ball close to a rail, aiming along
            // the table, so both stances keep the ball's out-of-bounds
            // coordinate): pull the stance back inside the safe bounds
            // instead of silently dropping a valid shot. The shot itself
            // uses shotDirection/shotSpeed, so gameplay is unchanged.
            position.x = Mathf.Clamp(position.x, -7.29f, 7.29f);
            position.z = Mathf.Clamp(position.z, -3.49f, 3.49f);
        }

        position.y = golf.lobby.clothHeight + .01f;

        Vector3 look = golf.balls[0].position - position;
        look.y = 0;

        Debug.Log("[PUTT] 06 position OK");

        Networking.SetOwner(player, gameObject);

        Debug.Log("[PUTT] 07 SetOwner OK");

        if (!Networking.IsOwner(gameObject))
            return;

        originalPosition = player.GetPosition();
        originalRotation = player.GetRotation();

        Debug.Log("[PUTT] 08 player pose OK");

        reverseStance = reverse;

        if (station == null)
        {
            Debug.LogError("[PUTT] station == null");
            return;
        }

        Debug.Log("[PUTT] 09 station OK");

        station.animatorController =
            reverseStance
                ? reverseController
                : normalController;

        Debug.Log("[PUTT] 10 animator OK");

        stationPosition = position;

        stationRotation = Quaternion.LookRotation(
            look.normalized,
            Vector3.up
        );

        posePlayerId = player.playerId;
        leaseUntil =
            Networking.GetServerTimeInSeconds() + 5;

        transform.SetPositionAndRotation(
            stationPosition,
            stationRotation
        );

        Debug.Log("[PUTT] 11 station positioned");

        if (returnPoint == null)
        {
            Debug.LogError("[PUTT] returnPoint == null");
            return;
        }

        returnPoint.SetPositionAndRotation(
            originalPosition,
            originalRotation
        );

        Debug.Log("[PUTT] 12 returnPoint OK");

        RequestSerialization();

        Debug.Log("[PUTT] 13 serialization OK");

        shotDirection = direction;
        shotSpeed = Mathf.Clamp(speed, .25f, 8f);
        cueStart = golf.balls[0].position;

        gameNumber = golf.match.gameNumber;

        busy = true;
        entered = false;
        contactSent = false;
        shotSubmitted = false;
        requestedAt = Time.time;

        Debug.Log("[PUTT] 14 state OK");

        club = golf.heldPutter;

        Debug.Log(
            "[PUTT] club=" + Utilities.IsValid(club) +
            " visual=" +
            (Utilities.IsValid(club) && Utilities.IsValid(club.visual)) +
            " head=" +
            (Utilities.IsValid(club) && Utilities.IsValid(club.head))
        );

        if (
            !Utilities.IsValid(club) ||
            !Utilities.IsValid(club.visual) ||
            !Utilities.IsValid(club.head)
        )
        {
            Debug.LogError("[PUTT] invalid club references");
            ClearState();
            return;
        }

        club.ResetShaftLength();
        visualPosition = club.visual.localPosition;
        visualRotation = club.visual.localRotation;
        headOffset = club.head.localPosition;
        club.animationHeld=true;

        Debug.Log("[PUTT] 15 club OK");

        if(!BeginCamera()){ClearState();return;}

        Debug.Log("[PUTT] 16 camera OK");

        cameraFrame = Time.frameCount;

        Debug.Log("[PUTT] 17 FIN");
    }
    private bool SafePosition(Vector3 position)
    { return Mathf.Abs(position.x)<7.3f&&Mathf.Abs(position.z)<3.5f; }
    public override void OnDeserialization()
    {
        if(!Networking.IsOwner(gameObject))
        {
            if(!ResolveStationReferences()||!ResolvePresentationReferences())return;
            transform.SetPositionAndRotation(stationPosition,stationRotation);
            station.animatorController=reverseStance?reverseController:normalController;
        }
    }
    public override bool OnOwnershipRequest(VRCPlayerApi requestingPlayer,VRCPlayerApi requestedOwner)
    {
        return Utilities.IsValid(requestingPlayer)&&Utilities.IsValid(requestedOwner)&&requestingPlayer.playerId==requestedOwner.playerId
            &&golf.match.CanShoot(requestingPlayer.playerId)
            &&(posePlayerId==0||posePlayerId==requestingPlayer.playerId||leaseUntil<=Networking.GetServerTimeInSeconds()||!Utilities.IsValid(VRCPlayerApi.GetPlayerById(posePlayerId)));
    }
    public override void OnStationEntered(VRCPlayerApi who)
    {
        if(!Utilities.IsValid(who)||!who.isLocal)return;
        if(!busy||who.IsUserInVR()){station.ExitStation(who);return;}
        entered=true;enteredAt=Time.time;
        Debug.Log("[PUTT] 18 station entered; controller="+station.animatorController.name);
    }
    public override void OnStationExited(VRCPlayerApi who)
    { if(Utilities.IsValid(who)&&who.isLocal)ClearState(); }
    public override void OnPlayerRespawn(VRCPlayerApi who)
    { if(Utilities.IsValid(who)&&who.isLocal)StopPutt(); }
    void Update()
    {
        if(!busy)return;
        if(!Utilities.IsValid(player)||player.IsUserInVR()||!golf.lobby.inGame||golf.lobby.spectating||golf.match.gameNumber!=gameNumber
            ||!Networking.IsOwner(gameObject)||!Utilities.IsValid(club)||!club.gameObject.activeInHierarchy||Time.time-requestedAt>4f)
        {StopPutt();return;}
        if(!entered)
        {
            if(Time.time-requestedAt>1f){StopPutt();return;}
            if(Time.frameCount>cameraFrame+1&&Time.time-requestedAt>=.15f)station.UseStation(player);
            return;
        }
        if(!contactSent)
        {
            if(!golf.match.CanShoot(player.playerId)||golf.match.cuePlacementMode!=0||Vector3.Distance(golf.balls[0].position,cueStart)>.02f)
            {StopPutt();return;}
            if(Time.time-enteredAt>=contactTime)
            {
                contactSent=true;
                Debug.Log("[PUTT] 19 animation contact");
                golf.SubmitPreparedShot();
            }
        }
        if(Time.time-enteredAt>=animationDuration)StopPutt();
    }
    public void StopPutt()
    {
        bool exit=entered;ClearState();
        if(exit&&Utilities.IsValid(player)&&Utilities.IsValid(station))station.ExitStation(player);
    }
    public bool CanSubmitPreparedShot()
    {
        return busy&&entered&&contactSent&&!shotSubmitted&&Utilities.IsValid(player)&&!player.IsUserInVR()
            &&posePlayerId==player.playerId&&Networking.IsOwner(gameObject)&&golf.match.gameNumber==gameNumber
            &&golf.lobby.inGame&&!golf.lobby.spectating&&Utilities.IsValid(club)&&club.gameObject.activeInHierarchy
            &&Time.time-enteredAt>=contactTime&&Vector3.Distance(golf.balls[0].position,cueStart)<=.02f;
    }
    private void ClearState()
    {
        if(club!=null){club.animationHeld=false;club.visual.localPosition=visualPosition;club.visual.localRotation=visualRotation;club=null;}
        if(shotCamera!=null)shotCamera.enabled=false;
        if(shotScreen!=null)shotScreen.SetActive(false);
        cameraActive=false;
        busy=false;entered=false;contactSent=false;shotSubmitted=false;
        if(Networking.IsOwner(gameObject)){posePlayerId=0;leaseUntil=0;RequestSerialization();}
    }
    private bool BeginCamera()
    {
        if (shotCamera == null || shotScreen == null)
        {
            Debug.Log("[PUTT] BeginCamera ignoré : shotCamera ou shotScreen null");
            return false;
        }

        Debug.Log("[PUTT] BeginCamera 01");

        float aspect = 16f / 9f;

        var screenCamera = VRC.SDK3.Rendering.VRCCameraSettings.ScreenCamera;

        Debug.Log(
            "[PUTT] ScreenCamera valid=" +
            Utilities.IsValid(screenCamera)
        );

        if (Utilities.IsValid(screenCamera))
        {
            aspect = screenCamera.Aspect;

            if (aspect < .1f)
                aspect = 16f / 9f;
        }

        Debug.Log("[PUTT] BeginCamera aspect=" + aspect);

        int height = aspect < 1f ? 960 : 540;
        int width = Mathf.RoundToInt(height * aspect);

        width = Mathf.Clamp(width, 320, 1280);

        Debug.Log("[PUTT] target size=" + width + "x" + height);

        RenderTexture rt = shotCamera.targetTexture;

        if (rt == null)
        {
            Debug.LogError("[PUTT] shotCamera.targetTexture == null");
            return false;
        }

        Debug.Log(
            "[PUTT] current RT=" +
            rt.width + "x" + rt.height
        );

        if (rt.width != width || rt.height != height)
        {
            rt.Release();
            rt.width = width;
            rt.height = height;
            rt.Create();
        }

        shotCamera.aspect = aspect;

        Vector3 focus =
            stationPosition +
            Vector3.up * .65f +
            transform.forward * .22f;

        Vector3 offset =
            -shotDirection * 2.1f +
            Vector3.up * .8f;

        if (aspect < 1f)
            offset *= 1.35f;

        shotCamera.transform.SetPositionAndRotation(
            focus + offset,
            Quaternion.LookRotation(-offset, Vector3.up)
        );

        shotCamera.enabled = true;
        shotScreen.SetActive(true);
        cameraActive = true;

        Debug.Log("[PUTT] BeginCamera FIN");
        return true;
    }
    public override void PostLateUpdate()
    {
        if(!busy||!entered||club==null)return;
        // The SDK normally puts a desktop pickup in front of the view. Present
        // the selected existing model at the animated hands instead, without
        // changing its mesh, grab configuration or VR behaviour.
        float angle=EvaluateSwing(Time.time-enteredAt)*(reverseStance?-1:1);
        Quaternion rock=Quaternion.AngleAxis(angle,transform.forward);
        Vector3 headPosition=cueStart-shotDirection*.065f+Vector3.up*.95f+rock*(Vector3.down*.95f);
        Quaternion rotation=rock*Quaternion.LookRotation(shotDirection,Vector3.up-transform.forward*.55f);
        Vector3 origin=headPosition-rotation*headOffset;
        // Turn only the club around the grip-to-head axis. The model's local
        // Y is not its shaft: keep both the grip and contact point fixed.
        Vector3 gripPosition=origin+rotation*club.grip.localPosition;
        Vector3 shaftAxis=(headOffset-club.grip.localPosition).normalized;
        rotation=rotation*Quaternion.AngleAxis(180f,shaftAxis);
        origin=gripPosition-rotation*club.grip.localPosition;
        club.visual.SetPositionAndRotation(origin+rotation*visualPosition,rotation*visualRotation);
        club.animatedPosition=origin;club.animatedRotation=rotation;
    }
    private float EvaluateSwing(float time)
    {
        if(swing!=null)return swing.Evaluate(time);
        // Hermite interpolation of the baked clip's clamped keys. Constructing
        // AnimationCurve from Keyframe[] is not exposed to Udon on clients.
        if(time<=.7f)return 0f;
        if(time<1.3f)
        {
            float t=(time-.7f)/.6f;
            return -14f*t*t*(3f-2f*t);
        }
        if(time<1.6f)
        {
            float t=(time-1.3f)/.3f;
            return -14f*(2f*t*t*t-3f*t*t+1f)+(t*t*t-t*t)*.3f*42.666668f;
        }
        if(time<2.05f)
        {
            float t=(time-1.6f)/.45f;
            return (t*t*t-2f*t*t+t)*.45f*42.666668f+18f*(-2f*t*t*t+3f*t*t);
        }
        return 18f;
    }
    void OnDisable(){StopPutt();}
}
