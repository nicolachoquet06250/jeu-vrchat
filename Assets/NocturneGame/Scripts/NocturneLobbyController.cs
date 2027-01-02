using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using VRC.SDKBase;
using VRC.SDK3.Components;

// Local inputs and pickups; NocturneMatchState and NocturneClubReplica share their state.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class NocturneLobbyController : UdonSharpBehaviour
{
    public Transform lobbySpawn;
    public Transform whiteBall;
    public NocturneGolfController golf;
    public NocturneMatchState match;
    public Transform platformCenter;
    public GameObject[] putters;
    public VRCPickup[] pickups;
    public Image[] selectionFrames;
    public TextMeshProUGUI selectionLabel;
    public float clothHeight = 4.8f;
    public float arenaHalfLength = 8.50f;
    public float arenaHalfWidth = 4.65f;
    public float platformSafeRadius = 2.45f;
    public int selectedIndex;
    public bool inGame;
    public bool spectating;
    public Transform[] spectatorSpawns;
    public float spectatorEyeHeight = 9.9f;
    // Current upright putters are 0.8775 m tall. Standing reference height is
    // 1.5 times that (putter = 2/3 of avatar), with eyes at an estimated 93%.
    // VRChat exposes eye height, not an arbitrary avatar's head-top bounds.
    public float gameEyeHeight = 1.224115f;
    public GameObject spectatorTableBarrier;
    public GameObject changePutterUI;
    public Button[] welcomeButtons;
    private bool[] welcomeButtonStates;
    public Transform[] tableScoreboards;
    private Vector3[] boardPositions, boardScales;
    private Quaternion[] boardRotations;
    private float previousEyeHeight = 1.65f;
    private bool previousManualScaling = true;
    private bool savedSpectatorScale;
    private bool vrPolicyCaptured;
    private float vrOriginalHeight;
    private bool vrOriginalManual;
    public int rescueCount;
    private VRCPlayerApi localPlayer;
    private float nextSafetyCheck;
    private bool hadReadyTurn, recallTurnPending;
    private int recallGame=-1;
    private Color selectedColor = new Color(.20f, .90f, .66f, 1f);
    private Color idleColor = new Color(.15f, .20f, .24f, 1f);

    void Start()
    {
        localPlayer = Networking.LocalPlayer;
        inGame = false;
        spectating = false;
        if(welcomeButtons!=null)
        {
            welcomeButtonStates=new bool[welcomeButtons.Length];
            for(int i=0;i<welcomeButtons.Length;i++) welcomeButtonStates[i]=welcomeButtons[i]!=null&&welcomeButtons[i].interactable;
        }
        RefreshSpectatorUI();
        if (spectatorTableBarrier != null) spectatorTableBarrier.SetActive(false);
        if (tableScoreboards != null)
        {
            boardPositions=new Vector3[tableScoreboards.Length]; boardScales=new Vector3[tableScoreboards.Length]; boardRotations=new Quaternion[tableScoreboards.Length];
            for(int i=0;i<tableScoreboards.Length;i++)
            { boardPositions[i]=tableScoreboards[i].position; boardScales[i]=tableScoreboards[i].localScale; boardRotations[i]=tableScoreboards[i].rotation; }
        }
        selectedIndex = 0;
        SetEquipmentVisible(false);
        RefreshSelection();
        ConfigureMovement();
        SendCustomEventDelayedFrames(nameof(ApplyGlobalVoices), 2);
    }

    public override void OnPlayerJoined(VRCPlayerApi player)
    {
        ApplyGlobalVoice(player);
        if (!Utilities.IsValid(player) || !player.isLocal) return;
        localPlayer = player;
        ConfigureMovement();
    }

    private void ConfigureMovement()
    {
        if (!Utilities.IsValid(localPlayer)) return;
        localPlayer.SetWalkSpeed(spectating ? 13.2f : 2.2f);
        localPlayer.SetRunSpeed(spectating ? 22.8f : 3.8f);
        localPlayer.SetStrafeSpeed(spectating?22.8f:3.8f);
        RefreshVRPolicy();
    }

    private void ConfigureNativeJump()
    {
        // Keep the native VRChat jump arc and airtime at the spectator's scale.
        // Scaling only the impulse would create a long, floaty jump. Scaling
        // impulse AND gravity equally preserves v/g and scales v*v/(2*g).
        float scale = spectating ? spectatorEyeHeight / Mathf.Max(gameEyeHeight, .1f) : 1f;
        localPlayer.SetJumpImpulse(3.2f * scale);
        localPlayer.SetGravityStrength(scale);
    }

    // Every listener configures current and late-joining microphone voices.
    public void ApplyGlobalVoices()
    {
        var players=new VRCPlayerApi[VRCPlayerApi.GetPlayerCount()];
        VRCPlayerApi.GetPlayers(players);
        foreach(var player in players) ApplyGlobalVoice(player);
    }
    private void ApplyGlobalVoice(VRCPlayerApi player)
    {
        if(!Utilities.IsValid(player)||player.isLocal) return;
        player.SetVoiceGain(15f);
        player.SetVoiceDistanceFar(10000f);
        player.SetVoiceDistanceNear(1000f);
        player.SetVoiceVolumetricRadius(0f);
        player.SetVoiceLowpass(false);
    }

    public void RefreshVRPolicy()
    {
        if(!Utilities.IsValid(localPlayer)) localPlayer=Networking.LocalPlayer;
        if(!Utilities.IsValid(localPlayer)) return;
            if(!vrPolicyCaptured) { vrOriginalHeight=localPlayer.GetAvatarEyeHeightAsMeters(); vrPolicyCaptured=true; }
            localPlayer.SetManualAvatarScalingAllowed(false);
            float target=spectating?spectatorEyeHeight:inGame?gameEyeHeight:vrOriginalHeight;
            if(Mathf.Abs(localPlayer.GetAvatarEyeHeightAsMeters()-target)>.02f) localPlayer.SetAvatarEyeHeightByMeters(target);
            localPlayer.SetStrafeSpeed(spectating?22.8f:3.8f);
            ConfigureNativeJump();
    }

    public void ChooseClassic() { Choose(0); }
    public void ChooseMallet() { Choose(1); }
    public void ChooseArcade() { Choose(2); }

    private void Choose(int index)
    {
        if(spectating) return;
        selectedIndex = index;
        RefreshSelection();
        PlaceSelectedPutter();
        if (match != null) match._PublishLocalPresence();
    }

    private void RefreshSelection()
    {
        for (int i = 0; i < selectionFrames.Length; i++)
            if (selectionFrames[i] != null) selectionFrames[i].color = i == selectedIndex ? selectedColor : idleColor;
        string label = "CLASSIQUE";
        if (selectedIndex == 1) label = "MAILLET";
        if (selectedIndex == 2) label = "ARCADE";
        if (selectionLabel != null) selectionLabel.text = "Votre putter : " + label + "  •  Sélection personnelle";
    }

    public void EnterGame()
    {
        if (!Utilities.IsValid(localPlayer)) localPlayer = Networking.LocalPlayer;
        if (!Utilities.IsValid(localPlayer) || whiteBall == null) return;
        LeaveSpectatorMode();
        inGame = true;
        RefreshVRPolicy();
        TeleportBesideCueBall();
        if (match != null) match._PublishLocalPresence();
        // Wait for the teleport to finish before placing the local pickup beside the player.
        SendCustomEventDelayedFrames(nameof(PlacePutterAfterEntry), 2);
    }

    public void PlacePutterAfterEntry() { if (inGame && !spectating && !putters[selectedIndex].GetComponent<NocturnePutter>().IsEquipped()) PlaceSelectedPutter(); }

    public void WatchGame()
    {
        if (!Utilities.IsValid(localPlayer)) localPlayer = Networking.LocalPlayer;
        if (!Utilities.IsValid(localPlayer) || spectatorSpawns == null || spectatorSpawns.Length == 0) return;
        if (!savedSpectatorScale)
        {
            previousEyeHeight = localPlayer.GetAvatarEyeHeightAsMeters();
            previousManualScaling = localPlayer.GetManualAvatarScalingAllowed();
            savedSpectatorScale = true;
        }
        if(golf.tablet!=null)golf.tablet.Close();
        inGame = false; spectating = true;
        RefreshSpectatorUI();
        SetEquipmentVisible(false);
        if (spectatorTableBarrier != null) spectatorTableBarrier.SetActive(true);
        ArrangeScoreboards(true);
        localPlayer.SetManualAvatarScalingAllowed(false);
        EnsureSpectatorScale(); ConfigureMovement(); TeleportSpectator();
        if (match != null) match._PublishLocalPresence();
    }

    private void TeleportSpectator()
    {
        Transform target = spectatorSpawns[localPlayer.playerId % spectatorSpawns.Length];
        localPlayer.SetVelocity(Vector3.zero);
        localPlayer.TeleportTo(target.position, target.rotation);
        localPlayer.SetVelocity(Vector3.zero);
    }

    public void EnsureSpectatorScale()
    {
        if (!spectating || !Utilities.IsValid(localPlayer)) return;
        if (Mathf.Abs(localPlayer.GetAvatarEyeHeightAsMeters() - spectatorEyeHeight) > .02f)
            localPlayer.SetAvatarEyeHeightByMeters(spectatorEyeHeight);
    }

    private void LeaveSpectatorMode()
    {
        spectating = false;
        RefreshSpectatorUI();
        ArrangeScoreboards(false);
        if (spectatorTableBarrier != null) spectatorTableBarrier.SetActive(false);
        if (savedSpectatorScale && Utilities.IsValid(localPlayer))
        {
            savedSpectatorScale = false;
            localPlayer.SetAvatarEyeHeightByMeters(previousEyeHeight);
            localPlayer.SetManualAvatarScalingAllowed(previousManualScaling);
        }
        ConfigureMovement();
    }

    private void RefreshSpectatorUI()
    {
        if(changePutterUI!=null) changePutterUI.SetActive(!spectating);
        if(welcomeButtons==null||welcomeButtonStates==null) return;
        for(int i=0;i<welcomeButtons.Length;i++)
            if(welcomeButtons[i]!=null) welcomeButtons[i].interactable=!spectating&&welcomeButtonStates[i];
    }

    private void ArrangeScoreboards(bool watching)
    {
        if(tableScoreboards==null || boardPositions==null) return;
        for(int i=0;i<tableScoreboards.Length;i++)
        {
            // Local layout only: the same synchronized scores remain visible,
            // while the small players' panels no longer obscure the table.
            tableScoreboards[i].SetPositionAndRotation(watching?new Vector3(i==0?-18:18,12.5f,26.3f):boardPositions[i],watching?Quaternion.identity:boardRotations[i]);
            tableScoreboards[i].localScale=watching?Vector3.one*.006f:boardScales[i];
        }
    }

    public override void OnAvatarChanged(VRCPlayerApi player)
    {
        ApplyGlobalVoice(player);
        if(Utilities.IsValid(player)&&player.isLocal) SendCustomEventDelayedFrames(nameof(RefreshVRPolicy),2);
        if (Utilities.IsValid(player) && player.isLocal && spectating)
            SendCustomEventDelayedFrames(nameof(EnsureSpectatorScale), 2);
    }

    public override void OnAvatarEyeHeightChanged(VRCPlayerApi player, float prevEyeHeightAsMeters)
    {
        if(Utilities.IsValid(player)&&player.isLocal) SendCustomEventDelayedFrames(nameof(RefreshVRPolicy),2);
        if (Utilities.IsValid(player) && player.isLocal && spectating && Mathf.Abs(player.GetAvatarEyeHeightAsMeters() - spectatorEyeHeight) > .02f)
            SendCustomEventDelayedFrames(nameof(EnsureSpectatorScale), 2);
    }

    private void TeleportBesideCueBall()
    {
        Vector3 heading = whiteBall.position.x < 0 ? Vector3.right : Vector3.left;
        Vector3 target = whiteBall.position - heading * 1.0f;
        target.x = Mathf.Clamp(target.x, -7.0f, 7.0f);
        target.z = Mathf.Clamp(target.z, -3.0f, 3.0f);
        target.y = clothHeight + .12f;
        localPlayer.SetVelocity(Vector3.zero);
        localPlayer.TeleportTo(target, Quaternion.LookRotation(heading, Vector3.up));
        localPlayer.SetVelocity(Vector3.zero);
    }

    public void PlaceSelectedPutter()
    {
        if (!Utilities.IsValid(localPlayer) || spectating) return;
        SetEquipmentVisible(false);
        GameObject club = putters[selectedIndex];
        club.SetActive(true);
        Vector3 position = localPlayer.GetPosition() + localPlayer.GetRotation() * new Vector3(.48f, 0, .40f);
        position.y = clothHeight + .80f;
        club.transform.SetPositionAndRotation(position, localPlayer.GetRotation());
        Rigidbody body = club.GetComponent<Rigidbody>();
        if (body != null)
        {
            // Teleport the physics body as well, so interpolation cannot restore its old position.
            body.position = position; body.rotation = localPlayer.GetRotation();
            body.velocity = Vector3.zero; body.angularVelocity = Vector3.zero;
        }
    }

    private void SetEquipmentVisible(bool visible)
    {
        if (!visible && golf != null) golf.ResetLocalAim();
        for (int i = 0; i < putters.Length; i++)
        {
            putters[i].GetComponent<NocturnePutter>().ReleasePutter();
            putters[i].SetActive(visible && i == selectedIndex);
        }
    }

    public void ReturnToLobby()
    {
        if (!Utilities.IsValid(localPlayer)) localPlayer = Networking.LocalPlayer;
        if(golf.tablet!=null)golf.tablet.Close();
        inGame = false;
        LeaveSpectatorMode();
        SetEquipmentVisible(false);
        if (match != null) match._PublishLocalPresence();
        if (!Utilities.IsValid(localPlayer)) return;
        localPlayer.SetVelocity(Vector3.zero);
        localPlayer.TeleportTo(lobbySpawn.position, lobbySpawn.rotation);
        localPlayer.SetVelocity(Vector3.zero);
    }

    public override void OnPlayerRespawn(VRCPlayerApi player)
    {
        if (!Utilities.IsValid(player) || !player.isLocal) return;
        localPlayer = player;
        if(golf.tablet!=null)golf.tablet.Close();
        inGame = false;
        LeaveSpectatorMode();
        SetEquipmentVisible(false);
        if (match != null) match._PublishLocalPresence();
    }

    void Update()
    {
        if (Time.time < nextSafetyCheck || !Utilities.IsValid(localPlayer)) return;
        nextSafetyCheck = Time.time + .12f;
        RecallOnLocalTurn();
        Vector3 position = localPlayer.GetPosition();
        if (spectating)
        {
            // Scaling changes the viewpoint, not the player's collision capsule.
            // These local rails and this safety check keep the giant out of the table.
            bool insideTable = Mathf.Abs(position.x) < 9.5f && Mathf.Abs(position.z) < 5.9f;
            if (position.y < -1f || position.y > 20f || insideTable)
            {
                rescueCount++;
                TeleportSpectator();
            }
        }
        else if (inGame)
        {
            if (Mathf.Abs(position.x) > arenaHalfLength || Mathf.Abs(position.z) > arenaHalfWidth || position.y < clothHeight - .20f)
            {
                rescueCount++;
                TeleportBesideCueBall();
            }
            GameObject club = putters[selectedIndex];
            var putter=club.GetComponent<NocturnePutter>();
            if (club.activeSelf && !putter.IsEquipped() && !putter.droppedWaiting && (club.transform.position.y < clothHeight - .4f || Mathf.Abs(club.transform.position.x) > 9.5f || Mathf.Abs(club.transform.position.z) > 5.5f))
                PlaceSelectedPutter();
        }
        else
        {
            Vector3 delta = position - platformCenter.position;
            delta.y = 0;
            if (delta.sqrMagnitude > platformSafeRadius * platformSafeRadius || position.y < clothHeight - .20f)
            {
                rescueCount++;
                ReturnToLobby();
            }
        }
    }

    public void RecallOnLocalTurn()
    {
        if(!Utilities.IsValid(localPlayer)||match==null)return;
        bool ready=inGame&&!spectating&&match.CanShoot(localPlayer.playerId);
        if(golf.VRChargeMode()){hadReadyTurn=false;recallTurnPending=false;return;}
        if(ready&&(!hadReadyTurn||recallGame!=match.gameNumber))recallTurnPending=true;
        hadReadyTurn=ready;recallGame=match.gameNumber;
        if(!ready){recallTurnPending=false;return;}
        if(!recallTurnPending)return;
        var club=putters[selectedIndex].GetComponent<NocturnePutter>();
        club.RecallForTurn();
        // Retry when the requested hand is free; never drop another held object.
        if(club.IsEquipped())recallTurnPending=false;
    }
}
