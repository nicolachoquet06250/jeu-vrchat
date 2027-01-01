using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UdonSharpEditor;

// Opt-in targeted update: only the three existing pickups' VR grip setting.
[InitializeOnLoad]
public static class NocturneVRGripSetup
{
    const string Request="ArtSource/Game/vr-natural-grip.request";
    static NocturneVRGripSetup(){EditorApplication.update+=Tick;}
    static void Tick()
    {
        if(!File.Exists(Request)||EditorApplication.isCompiling||EditorApplication.isUpdating||EditorApplication.isPlayingOrWillChangePlaymode)return;
        File.Delete(Request);
        try
        {
            var scene=EditorSceneManager.GetActiveScene();
            if(scene.path!=NocturneGameBuilder.ScenePath)throw new Exception("Unexpected scene");
            var putters=Resources.FindObjectsOfTypeAll<NocturnePutter>().Where(p=>p.gameObject.scene==scene).ToArray();
            if(putters.Length!=3)throw new Exception("Expected exactly three existing personal putters");
            string backup="ArtSource/Game/Before_VR_Natural_Grip_"+DateTime.Now.ToString("yyyyMMdd_HHmmss")+".unity";
            if(!EditorSceneManager.SaveScene(scene,backup,true))throw new Exception("Backup failed");
            UdonSharp.Compiler.UdonSharpCompilerV1.CompileSync();
            foreach(var putter in putters)
            {
                putter.vrNaturalGripTilt=15f;
                UdonSharpEditorUtility.CopyProxyToUdon(putter);EditorUtility.SetDirty(putter);
            }
            EditorSceneManager.MarkSceneDirty(scene);
            if(!EditorSceneManager.SaveScene(scene))throw new Exception("Scene save failed");
            File.WriteAllText("ArtSource/Game/vr-natural-grip-result.txt","SUCCESS: three VR grips inclined forward by 15 degrees; backup="+backup);
        }
        catch(Exception e){File.WriteAllText("ArtSource/Game/vr-natural-grip-result.txt",e.ToString());}
    }
}
