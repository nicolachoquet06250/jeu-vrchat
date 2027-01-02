using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

// "Créateur du jeu" panel above the head of the world creator only
// (displayName exactly "nicovers06 fr"), never above anyone else, not
// even the instance owner/master. Computed locally on each client from
// the player list: nothing synced, one panel, follows the head tracking.
// Hidden on the creator's own client so it never masks his view.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class NocturneCreatorPanel : UdonSharpBehaviour
{
    public GameObject panel;
    private VRCPlayerApi creator;
    private float nextScan;

    void Start() { if (panel != null) panel.SetActive(false); }

    public override void OnPlayerJoined(VRCPlayerApi player) { nextScan = 0; }
    public override void OnPlayerLeft(VRCPlayerApi player) { nextScan = 0; }

    private void Rescan()
    {
        creator = null;
        VRCPlayerApi[] players = new VRCPlayerApi[VRCPlayerApi.GetPlayerCount()];
        VRCPlayerApi.GetPlayers(players);
        for (int i = 0; i < players.Length; i++)
            if (Utilities.IsValid(players[i]) && players[i].displayName == NocturneMatchState.CreatorName)
                creator = players[i];
    }

    void LateUpdate()
    {
        if (panel == null) return;
        if (Time.time >= nextScan) { nextScan = Time.time + 1f; Rescan(); }
        VRCPlayerApi local = Networking.LocalPlayer;
        bool show = Utilities.IsValid(creator) && Utilities.IsValid(local) && !creator.isLocal;
        if (panel.activeSelf != show) panel.SetActive(show);
        if (!show) return;
        // Above the VRChat nameplate: ~0.55 m over the eyes, scaled with
        // the avatar so small and giant avatars keep the same clearance.
        float scale = Mathf.Clamp(creator.GetAvatarEyeHeightAsMeters() / 1.6f, .4f, 3f);
        Vector3 head = creator.GetTrackingData(VRCPlayerApi.TrackingDataType.Head).position;
        Vector3 position = head + Vector3.up * .55f * scale;
        transform.position = position;
        transform.localScale = Vector3.one * scale;
        Vector3 viewer = local.GetTrackingData(VRCPlayerApi.TrackingDataType.Head).position;
        Vector3 toViewer = viewer - position;
        toViewer.y = 0;
        // Canvas front faces -Z, so point +Z away from the viewer.
        if (toViewer.sqrMagnitude > .0001f)
            transform.rotation = Quaternion.LookRotation(-toViewer.normalized);
    }
}
