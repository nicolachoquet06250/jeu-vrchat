using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;
using VRC.Udon;
using VRC.SDK3.ClientSim;
using Object = UnityEngine.Object;

// Explicit request only; exercises the real ClientSim player and backing Udon VM.
[InitializeOnLoad]
public static class NocturnePlayVerification
{
    const string Request = "ArtSource/Game/test.request";
    static double next, deadline;
    static int phase;
    static UdonBehaviour program;
    static NocturneLobbyController proxy;
    static VRCPlayerApi player;
    static NocturneGolfController golf;
    static UdonBehaviour golfProgram;
    static NocturnePutter club;
    static NocturneMobileControls mobile;
    static UdonBehaviour mobileProgram;
    static Vector3 lockedDirection, beforeShot;
    static int strokes;
    static float normalEyeHeight;
    static bool normalManualScaling;
    static Report report = new Report();
    [Serializable] public class Report
    {
        public bool success;
        public string error;
        public List<string> checks = new List<string>();
        public List<string> runtimeErrors = new List<string>();
    }
    static NocturnePlayVerification()
    {
        EditorApplication.update += Tick;
        Application.logMessageReceived += Log;
        deadline = EditorApplication.timeSinceStartup + 210;
    }
    static void Log(string message, string stack, LogType type)
    {
        if (!File.Exists(Request) || !EditorApplication.isPlaying) return;
        if (type == LogType.Exception || type == LogType.Error) report.runtimeErrors.Add(message);
    }
    static void Check(bool okay, string description)
    {
        if (!okay) throw new InvalidOperationException(description);
        report.checks.Add(description);
    }
    static T Value<T>(string name) { return (T)program.GetProgramVariable(name); }
    static void Click(string name)
    {
        if(name=="Lock_Direction_Button") { golf.mobile.lockButton.onClick.Invoke(); return; }
        if(name=="Desktop_Shoot_Button") { golf.mobile.shootButton.onClick.Invoke(); return; }
        if(name=="More_Power_Button") { golf.mobile.powerSlider.value=Mathf.Min(1,golf.mobile.powerSlider.value+.1f); return; }
        if(name=="Recover_Cue_Button") { golf.vr.recoverButtons[0].onClick.Invoke(); return; }
        GameObject.Find(name).GetComponent<Button>().onClick.Invoke();
    }
    static T GolfValue<T>(string name) { return (T)golfProgram.GetProgramVariable(name); }
    static void GrabClub()
    {
        var hand = Resources.FindObjectsOfTypeAll<ClientSimPlayerHand>().First(h =>
            h.gameObject.scene.IsValid() &&
            h.GetType().GetField("_player", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(h) != null &&
            h.GetType().GetField("handType", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(h).ToString() == "RIGHT");
        var helper = club.GetComponent<ClientSimPickupHelper>();
        Check(helper != null, "Native ClientSim pickup helper exists on selected club");
        hand.GetType().GetMethod("Pickup", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(hand, new object[] { helper });
    }
    static void RestoreBalls()
    {
        foreach (var ball in golf.balls)
        {
            int index = Array.IndexOf(golf.balls, ball);
            ball.position = golf.ballHomes[index].position;
            ball.velocity = Vector3.zero; ball.angularVelocity = Vector3.zero;
        }
        var cue = golf.balls[0].position;
        player.TeleportTo(new Vector3(cue.x + 1, 4.92f, cue.z), Quaternion.Euler(0,270,0));
    }
    static void InjectWristSample(Vector3 start, Vector3 end)
    {
        var udon = club.GetComponent<UdonBehaviour>();
        udon.SetProgramVariable("previousHead", start);
        udon.SetProgramVariable("previousTime", Time.time - .02f);
        udon.SetProgramVariable("armedAt", Time.time - 1f);
        udon.SetProgramVariable("sampling", true);
        Vector3 original = club.head.localPosition;
        club.head.position = end;
        udon.SendCustomEvent("SampleStroke");
        club.head.localPosition = original;
    }
    static void Tick()
    {
        if (!File.Exists(Request) || EditorApplication.isCompiling || EditorApplication.isUpdating) return;
        if (File.Exists("ArtSource/Game/build.request")) return;
        try
        {
            if (!EditorApplication.isPlayingOrWillChangePlaymode)
            {
                if (SessionState.GetBool("Nocturne.TestStarted", false))
                { SessionState.SetBool("Nocturne.TestStarted", false); return; }
                if (EditorSceneManager.GetActiveScene().isDirty)
                {
                    if (EditorSceneManager.GetActiveScene().path != NocturneGameBuilder.ScenePath)
                        throw new InvalidOperationException("Save the active scene before the play test.");
                    // The SDK may serialize its generated proxy on the editor update after scene construction.
                    EditorSceneManager.SaveScene(EditorSceneManager.GetActiveScene());
                }
                if (EditorSceneManager.GetActiveScene().path != NocturneGameBuilder.ScenePath)
                    EditorSceneManager.OpenScene(NocturneGameBuilder.ScenePath);
                SessionState.SetBool("Nocturne.TestStarted", true);
                EditorApplication.isPlaying = true;
                return;
            }
            if (!EditorApplication.isPlaying) return;
            double now = EditorApplication.timeSinceStartup;
            if (now > deadline) throw new TimeoutException("ClientSim play verification timed out at phase " + phase);
            if (now < next) return;
            next = now + 1.1;
            if (phase == 0)
            {
                player = Networking.LocalPlayer;
                if (player == null || !Utilities.IsValid(player)) return;
                proxy = Object.FindObjectOfType<NocturneLobbyController>();
                program = proxy.GetComponent<UdonBehaviour>();
                phase++; next = now + 4; return;
            }
            switch (phase)
            {
                case 1:
                    Check(Vector3.Distance(player.GetPosition(), proxy.lobbySpawn.position) < .6f, "Player spawns on circular welcome platform");
                    Check(!Value<bool>("inGame") && proxy.putters.All(p => !p.activeSelf), "No club is active before entry");
                    Click("Card_ARCADE"); break;
                case 2:
                    Check(Value<int>("selectedIndex") == 2 && proxy.selectionLabel.text.Contains("ARCADE"), "Arcade screenshot button updates personal selection");
                    Check(proxy.selectionFrames[2].color.g > .8f && proxy.selectionFrames[0].color.g < .3f, "Selection highlight follows clicked screenshot");
                    Click("Card_CLASSIQUE"); break;
                case 3:
                    Check(Value<int>("selectedIndex") == 0, "Classic screenshot button is wired to Udon");
                    Click("Card_MAILLET"); break;
                case 4:
                    Check(Value<int>("selectedIndex") == 1 && proxy.selectionLabel.text.Contains("MAILLET"), "Mallet screenshot button is wired to Udon");
                    Click("Enter_Game_Button"); break;
                case 5:
                    Check(Value<bool>("inGame"), "Enter button changes local player mode");
                    var delta = player.GetPosition() - proxy.whiteBall.position; delta.y = 0;
                    Check(delta.magnitude < 1.4f && delta.magnitude > .6f, "Entry teleports beside the cue ball");
                    Check(proxy.putters.Count(p => p.activeSelf) == 1 && proxy.putters[1].activeSelf, "Only the selected putter appears");
                    Check(player.GetPosition().y >= 4.7f, "Player stands on the giant billiard surface");
                    foreach (Transform pocket in GameObject.Find("Six_Visible_Pocket_Markers").transform)
                        Check(Physics.Raycast(pocket.position + Vector3.up, Vector3.down, 2f, 1 << 22), "Player-only floor covers " + pocket.name);
                    player.TeleportTo(new Vector3(10, 4.92f, 0), Quaternion.identity); break;
                case 6:
                    Check(Mathf.Abs(player.GetPosition().x) < 8.5f && Value<int>("rescueCount") > 0, "Outside-table position is recovered beside cue ball");
                    player.TeleportTo(new Vector3(0, 4.45f, 0), Quaternion.identity); break;
                case 7:
                    // ClientSim can resolve the overlap through the collider before Udon needs to rescue.
                    Check(player.GetPosition().y >= 4.7f && Value<bool>("inGame"), "Under-table position returns to the playing surface: " + player.GetPosition());
                    Check(!Physics.GetIgnoreLayerCollision(10, 22) && Physics.GetIgnoreLayerCollision(13, 22), "Player-only collision filtering remains correct in Play mode");
                    proxy.putters[1].GetComponent<Rigidbody>().position = new Vector3(0, 2, 0); break;
                case 8:
                    Check(proxy.putters[1].transform.position.y > 4.4f, "Lost local putter is recovered onto playing surface: " + proxy.putters[1].transform.position + "; body=" + proxy.putters[1].GetComponent<Rigidbody>().position + "; active=" + proxy.putters[1].activeSelf + "; held=" + proxy.pickups[1].IsHeld + "; playing=" + Value<bool>("inGame"));
                    Click("Return_Button"); break;
                case 9:
                    Check(!Value<bool>("inGame") && Vector3.Distance(player.GetPosition(), proxy.lobbySpawn.position) < .6f, "Return button teleports to welcome platform");
                    Check(Value<int>("selectedIndex") == 1 && proxy.putters.All(p => !p.activeSelf), "Returning preserves personal selection and hides clubs");
                    player.TeleportTo(new Vector3(-16, 4.92f, 0), Quaternion.identity); break;
                case 10:
                    Check(Vector3.Distance(player.GetPosition(), proxy.lobbySpawn.position) < .6f, "Circular platform out-of-bounds recovery works");
                    golf = proxy.golf; golfProgram = golf.GetComponent<UdonBehaviour>();
                    Check(golf.balls.All(b => Mathf.Abs(NocturneGolfBuilder.VisualDiameter(b.GetComponentInChildren<Renderer>()) - .0854f) < .0001f), "All 16 rotating ball meshes have an 85.4 mm visual diameter on desktop");
                    Check(golf.balls.All(b => b.GetComponentInChildren<Renderer>().sharedMaterial == AssetDatabase.LoadAssetAtPath<Material>("Assets/Billiard_Nocturne/Materials/Nocturne_Balls_Atlas.mat")), "Original billiard textures/material are preserved on every ball");
                    Click("Enter_Game_Button"); break;
                case 11:
                    club = proxy.putters[1].GetComponent<NocturnePutter>();
                    Vector3 heldHead = Quaternion.Euler(0,0,-90) * Quaternion.Inverse(club.grip.localRotation) * (club.head.localPosition - club.grip.localPosition);
                    Check(heldHead.y < -.5f && heldHead.z > .15f, "Desktop ExactGrip keeps the head below and forward of the hand");
                    GrabClub(); break;
                case 12:
                    Check(club.pickup.IsHeld && golfProgram.GetProgramVariable("heldPutter") != null, "Native pickup attaches the club and sends OnPickup to Udon");
                    Click("Lock_Direction_Button"); break;
                case 13:
                    Check(GolfValue<bool>("directionLocked"), "UI button locks aim while club is held");
                    lockedDirection = GolfValue<Vector3>("aimDirection");
                    player.TeleportTo(player.GetPosition(), Quaternion.Euler(0,30,0)); break;
                case 14:
                    club.GetComponent<UdonBehaviour>().OnPickupUseDown();
                    Check(GolfValue<bool>("directionLocked"), "Desktop pickup Use cannot unlock aim while clicking a UI button");
                    Check(Vector3.Dot(lockedDirection, GolfValue<Vector3>("aimDirection")) > .999f, "Looking elsewhere does not change locked shot direction");
                    var previewObject = new GameObject("Golf_Verification_Camera");
                    var previewCamera = previewObject.AddComponent<Camera>();
                    previewCamera.nearClipPlane = .025f; previewCamera.farClipPlane = 100; previewCamera.fieldOfView = 72;
                    previewCamera.transform.position = golf.balls[0].position + new Vector3(1.6f, 1.3f, 1.7f);
                    previewCamera.transform.LookAt(golf.balls[0].position + new Vector3(0,.35f,0));
                    NocturneGameBuilder.Render(previewCamera, "Golf_Controls.png", 1440, 960);
                    Object.DestroyImmediate(previewObject);
                    beforeShot = golf.balls[0].position;
                    Click("Desktop_Shoot_Button"); break;
                case 15:
                    Check(GolfValue<int>("shotCount") == 1, "Desktop shoot button produces one stroke");
                    Check(Vector3.Distance(beforeShot, golf.balls[0].position) > .15f, "Cue ball physically moves after desktop shot");
                    Check(Vector3.Dot(lockedDirection, GolfValue<Vector3>("lastShotDirection")) > .999f, "Shot velocity follows locked direction");
                    Click("Desktop_Shoot_Button");
                    Check(GolfValue<int>("shotCount") == 1, "Repeated shots are rejected while balls are moving");
                    RestoreBalls(); break;
                case 16:
                    // Authority now keeps controls locked until the previous shot is settled.
                    if ((bool)proxy.match.GetComponent<UdonBehaviour>().GetProgramVariable("shotInProgress")) return;
                    float priorPower = GolfValue<float>("power"); Click("More_Power_Button");
                    Check(GolfValue<float>("power") > priorPower, "Desktop power button changes strength");
                    Click("Recover_Cue_Button"); break;
                case 17:
                    Check((int)proxy.match.GetComponent<UdonBehaviour>().GetProgramVariable("cuePlacementMode")==1,"Desktop scoreboard starts constrained cue placement");
                    golf.vr.GetComponent<UdonBehaviour>().SendCustomEvent("ConfirmPlacement");
                    Check((int)proxy.match.GetComponent<UdonBehaviour>().GetProgramVariable("cuePlacementMode")==0,"Desktop player confirms placement without resetting other balls");
                    Click("Lock_Direction_Button");
                    lockedDirection = GolfValue<Vector3>("aimDirection"); strokes = GolfValue<int>("shotCount");
                    var center = golf.balls[0].position;
                    InjectWristSample(center - lockedDirection, center + lockedDirection);
                    Check(GolfValue<int>("shotCount") == strokes, "VR stroke rejects teleport-sized jumps");
                    InjectWristSample(center + lockedDirection * .08f, center - lockedDirection * .03f);
                    Check(GolfValue<int>("shotCount") == strokes, "VR stroke rejects the backswing");
                    InjectWristSample(center - lockedDirection * .08f + Vector3.up, center + lockedDirection * .03f + Vector3.up);
                    Check(GolfValue<int>("shotCount") == strokes, "VR stroke rejects a head that misses the ball");
                    InjectWristSample(center - lockedDirection * .08f, center + lockedDirection * .03f);
                    Check(GolfValue<int>("shotCount") == strokes + 1, "Swept VR head sample strikes through the real Udon stroke path");
                    Check(Vector3.Dot(lockedDirection, GolfValue<Vector3>("lastShotDirection")) > .999f, "VR stroke respects locked trajectory");
                    RestoreBalls(); break;
                case 18:
                    if ((bool)proxy.match.GetComponent<UdonBehaviour>().GetProgramVariable("shotInProgress")) return;
                    var freeDirection = Quaternion.AngleAxis(25, Vector3.up) * GolfValue<Vector3>("aimDirection");
                    var freeCenter = golf.balls[0].position;
                    strokes = GolfValue<int>("shotCount");
                    InjectWristSample(freeCenter - freeDirection * .08f, freeCenter + freeDirection * .03f);
                    Check(GolfValue<int>("shotCount") == strokes + 1, "Unlocked VR stroke is accepted");
                    Check(Vector3.Dot(freeDirection, GolfValue<Vector3>("lastShotDirection")) > .999f, "Unlocked VR ball follows the wrist stroke direction");
                    RestoreBalls();
                    club.pickup.Drop(); break;
                case 19:
                    strokes = GolfValue<int>("shotCount"); Click("Desktop_Shoot_Button");
                    Check(GolfValue<int>("shotCount") == strokes, "Cannot shoot without holding a putter");
                    Check(!GolfValue<bool>("directionLocked"), "Dropping the club clears the lock");
                    Click("Return_Button"); break;
                case 20:
                    Check(!golf.controls.gameObject.activeSelf && !golf.aimLine.enabled, "Returning to lobby hides shot controls and aim line");
                    Click("Enter_Game_Button"); break;
                case 21:
                    RestoreBalls(); GrabClub();
                    mobile = golf.mobile; mobileProgram = mobile.GetComponent<UdonBehaviour>();
                    mobileProgram.RunEvent("_onInputMethodChanged", ("inputMethod",VRCInputMethod.Touch));
                    mobileProgram.RunEvent("_onScreenUpdate", ("data",new VRC.SDK3.Platform.ScreenUpdateData { resolution=new Vector2(1920,1080) }));
                    break;
                case 22:
                    if ((bool)proxy.match.GetComponent<UdonBehaviour>().GetProgramVariable("shotInProgress")) return;
                    Check((bool)mobileProgram.GetProgramVariable("touchControls")&&mobile.screenHud.activeSelf&&!golf.controls.gameObject.activeSelf,"Touch input automatically displays screen HUD and hides world shot controls");
                    Check(!mobile.shootButton.interactable,"Touch shooting requires an explicit direction lock");
                    mobile.powerSlider.value=.72f;
                    Check(Mathf.Abs(GolfValue<float>("power")-.72f)<.001f,"Touch slider changes shot strength without a keyboard");
                    strokes=GolfValue<int>("shotCount"); mobile.shootButton.onClick.Invoke();
                    Check(GolfValue<int>("shotCount")==strokes,"Unlocked touch shot cannot fire even through a direct UI event");
                    Vector3 beforeNudge=GolfValue<Vector3>("aimDirection");
                    mobile.rightButton.onClick.Invoke();
                    Check(GolfValue<bool>("directionLocked")&&Mathf.Abs(Vector3.Angle(beforeNudge,GolfValue<Vector3>("aimDirection"))-2)<.1f,"Touch fine-aim button locks direction and adjusts it by two degrees");
                    mobile.leftButton.onClick.Invoke();
                    Check(Vector3.Angle(beforeNudge,GolfValue<Vector3>("aimDirection"))<.1f,"Opposite fine-aim button reverses the adjustment");
                    lockedDirection=GolfValue<Vector3>("aimDirection");
                    player.TeleportTo(player.GetPosition(),Quaternion.Euler(0,30,0)); break;
                case 23:
                    Check(Vector3.Dot(lockedDirection,GolfValue<Vector3>("aimDirection"))>.999f,"Touch lock survives camera rotation");
                    Check(mobile.shootButton.interactable,"Touch fire button enables after locking a ready shot");
                    RenderMobileHud(1280,720,"Mobile_Landscape.png");
                    mobile.shootButton.onClick.Invoke(); break;
                case 24:
                    Check(GolfValue<int>("shotCount")==strokes+1&&Vector3.Dot(lockedDirection,GolfValue<Vector3>("lastShotDirection"))>.999f,"Touch fire produces one authorized shot along the locked direction");
                    Check(!mobile.shootButton.interactable&&!mobile.powerSlider.interactable,"Touch controls lock while the shot is in progress");
                    mobile.shootButton.onClick.Invoke();
                    Check(GolfValue<int>("shotCount")==strokes+1,"Repeated touch taps cannot double-fire");
                    RestoreBalls();
                    mobileProgram.RunEvent("_onScreenUpdate", ("data",new VRC.SDK3.Platform.ScreenUpdateData { resolution=new Vector2(720,1280) })); break;
                case 25:
                    if ((bool)proxy.match.GetComponent<UdonBehaviour>().GetProgramVariable("shotInProgress")) return;
                    Check((bool)mobileProgram.GetProgramVariable("portrait")&&mobile.scaler.referenceResolution==new Vector2(720,1280)&&mobile.panel.anchoredPosition.y==290,"Portrait layout adapts to orientation and clears the lower native controls");
                    RenderMobileHud(720,1280,"Mobile_Portrait.png");
                    mobileProgram.RunEvent("_onInputMethodChanged", ("inputMethod",VRCInputMethod.Mouse)); break;
                case 26:
                    Check(mobile.screenHud.activeSelf&&!golf.controls.gameObject.activeSelf,"Mouse input keeps screen controls and the floating arrow");
                    mobileProgram.RunEvent("_onInputMethodChanged", ("inputMethod",VRCInputMethod.Touch));
                    program.SendCustomEvent("ReturnToLobby"); break;
                case 27:
                    Check(mobile.hudGroup.alpha==0&&!mobile.hudGroup.blocksRaycasts,"Returning to lobby hides touch HUD");
                    normalEyeHeight=player.GetAvatarEyeHeightAsMeters(); normalManualScaling=player.GetManualAvatarScalingAllowed();
                    Click("Watch_Game_Button"); break;
                case 28:
                    Check(Value<bool>("spectating")&&!Value<bool>("inGame"),"Regarder enters spectator mode without joining the game");
                    Check(Mathf.Abs(player.GetAvatarEyeHeightAsMeters()-9.9f)<.02f,"Spectator eye height matches room and table scale x6");
                    Check(!player.GetManualAvatarScalingAllowed(),"Spectator size is controlled by the world");
                    Check(proxy.spectatorTableBarrier.activeSelf,"Spectator table barrier prevents entry from room floor");
                    Check(proxy.tableScoreboards.All(b=>b.position.z>25&&Mathf.Abs(b.localScale.x-.006f)<.0001f),"Spectator scoreboards move to the room wall and leave the billiard visible");
                    Check(proxy.putters.All(p=>!p.activeSelf)&&mobile.hudGroup.alpha==0&&!mobile.hudGroup.blocksRaycasts,"Spectator has no pickup or mobile shooting HUD");
                    Check(player.GetPosition().y<.5f&&Mathf.Abs(player.GetPosition().x)>9f,"Spectator spawns outside the billiard on the room floor");
                    program.SendCustomEvent("WatchGame"); strokes=GolfValue<int>("shotCount"); golfProgram.SendCustomEvent("ShootPC");
                    player.SetAvatarEyeHeightByMeters(2f); break;
                case 29:
                    Check(Mathf.Abs(player.GetAvatarEyeHeightAsMeters()-9.9f)<.02f,"Avatar height changes are corrected while spectating");
                    Check(GolfValue<int>("shotCount")==strokes,"Spectator cannot shoot");
                    var ids=(int[])proxy.match.GetComponent<UdonBehaviour>().GetProgramVariable("playerIds");
                    var active=(bool[])proxy.match.GetComponent<UdonBehaviour>().GetProgramVariable("playing");
                    Check(!active[Array.IndexOf(ids,player.playerId)],"Spectator is absent from active-player roster and scores");
                    player.TeleportTo(new Vector3(-20,.15f,10),Quaternion.identity); break;
                case 30:
                    Check(Vector3.Distance(player.GetPosition(),new Vector3(-20,0,10))<.7f&&Value<bool>("spectating"),"Room circulation does not trigger lobby rescue or scene respawn");
                    Check(Physics.Raycast(new Vector3(0,1,-10),Vector3.forward,5),"Spectator barrier blocks the approach under the billiard");
                    Click("Spectator_ReturnToLobby_West"); break;
                case 31:
                    Check(!Value<bool>("spectating")&&!proxy.spectatorTableBarrier.activeSelf,"Returning to lobby exits spectator mode and disables local barrier");
                    Check(proxy.tableScoreboards.All(b=>Mathf.Abs(b.position.z)<6&&Mathf.Abs(b.localScale.x-.0028f)<.0001f),"Player scoreboard placement is restored when leaving spectator mode");
                    Check(Mathf.Abs(player.GetAvatarEyeHeightAsMeters()-normalEyeHeight)<.02f&&player.GetManualAvatarScalingAllowed()==normalManualScaling,"Previous avatar size and scaling permissions are restored, including repeated Regarder clicks");
                    Check(Vector3.Distance(player.GetPosition(),proxy.lobbySpawn.position)<.6f,"Spectator return reaches the welcome platform");
                    program.SendCustomEvent("EnterGame"); break;
                case 32:
                    Check(Value<bool>("inGame")&&proxy.putters[Value<int>("selectedIndex")].activeSelf,"A former spectator can join with their selected putter");
                    program.SendCustomEvent("WatchGame"); break;
                case 33:
                    Check(Value<bool>("spectating")&&!Value<bool>("inGame")&&proxy.putters.All(p=>!p.activeSelf),"Switching from player to spectator removes equipment and participation");
                    Click("Spectator_EnterGame_East"); break;
                case 34:
                    Check(Value<bool>("inGame")&&!Value<bool>("spectating")&&Mathf.Abs(player.GetAvatarEyeHeightAsMeters()-1.45f)<.02f,"Rejoindre le jeu applies fixed player height and enters the table");
                    program.SendCustomEvent("WatchGame"); break;
                case 35:
                    program.RunEvent("_onPlayerRespawn",("player",player)); break;
                case 36:
                    Check(!Value<bool>("spectating")&&Mathf.Abs(player.GetAvatarEyeHeightAsMeters()-normalEyeHeight)<.02f,"Respawn restores normal size and exits spectator mode");
                    Check(Vector3.Distance(player.GetPosition(),proxy.lobbySpawn.position)<.6f,"Respawn safety returns the former spectator to the lobby");
                    Check(report.runtimeErrors.Count == 0, "No runtime errors during ClientSim verification");
                    Finish(true, null); return;
            }
            phase++;
        }
        catch (Exception e) { Finish(false, e.ToString()); }
    }
    static void Finish(bool success, string error)
    {
        report.success = success; report.error = error;
        File.WriteAllText("ArtSource/Game/playtest-report.json", JsonUtility.ToJson(report, true));
        File.Delete(Request);
        SessionState.SetBool("Nocturne.TestStarted", false);
        Debug.Log("NOCTURNE_PLAYTEST_" + (success ? "SUCCESS" : "FAILED: " + error));
        EditorApplication.isPlaying = false;
    }
    static void RenderMobileHud(int width,int height,string filename)
    {
        var canvas=mobile.screenHud.GetComponent<Canvas>();
        var obj=new GameObject("Mobile_HUD_Verification_Camera"); var camera=obj.AddComponent<Camera>();
        camera.transform.position=golf.balls[0].position+new Vector3(1.7f,1.3f,1.8f); camera.transform.LookAt(golf.balls[0].position+Vector3.up*.15f);
        camera.nearClipPlane=.01f; camera.fieldOfView=75;
        var target=new RenderTexture(width,height,24); camera.targetTexture=target;
        canvas.renderMode=RenderMode.ScreenSpaceCamera; canvas.worldCamera=camera; canvas.planeDistance=.2f;
        typeof(CanvasScaler).GetMethod("Handle",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(mobile.scaler,null);
        Canvas.ForceUpdateCanvases();
        foreach(var label in canvas.GetComponentsInChildren<TMPro.TextMeshProUGUI>()) label.ForceMeshUpdate();
        // Render the HUD with its own camera so scene transparent geometry cannot
        // cover it; the real game uses ScreenSpaceOverlay and has the same ordering.
        canvas.gameObject.SetActive(false); camera.Render(); canvas.gameObject.SetActive(true);
        var uiObject=new GameObject("Mobile_HUD_UI_Camera"); var uiCamera=uiObject.AddComponent<Camera>();
        uiCamera.CopyFrom(camera); uiCamera.clearFlags=CameraClearFlags.Depth;
        uiCamera.transform.SetPositionAndRotation(new Vector3(0,1000,0),Quaternion.identity);
        canvas.worldCamera=uiCamera;
        Canvas.ForceUpdateCanvases();
        foreach(var label in canvas.GetComponentsInChildren<TMPro.TextMeshProUGUI>()) label.ForceMeshUpdate();
        uiCamera.Render();
        var previous=RenderTexture.active; RenderTexture.active=target;
        var output=new Texture2D(width,height,TextureFormat.RGB24,false); output.ReadPixels(new Rect(0,0,width,height),0,0); output.Apply();
        File.WriteAllBytes("ArtSource/Game/"+filename,output.EncodeToPNG()); RenderTexture.active=previous;
        canvas.renderMode=RenderMode.ScreenSpaceOverlay; canvas.worldCamera=null;
        camera.targetTexture=null; uiCamera.targetTexture=null; Object.DestroyImmediate(uiObject); Object.DestroyImmediate(target); Object.DestroyImmediate(output); Object.DestroyImmediate(obj);
    }
}
