using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

// Explicitly invoked import command; no automatic changes on editor startup.
public static class NocturneModelImport
{
    const string TableDir = "Assets/Billiard_Nocturne";
    const string PutterDir = "Assets/MiniGolf_Putters";
    const string ScenePath = "Assets/Scenes/Nocturne_Models.unity";
    static readonly string[] PutterNames = { "Putter_01_Classic", "Putter_02_Mallet", "Putter_03_Arcade" };

    [Serializable] public class ModelResult
    {
        public string path;
        public int meshes, triangles, renderers;
        public Vector3 dimensions;
        public bool materialsAssigned, normalMapAssigned;
    }
    [Serializable] public class ImportReport
    {
        public bool success;
        public string unityVersion, scene, preview, error;
        public List<ModelResult> models = new List<ModelResult>();
        public List<string> prefabs = new List<string>();
        public List<string> warnings = new List<string>();
    }

    static string OutputDir => Path.GetFullPath("ArtSource/Unity");

    // An explicit one-shot request file repeats visual QA after a source-mesh fix.
    [InitializeOnLoadMethod]
    static void ResumeRequestedPreview()
    {
        if (!File.Exists(Path.Combine(OutputDir, "refresh-preview.request"))) return;
        Debug.Log("NOCTURNE_PREVIEW_REQUEST_ACCEPTED");
        EditorApplication.delayCall += RefreshRequestedPreview;
    }

