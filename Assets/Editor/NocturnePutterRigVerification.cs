using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEditor;
using VRC.SDKBase;
using VRC.SDK3.ClientSim;
using VRC.Udon;

[InitializeOnLoad]
public static class NocturnePutterRigVerification
{
    const string Request="ArtSource/Game/putter-rig-test.request",Running="ArtSource/Game/putter-rig-test.running";
    const BindingFlags Flags=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance;
    static bool owns;static int phase,model;static double next,deadline;
    static NocturneGolfController golf;static NocturnePutter club;static UdonBehaviour program;
    static GameObject support;static int remoteId;static NocturneClubReplica replica;
    [Serializable]class Report
    {
        public bool success;public string error;
        public string scope="ClientSim Udon VM, geometry baking, convex collider coverage, native pickup/drop, ground contact and simulated remote replica. Actual headsets and network transport not tested.";
        public List<string> checks=new List<string>();public List<string> errors=new List<string>();
    }
    static Report report=new Report();
    static NocturnePutterRigVerification()
    {
        owns=File.Exists(Running);deadline=EditorApplication.timeSinceStartup+180;EditorApplication.update+=Tick;
        Application.logMessageReceived+=(message,stack,type)=>{if(owns&&(type==LogType.Error||type==LogType.Exception))report.errors.Add(message);};
    }
    static void Check(bool value,string message){if(!value)throw new Exception(message);report.checks.Add(message);}
    static T Read<T>(UdonBehaviour b,string name){return (T)b.GetProgramVariable(name);}
    static void Pickup(NocturnePutter putter)
    {
        var hand=Resources.FindObjectsOfTypeAll<ClientSimPlayerHand>().First(h=>h.gameObject.scene.IsValid()&&h.GetType().GetField("_player",Flags).GetValue(h)!=null&&h.GetType().GetField("handType",Flags).GetValue(h).ToString()=="RIGHT");
        hand.GetType().GetMethod("Pickup",Flags).Invoke(hand,new object[]{putter.GetComponent<ClientSimPickupHelper>()});
    }
    static void Geometry()
    {
        var original=club.visual.GetComponent<MeshFilter>().sharedMesh;
        var renderer=club.visual.GetComponentInChildren<SkinnedMeshRenderer>();
        var baked=new Mesh();renderer.BakeMesh(baked);
        var source=original.vertices;var v=baked.vertices;var weights=renderer.sharedMesh.boneWeights;
        Check(v.Length==source.Length&&v.Select((p,i)=>Vector3.Distance(p,source[i])).Max()<.00001f,club.name+": original geometry is exact at full length");
        Check(original.uv.SequenceEqual(renderer.sharedMesh.uv)&&renderer.sharedMaterials.SequenceEqual(club.visual.GetComponent<MeshRenderer>().sharedMaterials),club.name+": original UVs and materials retained");
        var colliders=club.GetComponentsInChildren<Collider>(true).Where(c=>c.enabled).ToArray();
        Check(club.GetComponent<BoxCollider>()==null&&club.GetComponent<MeshCollider>()!=null&&colliders.All(c=>c is MeshCollider&&((MeshCollider)c).convex),club.name+": fitted convex pieces replace the single bounding box");
        Check(colliders.Length>=8&&colliders.Length<=10,club.name+": bounded compound collider count = "+colliders.Length);
        Physics.SyncTransforms();float miss=0,rayMiss=0;Vector3 worst=Vector3.zero,rayWorst=Vector3.zero;
        foreach(var vertex in source)
        {
            Vector3 world=club.visual.TransformPoint(vertex);
            float gap=colliders.Min(c=>Vector3.Distance(world,c.ClosestPoint(world)));if(gap>miss){miss=gap;worst=vertex;}
            float surfaceGap=float.PositiveInfinity;
            foreach(var c in colliders)
            {
                Vector3 outward=(world-c.bounds.center).normalized;
                if(c.Raycast(new Ray(world+outward*.03f,-outward),out RaycastHit hit,2f))
                    surfaceGap=Mathf.Min(surfaceGap,Mathf.Max(0,hit.distance-.03f)*Mathf.Abs(Vector3.Dot(outward,hit.normal)));
            }
            if(surfaceGap>rayMiss){rayMiss=surfaceGap;rayWorst=vertex;}
        }
        // Probe the cooked physical surface directly; ClosestPoint on tiny
        // convex shapes can stop at GJK tolerance rather than their surface.
        string coverage=club.name+": normal distance from rendered vertices to cooked collision surfaces is below 1.5 mm (max "+rayMiss+", vertex="+rayWorst.ToString("F6")+", ClosestPoint diagnostic="+miss+")";
        if(rayMiss<.0015f)Check(true,coverage);else report.errors.Add(coverage);
        Vector3 air=club.visual.TransformPoint(new Vector3(.16f,-.35f,0));
        Check(colliders.Min(c=>Vector3.Distance(air,c.ClosestPoint(air)))>.03f,club.name+": empty space beside shaft has no collider");
        // Independently verify the baked skin at half length, then reset via Udon.
        program.SetProgramVariable("previousHead",club.head.position);
        program.SetProgramVariable("shaftFraction",1f);
        club.shaftBone.localScale=new Vector3(1,.5f,1);club.headBone.localPosition=club.shaftTravel*.5f;
        renderer.BakeMesh(baked);v=baked.vertices;
        float gripError=0,headError=0;
        for(int i=0;i<v.Length;i++)
        {
            if(weights[i].boneIndex0==0)gripError=Mathf.Max(gripError,Vector3.Distance(v[i],source[i]));
            if(weights[i].boneIndex0==2)headError=Mathf.Max(headError,Vector3.Distance(v[i],source[i]+club.shaftTravel*.5f));
        }
        Check(gripError<.00001f&&headError<.00001f,club.name+": compressed grip is fixed and head is translated without distortion");
        program.SendCustomEvent("ResetShaftLength");UnityEngine.Object.DestroyImmediate(baked);
    }
    static void Ground(float height,float tilt)
    {
        club.transform.SetPositionAndRotation(new Vector3(40,20+height,40),Quaternion.Euler(0,0,tilt));
        club.GetComponent<Rigidbody>().position=club.transform.position;club.GetComponent<Rigidbody>().rotation=club.transform.rotation;
        program.SendCustomEvent("ResetShaftLength");Physics.SyncTransforms();
        Vector3 grip=club.grip.position;Vector3 fixedRoot=club.transform.position;Quaternion fixedRotation=club.transform.rotation;
        program.SetProgramVariable("previousHead",club.head.position);
        program.SendCustomEvent("UpdateTelescoping");Physics.SyncTransforms();
        float fraction=Read<float>(program,"shaftFraction");
        float bottom=club.headSupportPoints.Min(p=>club.visual.TransformPoint(p+club.headBone.localPosition).y);
        if(height<.8f)Check(fraction<.99f&&fraction>club.minimumShaftFraction&&Mathf.Abs(bottom-20.003f)<.0005f,club.name+": head rests on floor at height "+height+" / tilt "+tilt+" / length "+fraction);
        else Check(Mathf.Abs(fraction-1f)<.0001f&&bottom>20.1f,club.name+": raised club returns to full length then lifts off floor");
        Check(Vector3.Distance(grip,club.grip.position)<.00001f&&fixedRoot==club.transform.position&&Quaternion.Angle(fixedRotation,club.transform.rotation)<.001f,club.name+": hand anchor and root pose stay fixed");
        Check(Vector3.Distance(club.head.position,Read<Vector3>(program,"previousHead"))<.00001f,club.name+": telescoping displacement is excluded from the stroke sample");
        Check(Vector3.Distance(club.head.position,club.visual.TransformPoint(club.headRestInVisual+club.headBone.localPosition))<.00001f,club.name+": strike point tracks the deformed head");
    }
    static void Tick()
    {
        if(!File.Exists(Request)||EditorApplication.isCompiling||EditorApplication.isUpdating)return;
        try
        {
            if(!owns)
            {
                if(EditorApplication.isPlayingOrWillChangePlaymode)throw new Exception("Existing Play session left untouched");
                owns=true;File.WriteAllText(Running,"Owned rig verification");deadline=EditorApplication.timeSinceStartup+180;EditorApplication.isPlaying=true;return;
            }
            if(EditorApplication.timeSinceStartup>deadline)throw new Exception("Timeout at "+phase);
            if(!EditorApplication.isPlaying||!Utilities.IsValid(Networking.LocalPlayer)||EditorApplication.timeSinceStartup<next)return;
            next=EditorApplication.timeSinceStartup+1;
            switch(phase)
            {
                case 0:next+=3;break;
                case 1:
                    golf=UnityEngine.Object.FindObjectOfType<NocturneGolfController>();
                    Resources.FindObjectsOfTypeAll<ClientSimMenu>().First(m=>m.gameObject.scene.IsValid()).CloseMenu();
                    golf.lobby.GetComponent<UdonBehaviour>().SendCustomEvent("EnterGame");
                    support=GameObject.CreatePrimitive(PrimitiveType.Cube);support.name="Test_Ground";support.transform.position=new Vector3(40,19.95f,40);support.transform.localScale=new Vector3(4,.1f,4);
                    typeof(ClientSimPlayer).GetProperty("IsUserVR").SetValue(Networking.LocalPlayer.GetClientSimPlayer(),true);break;
                case 2:
                    foreach(var root in golf.lobby.putters)root.SetActive(false);
                    club=golf.lobby.putters[model].GetComponent<NocturnePutter>();club.gameObject.SetActive(true);program=club.GetComponent<UdonBehaviour>();
                    var body=club.GetComponent<Rigidbody>();body.isKinematic=true;body.interpolation=RigidbodyInterpolation.None;
                    club.transform.SetPositionAndRotation(new Vector3(40,21.2f,40),Quaternion.identity);body.position=club.transform.position;body.rotation=club.transform.rotation;
                    program.SetProgramVariable("droppedWaiting",true);program.SetProgramVariable("disappearAt",Time.time+1000);
                    Geometry();foreach(float tilt in new[]{-25f,0f,25f})foreach(float height in new[]{.4f,.6f,1.2f})Ground(height,tilt);
                    club.transform.position=new Vector3(0,golf.lobby.clothHeight+.7f,0);Pickup(club);
                    Check(club.pickup.IsHeld,club.name+": native VR grab works with the fitted grip collider");break;
                case 3:
                    club.pickup.Drop();Check(!club.pickup.IsHeld&&Read<bool>(program,"droppedWaiting"),club.name+": drop keeps the five-second lifecycle");
                    // ClientSim destroys the hand's FixedJoint at end of frame.
                    // Wait before moving the released body to the test floor.
                    phase=30;return;
                case 30:
                    club.GetComponent<Rigidbody>().isKinematic=true;club.transform.SetPositionAndRotation(new Vector3(40,21.1f,40),Quaternion.identity);
                    club.GetComponent<Rigidbody>().position=club.transform.position;club.GetComponent<Rigidbody>().rotation=club.transform.rotation;
                    club.GetComponent<Rigidbody>().velocity=Vector3.zero;club.GetComponent<Rigidbody>().angularVelocity=Vector3.zero;
                    program.SetProgramVariable("disappearAt",Time.time+1000);next+=2;phase=4;return;
                case 4:
                    Check(club.GetComponent<Rigidbody>().isKinematic&&!club.GetComponent<Rigidbody>().useGravity&&Vector3.Distance(club.transform.position,new Vector3(40,21.1f,40))<.002f,club.name+": released putter remains stationary with physics disabled");
                    model++;if(model<3){phase=2;return;}
                    ClientSimMain.SpawnRemotePlayer("Rig preview player");break;
                case 5:
                    var players=new VRCPlayerApi[VRCPlayerApi.GetPlayerCount()];VRCPlayerApi.GetPlayers(players);remoteId=players.First(p=>Utilities.IsValid(p)&&!p.isLocal).playerId;
                    replica=golf.match.clubReplicas[79];var r=replica.GetComponent<UdonBehaviour>();
                    var ids=Read<int[]>(golf.match.GetComponent<UdonBehaviour>(),"playerIds");ids[79]=remoteId;
                    r.SetProgramVariable("posePlayerId",remoteId);r.SetProgramVariable("selectedModel",2);r.SetProgramVariable("visible",true);r.SetProgramVariable("shaftFraction",.45f);r.SetProgramVariable("position",new Vector3(0,6,0));r.SetProgramVariable("rotation",Quaternion.identity);break;
                case 6:
                    Check(replica.variants[2].activeSelf&&Mathf.Abs(replica.shaftBones[2].localScale.y-.45f)<.002f,"Remote replica applies received shaft length on the correct putter model");
                    Check(Vector3.Distance(replica.headBones[2].localPosition,replica.shaftTravels[2]*.55f)<.002f,"Remote head follows the received shaft length");
                    Check(report.errors.Count==0,"No runtime errors");report.success=true;Finish();return;
            }
            phase++;
        }
        catch(Exception e){report.error=e.ToString();Finish();}
    }
    static void Finish(){File.WriteAllText("ArtSource/Game/putter-rig-test.json",JsonUtility.ToJson(report,true));File.Delete(Request);File.Delete(Running);if(owns)EditorApplication.isPlaying=false;owns=false;}
}
