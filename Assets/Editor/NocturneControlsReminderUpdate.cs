using System;
using System.IO;
using System.Reflection;
using TMPro;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

[InitializeOnLoad]
public static class NocturneControlsReminderUpdate
{
    const string Request="ArtSource/Game/controls-reminder.request";
    static NocturneControlsReminderUpdate() { EditorApplication.update+=Tick; }
    static void Tick()
    {
        if(!File.Exists(Request)||EditorApplication.isPlayingOrWillChangePlaymode||EditorApplication.isCompiling||EditorApplication.isUpdating) return;
        File.Delete(Request);
        try
        {
            var scene=EditorSceneManager.GetActiveScene();
            if(scene.path!=NocturneGameBuilder.ScenePath) throw new InvalidOperationException("Open the Nocturne scene first.");
            var mobile=UnityEngine.Object.FindObjectOfType<NocturneMobileControls>();
            if(mobile==null)throw new Exception("Missing local platform controller");
            var panels=new RectTransform[2];
            string[] sides={"East","West"};
            for(int i=0;i<2;i++)panels[i]=GameObject.Find("Spectator_Controls_"+sides[i]).GetComponent<RectTransform>();
            string backup="ArtSource/Game/Before_Local_Control_Reminders_"+DateTime.Now.ToString("yyyyMMdd_HHmmss")+".unity";
            if(!EditorSceneManager.SaveScene(scene,backup,true))throw new Exception("Backup failed");
            UdonSharp.Compiler.UdonSharpCompilerV1.CompileSync();
            if(UdonSharpProgramAsset.AnyUdonSharpScriptHasError())throw new Exception("Udon compilation failed");
            mobile.controlReminderTitles=new TextMeshProUGUI[2];
            mobile.controlReminderInstructions=new TextMeshProUGUI[2];
            for(int i=0;i<2;i++)
            {
                var panel=panels[i];
                var position=panel.position;var rotation=panel.rotation;var scale=panel.localScale;
                var buttons=panel.GetComponentsInChildren<Button>(true);
                NocturneRoomBuilder.AddControlsReminder(panel);
                if(panel.position!=position||panel.rotation!=rotation||panel.localScale!=scale)throw new Exception("Panel transform changed");
                foreach(var button in buttons)if(button==null)throw new Exception("Existing action button removed");
                var content=panel.Find("Focus_Fit_Content")??panel;
                mobile.controlReminderTitles[i]=content.Find("Controls_Reminder/Controls_Local/Title").GetComponent<TextMeshProUGUI>();
                mobile.controlReminderInstructions[i]=content.Find("Controls_Reminder/Controls_Local/Instructions").GetComponent<TextMeshProUGUI>();
                if(content.Find("Controls_Reminder/Controls_0")!=null||content.Find("Controls_Reminder/Controls_1")!=null||content.Find("Controls_Reminder/Controls_2")!=null)throw new Exception("Legacy command blocks still present");
                if(panel.GetComponent<BoxCollider>().size!=new Vector3(900,790,5))throw new Exception("Incorrect UI collider bounds");
            }
            // Exercise the same selector as RefreshMode, including VR on an Android/touch client.
            var selector=typeof(NocturneMobileControls).GetMethod("UpdateControlReminders",BindingFlags.NonPublic|BindingFlags.Instance);
            var cache=typeof(NocturneMobileControls).GetField("controlReminderMode",BindingFlags.NonPublic|BindingFlags.Instance);
            string[] names={"PC","Mobile","VR","VR_Android"};
            string[] expected={"PC / CLAVIER + SOURIS","MOBILE / ÉCRAN TACTILE","VR / MANETTES","VR / MANETTES"};
            for(int mode=0;mode<4;mode++)
            {
                selector.Invoke(mobile,new object[]{mode>=2,mode==1||mode==3});
                for(int i=0;i<2;i++)
                {
                    if(mobile.controlReminderTitles[i].text!=expected[mode])throw new Exception("Incorrect platform selection: "+names[mode]);
                    Validate(panels[i]);
                }
                if(mobile.controlReminderInstructions[0].text!=mobile.controlReminderInstructions[1].text)throw new Exception("Panels disagree");
                if(mode<3)Preview(panels[0],names[mode]);
            }
            selector.Invoke(mobile,new object[]{false,false});
            cache.SetValue(mobile,-1);
            UdonSharpEditorUtility.CopyProxyToUdon(mobile);
            var backing=UdonSharpEditorUtility.GetBackingUdonBehaviour(mobile);
            object stored;
            if(!backing.publicVariables.TryGetVariableValue("controlReminderTitles",out stored)||stored==null)throw new Exception("Missing serialized title references");
            if(!backing.publicVariables.TryGetVariableValue("controlReminderInstructions",out stored)||stored==null)throw new Exception("Missing serialized instruction references");
            EditorUtility.SetDirty(mobile);EditorUtility.SetDirty(backing);
            AssetDatabase.SaveAssets();EditorSceneManager.MarkSceneDirty(scene);
            if(!EditorSceneManager.SaveScene(scene))throw new Exception("Scene save failed");
            File.WriteAllText("ArtSource/Game/controls-reminder-result.txt","SUCCESS: East and West each use one local control card. PC, touch mobile, PC VR and Android VR selection verified, text fits in all modes. Panels/colliders compacted from 1120 to 790; transforms and action buttons preserved. Udon compiled, references and scene saved. Backup: "+backup);
        }
        catch(Exception e) { File.WriteAllText("ArtSource/Game/controls-reminder-result.txt",e.ToString()); Debug.LogException(e); }
    }
    static void Validate(RectTransform panel)
    {
        Canvas.ForceUpdateCanvases();
        foreach(var text in panel.GetComponentsInChildren<TextMeshProUGUI>(true))
        {
            text.ForceMeshUpdate(true);
            if(text.isTextOverflowing)throw new Exception("Text overflows: "+panel.name+"/"+text.name+": "+text.text);
        }
    }
    static void Preview(RectTransform panel,string mode)
    {
        var obj=new GameObject("Controls_Reminder_Review");
        try
        {
            var camera=obj.AddComponent<Camera>();camera.orthographic=true;camera.orthographicSize=panel.rect.height*panel.lossyScale.y*.55f;
            camera.nearClipPlane=.1f;camera.farClipPlane=25;camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=new Color(.01f,.02f,.03f);
            camera.transform.SetPositionAndRotation(panel.position-panel.forward*10,panel.rotation);
            NocturneGameBuilder.Render(camera,"Controls_Reminder_"+mode+".png",1250,1100);
        }
        finally { UnityEngine.Object.DestroyImmediate(obj); }
    }
}
