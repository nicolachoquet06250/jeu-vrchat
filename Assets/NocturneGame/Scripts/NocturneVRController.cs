using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using VRC.SDKBase;
using VRC.SDK3.Rendering;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class NocturneVRController : UdonSharpBehaviour
{
    public NocturneGolfController golf;
    public NocturneMatchState match;
    public GameObject woodHousings;
    public Transform cueArrow;
    public Transform[] ballVisuals, ballLabels;
    public bool showBallLabels=true;
    public LineRenderer[] labelLeaders;
    public Vector3[] meshCenters;
    public GameObject[] boardControls, placementControls, boardRules;
    public Button[] recoverButtons;
    public Slider[] placementSliders;
    public TextMeshProUGUI[] placementLabels;
    public LineRenderer placementLine;
    public Transform turnNotice;
    public bool vrActive;
    public float noticeUntil;
    public AudioSource turnSound;
    // 57.15 mm pool ball, at the table's sixfold scale. Cosmetic, local only.
    public float spectatorBallDiameter = .3429f;
    private Vector3[] visualScales, visualPositions;
    private float[] visualDiameters;
    private Vector3[] spectatorRackOffsets;
    private float spectatorRackBlend;
    private int seenTurn, seenGame, seenPlacement;
    private bool wasPlaying;
    private float nextLabels;
    public void ToggleBallLabels()
    {
        showBallLabels=!showBallLabels;
        nextLabels=0f;
        if(showBallLabels)return;
        for(int i=0;i<ballLabels.Length;i++)ballLabels[i].gameObject.SetActive(false);
        if(labelLeaders!=null)foreach(var leader in labelLeaders)if(leader!=null)leader.enabled=false;
    }
    private bool placementQueued;
    private float queuedPlacement, nextPlacementSend;
    private Vector2[] labelSlots=new Vector2[16];
    private bool[] labelUsed=new bool[16];

    void Start()
    {
        visualScales=new Vector3[ballVisuals.Length]; visualPositions=new Vector3[ballVisuals.Length];
        visualDiameters=new float[ballVisuals.Length];
        for(int i=0;i<ballVisuals.Length;i++)
        {
            visualScales[i]=ballVisuals[i].localScale; visualPositions[i]=ballVisuals[i].localPosition;
            visualDiameters[i]=ballVisuals[i].GetComponent<MeshFilter>().sharedMesh.bounds.size.x*Mathf.Abs(ballVisuals[i].lossyScale.x);
        }
        spectatorRackOffsets=new Vector3[ballVisuals.Length];
        Vector3 rackCenter=Vector3.zero;
        float nearest=100f;
        for(int i=1;i<ballVisuals.Length;i++)
        {
            rackCenter+=golf.ballHomes[i].position;
            for(int j=i+1;j<ballVisuals.Length;j++) nearest=Mathf.Min(nearest,Vector3.Distance(golf.ballHomes[i].position,golf.ballHomes[j].position));
        }
        rackCenter/=(ballVisuals.Length-1);
        float expansion=Mathf.Max(1f,(spectatorBallDiameter+.0171f)/Mathf.Max(nearest,.001f));
        for(int i=1;i<ballVisuals.Length;i++)
        {
            Vector3 offset=(golf.ballHomes[i].position-rackCenter)*(expansion-1f);offset.y=0;
            spectatorRackOffsets[i]=offset;
        }
        SetMode(Utilities.IsValid(Networking.LocalPlayer)&&Networking.LocalPlayer.IsUserInVR());
    }
    private void SetMode(bool active)
    {
        // Keep the serialized component name for existing scene references.
        // Presentation and rules now apply to every device; only inputs differ.
        vrActive=active; woodHousings.SetActive(true);
        for(int i=0;i<ballVisuals.Length;i++)
        {
            ballLabels[i].gameObject.SetActive(false);
        }
        cueArrow.gameObject.SetActive(false); turnNotice.gameObject.SetActive(false); placementLine.enabled=false;
        for(int i=0;i<boardControls.Length;i++) boardControls[i].SetActive(golf.tablet==null);
        golf.lobby.RefreshVRPolicy();
        foreach(GameObject club in golf.lobby.putters) club.GetComponent<NocturnePutter>().ConfigureGrip();
        UpdateBallPresentation();
    }
    private void UpdateBallPresentation()
    {
        // Only the intact, resting starting triangle has a cosmetic spectator
        // layout. Release it as the shot starts; moving balls follow real physics.
        bool racked=golf.lobby.spectating&&!match.shotInProgress&&match.pocketMask==0&&golf.balls[0].velocity.sqrMagnitude<.0025f;
        if(racked) for(int i=1;i<ballVisuals.Length;i++)
            if(Vector3.Distance(golf.balls[i].position,golf.ballHomes[i].position)>.006f)racked=false;
        spectatorRackBlend=golf.lobby.spectating?Mathf.MoveTowards(spectatorRackBlend,racked?1f:0f,Time.deltaTime/ .15f):0f;
        for(int i=0;i<ballVisuals.Length;i++)
        {
            float multiplier=golf.lobby.spectating?spectatorBallDiameter/Mathf.Max(visualDiameters[i],.001f):2f;
            ballVisuals[i].localScale=visualScales[i]*multiplier;
            // Recenter the imported mesh and keep its bottom on the cloth even
            // as the unmodified networked rigidbody rotates below this visual.
            Vector3 lift=Vector3.up*(visualDiameters[i]*.5f*multiplier-golf.ballRadius);
            ballVisuals[i].localPosition=visualPositions[i]+ballVisuals[i].parent.InverseTransformVector(lift+spectatorRackOffsets[i]*spectatorRackBlend)
                -ballVisuals[i].localRotation*Vector3.Scale(meshCenters[i],visualScales[i])*(multiplier-1f);
        }
    }
    public void BeginPlacement() { match._RequestVRPlacement(); }
    public void SetPlacementA() { SetPlacement(0); }
    public void SetPlacementB() { SetPlacement(1); }
    private void SetPlacement(int i)
    { if(Utilities.IsValid(Networking.LocalPlayer)&&match.cuePlacementOwner==Networking.LocalPlayer.playerId) { queuedPlacement=placementSliders[i].value; placementQueued=true; placementSliders[1-i].SetValueWithoutNotify(queuedPlacement); } }
    public void ConfirmPlacement() { placementQueued=false; match._FinishVRPlacement(queuedPlacement); }
    public void CancelPlacement() { placementQueued=false; match._CancelVRPlacement(); }

    void LateUpdate()
    {
        VRCPlayerApi player=Networking.LocalPlayer;
        if(!Utilities.IsValid(player)||visualScales==null) return;
        bool vr=player.IsUserInVR(); if(vr!=vrActive) SetMode(vr);
        // The cosmetic lift stays vertical while the synchronized rigidbody rolls.
        UpdateBallPresentation();
        var head=player.GetTrackingData(VRCPlayerApi.TrackingDataType.Head);
        Vector3 viewPosition=head.position; Quaternion viewRotation=head.rotation;
        float viewHalfWidth=1.15f, viewHalfHeight=.85f;
        if(!vrActive&&VRCCameraSettings.ScreenCamera!=null)
        {
            viewPosition=VRCCameraSettings.ScreenCamera.Position; viewRotation=VRCCameraSettings.ScreenCamera.Rotation;
            viewHalfHeight=Mathf.Tan(VRCCameraSettings.ScreenCamera.FieldOfView*Mathf.Deg2Rad*.5f);
            viewHalfWidth=viewHalfHeight*VRCCameraSettings.ScreenCamera.Aspect;
        }
        bool playing=golf.lobby.inGame;
        bool ownTurn=playing&&match.currentPlayerId==player.playerId&&!match.roundOver;
        if(ownTurn&&(seenTurn!=match.currentPlayerId||seenGame!=match.gameNumber||!wasPlaying))
        {noticeUntil=Time.time+15f;if(turnSound!=null)turnSound.Play();}
        seenTurn=match.currentPlayerId; seenGame=match.gameNumber; wasPlaying=playing;
        // Flat and touch clients display this notice in the screen HUD instead.
        turnNotice.gameObject.SetActive(vrActive&&ownTurn&&Time.time<noticeUntil);
        turnNotice.SetPositionAndRotation(head.position+head.rotation*new Vector3(0,-.42f,.85f),head.rotation);
        bool cueVisible=playing&&golf.balls[0].position.y>golf.lobby.clothHeight-.03f;
        cueArrow.gameObject.SetActive(cueVisible);
        cueArrow.position=golf.balls[0].position+Vector3.up*(.32f+Mathf.Sin(Time.time*3)*.04f);
        Vector3 face=cueArrow.position-viewPosition; face.y=0;
        if(face.sqrMagnitude>.001f) cueArrow.rotation=Quaternion.LookRotation(face);
        bool placing=match.cuePlacementMode>0&&match.cuePlacementOwner==player.playerId;
        if(placing&&placementQueued&&Time.time>=nextPlacementSend) { match._MoveVRCue(queuedPlacement); placementQueued=false; nextPlacementSend=Time.time+.13f; }
        if(!placing) placementQueued=false;
        for(int i=0;i<recoverButtons.Length;i++)
        {
            recoverButtons[i].interactable=ownTurn&&!match.shotInProgress&&(placing||match.GetCuePlacementMode()>0);
            placementControls[i].SetActive(placing&&golf.tablet==null); boardRules[i].SetActive(golf.tablet!=null||!placing);
            if(placing)
            {
                placementLabels[i].text=match.cuePlacementMode==1?"LIGNE DE DÉPART • Tir vers le triangle uniquement":"ÉCART À LA BANDE • 5 à 50 cm";
                placementSliders[i].interactable=true;
                // Keep both public controls aligned to the authoritative position.
                if(seenPlacement!=match.cuePlacementMode) { queuedPlacement=match.GetCuePlacementValue(); placementSliders[i].SetValueWithoutNotify(queuedPlacement); }
            }
        }
        seenPlacement=match.cuePlacementMode;
        placementLine.enabled=placing;
        if(placing) { placementLine.SetPosition(0,match.CuePlacementPoint(0)+Vector3.up*.03f); placementLine.SetPosition(1,match.CuePlacementPoint(1)+Vector3.up*.03f); }
        if(Time.time<nextLabels) return; nextLabels=Time.time+.08f;
        for(int i=0;i<ballLabels.Length;i++)
        {
            labelUsed[i]=false;
            Vector3 p=golf.balls[i].position+Vector3.up*.16f;
            Vector3 local=Quaternion.Inverse(viewRotation)*(p-viewPosition);
            bool visible=showBallLabels&&i>0&&playing&&!golf.lobby.spectating&&golf.balls[i].position.y>=golf.lobby.clothHeight-.03f&&(match.pocketMask&(1<<i))==0&&local.z>.02f&&Mathf.Abs(local.x)<local.z*viewHalfWidth&&Mathf.Abs(local.y)<local.z*viewHalfHeight;
            if(visible) visible=!Physics.Raycast(viewPosition,(p-viewPosition).normalized,(p-viewPosition).magnitude-.04f,(1<<0)|(1<<11),QueryTriggerInteraction.Ignore);
            ballLabels[i].gameObject.SetActive(visible);
            if(labelLeaders!=null&&i<labelLeaders.Length) labelLeaders[i].enabled=false;
            if(visible)
            {
                // Constant angular size: readable from the cue and the opposite rail.
                float scale=.0014f*Mathf.Max(local.z,1f);
                float halfWidth=32f*scale/local.z, halfHeight=21f*scale/local.z;
                Vector2 anchor=new Vector2(local.x/local.z,local.y/local.z);
                Vector2 slot=anchor+Vector2.up*(halfHeight+.015f);
                // Small screen-space grid spreads tightly racked balls without
                // covering their numbers. Fine leader lines retain the association.
                for(int attempt=0;attempt<80;attempt++)
                {
                    bool overlaps=false;
                    for(int j=0;j<i;j++)
                        if(labelUsed[j]&&Mathf.Abs(slot.x-labelSlots[j].x)<halfWidth*2+.012f&&Mathf.Abs(slot.y-labelSlots[j].y)<halfHeight*2+.012f) overlaps=true;
                    if(!overlaps) break;
                    int column=(attempt%5)-2;
                    int row=attempt/5+1;
                    slot=anchor+new Vector2(column*(halfWidth*2+.016f),halfHeight+.015f+row*(halfHeight*2+.016f));
                }
                labelUsed[i]=true; labelSlots[i]=slot;
                Vector3 labelPosition=viewPosition+viewRotation*new Vector3(slot.x*local.z,slot.y*local.z,local.z);
                Vector3 horizontalForward = viewRotation * Vector3.forward; horizontalForward.y = 0;
                Quaternion horizontalRotation = horizontalForward.sqrMagnitude > .001f ? Quaternion.LookRotation(horizontalForward.normalized, Vector3.up) : Quaternion.identity;
                ballLabels[i].SetPositionAndRotation(labelPosition,horizontalRotation);
                ballLabels[i].localScale=Vector3.one*scale;
                if(labelLeaders!=null&&i<labelLeaders.Length)
                {
                    labelLeaders[i].enabled=true; labelLeaders[i].widthMultiplier=Mathf.Max(.002f,local.z*.0007f);
                    labelLeaders[i].SetPosition(0,p); labelLeaders[i].SetPosition(1,labelPosition-viewRotation*Vector3.up*(21f*scale));
                }
            }
        }
    }
}
