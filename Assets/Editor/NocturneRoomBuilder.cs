using System;
using System.IO;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEditor.Events;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;
using UdonSharpEditor;
using VRC.SDK3.Components;

public static class NocturneRoomBuilder
{
    const string Root="Assets/NocturneGame/Room";
    [Serializable] public class Box { public string name; public float[] center,size; public float yaw; }
    [Serializable] public class Boxes { public Box[] colliders; }
    [Serializable] public class Report { public bool success; public int meshes,triangles,materials,colliders; public Vector3 bounds; public float spectatorEyeHeight=9.9f; public string source="ArtSource/Room/Nocturne_Retro_Room.blend"; }
    static TMP_FontAsset font;
    public static void Configure(NocturneLobbyController lobby,TMP_FontAsset sourceFont)
    {
        font=sourceFont;
        Directory.CreateDirectory(Root+"/Materials");
        string model=Root+"/Models/Nocturne_Retro_Room.fbx";
        if(!File.Exists(model)) throw new FileNotFoundException("Generate the room in Blender first.",model);
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        foreach(string path in Directory.GetFiles(Root+"/Textures","*.png"))
        {
            var texture=AssetImporter.GetAtPath(path) as TextureImporter;
            bool normal=path.Contains("_Normal");
            texture.textureType=normal?TextureImporterType.NormalMap:TextureImporterType.Default;
            texture.sRGBTexture=!normal; texture.mipmapEnabled=true; texture.wrapMode=TextureWrapMode.Repeat;
            texture.maxTextureSize=2048; texture.anisoLevel=4;
            texture.textureCompression=TextureImporterCompression.CompressedHQ;
            texture.SaveAndReimport();
        }
        string[] names={"Room_Brick","Room_Walnut","Room_Carpet","Room_Ceiling","Room_Metal","Room_Retro"};
        var importer=(ModelImporter)AssetImporter.GetAtPath(model);
        importer.globalScale=1; importer.useFileScale=true; importer.importAnimation=false;
        importer.importCameras=false; importer.importLights=false; importer.isReadable=false;
        importer.importNormals=ModelImporterNormals.Import; importer.importTangents=ModelImporterTangents.CalculateMikk;
        importer.materialImportMode=ModelImporterMaterialImportMode.ImportStandard;
        foreach(string name in names)
        {
            string path=Root+"/Materials/"+name+".mat";
            var mat=AssetDatabase.LoadAssetAtPath<Material>(path);
            var shader=Shader.Find(name=="Room_Retro"?"Unlit/Texture":"Nocturne/Mobile/Surface");
            if(mat==null) { mat=new Material(shader); AssetDatabase.CreateAsset(mat,path); }
            mat.shader=shader; mat.shaderKeywords=Array.Empty<string>(); mat.enableInstancing=true;
            mat.SetTexture("_MainTex",AssetDatabase.LoadAssetAtPath<Texture2D>(Root+"/Textures/"+name+"_BaseColor.png"));
            if(name!="Room_Retro")
            {
                mat.color=Color.white;
                mat.SetTexture("_BumpMap",AssetDatabase.LoadAssetAtPath<Texture2D>(Root+"/Textures/"+name+"_Normal.png"));
                mat.SetFloat("_BumpScale",1); mat.SetFloat("_Metallic",name=="Room_Metal"?.45f:name=="Room_Ceiling"?.25f:0);
                mat.SetFloat("_Glossiness",name=="Room_Carpet"?.08f:name=="Room_Walnut"?.62f:.35f);
            }
            EditorUtility.SetDirty(mat);
            importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material),name),mat);
        }
        AssetDatabase.SaveAssets(); importer.SaveAndReimport();
        var room=(GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(model));
        room.name="Nocturne_Retro_Room"; room.transform.SetPositionAndRotation(Vector3.zero,Quaternion.identity); room.transform.localScale=Vector3.one;
        // Room meshes use one batch per material; primitive collision avoids pixel-art mesh collision.
        foreach(var r in room.GetComponentsInChildren<Renderer>()) { r.shadowCastingMode=ShadowCastingMode.Off; r.receiveShadows=false; }
        BuildLoungeStations();
        var collision=new GameObject("Room_Static_Collision").transform;
        var boxes=JsonUtility.FromJson<Boxes>(File.ReadAllText(Root+"/room-colliders.json"));
        foreach(var box in boxes.colliders) MakeBox(box.name,collision,new Vector3(box.center[0],box.center[1],box.center[2]),new Vector3(box.size[0],box.size[1],box.size[2]),box.yaw);
        collision.gameObject.isStatic = true;
        foreach (var source in room.GetComponentsInChildren<AudioSource>(true)) source.spatialBlend = 0f;
        var barrier=new GameObject("Spectator_Table_Keepout");
        MakeBox("North",barrier.transform,new Vector3(0,2.2f,6.05f),new Vector3(19.8f,2.8f,.25f));
        MakeBox("South",barrier.transform,new Vector3(0,2.2f,-6.05f),new Vector3(19.8f,2.8f,.25f));
        MakeBox("East",barrier.transform,new Vector3(9.8f,2.2f,0),new Vector3(.25f,2.8f,12.1f));
        MakeBox("West",barrier.transform,new Vector3(-9.8f,2.2f,0),new Vector3(.25f,2.8f,12.1f));
        barrier.SetActive(false); lobby.spectatorTableBarrier=barrier;
        lobby.spectatorEyeHeight=9.9f; lobby.gameEyeHeight=1.224115f;
        lobby.tableScoreboards=UnityEngine.Object.FindObjectsOfType<NocturneScoreboard>().OrderBy(b=>b.name).Select(b=>b.transform).ToArray();
        var positions=new[]{new Vector3(0,.15f,-12),new Vector3(18,.15f,0),new Vector3(0,.15f,12),new Vector3(18,.15f,-12)};
        lobby.spectatorSpawns=new Transform[positions.Length];
        for(int i=0;i<positions.Length;i++)
        {
            var spawn=new GameObject("Spectator_Spawn_"+i).transform; spawn.position=positions[i];
            spawn.rotation=Quaternion.LookRotation(new Vector3(-positions[i].x,0,-positions[i].z)); lobby.spectatorSpawns[i]=spawn;
        }
        BuildControls(lobby,new Vector3(-31.8f,8,0),-90,"West");
        BuildControls(lobby,new Vector3(31.8f,8,0),90,"East");
        BuildKonami();
        UnityEngine.Object.FindObjectOfType<VRC.SDKBase.VRC_SceneDescriptor>().RespawnHeightY=-5f;
        UdonSharpEditorUtility.CopyProxyToUdon(lobby);
        var meshes=room.GetComponentsInChildren<MeshFilter>();
        var renderers=room.GetComponentsInChildren<Renderer>();
        Bounds bounds=renderers[0].bounds; foreach(var r in renderers) bounds.Encapsulate(r.bounds);
        var report=new Report { meshes=meshes.Length,triangles=meshes.Sum(m=>Enumerable.Range(0,m.sharedMesh.subMeshCount).Sum(i=>(int)m.sharedMesh.GetIndexCount(i)/3)),materials=renderers.SelectMany(r=>r.sharedMaterials).Distinct().Count(),colliders=boxes.colliders.Length,bounds=bounds.size };
        if(Mathf.Abs(bounds.size.x-67.2f)>1 || Mathf.Abs(bounds.size.z-55.2f)>1 || report.materials!=6 || report.triangles>22000) throw new InvalidOperationException("Room geometry/scale validation failed: "+JsonUtility.ToJson(report));
        foreach(var r in renderers) foreach(var m in r.sharedMaterials) if(m==null||!AssetDatabase.GetAssetPath(m).StartsWith(Root+"/Materials/")) throw new InvalidOperationException("Unmapped room material");
        report.success=true; File.WriteAllText("ArtSource/Game/room-build-report.json",JsonUtility.ToJson(report,true));
    }
    static void MakeBox(string name,Transform parent,Vector3 pos,Vector3 size,float yaw=0)
    {
        var obj=new GameObject(name); obj.transform.SetParent(parent,false); obj.transform.position=pos; obj.transform.rotation=Quaternion.Euler(0,yaw,0);
        obj.AddComponent<BoxCollider>().size=size;
    }
    static void BuildLoungeStations()
    {
        var root = new GameObject("Lounge_VRChat_Stations");
        // The four south-wall sofas are authored at x = -22, -8, 8, 22.
        // Each receives two independent seated interaction points.
        float[] sofas = { -22f, -8f, 8f, 22f };
        for (int s = 0; s < sofas.Length; s++)
        {
            for (int seat = 0; seat < 2; seat++)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Plane);
                go.name = "Sofa_" + s + "_Seat_Plane_" + seat;
                go.transform.SetParent(root.transform, false);
                go.transform.position = new Vector3(sofas[s] + (seat == 0 ? -2.18f : 2.18f), 3.54f, -23.0f);
                go.transform.localScale = Vector3.one;
                go.transform.rotation = Quaternion.LookRotation(Vector3.forward, Vector3.up);
                var planeMesh = go.GetComponent<MeshRenderer>();
                planeMesh.enabled = false;
                var planeMeshCollider = go.GetComponent<MeshCollider>();
                UnityEngine.Object.DestroyImmediate(planeMeshCollider);
                var planeCollider = go.AddComponent<BoxCollider>();
                planeCollider.isTrigger = true;
                planeCollider.size = new Vector3(.68f, .18f, .46f);
                planeCollider.center = new Vector3(0f, .08f, 0f);
                var station = go.AddComponent<VRCStation>();
                station.seated = true;
                station.PlayerMobility = VRCStation.Mobility.Mobile;
                station.canUseStationFromStation = false;
                station.disableStationExit = false;
                station.stationEnterPlayerLocation = go.transform;
                station.stationExitPlayerLocation = go.transform;
                // Reuse the proven interactive bench-seat behaviour from “Bienvenue au domaine”.
                var benchSeat = go.AddComponent<DomaineBenchSeat>();
                benchSeat.station = station;
            }
        }
    }
    static RectTransform Rect(string name,Transform parent,Vector2 pos,Vector2 size)
    {
        var rt=new GameObject(name,typeof(RectTransform)).GetComponent<RectTransform>(); rt.SetParent(parent,false); rt.anchoredPosition=pos; rt.sizeDelta=size; return rt;
    }
    static void Label(string name,Transform parent,Vector2 pos,Vector2 size,string value,float fontSize,Color color)
    {
        var label=Rect(name,parent,pos,size).gameObject.AddComponent<TextMeshProUGUI>(); label.font=font; label.text=value; label.fontSize=fontSize; label.color=color; label.alignment=TextAlignmentOptions.Center; label.raycastTarget=false;
    }
    static void BuildControls(NocturneLobbyController lobby,Vector3 position,float yaw,string side)
    {
        var root=Rect("Spectator_Controls_"+side,null,Vector2.zero,new Vector2(900,440)); root.position=position; root.rotation=Quaternion.Euler(0,yaw,0); root.localScale=Vector3.one*.012f;
        root.gameObject.AddComponent<Canvas>().renderMode=RenderMode.WorldSpace;
        root.gameObject.AddComponent<CanvasScaler>(); root.gameObject.AddComponent<GraphicRaycaster>().ignoreReversedGraphics=false; root.gameObject.AddComponent<VRCUiShape>();
        var box=root.gameObject.AddComponent<BoxCollider>(); box.size=new Vector3(900,440,5); box.center=new Vector3(0,0,2.5f);
        var bg=root.gameObject.AddComponent<Image>(); bg.color=new Color(.02f,.035f,.05f); bg.raycastTarget=false;
        Label("Title",root,new Vector2(0,155),new Vector2(850,75),"MODE SPECTATEUR",46,new Color(.2f,.9f,.66f));
        Label("Help",root,new Vector2(0,81),new Vector2(850,54),"Circulez autour du billard pour regarder la partie",25,Color.white);
        string[] labels={"Rejoindre le jeu","Retour à l'accueil"}; string[] methods={"EnterGame","ReturnToLobby"};
        for(int i=0;i<2;i++)
        {
            var image=Rect("Spectator_"+methods[i]+"_"+side,root,new Vector2(0,-18-i*111),new Vector2(790,88)).gameObject.AddComponent<Image>(); image.color=new Color(.2f,.9f,.66f);
            var button=image.gameObject.AddComponent<Button>(); button.targetGraphic=image; button.navigation=new Navigation { mode=Navigation.Mode.None };
            UnityEventTools.AddStringPersistentListener(button.onClick,UdonSharpEditorUtility.GetBackingUdonBehaviour(lobby).SendCustomEvent,methods[i]);
            Label("Label",image.transform,Vector2.zero,new Vector2(770,80),labels[i],35,new Color(.02f,.04f,.055f));
        }
        AddControlsReminder(root);
    }
    static void BuildKonami()
    {
        var root = new GameObject("Konami_Code_Wall", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster), typeof(VRCUiShape));
        root.transform.position = new Vector3(0, 8.6f, 27.25f); root.transform.rotation = Quaternion.Euler(0,180,0); root.transform.localScale = Vector3.one*.004f;
        var rt=root.GetComponent<RectTransform>(); rt.sizeDelta=new Vector2(1800,620); root.GetComponent<Canvas>().renderMode=RenderMode.WorldSpace; root.GetComponent<GraphicRaycaster>().ignoreReversedGraphics=false;
        var box=root.AddComponent<BoxCollider>(); box.size=new Vector3(1800,620,8); box.center=new Vector3(0,0,4);
        var code=root.AddUdonSharpComponent<NocturneKonamiCode>();
        var lights=new GameObject[3]; code.discoLights=new Light[3];
        for(int i=0;i<3;i++){var go=new GameObject("Konami_Disco_Light_"+i); go.transform.position=new Vector3((i-1)*8,9,0); var l=go.AddComponent<Light>(); l.type=LightType.Point; l.range=18; l.intensity=0; code.discoLights[i]=l;}
        Label("Title",rt,new Vector2(0,210),new Vector2(1700,90),"KONAMI ARCADE OVERRIDE",58,new Color(1f,.72f,.2f));
        Label("Hint",rt,new Vector2(0,145),new Vector2(1700,45),"↑ ↑ ↓ ↓ ← → ← → B A  •  clavier, manette ou écran tactile",24,Color.white);
        var status=Rect("Status",rt,new Vector2(0,-230),new Vector2(1700,46)).gameObject.AddComponent<Text>(); status.text="Entrez le code pour déclencher le mode arcade"; status.alignment=TextAnchor.MiddleCenter; status.fontSize=24; status.color=Color.white; code.status=status;
        string[] names={"Up","Up","Down","Down","Left","Right","Left","Right","B","A"};
        for(int i=0;i<names.Length;i++){string method=names[i]; int col=i<8?i: i-8; float x=(col-(i<8?3.5f:.5f))*190; float y=i<8?25:-100; var image=Rect("Key_"+i,rt,new Vector2(x,y),new Vector2(160,88)).gameObject.AddComponent<Image>(); image.color=new Color(.2f,.9f,.66f); image.raycastTarget=true; var b=image.gameObject.AddComponent<Button>(); b.targetGraphic=image; b.navigation=new Navigation{mode=Navigation.Mode.None}; UnityEventTools.AddStringPersistentListener(b.onClick,UdonSharpEditorUtility.GetBackingUdonBehaviour(code).SendCustomEvent,method); Label("Label",image.transform,Vector2.zero,new Vector2(150,80),method,28,new Color(.02f,.04f,.055f));}
        UdonSharpEditorUtility.CopyProxyToUdon(code);
    }
    // Shared by scene generation and the in-place update of the two room panels.
    public static void AddControlsReminder(RectTransform root)
    {
        var content=root.Find("Focus_Fit_Content") as RectTransform;
        if(content==null) content=root;
        font=content.Find("Title").GetComponent<TextMeshProUGUI>().font;
        root.sizeDelta=new Vector2(900,790);
        if(content!=root) content.sizeDelta=root.sizeDelta;
        var box=root.GetComponent<BoxCollider>(); box.size=new Vector3(900,790,5); box.center=new Vector3(0,0,2.5f);
        content.Find("Title").GetComponent<RectTransform>().anchoredPosition=new Vector2(0,320);
        content.Find("Help").GetComponent<RectTransform>().anchoredPosition=new Vector2(0,255);
        int index=0;
        foreach(Transform child in content)
            if(child.GetComponent<Button>()!=null) child.GetComponent<RectTransform>().anchoredPosition=new Vector2(0,160-110*index++);
        var previous=content.Find("Controls_Reminder");
        if(previous!=null) UnityEngine.Object.DestroyImmediate(previous.gameObject);
        var reminder=Rect("Controls_Reminder",content,Vector2.zero,root.sizeDelta);
        Label("Heading",reminder,new Vector2(0,-50),new Vector2(830,50),"COMMANDES DE JEU",32,new Color(1,.78f,.22f));
        var card=Rect("Controls_Local",reminder,new Vector2(0,-207),new Vector2(830,240));
        var bg=card.gameObject.AddComponent<Image>(); bg.color=new Color(.04f,.075f,.095f); bg.raycastTarget=false;
        Label("Title",card,new Vector2(0,89),new Vector2(800,35),"COMMANDES LOCALES",27,new Color(.2f,.9f,.66f));
        Label("Instructions",card,new Vector2(0,-13),new Vector2(800,174),"Les commandes s'adaptent à votre support.",23,Color.white);
        Label("Turn_Requirement",reminder,new Vector2(0,-360),new Vector2(840,64),"Pour tirer : votre tour, près de la blanche, direction verrouillée.\nAttendez que toutes les balles soient arrêtées.",23,new Color(1,.78f,.22f));
    }
    public static void Previews()
    {
        var obj=new GameObject("Room_Review_Camera"); var camera=obj.AddComponent<Camera>(); camera.nearClipPlane=.1f; camera.farClipPlane=150; camera.fieldOfView=82;
        camera.transform.position=new Vector3(23,11.5f,21); camera.transform.LookAt(new Vector3(0,8,-5));
        NocturneGameBuilder.Render(camera,"Room_Interior.png",1600,1000);
        var boards=UnityEngine.Object.FindObjectOfType<NocturneLobbyController>().tableScoreboards;
        var positions=boards.Select(b=>b.position).ToArray(); var rotations=boards.Select(b=>b.rotation).ToArray(); var scales=boards.Select(b=>b.localScale).ToArray();
        for(int i=0;i<boards.Length;i++) { boards[i].SetPositionAndRotation(new Vector3(i==0?-18:18,12.5f,26.3f),Quaternion.identity); boards[i].localScale=Vector3.one*.006f; }
        camera.transform.position=new Vector3(0,9.9f,-12); camera.transform.LookAt(new Vector3(0,4.8f,0)); camera.fieldOfView=80;
        NocturneGameBuilder.Render(camera,"Spectator_View.png",1440,900);
        for(int i=0;i<boards.Length;i++) { boards[i].SetPositionAndRotation(positions[i],rotations[i]); boards[i].localScale=scales[i]; }
        UnityEngine.Object.DestroyImmediate(obj);
    }
}
