using System;
using System.IO;
using System.Linq;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

[InitializeOnLoad]
public static class NocturneComfortUpdate
{
    const string Request="ArtSource/Game/comfort-update.request";
    static NocturneComfortUpdate() { EditorApplication.update+=Tick; }
    static void Tick()
    {
        if(!File.Exists(Request)||EditorApplication.isPlayingOrWillChangePlaymode||EditorApplication.isCompiling||EditorApplication.isUpdating) return;
        File.Delete(Request);
        try
        {
            if(EditorSceneManager.GetActiveScene().path!=NocturneGameBuilder.ScenePath) throw new InvalidOperationException("Unexpected scene");
            string backup="ArtSource/Game/Before_Focus_And_Cue_Comfort.unity";
            if(!File.Exists(backup)) File.Copy(NocturneGameBuilder.ScenePath,backup);
            UdonSharp.Compiler.UdonSharpCompilerV1.CompileSync();
            Configure(UnityEngine.Object.FindObjectOfType<NocturneMobileControls>());
            NocturneVRBuilder.FinalizeScene();
            File.WriteAllText("ArtSource/Game/comfort-update-result.txt","OK: HUD lifecycle, four focus panels, cue label and authority follow-through compiled and saved.");
        }
        catch(Exception e) { File.WriteAllText("ArtSource/Game/comfort-update-result.txt",e.ToString()); Debug.LogException(e); }
    }
    public static void Configure(NocturneMobileControls mobile)
    {
        mobile.hudCanvas=mobile.screenHud.GetComponent<Canvas>();
        mobile.hudGroup=mobile.screenHud.GetComponent<CanvasGroup>();
        if(mobile.hudGroup==null) mobile.hudGroup=mobile.screenHud.AddComponent<CanvasGroup>();
        mobile.hudGroup.alpha=0; mobile.hudGroup.interactable=false; mobile.hudGroup.blocksRaycasts=false;
        mobile.hudCanvas.enabled=true; mobile.hudCollider=mobile.screenHud.GetComponent<Collider>(); mobile.hudCollider.enabled=false;
        mobile.screenHud.SetActive(true);
        var roots=UnityEngine.Object.FindObjectsOfType<NocturneScoreboard>().OrderBy(b=>b.name).Select(b=>(RectTransform)b.transform).ToList();
        roots.Add(GameObject.Find("Spectator_Controls_East").GetComponent<RectTransform>());
        roots.Add(GameObject.Find("Spectator_Controls_West").GetComponent<RectTransform>());
        mobile.focusPanels=roots.ToArray(); mobile.focusContents=new RectTransform[roots.Count];
        for(int i=0;i<roots.Count;i++)
        {
            var root=roots[i];
            var wrapper=root.Find("Focus_Fit_Content") as RectTransform;
            if(wrapper==null)
            {
                wrapper=new GameObject("Focus_Fit_Content",typeof(RectTransform)).GetComponent<RectTransform>();
                wrapper.SetParent(root,false); wrapper.sizeDelta=root.rect.size;
                var children=root.Cast<Transform>().Where(t=>t!=wrapper).ToArray();
                foreach(var child in children) child.SetParent(wrapper,false);
            }
            mobile.focusContents[i]=wrapper;
            root.GetComponent<VRC.SDK3.Components.VRCUiShape>().AllowFocusView=true;
        }
        mobile.golf.vr.ballLabels[0].gameObject.SetActive(false);
        mobile.golf.vr.labelLeaders[0].enabled=false;
        UdonSharpEditorUtility.CopyProxyToUdon(mobile); EditorUtility.SetDirty(mobile);
    }
}
