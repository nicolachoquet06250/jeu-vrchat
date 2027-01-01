using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.SDK3.Components;
using VRC.Udon.Common;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class NocturnePutter : UdonSharpBehaviour
{
    public NocturneGolfController golf;
    public VRCPickup pickup;
    public Transform head;
    public Transform grip;
    public Transform visual;
    public Quaternion visualRestRotation = Quaternion.identity;
    [Header("Telescopic shaft — local deformation, replicated by ClubReplica")]
    public Transform shaftBone,headBone;
    public Vector3 shaftUpper,shaftTravel,headRestInVisual;
    public Vector3[] headSupportPoints;
    [Range(.05f,1f)] public float minimumShaftFraction=.12f;
    public float shaftFraction=1f;
    public float maximumShaftFraction=2f;
    public LayerMask groundLayers=(1<<0)|(1<<11);
    [Tooltip("VR only: fixed forward shaft inclination relative to the tracked hand, for a relaxed one-handed putting grip.")]
    [Range(-30f,30f)] public float vrNaturalGripTilt = 15f;
    public Vector3 animatedPosition;
    public Quaternion animatedRotation;
    public bool scriptedHeld;
    public bool animationHeld;
    public bool droppedWaiting;
    public float disappearAt;
    public int recallHand=1;
    private Rigidbody body;
    private bool savedKinematic;
    private Quaternion recallRotation;
    private float recallStarted;
    private bool restoreAfterNativeDrop;
    private VRCPlayerApi player;
    private Vector3 previousHead;
    private float previousTime;
    private float armedAt;
    private bool sampling;
    private float animationStart = -10f;

    void OnEnable()
    {
        player = Networking.LocalPlayer;
        ConfigureGrip();
        sampling = false;
        droppedWaiting=false;
        body=GetComponent<Rigidbody>();
        DisablePhysics();
        ResetShaftLength();
    }

    public void ConfigureGrip()
    {
        if (!Utilities.IsValid(player)) player = Networking.LocalPlayer;
        if (!Utilities.IsValid(player)) return;
        if(player.IsUserInVR())
        {
            pickup.orientation=VRC_Pickup.PickupOrientation.Any;
            pickup.AutoHold=VRC_Pickup.AutoHoldMode.No;
            pickup.ExactGrip=null;pickup.ExactGun=null;
            pickup.allowManipulationWhenEquipped=true;
            return;
        }
        pickup.orientation=VRC_Pickup.PickupOrientation.Grip;
        pickup.AutoHold=VRC_Pickup.AutoHoldMode.Yes;
        pickup.ExactGrip=grip;
        // Right hand on the grip. Latest requested orientation: with the hand
        // upright, the putter head points UP. Origin is the handle centre.
        // All three existing handles share this centreline (within 1 mm).
        grip.localPosition = new Vector3(.008f, -.055f, 0f);
        // Preserve the existing desktop/mobile attachment. VR returned above
        // with the SDK's free orientation and no alignment transform.
        Quaternion sdkGripFrame = Quaternion.Euler(0f, 0f, -90f);
        // ExactGrip is inverted by the SDK: -45 here adds +45 around the
        // equipped putter's own Y axis, without moving the palm contact point.
        grip.localRotation = Quaternion.AngleAxis(-45f, Vector3.up) * Quaternion.AngleAxis(180f, Vector3.forward) * sdkGripFrame;
        pickup.allowManipulationWhenEquipped = false;
    }

    public override void OnPickup()
    {
        if(scriptedHeld){scriptedHeld=false;restoreAfterNativeDrop=true;}
        droppedWaiting=false;
        player = Networking.LocalPlayer;
        ConfigureGrip();
        golf.heldPutter = this;
        golf.directionLocked = false;
        sampling = false; armedAt = Time.time + .45f;
        recallHand=pickup.currentHand==VRC_Pickup.PickupHand.Left?0:1;
    }

    public override void OnDrop()
    {
        if(restoreAfterNativeDrop&&body!=null){body.isKinematic=savedKinematic;restoreAfterNativeDrop=false;}
        DisablePhysics();
        if(animationHeld)
        {
            // Station/UI transitions can release the native pickup on clients.
            // Retain the selected club locally until the accepted swing ends.
            scriptedHeld=true;recallRotation=Quaternion.Euler(0,0,-90);
            recallStarted=Time.time;droppedWaiting=false;sampling=false;
            return;
        }
        if (golf.heldPutter == this) golf.ResetLocalAim();
        sampling = false;
        visual.localRotation = visualRestRotation;
        droppedWaiting=true;disappearAt=Time.time+5f;
    }

    public override void OnPickupUseDown()
    {
        if(golf.VRChargeMode())return;
        // Desktop UI clicks can also fire Use: reserve this shortcut for VR controllers.
        if(golf.tablet!=null&&(golf.tablet.isOpen||golf.tablet.HandBehindHead(recallHand)))return;
        if (Utilities.IsValid(player) && player.IsUserInVR() && Time.time >= armedAt) golf.ToggleDirectionLock();
    }

    public bool IsEquipped(){return pickup.IsHeld||scriptedHeld||animationHeld;}
    public void DisablePhysics()
    {
        if(body==null)body=GetComponent<Rigidbody>();
        if(!body.isKinematic){body.velocity=Vector3.zero;body.angularVelocity=Vector3.zero;}
        body.useGravity=false;body.isKinematic=true;
    }
    public void RecallForTurn()
    {
        player=Networking.LocalPlayer;
        if(!Utilities.IsValid(player)||!golf.lobby.inGame||golf.lobby.spectating||IsEquipped())return;
        var occupied=player.GetPickupInHand(recallHand==0?VRC_Pickup.PickupHand.Left:VRC_Pickup.PickupHand.Right);
        if(Utilities.IsValid(occupied))return;
        // A new turn may recall the dropped club before its five-second timeout.
        gameObject.SetActive(false);
        RecallIntoHand();
    }
    public void RecallIntoHand()
    {
        player=Networking.LocalPlayer;
        if(!Utilities.IsValid(player)||!golf.lobby.inGame||golf.lobby.spectating||gameObject.activeSelf)return;
        var occupied=player.GetPickupInHand(recallHand==0?VRC_Pickup.PickupHand.Left:VRC_Pickup.PickupHand.Right);
        if(Utilities.IsValid(occupied))return;
        gameObject.SetActive(true);
        body=GetComponent<Rigidbody>();savedKinematic=body.isKinematic;
        body.velocity=Vector3.zero;body.angularVelocity=Vector3.zero;body.isKinematic=true;
        scriptedHeld=true;droppedWaiting=false;recallStarted=Time.time;
        recallRotation=Quaternion.Euler(0,0,-90);
        if(player.IsUserInVR())recallRotation=Quaternion.LookRotation(Vector3.forward,Vector3.down);
        golf.heldPutter=this;golf.directionLocked=false;sampling=false;armedAt=Time.time+.45f;
        UpdateScriptedPose();
    }
    private void UpdateScriptedPose()
    {
        var hand=player.GetTrackingData(recallHand==0?VRCPlayerApi.TrackingDataType.LeftHand:VRCPlayerApi.TrackingDataType.RightHand);
        Quaternion rotation=hand.rotation*recallRotation;
        Vector3 position=hand.position-rotation*grip.localPosition;
        body.position=position;body.rotation=rotation;transform.SetPositionAndRotation(position,rotation);
    }
    private void EndScriptedHold()
    {
        if(scriptedHeld&&body!=null)body.isKinematic=savedKinematic;
        scriptedHeld=false;
    }
    public void ReleasePutter()
    {
        if(animationHeld&&golf.puttStation!=null)golf.puttStation.StopPutt();
        if(pickup.IsHeld){pickup.Drop();return;}
        if(!scriptedHeld)return;
        EndScriptedHold();OnDrop();
    }
    public override void InputDrop(bool value,UdonInputEventArgs args)
    {
        if(value&&animationHeld){ReleasePutter();return;}
        if(value&&scriptedHeld&&Time.time>recallStarted+.25f&&(!player.IsUserInVR()||(args.handType==HandType.LEFT?0:1)==recallHand))ReleasePutter();
    }
    public override void InputGrab(bool value,UdonInputEventArgs args)
    {if(!value&&scriptedHeld&&Utilities.IsValid(player)&&player.IsUserInVR()&&Time.time>recallStarted+.25f&&(args.handType==HandType.LEFT?0:1)==recallHand)ReleasePutter();}
    public override void InputUse(bool value,UdonInputEventArgs args)
    {if(value&&scriptedHeld&&(args.handType==HandType.LEFT?0:1)==recallHand)OnPickupUseDown();}
    void OnDisable(){animationHeld=false;EndScriptedHold();droppedWaiting=false;sampling=false;}
    public override void PostLateUpdate()
    {
        if(!Utilities.IsValid(player))return;
        if(golf.puttStation!=null&&golf.puttStation.busy)return;
        if(scriptedHeld)UpdateScriptedPose();
        if(IsEquipped()&&player.IsUserInVR()){UpdateTelescoping();SampleStroke();}
    }

    public void ResetShaftLength(){ApplyShaftLength(1f);sampling=false;}
    public void ApplyShaftLength(float fraction)
    {
        if(shaftBone==null||headBone==null)return;
        fraction=Mathf.Clamp(fraction,minimumShaftFraction,maximumShaftFraction);
        // A length adjustment is not a wrist stroke: remove its displacement
        // from the swept-contact sample so compression alone cannot hit a ball.
        previousHead+=visual.TransformVector(shaftTravel*(shaftFraction-fraction));
        shaftFraction=fraction;
        shaftBone.localScale=new Vector3(1f,fraction,1f);
        headBone.localPosition=shaftTravel*(1f-fraction);
        head.position=visual.TransformPoint(headRestInVisual+headBone.localPosition);
    }
    public void UpdateTelescoping()
    {
        if(shaftBone==null||headBone==null||headSupportPoints==null)return;
        Vector3 anchor=visual.TransformPoint(shaftUpper);
        Vector3 fullHead=visual.TransformPoint(headRestInVisual);
        Vector3 travel=visual.TransformVector(shaftTravel);
        float fraction=1f;
        RaycastHit support;
        Vector3 origin=new Vector3(fullHead.x,anchor.y+.1f,fullHead.z);
        float distance=Vector3.Distance(anchor,fullHead)*maximumShaftFraction+.3f;
        if(Physics.Raycast(origin,Vector3.down,out support,distance,groundLayers,QueryTriggerInteraction.Ignore)&&support.normal.y>.6f)
        {
            float lift=Vector3.Dot(travel,support.normal);
            if(lift>.05f)
            {
                float lowest=1000f;
                for(int i=0;i<headSupportPoints.Length;i++)
                    lowest=Mathf.Min(lowest,Vector3.Dot(visual.TransformPoint(headSupportPoints[i])-support.point,support.normal));
                fraction=Mathf.Clamp(1f-(.003f-lowest)/lift,minimumShaftFraction,maximumShaftFraction);
            }
        }
        ApplyShaftLength(fraction);
    }

    public void PlayStrokeFeedback() { animationStart = Time.time; }

    void LateUpdate()
    {
        if(animationHeld)return;
        if(droppedWaiting&&!IsEquipped()&&Time.time>=disappearAt){droppedWaiting=false;gameObject.SetActive(false);return;}
        if(scriptedHeld&&Utilities.IsValid(player))UpdateScriptedPose();
        if (!IsEquipped() || !Utilities.IsValid(player)) { sampling = false; return; }
        if (!player.IsUserInVR())
        {
            if(golf.puttStation!=null&&golf.puttStation.busy)return;
            float t = Time.time - animationStart;
            visual.localRotation = (t < .3f ? Quaternion.Euler(Mathf.Sin(t / .3f * Mathf.PI) * -18, 0, 0) : Quaternion.identity) * visualRestRotation;
        }
    }

    // Swept head contact catches a short wrist stroke even between rendered frames.
    public void SampleStroke()
    {
        if(golf.VRChargeMode()){sampling=false;return;}
        Vector3 current = head.position;
        float now = Time.time;
        float dt = now - previousTime;
        Vector3 displacement = current - previousHead;
        if (sampling && IsEquipped() && now >= armedAt && dt > .0001f && dt < .15f && displacement.sqrMagnitude < .36f && golf.IsReady() && golf.directionLocked && !(golf.tablet!=null&&golf.tablet.isOpen))
        {
            Vector3 segment = displacement;
            float t = segment.sqrMagnitude > .000001f ? Mathf.Clamp01(Vector3.Dot(golf.balls[0].position - previousHead, segment) / segment.sqrMagnitude) : 0;
            Vector3 closest = previousHead + segment * t;
            Vector3 velocity = displacement / dt; velocity.y = 0;
            float forwardSpeed = Vector3.Dot(velocity, golf.aimDirection);
            if (Vector3.Distance(closest, golf.balls[0].position) < golf.ballRadius+.04665f && forwardSpeed > .18f)
            {
                float strokeSpeed = forwardSpeed;
                // Use the Udon event bridge so this remains valid while the match
                // proxy is being regenerated after a scene rebuild.
                if (golf.match != null) golf.match.SendCustomEvent("NotifyPutterContact");
                golf.Strike(Mathf.Clamp(strokeSpeed * 2.6f, .35f, 8f));
                armedAt = now + .65f;
            }
        }
        previousHead = current; previousTime = now; sampling = true;
    }
}
