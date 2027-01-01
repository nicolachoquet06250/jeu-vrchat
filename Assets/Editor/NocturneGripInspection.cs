using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

// Read-only inspection of the existing pickup meshes; never imports or saves a scene.
[InitializeOnLoad]
public static class NocturneGripInspection
{
    const string Request = "ArtSource/Game/grip-inspect.request";
    static NocturneGripInspection() { EditorApplication.update += Inspect; }
    static void Inspect()
    {
        if (!File.Exists(Request) || EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating || BuildPipeline.isBuildingPlayer) return;
        File.Delete(Request);
        var text = new StringBuilder();
        foreach (var p in Resources.FindObjectsOfTypeAll<NocturnePutter>().Where(p => p.gameObject.scene.IsValid()))
        {
            text.AppendLine(p.name + " head=" + p.head.localPosition.ToString("F5") + " visual=" + p.visual.localRotation);
            var mesh = p.visual.GetComponent<MeshFilter>().sharedMesh;
            var vertices = mesh.vertices.Select(v => p.transform.InverseTransformPoint(p.visual.TransformPoint(v))).ToArray();
            var scale=p.transform.lossyScale;
            text.AppendLine("VERTICAL HEIGHT="+((vertices.Max(v=>v.y)-vertices.Min(v=>v.y))*Mathf.Abs(scale.y)).ToString("F6")+" bottom="+vertices.Min(v=>v.y).ToString("F6")+" top="+vertices.Max(v=>v.y).ToString("F6")+" worldScale="+scale.ToString("F6"));
            foreach (float y in new[] { -.09f, -.06f, -.03f, 0f, .04f, .08f })
            {
                var slice = vertices.Where(v => Mathf.Abs(v.y-y) < .02f).ToArray();
                if (slice.Length > 0) text.AppendLine("y="+y+" center="+new Vector3(slice.Average(v=>v.x),slice.Average(v=>v.y),slice.Average(v=>v.z)).ToString("F5"));
            }
        }
        File.WriteAllText("ArtSource/Game/grip-inspect.txt",text.ToString());
    }
}
