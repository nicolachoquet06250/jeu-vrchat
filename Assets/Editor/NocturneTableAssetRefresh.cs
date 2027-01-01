#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using System.IO;
using System.Linq;
static class NocturneTableAssetRefresh
{
    // Explicit menu command only: recompiling gameplay scripts must never replace
    // the user's manually restored table or reset its scene transform/materials.
    [MenuItem("Nocturne/Repair visible billiard table")]
    static void Repair()
    {
        var importer = AssetImporter.GetAtPath("Assets/Billiard_Nocturne/Billiard_Nocturne_Table.fbx") as ModelImporter;
        if (importer != null && (Mathf.Abs(importer.globalScale - 1f) > 0.01f || importer.useFileScale))
        {
            importer.globalScale = 1f;
            importer.useFileScale = false;
            importer.SaveAndReimport();
            Debug.Log("NOCTURNE_TABLE_SCALE_IMPORT_SET_1");
            return;
        }
        AssetDatabase.ImportAsset("Assets/Billiard_Nocturne/Billiard_Nocturne_Table.fbx", ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
        var root = GameObject.Find("Giant_Billiard_x6");
        var asset = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Billiard_Nocturne/Billiard_Nocturne_Table.fbx");
        if (root == null || asset == null) { Debug.LogError("NOCTURNE_TABLE_REPAIR_FAILED"); return; }
        var sourceFilter = asset.GetComponentInChildren<MeshFilter>();
        if (sourceFilter == null || sourceFilter.sharedMesh == null) { Debug.LogError("NOCTURNE_TABLE_REPAIR_FAILED_NO_MESH"); return; }
        var table = root.transform.Find("Table");
        if (table == null) {
            var instance = Object.Instantiate(asset, root.transform);
            instance.name = "Table";
            instance.transform.localPosition = Vector3.zero;
            instance.transform.localRotation = Quaternion.identity;
            instance.transform.localScale = Vector3.one;
            table = instance.transform;
        }
        var filter = table.GetComponent<MeshFilter>() ?? table.gameObject.AddComponent<MeshFilter>();
        var renderer = table.GetComponent<MeshRenderer>() ?? table.gameObject.AddComponent<MeshRenderer>();
        filter.sharedMesh = sourceFilter.sharedMesh;
        var sourceRenderer = sourceFilter.GetComponent<MeshRenderer>();
        if (sourceRenderer != null) renderer.sharedMaterials = sourceRenderer.sharedMaterials;
        var collider = table.GetComponent<MeshCollider>() ?? table.gameObject.AddComponent<MeshCollider>();
        collider.sharedMesh = null;
        collider.sharedMesh = sourceFilter.sharedMesh;
        table.localPosition = Vector3.zero;
        table.localRotation = Quaternion.Euler(-90f, 0f, 0f);
        table.localScale = Vector3.one;
        string meshGuid = ""; long meshLocalId = 0; AssetDatabase.TryGetGUIDAndLocalFileIdentifier(sourceFilter.sharedMesh, out meshGuid, out meshLocalId);
        var report = string.Join("\n", root.GetComponentsInChildren<MeshFilter>(true).Select(m => m.name + "|" + (m.sharedMesh ? m.sharedMesh.name : "NULL") + "|" + (m.sharedMesh ? m.sharedMesh.vertexCount.ToString() : "0") + "|" + (m.sharedMesh ? m.sharedMesh.bounds.size.ToString() : "zero"))) + "\nassetGuid=" + meshGuid + " localId=" + meshLocalId;
        File.WriteAllText("ArtSource/Unity/table-runtime-report.txt", "root=" + root.transform.position + " scale=" + root.transform.localScale + "\n" + report);
        EditorSceneManager.MarkSceneDirty(root.scene);
        EditorSceneManager.SaveScene(root.scene);
        AssetDatabase.SaveAssets();
        Debug.Log("NOCTURNE_TABLE_IMPORTED_CORRECT_VERSION: " + sourceFilter.sharedMesh.name + " bounds=" + sourceFilter.sharedMesh.bounds.size);
    }
}
#endif
// scale verification

// run final assignment








