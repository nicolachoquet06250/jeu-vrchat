using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using VRC.SDKBase;
using VRC.SDK3.UdonNetworkCalling;
using VRC.Udon;

// Opt-in physics regression on the real scene balls in a temporary Play session.
// No builder, model import, or scene save is used.
[InitializeOnLoad]
public static class NocturneBallPhysicsVerification
{
    const string Request = "ArtSource/Game/ball-physics-test.request";
    const string Running = "ArtSource/Game/ball-physics-test.running";
    const string Output = "ArtSource/Game/ball-physics-test.json";
    static bool ownsPlay;
    static int phase;
    static double next, deadline;
    static NocturneGolfController golf;
    static UdonBehaviour match, game;
    static Report report = new Report();
    [Serializable] class Report
    {
        public bool success;
        public string error;
        public string scope = "Actual scene Rigidbody/SphereCollider physics and Udon shot RPC in ClientSim. No multi-client transport test.";
        public List<string> checks = new List<string>();
        public List<string> observations = new List<string>();
        public List<string> errors = new List<string>();
    }
    static NocturneBallPhysicsVerification()
    {
        ownsPlay = File.Exists(Running); deadline = EditorApplication.timeSinceStartup + 120;
        EditorApplication.update += Tick;
        Application.logMessageReceived += (text, stack, type) =>
        { if (ownsPlay && File.Exists(Request) && (type == LogType.Error || type == LogType.Exception)) report.errors.Add(text); };
    }
    static T Get<T>(string key) { return (T)match.GetProgramVariable(key); }
    static void Set(string key, object value) { match.SetProgramVariable(key, value); }
    static void Check(bool ok, string description)
    { if (!ok) throw new InvalidOperationException(description); report.checks.Add(description); }
    static void Tick()
    {
        if (!File.Exists(Request) || EditorApplication.isCompiling || EditorApplication.isUpdating || BuildPipeline.isBuildingPlayer) return;
        try
        {
            if (!ownsPlay)
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Existing Play session left untouched.");
                if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().path != NocturneGameBuilder.ScenePath) throw new InvalidOperationException("Unexpected active scene.");
                ownsPlay = true; File.WriteAllText(Running, "Temporary physics verification");
                EditorApplication.isPlaying = true; return;
            }
            if (EditorApplication.timeSinceStartup > deadline) throw new TimeoutException("Physics test phase " + phase);
            if (!EditorApplication.isPlaying || !Utilities.IsValid(Networking.LocalPlayer) || EditorApplication.timeSinceStartup < next) return;
            if (phase == 0) { phase++; next = EditorApplication.timeSinceStartup + 4; return; }
            if (phase == 1)
            {
                golf = UnityEngine.Object.FindObjectOfType<NocturneGolfController>();
                match = golf.match.GetComponent<UdonBehaviour>(); game = golf.GetComponent<UdonBehaviour>();
                golf.lobby.GetComponent<UdonBehaviour>().SendCustomEvent("EnterGame");
                phase++; next = EditorApplication.timeSinceStartup + 3; return;
            }
            Verify();
            Check(report.errors.Count == 0, "No Udon or physics runtime errors");
            report.success = true; Finish();
        }
        catch (Exception e) { report.error = e.ToString(); Finish(); }
    }
    static float Radius(int i)
    {
        var c = golf.balls[i].GetComponent<SphereCollider>();
        return c.radius * Mathf.Max(Mathf.Abs(c.transform.lossyScale.x), Mathf.Abs(c.transform.lossyScale.y), Mathf.Abs(c.transform.lossyScale.z));
    }
    static Collider C(int i) { return golf.balls[i].GetComponent<SphereCollider>(); }
    static void Place(int i, Vector3 position)
    {
        golf.balls[i].position = position;
        golf.balls[i].transform.position = position;
    }
    static void Stage()
    {
        Set("preparingShot", false); Set("shotInProgress", true);
        match.SendCustomEvent("NotifyPutterContact");
        Set("shotInProgress", false); Set("roundOver", false); Set("pocketMask", 0);
        Set("cuePlacementMode", 0); Set("cueForwardOnly", false);
        Set("currentPlayerId", Networking.LocalPlayer.playerId); Set("nextContactRepair", -1f);
        for (int i = 0; i < golf.balls.Length; i++)
        {
            golf.ballSync[i].SetKinematic(false);
            var b = golf.balls[i]; b.constraints = RigidbodyConstraints.None;
            b.velocity = Vector3.zero; b.angularVelocity = Vector3.zero;
            b.position = new Vector3(3 + (i % 4) * .2f, golf.ballHomes[i].position.y, -2 + (i / 4) * .2f);
            b.transform.position = b.position; b.Sleep();
            for (int j = i + 1; j < golf.balls.Length; j++) Physics.IgnoreCollision(C(i), C(j), false);
        }
        Place(0, new Vector3(-.3f, golf.ballHomes[0].position.y, 0));
        Networking.LocalPlayer.TeleportTo(golf.balls[0].position + new Vector3(-.7f, .05f, 0), Quaternion.Euler(0,90,0));
        Physics.SyncTransforms();
    }
    static void Shot(float speed)
    {
        var metadata = match.GetNetworkCallingMetadata("RequestShot");
        Action action = () => match.RunEventAdvanced<object,object>("RequestShot", false, true,
            (metadata.Parameters[0].Name, Vector3.right), (metadata.Parameters[1].Name, speed));
        typeof(NetworkCalling).GetMethod("WithNetworkCallingContext", BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic, null,
            new[]{typeof(VRCPlayerApi),typeof(Action)}, null).Invoke(null, new object[]{Networking.LocalPlayer, action});
        Check(Get<bool>("shotInProgress"), "Authority accepts shot at " + speed + " m/s");
    }
    static void NextTurn()
    {
        Action action = () => match.RunEvent("RequestForceNextTurn");
        typeof(NetworkCalling).GetMethod("WithNetworkCallingContext", BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic, null,
            new[]{typeof(VRCPlayerApi),typeof(Action)}, null).Invoke(null, new object[]{Networking.LocalPlayer, action});
        Check(Get<bool>("preparingShot"), "Master turn transition starts preparation");
    }
    static void CheckPairs(bool ignored, string description)
    {
        for(int i=0;i<golf.balls.Length;i++) for(int j=i+1;j<golf.balls.Length;j++)
            Check(Physics.GetIgnoreCollision(C(i), C(j)) == ignored, description + ": " + i + " / " + j);
    }
    static void Steps(int count)
    {
        for (int i=0; i<count; i++)
        {
            match.RunEvent("_fixedUpdate"); game.RunEvent("_fixedUpdate");
            Physics.Simulate(Time.fixedDeltaTime);
        }
    }
    static void Verify()
    {
        SimulationMode simulation = Physics.simulationMode; Physics.simulationMode = SimulationMode.Script;
        try
        {
            var railRoot = (GameObject)match.GetProgramVariable("vrRailColliders");
            Check(railRoot.activeInHierarchy, "Under-cushion barriers remain active in ClientSim");
            NocturneRailGapUpdate.VerifyPhysicalRebounds(railRoot.GetComponentsInChildren<BoxCollider>(), golf.lobby.clothHeight);
            Check(true, "Six under-cushion barriers physically rebound balls at cloth height");
            VerifyCushionSpeeds(railRoot);
            for(int i=0;i<golf.balls.Length;i++)
                report.observations.Add(golf.balls[i].name+": mass="+golf.balls[i].mass+" radius="+Radius(i)+" kinematic="+golf.balls[i].isKinematic+" constraints="+golf.balls[i].constraints+" colliders="+golf.balls[i].GetComponentsInChildren<Collider>().Length);
            Stage(); NextTurn(); CheckPairs(true, "New turn ignores only ball pairs including cue");
            for(int i=0;i<golf.balls.Length;i++)
                Check(C(i).enabled && golf.balls[i].detectCollisions, "Ball collider remains enabled for cloth/rails: " + i);
            match.SendCustomEvent("NotifyPutterContact"); match.RunEvent("_fixedUpdate");
            Check(Get<bool>("preparingShot"), "Idle cue and rejected wrist contact preserve preparation");
            golf.balls[0].velocity = Vector3.down * .01f; match.RunEvent("_fixedUpdate");
            Check(Get<bool>("preparingShot"), "Vertical settling does not end preparation");
            Set("cuePlacementMode", 1); golf.balls[0].velocity = Vector3.right * .1f;
            match.RunEvent("_fixedUpdate");
            Check(Get<bool>("preparingShot"), "Scripted placement preserves preparation");
            Set("cuePlacementMode", 0); match.RunEvent("_fixedUpdate");
            Check(!Get<bool>("preparingShot"), "Cue horizontal movement ends preparation before simulation");
            CheckPairs(false, "Movement restores all ball pairs");
            golf.balls[0].velocity = Vector3.zero; match.RunEvent("_fixedUpdate");
            Check(!Get<bool>("ballCollisionsSuppressed"), "Stopping cue does not disable collisions again");
            NextTurn(); CheckPairs(true, "Following turn disables pairs again");
            Set("roundOver", true); match.RunEvent("_fixedUpdate");
            CheckPairs(false, "Game over restores collisions");
            // Near-contact velocities used to be erased before PhysX could resolve them.
            Stage();
            Place(1, golf.balls[0].position + Vector3.right*(Radius(0)+Radius(1)));
            Set("shotInProgress", true); Set("cueTailUsed", true);
            golf.balls[0].velocity = Vector3.right*2; golf.balls[1].velocity = Vector3.right*.8f;
            match.RunEvent("_fixedUpdate");
            Check(Mathf.Abs(golf.balls[0].velocity.x-2)<.0001f && Mathf.Abs(golf.balls[1].velocity.x-.8f)<.0001f, "Contact reconciliation does not erase impact velocities during a shot");
            // Target accidentally left kinematic/frozen must return to dynamic on the authority.
            Stage(); Place(1, new Vector3(0,golf.ballHomes[1].position.y,0));
            golf.ballSync[1].SetKinematic(true); golf.balls[1].constraints=RigidbodyConstraints.FreezeAll;
            Physics.SyncTransforms(); Shot(2f);
            report.observations.Add("Before single: cue="+golf.balls[0].position.ToString("F4")+" target="+golf.balls[1].position.ToString("F4")+" ignored="+Physics.GetIgnoreCollision(C(0),C(1))+" layerIgnored="+Physics.GetIgnoreLayerCollision(golf.balls[0].gameObject.layer,golf.balls[1].gameObject.layer));
            Check(!golf.balls[1].isKinematic && golf.balls[1].constraints==RigidbodyConstraints.None, "ObjectSync target is dynamic and unconstrained before impact");
            float start = golf.balls[1].position.x; Steps(Mathf.CeilToInt(.5f / Time.fixedDeltaTime));
            report.observations.Add("Single impact: target dx="+(golf.balls[1].position.x-start)+", cue vx="+golf.balls[0].velocity.x+", target vx="+golf.balls[1].velocity.x);
            report.observations.Add("After single: cue="+golf.balls[0].position.ToString("F4")+" target="+golf.balls[1].position.ToString("F4"));
            Check(golf.balls[1].position.x > start+.15f, "Cue collision transfers motion to the numbered ball instead of bouncing off a wall");
            // Stationary rack may be temporarily de-collided, but every shot restores it.
            Stage(); int index=1; float d=Radius(1)*2+.0001f;
            var initial = new Vector3[golf.balls.Length];
            for(int row=0;row<5;row++) for(int column=0;column<=row;column++)
            {
                Place(index,new Vector3(row*d*Mathf.Sqrt(3)*.5f,golf.ballHomes[index].position.y,(column-row*.5f)*d));
                initial[index]=golf.balls[index].position; index++;
            }
            Physics.SyncTransforms(); NextTurn(); match.RunEvent("_fixedUpdate");
            Check(Get<bool>("ballCollisionsSuppressed"), "Rack stays de-collided during preparation");
            Shot(6f);
            CheckPairs(false, "Shot restores collisions before cue velocity");
            Steps(Mathf.CeilToInt(.8f / Time.fixedDeltaTime)); int moved=0;
            for(int i=1;i<16;i++) if(Vector3.Distance(initial[i],golf.balls[i].position)>.06f) moved++;
            report.observations.Add("Break: "+moved+" numbered balls moved more than 6 cm.");
            Check(moved>=6, "Breaking the rack disperses multiple balls through physical collisions");
            Check(!Get<bool>("ballCollisionsSuppressed"), "Rack collisions stay enabled throughout the shot");
            // Idle repair separates a real overlap, but never pulls apart/nonoverlapping
            // balls back together or changes their velocity.
            Stage();
            Place(1,golf.balls[0].position+Vector3.right*.01f);
            match.RunEvent("_fixedUpdate");
            Check(Vector3.Distance(golf.balls[0].position,golf.balls[1].position)>=Radius(0)+Radius(1), "Idle overlapping balls are separated to their actual collider diameter");
            Stage(); var cue=golf.balls[0].position;
            Place(1,cue+Vector3.right*(Radius(0)+Radius(1)+.0003f));
            match.RunEvent("_fixedUpdate");
            Check(golf.balls[0].position==cue, "Idle near-touching balls are not pulled together");
        }
        finally { Physics.simulationMode = simulation; }
    }
    static void VerifyCushionSpeeds(GameObject railRoot)
    {
        var probe=golf.balls[0].gameObject.AddComponent<NocturneCushionProbe>();
        foreach(var rail in railRoot.GetComponentsInChildren<BoxCollider>())
        foreach(float speed in new[]{.08f,.5f,1.5f,4f})
        foreach(float tangentSpeed in new[]{0f,.6f})
        {
            Stage();Steps(1);Set("shotInProgress",true);Set("cueTailUsed",true);
            Vector3 inward=rail.size.x>rail.size.z?Vector3.back*Mathf.Sign(rail.transform.position.z):Vector3.left*Mathf.Sign(rail.transform.position.x);
            Vector3 tangent=Vector3.Cross(Vector3.up,inward);
            float thickness=rail.size.x>rail.size.z?rail.bounds.extents.z:rail.bounds.extents.x;
            Vector3 p=rail.bounds.center+inward*(thickness+Radius(0)+.001f);p.y=golf.ballHomes[0].position.y;
            Place(0,p);golf.balls[0].velocity=-inward*speed+tangent*tangentSpeed;golf.balls[0].WakeUp();Physics.SyncTransforms();
            probe.hits="";
            float best=0;
            for(int step=0;step<12;step++){Steps(1);best=Mathf.Max(best,Vector3.Dot(golf.balls[0].velocity,inward));}
            report.observations.Add(rail.name+" approach="+speed+" tangent="+tangentSpeed+" rebound="+best+" hits="+probe.hits);
            if(speed>.15f)Check(best>speed*.55f&&best<speed*1.03f,"Damped cushion rebound without sticking/energy gain: "+rail.name+" at "+speed+" / tangent "+tangentSpeed);
            else Check(best<.1f,"Slow cushion approach is not artificially accelerated: "+rail.name);
        }
    }
    static void Finish()
    {
        File.WriteAllText(Output, JsonUtility.ToJson(report,true)); File.Delete(Request);
        if(File.Exists(Running)) File.Delete(Running);
        if(ownsPlay) EditorApplication.isPlaying=false;
        ownsPlay=false;
    }
}

public class NocturneCushionProbe:MonoBehaviour
{
    public string hits;
    void OnCollisionEnter(Collision c){hits+=" ENTER "+c.collider.name+" rel="+c.relativeVelocity+" normal="+(c.contactCount>0?c.GetContact(0).normal:Vector3.zero)+" v="+GetComponent<Rigidbody>().velocity;}
}
