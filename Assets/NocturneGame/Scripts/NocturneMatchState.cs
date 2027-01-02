using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.SDK3.UdonNetworkCalling;
using VRC.Udon.Common.Interfaces;

// One authority owns physics, membership and scores. Clients only send intentions.
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class NocturneMatchState : UdonSharpBehaviour
{
    public NocturneLobbyController lobby;
    public NocturneGolfController golf;
    public GameObject vrRailColliders;
    [UdonSynced] public bool vrRailShot, cueForwardOnly = true;
    [UdonSynced] public int cuePlacementMode, cuePlacementOwner;
    [UdonSynced] public Vector3 cuePlacementAnchor;
    public NocturneClubReplica[] clubReplicas;
    public ParticleSystem[] victoryEffects;
    public ParticleSystem[] failureEffects;
    public int successEffectCount, failureEffectCount;
    public int lastEffectBall = -1, lastEffectPocket = -1;
    private int[] effectBallSerial = new int[16];
    private int[] effectFailureSerial = new int[6];
    [UdonSynced] public int[] playerIds = new int[80];
    [UdonSynced] public int[] models = new int[80];
    [UdonSynced] public bool[] playing = new bool[80];
    [UdonSynced] public int[] points = new int[80];
    [UdonSynced] public int[] queueOrder = new int[80];
    [UdonSynced] public int queueCounter, currentPlayerId, pocketMask, gameNumber, shotSerial, shooterId, shotStartMask;
    [UdonSynced] public bool shotInProgress, roundOver, gameStarted;
    [UdonSynced] public bool preparingShot;
    [UdonSynced] public int shotsRemaining = 1;
    [UdonSynced] public int loserId;
    [UdonSynced] public string turnStatus = "EN ATTENTE DE JOUEURS";
    [UdonSynced] public Vector3 shotDirection;
    [UdonSynced] public float shotSpeed;
    [UdonSynced] public string roundStatus = "Entrez sur le billard pour jouer";
    private float nextPresenceCheck, shotStartTime, settledSince;
    // One small, authority-only follow-through after a genuinely long free roll.
    private Vector3 cuePreviousPosition;
    private float cueTravel;
    private bool cueTailUsed;
    private float cueLastContact;
    private int seenShotSerial, shotPockets, offTableMask, firstContact;
    private bool railAfterContact;
    private Collider[] ballColliders;
    private float[] ballRadii;
    private float nextContactRepair;
    private bool ballCollisionsSuppressed;
    private int teleportedBalls;
    private float restoreInterpolationAt;

    void Start()
    {
        ballColliders = new Collider[golf.balls.Length];
        ballRadii = new float[golf.balls.Length];
        for (int i = 0; i < ballColliders.Length; i++)
        {
            SphereCollider sphere = golf.balls[i].GetComponent<SphereCollider>();
            ballColliders[i] = sphere;
            Vector3 scale = sphere.transform.lossyScale;
            ballRadii[i] = sphere.radius * Mathf.Max(Mathf.Abs(scale.x), Mathf.Max(Mathf.Abs(scale.y), Mathf.Abs(scale.z)));
        }
        ApplyVRRails();
        if (Networking.IsOwner(gameObject)) { ReconcileRoster(); TakeBallAuthority(); }
        ApplyBallCollisionPolicy();
    }
    public int FindPlayer(int id)
    {
        if (id <= 0) return -1;
        for (int i = 0; i < playerIds.Length; i++) if (playerIds[i] == id) return i;
        return -1;
    }
    public bool IsPlaying(int id)
    { int slot = FindPlayer(id); return slot >= 0 && playing[slot] && Utilities.IsValid(VRCPlayerApi.GetPlayerById(id)); }
    public bool CanShoot(int id) { return IsPlaying(id) && currentPlayerId == id && !shotInProgress && !roundOver; }
    // The world creator keeps owner rights in every instance, master or not.
    // Actions still run on the object owner through the existing network
    // events, so no synced variable is ever written by a non-owner.
    public const string CreatorName = "nicovers06 fr";
    public bool IsCreator(VRCPlayerApi player)
    { return Utilities.IsValid(player) && player.displayName == CreatorName; }
    public bool HasOwnerRights(VRCPlayerApi player)
    { return Utilities.IsValid(player) && (player.isMaster || IsCreator(player)); }
    public bool LocalHasOwnerRights() { return HasOwnerRights(Networking.LocalPlayer); }
    private string ownerLabel = "";
    private float nextOwnerCheck;
    // Wall display: real instance owner when the SDK reports one, otherwise
    // the current master, labelled as such. Computed locally on each client
    // from the player list, so it stays correct on join/leave/master change.
    public string InstanceOwnerLabel()
    {
        if (Time.time < nextOwnerCheck && ownerLabel.Length > 0) return ownerLabel;
        nextOwnerCheck = Time.time + 1f;
        VRCPlayerApi[] players = new VRCPlayerApi[VRCPlayerApi.GetPlayerCount()];
        VRCPlayerApi.GetPlayers(players);
        VRCPlayerApi owner = null, master = null;
        for (int i = 0; i < players.Length; i++)
        {
            if (!Utilities.IsValid(players[i])) continue;
            if (players[i].isInstanceOwner) owner = players[i];
            if (players[i].isMaster) master = players[i];
        }
        if (Utilities.IsValid(owner))
            ownerLabel = "OWNER DE L'INSTANCE : <color=#33E6A8>" + SafeName(owner) + "</color>";
        else if (Utilities.IsValid(master))
            ownerLabel = "MASTER DE L'INSTANCE : <color=#33E6A8>" + SafeName(master) + "</color>";
        else ownerLabel = "OWNER DE L'INSTANCE : —";
        return ownerLabel;
    }
    private string SafeName(VRCPlayerApi player)
    { return player.displayName.Replace("<", "").Replace(">", ""); }
    // A wrist gesture alone must not end preparation; only an accepted shot or
    // actual cue movement does. Kept as the existing putter event entry point.
    public void NotifyPutterContact() { if (shotInProgress) RestoreBallCollisions(); }
    private void RestoreBallCollisions()
    {
        SetBallCollisionsSuppressed(false);
    }
    private void ApplyBallCollisionPolicy()
    {
        SetBallCollisionsSuppressed(preparingShot && !shotInProgress && !roundOver);
    }
    private void SetBallCollisionsSuppressed(bool suppressed)
    {
        if (ballColliders == null || ballCollisionsSuppressed == suppressed) return;
        // Ignore ball/ball pairs only, including the cue. Cloth, cushions and
        // pocket triggers keep their colliders throughout preparation.
        for (int i = 0; i < ballColliders.Length; i++)
            for (int j = i + 1; j < ballColliders.Length; j++)
                if (ballColliders[i] != null && ballColliders[j] != null) Physics.IgnoreCollision(ballColliders[i], ballColliders[j], suppressed);
        ballCollisionsSuppressed = suppressed;
    }
    private void ReconcileBallContacts()
    {
        // Leave all moving contacts to PhysX. Projecting velocity along the
        // contact plane erased the very impulse that should spread the rack.
        if (ballColliders == null || !Networking.IsOwner(gameObject) || shotInProgress) return;
        for (int i = 0; i < golf.balls.Length; i++)
            if ((pocketMask & (1 << i)) == 0 && golf.balls[i].velocity.sqrMagnitude > .0001f)
                return;
        for (int i = 0; i < golf.balls.Length; i++)
        {
            if ((pocketMask & (1 << i)) != 0) continue;
            for (int j = i + 1; j < golf.balls.Length; j++)
            {
                if ((pocketMask & (1 << j)) != 0) continue;
                Vector3 delta = golf.balls[j].position - golf.balls[i].position;
                float distance = delta.magnitude;
                float diameter = ballRadii[i] + ballRadii[j];
                if (distance <= diameter + .0005f)
                {
                    float penetration = diameter - distance;
                    if (penetration > .0001f)
                    {
                        Vector3 axis = delta; axis.y = 0;
                        axis = axis.sqrMagnitude > .00000001f ? axis.normalized : Vector3.right;
                        float push = (penetration + .0002f) * .5f;
                        golf.balls[i].position -= axis * push; golf.balls[j].position += axis * push;
                        golf.ballSync[i].FlagDiscontinuity(); golf.ballSync[j].FlagDiscontinuity();
                    }
                }
            }
        }
    }
    private string PlayerName(int id)
    { VRCPlayerApi player = VRCPlayerApi.GetPlayerById(id); return Utilities.IsValid(player) ? player.displayName : "Joueur"; }

    public void _PublishLocalPresence()
    {
        if (Utilities.IsValid(Networking.LocalPlayer))
            SendCustomNetworkEvent(NetworkEventTarget.Owner, nameof(UpdatePresence), lobby.inGame, lobby.selectedIndex);
    }
    [NetworkCallable(maxEventsPerSecond: 5)]
    public void UpdatePresence(bool entered, int model)
    {
        if (!Networking.IsOwner(gameObject)) return;
        VRCPlayerApi sender = NetworkCalling.CallingPlayer;
        if (!Utilities.IsValid(sender) || model < 0 || model > 2) return;
        int slot = EnsurePlayer(sender);
        if (slot < 0) return;
        models[slot] = model;
        if (entered && !playing[slot]) queueOrder[slot] = ++queueCounter;
        playing[slot] = entered;
        if (entered && !gameStarted) StartNewGame();
        RefreshTurnAfterPresence(); RequestSerialization();
    }
    private int EnsurePlayer(VRCPlayerApi player)
    {
        int slot = FindPlayer(player.playerId);
        if (slot < 0)
        {
            for (int i = 0; i < playerIds.Length; i++)
                if (playerIds[i] == 0) { slot = i; break; }
            if (slot < 0) return -1;
            ClearSlot(slot); playerIds[slot] = player.playerId;
        }
        if (Networking.GetOwner(clubReplicas[slot].gameObject) != player)
            Networking.SetOwner(player, clubReplicas[slot].gameObject);
        return slot;
    }
    private void ClearSlot(int slot)
    { playerIds[slot] = 0; models[slot] = 0; playing[slot] = false; points[slot] = 0; queueOrder[slot] = 0; }
    private void ReconcileRoster()
    {
        for (int i = 0; i < playerIds.Length; i++)
            if (playerIds[i] != 0 && !Utilities.IsValid(VRCPlayerApi.GetPlayerById(playerIds[i]))) ClearSlot(i);
        VRCPlayerApi[] players = new VRCPlayerApi[VRCPlayerApi.GetPlayerCount()]; VRCPlayerApi.GetPlayers(players);
        for (int i = 0; i < players.Length; i++) if (Utilities.IsValid(players[i])) EnsurePlayer(players[i]);
        RefreshTurnAfterPresence(); RequestSerialization();
    }
    private int NextPlayer(int previous)
    {
        int previousSlot = FindPlayer(previous);
        int previousOrder = previousSlot >= 0 ? queueOrder[previousSlot] : 0;
        int first = 0, firstOrder = int.MaxValue, next = 0, nextOrder = int.MaxValue;
        for (int i = 0; i < playerIds.Length; i++)
        {
            if (!IsPlaying(playerIds[i])) continue;
            if (queueOrder[i] < firstOrder) { first = playerIds[i]; firstOrder = queueOrder[i]; }
            if (queueOrder[i] > previousOrder && queueOrder[i] < nextOrder) { next = playerIds[i]; nextOrder = queueOrder[i]; }
        }
        return next != 0 ? next : first;
    }
    private void RefreshTurnAfterPresence()
    {
        if(cuePlacementMode>0&&!IsPlaying(cuePlacementOwner)) CancelCuePlacement();
        if (shotInProgress || roundOver) return;
        if (!IsPlaying(currentPlayerId)) { currentPlayerId = NextPlayer(currentPlayerId); shotsRemaining = 1; preparingShot = true; }
        roundStatus = currentPlayerId == 0 ? "Entrez sur le billard pour jouer" : "Partie " + gameNumber + " • Au tour de " + PlayerName(currentPlayerId);
        UpdateTurnStatus();
    }
    private void UpdateTurnStatus()
    {
        // Presence/UI updates must not re-arm preparation after cue movement.
        // Only turn transitions and new racks start a new preparation phase.
        if (!gameStarted || roundOver || currentPlayerId <= 0 || shotInProgress) preparingShot = false;
        ApplyBallCollisionPolicy();
        turnStatus = roundOver ? "PARTIE TERMINÉE" : currentPlayerId == 0 ? "EN ATTENTE DE JOUEURS" :
            "AU TOUR DE " + PlayerName(currentPlayerId) + (shotInProgress ? " • Coup en cours" : " • " + shotsRemaining + (shotsRemaining == 1 ? " coup" : " coups"));
    }
    public override void OnPlayerJoined(VRCPlayerApi player)
    {
        nextOwnerCheck = 0;
        if (!Networking.IsOwner(gameObject) || !Utilities.IsValid(player)) return;
        EnsurePlayer(player); RequestSerialization();
    }
    public override void OnPlayerLeft(VRCPlayerApi player)
    {
        nextOwnerCheck = 0;
        if (!Networking.IsOwner(gameObject)) return;
        if (!shotInProgress && currentPlayerId == player.playerId)
        { currentPlayerId = NextPlayer(player.playerId); shotsRemaining = 1; preparingShot = true; }
        int slot = FindPlayer(player.playerId); if (slot >= 0) ClearSlot(slot);
        RefreshTurnAfterPresence(); RequestSerialization();
    }
    public override bool OnOwnershipRequest(VRCPlayerApi requestingPlayer, VRCPlayerApi requestedOwner)
    { return HasOwnerRights(requestingPlayer); }
    public override void OnOwnershipTransferred(VRCPlayerApi player)
    {
        if (!Utilities.IsValid(player) || !player.isLocal) return;
        TakeBallAuthority();
        if(cuePlacementMode>0) CancelCuePlacement();
        // Unresolved shots are rolled back on host migration; never guess or duplicate points.
        if (shotInProgress)
        {
            for (int i = 0; i < golf.balls.Length; i++) if ((shotStartMask & (1 << i)) == 0) ResetBall(i);
            pocketMask = shotStartMask; shotInProgress = false;
        }
        preparingShot = true; ReconcileRoster();
    }
    void Update()
    {
        ApplyShotFeedback();
        if (Networking.IsOwner(gameObject) && shotInProgress) TrackShot();
        if (Time.time < nextPresenceCheck || !Utilities.IsValid(Networking.LocalPlayer)) return;
        nextPresenceCheck = Time.time + 2f;
        int slot = FindPlayer(Networking.LocalPlayer.playerId);
        if (slot < 0 || playing[slot] != lobby.inGame || models[slot] != lobby.selectedIndex) _PublishLocalPresence();
        if (Networking.IsOwner(gameObject))
            for (int i = 0; i < playerIds.Length; i++)
            {
                VRCPlayerApi player = VRCPlayerApi.GetPlayerById(playerIds[i]);
                if (Utilities.IsValid(player)) EnsurePlayer(player);
            }
    }
    private void TakeBallAuthority()
    {
        for (int i = 0; i < golf.balls.Length; i++)
        {
            Rigidbody ball = golf.balls[i];
            if (!Networking.IsOwner(ball.gameObject)) Networking.SetOwner(Networking.LocalPlayer, ball.gameObject);
            if (!Networking.IsOwner(ball.gameObject)) continue;
            // ObjectSync owns the networked kinematic state. A remaining
            // kinematic target behaves as infinite mass on the authority.
            golf.ballSync[i].SetKinematic(false);
            ball.isKinematic = false;
            ball.detectCollisions = true;
            ball.constraints = RigidbodyConstraints.None;
            ball.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        }
    }
    public void _RequestShot(Vector3 direction, float speed)
    { SendCustomNetworkEvent(NetworkEventTarget.Owner, nameof(RequestShot), direction, speed); }
    [NetworkCallable(maxEventsPerSecond: 3)]
    public void RequestShot(Vector3 direction, float speed)
    {
        if (!Networking.IsOwner(gameObject)) return;
        VRCPlayerApi sender = NetworkCalling.CallingPlayer;
        if (!Utilities.IsValid(sender) || !CanShoot(sender.playerId) || cuePlacementMode>0) return;
        if (float.IsNaN(speed) || float.IsInfinity(speed) || float.IsNaN(direction.x) || float.IsNaN(direction.z) || float.IsInfinity(direction.x) || float.IsInfinity(direction.z)) return;
        direction.y = 0;
        if (direction.sqrMagnitude < .01f || direction.sqrMagnitude > 100f) return;
        if(cueForwardOnly&&direction.x*Mathf.Sign(-golf.ballHomes[0].position.x)<=.001f) return;
        Vector3 distance = sender.GetPosition() - golf.balls[0].position; distance.y = 0;
        if (distance.sqrMagnitude > 2.4f * 2.4f || golf.balls[0].position.y < lobby.clothHeight - .04f) return;
        for (int i = 0; i < golf.balls.Length; i++) if ((pocketMask & (1 << i)) == 0 && golf.balls[i].velocity.sqrMagnitude > .0025f) return;
        TakeBallAuthority();
        // PC/mobile shots have no wrist-contact event. Restore on the authority
        // for every shot before any velocity is applied, including VR shots.
        for (int i = 0; i < golf.balls.Length; i++)
        {
            if (!Networking.IsOwner(golf.balls[i].gameObject) || golf.balls[i].isKinematic) return;
            if ((pocketMask & (1 << i)) == 0) golf.balls[i].WakeUp();
        }
        preparingShot = false;
        RestoreBallCollisions();
        vrRailShot=true; ApplyVRRails(); cueForwardOnly=false;
        shooterId = sender.playerId; shotDirection = direction.normalized; shotSpeed = Mathf.Clamp(speed, .25f, 8f);
        shotStartMask = pocketMask; shotPockets = 0; offTableMask = 0; firstContact = 0; railAfterContact = false;
        shotStartTime = Time.time; settledSince = -1; shotInProgress = true; shotSerial++;
        cuePreviousPosition=golf.balls[0].position; cueTravel=0; cueTailUsed=false; cueLastContact=Time.time;
        golf.balls[0].WakeUp(); golf.balls[0].velocity = shotDirection * shotSpeed;
        golf.balls[0].angularVelocity = Vector3.Cross(Vector3.up, shotDirection) * shotSpeed / golf.ballRadius;
        roundStatus = "Coup de " + PlayerName(shooterId) + " • Balles en mouvement";
        UpdateTurnStatus();
        RequestSerialization(); ApplyShotFeedback();
    }
    private void ApplyShotFeedback()
    {
        ApplyBallCollisionPolicy();
        if (shotSerial == seenShotSerial) return;
        seenShotSerial = shotSerial;
        if (Utilities.IsValid(Networking.LocalPlayer) && shooterId == Networking.LocalPlayer.playerId) golf._AcceptNetworkShot();
    }
    public override void OnDeserialization() { ApplyShotFeedback(); ApplyVRRails(); }
    private void ApplyVRRails() { if(vrRailColliders!=null) vrRailColliders.SetActive(true); }
    public void _RecordContact(int ball, int other, bool rail)
    {
        if (!Networking.IsOwner(gameObject) || !shotInProgress) return;
        if(ball==0) cueLastContact=Time.time;
        if (ball == 0 && other > 0 && firstContact == 0) firstContact = other;
        if (rail && firstContact > 0) railAfterContact = true;
    }
    private bool InPocket(Vector3 pos)
    {
        float z = Mathf.Abs(pos.z), x = Mathf.Abs(pos.x);
        return z >= 3.2f && z <= 4.5f && (x < .65f || Mathf.Abs(x - 7.62f) < .65f);
    }
    void FixedUpdate()
    {
        if(teleportedBalls!=0 && Time.time>=restoreInterpolationAt)
        {
            for(int i=0;i<golf.balls.Length;i++)
                if((teleportedBalls&(1<<i))!=0) golf.balls[i].interpolation=RigidbodyInterpolation.Interpolate;
            teleportedBalls=0;
        }
        // Fallback for movement outside RequestShot: restore before the next
        // physics step, then latch it on until the next turn. Ignore vertical
        // settling and scripted, stationary cue placement.
        if (Networking.IsOwner(gameObject) && preparingShot && cuePlacementMode == 0)
        {
            Vector3 cueVelocity = golf.balls[0].velocity;
            if (cueVelocity.x * cueVelocity.x + cueVelocity.z * cueVelocity.z > .000001f)
            { preparingShot = false; RequestSerialization(); }
        }
        ApplyBallCollisionPolicy();
        if (!shotInProgress && Time.time >= nextContactRepair)
        { nextContactRepair = Time.time + .2f; ReconcileBallContacts(); }
        CapturePocketFive();
        if(!Networking.IsOwner(gameObject)||!shotInProgress||cueTailUsed||(pocketMask&1)!=0) return;
        Rigidbody cue=golf.balls[0];
        Vector3 step=cue.position-cuePreviousPosition; step.y=0;
        cuePreviousPosition=cue.position;
        if(step.magnitude>.5f) { cueTailUsed=true; return; }
        cueTravel+=step.magnitude;
        Vector3 velocity=cue.velocity; Vector3 horizontal=new Vector3(velocity.x,0,velocity.z);
        float speed=horizontal.magnitude;
        if(shotSpeed<4f||cueTravel<4f||Time.time-shotStartTime<1f||Time.time-cueLastContact<.35f) return;
        if(cue.position.y<lobby.clothHeight||cue.position.y>lobby.clothHeight+.08f||Mathf.Abs(velocity.y)>.12f||cue.IsSleeping()) return;
        // Do not restart a stopped ball or accelerate through a collision/pocket.
        if(speed<.08f||speed>.45f||InPocket(cue.position)) return;
        cueTailUsed=true;
        Vector3 added=horizontal/speed*.12f;
        cue.velocity=velocity+added;
        cue.angularVelocity+=Vector3.Cross(Vector3.up,added)/golf.ballRadius;
    }
    private void TrackShot()
    {
        bool moving = false;
        for (int i = 0; i < golf.balls.Length; i++)
        {
            int bit = 1 << i;
            if ((pocketMask & bit) != 0) continue;
            Rigidbody ball = golf.balls[i];
            if (ball.position.y < lobby.clothHeight - .065f)
            {
                pocketMask |= bit;
                if (InPocket(ball.position))
                {
                    shotPockets |= bit;
                    int pocket = (ball.position.z < 0 ? 0 : 3) + (ball.position.x < -3f ? 0 : ball.position.x > 3f ? 2 : 1);
                    SendCustomNetworkEvent(NetworkEventTarget.All, nameof(PlayPocketEffect), i, pocket, shotSerial);
                    // The black ends play immediately, even alongside a scratch or other pots.
                    if (i == 8) { EndOnBlack(); return; }
                }
                else offTableMask |= bit;
                RequestSerialization();
            }
            else if (ball.velocity.sqrMagnitude > .0025f) moving = true;
        }
        if (moving) settledSince = -1; else if (settledSince < 0) settledSince = Time.time;
        if ((settledSince >= 0 && Time.time - settledSince > .65f && Time.time - shotStartTime > .8f) || Time.time - shotStartTime > 45f) ResolveShot();
    }
    private void CapturePocketFive()
    {
        if(!Networking.IsOwner(gameObject)||!shotInProgress)return;
        float captureRadius=.42f-golf.ballRadius;
        for(int i=0;i<golf.balls.Length;i++)
        {
            if((pocketMask&(1<<i))!=0)continue;
            var ball=golf.balls[i];Vector3 p=ball.position;
            if(ball.isKinematic||p.y>lobby.clothHeight+golf.ballRadius+.04f||p.y<lobby.clothHeight-.065f)continue;
            float dz=p.z-3.81f;
            // Capture only after the full ball is inside pocket 05's mouth;
            // passing nearby or flying above it must remain a normal shot.
            if(p.x*p.x+dz*dz<captureRadius*captureRadius)
            {ball.velocity=new Vector3(0,Mathf.Min(ball.velocity.y,-.9f),0);ball.WakeUp();}
        }
    }
    // Transient authority-only events: spectators see each burst, late joiners do not replay old pots.
    [NetworkCallable(maxEventsPerSecond: 30)]
    public void PlayPocketEffect(int ball, int pocket, int serial)
    {
        VRCPlayerApi sender = NetworkCalling.CallingPlayer;
        if (!Utilities.IsValid(sender) || sender != Networking.GetOwner(gameObject)) return;
        if (ball < 0 || ball > 15 || pocket < 0 || pocket > 5 || serial <= 0 || serial <= effectBallSerial[ball]) return;
        effectBallSerial[ball] = serial;
        bool failure = ball == 0 || ball == 8;
        if (!failure && effectFailureSerial[pocket] >= serial) return;
        lastEffectBall = ball; lastEffectPocket = pocket;
        if (failure)
        {
            effectFailureSerial[pocket] = serial;
            victoryEffects[pocket].Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            if (ball == 8)
                for (int i = 0; i < victoryEffects.Length; i++) victoryEffects[i].Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            failureEffects[pocket].Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            failureEffects[pocket].Play(true);
            failureEffectCount++;
        }
        else
        {
            victoryEffects[pocket].Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            victoryEffects[pocket].Play(true);
            successEffectCount++;
        }
    }
    private void ResolveShot()
    {
        if (!Networking.IsOwner(gameObject) || !shotInProgress) return;
        int slot = FindPlayer(shooterId);
        bool scratch = ((shotPockets | offTableMask) & 1) != 0;
        bool foul = scratch || offTableMask != 0 || firstContact == 0 || !IsPlaying(shooterId);
        if ((shotPockets & 65278) == 0 && !railAfterContact) foul = true;
        int earned = 0;
        for (int i = 1; i < golf.balls.Length; i++)
            if (((shotPockets | offTableMask) & (1 << i)) != 0)
            { if (foul) ResetBall(i); else if (i != 8) earned += i; }
        if (scratch) ResetBall(0);
        if (slot >= 0) points[slot] += earned;
        shotInProgress = false; preparingShot = true;
        if ((pocketMask & 65278) == 65278)
        {
            roundOver = true; currentPlayerId = 0;
            int winner = 0, highest = -1, ties = 0;
            for (int i = 0; i < playerIds.Length; i++)
            {
                if (playerIds[i] == 0) continue;
                if (points[i] > highest) { highest = points[i]; winner = playerIds[i]; ties = 1; }
                else if (points[i] == highest) ties++;
            }
            roundStatus = ties > 1 ? "Égalité • " + highest + " points" : PlayerName(winner) + " gagne • " + highest + " points";
        }
        else
        {
            if (!foul && earned > 0)
            { currentPlayerId = shooterId; shotsRemaining = 1; }
            else if (!foul && shotsRemaining > 1 && IsPlaying(shooterId))
            { currentPlayerId = shooterId; shotsRemaining--; }
            else
            { currentPlayerId = NextPlayer(shooterId); shotsRemaining = scratch ? 2 : 1; }
            roundStatus = scratch ? "Blanche empochée • 0 point • Le joueur suivant dispose de 2 coups" :
                foul ? "Faute • 0 point • Tour suivant" : earned > 0 ? "+" + earned + " points • Vous continuez, sans bonus conservé" :
                currentPlayerId == shooterId ? "Coup supplémentaire disponible" : "Aucune boule empochée • Tour suivant";
        }
        UpdateTurnStatus();
        RequestSerialization();
    }
    private void EndOnBlack()
    {
        loserId = shooterId; roundOver = true; shotInProgress = false; currentPlayerId = 0; shotsRemaining = 0;
        // Stop the unfinished shot; no points are awarded for its other balls.
        for (int i = 0; i < golf.balls.Length; i++)
        { golf.balls[i].velocity = Vector3.zero; golf.balls[i].angularVelocity = Vector3.zero; golf.balls[i].Sleep(); }
        roundStatus = PlayerName(loserId) + " a perdu • Noire empochée";
        UpdateTurnStatus(); RequestSerialization();
    }
    public void _RequestNextRack() { SendCustomNetworkEvent(NetworkEventTarget.Owner, nameof(RequestNextRack)); }
    public void _RequestForceNextTurn() { SendCustomNetworkEvent(NetworkEventTarget.Owner, nameof(RequestForceNextTurn)); }
    [NetworkCallable(maxEventsPerSecond: 2)]
    public void RequestForceNextTurn()
    {
        VRCPlayerApi sender = NetworkCalling.CallingPlayer;
        if (!Networking.IsOwner(gameObject) || !HasOwnerRights(sender) || roundOver) return;
        if (shotInProgress) return;
        currentPlayerId = NextPlayer(currentPlayerId); shotsRemaining = 1; if(cuePlacementMode>0)CancelCuePlacement();
        preparingShot = true;
        roundStatus = "Tour suivant forcé • " + PlayerName(currentPlayerId);
        UpdateTurnStatus(); RequestSerialization();
    }
    [NetworkCallable(maxEventsPerSecond: 2)]
    public void RequestNextRack()
    {
        if (!Networking.IsOwner(gameObject) || !Utilities.IsValid(NetworkCalling.CallingPlayer)) return;
        StartNewGame();
    }
    private void StartNewGame()
    {
        RestoreBallCollisions();
        cuePlacementMode=0; cuePlacementOwner=0; vrRailShot=false; ApplyVRRails();
        TakeBallAuthority();
        for (int i = 0; i < golf.balls.Length; i++) ResetBall(i);
        for (int i = 0; i < points.Length; i++) points[i] = 0;
        pocketMask = 0; shotInProgress = false; roundOver = false; gameStarted = true; preparingShot = true; gameNumber++;
        shotsRemaining = 1; loserId = 0;
        currentPlayerId = NextPlayer(0); RefreshTurnAfterPresence(); RequestSerialization();
    }
    private void ResetBall(int i)
    {
        if(i==0) cueForwardOnly=true;
        TeleportBall(i,golf.ballHomes[i].position); pocketMask &= ~(1 << i);
    }
    private void TeleportBall(int index, Vector3 position)
    {
        Rigidbody ball=golf.balls[index];
        // Clear Unity render interpolation before teleporting, otherwise a
        // sleeping body can keep its rendered mesh at the old position.
        ball.interpolation=RigidbodyInterpolation.None;
        golf.ballSync[index].FlagDiscontinuity();
        ball.velocity=Vector3.zero; ball.angularVelocity=Vector3.zero;
        ball.position=position; ball.transform.position=position;
        Physics.SyncTransforms(); ball.WakeUp();
        teleportedBalls|=1<<index;
        restoreInterpolationAt=Time.time+.08f;
    }
    public void _RequestCueRecovery() { SendCustomNetworkEvent(NetworkEventTarget.Owner, nameof(RequestCueRecovery)); }
    [NetworkCallable(maxEventsPerSecond: 2)]
    public void RequestCueRecovery()
    {
        // Legacy recovery entry follows the same placement constraints on all devices.
        BeginVRPlacement();
    }

    public int GetCuePlacementMode()
    {
        Vector3 p=golf.balls[0].position;
        if(p.y<golf.lobby.clothHeight-.03f || p.y>golf.lobby.clothHeight+.1f) return 0;
        for(int i=0;i<golf.balls.Length;i++) if((pocketMask&(1<<i))==0&&golf.balls[i].velocity.sqrMagnitude>.0025f) return 0;
        Vector3 delta=p-golf.ballHomes[0].position; delta.y=0;
        if(delta.sqrMagnitude<.075f*.075f) return 1;
        // The 10 cm clearance is measured from the ball surface, along actual rails.
        // Near a corner both rails are close: offer placement away from the
        // nearest one instead of no placement at all.
        float longClearance=3.81f-Mathf.Abs(p.z), shortClearance=7.62f-Mathf.Abs(p.x);
        bool nearLong=Mathf.Abs(p.x)>.65f&&Mathf.Abs(p.x)<7.62f&&Mathf.Abs(longClearance)<=.1f+golf.ballRadius;
        bool nearShort=Mathf.Abs(p.z)<3.81f&&Mathf.Abs(shortClearance)<=.1f+golf.ballRadius;
        if(nearLong&&(!nearShort||longClearance<=shortClearance)) return p.z>0?2:3;
        if(nearShort) return p.x>0?4:5;
        return 0;
    }
    public Vector3 CuePlacementPoint(float value)
    {
        Vector3 p=cuePlacementAnchor; value=Mathf.Clamp01(value);
        p.y=golf.ballHomes[0].position.y;
        if(cuePlacementMode==1) { p.x=golf.ballHomes[0].position.x; p.z=Mathf.Lerp(-3.65f,3.65f,value); }
        float inset=Mathf.Lerp(.05f,.5f,value);
        if(cuePlacementMode==2) p.z=3.81f-inset;
        if(cuePlacementMode==3) p.z=-3.81f+inset;
        if(cuePlacementMode==4) p.x=7.62f-inset;
        if(cuePlacementMode==5) p.x=-7.62f+inset;
        return p;
    }
    public float GetCuePlacementValue()
    {
        Vector3 p=golf.balls[0].position;
        if(cuePlacementMode==1) return Mathf.InverseLerp(-3.65f,3.65f,p.z);
        float inset=cuePlacementMode<=3?3.81f-Mathf.Abs(p.z):7.62f-Mathf.Abs(p.x);
        return Mathf.InverseLerp(.05f,.5f,inset);
    }
    public void _RequestVRPlacement() { SendCustomNetworkEvent(NetworkEventTarget.Owner,nameof(BeginVRPlacement)); }
    public void _MoveVRCue(float value) { SendCustomNetworkEvent(NetworkEventTarget.Owner,nameof(MoveVRCue),value); }
    public void _FinishVRPlacement(float value) { SendCustomNetworkEvent(NetworkEventTarget.Owner,nameof(FinishVRPlacement),value); }
    public void _CancelVRPlacement() { SendCustomNetworkEvent(NetworkEventTarget.Owner,nameof(CancelVRPlacement)); }
    [NetworkCallable(maxEventsPerSecond: 3)]
    public void BeginVRPlacement()
    {
        VRCPlayerApi sender=NetworkCalling.CallingPlayer;
        if(!Networking.IsOwner(gameObject)||!Utilities.IsValid(sender)||!CanShoot(sender.playerId)||cuePlacementMode>0) return;
        int mode=GetCuePlacementMode(); if(mode==0) return;
        TakeBallAuthority(); cuePlacementMode=mode; cuePlacementOwner=sender.playerId; cuePlacementAnchor=golf.balls[0].position;
        RequestSerialization();
    }
    [NetworkCallable(maxEventsPerSecond: 10)]
    public void MoveVRCue(float value) { TryMoveVRCue(value); }
    private bool TryMoveVRCue(float value)
    {
        VRCPlayerApi sender=NetworkCalling.CallingPlayer;
        if(!Networking.IsOwner(gameObject)||!Utilities.IsValid(sender)||!CanShoot(sender.playerId)||cuePlacementMode==0||cuePlacementOwner!=sender.playerId||float.IsNaN(value)||float.IsInfinity(value)) return false;
        Vector3 p=CuePlacementPoint(value);
        for(int i=1;i<golf.balls.Length;i++) if((pocketMask&(1<<i))==0&&Vector3.Distance(golf.balls[i].position,p)<golf.ballRadius*2f+.002f) return false;
        TeleportBall(0,p);
        RequestSerialization();
        return true;
    }
    [NetworkCallable(maxEventsPerSecond: 3)]
    public void FinishVRPlacement(float value)
    {
        VRCPlayerApi sender=NetworkCalling.CallingPlayer;
        if(!Networking.IsOwner(gameObject)||!Utilities.IsValid(sender)||cuePlacementMode==0||cuePlacementOwner!=sender.playerId||!CanShoot(sender.playerId)||float.IsNaN(value)||float.IsInfinity(value)) return;
        // Commit the final slider value in the same RPC as confirmation: per-method
        // network rate limits can otherwise let Finish overtake a queued Move.
        // Confirming onto an occupied spot keeps placement open instead of
        // silently ending it with the cue somewhere else.
        if(!TryMoveVRCue(value)) return;
        if(cuePlacementMode==1) cueForwardOnly=true;
        cuePlacementMode=0; cuePlacementOwner=0; RequestSerialization();
    }
    [NetworkCallable(maxEventsPerSecond: 3)]
    public void CancelVRPlacement()
    {
        VRCPlayerApi sender=NetworkCalling.CallingPlayer;
        if(!Networking.IsOwner(gameObject)||!Utilities.IsValid(sender)||cuePlacementMode==0||cuePlacementOwner!=sender.playerId) return;
        CancelCuePlacement(); RequestSerialization();
    }
    private void CancelCuePlacement()
    {
        TeleportBall(0,cuePlacementAnchor);
        cuePlacementMode=0; cuePlacementOwner=0;
    }
}
