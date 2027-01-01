using System;
using System.IO;
using System.Linq;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// One explicit scene calibration; meshes and pickup transforms are read-only.
[InitializeOnLoad]
public static class NocturnePlayerHeightUpdate
{
    const string Request="ArtSource/Game/player-height-update.request";
    static NocturnePlayerHeightUpdate() { EditorApplication.update+=Tick; }
    static void Tick()
    {
        if(!File.Exists(Request)||EditorApplication.isCompiling||EditorApplication.isUpdating) return;
        if(EditorApplication.isPlayingOrWillChangePlaymode)
        {
            if(EditorApplication.isPlaying && File.ReadAllText(Request).Trim()=="apply-stop-play") EditorApplication.isPlaying=false;
            return;
        }
        File.Delete(Request);
        try
        {
            var scene=EditorSceneManager.GetActiveScene();
            if(scene.path!=NocturneGameBuilder.ScenePath) throw new Exception("Unexpected scene");
            var lobby=UnityEngine.Object.FindObjectOfType<NocturneLobbyController>();
            var heights=lobby.putters.Select(go=>
            {
                var putter=go.GetComponent<NocturnePutter>();
                var vertices=putter.visual.GetComponent<MeshFilter>().sharedMesh.vertices
                    .Select(v=>putter.transform.InverseTransformPoint(putter.visual.TransformPoint(v))).ToArray();
                return (vertices.Max(v=>v.y)-vertices.Min(v=>v.y))*Mathf.Abs(putter.transform.lossyScale.y);
            }).ToArray();
            if(heights.Length!=3||heights.Min()<.8f||heights.Max()>.95f) throw new Exception("Unexpected putter dimensions");
            string backup="ArtSource/Game/Before_Player_Height_"+DateTime.Now.ToString("yyyyMMdd_HHmmss")+".unity";
            if(!EditorSceneManager.SaveScene(scene,backup,true)) throw new Exception("Scene backup failed");
            float previous=lobby.gameEyeHeight;
            // All three clubs share one gameplay size (difference < 0.3 mm).
            float standingHeight=heights.Max()*1.5f;
            Undo.RecordObject(lobby,"Calibrate player to putter height");
            lobby.gameEyeHeight=standingHeight*.93f;
            UdonSharpEditorUtility.CopyProxyToUdon(lobby); EditorUtility.SetDirty(lobby);
            EditorSceneManager.MarkSceneDirty(scene);
            if(!EditorSceneManager.SaveScene(scene)) throw new Exception("Scene save failed");
            File.WriteAllText("ArtSource/Game/player-height-update-result.txt","SUCCESS: putter heights="+string.Join(", ",heights.Select(v=>v.ToString("F6")))+"; standing reference="+standingHeight.ToString("F6")+"; eye height "+previous+" -> "+lobby.gameEyeHeight.ToString("F6")+"; spectator="+lobby.spectatorEyeHeight+". Backup: "+backup);
        }
        catch(Exception e) { File.WriteAllText("ArtSource/Game/player-height-update-result.txt",e.ToString()); Debug.LogException(e); }
    }
}
