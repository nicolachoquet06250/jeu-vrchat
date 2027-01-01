using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDKBase;
using VRC.SDK3.ClientSim;
using VRC.SDK3.UdonNetworkCalling;
using VRC.Udon;
using Object = UnityEngine.Object;

[InitializeOnLoad]
public static class NocturneMultiplayerVerification
{
    const string Request="ArtSource/Game/multiplayer-test.request";
    static double next,deadline;
    static float resolutionDeadline;
    static bool awaitingResolution;
    static int phase;
    static NocturneLobbyController lobby;
    static NocturneMatchState match;
    static UdonBehaviour program;
    static VRCPlayerApi local,alice,bob,charlie;
    static NocturneScoreboard board;
    static int localSlot,aliceSlot,bobSlot;
    static Report report=new Report();
    [Serializable] public class Report
    {
        public bool success;
        public string error;
        public string scope="ClientSim with synthetic remote players and real Udon RPC caller contexts; no multi-client transport test";
        public List<string> checks=new List<string>();
        public List<string> errors=new List<string>();
    }
    static NocturneMultiplayerVerification()
    {
        deadline=EditorApplication.timeSinceStartup+180;
        EditorApplication.update+=Tick;
        Application.logMessageReceived+=(message,stack,type)=>
        { if(File.Exists(Request)&&EditorApplication.isPlaying&&(type==LogType.Error||type==LogType.Exception)) report.errors.Add(message); };
    }
    static T Get<T>(string name) { return (T)program.GetProgramVariable(name); }
    static void Set(string name,object value) { program.SetProgramVariable(name,value); }
    static int Slot(int id) { return Array.IndexOf(Get<int[]>("playerIds"),id); }
    static void Check(bool condition,string description) { if(!condition) throw new InvalidOperationException(description); report.checks.Add(description); }
    static void Rpc(VRCPlayerApi sender,string method,params object[] args)
    {
        var metadata=program.GetNetworkCallingMetadata(method);
        Action run=()=>
        {
            if(args.Length==0) program.RunEventAdvanced(method,canRunBeforeStart:true);
            else if(args.Length==2) program.RunEventAdvanced<object,object>(method,false,true,(metadata.Parameters[0].Name,args[0]),(metadata.Parameters[1].Name,args[1]));
            else if(args.Length==3) program.RunEventAdvanced<object,object,object>(method,false,true,(metadata.Parameters[0].Name,args[0]),(metadata.Parameters[1].Name,args[1]),(metadata.Parameters[2].Name,args[2]));
            else throw new InvalidOperationException("Unsupported test RPC arity");
        };
        // ClientSim uses this internal SDK context too; reflection stays in editor-only tests.
        typeof(NetworkCalling).GetMethod("WithNetworkCallingContext",BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic,null,new[]{typeof(VRCPlayerApi),typeof(Action)},null)
            .Invoke(null,new object[]{sender,run});
    }
    static void RefreshBoard() { board.GetComponent<UdonBehaviour>().SendCustomEvent("_Refresh"); }
    static int BoardCount() { RefreshBoard(); return (int)board.GetComponent<UdonBehaviour>().GetProgramVariable("displayedCount"); }
    static VRCPlayerApi Named(string name)
    {
        var players=new VRCPlayerApi[VRCPlayerApi.GetPlayerCount()]; VRCPlayerApi.GetPlayers(players);
        return players.First(p=>p.displayName==name);
    }
    static void PrepareShot(VRCPlayerApi sender,params int[] potted)
    {
        foreach(var body in match.golf.balls) { body.velocity=Vector3.zero; body.angularVelocity=Vector3.zero; }
        Vector3 cue=match.golf.balls[0].position;
        Vector3 position=new Vector3(cue.x+1,4.92f,cue.z);
        if(sender.isLocal) sender.TeleportTo(position,Quaternion.Euler(0,270,0));
        else sender.GetClientSimPlayer().transform.SetPositionAndRotation(position,Quaternion.Euler(0,270,0));
        Rpc(sender,"RequestShot",Vector3.right*Mathf.Sign(-match.golf.ballHomes[0].position.x),.5f);
        Check(Get<bool>("shotInProgress"),"Authority accepts valid shot from "+sender.displayName);
        Set("firstContact",potted.FirstOrDefault(i=>i>0) is int contact&&contact>0?contact:1);
        Set("railAfterContact",true);
        match.golf.balls[0].velocity=Vector3.zero;
        for(int i=0;i<potted.Length;i++) match.golf.balls[potted[i]].position=new Vector3(7.62f,4.6f-i*.07f,3.81f);
        awaitingResolution=true; resolutionDeadline=Time.time+8;
    }
    static void RenderBoard(string filename)
    {
        RefreshBoard();
        var cameraObject=new GameObject("Scoreboard_Verification_Camera"); var camera=cameraObject.AddComponent<Camera>();
        camera.transform.position=new Vector3(0,7.4f,0); camera.transform.LookAt(new Vector3(0,7.4f,5.75f)); camera.fieldOfView=45;
        camera.clearFlags=CameraClearFlags.SolidColor; camera.backgroundColor=new Color(.02f,.04f,.05f);
        NocturneGameBuilder.Render(camera,filename,1600,1000); Object.DestroyImmediate(cameraObject);
    }
    static void RenderEffect(ParticleSystem effect,string filename)
    {
        effect.Simulate(.35f,true,true,true);
        Check(effect.particleCount>0,"Pocket effect emits visible particles: "+filename);
        var obj=new GameObject("Pocket_Effect_Verification_Camera"); var camera=obj.AddComponent<Camera>();
        camera.transform.position=effect.transform.position+new Vector3(-1.7f,1.45f,-2.1f);
        camera.transform.LookAt(effect.transform.position+Vector3.up*.4f);
        camera.nearClipPlane=.02f; camera.fieldOfView=48;
        NocturneGameBuilder.Render(camera,filename,1400,1000); Object.DestroyImmediate(obj);
        effect.Stop(true,ParticleSystemStopBehavior.StopEmittingAndClear);
    }
    static void Tick()
    {
        if(!File.Exists(Request)||File.Exists("ArtSource/Game/build.request")||File.Exists("ArtSource/Game/test.request")||EditorApplication.isCompiling||EditorApplication.isUpdating) return;
        try
        {
            if(!EditorApplication.isPlayingOrWillChangePlaymode)
            {
                var active=EditorSceneManager.GetActiveScene();
                if(active.path!=NocturneGameBuilder.ScenePath) throw new InvalidOperationException("Open the Nocturne game scene before testing multiplayer.");
                if(active.isDirty) EditorSceneManager.SaveScene(active);
                EditorApplication.isPlaying=true; return;
            }
            if(!EditorApplication.isPlaying) return;
            double now=EditorApplication.timeSinceStartup;
            if(now>deadline) throw new TimeoutException("Multiplayer verification timed out at phase "+phase);
            if(now<next) return; next=now+1.1;
            // Screenshot rendering can consume the wall-clock delay before a shot
            // even starts. Wait for the actual simulation result, with a bound.
            if(awaitingResolution)
            {
                if(Get<bool>("shotInProgress"))
                {
                    if(Time.time>resolutionDeadline) throw new TimeoutException("Shot did not settle before phase "+phase+": "+Get<string>("roundStatus"));
                    next=now+.1; return;
                }
                awaitingResolution=false;
            }
            if(phase==0)
            {
                local=Networking.LocalPlayer; if(!Utilities.IsValid(local)) return;
                lobby=Object.FindObjectOfType<NocturneLobbyController>(); match=lobby.match; program=match.GetComponent<UdonBehaviour>();
                board=Object.FindObjectsOfType<NocturneScoreboard>()[0];
                phase++; next=now+4; return;
            }
            switch(phase)
            {
                case 1:
                    localSlot=Slot(local.playerId);
                    Check(localSlot>=0,"Connected local player gets a unique network equipment slot");
                    Check(BoardCount()==0,"Players in the lobby do not appear on scoreboards");
                    lobby.GetComponent<UdonBehaviour>().SendCustomEvent("ChooseArcade");
                    ClientSimMain.SpawnRemotePlayer("Alice_Test"); ClientSimMain.SpawnRemotePlayer("Bob_Test"); break;
                case 2:
                    alice=Named("Alice_Test"); bob=Named("Bob_Test");
                    aliceSlot=Slot(alice.playerId); bobSlot=Slot(bob.playerId);
                    Check(aliceSlot>=0&&bobSlot>=0&&aliceSlot!=bobSlot,"Remote joins allocate independent equipment slots");
                    Check(Get<int[]>("models")[localSlot]==2,"Arcade selection is stored in shared roster");
                    Check(lobby.putters[2].activeSelf,"Selecting a club makes it visible even before entering the table");
                    Rpc(alice,"UpdatePresence",false,1);
                    var replica=match.clubReplicas[aliceSlot]; var replicaProgram=replica.GetComponent<UdonBehaviour>();
                    replicaProgram.SetProgramVariable("posePlayerId",alice.playerId); replicaProgram.SetProgramVariable("selectedModel",1);
                    replicaProgram.SetProgramVariable("visible",true); replicaProgram.SetProgramVariable("position",new Vector3(-3,5.6f,0)); replicaProgram.SetProgramVariable("rotation",Quaternion.identity);
                    break;
                case 3:
                    var aliceReplica=match.clubReplicas[aliceSlot];
                    Check(aliceReplica.variants[1].activeSelf&&!aliceReplica.variants[0].activeSelf&&!aliceReplica.variants[2].activeSelf,"Observer sees exactly the remote player's selected Mallet model");
                    Check(Vector3.Distance(aliceReplica.poseRoot.position,new Vector3(-3,5.6f,0))<.02f,"Remote club follows synchronized pose");
                    Check(match.clubReplicas[localSlot].variants.All(v=>!v.activeSelf),"Local player does not see a duplicate of their own club");
                    Check(BoardCount()==0,"Connected remote lobby players remain hidden from scores");
                    lobby.GetComponent<UdonBehaviour>().SendCustomEvent("EnterGame"); Rpc(alice,"UpdatePresence",true,1); Rpc(bob,"UpdatePresence",true,0); break;
                case 4:
                    Check(BoardCount()==3,"Only the three players who entered the table are listed");
                    Check(board.names.Any(t=>t.text=="Alice_Test")&&board.names.Any(t=>t.text=="Bob_Test"),"Score cards display connected player nicknames");
                    Check(board.scores.Where((t,i)=>board.cards[i].activeSelf).All(t=>t.text=="0 POINTS"),"Each nickname has a zero-point score below it initially");
                    Check(Get<int>("currentPlayerId")==local.playerId,"First entrant starts; all entrants participate in turn order");
                    bob.GetClientSimPlayer().transform.position=match.golf.balls[0].position+Vector3.right;
                    Rpc(bob,"RequestShot",Vector3.forward,1f); Check(!Get<bool>("shotInProgress"),"Player next to cue cannot steal somebody else's turn");
                    Vector3 originalCue=match.golf.balls[0].position;
                    match.golf.balls[0].position=originalCue-Vector3.up;
                    Rpc(bob,"RequestCueRecovery");
                    Check(match.golf.balls[0].position.y<4.8f,"Inactive player cannot reposition the cue through a direct network request");
                    match.golf.balls[0].position=originalCue;
                    Rpc(local,"RequestShot",new Vector3(float.NaN,0,1),1f); Check(!Get<bool>("shotInProgress"),"Malformed shot direction is rejected by authority");
                    PrepareShot(local,1,15); next=now+2.3; break;
                case 5:
                    Check(Get<int[]>("points")[localSlot]==16&&Get<int[]>("points")[aliceSlot]==0,"Potting balls 1 and 15 awards exactly 16 points to the shooter");
                    Check(Get<int>("successEffectCount")==2&&Get<int>("failureEffectCount")==0&&Get<int>("lastEffectBall")==15&&Get<int>("lastEffectPocket")==5,"Numbered pots trigger success effects at the correct pocket");
                    Rpc(local,"PlayPocketEffect",15,5,Get<int>("shotSerial"));
                    Check(Get<int>("successEffectCount")==2,"Repeated effect event cannot duplicate a pocket celebration");
                    Rpc(bob,"PlayPocketEffect",0,5,99);
                    Rpc(local,"PlayPocketEffect",99,5,99);
                    Check(Get<int>("failureEffectCount")==0,"Non-authority player and invalid payload cannot trigger effects");
                    RenderEffect(match.victoryEffects[5],"Pocket_Victory.png");
                    Check(!Get<bool>("roundOver")&&Get<int>("currentPlayerId")==local.playerId,"Successful pot keeps the player's turn");
                    RefreshBoard();
                    Check(board.newGameButton.interactable&&Get<int[]>("points")[localSlot]==16,"New game remains available during an unfinished game without resetting it implicitly");
                    next=now+2; break;
                case 6:
                    Check(Get<int[]>("points")[localSlot]==16,"Repeated pocket detection does not award points twice");
                    PrepareShot(local); next=now+2.3; break;
                case 7:
                    Check(Get<int>("currentPlayerId")==alice.playerId&&Get<int>("shotsRemaining")==1,"Ordinary miss passes one shot to Alice");
                    var golfProgram=match.golf.GetComponent<UdonBehaviour>();
                    float power=(float)golfProgram.GetProgramVariable("power");
                    golfProgram.SendCustomEvent("MorePower"); golfProgram.SendCustomEvent("LessPower");
                    golfProgram.SendCustomEvent("ToggleDirectionLock"); golfProgram.SendCustomEvent("ShootDesktop");
                    Check((float)golfProgram.GetProgramVariable("power")==power&&!(bool)golfProgram.GetProgramVariable("directionLocked")&&!Get<bool>("shotInProgress"),"Inactive player cannot change power, lock aim or shoot through public controls");
                    Check(match.golf.actionButtons.All(b=>!b.interactable),"Every stroke control is disabled outside the local player's turn");
                    var mobile=match.golf.mobile; var mobileProgram=mobile.GetComponent<UdonBehaviour>();
                    mobileProgram.RunEvent("_onInputMethodChanged",("inputMethod",VRCInputMethod.Touch));
                    mobile.powerSlider.value=.9f; mobileProgram.SendCustomEvent("_AimRight"); mobileProgram.SendCustomEvent("_Shoot");
                    Check((float)golfProgram.GetProgramVariable("power")==power&&!(bool)golfProgram.GetProgramVariable("directionLocked")&&!Get<bool>("shotInProgress"),"Inactive touch player cannot change power, adjust aim or fire");
                    mobileProgram.RunEvent("_onInputMethodChanged",("inputMethod",VRCInputMethod.Mouse));
                    PrepareShot(alice,7); next=now+2.3; break;
                case 8:
                    Check(Get<int[]>("points")[aliceSlot]==7&&Get<int>("currentPlayerId")==alice.playerId,"Colored ball gives its number in points and keeps the shooter's turn");
                    PrepareShot(alice,2,0); next=now+2.3; break;
                case 9:
                    Check(Get<int[]>("points")[aliceSlot]==7&&(Get<int>("pocketMask")&5)==0,"Scratch gives zero points and replaces cue and colored ball from that shot");
                    Check(Get<int>("failureEffectCount")==1&&Get<int>("successEffectCount")==3,"White produces failure and suppresses a same-pocket same-shot celebration");
                    RenderEffect(match.failureEffects[5],"Pocket_Failure.png");
                    Check(Get<int>("currentPlayerId")==bob.playerId&&Get<int>("shotsRemaining")==2,"Scratch passes two shots to Bob");
                    foreach(var panel in Object.FindObjectsOfType<NocturneScoreboard>())
                    { panel.GetComponent<UdonBehaviour>().SendCustomEvent("_Refresh"); Check(panel.turnLabel.text==Get<string>("turnStatus")&&panel.turnLabel.text.Contains("Bob_Test")&&panel.turnLabel.text.Contains("2 coups"),"Public panel displays synchronized active player and two-shot allowance"); }
                    RenderBoard("Multiplayer_Turns.png");
                    PrepareShot(bob); next=now+2.3; break;
                case 10:
                    Check(Get<int>("currentPlayerId")==bob.playerId&&Get<int>("shotsRemaining")==1,"First legal miss consumes bonus but Bob keeps one more shot");
                    PrepareShot(bob); next=now+2.3; break;
                case 11:
                    Check(Get<int>("currentPlayerId")==local.playerId&&Get<int>("shotsRemaining")==1,"Second miss passes turn without giving the next player a bonus");
                    PrepareShot(local,0); next=now+2.3; break;
                case 12:
                    Check(Get<int>("currentPlayerId")==alice.playerId&&Get<int>("shotsRemaining")==2,"Another scratch grants Alice two shots");
                    PrepareShot(alice,3); next=now+2.3; break;
                case 13:
                    Check(Get<int[]>("points")[aliceSlot]==10&&Get<int>("currentPlayerId")==alice.playerId&&Get<int>("shotsRemaining")==1,"Potting immediately keeps turn but cancels the extra shot");
                    PrepareShot(alice); next=now+2.3; break;
                case 14:
                    Check(Get<int>("currentPlayerId")==bob.playerId,"Miss after scoring passes turn: no bonus is carried forward");
                    PrepareShot(bob,8,0,4);
                    match.golf.balls[5].velocity=Vector3.right;
                    next=now+.35; break;
                case 15:
                    Check(Get<bool>("roundOver")&&!Get<bool>("shotInProgress")&&Get<int>("loserId")==bob.playerId&&Get<int>("currentPlayerId")==0,"Black ends the game immediately while other balls were still moving");
                    Check(Get<int>("lastEffectBall")==8&&Get<int>("failureEffectCount")==4,"Black emits failure even together with the white");
                    Check(match.victoryEffects.All(p=>p.particleCount==0),"Black defeat clears lingering victory effects");
                    Check(Get<int[]>("points")[bobSlot]==0&&Get<int[]>("points")[localSlot]==16&&Get<int[]>("points")[aliceSlot]==10,"Black plus scratch and color awards no points and preserves previous scores");
                    Check(Get<string>("roundStatus").Contains("Bob_Test a perdu"),"Black shooter is explicitly declared defeated");
                    Rpc(local,"RequestShot",Vector3.forward,1f); Rpc(alice,"RequestShot",Vector3.forward,1f);
                    Check(!Get<bool>("shotInProgress"),"Nobody may shoot after the black ends the game");
                    RefreshBoard();
                    int card=Array.FindIndex(board.names,t=>t.text=="Bob_Test");
                    Check(card>=0&&board.details[card].text.Contains("DÉFAITE"),"Loser's public score card shows the black-ball defeat");
                    RenderBoard("Multiplayer_Scores.png");
                    Rpc(bob,"UpdatePresence",false,0); break;
                case 16:
                    Check(BoardCount()==2&&!board.names.Where((t,i)=>board.cards[i].activeSelf).Any(t=>t.text=="Bob_Test"),"Returning to lobby hides player score card");
                    Rpc(bob,"UpdatePresence",true,2); break;
                case 17:
                    Check(BoardCount()==3&&Get<int>("loserId")==bob.playerId&&Get<bool>("roundOver"),"Re-entering cannot erase the defeat or resume the ended game");
                    ClientSimMain.RemovePlayer(alice); break;
                case 18:
                    Check(Slot(alice.playerId)<0&&BoardCount()==2,"Disconnect removes player, score entry and equipment assignment");
                    Check(match.clubReplicas[aliceSlot].variants.All(v=>!v.activeSelf),"Disconnected player's visible remote club disappears");
                    Check(Get<int[]>("points")[localSlot]==16,"Disconnect preserves other scores");
                    ClientSimMain.SpawnRemotePlayer("Charlie_Test"); break;
                case 19:
                    charlie=Named("Charlie_Test");
                    Check(Get<int>("failureEffectCount")==4,"Joining does not replay historical pocket effects");
                    Check(Slot(charlie.playerId)>=0&&Get<int[]>("points")[Slot(charlie.playerId)]==0&&BoardCount()==2,"Late lobby arrival starts at zero and remains absent from scoreboard");
                    Rpc(charlie,"UpdatePresence",true,0); break;
                case 20:
                    Check(BoardCount()==3&&Get<bool>("roundOver"),"Late entry sees ended game and cannot restart it implicitly");
                    Rpc(bob,"RequestNextRack"); break;
                case 21:
                    Check(Get<int[]>("points").All(p=>p==0)&&Get<int>("pocketMask")==0&&!Get<bool>("roundOver")&&Get<int>("loserId")==0&&Get<int>("shotsRemaining")==1,"New game resets balls, points, defeat and bonus");
                    PrepareShot(local,0); next=now+2.3; break;
                case 22:
                    Check(Get<int>("currentPlayerId")==bob.playerId&&Get<int>("shotsRemaining")==2,"Bonus follows active order after roster changes");
                    Rpc(bob,"UpdatePresence",false,2); break;
                case 23:
                    Check(Get<int>("currentPlayerId")==charlie.playerId&&Get<int>("shotsRemaining")==1,"Leaving during a bonus turn advances to next player without inheriting the bonus");
                    PrepareShot(charlie,1,2,3,4,5,6,7,9,10,11,12,13,14,15); next=now+2.3; break;
                case 24:
                    Check(Get<bool>("roundOver")&&Get<int>("loserId")==0&&Get<int[]>("points")[Slot(charlie.playerId)]==112,"Clearing all safe colored balls ends the game by points with 112 available");
                    Check(report.errors.Count==0,"No runtime errors during turn and multiplayer simulation");
                    Finish(true,null); return;
            }
            phase++;
        }
        catch(Exception error) { Finish(false,error.ToString()); }
    }
    static void Finish(bool success,string error)
    {
        report.success=success; report.error=error;
        File.WriteAllText("ArtSource/Game/multiplayer-test-report.json",JsonUtility.ToJson(report,true)); File.Delete(Request);
        Debug.Log("NOCTURNE_MULTIPLAYER_TEST_"+(success?"SUCCESS":"FAILED: "+error)); EditorApplication.isPlaying=false;
    }
}
