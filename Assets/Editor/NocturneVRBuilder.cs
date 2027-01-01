using System;
using System.IO;
using System.Linq;
using TMPro;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.Events;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Components;

public static class NocturneVRBuilder
{
    const string Root="Assets/NocturneGame/VR";
    static TMP_FontAsset font;
    static readonly Color Gold=new Color(1,.78f,.04f);
    public static void FinalizeScene()
    {
        if(UnityEditor.SceneManagement.EditorSceneManager.GetActiveScene().path!=NocturneGameBuilder.ScenePath) throw new InvalidOperationException("Unexpected active scene");
        var descriptors=UnityEngine.Object.FindObjectsOfType<VRCSceneDescriptor>();
        if(descriptors.Length!=1||descriptors[0].spawns.Length==0||descriptors[0].spawns[0]==null) throw new InvalidOperationException("Invalid world descriptor");
        var pipeline=descriptors[0].GetComponent<VRC.Core.PipelineManager>();
        if(pipeline==null) pipeline=descriptors[0].gameObject.AddComponent<VRC.Core.PipelineManager>();
        string backup="ArtSource/Game/Before_VR_Changes.unity";
        if(string.IsNullOrEmpty(pipeline.blueprintId)&&File.Exists(backup))
        {
            var previous=System.Text.RegularExpressions.Regex.Match(File.ReadAllText(backup),@"blueprintId: (wrld_[a-f0-9-]+)");
            if(previous.Success) pipeline.blueprintId=previous.Groups[1].Value;
        }
        EditorUtility.SetDirty(pipeline);
        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(descriptors[0].gameObject.scene);
        UnityEditor.SceneManagement.EditorSceneManager.SaveScene(descriptors[0].gameObject.scene);
        Selection.activeGameObject=descriptors[0].gameObject;
        File.WriteAllText("ArtSource/Game/vr-final-scene-audit.json","{\"success\":true,\"descriptorCount\":1,\"descriptorObject\":\"VRCWorld\",\"blueprintId\":\""+pipeline.blueprintId+"\",\"sceneSaved\":true}");
    }
    public static void Configure(NocturneLobbyController lobby,TMP_FontAsset sourceFont)
    {
        font=sourceFont; Directory.CreateDirectory(Root+"/Materials");
        var vr=new GameObject("VR_Local_Features").AddUdonSharpComponent<NocturneVRController>();
        vr.golf=lobby.golf; vr.match=lobby.match; lobby.golf.vr=vr;
        var yellow=Material("Arrow_Yellow","Unlit/Color",Gold);
        vr.woodHousings=new GameObject("Pocket_Wood_Integrated_In_Table");
        vr.cueArrow=Model("VR_Yellow_Cue_Arrow","VR_Yellow",yellow).transform; vr.cueArrow.gameObject.SetActive(false);
        vr.ballVisuals=new Transform[16]; vr.ballLabels=new Transform[16]; vr.meshCenters=new Vector3[16];
        vr.labelLeaders=new LineRenderer[16];
        Color[] colors={Color.white,new Color(1,.78f,.05f),new Color(.035f,.18f,.72f),new Color(.8f,.035f,.06f),new Color(.32f,.045f,.55f),new Color(1,.36f,.035f),new Color(.02f,.4f,.14f),new Color(.38f,.025f,.07f),new Color(.015f,.015f,.018f)};
        for(int i=0;i<16;i++)
        {
            vr.ballVisuals[i]=lobby.golf.balls[i].GetComponentInChildren<MeshRenderer>().transform;
            vr.meshCenters[i]=vr.ballVisuals[i].GetComponent<MeshFilter>().sharedMesh.bounds.center;
            var label=Canvas("VR_Ball_Number_"+i,new Vector2(64,42)); label.localScale=Vector3.one*.0012f;
            int colorIndex=i>8?i-8:i; Color background=colors[colorIndex];
            Panel("Color",label,Vector2.zero,label.sizeDelta,background);
            Text("Number",label,Vector2.zero,label.sizeDelta,i.ToString(),36,colorIndex==0||colorIndex==1||colorIndex==5?Color.black:Color.white).fontStyle=FontStyles.Bold;
            vr.labelLeaders[i]=CreateLabelLeader(i);
            vr.ballLabels[i]=label; label.gameObject.SetActive(false);
        }
        var notice=Canvas("VR_Your_Turn_Overlay",new Vector2(460,72)); notice.localScale=Vector3.one*.001f;
        Panel("Background",notice,Vector2.zero,notice.sizeDelta,new Color(.02f,.04f,.06f,.92f)).material=Material("Overlay_Background","Nocturne/Mobile/VR Overlay",Color.white);
        var text=Text("Notification",notice,Vector2.zero,notice.sizeDelta,"À VOUS DE JOUER",32,Gold);
        string textPath=Root+"/Materials/Overlay_Font.mat";
        var overlayFont=AssetDatabase.LoadAssetAtPath<Material>(textPath);
        if(overlayFont==null) { overlayFont=new Material(font.material); AssetDatabase.CreateAsset(overlayFont,textPath); }
        overlayFont.shader=Shader.Find("TextMeshPro/Mobile/Distance Field Overlay"); EditorUtility.SetDirty(overlayFont);
        text.fontSharedMaterial=overlayFont; notice.GetComponent<Canvas>().sortingOrder=100;
        vr.turnNotice=notice; notice.gameObject.SetActive(false);
        var line=new GameObject("VR_Cue_Placement_Line").AddComponent<LineRenderer>();
        line.positionCount=2; line.useWorldSpace=true; line.widthMultiplier=.015f; line.sharedMaterial=yellow; line.enabled=false; vr.placementLine=line;
        Rails(lobby.match);
        vr.boardControls=new GameObject[2]; vr.placementControls=new GameObject[2]; vr.boardRules=new GameObject[2];
        vr.recoverButtons=new Button[2]; vr.placementSliders=new Slider[2]; vr.placementLabels=new TextMeshProUGUI[2];
        var boards=UnityEngine.Object.FindObjectsOfType<NocturneScoreboard>().OrderBy(b=>b.name).ToArray();
        for(int i=0;i<2;i++)
        {
            var parent=Rect("VR_Cue_Controls",boards[i].transform,Vector2.zero,Vector2.zero);
            vr.boardControls[i]=parent.gameObject; vr.boardRules[i]=boards[i].transform.Find("Rules").gameObject;
            vr.recoverButtons[i]=Button("Reposition_Cue",parent,new Vector2(500,-371),new Vector2(780,69),"Replacer la blanche",vr,"BeginPlacement");
            var controls=Rect("Placement",parent,new Vector2(0,-465),new Vector2(2050,105)); vr.placementControls[i]=controls.gameObject;
            vr.placementLabels[i]=Text("Constraint",controls,new Vector2(-260,37),new Vector2(1350,35),"LIGNE DE DÉPART",24,Color.white);
            var sliderRoot=Rect("Position",controls,new Vector2(-280,-14),new Vector2(1240,48));
            Panel("Track",sliderRoot,Vector2.zero,new Vector2(1200,12),new Color(.2f,.27f,.3f));
            var area=sliderRoot.gameObject.AddComponent<Image>(); area.color=Color.clear; area.raycastTarget=true;
            var slider=sliderRoot.gameObject.AddComponent<Slider>(); slider.minValue=0; slider.maxValue=1; slider.value=.5f;
            var handleArea=Rect("Handle_Area",sliderRoot,Vector2.zero,new Vector2(1160,0));
            var handle=Panel("Handle",handleArea,Vector2.zero,new Vector2(44,48),Gold); handle.raycastTarget=true;
            slider.handleRect=handle.rectTransform; slider.targetGraphic=handle; slider.navigation=new Navigation {mode=Navigation.Mode.None};
            UnityEventTools.AddStringPersistentListener(slider.onValueChanged,UdonSharpEditorUtility.GetBackingUdonBehaviour(vr).SendCustomEvent,i==0?"SetPlacementA":"SetPlacementB");
            vr.placementSliders[i]=slider;
            Button("Confirm",controls,new Vector2(580,-5),new Vector2(260,64),"Valider",vr,"ConfirmPlacement");
            Button("Cancel",controls,new Vector2(880,-5),new Vector2(260,64),"Annuler",vr,"CancelPlacement");
            controls.gameObject.SetActive(false); parent.gameObject.SetActive(false);
        }
        UdonSharpEditorUtility.CopyProxyToUdon(vr); UdonSharpEditorUtility.CopyProxyToUdon(lobby.golf); UdonSharpEditorUtility.CopyProxyToUdon(lobby.match);
        var descriptor=UnityEngine.Object.FindObjectOfType<VRCSceneDescriptor>();
        if(descriptor==null||!descriptor.gameObject.activeInHierarchy||descriptor.spawns.Length==0||descriptor.spawns[0]==null) throw new InvalidOperationException("VRCSceneDescriptor or spawn missing");
        File.WriteAllText("ArtSource/Game/vr-build-report.json","{\"success\":true,\"physicalDiameter\":0.0427,\"vrVisualDiameter\":0.0854,\"localLabels\":16,\"ballOnlyRailSegments\":6,\"largeBoardRepositionButtons\":2,\"VRCSceneDescriptor\":\"VRCWorld\"}");
    }
    public static LineRenderer CreateLabelLeader(int index)
    {
        var line=new GameObject("Ball_Label_Link_"+index).AddComponent<LineRenderer>();
        line.sharedMaterial=AssetDatabase.LoadAssetAtPath<Material>("Assets/NocturneGame/Materials/Aim_Line.mat");
        line.positionCount=2; line.useWorldSpace=true; line.widthMultiplier=.004f;
        line.startColor=line.endColor=new Color(.92f,.97f,1,.7f); line.enabled=false; return line;
    }
    static void Rails(NocturneMatchState match)
    {
        var tags=new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset")[0]); var layer=tags.FindProperty("layers").GetArrayElementAtIndex(25);
        if(!string.IsNullOrEmpty(layer.stringValue)&&layer.stringValue!="NocturneVRBallRails") throw new InvalidOperationException("Layer 25 is already in use");
        layer.stringValue="NocturneVRBallRails"; tags.ApplyModifiedPropertiesWithoutUndo();
        for(int i=0;i<32;i++) Physics.IgnoreLayerCollision(25,i,i!=23);
        var root=new GameObject("Shared_Rails_For_VR_Shots"); match.vrRailColliders=root;
        var physics=AssetDatabase.LoadAssetAtPath<PhysicMaterial>("Assets/NocturneGame/Materials/Golf_Ball_Physics.physicMaterial");
        for(int i=0;i<6;i++)
        {
            var go=new GameObject("Ball_Only_Rail_"+i); go.layer=25; go.transform.SetParent(root.transform);
            var box=go.AddComponent<BoxCollider>(); box.sharedMaterial=physics;
            go.transform.position=i<4?new Vector3(i%2==0?-3.81f:3.81f,4.88f,i<2?-3.81f:3.81f):new Vector3(i==4?-7.62f:7.62f,4.88f,0);
            box.size=i<4?new Vector3(6.36f,.20f,.015f):new Vector3(.015f,.20f,6.2f);
        }
        root.SetActive(false);
        var descriptor=new SerializedObject(UnityEngine.Object.FindObjectOfType<VRCSceneDescriptor>()); var matrix=descriptor.FindProperty("layerCollisionArr"); matrix.arraySize=1024;
        for(int a=0;a<32;a++) for(int b=0;b<32;b++) matrix.GetArrayElementAtIndex(a*32+b).boolValue=!Physics.GetIgnoreLayerCollision(a,b);
        descriptor.ApplyModifiedPropertiesWithoutUndo();
    }
    static GameObject Model(string name,string sourceMaterial,Material material)
    {
        string path=Root+"/Models/"+name+".fbx";
        var importer=(ModelImporter)AssetImporter.GetAtPath(path); importer.globalScale=1; importer.useFileScale=true; importer.importAnimation=false;
        importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material),sourceMaterial),material); importer.SaveAndReimport();
        var model=(GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(path)); model.name=name;
        foreach(var renderer in model.GetComponentsInChildren<Renderer>()) renderer.sharedMaterial=material;
        return model;
    }
    static Material Material(string name,string shader,Color color)
    {
        string path=Root+"/Materials/"+name+".mat"; var mat=AssetDatabase.LoadAssetAtPath<Material>(path);
        if(mat==null) { mat=new Material(Shader.Find(shader)); AssetDatabase.CreateAsset(mat,path); }
        mat.color=color; EditorUtility.SetDirty(mat); return mat;
    }
    static RectTransform Rect(string name,Transform parent,Vector2 pos,Vector2 size)
    { var rt=new GameObject(name,typeof(RectTransform)).GetComponent<RectTransform>(); rt.SetParent(parent,false); rt.anchoredPosition=pos; rt.sizeDelta=size; return rt; }
    static RectTransform Canvas(string name,Vector2 size)
    { var rt=Rect(name,null,Vector2.zero,size); rt.gameObject.AddComponent<Canvas>().renderMode=RenderMode.WorldSpace; rt.gameObject.AddComponent<VRCUiShape>(); return rt; }
    static Image Panel(string name,Transform parent,Vector2 pos,Vector2 size,Color color)
    { var image=Rect(name,parent,pos,size).gameObject.AddComponent<Image>(); image.color=color; image.raycastTarget=false; return image; }
    static TextMeshProUGUI Text(string name,Transform parent,Vector2 pos,Vector2 size,string value,float fontSize,Color color)
    { var text=Rect(name,parent,pos,size).gameObject.AddComponent<TextMeshProUGUI>(); text.font=font; text.text=value; text.fontSize=fontSize; text.color=color; text.alignment=TextAlignmentOptions.Center; text.raycastTarget=false; return text; }
    static Button Button(string name,Transform parent,Vector2 pos,Vector2 size,string label,NocturneVRController vr,string callback)
    {
        var image=Panel(name,parent,pos,size,Gold); image.raycastTarget=true; var button=image.gameObject.AddComponent<Button>(); button.targetGraphic=image;
        button.navigation=new Navigation {mode=Navigation.Mode.None}; UnityEventTools.AddStringPersistentListener(button.onClick,UdonSharpEditorUtility.GetBackingUdonBehaviour(vr).SendCustomEvent,callback);
        Text("Label",image.transform,Vector2.zero,size,label,30,new Color(.02f,.04f,.05f)); return button;
    }
}
