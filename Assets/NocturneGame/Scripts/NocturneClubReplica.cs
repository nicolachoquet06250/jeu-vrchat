using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

// Only occupied/moving slots transmit; unused slots cost no continuous network traffic.
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class NocturneClubReplica : UdonSharpBehaviour
{
    public NocturneMatchState match;
    public int slot;
    public Transform poseRoot;
    public GameObject[] variants;
    [UdonSynced] public int posePlayerId;
    [UdonSynced] public int selectedModel;
    [UdonSynced] public bool visible;
    [UdonSynced] public Vector3 position;
    [UdonSynced] public Quaternion rotation = Quaternion.identity;
    [UdonSynced] public float shaftFraction=1f;
    public Transform[] shaftBones,headBones;
    public Vector3[] shaftTravels;
    private float sentShaftFraction=1f,displayShaftFraction=1f;
    private float nextPublish;
    private Vector3 sentPosition;
    private Quaternion sentRotation;
    private bool sentVisible;
    private int sentModel = -1;
    private int sentPlayer;

    void LateUpdate()
    {
        VRCPlayerApi local = Networking.LocalPlayer;
        if (!Utilities.IsValid(local)) return;
        int assignedId = match.playerIds[slot];
        bool localSlot = assignedId == local.playerId;
        if (localSlot && Networking.IsOwner(gameObject))
        {
            posePlayerId = assignedId;
            selectedModel = match.lobby.selectedIndex;
            GameObject source = match.lobby.putters[selectedModel];
            shaftFraction=source.GetComponent<NocturnePutter>().shaftFraction;
            visible = source.activeInHierarchy;
            if (visible) { position = source.transform.position; rotation = source.transform.rotation; }
            var putt=match.golf.puttStation;
            if(visible&&putt!=null&&putt.busy&&putt.entered&&match.golf.heldPutter!=null)
            {position=match.golf.heldPutter.animatedPosition;rotation=match.golf.heldPutter.animatedRotation;}
            if(Time.time>=nextPublish && (sentPlayer!=posePlayerId || sentModel!=selectedModel || sentVisible!=visible || Vector3.Distance(sentPosition,position)>.002f || Quaternion.Angle(sentRotation,rotation)>.5f || Mathf.Abs(sentShaftFraction-shaftFraction)>.001f))
            {
                nextPublish=Time.time+.1f; sentPlayer=posePlayerId; sentModel=selectedModel; sentVisible=visible; sentPosition=position; sentRotation=rotation;
                sentShaftFraction=shaftFraction;
                RequestSerialization();
            }
        }
        bool show = !localSlot && assignedId > 0 && posePlayerId == assignedId && visible && Utilities.IsValid(VRCPlayerApi.GetPlayerById(assignedId));
        for (int i = 0; i < variants.Length; i++)
        {
            bool enabled = show && selectedModel == i;
            if (variants[i].activeSelf != enabled) variants[i].SetActive(enabled);
        }
        if (show)
        {
            float blend=Vector3.Distance(poseRoot.position,position)>1f?1f:Mathf.Clamp01(Time.deltaTime*20f);
            poseRoot.SetPositionAndRotation(Vector3.Lerp(poseRoot.position,position,blend),Quaternion.Slerp(poseRoot.rotation,rotation,blend));
            if(shaftBones!=null&&headBones!=null&&shaftTravels!=null&&selectedModel>=0&&selectedModel<shaftBones.Length)
            {
                displayShaftFraction=Mathf.Lerp(displayShaftFraction,Mathf.Clamp(shaftFraction,.05f,2f),blend);
                shaftBones[selectedModel].localScale=new Vector3(1f,displayShaftFraction,1f);
                headBones[selectedModel].localPosition=shaftTravels[selectedModel]*(1f-displayShaftFraction);
            }
        }
    }

    public override bool OnOwnershipRequest(VRCPlayerApi requestingPlayer, VRCPlayerApi requestedOwner)
    {
        return Utilities.IsValid(requestingPlayer) && Utilities.IsValid(requestedOwner) &&
            requestingPlayer.playerId == Networking.GetOwner(match.gameObject).playerId;
    }
}
