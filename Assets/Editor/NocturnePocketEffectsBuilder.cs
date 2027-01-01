using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

public static class NocturnePocketEffectsBuilder
{
    const string Folder = "Assets/NocturneGame/Effects";
    public static void Configure(NocturneMatchState match)
    {
        Directory.CreateDirectory(Folder); AssetDatabase.Refresh();
        var material = AssetDatabase.LoadAssetAtPath<Material>(Folder + "/Pocket_Particles.mat");
        if (material == null)
        {
            material = new Material(Shader.Find("VRChat/Mobile/Particles/Alpha Blended"));
            AssetDatabase.CreateAsset(material, Folder + "/Pocket_Particles.mat");
        }
        Mesh star = Shape("Star", false), ring = Shape("Ring", true), cross = Shape("Cross", false);
        var root = new GameObject("Shared_Pocket_Particles").transform;
        match.victoryEffects = new ParticleSystem[6]; match.failureEffects = new ParticleSystem[6];
        for (int p = 0; p < 6; p++)
        {
            Vector3 position = new Vector3((p % 3 - 1) * 7.62f, NocturneGameBuilder.Cloth + .16f, p < 3 ? -3.81f : 3.81f);
            var victory = Burst("Pocket_" + p + "_Victory", root, position, material, star, 42, 1.7f, 2.3f, .12f,
                new Color(.15f,1f,.62f), new Color(1f,.77f,.15f));
            var halo = Burst("Golden_Halo", victory.transform, position, material, ring, 1, .7f, 0, 1,
                new Color(1f,.72f,.12f), new Color(1f,.88f,.3f));
            ConfigureRing(halo);
            var failure = Burst("Pocket_" + p + "_Failure", root, position, material, cross, 26, 1.1f, 1.45f, .12f,
                new Color(1f,.09f,.13f), new Color(1f,.35f,.12f));
            var warning = Burst("Red_Shockwave", failure.transform, position, material, ring, 1, .85f, 0, 1,
                new Color(1f,.1f,.18f), new Color(1f,.1f,.18f));
            ConfigureRing(warning);
            match.victoryEffects[p] = victory; match.failureEffects[p] = failure;
        }
        File.WriteAllText("ArtSource/Game/effects-build-report.json", "{\"pockets\":6,\"systems\":24,\"textures\":0,\"sharedMaterials\":1,\"maxParticlesPerPocket\":94,\"network\":\"authority events only; no late-join replay\"}");
    }
    static ParticleSystem Burst(string name, Transform parent, Vector3 position, Material material, Mesh mesh, int count,
        float lifetime, float speed, float size, Color first, Color second)
    {
        var obj = new GameObject(name); obj.transform.SetParent(parent, false);
        obj.transform.SetPositionAndRotation(position, Quaternion.Euler(-90,0,0));
        var ps = obj.AddComponent<ParticleSystem>(); ps.Stop(true,ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.playOnAwake = false; main.loop = false; main.duration = 2;
        main.startLifetime = new ParticleSystem.MinMaxCurve(lifetime*.7f,lifetime);
        main.startSpeed = new ParticleSystem.MinMaxCurve(speed*.55f,speed);
        main.startSize = new ParticleSystem.MinMaxCurve(size*.55f,size);
        main.startColor = new ParticleSystem.MinMaxGradient(first,second);
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = count+12; main.gravityModifier = .38f;
        main.cullingMode = ParticleSystemCullingMode.Automatic;
        main.startRotation = new ParticleSystem.MinMaxCurve(0,Mathf.PI*2);
        var emission = ps.emission; emission.rateOverTime = 0; emission.SetBursts(new[]{new ParticleSystem.Burst(0,(short)count)});
        var shape = ps.shape; shape.shapeType = ParticleSystemShapeType.Cone; shape.angle = 32; shape.radius = .13f;
        var fade = ps.colorOverLifetime; fade.enabled = true;
        var gradient = new Gradient();
        gradient.SetKeys(new[]{new GradientColorKey(Color.white,0),new GradientColorKey(Color.white,1)},
            new[]{new GradientAlphaKey(1,0),new GradientAlphaKey(1,.45f),new GradientAlphaKey(0,1)});
        fade.color = gradient;
        var spin = ps.rotationOverLifetime; spin.enabled = true; spin.z = new ParticleSystem.MinMaxCurve(-3,3);
        var renderer = ps.GetComponent<ParticleSystemRenderer>(); renderer.renderMode = ParticleSystemRenderMode.Mesh;
        renderer.mesh = mesh; renderer.sharedMaterial = material; renderer.alignment = ParticleSystemRenderSpace.View;
        renderer.shadowCastingMode = ShadowCastingMode.Off; renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off; renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        return ps;
    }
    static void ConfigureRing(ParticleSystem ps)
    {
        var main = ps.main; main.gravityModifier = 0; main.startRotation = 0; main.maxParticles = 1;
        var shape = ps.shape; shape.enabled = false;
        var spin = ps.rotationOverLifetime; spin.enabled = false;
        var size = ps.sizeOverLifetime; size.enabled = true; size.size = new ParticleSystem.MinMaxCurve(1,AnimationCurve.Linear(0,.18f,1,1.5f));
        ps.GetComponent<ParticleSystemRenderer>().alignment = ParticleSystemRenderSpace.World;
    }
    static Mesh Shape(string name, bool ring)
    {
        string path = Folder + "/" + name + ".asset";
        var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path); if (existing != null) return existing;
        var mesh = new Mesh { name = "Pocket_"+name };
        if (ring)
        {
            const int segments = 40;
            var vertices = new Vector3[segments*2]; var triangles = new int[segments*6];
            for (int i=0;i<segments;i++)
            {
                float angle=i*Mathf.PI*2/segments; Vector3 direction=new Vector3(Mathf.Cos(angle),0,Mathf.Sin(angle));
                vertices[i*2]=direction*.50f; vertices[i*2+1]=direction*.455f;
                int j=(i+1)%segments;
                triangles[i*6]=i*2; triangles[i*6+1]=j*2; triangles[i*6+2]=i*2+1;
                triangles[i*6+3]=i*2+1; triangles[i*6+4]=j*2; triangles[i*6+5]=j*2+1;
            }
            mesh.vertices=vertices; mesh.triangles=triangles;
        }
        else if (name == "Cross")
        {
            var vertices = new Vector3[8]; var triangles = new int[12];
            var bar = new[]{new Vector3(-.5f,-.085f,0),new Vector3(.5f,-.085f,0),new Vector3(.5f,.085f,0),new Vector3(-.5f,.085f,0)};
            for(int k=0;k<2;k++)
            {
                var rotation=Quaternion.Euler(0,0,k==0?45:-45);
                for(int i=0;i<4;i++) vertices[k*4+i]=rotation*bar[i];
                triangles[k*6]=k*4; triangles[k*6+1]=k*4+1; triangles[k*6+2]=k*4+2;
                triangles[k*6+3]=k*4; triangles[k*6+4]=k*4+2; triangles[k*6+5]=k*4+3;
            }
            mesh.vertices=vertices; mesh.triangles=triangles;
        }
        else
        {
            var vertices=new Vector3[11]; var triangles=new int[30];
            for(int i=0;i<10;i++)
            {
                float angle=i*Mathf.PI/5; float radius=i%2==0?.5f:.21f;
                vertices[i+1]=new Vector3(Mathf.Sin(angle)*radius,Mathf.Cos(angle)*radius,0);
                triangles[i*3]=0; triangles[i*3+1]=i+1; triangles[i*3+2]=(i+1)%10+1;
            }
            mesh.vertices=vertices; mesh.triangles=triangles;
        }
        mesh.RecalculateNormals(); mesh.RecalculateBounds(); AssetDatabase.CreateAsset(mesh,path); return mesh;
    }
}
