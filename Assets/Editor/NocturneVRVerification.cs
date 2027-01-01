using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using VRC.SDKBase;
using VRC.SDK3.ClientSim;
using VRC.SDK3.Components;
using VRC.SDK3.UdonNetworkCalling;
using VRC.Udon;
using Object=UnityEngine.Object;

[InitializeOnLoad]
public static class NocturneVRVerification
{
    const string Request="ArtSource/Game/vr-test.request";
    static int phase;
    static double next,deadline;
    static NocturneLobbyController lobby;
    static NocturneGolfController golf;
    static NocturneVRController vr;
    static UdonBehaviour program,localProgram,vrProgram;
    static VRCPlayerApi player,other;
    static Vector3[] scales;
    static float initialHeight;
    static bool initialManual;
    static Report report=new Report();
    [Serializable] public class Report { public bool success; public string error; public string scope="ClientSim/Udon VM, simulated VR device flag and RPC caller contexts; physical headset comfort and real multi-client transport need in-headset validation."; public List<string> checks=new List<string>(); public List<string> errors=new List<string>(); }
    static NocturneVRVerification()
    {
        deadline=EditorApplication.timeSinceStartup+160; EditorApplication.update+=Tick;
        Application.logMessageReceived+=(m,s,t)=> { if(File.Exists(Request)&&EditorApplication.isPlaying&&(t==LogType.Error||t==LogType.Exception)) report.errors.Add(m); };
    }
    static T Get<T>(string name) { return (T)program.GetProgramVariable(name); }
    static void Set(string name,object value) { program.SetProgramVariable(name,value); }
    static void Check(bool value,string description) { if(!value) throw new InvalidOperationException(description); report.checks.Add(description); }
    static void VR(VRCPlayerApi p,bool active) { typeof(ClientSimPlayer).GetProperty("IsUserVR").SetValue(p.GetClientSimPlayer(),active); }
    static void Rpc(VRCPlayerApi sender,string method,params object[] args)
    {
        var metadata=program.GetNetworkCallingMetadata(method);
        Action run=()=> {
            if(args.Length==0) program.RunEventAdvanced(method,canRunBeforeStart:true);
            else if(args.Length==1) program.RunEventAdvanced<object>(method,false,true,(metadata.Parameters[0].Name,args[0]));
            else if(args.Length==2) program.RunEventAdvanced<object,object>(method,false,true,(metadata.Parameters[0].Name,args[0]),(metadata.Parameters[1].Name,args[1]));
        };
        typeof(NetworkCalling).GetMethod("WithNetworkCallingContext",BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic,null,new[]{typeof(VRCPlayerApi),typeof(Action)},null).Invoke(null,new object[]{sender,run});
    }
    static void StopBalls()
    { foreach(var ball in golf.balls) { ball.velocity=Vector3.zero; ball.angularVelocity=Vector3.zero; ball.Sleep(); } }
    static void Cue(Vector3 position) { StopBalls(); golf.balls[0].position=position; Physics.SyncTransforms(); }
    static Vector3 Home { get { return golf.ballHomes[0].position; } }
    static void Tick()
    {
        if(!File.Exists(Request)||EditorApplication.isCompiling||EditorApplication.isUpdating||File.Exists("ArtSource/Game/build.request")) return;
        try
        {
            if(!EditorApplication.isPlayingOrWillChangePlaymode)
            {
                if(EditorSceneManager.GetActiveScene().isDirty) EditorSceneManager.SaveScene(EditorSceneManager.GetActiveScene());
                if(EditorSceneManager.GetActiveScene().path!=NocturneGameBuilder.ScenePath) EditorSceneManager.OpenScene(NocturneGameBuilder.ScenePath);
                EditorApplication.isPlaying=true; return;
            }
            if(!EditorApplication.isPlaying) return;
            double now=EditorApplication.timeSinceStartup;
            if(now>deadline) throw new TimeoutException("VR verification timeout at "+phase);
            if(now<next) return; next=now+.8;
            if(phase==0)
            {
                player=Networking.LocalPlayer; if(!Utilities.IsValid(player)) return;
                lobby=Object.FindObjectOfType<NocturneLobbyController>(); golf=lobby.golf; vr=golf.vr;
                program=lobby.match.GetComponent<UdonBehaviour>(); localProgram=lobby.GetComponent<UdonBehaviour>(); vrProgram=vr.GetComponent<UdonBehaviour>();
                next=now+3; phase++; return;
            }
            switch(phase)
            {
                case 1:
                    Check(Object.FindObjectsOfType<VRCSceneDescriptor>().Length==1,"Exactly one active VRCSceneDescriptor with lobby spawn");
                    Check(Object.FindObjectOfType<VRCSceneDescriptor>().spawns[0]==lobby.lobbySpawn,"Descriptor references circular-platform spawn");
                    scales=vr.ballVisuals.Select(t=>t.localScale*.5f).ToArray();
                    initialHeight=player.GetAvatarEyeHeightAsMeters(); initialManual=player.GetManualAvatarScalingAllowed();
                    Check(vr.woodHousings.activeSelf&&vr.boardControls.All(g=>g.activeSelf),"Desktop enables wooden covers and both reposition controls");
                    Check(golf.balls.All(b=>Mathf.Abs(b.GetComponent<SphereCollider>().radius-.02135f)<.00001f),"Shared physical ball radius remains 21.35 mm");
                    VR(player,true); localProgram.SendCustomEvent("EnterGame"); ClientSimMain.SpawnRemotePlayer("VR_Test_Other"); break;
                case 2:
                    other=VRCPlayerApi.GetPlayerById(2); Check(Utilities.IsValid(other),"Synthetic second player exists for authority rejection tests");
                    Check(player.IsUserInVR()&&(bool)vrProgram.GetProgramVariable("vrActive"),"VR device gate runs in actual Udon VM");
                    Check(vr.woodHousings.activeSelf&&vr.boardControls.All(g=>g.activeSelf),"VR enables pocket enclosures and both board controls");
                    Check(vr.ballVisuals.Select((t,i)=>Vector3.Distance(t.localScale,scales[i]*2)<.00001f).All(x=>x),"All 16 VR meshes are doubled without changing UVs or physical spheres");
                    Check(golf.balls.All(b=>Mathf.Abs(b.GetComponent<SphereCollider>().radius-.02135f)<.00001f),"VR mode never changes synchronized collision radii");
                    Check(Mathf.Abs(player.GetAvatarEyeHeightAsMeters()-1.45f)<.02f&&!player.GetManualAvatarScalingAllowed(),"VR player receives fixed 1.45m eye height and script-only scaling");
                    Check(Mathf.Abs(player.GetStrafeSpeed()-player.GetRunSpeed())<.001f&&player.GetJumpImpulse()>0,"VR lateral motion matches analog forward speed and jump is enabled");
                    Check(!golf.controls.gameObject.activeSelf&&vr.cueArrow.gameObject.activeSelf,"VR floating controls replaced with yellow cue arrow");
                    Check(vr.turnNotice.gameObject.activeSelf&&(float)vrProgram.GetProgramVariable("noticeUntil")-Time.time>12,"Local turn notification lasts approximately 15 seconds");
                    foreach(var board in Object.FindObjectsOfType<NocturneScoreboard>()) { board.GetComponent<UdonBehaviour>().SendCustomEvent("_Refresh"); Check(board.newGameButton.interactable,"VR new-game control enabled during unfinished game"); }
                    Check(lobby.putters.All(p=>Vector3.Distance(p.GetComponent<NocturnePutter>().grip.localPosition,new Vector3(.008f,-.055f,0))<.001f),"All three VR grip points sit on the lower rubber handle for the right hand");
                    Cue(Home); Rpc(player,"BeginVRPlacement"); Check(Get<int>("cuePlacementMode")==1,"Cue at start admits width-line placement");
                    Rpc(player,"MoveVRCue",1f); Check(Mathf.Abs(golf.balls[0].position.z-3.65f)<.001f&&Mathf.Abs(golf.balls[0].position.x-Home.x)<.001f,"Start placement stays on width line");
                    Vector3 placed=golf.balls[0].position;
                    Rpc(other,"MoveVRCue",0f); Check(Vector3.Distance(placed,golf.balls[0].position)<.001f,"Other player cannot move selected cue");
                    Rpc(player,"MoveVRCue",float.NaN); Check(Vector3.Distance(placed,golf.balls[0].position)<.001f,"NaN placement rejected");
                    Rpc(player,"RequestShot",Vector3.left,1f); Check(!Get<bool>("shotInProgress"),"Shooting forbidden until placement is confirmed");
                    Rpc(player,"CancelVRPlacement"); Check(Get<int>("cuePlacementMode")==0&&Vector3.Distance(golf.balls[0].position,Home)<.001f,"Cancel restores exact starting position");
                    Rpc(player,"BeginVRPlacement"); Rpc(player,"FinishVRPlacement",.5f);
                    Check(Get<int>("cuePlacementMode")==0&&Get<bool>("cueForwardOnly"),"Confirm releases cue and preserves forward-only break rule");
                    Check(Mathf.Abs(golf.balls[0].position.z)<.001f,"Confirmation commits final value atomically without relying on a preceding Move RPC");
                    player.TeleportTo(Home+new Vector3(1,.1f,0),Quaternion.identity);
                    Rpc(player,"RequestShot",Vector3.right*Mathf.Sign(Home.x),1f); Check(!Get<bool>("shotInProgress"),"Authority rejects backward VR break shot");
                    TestEdges();
                    Cue(Home); Rpc(player,"RequestShot",Vector3.right*Mathf.Sign(-Home.x),1f);
                    Check(Get<bool>("shotInProgress")&&lobby.match.vrRailColliders.activeSelf,"VR shot activates common ball-only rail physics for everyone");
                    TestRails();
                    int number=Get<int>("gameNumber"); Rpc(player,"RequestNextRack");
                    Check(!Get<bool>("shotInProgress")&&Get<int>("gameNumber")==number+1&&Vector3.Distance(golf.balls[0].position,Home)<.001f,"VR new game interrupts active shot and resets rack immediately");
                    vrProgram.SetProgramVariable("noticeUntil",Time.time-1); break;
                case 3:
                    // New rack correctly starts a new 15-second notice; expire after it has been observed.
                    vrProgram.SetProgramVariable("noticeUntil",Time.time-1);
                    foreach(var menu in Object.FindObjectsOfType<ClientSimMenu>()) menu.WarningAccepted();
                    var head=player.GetTrackingData(VRCPlayerApi.TrackingDataType.Head);
                    Vector3 ahead=head.position+head.rotation*new Vector3(0,0,3);
                    ahead.y=Home.y; Cue(ahead); golf.balls[1].position=ahead+Vector3.right*.2f; golf.balls[1].velocity=Vector3.zero; break;
                case 4:
                    Check(!vr.turnNotice.gameObject.activeSelf,"Turn notification disappears after its timer expires");
                    Check(!vr.ballLabels[0].gameObject.activeSelf&&vr.ballLabels[1].gameObject.activeSelf,"Visible colored ball has a label; cue has no zero label");
                    vr.turnNotice.gameObject.SetActive(true); RenderViews(); vr.turnNotice.gameObject.SetActive(false);
                    var tracking=player.GetTrackingData(VRCPlayerApi.TrackingDataType.Head);
                    Vector3 behind=tracking.position-tracking.rotation*Vector3.forward*2; behind.y=Home.y; Cue(behind); golf.balls[1].position=behind+Vector3.right*.2f;
                    // Geometry pivot remains stable even when the physical sphere rotates.
                    golf.balls[0].rotation=Quaternion.Euler(70,28,40); break;
                case 5:
                    Check(!vr.ballLabels[1].gameObject.activeSelf,"Local number label disappears when the colored ball is behind the player");
                    Bounds visual=vr.ballVisuals[0].GetComponent<Renderer>().bounds;
                    Check(Vector3.Distance(visual.center,golf.balls[0].position+Vector3.up*.02135f)<.005f,"Doubled visual center stays stable while physical ball rolls");
                    localProgram.SendCustomEvent("WatchGame"); break;
                case 6:
                    Check(Mathf.Abs(player.GetAvatarEyeHeightAsMeters()-9.9f)<.03f&&!player.GetManualAvatarScalingAllowed(),"VR watching uses room scale with manual scaling disabled");
                    Check(player.GetJumpImpulse()>0&&Mathf.Abs(player.GetStrafeSpeed()-player.GetRunSpeed())<.01f,"VR spectator can jump and strafe normally at room scale");
                    localProgram.SendCustomEvent("ReturnToLobby"); break;
                case 7:
                    Check(Mathf.Abs(player.GetAvatarEyeHeightAsMeters()-initialHeight)<.03f&&!player.GetManualAvatarScalingAllowed(),"VR lobby restores original height while keeping script-only scaling");
                    VR(player,false); break;
                case 8:
                    Check(vr.woodHousings.activeSelf&&vr.boardControls.All(g=>g.activeSelf),"Desktop retains all common pocket decorations and placement controls");
                    Check(vr.ballVisuals.Select((t,i)=>Vector3.Distance(t.localScale,scales[i]*2)<.00001f).All(x=>x),"Desktop retains doubled visual ball sizes");
                    Check(!player.GetManualAvatarScalingAllowed(),"Desktop also uses script-only scaling");
                    localProgram.SendCustomEvent("EnterGame"); break;
                case 9:
                    Check(Mathf.Abs(player.GetAvatarEyeHeightAsMeters()-1.45f)<.02f&&player.GetJumpImpulse()>0&&Mathf.Abs(player.GetStrafeSpeed()-player.GetRunSpeed())<.01f,"Desktop fixed avatar height, jump and lateral speed match VR policy");
                    Check(golf.mobile.screenHud.activeSelf&&!golf.controls.gameObject.activeSelf&&vr.cueArrow.gameObject.activeSelf,"Desktop uses screen HUD and yellow arrow instead of floating cue sign");
                    Check(golf.mobile.turnLabel.text=="À VOUS DE JOUER"&&!vr.turnNotice.gameObject.activeSelf,"Desktop turn notification appears in screen overlay");
                    Cue(Home); Rpc(player,"BeginVRPlacement"); Check(Get<int>("cuePlacementMode")==1,"Desktop sender can reposition cue on starting line");
                    Rpc(player,"FinishVRPlacement",.5f); TestEdges();
                    int before=Get<int>("gameNumber"); Rpc(player,"RequestNextRack"); Check(Get<int>("gameNumber")==before+1,"Desktop can reset an unfinished game");
                    player.TeleportTo(Home+new Vector3(1,.1f,0),Quaternion.identity);
                    Cue(Home); Rpc(player,"RequestShot",Vector3.right*Mathf.Sign(Home.x),1f); Check(!Get<bool>("shotInProgress"),"Desktop authority rejects backward opening shot");
                    Rpc(player,"RequestShot",Vector3.right*Mathf.Sign(-Home.x),1f);
                    Check(Get<bool>("shotInProgress")&&lobby.match.vrRailColliders.activeSelf,"Desktop shot uses the same ball-only rail protection as VR");
                    before=Get<int>("gameNumber"); Rpc(player,"RequestNextRack"); Check(!Get<bool>("shotInProgress")&&Get<int>("gameNumber")==before+1,"Desktop new game interrupts moving balls");
                    golf.mobile.GetComponent<UdonBehaviour>().RunEvent("_onInputMethodChanged",("inputMethod",VRCInputMethod.Touch)); break;
                case 10:
                    Check((bool)golf.mobile.GetComponent<UdonBehaviour>().GetProgramVariable("touchControls")&&golf.mobile.screenHud.activeSelf,"Touch device uses screen buttons with common game features");
                    Check(vr.woodHousings.activeSelf&&vr.cueArrow.gameObject.activeSelf&&vr.recoverButtons.All(b=>b.interactable),"Mobile sees wood enclosures, cue arrow and enabled scoreboard placement buttons");
                    Cue(Home); Rpc(player,"BeginVRPlacement"); Rpc(player,"FinishVRPlacement",.75f);
                    Check(Get<int>("cuePlacementMode")==0&&Mathf.Abs(golf.balls[0].position.z-1.825f)<.002f,"Mobile cue placement commits final value on constrained line");
                    Rpc(player,"RequestNextRack");
                    var screen=VRC.SDK3.Rendering.VRCCameraSettings.ScreenCamera;
                    Vector3 inView=screen.Position+screen.Forward*3; inView.y=Home.y; Cue(inView); golf.balls[1].position=inView+Vector3.right*.2f; golf.balls[1].velocity=Vector3.zero; break;
                case 11:
                    Check(!vr.ballLabels[0].gameObject.activeSelf&&vr.ballLabels[1].gameObject.activeSelf,"Touch numbered ball label uses the actual screen camera; cue remains arrow-only");
                    var screenBehind=VRC.SDK3.Rendering.VRCCameraSettings.ScreenCamera;
                    Vector3 outsideView=screenBehind.Position-screenBehind.Forward*3; outsideView.y=Home.y; Cue(outsideView); golf.balls[1].position=outsideView+Vector3.right*.2f; break;
                case 12:
                    Check(!vr.ballLabels[1].gameObject.activeSelf,"Touch ball label disappears outside screen camera view");
                    Check(report.errors.Count==0,"No Udon or Unity runtime errors");
                    Finish(true); return;
            }
            phase++;
        }
        catch(Exception e) { report.error=e.ToString(); Finish(false); }
    }
    static void TestEdges()
    {
        Vector3[] starts={new Vector3(2,Home.y,3.73f),new Vector3(2,Home.y,-3.73f),new Vector3(7.54f,Home.y,1),new Vector3(-7.54f,Home.y,1)};
        for(int i=0;i<4;i++)
        {
            Cue(starts[i]); Rpc(player,"BeginVRPlacement"); Check(Get<int>("cuePlacementMode")==i+2,"Rail "+i+" permits nearby cue placement");
            Rpc(player,"MoveVRCue",2f); Vector3 p=golf.balls[0].position;
            Check(i<2?Mathf.Abs(p.x-starts[i].x)<.001f&&Mathf.Abs(Mathf.Abs(p.z)-3.31f)<.001f:Mathf.Abs(p.z-starts[i].z)<.001f&&Mathf.Abs(Mathf.Abs(p.x)-7.12f)<.001f,"Rail "+i+" constrains perpendicular motion to 50cm");
            Rpc(player,"FinishVRPlacement",1f);
        }
        Cue(new Vector3(2,Home.y,3.68f)); Rpc(player,"BeginVRPlacement"); Check(Get<int>("cuePlacementMode")==0,"Cue beyond 10cm surface clearance cannot be repositioned");
        Cue(new Vector3(0,Home.y,3.73f)); Rpc(player,"BeginVRPlacement"); Check(Get<int>("cuePlacementMode")==0,"Pocket opening is not treated as a cushion");
        Cue(Home); Rpc(player,"BeginVRPlacement");
        Vector3 saved=golf.balls[1].position; golf.balls[1].position=new Vector3(Home.x,Home.y,3.65f);
        Rpc(player,"MoveVRCue",1f); Check(Vector3.Distance(golf.balls[0].position,Home)<.001f,"Placement overlapping another physical ball is rejected");
        golf.balls[1].position=saved; Rpc(player,"CancelVRPlacement");
        Rpc(other,"BeginVRPlacement"); Check(Get<int>("cuePlacementMode")==0,"Non-playing sender cannot start placement");
    }
    static void TestRails()
    {
        Check(!Physics.GetIgnoreLayerCollision(23,25)&&Enumerable.Range(0,32).Where(i=>i!=23).All(i=>Physics.GetIgnoreLayerCollision(i,25)),"New rails collide exclusively with balls, never avatars or putters");
        Physics.SyncTransforms();
        Check(Physics.Raycast(new Vector3(2,4.82f,3.6f),Vector3.forward,.5f,1<<25),"Invisible rail seals low cushion gap");
        for(int i=0;i<6;i++)
        {
            Vector3 center=new Vector3(i%3==0?-7.62f:i%3==1?0:7.62f,4.82f,i<3?-3.81f:3.81f);
            Check(Physics.OverlapSphere(center,.15f,1<<25).Length==0,"Pocket "+i+" remains open through invisible rail system");
        }
        var scene=UnityEngine.SceneManagement.SceneManager.CreateScene("Isolated_Rail_Verification",new UnityEngine.SceneManagement.CreateSceneParameters(UnityEngine.SceneManagement.LocalPhysicsMode.Physics3D));
        var copy=Object.Instantiate(lobby.match.vrRailColliders); UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(copy,scene);
        var sphere=new GameObject("Shared_Physics_Ball_Test"); sphere.layer=23;
        UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(sphere,scene);
        var collider=sphere.AddComponent<SphereCollider>(); collider.radius=.02135f; collider.sharedMaterial=golf.balls[0].GetComponent<SphereCollider>().sharedMaterial;
        var body=sphere.AddComponent<Rigidbody>(); body.useGravity=false; body.collisionDetectionMode=CollisionDetectionMode.ContinuousDynamic;
        var physics=scene.GetPhysicsScene();
        foreach(var rail in copy.GetComponentsInChildren<BoxCollider>())
        {
            Vector3 inward=rail.size.x>rail.size.z?Vector3.back*Mathf.Sign(rail.transform.position.z):Vector3.left*Mathf.Sign(rail.transform.position.x);
            body.position=rail.transform.position+inward*.15f; body.velocity=-inward*3; body.angularVelocity=Vector3.zero;
            for(int s=0;s<12;s++) physics.Simulate(.02f);
            Check(Vector3.Dot(body.velocity,inward)>.1f,"Physical miniature sphere rebounds on "+rail.name+" (velocity="+body.velocity+", position="+body.position+")");
        }
        for(int i=0;i<6;i++)
        {
            Vector3 center=new Vector3(i%3==0?-7.62f:i%3==1?0:7.62f,4.82f,i<3?-3.81f:3.81f);
            Vector3 outward=i<3?Vector3.back:Vector3.forward; body.position=center-outward*.3f; body.velocity=outward*2; body.angularVelocity=Vector3.zero;
            for(int s=0;s<20;s++) physics.Simulate(.02f);
            Check(Vector3.Dot(body.position-center,outward)>.2f,"Physical ball passes through pocket opening "+i);
        }
        Object.DestroyImmediate(copy); Object.DestroyImmediate(sphere); UnityEngine.SceneManagement.SceneManager.UnloadSceneAsync(scene);
    }
    static void RenderViews()
    {
        // Exclude simulator menus from artifact cameras; these are not world UI.
        var simulatorCanvases=Object.FindObjectsOfType<Canvas>().Where(c=>c.transform.root.name.Contains("ClientSim")&&c.gameObject.activeSelf).ToArray();
        foreach(var canvas in simulatorCanvases) canvas.gameObject.SetActive(false);
        var go=new GameObject("VR_Verification_Camera"); var camera=go.AddComponent<Camera>(); camera.nearClipPlane=.02f; camera.farClipPlane=140; camera.fieldOfView=80;
        var head=player.GetTrackingData(VRCPlayerApi.TrackingDataType.Head);
        camera.transform.SetPositionAndRotation(head.position,head.rotation);
        NocturneGameBuilder.Render(camera,"VR_Player_View.png",1440,900);
        vr.turnNotice.gameObject.SetActive(false);
        camera.transform.position=new Vector3(9.6f,8,-6.3f); camera.transform.LookAt(new Vector3(7.62f,4.8f,-3.81f)); camera.fieldOfView=52;
        NocturneGameBuilder.Render(camera,"VR_Pocket_Housing.png",1440,900);
        camera.transform.position=new Vector3(0,7.4f,0); camera.transform.LookAt(new Vector3(0,7.4f,5.75f)); camera.fieldOfView=48;
        NocturneGameBuilder.Render(camera,"VR_Scoreboard.png",1440,1000);
        Object.DestroyImmediate(go);
        foreach(var canvas in simulatorCanvases) canvas.gameObject.SetActive(true);
    }
    static void Finish(bool success)
    { report.success=success; File.WriteAllText("ArtSource/Game/vr-test-report.json",JsonUtility.ToJson(report,true)); File.Delete(Request); EditorApplication.isPlaying=false; }
}
