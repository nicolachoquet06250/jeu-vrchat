using System;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using VRC.SDK3.Components;

// Explicit, opt-in collider maintenance. Never imports or changes table meshes.
[InitializeOnLoad]
public static class NocturneRailGapUpdate
{
    const string Request = "ArtSource/Game/rail-gap.request";
    static NocturneRailGapUpdate() { EditorApplication.update += Tick; }
    static void Tick()
    {
        if (!File.Exists(Request) || EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating) return;
        string mode=File.ReadAllText(Request).Trim(); File.Delete(Request);
        try
        {
            if (EditorSceneManager.GetActiveScene().path != NocturneGameBuilder.ScenePath) throw new Exception("Unexpected active scene");
            var text = new StringBuilder();
            var table = GameObject.Find("Giant_Billiard_x6");
            text.AppendLine("Table " + table.transform.position + " rotation=" + table.transform.eulerAngles + " scale=" + table.transform.lossyScale);
            foreach (var r in table.GetComponentsInChildren<Renderer>(true))
                text.AppendLine("MESH " + r.name + " active="+r.gameObject.activeInHierarchy+" bounds="+r.bounds.ToString("F5")+" materials="+string.Join(",",r.sharedMaterials.Select(m=>m==null?"null":m.name)));
            var vertices = table.GetComponentsInChildren<MeshFilter>().SelectMany(f=>f.sharedMesh.vertices.Select(v=>f.transform.TransformPoint(v))).Where(v=>v.y>5.5f).Distinct().ToArray();
            File.WriteAllLines("ArtSource/Game/rail-gap-vertices.csv", vertices.Select(v=>string.Format(System.Globalization.CultureInfo.InvariantCulture,"{0:F5},{1:F5},{2:F5}",v.x,v.y,v.z)));
            foreach(var c in UnityEngine.Object.FindObjectsOfType<Collider>(true).Where(c=>c.gameObject.layer==25))
                text.AppendLine("RAIL "+c.name+" active="+c.gameObject.activeInHierarchy+" bounds="+c.bounds.ToString("F5")+" pos="+c.transform.position.ToString("F5"));
            var lobby=UnityEngine.Object.FindObjectOfType<NocturneLobbyController>();
            text.AppendLine("Cloth height="+lobby.clothHeight);
            if(mode=="apply") Apply(table, lobby, vertices, text);
            File.WriteAllText("ArtSource/Game/rail-gap-inspection.txt",text.ToString());
        }
        catch(Exception e) { File.WriteAllText("ArtSource/Game/rail-gap-error.txt",e.ToString()); Debug.LogException(e); }
    }
    static void Require(bool condition,string message) { if(!condition) throw new Exception(message); }
    static void Apply(GameObject table, NocturneLobbyController lobby, Vector3[] vertices, StringBuilder text)
    {
        var match=UnityEngine.Object.FindObjectOfType<NocturneMatchState>();
        var root=match.vrRailColliders;
        Require(root!=null,"Existing ball-rail root missing");
        var rails=root.GetComponentsInChildren<BoxCollider>(true).OrderBy(c=>c.name).ToArray();
        Require(rails.Length==6 && root.GetComponentsInChildren<Renderer>(true).Length==0,"Expected six invisible rail colliders only");
        Require(LayerMask.NameToLayer("NocturneGolfBalls")==23 && LayerMask.NameToLayer("NocturneVRBallRails")==25,"Unexpected layers");
        // Read the actual front lower vertices of the user's current cushions.
        // Their ends are deliberately asymmetric: never assume a mirrored model.
        float cloth=lobby.clothHeight;
        var tips=vertices.Where(v=>Mathf.Abs(v.y-(cloth+.066f))<.0002f).ToArray();
        Require(tips.Length==12,"Expected twelve current cushion-front endpoints");
        var ends=new Vector3[6][];
        for(int i=0;i<4;i++)
        {
            float z=i<2?-3.81f:3.81f;
            ends[i]=tips.Where(v=>Mathf.Abs(v.z-z)<.0002f && (i%2==0?v.x<0:v.x>0)).OrderBy(v=>v.x).ToArray();
        }
        for(int i=4;i<6;i++)
        {
            float x=i==4?-7.62f:7.62f;
            ends[i]=tips.Where(v=>Mathf.Abs(v.x-x)<.0002f).OrderBy(v=>v.z).ToArray();
        }
        for(int i=0;i<6;i++) Require(ends[i].Length==2,"Missing cushion endpoints "+i);
        string backup="ArtSource/Game/Before_Rail_Gap_"+DateTime.Now.ToString("yyyyMMdd_HHmmss")+".unity";
        Require(EditorSceneManager.SaveScene(table.scene,backup,true),"Could not back up current editor scene");
        Undo.IncrementCurrentGroup(); int group=Undo.GetCurrentGroup(); Undo.SetCurrentGroupName("Seal gaps below billiard cushions");
        try
        {
            Undo.RecordObject(root,"Enable ball rails"); Undo.RecordObject(root.transform,"Rail transform");
            root.transform.SetPositionAndRotation(Vector3.zero,Quaternion.identity); root.transform.localScale=Vector3.one; root.SetActive(true);
            const float thickness=.03f;
            float bottom=cloth-.06f, top=cloth+.168f;
            for(int i=0;i<6;i++)
            {
                var c=rails[i]; Undo.RecordObject(c,"Seal cushion gap"); Undo.RecordObject(c.transform,"Align cushion barrier"); Undo.RecordObject(c.gameObject,"Ball-only layer");
                Vector3 a=ends[i][0],b=ends[i][1],p=(a+b)*.5f; p.y=(bottom+top)*.5f;
                if(i<4) p.z+=Mathf.Sign(p.z)*thickness*.5f; else p.x+=Mathf.Sign(p.x)*thickness*.5f;
                c.transform.SetPositionAndRotation(p,Quaternion.identity); c.transform.localScale=Vector3.one;
                c.gameObject.layer=25; c.gameObject.SetActive(true); c.enabled=true; c.isTrigger=false; c.center=Vector3.zero;
                c.size=i<4?new Vector3(b.x-a.x,top-bottom,thickness):new Vector3(thickness,top-bottom,b.z-a.z);
                text.AppendLine("UPDATED "+c.name+" front endpoints="+a.ToString("F5")+" -> "+b.ToString("F5")+" vertical="+bottom+".."+top);
            }
            // Keep the existing ball-only layer policy, also serialized for VRC.
            var descriptor=UnityEngine.Object.FindObjectOfType<VRCSceneDescriptor>();
            var serialized=new SerializedObject(descriptor); var matrix=serialized.FindProperty("layerCollisionArr");
            Require(matrix.arraySize==1024,"Unexpected VRC collision matrix");
            for(int i=0;i<32;i++)
            {
                Physics.IgnoreLayerCollision(25,i,i!=23);
                matrix.GetArrayElementAtIndex(25*32+i).boolValue=i==23;
                matrix.GetArrayElementAtIndex(i*32+25).boolValue=i==23;
            }
            serialized.ApplyModifiedProperties(); Physics.SyncTransforms();
            Verify(rails,cloth,text);
            EditorSceneManager.MarkSceneDirty(table.scene);
            Require(EditorSceneManager.SaveScene(table.scene),"Scene save failed");
            Undo.CollapseUndoOperations(group);
            text.AppendLine("SUCCESS: Six barriers saved. Original current scene backup: "+backup);
        }
        catch { Undo.RevertAllDownToGroup(group); throw; }
    }
    static void Verify(BoxCollider[] rails,float cloth,StringBuilder text)
    {
        const float radius=.02135f;
        // Sphere sweeps cover the full band length at the actual ball height.
        for(int i=0;i<6;i++)
        {
            var c=rails[i]; var b=c.bounds;
            Vector3 outward=i<4?Vector3.forward*Mathf.Sign(b.center.z):Vector3.right*Mathf.Sign(b.center.x);
            for(int k=0;k<=20;k++)
            {
                Vector3 p=b.center; p.y=cloth+radius;
                if(i<4) p.x=Mathf.Lerp(b.min.x+.001f,b.max.x-.001f,k/20f); else p.z=Mathf.Lerp(b.min.z+.001f,b.max.z-.001f,k/20f);
                p-=outward*.2f;
                Require(Physics.SphereCast(p,radius,outward,out var hit,.4f,1<<25,QueryTriggerInteraction.Ignore)&&hit.collider==c,"Gap remains beneath "+c.name+" sample "+k);
            }
        }
        // Sweep through each complete entrance towards its pocket center.
        foreach(float z in new[]{-3.81f,3.81f}) foreach(float x in new[]{-7.62f,0f,7.62f})
        {
            Vector3 target=new Vector3(x,cloth+radius,z);
            Vector3 direction=new Vector3(x==0?0:Mathf.Sign(x),0,Mathf.Sign(z)).normalized;
            Vector3 side=Vector3.Cross(Vector3.up,direction);
            foreach(float offset in new[]{-.25f,0f,.25f})
                Require(!Physics.SphereCast(target-direction*1.1f+side*offset,radius,direction,out _,1.2f,1<<25,QueryTriggerInteraction.Ignore),"Barrier obstructs pocket "+target+" offset "+offset);
        }
        for(int i=0;i<32;i++) Require(Physics.GetIgnoreLayerCollision(25,i)==(i!=23),"Rail layer affects an unintended layer "+i);
        text.AppendLine("PASS: 126 ball-radius sweeps hit bands; 18 pocket-entry sweeps are clear; only ball layer collides.");
    }
    public static void VerifyPhysicalRebounds(BoxCollider[] rails,float cloth)
    {
        Require(Application.isPlaying,"Rebound verification requires Play mode");
        const float radius=.02135f;
        // Independent physics scene: verify real rebound without moving game balls.
        var test=SceneManager.CreateScene("RailGap_Physics_Test",new CreateSceneParameters(LocalPhysicsMode.Physics3D));
        try
        {
            var physics=test.GetPhysicsScene();
            foreach(var source in rails)
            {
                var wall=new GameObject("TestBarrier"); SceneManager.MoveGameObjectToScene(wall,test);
                wall.transform.position=source.transform.position;
                var c=wall.AddComponent<BoxCollider>(); c.size=source.size; c.sharedMaterial=source.sharedMaterial;
                Vector3 outward=source.size.x>source.size.z?Vector3.forward*Mathf.Sign(wall.transform.position.z):Vector3.right*Mathf.Sign(wall.transform.position.x);
                var ball=new GameObject("TestBall"); SceneManager.MoveGameObjectToScene(ball,test);
                Vector3 start=wall.transform.position-outward*.2f; start.y=cloth+radius; ball.transform.position=start;
                var sphere=ball.AddComponent<SphereCollider>(); sphere.radius=radius; sphere.sharedMaterial=source.sharedMaterial;
                var body=ball.AddComponent<Rigidbody>(); body.useGravity=false; body.mass=.046f; body.collisionDetectionMode=CollisionDetectionMode.ContinuousDynamic; body.velocity=outward*4;
                for(int step=0;step<10;step++) physics.Simulate(.01f);
                Require(Vector3.Dot(body.velocity,outward)<-.1f,"No physical rebound from "+source.name);
                UnityEngine.Object.DestroyImmediate(ball); UnityEngine.Object.DestroyImmediate(wall);
            }
        }
        finally { SceneManager.UnloadSceneAsync(test); }
    }
}
