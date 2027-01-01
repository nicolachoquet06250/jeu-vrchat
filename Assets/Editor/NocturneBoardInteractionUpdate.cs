using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.Components;

// Opt-in scene setting fix; never rebuilds objects or changes collision geometry.
[InitializeOnLoad]
public static class NocturneBoardInteractionUpdate
{
    const string Request="ArtSource/Game/board-interaction-update.request";
    static NocturneBoardInteractionUpdate() { EditorApplication.update+=Tick; }
    static void Tick()
    {
        if(!File.Exists(Request)||EditorApplication.isPlayingOrWillChangePlaymode||EditorApplication.isCompiling||EditorApplication.isUpdating) return;
        File.Delete(Request);
        try
        {
            var scene=EditorSceneManager.GetActiveScene();
            if(scene.path!=NocturneGameBuilder.ScenePath) throw new Exception("Unexpected scene");
            if(LayerMask.NameToLayer("NocturnePlayerSafety")!=22||LayerMask.NameToLayer("NocturneVRBallRails")!=25) throw new Exception("Unexpected barrier layers");
            string backup="ArtSource/Game/Before_Board_Interaction_"+DateTime.Now.ToString("yyyyMMdd_HHmmss")+".unity";
            if(!EditorSceneManager.SaveScene(scene,backup,true)) throw new Exception("Scene backup failed");
            var descriptor=UnityEngine.Object.FindObjectOfType<VRCSceneDescriptor>();
            var serialized=new SerializedObject(descriptor);
            var passthrough=serialized.FindProperty("interactThruLayers");
            int before=passthrough.intValue;
            // VRC serializes this mask relative to first user layer 22.
            // Ignore only invisible player safety and ball rails for UI/pickup
            // pointing. Their physical collisions remain fully enabled.
            passthrough.intValue|=(1<<(22-22))|(1<<(25-22));
            serialized.ApplyModifiedProperties();
            EditorSceneManager.MarkSceneDirty(scene);
            if(!EditorSceneManager.SaveScene(scene)) throw new Exception("Scene save failed");
            File.WriteAllText("ArtSource/Game/board-interaction-update-result.txt","SUCCESS: VRC interaction passthrough "+before+" -> "+passthrough.intValue+". Physics unchanged. Backup: "+backup);
        }
        catch(Exception e) { File.WriteAllText("ArtSource/Game/board-interaction-update-result.txt",e.ToString()); Debug.LogException(e); }
    }
}
