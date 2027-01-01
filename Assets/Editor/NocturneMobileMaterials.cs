using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEngine;

public static class NocturneMobileMaterials
{
    public static readonly string[] Roots = { "Assets/Billiard_Nocturne", "Assets/MiniGolf_Putters", "Assets/NocturneGame" };
    [Serializable] public class Report
    {
        public bool success;
        public List<string> materials = new List<string>();
        public List<string> textures = new List<string>();
        public string detail = "Original albedo, normal and metallic/smoothness textures retained. Android/iOS ASTC 6x6 overrides; original assets preserved.";
    }
    public static void Configure()
    {
        var report=new Report();
        var lite=Shader.Find("Nocturne/Mobile/Surface");
        var particles=Shader.Find("VRChat/Mobile/Particles/Alpha Blended");
        var fontShader=Shader.Find("TextMeshPro/Mobile/Distance Field");
        if(lite==null||particles==null||fontShader==null) throw new InvalidOperationException("Required mobile SDK shaders are missing.");
        foreach(string guid in AssetDatabase.FindAssets("t:Material",Roots))
        {
            string path=AssetDatabase.GUIDToAssetPath(guid);
            var mat=AssetDatabase.LoadAssetAtPath<Material>(path);
            if(mat==null) continue;
            if(mat.shader.name=="Standard")
            {
                Backup(path);
                bool mapped=mat.GetTexture("_MetallicGlossMap")!=null;
                float gloss=mapped?mat.GetFloat("_GlossMapScale"):mat.GetFloat("_Glossiness");
                float metal=mapped?1:mat.GetFloat("_Metallic");
                mat.shader=lite; mat.shaderKeywords=Array.Empty<string>();
                mat.SetFloat("_Metallic",metal); mat.SetFloat("_Glossiness",gloss);
            }
            else if(mat.shader.name=="Sprites/Default"||mat.shader.name=="Nocturne/Pocket Particles")
            { Backup(path); mat.shader=particles; mat.shaderKeywords=Array.Empty<string>(); }
            if(mat.shader.name=="VRChat/Mobile/Standard Lite"||mat.shader==lite)
            { mat.shader=lite; mat.shaderKeywords=Array.Empty<string>(); }
            EditorUtility.SetDirty(mat); report.materials.Add(path+" : "+mat.shader.name);
        }
        var font=AssetDatabase.LoadAssetAtPath<TMP_FontAsset>("Assets/NocturneGame/Fonts/Nocturne_Lato.asset");
        if(font!=null) { font.material.shader=fontShader; EditorUtility.SetDirty(font.material); EditorUtility.SetDirty(font); }
        foreach(string guid in AssetDatabase.FindAssets("t:Texture2D",Roots))
        {
            string path=AssetDatabase.GUIDToAssetPath(guid);
            var importer=AssetImporter.GetAtPath(path) as TextureImporter;
            if(importer==null) continue;
            bool changed=false;
            foreach(string platform in new[]{"Android","iPhone"})
            {
                var setting=importer.GetPlatformTextureSettings(platform);
                int maxSize=Mathf.Min(importer.maxTextureSize,2048);
                if(setting.overridden&&setting.format==TextureImporterFormat.ASTC_6x6&&setting.maxTextureSize==maxSize) continue;
                Backup(path+".meta");
                setting.name=platform; setting.overridden=true; setting.maxTextureSize=maxSize;
                setting.format=TextureImporterFormat.ASTC_6x6; setting.compressionQuality=80; setting.crunchedCompression=false;
                importer.SetPlatformTextureSettings(setting); changed=true;
            }
            if(changed) importer.SaveAndReimport();
            report.textures.Add(path);
        }
        AssetDatabase.SaveAssets();
        report.success=true; File.WriteAllText("ArtSource/Game/mobile-materials-report.json",JsonUtility.ToJson(report,true));
    }
    static void Backup(string path)
    {
        string target="ArtSource/Game/Before_Mobile_Materials/"+path;
        if(File.Exists(target)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(target)); File.Copy(path,target);
    }
}
