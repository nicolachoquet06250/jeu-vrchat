using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

// Local shader/texture bundles only. Does not upload or publish the world.
[InitializeOnLoad]
public static class NocturneMobileBuildVerification
{
    const string Request="ArtSource/Game/mobile-build.request";
    static bool running;
    [Serializable] public class PlatformResult { public string platform, bundle, error; public bool success; public long bytes; }
    [Serializable] public class Report { public bool success; public string scope="Native Android/iOS material, texture and font asset bundle compilation; no physical-device or published-world test"; public string stage,error; public List<PlatformResult> platforms=new List<PlatformResult>(); }
    static NocturneMobileBuildVerification() { EditorApplication.update+=Tick; }
    static void Save(Report report) { File.WriteAllText("ArtSource/Game/mobile-build-report.json",JsonUtility.ToJson(report,true)); }
    static void Tick()
    {
        if(running||!File.Exists(Request)||EditorApplication.isPlayingOrWillChangePlaymode||EditorApplication.isCompiling||EditorApplication.isUpdating) return;
        if(File.Exists("ArtSource/Game/build.request")||File.Exists("ArtSource/Game/test.request")||File.Exists("ArtSource/Game/multiplayer-test.request")) return;
        running=true; var report=new Report();
        try
        {
            var paths=AssetDatabase.FindAssets("t:Material",NocturneMobileMaterials.Roots).Select(AssetDatabase.GUIDToAssetPath).Distinct().ToList();
            paths.Add("Assets/NocturneGame/Fonts/Nocturne_Lato.asset");
            paths=paths.Distinct().ToList();
            foreach(var target in new[]{BuildTarget.Android,BuildTarget.iOS})
            {
                report.stage="Compiling "+target; Save(report);
                var result=new PlatformResult { platform=target.ToString() }; report.platforms.Add(result);
                try
                {
                    string dir="ArtSource/Game/MobileBuilds/"+target; Directory.CreateDirectory(dir);
                    var manifest=BuildPipeline.BuildAssetBundles(dir,new[]{new AssetBundleBuild { assetBundleName="nocturne-mobile-materials",assetNames=paths.ToArray() }},BuildAssetBundleOptions.ForceRebuildAssetBundle|BuildAssetBundleOptions.ChunkBasedCompression,target);
                    result.bundle=dir+"/nocturne-mobile-materials";
                    result.success=manifest!=null&&File.Exists(result.bundle);
                    if(result.success) result.bytes=new FileInfo(result.bundle).Length;
                    else result.error="Unity did not produce the requested material bundle; inspect the editor log.";
                }
                catch(Exception error) { result.error=error.ToString(); }
                Save(report);
            }
            report.success=report.platforms.Count==2&&report.platforms.All(p=>p.success);
            report.stage="Complete";
        }
        catch(Exception error) { report.error=error.ToString(); }
        finally { Save(report); File.Delete(Request); running=false; Debug.Log("NOCTURNE_MOBILE_BUILD_"+(report.success?"SUCCESS":"FAILED")); }
    }
}
