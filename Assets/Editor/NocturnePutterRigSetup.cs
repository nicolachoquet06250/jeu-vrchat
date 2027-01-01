using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UdonSharpEditor;
using UdonSharp;

[InitializeOnLoad]
public static class NocturnePutterRigSetup
{
    const string Request="ArtSource/Game/putter-rig.request";
    const string Folder="Assets/NocturneGame/PutterRigs";
    class Piece{public int[] indices;public int[] triangles;public Vector3[] points;public Bounds bounds;public int bone;public bool solid;}
    class Model{public Mesh source;public List<Piece> pieces;public Vector3 upper,lower;public Mesh skin;public Mesh[] hulls;public Vector3[] hullCenters;public Vector3[] hullScales;public int gripPiece;}
    static NocturnePutterRigSetup(){EditorApplication.update+=Tick;}
    static void Tick()
    {
        if(!File.Exists(Request)||EditorApplication.isPlayingOrWillChangePlaymode||EditorApplication.isCompiling||EditorApplication.isUpdating)return;
        string mode=File.ReadAllText(Request).Trim();File.Delete(Request);
        try{Run(mode);}catch(Exception e){File.WriteAllText("ArtSource/Game/putter-rig-result.txt",e.ToString());Debug.LogException(e);}
    }
    static int Find(int[] parent,int x){while(parent[x]!=x){parent[x]=parent[parent[x]];x=parent[x];}return x;}
    static Model Analyse(Mesh mesh)
    {
        var v=mesh.vertices;var tris=mesh.triangles;int[] parent=Enumerable.Range(0,v.Length).ToArray();
        var welded=new Dictionary<Vector3Int,int>();
        for(int i=0;i<v.Length;i++)
        {
            var key=Vector3Int.RoundToInt(v[i]*1000000f);
            if(welded.TryGetValue(key,out int j))parent[Find(parent,i)]=Find(parent,j);else welded[key]=i;
        }
        for(int i=0;i<tris.Length;i+=3){parent[Find(parent,tris[i+1])]=Find(parent,tris[i]);parent[Find(parent,tris[i+2])]=Find(parent,tris[i]);}
        var pieces=new List<Piece>();
        foreach(var group in Enumerable.Range(0,v.Length).GroupBy(i=>Find(parent,i)))
        {
            var ids=group.ToArray();var points=ids.Select(i=>v[i]).Distinct().ToArray();var bounds=new Bounds(points[0],Vector3.zero);foreach(var p in points)bounds.Encapsulate(p);
            var ts=new List<int>();for(int i=0;i<tris.Length;i+=3)if(Find(parent,tris[i])==group.Key){ts.Add(tris[i]);ts.Add(tris[i+1]);ts.Add(tris[i+2]);}
            Vector3 normal=Vector3.zero;for(int i=1;i<points.Length-1&&normal.sqrMagnitude<1e-10f;i++)normal=Vector3.Cross(points[i]-points[0],points[i+1]-points[0]);
            normal.Normalize();bool solid=points.Any(p=>Mathf.Abs(Vector3.Dot(p-points[0],normal))>.00002f);
            pieces.Add(new Piece{indices=ids,triangles=ts.ToArray(),points=points,bounds=bounds,solid=solid});
        }
        var shaft=pieces.OrderByDescending(p=>p.bounds.size.y).First();
        if(shaft.bounds.size.y<.4f||shaft.bounds.size.x>.25f)throw new Exception("Unexpected shaft geometry in "+mesh.name);
        foreach(var p in pieces)p.bone=p==shaft?1:p.bounds.center.y<-.4f?2:0;
        var low=shaft.points.Where(p=>p.y<shaft.bounds.min.y+.015f).ToArray();var high=shaft.points.Where(p=>p.y>shaft.bounds.max.y-.015f).ToArray();
        Func<Vector3[],Vector3> average=a=>a.Aggregate(Vector3.zero,(sum,p)=>sum+p)/a.Length;
        int grip=pieces.FindIndex(p=>p.bone==0&&p.solid&&p.bounds.size.y>.15f);
        if(grip<0)throw new Exception("Grip not identified");
        return new Model{source=mesh,pieces=pieces,upper=average(high),lower=average(low),gripPiece=grip};
    }
    static void Run(string mode)
    {
        var scene=EditorSceneManager.GetActiveScene();if(scene.path!=NocturneGameBuilder.ScenePath)throw new Exception("Unexpected scene");
        var golf=UnityEngine.Object.FindObjectOfType<NocturneGolfController>();
        var models=golf.lobby.putters.Select(p=>Analyse(p.GetComponent<NocturnePutter>().visual.GetComponent<MeshFilter>().sharedMesh)).ToArray();
        var info=new System.Text.StringBuilder();
        for(int m=0;m<models.Length;m++)
        {
            var model=models[m];info.AppendLine(golf.lobby.putters[m].name+" upper="+model.upper.ToString("F6")+" lower="+model.lower.ToString("F6"));
            for(int i=0;i<model.pieces.Count;i++){var p=model.pieces[i];info.AppendLine("  "+i+" bone="+p.bone+" solid="+p.solid+" vertices="+p.points.Length+" triangles="+p.triangles.Length/3+" bounds="+p.bounds.ToString("F5"));}
        }
        File.WriteAllText("ArtSource/Game/putter-pieces.txt",info.ToString());
        if(mode=="inspect"){File.WriteAllText("ArtSource/Game/putter-rig-result.txt","INSPECTED");return;}
        string backup="ArtSource/Game/Before_Putter_Rig_"+DateTime.Now.ToString("yyyyMMdd_HHmmss")+".unity";
        if(!EditorSceneManager.SaveScene(scene,backup,true))throw new Exception("Scene backup failed");
        Directory.CreateDirectory(Folder);AssetDatabase.Refresh();
        for(int i=0;i<models.Length;i++)Generate(models[i],i);
        for(int i=0;i<models.Length;i++)
        {
            var putter=golf.lobby.putters[i].GetComponent<NocturnePutter>();var model=models[i];
            var bones=Rig(putter.visual,model);
            putter.shaftBone=bones[1];putter.headBone=bones[2];putter.shaftUpper=model.upper;putter.shaftTravel=model.upper-model.lower;
            putter.headRestInVisual=putter.visual.InverseTransformPoint(putter.head.position);
            putter.headSupportPoints=model.pieces.Where(p=>p.bone==2).SelectMany(p=>p.points).Distinct().ToArray();
            putter.minimumShaftFraction=.12f;putter.shaftFraction=1f;
            foreach(var box in putter.GetComponents<BoxCollider>())UnityEngine.Object.DestroyImmediate(box);
            var grab=putter.GetComponent<MeshCollider>();if(grab==null)grab=putter.gameObject.AddComponent<MeshCollider>();
            Matrix4x4 toRoot=putter.transform.worldToLocalMatrix*putter.visual.localToWorldMatrix;
            grab.sharedMesh=null;grab.cookingOptions=MeshColliderCookingOptions.None;
            grab.sharedMesh=SaveMesh(MeshForPiece(model,model.gripPiece,toRoot),Folder+"/Putter_"+i+"_GripPickup.asset");
            // The SDK needs a collider on the pickup itself. This fitted grip
            // trigger handles grabbing; normalized child hulls handle physics.
            grab.convex=true;grab.isTrigger=true;grab.contactOffset=.001f;
            putter.GetComponent<Rigidbody>().collisionDetectionMode=CollisionDetectionMode.ContinuousSpeculative;
            putter.GetComponent<Rigidbody>().isKinematic=true;putter.GetComponent<Rigidbody>().useGravity=false;
            for(int j=0;j<model.pieces.Count;j++)
            {
                var p=model.pieces[j];if(!p.solid)continue;
                var transform=Child(bones[p.bone],"Collider_"+j);
                transform.gameObject.layer=putter.gameObject.layer;
                transform.localPosition=model.hullCenters[j];transform.localScale=model.hullScales[j];
                var collider=transform.GetComponent<MeshCollider>();if(collider==null)collider=transform.gameObject.AddComponent<MeshCollider>();
                collider.sharedMesh=null;collider.cookingOptions=MeshColliderCookingOptions.None;
                collider.sharedMesh=model.hulls[j];collider.convex=true;collider.isTrigger=true;collider.contactOffset=.001f;
            }
            UdonSharpEditorUtility.CopyProxyToUdon(putter);EditorUtility.SetDirty(putter);
        }
        foreach(var replica in golf.match.clubReplicas)
        {
            replica.shaftBones=new Transform[models.Length];replica.headBones=new Transform[models.Length];replica.shaftTravels=new Vector3[models.Length];replica.shaftFraction=1f;
            for(int i=0;i<models.Length;i++)
            {
                var mesh=replica.variants[i].GetComponentInChildren<MeshFilter>(true);
                if(mesh.sharedMesh!=models[i].source)throw new Exception("Replica model mismatch");
                var bones=Rig(mesh.transform,models[i]);replica.shaftBones[i]=bones[1];replica.headBones[i]=bones[2];replica.shaftTravels[i]=models[i].upper-models[i].lower;
            }
            UdonSharpEditorUtility.CopyProxyToUdon(replica);EditorUtility.SetDirty(replica);
        }
        UdonSharp.Compiler.UdonSharpCompilerV1.CompileSync();
        if(UdonSharpProgramAsset.AnyUdonSharpScriptHasError())throw new Exception("Udon compilation failed");
        AssetDatabase.SaveAssets();EditorSceneManager.MarkSceneDirty(scene);
        if(!EditorSceneManager.SaveScene(scene))throw new Exception("Scene save failed");
        File.WriteAllText("ArtSource/Game/putter-rig-result.txt","SUCCESS: three skinned putters, fitted compound colliders and "+golf.match.clubReplicas.Length+" replica rigs; source meshes/materials preserved. Backup="+backup);
    }
    static Matrix4x4 ShaftMatrix(Model m){return Matrix4x4.TRS(m.upper,Quaternion.FromToRotation(Vector3.up,(m.lower-m.upper).normalized),Vector3.one);}
    static Mesh MeshForPiece(Model m,int index,Matrix4x4 matrix)
    {
        var p=m.pieces[index];var source=m.source.vertices;var map=new Dictionary<int,int>();
        for(int i=0;i<p.indices.Length;i++)map[p.indices[i]]=i;
        var mesh=new Mesh();mesh.vertices=p.indices.Select(i=>matrix.MultiplyPoint3x4(source[i])).ToArray();mesh.triangles=p.triangles.Select(i=>map[i]).ToArray();mesh.RecalculateBounds();return mesh;
    }
    static Mesh SaveMesh(Mesh mesh,string path)
    {
        mesh.name=Path.GetFileNameWithoutExtension(path);
        var existing=AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if(existing==null){AssetDatabase.CreateAsset(mesh,path);return mesh;}
        EditorUtility.CopySerialized(mesh,existing);UnityEngine.Object.DestroyImmediate(mesh);EditorUtility.SetDirty(existing);return existing;
    }
    static void Generate(Model model,int id)
    {
        var mesh=UnityEngine.Object.Instantiate(model.source);var weights=new BoneWeight[mesh.vertexCount];
        foreach(var p in model.pieces)foreach(int i in p.indices)weights[i]=new BoneWeight{boneIndex0=p.bone,weight0=1f};
        mesh.boneWeights=weights;mesh.bindposes=new[]{Matrix4x4.identity,ShaftMatrix(model).inverse,Matrix4x4.identity};
        model.skin=SaveMesh(mesh,Folder+"/Putter_"+id+"_Skinned.asset");model.hulls=new Mesh[model.pieces.Count];model.hullCenters=new Vector3[model.pieces.Count];model.hullScales=new Vector3[model.pieces.Count];
        for(int i=0;i<model.pieces.Count;i++)if(model.pieces[i].solid)
        {
            // Cook in normalized coordinates so PhysX tolerances do not erase
            // millimetre bevels. The child transform restores the exact size.
            var hull=MeshForPiece(model,i,model.pieces[i].bone==1?ShaftMatrix(model).inverse:Matrix4x4.identity);
            var center=hull.bounds.center;Vector3 scale=hull.bounds.size/10f;
            hull.vertices=hull.vertices.Select(v=>Vector3.Scale(v-center,new Vector3(1f/scale.x,1f/scale.y,1f/scale.z))).ToArray();hull.RecalculateBounds();
            model.hullCenters[i]=center;model.hullScales[i]=scale;
            model.hulls[i]=SaveMesh(hull,Folder+"/Putter_"+id+"_Collider_"+i+".asset");
        }
    }
    static Transform Child(Transform parent,string name)
    {
        var t=parent.Find(name);if(t==null){t=new GameObject(name).transform;t.SetParent(parent,false);}
        t.localPosition=Vector3.zero;t.localRotation=Quaternion.identity;t.localScale=Vector3.one;t.gameObject.layer=parent.gameObject.layer;return t;
    }
    static Transform[] Rig(Transform visual,Model m)
    {
        var original=visual.GetComponent<MeshRenderer>();var root=Child(visual,"Telescopic_Rig");
        var bones=new[]{Child(root,"Fixed_Grip"),Child(root,"Sliding_Shaft"),Child(root,"Rigid_Head")};
        bones[1].localPosition=m.upper;bones[1].localRotation=Quaternion.FromToRotation(Vector3.up,(m.lower-m.upper).normalized);
        var skin=root.GetComponent<SkinnedMeshRenderer>();if(skin==null)skin=root.gameObject.AddComponent<SkinnedMeshRenderer>();
        skin.sharedMesh=m.skin;skin.sharedMaterials=original.sharedMaterials;skin.bones=bones;skin.rootBone=root;
        skin.quality=SkinQuality.Bone1;skin.updateWhenOffscreen=false;skin.localBounds=m.source.bounds;
        skin.shadowCastingMode=original.shadowCastingMode;skin.receiveShadows=original.receiveShadows;
        skin.lightProbeUsage=original.lightProbeUsage;skin.reflectionProbeUsage=original.reflectionProbeUsage;
        original.enabled=false;EditorUtility.SetDirty(original);
        return bones;
    }
}
