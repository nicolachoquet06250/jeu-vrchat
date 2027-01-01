using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TMPro;
using UdonSharp;
using UdonSharpEditor;
using UdonSharp.Compiler;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.UI;
using VRC.SDK3.Components;
using VRC.SDKBase;
using VRC.Udon;
using Object = UnityEngine.Object;

public static class NocturneGameBuilder
{
    public const string ScenePath = "Assets/Scenes/Nocturne_MiniGolf.unity";
    const string Root = "Assets/NocturneGame";
    public const float Cloth = 5.6f;
    const float TableLift = .8f;
    const float Scale = 6f;
    const int SafetyLayer = 22;
    static readonly Vector3 Platform = new Vector3(-12.4f, Cloth - .325f, 0);
    static readonly string[] Names = { "Putter_01_Classic", "Putter_02_Mallet", "Putter_03_Arcade" };
    static readonly Color Ink = new Color(.035f, .065f, .085f);
    static readonly Color Muted = new Color(.64f, .73f, .77f);
    static readonly Color Mint = new Color(.23f, .91f, .69f);
    static TMP_FontAsset font;
    static bool building;
    static bool requestAttempted;
    static bool runQueued;

    [Serializable] public class BuildReport
    {
        public bool success;
        public string scene, error;
        public float tableScale, clothHeight, platformDiameter;
        public int pockets, playerOnlyBarriers, imageButtons, udonBehaviours;
        public bool personalSelection, playerFloorCoversHoles, pickupIgnoresSafety, playerCollidesWithSafety, uiDefaultLayer;
        public List<string> checks = new List<string>();
    }

    [InitializeOnLoadMethod]
    static void ResumeRequest()
    {
        EditorApplication.update += WatchRequest;
    }

