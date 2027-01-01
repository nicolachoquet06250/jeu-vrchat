using System;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using UdonSharpEditor;
using VRC.SDK3.Components;

[InitializeOnLoad]
public static class NocturneArcadeGameplayUpdate
{
    const string Request="ArtSource/Game/arcade-gameplay-update.request";
    static NocturneArcadeGameplayUpdate(){EditorApplication.update+=Tick;}
    static void Tick()
    {
        if(!File.Exists(Request)||EditorApplication.isPlayingOrWillChangePlaymode||EditorApplication.isCompiling||EditorApplication.isUpdating)return;
        string mode=File.ReadAllText(Request).Trim(); File.Delete(Request);
        try
        {
            var text=new StringBuilder();
            var golf=UnityEngine.Object.FindObjectOfType<NocturneGolfController>();
            if(mode=="apply") Apply(golf);
            for(int i=0;i<16;i++) foreach(var r in golf.balls[i].GetComponentsInChildren<Renderer>(true))
                text.AppendLine(i+" "+r.name+" static="+GameObjectUtility.GetStaticEditorFlags(r.gameObject)+" staticBatch="+r.isPartOfStaticBatch+" body="+golf.balls[i].position.ToString("F4")+" visual="+r.bounds.center.ToString("F4")+" parent="+r.transform.parent.name);
            var code=UnityEngine.Object.FindObjectOfType<NocturneKonamiCode>();
            text.AppendLine("Konami pos="+code.transform.position+" rot="+code.transform.eulerAngles+" font="+code.status.font+" celebrations="+code.celebration.Length);
            foreach(var audio in UnityEngine.Object.FindObjectsOfType<UdonSharp.Examples.Utilities.WorldAudioSettings>())text.AppendLine("AUDIO "+audio.name+" far="+audio.voiceFar);
            File.WriteAllText("ArtSource/Game/arcade-gameplay-inspection.txt",text.ToString());
        }
        catch(Exception e){File.WriteAllText("ArtSource/Game/arcade-gameplay-error.txt",e.ToString());Debug.LogException(e);}
    }
    static void Apply(NocturneGolfController golf)
    {
        var scene=EditorSceneManager.GetActiveScene();
        if(scene.path!=NocturneGameBuilder.ScenePath) throw new Exception("Unexpected scene");
        string backup="ArtSource/Game/Before_Arcade_Setup_"+DateTime.Now.ToString("yyyyMMdd_HHmmss")+".unity";
        if(!EditorSceneManager.SaveScene(scene,backup,true))throw new Exception("Scene backup failed");
        var code=UnityEngine.Object.FindObjectOfType<NocturneKonamiCode>();
        Undo.RecordObject(code.transform,"Face Konami panel into room");
        code.transform.SetPositionAndRotation(new Vector3(0,8.6f,26.65f),Quaternion.identity);
        code.GetComponent<VRCUiShape>().AllowFocusView=true;
        var box=code.GetComponent<BoxCollider>(); box.center=Vector3.zero; box.size=new Vector3(1800,620,8);
        code.transform.Find("Hint").GetComponent<TextMeshProUGUI>().text="↑ ↑ ↓ ↓ ← → ← → B A   •   PC : clavier   •   VR / mobile : boutons";
        string[] labels={"↑","↑","↓","↓","←","→","←","→","B","A"};
        for(int i=0;i<10;i++)
        {
            var button=code.transform.Find("Key_"+i);
            button.GetComponentInChildren<TextMeshProUGUI>().text=labels[i];
            button.GetComponentInChildren<TextMeshProUGUI>().fontSize=42;
        }
        var fx=GameObject.Find("Nocturne_Retro_Fever_FX");
        if(fx==null){fx=new GameObject("Nocturne_Retro_Fever_FX");Undo.RegisterCreatedObjectUndo(fx,"Create arcade effects");}
        const string matPath="Assets/NocturneGame/Materials/Retro_Fever_Particles.mat";
        var material=AssetDatabase.LoadAssetAtPath<Material>(matPath);
        if(material==null){material=new Material(Shader.Find("Nocturne/Pocket Particles"));AssetDatabase.CreateAsset(material,matPath);}
        code.celebration=new ParticleSystem[4];
        for(int i=0;i<4;i++)
        {
            var child=fx.transform.Find("Pixel_Confetti_"+i);
            if(child==null){var go=new GameObject("Pixel_Confetti_"+i);go.transform.SetParent(fx.transform);child=go.transform;}
            child.position=new Vector3(i%2==0?-6:6,8.5f,i<2?-3:3); child.rotation=Quaternion.Euler(-90,0,0);
            var ps=child.GetComponent<ParticleSystem>();if(ps==null)ps=child.gameObject.AddComponent<ParticleSystem>();
            ps.Stop(true,ParticleSystemStopBehavior.StopEmittingAndClear);
            var main=ps.main;main.playOnAwake=false;main.loop=true;main.duration=30;main.maxParticles=50;main.startLifetime=new ParticleSystem.MinMaxCurve(1.8f,2.8f);
            main.startSpeed=new ParticleSystem.MinMaxCurve(.6f,1.8f);main.startSize=new ParticleSystem.MinMaxCurve(.035f,.085f);main.gravityModifier=.28f;main.simulationSpace=ParticleSystemSimulationSpace.World;
            main.startColor=new ParticleSystem.MinMaxGradient(new Color(1,.75f,.1f),new Color(.1f,1,.8f));
            var emission=ps.emission;emission.rateOverTime=12;
            var shape=ps.shape;shape.shapeType=ParticleSystemShapeType.Cone;shape.angle=42;shape.radius=.65f;
            var rotation=ps.rotationOverLifetime;rotation.enabled=true;rotation.z=new ParticleSystem.MinMaxCurve(-3,3);
            var colors=ps.colorOverLifetime;colors.enabled=true;var gradient=new Gradient();gradient.SetKeys(new[]{new GradientColorKey(Color.white,0),new GradientColorKey(new Color(.8f,.4f,1),1)},new[]{new GradientAlphaKey(1,0),new GradientAlphaKey(1,.65f),new GradientAlphaKey(0,1)});colors.color=gradient;
            var renderer=ps.GetComponent<ParticleSystemRenderer>();renderer.sharedMaterial=material;renderer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;renderer.receiveShadows=false;
            code.celebration[i]=ps;
        }
        foreach(var light in code.discoLights){light.shadows=LightShadows.None;light.intensity=0;}
        var sound=fx.GetComponent<AudioSource>();if(sound==null)sound=fx.AddComponent<AudioSource>();
        sound.playOnAwake=false;sound.loop=false;sound.spatialBlend=0;sound.volume=.22f; sound.clip=Jingle();code.jingle=sound;
        UdonSharpEditorUtility.CopyProxyToUdon(code);EditorUtility.SetDirty(code);
        EditorSceneManager.MarkSceneDirty(scene);
        if(!EditorSceneManager.SaveScene(scene))throw new Exception("Could not save arcade setup");
        File.WriteAllText("ArtSource/Game/arcade-gameplay-update-result.txt","SUCCESS: inward-facing cross-device Konami buttons, synchronized 30-second Retro Fever, 200-particle cap, original 8-bit jingle. Backup: "+backup);
    }
    static AudioClip Jingle()
    {
        const string path="Assets/NocturneGame/Retro_Fever_Jingle.wav";const int rate=22050;
        int[] notes={72,76,79,84,79,76,74,77,81,86,81,77,79,83,86,91};
        int count=(int)((notes.Length*.14+.4)*rate);
        using(var file=new BinaryWriter(File.Open(path,FileMode.Create)))
        {
            file.Write(Encoding.ASCII.GetBytes("RIFF"));file.Write(36+count*2);file.Write(Encoding.ASCII.GetBytes("WAVEfmt "));file.Write(16);file.Write((short)1);file.Write((short)1);file.Write(rate);file.Write(rate*2);file.Write((short)2);file.Write((short)16);file.Write(Encoding.ASCII.GetBytes("data"));file.Write(count*2);
            for(int i=0;i<count;i++)
            {
                double t=(double)i/rate;int n=(int)(t/.14);double sample=0;
                if(n<notes.Length){double local=t-n*.14;double f=440*Math.Pow(2,(notes[n]-69)/12.0);double envelope=Math.Min(1,local/.008)*Math.Max(0,1-local/.14);sample=.45*envelope*(Math.Sin(t*f*2*Math.PI)+.2*Math.Sin(t*f*6*Math.PI));}
                file.Write((short)(sample*short.MaxValue));
            }
        }
        AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceSynchronousImport);return AssetDatabase.LoadAssetAtPath<AudioClip>(path);
    }
}
