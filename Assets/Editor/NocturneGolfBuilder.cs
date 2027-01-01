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
using VRC.Udon;

public static class NocturneGolfBuilder
{
    const string Root = "Assets/NocturneGame";
    public const float Diameter = .0427f;
    static readonly Color Mint = new Color(.2f, .9f, .66f);
    static TMP_FontAsset font;
    [Serializable] public class Report
    {
        public int balls;
        public float diameter;
        public bool originalMaterialsPreserved, physicalBalls, synchronizedBalls, gripsConfigured, controlsWired;
    }

    public static void Configure(NocturneLobbyController lobby, TMP_FontAsset labelFont)
    {
        font = labelFont;
        ConfigureBallLayer();
        var golf = new GameObject("Golf_Stroke_Controller").AddUdonSharpComponent<NocturneGolfController>();
        lobby.golf = golf; golf.lobby = lobby;
        CreateBalls(golf);
        lobby.whiteBall = golf.balls[0].transform;
        for (int i = 0; i < lobby.putters.Length; i++) ConfigurePutter(lobby.putters[i], lobby.pickups[i], golf);
        var line = new GameObject("Personal_Aim_Line").AddComponent<LineRenderer>();
        line.positionCount = 2; line.useWorldSpace = true; line.widthMultiplier = .009f;
        string path = Root + "/Materials/Aim_Line.mat";
        var material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null) { material = new Material(Shader.Find("VRChat/Mobile/Particles/Alpha Blended")); AssetDatabase.CreateAsset(material, path); }
        line.sharedMaterial = material; line.enabled = false; golf.aimLine = line;
        CreateControls(golf);
        golf.actionButtons = golf.controls.GetComponentsInChildren<Button>(true);
        UdonSharpEditorUtility.CopyProxyToUdon(golf);
        EditorUtility.SetDirty(golf);
        Validate(golf);
    }

    static void ConfigureBallLayer()
    {
        var tags = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset")[0]);
        var entry = tags.FindProperty("layers").GetArrayElementAtIndex(23);
        if (!string.IsNullOrEmpty(entry.stringValue) && entry.stringValue != "NocturneGolfBalls") throw new InvalidOperationException("Layer 23 is already used.");
        entry.stringValue = "NocturneGolfBalls"; tags.ApplyModifiedPropertiesWithoutUndo();
        for (int i = 0; i < 32; i++) Physics.IgnoreLayerCollision(23, i, i == 9 || i == 10 || i == 13 || i == 22);
        var descriptor = UnityEngine.Object.FindObjectOfType<VRCSceneDescriptor>();
        var serialized = new SerializedObject(descriptor);
        var matrix = serialized.FindProperty("layerCollisionArr");
        matrix.arraySize = 1024;
        for (int a = 0; a < 32; a++) for (int b = 0; b < 32; b++) matrix.GetArrayElementAtIndex(a * 32 + b).boolValue = !Physics.GetIgnoreLayerCollision(a, b);
        serialized.ApplyModifiedPropertiesWithoutUndo();
    }

    static void CreateBalls(NocturneGolfController golf)
    {
        PrefabUtility.UnpackPrefabInstance(GameObject.Find("Giant_Billiard_x6"), PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
        var visuals = GameObject.Find("Giant_Billiard_x6").GetComponentsInChildren<MeshRenderer>()
            .Where(r => r.name.StartsWith("Ball_")).OrderBy(r => r.name).ToArray();
        if (visuals.Length != 16) throw new InvalidOperationException("Expected exactly 16 billiard balls, got " + visuals.Length);
        var root = new GameObject("MiniGolf_Balls_42_7mm").transform;
        var homes = new GameObject("Ball_Recovery_Positions").transform;
        golf.balls = new Rigidbody[16]; golf.ballSync = new VRCObjectSync[16]; golf.ballHomes = new Transform[16];
        Vector3 rackCenter = Vector3.zero;
        for (int i = 1; i < visuals.Length; i++) rackCenter += visuals[i].bounds.center;
        rackCenter /= 15;
        var physics = AssetDatabase.LoadAssetAtPath<PhysicMaterial>(Root + "/Materials/Golf_Ball_Physics.physicMaterial");
        if (physics == null) { physics = new PhysicMaterial("Golf_Ball_Physics"); AssetDatabase.CreateAsset(physics, Root + "/Materials/Golf_Ball_Physics.physicMaterial"); }
        physics.dynamicFriction = .04f; physics.staticFriction = .04f; physics.bounciness = .68f;
        physics.frictionCombine = PhysicMaterialCombine.Minimum; physics.bounceCombine = PhysicMaterialCombine.Maximum;
        EditorUtility.SetDirty(physics);
        for (int i = 0; i < visuals.Length; i++)
        {
            var renderer = visuals[i]; Vector3 originalCenter = renderer.bounds.center;
            float factor = Diameter / VisualDiameter(renderer);
            Vector3 position = i == 0 ? originalCenter : rackCenter + (originalCenter - rackCenter) * factor * 1.04f;
            position.y = NocturneGameBuilder.Cloth + Diameter * .5f + .002f;
            var ball = new GameObject("Golf_Ball_" + i.ToString("00")); ball.transform.SetParent(root); ball.transform.position = position; ball.layer = 23;
            // Reparent with world scale preserved, then shrink only the visual. UVs and materials are untouched.
            renderer.transform.SetParent(ball.transform, true);
            renderer.transform.localScale *= factor;
            renderer.transform.position += position - renderer.bounds.center;
            renderer.gameObject.layer = 23;
            var collider = ball.AddComponent<SphereCollider>(); collider.radius = Diameter * .5f; collider.sharedMaterial = physics;
            var body = ball.AddComponent<Rigidbody>(); body.mass = .046f; body.drag = .015f; body.angularDrag = .02f;
            body.maxAngularVelocity = 450; body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            body.interpolation = RigidbodyInterpolation.Interpolate; body.solverIterations = 12; body.solverVelocityIterations = 6;
            var sync = ball.AddComponent<VRCObjectSync>(); sync.AllowCollisionOwnershipTransfer = false;
            var home = new GameObject("Home_" + i.ToString("00")).transform; home.SetParent(homes); home.position = position;
            golf.balls[i] = body; golf.ballSync[i] = sync; golf.ballHomes[i] = home;
        }
    }

    static void ConfigurePutter(GameObject root, VRCPickup pickup, NocturneGolfController golf)
    {
        var putter = root.AddUdonSharpComponent<NocturnePutter>(); putter.golf = golf; putter.pickup = pickup;
        putter.grip = pickup.ExactGrip;
        putter.grip.localRotation = Quaternion.Euler(0, 0, -90);
        pickup.allowManipulationWhenEquipped = false; pickup.UseText = "E : verrouiller • F : charger / tirer";
        putter.visual = root.GetComponentsInChildren<MeshRenderer>(true)[0].transform;
        putter.visualRestRotation = putter.visual.localRotation;
        // Bounds of the bottom head, excluding the shaft and grip.
        var mesh = putter.visual.GetComponent<MeshFilter>().sharedMesh;
        var vertices = mesh.vertices.Select(v => root.transform.InverseTransformPoint(putter.visual.TransformPoint(v))).ToArray();
        float bottom = vertices.Min(v => v.y);
        var low = vertices.Where(v => v.y < bottom + .065f).ToArray();
        var bounds = new Bounds(low[0], Vector3.zero); foreach (var v in low) bounds.Encapsulate(v);
        var head = new GameObject("Stroke_Contact_Head").transform; head.SetParent(root.transform, false); head.localPosition = bounds.center;
        putter.head = head;
        UdonSharpEditorUtility.CopyProxyToUdon(putter); EditorUtility.SetDirty(putter);
    }

    static RectTransform Rect(string name, Transform parent, Vector2 position, Vector2 size)
    {
        var obj = new GameObject(name, typeof(RectTransform)); var rt = (RectTransform)obj.transform; rt.SetParent(parent, false);
        rt.anchoredPosition = position; rt.sizeDelta = size; return rt;
    }
    static TextMeshProUGUI Label(string name, Transform parent, string value, Vector2 pos, Vector2 size, float textSize, Color color)
    {
        var label = Rect(name, parent, pos, size).gameObject.AddComponent<TextMeshProUGUI>(); label.font = font;
        label.text = value; label.fontSize = textSize; label.color = color; label.alignment = TextAlignmentOptions.Center; label.raycastTarget = false; return label;
    }
    static void Button(string name, Transform parent, Vector2 pos, Vector2 size, string label, NocturneGolfController golf, string method)
    {
        var rect = Rect(name, parent, pos, size); var image = rect.gameObject.AddComponent<Image>(); image.color = Mint;
        var button = rect.gameObject.AddComponent<Button>(); button.targetGraphic = image; button.navigation = new Navigation { mode = Navigation.Mode.None };
        UnityEventTools.AddStringPersistentListener(button.onClick, UdonSharpEditorUtility.GetBackingUdonBehaviour(golf).SendCustomEvent, method);
        Label(name + "_Label", rect, label, Vector2.zero, size - Vector2.one * 6, 23, new Color(.02f,.05f,.06f));
    }
    static void CreateControls(NocturneGolfController golf)
    {
        var rt = Rect("Golf_Controls", null, Vector2.zero, new Vector2(700, 410));
        rt.position = golf.balls[0].position + new Vector3(0,.75f,-.85f); rt.localScale = Vector3.one * .0018f;
        var canvas = rt.gameObject.AddComponent<Canvas>(); canvas.renderMode = RenderMode.WorldSpace;
        rt.gameObject.AddComponent<CanvasScaler>(); rt.gameObject.AddComponent<GraphicRaycaster>(); rt.gameObject.AddComponent<VRCUiShape>();
        var collider = rt.gameObject.AddComponent<BoxCollider>(); collider.size = new Vector3(700,410,4); collider.center = new Vector3(0,0,2);
        var background = Rect("Golf_Background", rt, Vector2.zero, rt.sizeDelta).gameObject.AddComponent<Image>(); background.color = new Color(.025f,.05f,.065f,.98f); background.raycastTarget = false;
        Label("Golf_Title", rt, "À VOUS DE JOUER", new Vector2(0,169), new Vector2(670,38), 27, Mint);
        golf.statusLabel = Label("Golf_Status", rt, "Prenez le putter • Visez la cible", new Vector2(0,121), new Vector2(675,48), 21, Color.white);
        Button("Lock_Direction_Button", rt, new Vector2(-130,56), new Vector2(390,58), "Verrouiller / libérer  [E]", golf, "ToggleDirectionLock");
        Button("Recover_Cue_Button", rt, new Vector2(215,56), new Vector2(225,58), "Replacer blanche", golf, "RecoverCueBall");
        var desktop = Rect("Desktop_Shot_Buttons", rt, new Vector2(0,-58), new Vector2(690,140));
        golf.desktopButtons = desktop.gameObject;
        golf.powerLabel = Label("Shot_Power", desktop, "PUISSANCE  35 %", new Vector2(0,43), new Vector2(410,35), 23, Color.white);
        Button("Less_Power_Button", desktop, new Vector2(-283,-16), new Vector2(76,65), "−", golf, "LessPower");
        Button("Desktop_Shoot_Button", desktop, new Vector2(0,-16), new Vector2(454,65), "TIRER  [F]", golf, "ShootDesktop");
        Button("More_Power_Button", desktop, new Vector2(283,-16), new Vector2(76,65), "+", golf, "MorePower");
        Label("Golf_Help", rt, "PC : maintenez F pour doser, relâchez pour tirer.\nVR : gâchette pour verrouiller, frappez avec le poignet.", new Vector2(0,-163), new Vector2(676,65), 18, new Color(.7f,.8f,.83f));
        golf.controls = rt; rt.gameObject.SetActive(false);
    }

    static void Validate(NocturneGolfController golf)
    {
        var material = AssetDatabase.LoadAssetAtPath<Material>("Assets/Billiard_Nocturne/Materials/Nocturne_Balls_Atlas.mat");
        var report = new Report { balls = golf.balls.Length, diameter = Diameter };
        report.originalMaterialsPreserved = golf.balls.All(b => b.GetComponentInChildren<Renderer>().sharedMaterial == material);
        report.physicalBalls = golf.balls.All(b => Mathf.Abs(b.GetComponent<SphereCollider>().radius * 2 - Diameter) < .0001f && Mathf.Abs(VisualDiameter(b.GetComponentInChildren<Renderer>()) - Diameter) < .0001f);
        report.synchronizedBalls = golf.ballSync.All(s => s != null);
        report.gripsConfigured = golf.lobby.putters.All(p => p.GetComponent<NocturnePutter>().head != null);
        report.controlsWired = golf.controls.GetComponentsInChildren<Button>(true).All(b => b.onClick.GetPersistentTarget(0) is UdonBehaviour);
        File.WriteAllText("ArtSource/Game/golf-build-report.json", JsonUtility.ToJson(report, true));
        if (!report.originalMaterialsPreserved || !report.physicalBalls || !report.synchronizedBalls || !report.gripsConfigured || !report.controlsWired)
            throw new InvalidOperationException("Golf setup validation failed.");
    }

    public static float VisualDiameter(Renderer renderer)
    {
        var mesh = renderer.GetComponent<MeshFilter>().sharedMesh;
        return 2f * mesh.vertices.Max(v => renderer.transform.TransformVector(v - mesh.bounds.center).magnitude);
    }
}