    static void RefreshRequestedPreview()
    {
        if (EditorApplication.isCompiling || EditorApplication.isUpdating)
        {
            EditorApplication.delayCall += RefreshRequestedPreview;
            return;
        }
        string request = Path.Combine(OutputDir, "refresh-preview.request");
        if (!File.Exists(request)) return;
        try
        {
            AssetDatabase.ImportAsset(TableDir + "/Billiard_Nocturne_Table.fbx", ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
            if (EditorSceneManager.GetActiveScene().path != ScenePath)
                throw new InvalidOperationException("Open the Nocturne preview scene before requesting its render.");
            var cameraObject = GameObject.Find("Presentation_Camera");
            if (cameraObject == null) throw new InvalidOperationException("Preview camera not found.");
            RenderPreview(cameraObject.GetComponent<Camera>(), "ArtSource/Unity/Nocturne_Unity_Preview.png");
            var reportPath = Path.Combine(OutputDir, "import-report.json");
            var report = JsonUtility.FromJson<ImportReport>(File.ReadAllText(reportPath));
            var material = AssetDatabase.LoadAssetAtPath<Material>(TableDir + "/Materials/Nocturne_Table_Atlas.mat");
            report.models[0] = CheckModel(TableDir + "/Billiard_Nocturne_Table.fbx", 3424, 1, material, true);
            File.WriteAllText(reportPath, JsonUtility.ToJson(report, true));
            File.Delete(request);
            File.WriteAllText(Path.Combine(OutputDir, "preview-refreshed.txt"), "OK");
            Debug.Log("NOCTURNE_PREVIEW_REFRESHED");
        }
        catch (Exception exception) { Debug.LogException(exception); }
    }

    [MenuItem("Tools/Nocturne/Import billiard and putters")]
    public static void Run()
    {
        Directory.CreateDirectory(OutputDir);
        var report = new ImportReport { unityVersion = Application.unityVersion, scene = ScenePath };
        try
        {
            // Protect any unsaved scene if this menu command is used later.
            for (int i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
                if (UnityEngine.SceneManagement.SceneManager.GetSceneAt(i).isDirty)
                    throw new InvalidOperationException("Save the current scene before running the Nocturne import command.");

            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            ConfigureTextures(TableDir);
            ConfigureTextures(PutterDir);
            Material tableMat = ConfigureMaterial(TableDir, "Nocturne_Table_Atlas", "Table", false);
            Material ballMat = ConfigureMaterial(TableDir, "Nocturne_Balls_Atlas", "Balls", true);
            Material putterMat = ConfigureMaterial(PutterDir, "Nocturne_Putters_Atlas", "Putters", false);

            string tablePath = TableDir + "/Billiard_Nocturne_Table.fbx";
            string ballsPath = TableDir + "/Billiard_Nocturne_Balls.fbx";
            ConfigureModel(tablePath, tableMat);
            ConfigureModel(ballsPath, ballMat);
            report.models.Add(CheckModel(tablePath, 3424, 1, tableMat, true));
            report.models.Add(CheckModel(ballsPath, 3584, 16, ballMat, false));
            foreach (string name in PutterNames)
            {
                string path = PutterDir + "/" + name + ".fbx";
                ConfigureModel(path, putterMat);
                report.models.Add(CheckModel(path, name.Contains("Mallet") ? 708 : 632, 1, putterMat, true));
            }

            Directory.CreateDirectory(TableDir + "/Prefabs");
            Directory.CreateDirectory(PutterDir + "/Prefabs");
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var billiard = new GameObject("Billiard_Nocturne");
            var table = InstantiateModel(tablePath, billiard.transform);
            table.name = "Table";
            var balls = InstantiateModel(ballsPath, billiard.transform);
            balls.name = "Balls";
            SavePrefab(billiard, TableDir + "/Prefabs/Billiard_Nocturne.prefab", report);
            SavePrefab(table, TableDir + "/Prefabs/Billiard_Nocturne_Table.prefab", report);
            SavePrefab(balls, TableDir + "/Prefabs/Billiard_Nocturne_Balls.prefab", report);

            for (int i = 0; i < PutterNames.Length; i++)
            {
                var putter = InstantiateModel(PutterDir + "/" + PutterNames[i] + ".fbx", null);
                putter.name = PutterNames[i];
                SavePrefab(putter, PutterDir + "/Prefabs/" + PutterNames[i] + ".prefab", report);
                // Prefab origin remains at the grip. Raise the origin to stand the head on the floor.
                putter.transform.position = new Vector3(2.0f + i * .27f, .7695f, -.30f + i * .32f);
            }

            Camera camera = CreateStudio();
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene, ScenePath)) throw new IOException("Could not save " + ScenePath);
            AssetDatabase.SaveAssets();
            report.preview = "ArtSource/Unity/Nocturne_Unity_Preview.png";
            RenderPreview(camera, report.preview);
            Selection.activeGameObject = billiard;
            if (SceneView.lastActiveSceneView != null)
                SceneView.lastActiveSceneView.LookAt(new Vector3(.65f, .5f, 0), Quaternion.Euler(28, -35, 0), 4.2f);
            report.success = true;
            Debug.Log("NOCTURNE_IMPORT_SUCCESS: five FBX models, six prefabs, materials and preview scene validated.");
        }
        catch (Exception exception)
        {
            report.error = exception.ToString();
            Debug.LogException(exception);
        }
        File.WriteAllText(Path.Combine(OutputDir, "import-report.json"), JsonUtility.ToJson(report, true));
    }

