using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using UdonSharpEditor;
using UdonSharp;
using VRC.SDK3.Components;

[InitializeOnLoad]
public static class NocturneTabletSetup
{
    const string Request="ArtSource/Game/tablet-setup.request";
    static TMP_FontAsset font;
    static Color mint=new Color(.23f,.91f,.69f),ink=new Color(.025f,.06f,.075f);
    static NocturneTabletSetup(){EditorApplication.update+=Tick;}
    static void Tick()
    {
        if(!File.Exists(Request)||EditorApplication.isCompiling||EditorApplication.isUpdating||EditorApplication.isPlayingOrWillChangePlaymode)return;
        string mode=File.ReadAllText(Request).Trim();
        File.Delete(Request);
        try{Apply(mode);}catch(Exception e){File.WriteAllText("ArtSource/Game/tablet-setup-result.txt",e.ToString());}
    }
    static void Apply(string mode)
    {
        var scene=EditorSceneManager.GetActiveScene();if(scene.path!=NocturneGameBuilder.ScenePath)throw new Exception("Unexpected scene");
        string backup="ArtSource/Game/Before_Tablet_Scene_"+DateTime.Now.ToString("yyyyMMdd_HHmmss")+".unity";
        if(!EditorSceneManager.SaveScene(scene,backup,true))throw new Exception("Backup failed");
        const string programPath="Assets/NocturneGame/Scripts/NocturneTablet.asset";
        if(AssetDatabase.LoadAssetAtPath<UdonSharpProgramAsset>(programPath)==null)
        {
            var program=ScriptableObject.CreateInstance<UdonSharpProgramAsset>();program.ScriptVersion=UdonSharpProgramVersion.CurrentVersion;
            program.sourceCsScript=AssetDatabase.LoadAssetAtPath<MonoScript>("Assets/NocturneGame/Scripts/NocturneTablet.cs");
            AssetDatabase.CreateAsset(program,programPath);AssetDatabase.SaveAssets();
        }
        UdonSharp.Compiler.UdonSharpCompilerV1.CompileSync();
        if(UdonSharpProgramAsset.AnyUdonSharpScriptHasError())throw new Exception("Udon compilation failed");
        var golf=UnityEngine.Object.FindObjectOfType<NocturneGolfController>();
        var boards=UnityEngine.Object.FindObjectsOfType<NocturneScoreboard>().OrderBy(b=>b.name).ToArray();font=boards[0].header.font;
        var root=GameObject.Find("Personal_Tablet_Controller");if(root==null)root=new GameObject("Personal_Tablet_Controller");
        var tablet=root.GetComponent<NocturneTablet>();if(tablet==null)tablet=root.AddUdonSharpComponent<NocturneTablet>();
        if(mode=="vr-input-only")
        {
            ConfigureWorldInput(tablet.worldCanvas);
            EditorUtility.SetDirty(tablet.worldCanvas.gameObject);
            UdonSharpEditorUtility.CopyProxyToUdon(tablet);EditorUtility.SetDirty(tablet);
            AssetDatabase.SaveAssets();EditorSceneManager.MarkSceneDirty(scene);
            if(!EditorSceneManager.SaveScene(scene))throw new Exception("Save failed");
            File.WriteAllText("ArtSource/Game/tablet-setup-result.txt","SUCCESS: VR tablet interaction layer fixed; Udon compiled; scene saved; backup="+backup);
            return;
        }
        if(mode=="labels-only")
        {
            // Target just the new widget; preserve existing scene/UI adjustments.
            tablet.ballLabelsLabel=Button("Toggle_Ball_Labels",tablet.tabletPanel,0,-148,580,40,"Masquer les étiquettes des boules",tablet,"ToggleBallLabels").GetComponentInChildren<TextMeshProUGUI>();
            UdonSharpEditorUtility.CopyProxyToUdon(tablet);UdonSharpEditorUtility.CopyProxyToUdon(golf.vr);
            EditorUtility.SetDirty(tablet);EditorUtility.SetDirty(golf.vr);
            AssetDatabase.SaveAssets();EditorSceneManager.MarkSceneDirty(scene);
            if(!EditorSceneManager.SaveScene(scene))throw new Exception("Save failed");
            File.WriteAllText("ArtSource/Game/tablet-setup-result.txt","SUCCESS: local ball label toggle bound to tablet; Udon compiled; scene saved; backup="+backup);
            return;
        }
        tablet.golf=golf;tablet.match=golf.match;tablet.boards=boards;golf.tablet=tablet;
        var canvas=Canvas("Tablet_Canvas",root.transform,150);tablet.tabletCanvas=canvas;tablet.flatCanvas=canvas;tablet.tabletScaler=canvas.GetComponent<CanvasScaler>();
        var world=Canvas("Tablet_World_Canvas",root.transform,150);world.renderMode=RenderMode.WorldSpace;tablet.worldCanvas=world;
        ConfigureWorldInput(world);
        var worldCollider=Get<BoxCollider>(world.gameObject);worldCollider.isTrigger=true;worldCollider.size=new Vector3(640,670,1);worldCollider.enabled=false;tablet.worldCollider=worldCollider;
        var panel=Rect("Tablet",canvas.transform,0,0,640,670);tablet.panelRoot=panel.gameObject;tablet.tabletPanel=panel;
        var back=Get<Image>(panel.gameObject);back.color=ink;back.raycastTarget=true;
        var stripe=Get<Image>(Rect("Accent",panel,0,330,640,8).gameObject);stripe.color=mint;stripe.raycastTarget=false;
        Label("Title",panel,-30,287,510,48,"NOCTURNE • TABLETTE",30,mint);
        Button("Close",panel,281,287,50,50,"×",tablet,"Close");
        tablet.turnLabel=Label("Turn",panel,0,235,594,44,"EN ATTENTE",23,Color.white);
        Button("New_Game",panel,0,175,580,48,"Nouvelle partie",tablet,"NewGame");
        tablet.masterButton=Button("Master_Next",panel,0,115,580,48,"Master : joueur suivant",tablet,"NextTurn");
        tablet.placementButton=Button("Move_Cue",panel,0,55,580,48,"Déplacer la blanche",tablet,"BeginPlacement");
        var placement=Rect("Placement",panel,0,-47,590,142);tablet.placementPanel=placement.gameObject;
        var placementBack=Get<Image>(placement.gameObject);placementBack.color=new Color(.065f,.13f,.15f);placementBack.raycastTarget=false;
        tablet.placementLabel=Label("Constraint",placement,0,47,560,46,"LIGNE DE DÉPART",18,mint);
        var slide=Rect("Position",placement,0,3,536,40);Get<Image>(slide.gameObject).color=Color.clear;
        var slider=Get<Slider>(slide.gameObject);slider.minValue=0;slider.maxValue=1;slider.wholeNumbers=false;slider.navigation=new Navigation{mode=Navigation.Mode.None};
        Get<Image>(Rect("Track",slide,0,0,518,10).gameObject).color=new Color(.16f,.27f,.29f);
        var area=Rect("Handle_Area",slide,0,0,490,0);var handle=Get<Image>(Rect("Handle",area,0,0,38,40).gameObject);handle.color=mint;
        slider.handleRect=handle.rectTransform;slider.targetGraphic=handle;slider.onValueChanged=new Slider.SliderEvent();
        UnityEventTools.AddStringPersistentListener(slider.onValueChanged,UdonSharpEditorUtility.GetBackingUdonBehaviour(tablet).SendCustomEvent,"SetPlacement");tablet.placementSlider=slider;
        Button("Confirm",placement,-140,-46,258,38,"Valider",tablet,"ConfirmPlacement");Button("Cancel",placement,140,-46,258,38,"Annuler",tablet,"CancelPlacement");
        // Score pagination belongs on the scoreboards, not among gameplay actions.
        foreach(string obsolete in new[]{"Previous","Next"}){var old=panel.Find(obsolete);if(old!=null)old.gameObject.SetActive(false);}
        tablet.ballLabelsLabel=Button("Toggle_Ball_Labels",panel,0,-148,580,40,"Masquer les étiquettes des boules",tablet,"ToggleBallLabels").GetComponentInChildren<TextMeshProUGUI>();
        tablet.recallButton=Button("Recall",panel,0,-199,580,48,"Récupérer le putter",tablet,"Recall");tablet.recallLabel=tablet.recallButton.GetComponentInChildren<TextMeshProUGUI>();
        tablet.dropButton=Button("Drop",panel,0,-254,580,40,"Poser le putter",tablet,"Drop");
        tablet.helpLabel=Label("Help",panel,0,-305,594,47,"Gâchette derrière la tête : ouvrir / fermer",17,new Color(.7f,.82f,.84f));
        var collider=Get<BoxCollider>(canvas.gameObject);collider.isTrigger=true;collider.size=Vector3.one*.01f;collider.enabled=false;tablet.tabletCollider=collider;tablet.flatCollider=collider;
        var launcher=Canvas("Tablet_Launcher",root.transform,80);tablet.launcherCanvas=launcher;tablet.launcherScaler=launcher.GetComponent<CanvasScaler>();
        var launchButton=Button("Open_Tablet",launcher.transform,0,0,210,54,"Tablette",tablet,"Toggle");
        var lr=(RectTransform)launchButton.transform;lr.anchorMin=lr.anchorMax=new Vector2(.5f,1);lr.pivot=new Vector2(.5f,1);lr.anchoredPosition=new Vector2(0,-18);
        tablet.launcher=launchButton.gameObject;var launchCollider=Get<BoxCollider>(launcher.gameObject);launchCollider.isTrigger=true;launchCollider.size=Vector3.one*.01f;
        string[] paths={"New_Game/Label","Master_Next/Label","Move_Cue/Label","Placement/Confirm/Label","Placement/Cancel/Label","Drop/Label"};
        tablet.shortcutLabels=new TextMeshProUGUI[paths.Length+1];
        for(int i=0;i<paths.Length;i++)tablet.shortcutLabels[i]=panel.Find(paths[i]).GetComponent<TextMeshProUGUI>();
        tablet.shortcutLabels[paths.Length]=launchButton.GetComponentInChildren<TextMeshProUGUI>();
        tablet.normalCaptions=new[]{"Nouvelle partie","Master : joueur suivant","Déplacer la blanche","Valider","Annuler","Poser le putter","Tablette"};
        tablet.keyboardCaptions=new[]{"[1] Nouvelle partie","[5] Master : joueur suivant","[2] Déplacer la blanche","[Entrée] Valider","[Retour arrière] Annuler","[4] Poser le putter","[T] Tablette"};
        foreach(var board in boards)
        {
            board.controlsOnTablet=true;
            foreach(var button in board.GetComponentsInChildren<Button>(true))
            {
                bool pagination=button.name=="Previous_Page"||button.name=="Next_Page";
                button.gameObject.SetActive(pagination);
                if(pagination){button.interactable=true;button.GetComponentInChildren<TextMeshProUGUI>(true).text=button.name=="Previous_Page"?"Scores précédents":"Scores suivants";}
            }
            UdonSharpEditorUtility.CopyProxyToUdon(board);EditorUtility.SetDirty(board);
        }
        foreach(var controls in golf.vr.boardControls)controls.SetActive(false);
        panel.gameObject.SetActive(false);placement.gameObject.SetActive(false);
        UdonSharpEditorUtility.CopyProxyToUdon(tablet);UdonSharpEditorUtility.CopyProxyToUdon(golf);UdonSharpEditorUtility.CopyProxyToUdon(golf.vr);
        foreach(var putter in Resources.FindObjectsOfTypeAll<NocturnePutter>().Where(p=>p.gameObject.scene==scene))UdonSharpEditorUtility.CopyProxyToUdon(putter);
        EditorUtility.SetDirty(tablet);EditorUtility.SetDirty(golf);EditorUtility.SetDirty(golf.vr);
        AssetDatabase.SaveAssets();EditorSceneManager.MarkSceneDirty(scene);if(!EditorSceneManager.SaveScene(scene))throw new Exception("Save failed");
        File.WriteAllText("ArtSource/Game/tablet-setup-result.txt","SUCCESS: local VR/flat/touch tablet, all scoreboard buttons migrated, existing model assets untouched; backup="+backup);
    }
    static void ConfigureWorldInput(Canvas world)
    {
        world.gameObject.layer=0;
        Get<VRCUiShape>(world.gameObject);
        var raycaster=Get<GraphicRaycaster>(world.gameObject);
        raycaster.ignoreReversedGraphics=false;
        raycaster.blockingObjects=GraphicRaycaster.BlockingObjects.None;
        var collider=Get<BoxCollider>(world.gameObject);
        collider.center=Vector3.zero;collider.size=new Vector3(640,670,1);collider.isTrigger=true;
        EditorUtility.SetDirty(raycaster);EditorUtility.SetDirty(collider);
    }
    static T Get<T>(GameObject obj) where T:Component {var component=obj.GetComponent<T>();return component!=null?component:obj.AddComponent<T>();}
    static Canvas Canvas(string name,Transform parent,int order)
    {
        var rect=Rect(name,parent,0,0,640,670);var canvas=Get<Canvas>(rect.gameObject);canvas.renderMode=RenderMode.ScreenSpaceOverlay;canvas.sortingOrder=order;
        var scaler=Get<CanvasScaler>(rect.gameObject);scaler.uiScaleMode=CanvasScaler.ScaleMode.ScaleWithScreenSize;scaler.referenceResolution=new Vector2(1280,760);scaler.matchWidthOrHeight=.5f;
        Get<GraphicRaycaster>(rect.gameObject);Get<VRCUiShape>(rect.gameObject);return canvas;
    }
    static RectTransform Rect(string name,Transform parent,float x,float y,float w,float h)
    {
        var child=parent.Find(name);var rect=child==null?new GameObject(name,typeof(RectTransform)).GetComponent<RectTransform>():child.GetComponent<RectTransform>();
        rect.gameObject.layer=5;rect.SetParent(parent,false);rect.anchorMin=rect.anchorMax=rect.pivot=Vector2.one*.5f;rect.anchoredPosition=new Vector2(x,y);rect.sizeDelta=new Vector2(w,h);return rect;
    }
    static TextMeshProUGUI Label(string name,Transform parent,float x,float y,float w,float h,string text,float size,Color color)
    {
        var label=Get<TextMeshProUGUI>(Rect(name,parent,x,y,w,h).gameObject);label.font=font;label.text=text;label.fontSize=size;label.enableAutoSizing=true;label.fontSizeMin=size*.75f;label.fontSizeMax=size;label.color=color;label.alignment=TextAlignmentOptions.Center;label.raycastTarget=false;return label;
    }
    static Button Button(string name,Transform parent,float x,float y,float w,float h,string text,NocturneTablet tablet,string method)
    {
        var rect=Rect(name,parent,x,y,w,h);var image=Get<Image>(rect.gameObject);image.color=mint;
        var button=Get<Button>(rect.gameObject);button.targetGraphic=image;button.navigation=new Navigation{mode=Navigation.Mode.None};
        var colors=button.colors;colors.disabledColor=new Color(.23f,.32f,.33f,.65f);button.colors=colors;button.onClick=new Button.ButtonClickedEvent();
        UnityEventTools.AddStringPersistentListener(button.onClick,UdonSharpEditorUtility.GetBackingUdonBehaviour(tablet).SendCustomEvent,method);
        Label("Label",rect,0,0,w-14,h-6,text,23,ink);return button;
    }
}
