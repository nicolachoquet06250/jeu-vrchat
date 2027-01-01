using System;
using System.IO;
using System.Linq;
using TMPro;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;
using Object=UnityEngine.Object;

[InitializeOnLoad]
public static class NocturneReadabilityUpdate
{
    const string Request="ArtSource/Game/readability.request";
    const string Preview="ArtSource/Game/readability-preview.request";
    static int phase;
    static double next;
    static NocturneLobbyController lobby;
    static NocturneVRController labels;
    static NocturneReadabilityUpdate() { EditorApplication.update+=Tick; }
    static void Tick()
    {
        if(EditorApplication.isCompiling||EditorApplication.isUpdating) return;
        if(File.Exists(Request)&&!EditorApplication.isPlayingOrWillChangePlaymode)
        {
            File.Delete(Request);
            try { Apply(); File.WriteAllText("ArtSource/Game/readability-applied.txt","OK"); }
            catch(Exception e) { File.WriteAllText("ArtSource/Game/readability-applied.txt",e.ToString()); Debug.LogException(e); }
        }
        if(!File.Exists(Preview)) return;
        try
        {
            if(!EditorApplication.isPlayingOrWillChangePlaymode) { EditorApplication.isPlaying=true; return; }
            if(!EditorApplication.isPlaying||EditorApplication.timeSinceStartup<next) return;
            if(!Utilities.IsValid(Networking.LocalPlayer)) return;
            if(phase==0)
            {
                lobby=Object.FindObjectOfType<NocturneLobbyController>(); labels=lobby.golf.vr;
                next=EditorApplication.timeSinceStartup+3; phase++; return;
            }
            if(phase==1)
            {
                lobby.GetComponent<UdonBehaviour>().SendCustomEvent("EnterGame");
                next=EditorApplication.timeSinceStartup+2; phase++; return;
            }
            if(phase==2)
            {
                Vector3 cue=lobby.golf.balls[0].position;
                Vector3 target=lobby.golf.balls[8].position;
                Vector3 heading=(target-cue).normalized; heading.y=0;
                Vector3 position=cue-heading*.8f; position.y=4.9f;
                Networking.LocalPlayer.TeleportTo(position,Quaternion.LookRotation(heading));
                next=EditorApplication.timeSinceStartup+2; phase++; return;
            }
            Capture(); File.Delete(Preview); EditorApplication.isPlaying=false;
        }
        catch(Exception e) { File.WriteAllText("ArtSource/Game/readability-preview-result.txt",e.ToString()); File.Delete(Preview); EditorApplication.isPlaying=false; }
    }
    static void Apply()
    {
        if(EditorSceneManager.GetActiveScene().path!=NocturneGameBuilder.ScenePath) throw new InvalidOperationException("Open game scene first");
        EditorSceneManager.SaveScene(EditorSceneManager.GetActiveScene());
        string backup="ArtSource/Game/Before_Label_And_Pocket_Fix.unity";
        if(!File.Exists(backup)) File.Copy(NocturneGameBuilder.ScenePath,backup);
        AssetDatabase.ImportAsset("Assets/Billiard_Nocturne/Billiard_Nocturne_Table.fbx",ImportAssetOptions.ForceSynchronousImport|ImportAssetOptions.ForceUpdate);
        var source=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Billiard_Nocturne/Billiard_Nocturne_Table.fbx").GetComponentInChildren<MeshFilter>().sharedMesh;
        var table=GameObject.Find("Giant_Billiard_x6").GetComponentInChildren<MeshFilter>();
        table.sharedMesh=source; var collider=table.GetComponent<MeshCollider>(); collider.sharedMesh=null; collider.sharedMesh=source;
        Physics.BakeMesh(source.GetInstanceID(),false);
        var vr=Object.FindObjectOfType<NocturneVRController>();
        if(vr.woodHousings!=null) Object.DestroyImmediate(vr.woodHousings);
        vr.woodHousings=new GameObject("Pocket_Wood_Integrated_In_Table");
        vr.labelLeaders=new LineRenderer[16];
        for(int i=0;i<16;i++)
        {
            var text=vr.ballLabels[i].GetComponentInChildren<TextMeshProUGUI>(true);
            text.fontSize=36; text.fontStyle=FontStyles.Bold;
            var old=GameObject.Find("Ball_Label_Link_"+i); if(old!=null) Object.DestroyImmediate(old);
            vr.labelLeaders[i]=NocturneVRBuilder.CreateLabelLeader(i);
        }
        UdonSharpEditorUtility.CopyProxyToUdon(vr); EditorUtility.SetDirty(vr);
        NocturneVRBuilder.FinalizeScene();
    }
    static void ValidateGeometry()
    {
        var table=GameObject.Find("Giant_Billiard_x6").GetComponentInChildren<MeshFilter>();
        var source=table.sharedMesh; var collider=table.GetComponent<MeshCollider>();
        Physics.SyncTransforms();
        for(int i=0;i<6;i++)
        {
            float x=i%3==0?-7.62f:i%3==1?0:7.62f; float z=i<3?-3.81f:3.81f;
            Vector3 back=new Vector3(x==0?0:Mathf.Sign(x)*8.52f,8,Mathf.Sign(z)*(x==0?4.89f:4.71f));
            if(!collider.Raycast(new Ray(back,Vector3.down),out RaycastHit hit,8)||hit.point.y<5.1f)
            {
                bool prior=Physics.queriesHitBackfaces; Physics.queriesHitBackfaces=true;
                bool backface=collider.Raycast(new Ray(back,Vector3.down),out RaycastHit reverse,8); Physics.queriesHitBackfaces=prior;
                throw new InvalidOperationException("Wood backing gap at pocket "+i+" hit="+hit.point+" backface="+backface+" reverse="+reverse.point+" colliderEnabled="+collider.enabled+" active="+table.gameObject.activeInHierarchy+" colliderBounds="+collider.bounds+" bounds="+table.GetComponent<Renderer>().bounds+" localMesh="+source.bounds);
            }
            if(collider.Raycast(new Ray(new Vector3(x,8,z),Vector3.down),out hit,8)&&hit.point.y>=4.75f) throw new InvalidOperationException("Pocket obstructed: "+i);
        }
        File.WriteAllText("ArtSource/Game/pocket-native-validation.json","{\"success\":true,\"integratedBacks\":6,\"openPockets\":6,\"triangles\":"+(source.triangles.Length/3)+",\"separateWoodOverlays\":0}");
    }
    static void Capture()
    {
        var hidden=Object.FindObjectsOfType<Canvas>().Where(c=>c.transform.root.name.Contains("ClientSim")||c.gameObject==lobby.golf.mobile.screenHud).ToArray();
        foreach(var c in hidden) c.gameObject.SetActive(false);
        labels.turnNotice.gameObject.SetActive(false);
        var go=new GameObject("Readability_Preview_Camera"); var camera=go.AddComponent<Camera>(); camera.nearClipPlane=.02f; camera.farClipPlane=160; camera.fieldOfView=65;
        var head=Networking.LocalPlayer.GetTrackingData(VRCPlayerApi.TrackingDataType.Head);
        camera.transform.SetPositionAndRotation(head.position,head.rotation);
        NocturneGameBuilder.Render(camera,"Numbers_From_Cue.png",1600,1000);
        camera.transform.position=new Vector3(9.6f,8,-6.3f); camera.transform.LookAt(new Vector3(7.62f,4.8f,-3.81f)); camera.fieldOfView=52;
        NocturneGameBuilder.Render(camera,"Integrated_Pocket_Corner.png",1440,1000);
        camera.transform.position=new Vector3(1.7f,7.5f,-1.8f); camera.transform.LookAt(new Vector3(0,4.9f,-4.15f));
        NocturneGameBuilder.Render(camera,"Integrated_Pocket_Middle.png",1440,1000);
        ValidateGeometry();
        int visible=labels.ballLabels.Count(t=>t.gameObject.activeSelf);
        if(visible<12) throw new InvalidOperationException("Too few rack numbers visible from cue: "+visible);
        File.WriteAllText("ArtSource/Game/readability-preview-result.txt","OK: "+visible+" visible labels from the cue position");
        Object.DestroyImmediate(go);
        foreach(var c in hidden) c.gameObject.SetActive(true);
    }
}
