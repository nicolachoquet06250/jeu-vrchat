using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using UdonSharpEditor;

// Explicit, targeted scene wiring and rack spacing. Never rebuilds or imports models.
[InitializeOnLoad]
public static class NocturneSpectatorPresentationUpdate
{
    const string Request="ArtSource/Game/spectator-presentation-update.request";
    static NocturneSpectatorPresentationUpdate(){EditorApplication.update+=Tick;}
    static void Tick()
    {
        if(!File.Exists(Request)||EditorApplication.isPlayingOrWillChangePlaymode||EditorApplication.isCompiling||EditorApplication.isUpdating)return;
        File.Delete(Request);
        try
        {
            var scene=EditorSceneManager.GetActiveScene();
            if(scene.path!=NocturneGameBuilder.ScenePath)throw new Exception("Unexpected scene");
            var golf=UnityEngine.Object.FindObjectOfType<NocturneGolfController>();
            var welcome=GameObject.Find("Lobby_Putter_Selection");
            var change=GameObject.Find("Return_To_Lobby");
            if(golf==null||welcome==null||change==null)throw new Exception("Required scene references missing");
            string backup="ArtSource/Game/Before_Spectator_Presentation_"+DateTime.Now.ToString("yyyyMMdd_HHmmss")+".unity";
            if(!EditorSceneManager.SaveScene(scene,backup,true))throw new Exception("Backup failed");
            Undo.RecordObject(golf.lobby,"Spectator local UI references");
            golf.lobby.changePutterUI=change;
            golf.lobby.welcomeButtons=welcome.GetComponentsInChildren<Button>(true);
            if(golf.lobby.welcomeButtons.Length!=5)throw new Exception("Expected three putters and two entry buttons");
            golf.vr.spectatorBallDiameter=.05715f*6f;
            Vector3 center=Vector3.zero;
            for(int i=1;i<16;i++)center+=golf.ballHomes[i].position;
            center/=15;
            float min=float.MaxValue;
            for(int i=1;i<16;i++)for(int j=i+1;j<16;j++)min=Mathf.Min(min,Vector3.Distance(golf.ballHomes[i].position,golf.ballHomes[j].position));
            if(min<.001f)throw new Exception("Rack contains duplicate positions");
            // Gameplay visuals are 85.4 mm: leave a small 4.6 mm gap.
            // The spectator-only display must not determine physical rack spacing.
            float spacing=.09f;
            float factor=spacing/min;
            for(int i=1;i<16;i++)
            {
                var home=golf.ballHomes[i];
                Undo.RecordObjects(new UnityEngine.Object[]{home,golf.balls[i].transform},"Space initial rack");
                Vector3 delta=home.position-center;delta.y=0;
                home.position=new Vector3(center.x+delta.x*factor,home.position.y,center.z+delta.z*factor);
                golf.balls[i].position=home.position;golf.balls[i].transform.position=home.position;
            }
            UdonSharpEditorUtility.CopyProxyToUdon(golf.lobby);
            UdonSharpEditorUtility.CopyProxyToUdon(golf.vr);
            EditorUtility.SetDirty(golf.lobby);EditorUtility.SetDirty(golf.vr);
            Physics.SyncTransforms();EditorSceneManager.MarkSceneDirty(scene);
            if(!EditorSceneManager.SaveScene(scene))throw new Exception("Save failed");
            File.WriteAllText("ArtSource/Game/spectator-presentation-update-result.txt","SUCCESS: five welcome buttons and equipment UI wired; spectator diameter="+golf.vr.spectatorBallDiameter+"; rack spacing before="+min+", after="+(min*factor)+"; backup="+backup);
        }
        catch(Exception e){File.WriteAllText("ArtSource/Game/spectator-presentation-update-result.txt",e.ToString());Debug.LogException(e);}
    }
}
