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
using VRC.Udon.Common;

// Opt-in native ClientSim jump: sample the actual player trajectory and landing.
// No scene save, model import, custom trajectory or simulated physics stepping.
[InitializeOnLoad]
public static class NocturneSpectatorJumpVerification
{
    const string Request = "ArtSource/Game/spectator-jump-test.request";
    const string Running = "ArtSource/Game/spectator-jump-test.running";
    const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    static bool ownsPlay, airborne;
    static int phase, jumpIndex, rescues;
    static double deadline, next;
    static float startY, peakY, startedAt;
    static NocturneLobbyController lobby;
    static UdonBehaviour program;
    static ClientSimPlayerController controller;
    static VRCPlayerApi player;
    [Serializable] class Jump
    {
        public string mode;
        public float eyeHeight, impulse, gravity, height, duration, normalizedHeight;
    }
    [Serializable] class Report
    {
        public bool success;
        public string error;
        public string scope = "Real native ClientSim jump input and player trajectory in the scene; VR flag simulated, no headset test.";
        public List<Jump> jumps = new List<Jump>();
        public List<string> checks = new List<string>();
        public List<string> errors = new List<string>();
    }
    static Report report = new Report();
    static NocturneSpectatorJumpVerification()
    {
        ownsPlay = File.Exists(Running);
        deadline = EditorApplication.timeSinceStartup + 110;
        EditorApplication.update += Tick;
        Application.logMessageReceived += (text, stack, type) =>
        { if (ownsPlay && File.Exists(Request) && (type == LogType.Error || type == LogType.Exception)) report.errors.Add(text); };
    }
    static void Check(bool condition, string message)
    { if (!condition) throw new InvalidOperationException(message); report.checks.Add(message); }
    static void Tick()
    {
        if (!File.Exists(Request) || EditorApplication.isCompiling || EditorApplication.isUpdating) return;
        try
        {
            if (!ownsPlay)
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Existing Play session left untouched.");
                if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().path != NocturneGameBuilder.ScenePath) throw new InvalidOperationException("Unexpected active scene.");
                report = new Report(); ownsPlay = true; deadline = EditorApplication.timeSinceStartup + 110;
                File.WriteAllText(Running, "Temporary native jump verification");
                EditorApplication.isPlaying = true; return;
            }
            if (EditorApplication.timeSinceStartup > deadline) throw new TimeoutException("Jump test phase " + phase);
            if (!EditorApplication.isPlaying || !Utilities.IsValid(Networking.LocalPlayer) || EditorApplication.timeSinceStartup < next) return;
            player = Networking.LocalPlayer;
            if (phase == 0) { phase = 1; next = EditorApplication.timeSinceStartup + 4; return; }
            if (phase == 1)
            {
                lobby = UnityEngine.Object.FindObjectOfType<NocturneLobbyController>();
                program = lobby.GetComponent<UdonBehaviour>();
                controller = (ClientSimPlayerController)typeof(ClientSimPlayer).GetField("playerController", Flags).GetValue(player.GetClientSimPlayer());
                Resources.FindObjectsOfTypeAll<ClientSimMenu>().First(m => m.gameObject.scene.IsValid()).CloseMenu();
                BeginMode(); return;
            }
            if (phase == 2)
            {
                Check(player.IsPlayerGrounded(), "Grounded before jump " + jumpIndex);
                startY = peakY = player.GetPosition().y; startedAt = Time.time; airborne = false;
                rescues = (int)program.GetProgramVariable("rescueCount");
                report.jumps.Add(new Jump {
                    mode = new[] { "Game", "Spectator PC", "Game after spectator", "Spectator VR flag", "Lobby after spectator" }[jumpIndex],
                    eyeHeight = player.GetAvatarEyeHeightAsMeters(), impulse = player.GetJumpImpulse(), gravity = player.GetGravityStrength()
                });
                typeof(ClientSimPlayerController).GetMethod("JumpInput", Flags).Invoke(controller, new object[] { true, HandType.RIGHT });
                phase = 3; return;
            }
            if (phase == 3)
            {
                float y = player.GetPosition().y;
                peakY = Mathf.Max(peakY, y);
                if (!player.IsPlayerGrounded() && y > startY + .02f) airborne = true;
                if (Time.time - startedAt > 4) throw new InvalidOperationException("Native jump failed to land: " + report.jumps[jumpIndex].mode);
                if (!airborne || !player.IsPlayerGrounded()) return;
                var sample = report.jumps[jumpIndex];
                sample.height = peakY - startY; sample.duration = Time.time - startedAt;
                sample.normalizedHeight = sample.height / sample.eyeHeight;
                Check(sample.height > .2f, sample.mode + " rises and lands through native locomotion");
                Check(Mathf.Abs(y - startY) < .06f, sample.mode + " lands on original floor");
                Check((int)program.GetProgramVariable("rescueCount") == rescues, sample.mode + " is not interrupted by safety teleport");
                jumpIndex++;
                if (jumpIndex < 5) { BeginMode(); return; }
                var game = report.jumps[0];
                foreach (int index in new[] { 1, 3 })
                {
                    var spectator = report.jumps[index];
                    Check(Mathf.Abs(spectator.normalizedHeight - game.normalizedHeight) < .06f, spectator.mode + " matches game jump height relative to avatar");
                    Check(Mathf.Abs(spectator.duration - game.duration) < .12f, spectator.mode + " matches game jump airtime");
                }
                foreach (int index in new[] { 2, 4 })
                    Check(Mathf.Abs(report.jumps[index].impulse - game.impulse) < .001f && Mathf.Abs(report.jumps[index].gravity - game.gravity) < .001f,
                        report.jumps[index].mode + " restores normal native impulse and gravity");
                Check(report.errors.Count == 0, "No runtime errors");
                report.success = true; Finish();
            }
        }
        catch (Exception e) { report.error = e.ToString(); Finish(); }
    }
    static void BeginMode()
    {
        if (jumpIndex == 3) typeof(ClientSimPlayer).GetProperty("IsUserVR").SetValue(player.GetClientSimPlayer(), true);
        if (jumpIndex == 4) typeof(ClientSimPlayer).GetProperty("IsUserVR").SetValue(player.GetClientSimPlayer(), false);
        program.SendCustomEvent(jumpIndex == 1 || jumpIndex == 3 ? "WatchGame" : jumpIndex == 4 ? "ReturnToLobby" : "EnterGame");
        phase = 2; next = EditorApplication.timeSinceStartup + 3;
    }
    static void Finish()
    {
        File.WriteAllText("ArtSource/Game/spectator-jump-test.json", JsonUtility.ToJson(report, true));
        File.Delete(Request); if (File.Exists(Running)) File.Delete(Running);
        if (ownsPlay) EditorApplication.isPlaying = false;
        ownsPlay = false; phase = jumpIndex = 0;
    }
}