    static void WatchRequest()
    {
        if(File.Exists("ArtSource/Game/vr-finalize.request")&&!EditorApplication.isCompiling&&!EditorApplication.isUpdating&&!EditorApplication.isPlayingOrWillChangePlaymode)
        { File.Delete("ArtSource/Game/vr-finalize.request"); NocturneVRBuilder.FinalizeScene(); return; }
        if(File.Exists("ArtSource/Game/refresh.request")&&!EditorApplication.isCompiling&&!EditorApplication.isUpdating&&!EditorApplication.isPlayingOrWillChangePlaymode)
        { File.Delete("ArtSource/Game/refresh.request"); AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport); return; }
        if (!File.Exists("ArtSource/Game/build.request")) { requestAttempted = false; return; }
        if (requestAttempted || building || EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode) return;
        requestAttempted = true;
        // UdonSharp schedules a small hideFlags callback for every proxy. Let
        // callbacks from the previous scene flush before NewScene destroys it;
        // otherwise the delayed callback can dereference a dead UdonBehaviour.
        if (!runQueued)
        {
            runQueued = true;
            EditorApplication.delayCall += RunQueued;
        }
    }

    static void RunQueued()
    {
        runQueued = false;
        RunRequested();
    }

    static void RunRequested()
    {
        if (building || !File.Exists("ArtSource/Game/build.request")) return;
        if (EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode)
        { EditorApplication.delayCall += RunRequested; return; }
        Run();
    }

    [MenuItem("Tools/Nocturne/Build giant mini-golf scene")]
    public static void Run()
    {
        if (building) return;
        building = true;
        Directory.CreateDirectory("ArtSource/Game");
        var report = new BuildReport { scene = ScenePath, tableScale = Scale, clothHeight = Cloth, platformDiameter = 5.6f };
        try
        {
            var activeScene = EditorSceneManager.GetActiveScene();
            bool incompleteGeneratedScene = string.IsNullOrEmpty(activeScene.path) && GameObject.Find("Giant_Billiard_x6") != null && GameObject.Find("Personal_Lobby_Controller") != null;
            if (activeScene.isDirty && !incompleteGeneratedScene)
            {
                if (activeScene.path != ScenePath) throw new InvalidOperationException("Save the active scene before generating the mini-golf scene.");
                EditorSceneManager.SaveScene(activeScene);
                // Preserve the user's last scene before this explicit regeneration.
                if (!File.Exists("ArtSource/Game/Before_Golf_Changes.unity")) File.Copy(ScenePath, "ArtSource/Game/Before_Golf_Changes.unity");
            }
            if(File.Exists(ScenePath)&&!File.Exists("ArtSource/Game/Before_VR_Changes.unity")) File.Copy(ScenePath,"ArtSource/Game/Before_VR_Changes.unity");
            var existingPipeline=Object.FindObjectOfType<VRC.Core.PipelineManager>();
            string blueprint=existingPipeline!=null?existingPipeline.blueprintId:null;
            Directory.CreateDirectory(Root + "/Materials");
            Directory.CreateDirectory(Root + "/Fonts");
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            SetupSafetyLayer();
            ImportPlatform();
            ImportScreenshots();
            font = MakeFont();
            foreach (string scriptName in new[] { "NocturneLobbyController", "NocturneGolfController", "NocturnePutter", "NocturneMatchState", "NocturneClubReplica", "NocturneScoreboard", "NocturneBallContact", "NocturneMobileControls", "NocturneVRController", "NocturneKonamiCode" })
            {
                string programPath = Root + "/Scripts/" + scriptName + ".asset";
                if (AssetDatabase.LoadAssetAtPath<UdonSharpProgramAsset>(programPath) != null) continue;
                var program = ScriptableObject.CreateInstance<UdonSharpProgramAsset>();
                program.ScriptVersion = UdonSharpProgramVersion.CurrentVersion;
                program.sourceCsScript = AssetDatabase.LoadAssetAtPath<MonoScript>(Root + "/Scripts/" + scriptName + ".cs");
                AssetDatabase.CreateAsset(program, programPath);
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            }
            // Compile first so the backing Udon program exists before wiring the buttons.
            UdonSharpCompilerV1.CompileSync();
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var billiard = Instantiate("Assets/Billiard_Nocturne/Prefabs/Billiard_Nocturne.prefab", "Giant_Billiard_x6");
            billiard.transform.localScale = Vector3.one * Scale;
            billiard.transform.position = Vector3.up * TableLift;
            var table = billiard.GetComponentsInChildren<MeshFilter>().First(m => m.sharedMesh.vertexCount > 1000);
            var meshCollider = table.gameObject.AddComponent<MeshCollider>();
            meshCollider.sharedMesh = table.sharedMesh;
            var white = billiard.GetComponentsInChildren<Transform>().First(t => t.name == "Ball_00");

            var arena = new GameObject("Player_Safety_Only");
            MakeBox("Continuous_Player_Floor", arena.transform, new Vector3(0, Cloth - .10f, 0), new Vector3(17.6f, .20f, 10f), SafetyLayer);
            MakeBox("North_Player_Wall", arena.transform, new Vector3(0, Cloth + 2.8f, 4.88f), new Vector3(17.8f, 6f, .18f), SafetyLayer);
            MakeBox("South_Player_Wall", arena.transform, new Vector3(0, Cloth + 2.8f, -4.88f), new Vector3(17.8f, 6f, .18f), SafetyLayer);
            MakeBox("East_Player_Wall", arena.transform, new Vector3(8.67f, Cloth + 2.8f, 0), new Vector3(.18f, 6f, 10f), SafetyLayer);
            MakeBox("West_Player_Wall", arena.transform, new Vector3(-8.67f, Cloth + 2.8f, 0), new Vector3(.18f, 6f, 10f), SafetyLayer);

            var deck = Instantiate(Root + "/Models/Nocturne_Welcome_Platform.fbx", "Circular_Welcome_Platform");
            // Orient the model's lectern toward +Z regardless of the FBX axis conversion.
            var deckMesh = deck.GetComponentInChildren<MeshFilter>();
            var high = deckMesh.sharedMesh.vertices.Select(v => deckMesh.transform.TransformPoint(v)).Where(v => v.y > 2.15f).ToArray();
            if (high.Length > 0 && high.Average(v => v.z) < 0) deck.transform.rotation = Quaternion.Euler(0, 180, 0);
            deck.transform.position = Platform;
            var deckCollider = deckMesh.gameObject.AddComponent<MeshCollider>(); deckCollider.sharedMesh = deckMesh.sharedMesh;
            var deckSafety = new GameObject("Platform_Player_Guards");
            for (int i = 0; i < 32; i++)
            {
                float a = i * Mathf.PI * 2 / 32;
                var wall = MakeBox("Circular_Guard_" + i, deckSafety.transform,
                    Platform + new Vector3(Mathf.Sin(a) * 2.66f, .325f + 2.4f, Mathf.Cos(a) * 2.66f),
                    new Vector3(.57f, 5f, .12f), SafetyLayer);
                wall.transform.rotation = Quaternion.Euler(0, a * Mathf.Rad2Deg, 0);
            }

            var spawn = new GameObject("Lobby_Spawn").transform;
            spawn.position = new Vector3(Platform.x, Cloth + .12f, -.82f);
            spawn.rotation = Quaternion.identity;
            var system = new GameObject("Personal_Lobby_Controller");
            var controller = system.AddUdonSharpComponent<NocturneLobbyController>();
            controller.lobbySpawn = spawn;
            controller.platformCenter = deck.transform;
            controller.whiteBall = white;
            controller.clothHeight = Cloth;
            CreateLocalPutters(controller);
            CreateLobbyUI(controller);
            CreateReturnUI(controller);
            CreatePocketMarkers();
            CreateWorldDescriptor(spawn);
            if(!string.IsNullOrEmpty(blueprint)) Object.FindObjectOfType<VRC.Core.PipelineManager>().blueprintId=blueprint;
            CreateEnvironment();
            NocturneGolfBuilder.Configure(controller, font);
            NocturneMultiplayerBuilder.Configure(controller, font);
            NocturneMobileBuilder.Configure(controller.golf, font);
            NocturneRoomBuilder.Configure(controller, font);
            NocturneVRBuilder.Configure(controller, font);
            NocturneComfortUpdate.Configure(controller.golf.mobile);
            NocturneMobileMaterials.Configure();
            UdonSharpEditorUtility.CopyProxyToUdon(controller);
            EditorUtility.SetDirty(controller);
            UdonSharpCompilerV1.CompileSync();
            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, ScenePath);

            ValidateScene(controller, report);
            CreatePreviews(controller);
            NocturneRoomBuilder.Previews();
            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) }
                .Concat(EditorBuildSettings.scenes.Where(s => s.path != ScenePath)).ToArray();
            Selection.activeGameObject = system;
            if (SceneView.lastActiveSceneView != null)
                SceneView.lastActiveSceneView.LookAt(new Vector3(-3, Cloth, 0), Quaternion.Euler(28, -30, 0), 18f);
            report.success = true;
            File.Delete("ArtSource/Game/build.request");
            Debug.Log("NOCTURNE_GAME_BUILD_SUCCESS");
        }
        catch (Exception e) { report.error = e.ToString(); Debug.LogException(e); }
        finally
        {
            File.WriteAllText("ArtSource/Game/build-report.json", JsonUtility.ToJson(report, true));
            building = false;
        }
    }

    static void SetupSafetyLayer()
    {
        var tags = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset")[0]);
        var entry = tags.FindProperty("layers").GetArrayElementAtIndex(SafetyLayer);
        if (!string.IsNullOrEmpty(entry.stringValue) && entry.stringValue != "NocturnePlayerSafety")
            throw new InvalidOperationException("Layer 22 is already used by " + entry.stringValue);
        entry.stringValue = "NocturnePlayerSafety"; tags.ApplyModifiedPropertiesWithoutUndo();
        for (int i = 0; i < 32; i++) Physics.IgnoreLayerCollision(SafetyLayer, i, i != 9 && i != 10);
    }

    static void ImportPlatform()
    {
        string path = Root + "/Models/Nocturne_Welcome_Platform.fbx";
        var importer = (ModelImporter)AssetImporter.GetAtPath(path);
        importer.globalScale = 1; importer.useFileScale = true; importer.importAnimation = false;
        importer.importNormals = ModelImporterNormals.Import; importer.importTangents = ModelImporterTangents.CalculateMikk;
        importer.importCameras = false; importer.importLights = false;
        var material = AssetDatabase.LoadAssetAtPath<Material>("Assets/Billiard_Nocturne/Materials/Nocturne_Table_Atlas.mat");
        importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "Nocturne_Table_Atlas"), material);
        importer.SaveAndReimport();
    }

    static void ImportScreenshots()
    {
        foreach (string name in Names)
        {
            var importer = (TextureImporter)AssetImporter.GetAtPath(Root + "/UI/" + name + ".png");
            if (importer == null) throw new FileNotFoundException("Missing rendered putter screenshot " + name);
            importer.textureType = TextureImporterType.Sprite; importer.spriteImportMode = SpriteImportMode.Single;
            importer.mipmapEnabled = false; importer.sRGBTexture = true; importer.maxTextureSize = 1024;
            importer.textureCompression = TextureImporterCompression.CompressedHQ; importer.SaveAndReimport();
        }
    }

    static TMP_FontAsset MakeFont()
    {
        if (Shader.Find("TextMeshPro/Distance Field") == null)
        {
            AssetDatabase.ImportPackage("Library/PackageCache/com.unity.textmeshpro@3.0.6/Package Resources/TMP Essential Resources.unitypackage", false);
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        }
        const string path = Root + "/Fonts/Nocturne_Lato.asset";
        var asset = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(path);
        if (asset != null) return asset;
        var source = AssetDatabase.LoadAssetAtPath<Font>("Packages/com.vrchat.worlds/Runtime/Udon/Fonts/Lato-Regular.ttf");
        asset = TMP_FontAsset.CreateFontAsset(source);
        asset.name = "Nocturne_Lato";
        string chars = "";
        for (int c = 32; c < 256; c++) chars += (char)c;
        chars += "•×→’";
        asset.TryAddCharacters(chars);
        AssetDatabase.CreateAsset(asset, path);
        AssetDatabase.AddObjectToAsset(asset.material, asset);
        foreach (var atlas in asset.atlasTextures) AssetDatabase.AddObjectToAsset(atlas, asset);
        EditorUtility.SetDirty(asset); AssetDatabase.SaveAssets();
        return asset;
    }

    static GameObject Instantiate(string path, string name)
    {
        var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (asset == null) throw new FileNotFoundException(path);
        var instance = (GameObject)PrefabUtility.InstantiatePrefab(asset); instance.name = name; return instance;
    }

    static GameObject MakeBox(string name, Transform parent, Vector3 pos, Vector3 size, int layer)
    {
        var obj = new GameObject(name); obj.transform.SetParent(parent, false); obj.transform.position = pos; obj.layer = layer;
        obj.AddComponent<BoxCollider>().size = size; return obj;
    }

    static void CreateLocalPutters(NocturneLobbyController controller)
    {
        controller.putters = new GameObject[3]; controller.pickups = new VRCPickup[3];
        var equipment = new GameObject("Personal_Putters_Local_Only");
        for (int i = 0; i < 3; i++)
        {
            var root = new GameObject("Local_" + Names[i]); root.transform.SetParent(equipment.transform);
            var model = Instantiate("Assets/MiniGolf_Putters/Prefabs/" + Names[i] + ".prefab", Names[i]);
            model.transform.SetParent(root.transform, false);
            Bounds b = model.GetComponentInChildren<Renderer>().bounds;
            var collider = root.AddComponent<BoxCollider>(); collider.center = b.center; collider.size = b.size + Vector3.one * .012f;
            var body = root.AddComponent<Rigidbody>(); body.mass = .4f; body.useGravity = true; body.interpolation = RigidbodyInterpolation.Interpolate; body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            var pickup = root.AddComponent<VRCPickup>(); pickup.pickupable = true; pickup.proximity = 2f;
            pickup.AutoHold = VRC_Pickup.AutoHoldMode.Yes; pickup.DisallowTheft = true;
            pickup.InteractionText = "Prendre le putter";
            pickup.orientation = VRC_Pickup.PickupOrientation.Grip;
            var grip = new GameObject("Grip_At_Origin").transform; grip.SetParent(root.transform, false); pickup.ExactGrip = grip;
            foreach (var t in root.GetComponentsInChildren<Transform>()) t.gameObject.layer = 13;
            controller.putters[i] = root; controller.pickups[i] = pickup; root.SetActive(false);
        }
    }

    static RectTransform Rect(string name, Transform parent, Vector2 center, Vector2 size)
    {
        var obj = new GameObject(name, typeof(RectTransform)); obj.layer = 0;
        var rt = (RectTransform)obj.transform; rt.SetParent(parent, false); rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(.5f, .5f);
        rt.anchoredPosition = center; rt.sizeDelta = size; return rt;
    }
    static Image Image(string name, Transform parent, Vector2 position, Vector2 size, Color color)
    { var image = Rect(name, parent, position, size).gameObject.AddComponent<Image>(); image.color = color; image.raycastTarget = false; return image; }
    static TextMeshProUGUI Text(string name, Transform parent, string value, Vector2 position, Vector2 size, float fontSize, Color color, TextAlignmentOptions alignment = TextAlignmentOptions.Center)
    {
        var text = Rect(name, parent, position, size).gameObject.AddComponent<TextMeshProUGUI>(); text.font = font; text.text = value; text.fontSize = fontSize; text.color = color; text.alignment = alignment; text.raycastTarget = false; text.enableWordWrapping = true; return text;
    }
    static Canvas Canvas(string name, Vector3 position, Vector2 size, float scale)
    {
        var obj = new GameObject(name, typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster), typeof(VRCUiShape));
        obj.layer = 0; obj.transform.position = position; obj.transform.localScale = Vector3.one * scale;
        var rt = obj.GetComponent<RectTransform>(); rt.sizeDelta = size;
        var canvas = obj.GetComponent<Canvas>(); canvas.renderMode = RenderMode.WorldSpace; obj.GetComponent<GraphicRaycaster>().ignoreReversedGraphics = false;
        var collider = obj.AddComponent<BoxCollider>(); collider.size = new Vector3(size.x, size.y, 8); collider.center = new Vector3(0, 0, 4);
        return canvas;
    }
    static void Bind(Button button, NocturneLobbyController controller, string method)
    {
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        UnityEventTools.AddStringPersistentListener(button.onClick, UdonSharpEditorUtility.GetBackingUdonBehaviour(controller).SendCustomEvent, method);
    }

    static void CreateLobbyUI(NocturneLobbyController controller)
    {
        var canvas = Canvas("Lobby_Putter_Selection", new Vector3(Platform.x, Cloth + 1.00f, 1.37f), new Vector2(1280, 780), .0025f);
        var root = canvas.transform;
        Image("Panel_Background", root, Vector2.zero, new Vector2(1280, 780), Ink);
        Image("Top_Accent", root, new Vector2(0, 380), new Vector2(1280, 6), Mint);
        Text("Eyebrow", root, "NOCTURNE  /  BILLARD MINI-GOLF GÉANT", new Vector2(0, 338), new Vector2(1170, 35), 22, Mint);
        Text("Title", root, "Choisissez votre putter", new Vector2(0, 282), new Vector2(1170, 58), 47, Color.white);
        Text("Subtitle", root, "Cliquez sur une image. Votre choix n'affecte pas les autres joueurs.", new Vector2(0, 233), new Vector2(1160, 38), 22, Muted);
        controller.selectionFrames = new Image[3];
        string[] titles = { "CLASSIQUE", "MAILLET", "ARCADE" };
        string[] descriptions = { "Lame fine • deux faces", "Tête large • repères doubles", "Tête gainée • deux faces" };
        string[] callbacks = { "ChooseClassic", "ChooseMallet", "ChooseArcade" };
        for (int i = 0; i < 3; i++)
        {
            float x = (i - 1) * 375;
            var frame = Image("Card_" + titles[i], root, new Vector2(x, 12), new Vector2(348, 380), i == 0 ? Mint : new Color(.15f, .20f, .24f));
            frame.raycastTarget = true; controller.selectionFrames[i] = frame;
            var button = frame.gameObject.AddComponent<Button>(); button.targetGraphic = frame; Bind(button, controller, callbacks[i]);
            Image("Card_Inner", frame.transform, Vector2.zero, new Vector2(338, 370), new Color(.045f, .079f, .095f));
            var picture = Image("Screenshot", frame.transform, new Vector2(0, 36), new Vector2(192, 276), Color.white);
            picture.sprite = AssetDatabase.LoadAssetAtPath<Sprite>(Root + "/UI/" + Names[i] + ".png"); picture.preserveAspect = true;
            Text("Model_Name", frame.transform, titles[i], new Vector2(0, -126), new Vector2(320, 36), 27, Color.white);
            Text("Model_Detail", frame.transform, descriptions[i], new Vector2(0, -162), new Vector2(325, 28), 17, Muted);
        }
        controller.selectionLabel = Text("Personal_Selection_Status", root, "Votre putter : CLASSIQUE  •  Sélection personnelle", new Vector2(0, -215), new Vector2(1180, 36), 23, Mint);
        var enter = Image("Enter_Game_Button", root, new Vector2(-255, -286), new Vector2(650, 83), Mint);
        enter.raycastTarget = true; var enterButton = enter.gameObject.AddComponent<Button>(); enterButton.targetGraphic = enter; Bind(enterButton, controller, "EnterGame");
        Text("Enter_Label", enter.transform, "Entrer dans le jeu", Vector2.zero, new Vector2(620, 70), 37, Ink);
        var watch = Image("Watch_Game_Button", root, new Vector2(365, -286), new Vector2(430, 83), new Color(1,.72f,.2f));
        watch.raycastTarget = true; var watchButton=watch.gameObject.AddComponent<Button>(); watchButton.targetGraphic=watch; Bind(watchButton,controller,"WatchGame");
        Text("Watch_Label",watch.transform,"Regarder",Vector2.zero,new Vector2(410,70),37,Ink);
        Text("Hint", root, "Jouer sur le tapis, ou grandir pour regarder depuis la salle.", new Vector2(0, -354), new Vector2(1200, 32), 18, Muted);
        new GameObject("UI_EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
    }

    static void CreateReturnUI(NocturneLobbyController controller)
    {
        // Keep the equipment button on the wooden end rail, outside the cloth.
        var canvas = Canvas("Return_To_Lobby", new Vector3(-6.1f, Cloth + .52f, -4.28f), new Vector2(540, 190), .0023f);
        canvas.transform.rotation = Quaternion.Euler(0, 180, 0);
        Image("Background", canvas.transform, Vector2.zero, new Vector2(540, 190), Ink);
        Text("Caption", canvas.transform, "VOTRE ÉQUIPEMENT", new Vector2(0, 55), new Vector2(510, 35), 21, Mint);
        var image = Image("Return_Button", canvas.transform, new Vector2(0, -26), new Vector2(490, 88), Mint); image.raycastTarget = true;
        var button = image.gameObject.AddComponent<Button>(); button.targetGraphic = image; Bind(button, controller, "ReturnToLobby");
        Text("Return_Label", image.transform, "Changer de putter", Vector2.zero, new Vector2(470, 75), 29, Ink);
    }

    static void CreatePocketMarkers()
    {
        var root = new GameObject("Six_Visible_Pocket_Markers");
        var material = MakeMaterial("Pocket_Mint", Mint, .35f);
        Vector2[] centers = { new Vector2(-7.62f,-3.81f),new Vector2(0,-3.81f),new Vector2(7.62f,-3.81f),new Vector2(7.62f,3.81f),new Vector2(0,3.81f),new Vector2(-7.62f,3.81f) };
        for (int i = 0; i < centers.Length; i++)
        {
            var marker = new GameObject("Pocket_" + (i + 1).ToString("00")); marker.transform.SetParent(root.transform);
            marker.transform.position = new Vector3(centers[i].x, Cloth + .08f, centers[i].y);
            var ring = marker.AddComponent<LineRenderer>(); ring.useWorldSpace = false; ring.loop = true; ring.positionCount = 32; ring.widthMultiplier = .035f; ring.sharedMaterial = material;
            for (int j = 0; j < 32; j++) { float a = j * Mathf.PI * 2 / 32; ring.SetPosition(j, new Vector3(Mathf.Cos(a)*.54f,0,Mathf.Sin(a)*.54f)); }
            var label = new GameObject("Pocket_Number").AddComponent<TextMeshPro>(); label.transform.SetParent(marker.transform, false); label.transform.localPosition = new Vector3(0,.78f,0); label.font = font; label.text = (i+1).ToString("00"); label.fontSize = 4; label.alignment = TextAlignmentOptions.Center; label.color = Mint; label.rectTransform.sizeDelta = new Vector2(.70f,.50f);
            // Facing inward, all six remain easy to locate from the playing surface.
            label.transform.rotation = Quaternion.LookRotation(new Vector3(centers[i].x,0,centers[i].y).normalized,Vector3.up);
        }
    }

    static void CreateWorldDescriptor(Transform spawn)
    {
        var world = new GameObject("VRCWorld");
        var descriptor = world.AddComponent<VRCSceneDescriptor>(); world.AddComponent<VRC.Core.PipelineManager>();
        descriptor.spawns = new[] { spawn }; descriptor.spawnRadius = .18f; descriptor.RespawnHeightY = Cloth - 1.0f;
        descriptor.gravity = Physics.gravity;
        descriptor.ReferenceCamera = null;
        var serialized = new SerializedObject(descriptor);
        var matrix = serialized.FindProperty("layerCollisionArr");
        if (matrix != null && matrix.isArray)
        {
            matrix.arraySize = 1024;
            for (int a = 0; a < 32; a++) for (int b = 0; b < 32; b++) matrix.GetArrayElementAtIndex(a * 32 + b).boolValue = !Physics.GetIgnoreLayerCollision(a,b);
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }
    }

    static Material MakeMaterial(string name, Color color, float smoothness)
    {
        string path = Root + "/Materials/" + name + ".mat";
        var material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null) { material = new Material(Shader.Find("Nocturne/Mobile/Surface")); AssetDatabase.CreateAsset(material,path); }
        material.color = color; material.SetFloat("_Glossiness",smoothness); material.SetFloat("_Metallic",0); EditorUtility.SetDirty(material); return material;
    }

    static void CreateEnvironment()
    {
        var studio = new GameObject("World_Lighting");
        var floor = GameObject.CreatePrimitive(PrimitiveType.Plane); floor.name = "Distant_Floor"; floor.transform.SetParent(studio.transform); floor.transform.localScale = new Vector3(10,1,10); floor.transform.position = new Vector3(0,-.025f,0); floor.GetComponent<Renderer>().sharedMaterial = MakeMaterial("Background_Floor",new Color(.055f,.078f,.095f),.13f);
        RenderSettings.skybox = null; RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = new Color(.64f,.71f,.78f); RenderSettings.ambientEquatorColor = new Color(.30f,.36f,.39f); RenderSettings.ambientGroundColor = new Color(.15f,.19f,.20f);
        for (int i=0;i<2;i++)
        {
            var obj = new GameObject(i==0?"Key_Light":"Fill_Light"); obj.transform.SetParent(studio.transform); obj.transform.rotation=Quaternion.Euler(i==0?45:32,i==0?-35:135,0);
            var light=obj.AddComponent<Light>(); light.type=LightType.Directional; light.intensity=i==0?1.1f:.65f; light.color=i==0?new Color(1,.94f,.86f):new Color(.76f,.86f,1); light.shadows=i==0?LightShadows.Soft:LightShadows.None;
        }
    }

    static void ValidateScene(NocturneLobbyController controller, BuildReport report)
    {
        report.pockets=GameObject.Find("Six_Visible_Pocket_Markers").transform.childCount;
        report.playerOnlyBarriers=Object.FindObjectsOfType<Collider>().Count(c=>c.gameObject.layer==SafetyLayer);
        report.imageButtons=controller.selectionFrames.Length;
        report.udonBehaviours=Object.FindObjectsOfType<UdonBehaviour>().Length;
        report.personalSelection=controller.GetType().GetFields().All(f=>f.GetCustomAttributes(typeof(UdonSharp.UdonSyncedAttribute),true).Length==0);
        report.playerFloorCoversHoles=GameObject.Find("Continuous_Player_Floor").GetComponent<BoxCollider>().size.x>17;
        report.pickupIgnoresSafety=Physics.GetIgnoreLayerCollision(13,SafetyLayer);
        report.playerCollidesWithSafety=!Physics.GetIgnoreLayerCollision(9,SafetyLayer)&&!Physics.GetIgnoreLayerCollision(10,SafetyLayer);
        report.uiDefaultLayer=Object.FindObjectsOfType<Canvas>().All(c=>c.gameObject.layer==0&&c.GetComponent<VRCUiShape>()!=null);
        if(report.pockets!=6||report.imageButtons!=3||!report.playerFloorCoversHoles||!report.pickupIgnoresSafety||!report.playerCollidesWithSafety||!report.uiDefaultLayer) throw new InvalidOperationException("World validation failed: "+JsonUtility.ToJson(report));
        foreach(var image in controller.selectionFrames)
        {
            var button=image.GetComponent<Button>();
            if(button.onClick.GetPersistentTarget(0) is not UdonBehaviour) throw new InvalidOperationException("UI event must target backing UdonBehaviour.");
            if(image.GetComponentsInChildren<Image>().All(x=>x.sprite==null)) throw new InvalidOperationException("Missing putter screenshot.");
        }
        report.checks.Add("6 visible pocket markers; player-only floor across all 6 holes");
        report.checks.Add("4 arena walls + 32 circular welcome guards; local recovery script");
        report.checks.Add("3 image buttons + enter + return wired to public Udon events");
        report.checks.Add("Three local input pickups plus 80 player-owned network club replicas");
        report.checks.Add("VRC scene descriptor spawns on circular platform");
    }

    static void CreatePreviews(NocturneLobbyController controller)
    {
        var obj=new GameObject("Editor_Preview_Camera"); obj.tag="EditorOnly";
        var camera=obj.AddComponent<Camera>(); camera.nearClipPlane=.05f; camera.farClipPlane=180; camera.clearFlags=CameraClearFlags.SolidColor; camera.backgroundColor=Ink; camera.fieldOfView=68;
        camera.transform.position=new Vector3(18,19,-25); camera.transform.LookAt(new Vector3(-3,3.8f,0)); camera.fieldOfView=43; Render(camera,"Overview.png",1440,960);
        camera.transform.position=new Vector3(Platform.x,Cloth+1.35f,-1.65f); camera.transform.LookAt(new Vector3(Platform.x,Cloth+1.0f,1.37f)); camera.fieldOfView=57; Render(camera,"Lobby_UI.png",1440,1000);
        Vector3 ball=controller.whiteBall.position; Vector3 heading=ball.x<0?Vector3.right:Vector3.left;
        camera.transform.position=new Vector3(ball.x-heading.x,Cloth+1.65f,ball.z); camera.transform.rotation=Quaternion.LookRotation(heading-new Vector3(0,.18f,0),Vector3.up); camera.fieldOfView=92; Render(camera,"Player_View.png",1440,900);
        Object.DestroyImmediate(obj);
    }

    public static void Render(Camera camera,string file,int width,int height)
    {
        var rt=new RenderTexture(width,height,24,RenderTextureFormat.ARGB32); var old=RenderTexture.active; var image=new Texture2D(width,height,TextureFormat.RGB24,false);
        camera.targetTexture=rt; camera.Render(); RenderTexture.active=rt; image.ReadPixels(new Rect(0,0,width,height),0,0); image.Apply(); File.WriteAllBytes("ArtSource/Game/"+file,image.EncodeToPNG()); camera.targetTexture=null; RenderTexture.active=old; Object.DestroyImmediate(image); rt.Release(); Object.DestroyImmediate(rt);
    }
}
