using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using VRC.SDKBase;
using VRC.SDK3.ClientSim;
using VRC.Udon;

// Explicit ClientSim regression check. No scene save, model import or builder.
[InitializeOnLoad]
public static class NocturneDesktopInputVerification
{
    const string Request = "ArtSource/Game/desktop-input-test.request";
    const string Output = "ArtSource/Game/desktop-input-test.json";
    const string Running = "ArtSource/Game/desktop-input-test.running";
    const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    static int phase;
    static double next, deadline;
    static bool ownsPlay;
    static NocturneGolfController golf;
    static NocturneMobileControls hud;
    static NocturnePutter club;
    static UdonBehaviour game, ui, match;
    static Vector3 before;
    [Serializable] class Report
    {
        public bool success;
        public string error, buildTarget;
        public string scope = "ClientSim Udon VM: desktop/touch detection, native pickup, lock and shot methods used by E/F. Physical keyboard input is not injected.";
        public List<string> checks = new List<string>();
        public List<string> errors = new List<string>();
    }
    static Report report = new Report();
    static NocturneDesktopInputVerification()
    {
        ownsPlay = File.Exists(Running);
        if (ownsPlay) deadline = EditorApplication.timeSinceStartup + 100;
        report.buildTarget = EditorUserBuildSettings.activeBuildTarget.ToString();
        EditorApplication.update += Tick;
        Application.logMessageReceived += Log;
    }
    static void Log(string message, string stack, LogType type)
    {
        if (File.Exists(Request) && ownsPlay && (type == LogType.Error || type == LogType.Exception)) report.errors.Add(message);
    }
    static T Value<T>(UdonBehaviour program, string key) { return (T)program.GetProgramVariable(key); }
    static void Check(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException(description);
        report.checks.Add(description);
    }
    static void Tick()
    {
        if (!File.Exists(Request) || EditorApplication.isCompiling || EditorApplication.isUpdating || BuildPipeline.isBuildingPlayer) return;
        try
        {
            if (!ownsPlay)
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Existing Play session left untouched; stop it before requesting this test.");
                if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().path != NocturneGameBuilder.ScenePath) throw new InvalidOperationException("Unexpected active scene; no scene was opened or saved.");
                report.buildTarget = EditorUserBuildSettings.activeBuildTarget.ToString();
                ownsPlay = true; deadline = EditorApplication.timeSinceStartup + 100;
                File.WriteAllText(Running, "Owned temporary Play session");
                EditorApplication.isPlaying = true; return;
            }
            if (EditorApplication.timeSinceStartup > deadline) throw new TimeoutException("Desktop test phase " + phase);
            if (!EditorApplication.isPlaying || !Utilities.IsValid(Networking.LocalPlayer) || EditorApplication.timeSinceStartup < next) return;
            next = EditorApplication.timeSinceStartup + 1;
            switch (phase)
            {
                case 0:
                    next += 3; break;
                case 1:
                    golf = UnityEngine.Object.FindObjectOfType<NocturneGolfController>(); hud = golf.mobile;
                    game = golf.GetComponent<UdonBehaviour>(); ui = hud.GetComponent<UdonBehaviour>(); match = golf.match.GetComponent<UdonBehaviour>();
                    Resources.FindObjectsOfTypeAll<ClientSimMenu>().First(m=>m.gameObject.scene.IsValid()).CloseMenu();
                    Check(!Value<bool>(ui, "touchControls"), "Desktop ClientSim is not classified as touch on build target " + report.buildTarget);
                    golf.lobby.GetComponent<UdonBehaviour>().SendCustomEvent("EnterGame"); next += 2; break;
                case 2:
                    Check(Mathf.Abs(Networking.LocalPlayer.GetAvatarEyeHeightAsMeters()-golf.lobby.gameEyeHeight)<.02f && golf.lobby.gameEyeHeight<1.25f, "Game entry applies reduced eye height calibrated to the upright putter");
                    club = golf.lobby.putters.First(p => p.activeSelf).GetComponent<NocturnePutter>();
                    var hand = Resources.FindObjectsOfTypeAll<ClientSimPlayerHand>().First(h => h.gameObject.scene.IsValid() && h.GetType().GetField("_player", Flags).GetValue(h) != null && h.GetType().GetField("handType", Flags).GetValue(h).ToString() == "RIGHT");
                    hand.GetType().GetMethod("Pickup", Flags).Invoke(hand, new object[] { club.GetComponent<ClientSimPickupHelper>() });
                    next += 1; break;
                case 3:
                    Check(club.pickup.IsHeld && game.GetProgramVariable("heldPutter") != null, "Native pickup assigns the held putter in Udon");
                    Check(club.head.position.y > club.grip.position.y + .25f, "Grabbed putter head is above the right hand in ClientSim");
                    Check(Value<bool>(ui, "hudVisible") && Value<bool>(ui, "flatControls") && hud.hudCanvas.enabled && !Value<bool>(ui, "focusActive"), "Desktop E/F input gate is open during gameplay");
                    game.SendCustomEvent("ToggleDirectionLock");
                    Check(Value<bool>(game, "directionLocked"), "The E lock handler locks aim with a held putter beside the cue");
                    game.SendCustomEvent("ToggleDirectionLock");
                    Check(!Value<bool>(game, "directionLocked"), "The E lock handler unlocks on the next call");
                    game.SendCustomEvent("ShootDesktop");
                    Check(Value<int>(game, "shotCount") == 0, "Shooting without locking is rejected");
                    ui.SetProgramVariable("touchInput", true); break;
                case 4:
                    Check(Value<bool>(ui, "touchControls"), "Touch simulation still enables the mobile controls");
                    ui.SetProgramVariable("touchInput", false); break;
                case 5:
                    Check(!Value<bool>(ui, "touchControls"), "Returning to desktop restores keyboard routing");
                    hud.hudCanvas.enabled = false; break;
                case 6:
                    Check(!Value<bool>(ui, "hudVisible"), "Client menu Canvas suppression still closes the input gate");
                    ui.SendCustomEvent("_ToggleLock");
                    Check(!Value<bool>(game, "directionLocked"), "Hidden HUD cannot lock aim");
                    hud.hudCanvas.enabled = true; break;
                case 7:
                    int ownTurn = Value<int>(match, "currentPlayerId");
                    match.SetProgramVariable("currentPlayerId", -1);
                    game.SendCustomEvent("ToggleDirectionLock");
                    Check(!Value<bool>(game, "directionLocked"), "Locking is rejected outside the player's turn");
                    match.SetProgramVariable("currentPlayerId", ownTurn);
                    game.SendCustomEvent("ToggleDirectionLock");
                    Check(Value<bool>(game, "directionLocked"), "Locking works again on the player's turn");
                    game.SetProgramVariable("aimDirection", Vector3.left * Mathf.Sign(golf.ballHomes[0].position.x));
                    before = golf.balls[0].position;
                    game.SendCustomEvent("ShootDesktop"); next+=2; break;
                case 8:
                    Check(Value<int>(game, "shotCount") == 1, "The F release handler produces one authorized shot (actual="+Value<int>(game,"shotCount")+", locked="+Value<bool>(game,"directionLocked")+", held="+club.pickup.IsHeld+", station="+golf.puttStation.GetComponent<UdonBehaviour>().GetProgramVariable("busy")+")");
                    Check(Vector3.Distance(before, golf.balls[0].position) > .05f, "The cue ball moves physically after that shot");
                    VerifyGripFrames();
                    Check(report.errors.Count == 0, "No runtime errors");
                    report.success = true; Finish(); return;
            }
            phase++;
        }
        catch (Exception e) { report.error = e.ToString(); Finish(); }
    }
    static void VerifyGripFrames()
    {
        var player = Networking.LocalPlayer.GetClientSimPlayer();
        var vrProperty = typeof(ClientSimPlayer).GetProperty("IsUserVR");
        bool wasVR = (bool)vrProperty.GetValue(player);
        try
        {
            foreach (bool vrMode in new[] { false, true })
            {
                vrProperty.SetValue(player, vrMode);
                foreach (var root in golf.lobby.putters)
                {
                    var p = root.GetComponent<NocturnePutter>();
                    bool active = root.activeSelf;
                    try
                    {
                        root.SetActive(true);
                        p.GetComponent<UdonBehaviour>().SendCustomEvent("ConfigureGrip");
                        Quaternion sdk = vrMode ? Quaternion.AngleAxis(30, Vector3.right) * Quaternion.LookRotation(Vector3.up, Vector3.right) : Quaternion.Euler(0,0,-90);
                        Quaternion oldPose=sdk*Quaternion.Inverse(Quaternion.AngleAxis(180,Vector3.forward)*sdk);
                        Quaternion newPose=sdk*Quaternion.Inverse(p.grip.localRotation);
                        Quaternion basePose=oldPose*Quaternion.AngleAxis(45,Vector3.up);
                        if(vrMode)
                        {
                            Check(Mathf.Abs(Vector3.Angle(newPose*Vector3.down,Vector3.up)-15f)<.01f,p.name+": VR shaft has a 15 degree natural forward inclination");
                            Check(Vector3.Dot(newPose*Vector3.down,Vector3.forward)>0,p.name+": VR inclination is toward the hand forward direction");
                            Check(Quaternion.Angle(Quaternion.AngleAxis(-15,Vector3.right)*newPose,basePose)<.02f,p.name+": VR inclination preserves the existing grip twist");
                        }
                        else Check(Quaternion.Angle(newPose,basePose)<.01f,p.name+": desktop grip remains unchanged");
                        Vector3 headFromHand = sdk * Quaternion.Inverse(p.grip.localRotation) * (p.head.localPosition - p.grip.localPosition);
                        Check(headFromHand.y > .5f, p.name + (vrMode ? " VR" : " PC") + ": head above the upright hand");
                        Check(p.grip.localPosition.y < -.04f && p.grip.localPosition.y > -.07f && Mathf.Abs(p.grip.localPosition.x) < .012f, p.name + ": right hand remains on the lower rubber handle");
                    }
                    finally { root.SetActive(active); }
                }
            }
        }
        finally
        {
            vrProperty.SetValue(player, wasVR);
            club.GetComponent<UdonBehaviour>().SendCustomEvent("ConfigureGrip");
        }
    }
    static void Finish()
    {
        File.WriteAllText(Output, JsonUtility.ToJson(report, true));
        File.Delete(Request);
        if (File.Exists(Running)) File.Delete(Running);
        if (ownsPlay) EditorApplication.isPlaying = false;
        ownsPlay = false; phase = 0;
    }
}
