using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

[InitializeOnLoad]
public static class NocturneTurnPutterUpdate
{
    const string Request="ArtSource/Game/turn-putter-update.request";
    static NocturneTurnPutterUpdate(){EditorApplication.update+=Tick;}
    static void Tick()
    {
        if(!File.Exists(Request)||EditorApplication.isPlayingOrWillChangePlaymode||EditorApplication.isCompiling||EditorApplication.isUpdating)return;
        File.Delete(Request);
        try
        {
            var scene=EditorSceneManager.GetActiveScene();
            if(scene.path!=NocturneGameBuilder.ScenePath)throw new Exception("Unexpected scene");
            if(!EditorSceneManager.SaveScene(scene,"ArtSource/Game/Before_TurnPutter_"+DateTime.Now.ToString("yyyyMMdd_HHmmss")+".unity",true))throw new Exception("Backup failed");
            var golf=UnityEngine.Object.FindObjectOfType<NocturneGolfController>();
            foreach(var root in golf.lobby.putters)
            {
                var body=root.GetComponent<Rigidbody>();body.isKinematic=true;body.useGravity=false;
                foreach(var collider in root.GetComponentsInChildren<Collider>(true)){collider.isTrigger=true;EditorUtility.SetDirty(collider);}
                EditorUtility.SetDirty(body);
            }
            const string path="Assets/NocturneGame/Materials/Cushion_Physics.physicMaterial";
            var material=AssetDatabase.LoadAssetAtPath<PhysicMaterial>(path);
            if(material==null){material=new PhysicMaterial("Cushion_Physics");AssetDatabase.CreateAsset(material,path);}
            material.staticFriction=0;material.dynamicFriction=0;material.frictionCombine=PhysicMaterialCombine.Minimum;
            material.bounciness=.82f;material.bounceCombine=PhysicMaterialCombine.Maximum;EditorUtility.SetDirty(material);
            foreach(var c in golf.match.vrRailColliders.GetComponentsInChildren<Collider>(true)){c.sharedMaterial=material;EditorUtility.SetDirty(c);}
            UdonSharp.Compiler.UdonSharpCompilerV1.CompileSync();
            if(UdonSharp.UdonSharpProgramAsset.AnyUdonSharpScriptHasError())throw new Exception("Udon compile failed");
            AssetDatabase.SaveAssets();EditorSceneManager.MarkSceneDirty(scene);
            if(!EditorSceneManager.SaveScene(scene))throw new Exception("Save failed");
            File.WriteAllText("ArtSource/Game/turn-putter-update.txt","SUCCESS: putters kinematic/trigger only; six cushions zero friction and 0.82 restitution. Scene saved.");
        }
        catch(Exception e){File.WriteAllText("ArtSource/Game/turn-putter-update.txt",e.ToString());Debug.LogException(e);}
    }
}