    static void ConfigureTextures(string dir)
    {
        foreach (string file in Directory.GetFiles(dir + "/Textures", "*.png"))
        {
            string path = file.Replace('\\', '/');
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null) throw new IOException("Missing texture importer: " + path);
            bool normal = path.Contains("_Normal");
            importer.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            importer.convertToNormalmap = false;
            importer.sRGBTexture = path.Contains("BaseColor");
            importer.alphaSource = TextureImporterAlphaSource.FromInput;
            importer.alphaIsTransparency = false;
            importer.mipmapEnabled = true;
            importer.streamingMipmaps = true;
            importer.isReadable = false;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.filterMode = FilterMode.Trilinear;
            importer.anisoLevel = 4;
            importer.maxTextureSize = path.Contains("Putters_") || path.Contains("Balls_") ? 1024 : 2048;
            importer.textureCompression = TextureImporterCompression.CompressedHQ;
            importer.SaveAndReimport();
        }
    }

    static Material ConfigureMaterial(string dir, string name, string prefix, bool balls)
    {
        string path = dir + "/Materials/" + name + ".mat";
        var material = AssetDatabase.LoadAssetAtPath<Material>(path);
        var shader = Shader.Find("Nocturne/Mobile/Surface");
        if (shader == null) throw new InvalidOperationException("Nocturne mobile surface shader unavailable.");
        if (material == null)
        {
            Directory.CreateDirectory(dir + "/Materials");
            material = new Material(shader);
            AssetDatabase.CreateAsset(material, path);
        }
        material.shader = shader;
        material.name = name;
        material.color = Color.white;
        material.SetTexture("_MainTex", LoadTexture(dir, prefix + "_BaseColor"));
        material.SetFloat("_Glossiness", balls ? .81f : 1f);
        material.SetFloat("_Metallic", balls ? 0 : 1);
        material.shaderKeywords = Array.Empty<string>();
        material.SetFloat("_BumpScale", 1);
        material.enableInstancing = true;
        if (!balls)
        {
            material.SetTexture("_BumpMap", LoadTexture(dir, prefix + "_Normal"));
            material.SetTexture("_MetallicGlossMap", LoadTexture(dir, prefix + "_MetallicSmoothness"));
        }
        EditorUtility.SetDirty(material);
        AssetDatabase.SaveAssets();
        return material;
    }

    static Texture2D LoadTexture(string dir, string name)
    {
        string path = dir + "/Textures/" + name + ".png";
        var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        if (texture == null) throw new IOException("Missing texture " + path);
        return texture;
    }

    static void ConfigureModel(string path, Material material)
    {
        var importer = AssetImporter.GetAtPath(path) as ModelImporter;
        if (importer == null) throw new IOException("Missing FBX " + path);
        importer.globalScale = 1;
        importer.useFileScale = true;
        importer.importAnimation = false;
        importer.importCameras = false;
        importer.importLights = false;
        importer.importBlendShapes = false;
        importer.addCollider = false;
        importer.isReadable = false;
        importer.importNormals = ModelImporterNormals.Import;
        importer.importTangents = ModelImporterTangents.CalculateMikk;
        importer.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
        importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), material.name), material);
        importer.SaveAndReimport();
    }

    static ModelResult CheckModel(string path, int expectedTriangles, int expectedMeshes, Material material, bool normal)
    {
        var root = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (root == null) throw new IOException("Model did not import: " + path);
        var meshes = root.GetComponentsInChildren<MeshFilter>(true);
        var renderers = root.GetComponentsInChildren<MeshRenderer>(true);
        var result = new ModelResult { path = path, meshes = meshes.Length, renderers = renderers.Length, materialsAssigned = true, normalMapAssigned = material.GetTexture("_BumpMap") != null };
        Bounds bounds = new Bounds();
        bool first = true;
        foreach (var meshFilter in meshes)
        {
            Mesh mesh = meshFilter.sharedMesh;
            if (mesh == null) throw new InvalidOperationException("Missing mesh: " + path);
            for (int i = 0; i < mesh.subMeshCount; i++) result.triangles += (int)mesh.GetIndexCount(i) / 3;
        }
        foreach (var renderer in renderers)
        {
            if (first) { bounds = renderer.bounds; first = false; } else bounds.Encapsulate(renderer.bounds);
            foreach (var assigned in renderer.sharedMaterials)
                if (assigned != material) result.materialsAssigned = false;
        }
        result.dimensions = bounds.size;
        if (result.triangles != expectedTriangles || result.meshes != expectedMeshes || !result.materialsAssigned || (normal && !result.normalMapAssigned))
            throw new InvalidOperationException("Imported model verification failed: " + JsonUtility.ToJson(result));
        if (path.Contains("_Table") && (Mathf.Abs(bounds.size.x - 2.94f) > .01f || Mathf.Abs(bounds.size.y - .8715f) > .01f))
            throw new InvalidOperationException("Table scale is incorrect: " + bounds.size);
        if (path.Contains("Putter_") && (bounds.size.y < .87f || bounds.size.y > .89f || root.transform.localPosition.sqrMagnitude > .000001f))
            throw new InvalidOperationException("Putter scale/pivot is incorrect: " + path);
        return result;
    }

    static GameObject InstantiateModel(string path, Transform parent)
    {
        var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        var root = (GameObject)PrefabUtility.InstantiatePrefab(asset);
        if (parent != null) root.transform.SetParent(parent, false);
        return root;
    }

    static void SavePrefab(GameObject root, string path, ImportReport report)
    {
        bool success;
        PrefabUtility.SaveAsPrefabAsset(root, path, out success);
        if (!success) throw new IOException("Could not save prefab " + path);
        report.prefabs.Add(path);
    }

    static Camera CreateStudio()
    {
        var studio = new GameObject("Presentation");
        var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
        ground.name = "Presentation_Floor";
        ground.transform.SetParent(studio.transform);
        ground.transform.position = new Vector3(0, -.003f, 0);
        ground.transform.localScale = new Vector3(2, 1, 2);
        Object.DestroyImmediate(ground.GetComponent<Collider>());
        const string groundPath = "Assets/Scenes/Nocturne_Preview_Floor.mat";
        var groundMat = AssetDatabase.LoadAssetAtPath<Material>(groundPath);
        if (groundMat == null)
        {
            groundMat = new Material(Shader.Find("Standard"));
            AssetDatabase.CreateAsset(groundMat, groundPath);
        }
        groundMat.color = new Color(.075f, .10f, .12f);
        groundMat.SetFloat("_Glossiness", .15f);
        EditorUtility.SetDirty(groundMat);
        ground.GetComponent<Renderer>().sharedMaterial = groundMat;
        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = new Color(.55f, .61f, .70f);
        RenderSettings.ambientEquatorColor = new Color(.25f, .29f, .34f);
        RenderSettings.ambientGroundColor = new Color(.13f, .15f, .17f);
        RenderSettings.skybox = null;
        CreateLight(studio.transform, "Key", new Vector3(48, -35, 0), 1.2f, new Color(1, .93f, .84f), true);
        CreateLight(studio.transform, "Fill", new Vector3(38, 135, 0), .65f, new Color(.73f, .84f, 1), false);
        var obj = new GameObject("Presentation_Camera");
        obj.transform.SetParent(studio.transform);
        var camera = obj.AddComponent<Camera>();
        camera.transform.position = new Vector3(4.7f, 3.5f, -5.3f);
        camera.transform.LookAt(new Vector3(.55f, .45f, 0));
        camera.orthographic = true;
        camera.orthographicSize = 1.7f;
        camera.nearClipPlane = .03f;
        camera.farClipPlane = 100;
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(.07f, .09f, .12f);
        camera.allowHDR = false;
        return camera;
    }

    static void CreateLight(Transform parent, string name, Vector3 rotation, float intensity, Color color, bool shadows)
    {
        var obj = new GameObject(name);
        obj.transform.SetParent(parent);
        obj.transform.rotation = Quaternion.Euler(rotation);
        var light = obj.AddComponent<Light>();
        light.type = LightType.Directional;
        light.intensity = intensity;
        light.color = color;
        light.shadows = shadows ? LightShadows.Soft : LightShadows.None;
    }

    static void RenderPreview(Camera camera, string path)
    {
        var target = new RenderTexture(1440, 1080, 24, RenderTextureFormat.ARGB32);
        var prior = RenderTexture.active;
        var priorTarget = camera.targetTexture;
        var image = new Texture2D(1440, 1080, TextureFormat.RGB24, false);
        try
        {
            camera.targetTexture = target;
            camera.Render();
            RenderTexture.active = target;
            image.ReadPixels(new Rect(0, 0, 1440, 1080), 0, 0);
            image.Apply();
            File.WriteAllBytes(Path.GetFullPath(path), image.EncodeToPNG());
        }
        finally
        {
            camera.targetTexture = priorTarget;
            RenderTexture.active = prior;
            Object.DestroyImmediate(image);
            target.Release();
            Object.DestroyImmediate(target);
        }
    }
}
