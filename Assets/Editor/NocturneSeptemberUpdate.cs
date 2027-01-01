using System;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UdonSharp;
using UdonSharpEditor;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using UnityEditor.Events;
using TMPro;

[InitializeOnLoad]
public static class NocturneSeptemberUpdate
{
    const string Request="ArtSource/Game/september-update.request";
    static NocturneSeptemberUpdate(){EditorApplication.update+=Tick;}
    static void Tick()
    {
        if(!File.Exists(Request)||EditorApplication.isCompiling||EditorApplication.isUpdating||EditorApplication.isPlayingOrWillChangePlaymode)return;
        var mode=File.ReadAllText(Request).Trim();File.Delete(Request);
        try{Run(mode);}catch(Exception e){File.WriteAllText("ArtSource/Game/september-update.txt",e.ToString());}
    }
    static string PathOf(Transform t){return t.parent==null?t.name:PathOf(t.parent)+"/"+t.name;}
    static void Run(string mode)
    {
        if(EditorSceneManager.GetActiveScene().path!=NocturneGameBuilder.ScenePath)throw new Exception("Unexpected scene");
        var golf=UnityEngine.Object.FindObjectOfType<NocturneGolfController>();var text=new StringBuilder();
        if(mode=="preview"){Preview(golf.tablet);return;}
        if(mode=="apply"){Apply(golf);return;}
        text.AppendLine("cloth="+golf.lobby.clothHeight);
        foreach(var c in UnityEngine.Object.FindObjectsOfType<Collider>(true))
        {
            if(!c.gameObject.scene.IsValid())continue;
            var p=c.transform.position;
            if(Mathf.Abs(p.x)<10&&Mathf.Abs(p.z)<6&&p.y>4&&p.y<7)
                text.AppendLine(PathOf(c.transform)+" "+c.GetType().Name+" enabled="+c.enabled+" trigger="+c.isTrigger+" layer="+c.gameObject.layer+" bounds="+c.bounds+" mesh="+(c is MeshCollider?((MeshCollider)c).sharedMesh?.name:""));
        }
        for(int i=0;i<golf.balls.Length;i++)text.AppendLine("BALL "+i+" radius="+golf.balls[i].GetComponent<SphereCollider>().radius+" scale="+golf.balls[i].transform.lossyScale+" visual="+golf.vr.ballVisuals[i].GetComponent<Renderer>().bounds+" home="+golf.ballHomes[i].position);
        var table=GameObject.Find("Giant_Billiard_x6");
        foreach(var m in table.GetComponentsInChildren<MeshFilter>(true))text.AppendLine("MESH "+PathOf(m.transform)+" bounds="+m.GetComponent<Renderer>()?.bounds+" submeshes="+m.sharedMesh.subMeshCount);
        foreach(var m in table.GetComponentsInChildren<MeshCollider>(true))
        {
            var mesh=m.sharedMesh;var v=mesh.vertices;var tris=mesh.triangles;int[] parent=Enumerable.Range(0,v.Length).ToArray();var weld=new System.Collections.Generic.Dictionary<Vector3Int,int>();
            for(int i=0;i<v.Length;i++){var key=Vector3Int.RoundToInt(v[i]*100000f);if(weld.TryGetValue(key,out int j))parent[Find(parent,i)]=Find(parent,j);else weld[key]=i;}
            for(int i=0;i<tris.Length;i+=3){parent[Find(parent,tris[i+1])]=Find(parent,tris[i]);parent[Find(parent,tris[i+2])]=Find(parent,tris[i]);}
            foreach(var group in Enumerable.Range(0,v.Length).GroupBy(i=>Find(parent,i)))
            {var b=new Bounds(m.transform.TransformPoint(v[group.First()]),Vector3.zero);foreach(var i in group)b.Encapsulate(m.transform.TransformPoint(v[i]));text.AppendLine("PART "+group.Key+" verts="+group.Count()+" bounds="+b.ToString("F5"));if(group.Key==5287||group.Key==4063)foreach(var p in group.Select(i=>m.transform.TransformPoint(v[i])).Distinct())text.AppendLine("POINT "+group.Key+" "+p.ToString("F5"));}
        }
        Physics.SyncTransforms();
        foreach(float x in new[]{0f,-7.62f,7.62f})foreach(float z in new[]{-3.81f,3.81f})
            foreach(var hit in Physics.RaycastAll(new Vector3(x,7,z),Vector3.down,4,~0,QueryTriggerInteraction.Ignore))text.AppendLine("POCKET "+x+","+z+" hit="+PathOf(hit.transform)+" point="+hit.point+" triangle="+hit.triangleIndex);
        File.WriteAllText("ArtSource/Game/september-inspect.txt",text.ToString());
    }
    static int Find(int[] p,int x){while(p[x]!=x){p[x]=p[p[x]];x=p[x];}return x;}
    static void Apply(NocturneGolfController golf)
    {
        var scene=EditorSceneManager.GetActiveScene();
        if(!EditorSceneManager.SaveScene(scene,"ArtSource/Game/Before_September30_"+DateTime.Now.ToString("yyyyMMdd_HHmmss")+".unity",true))throw new Exception("Backup failed");
        golf.ballRadius=.0427f;
        Vector3 center=Vector3.zero;float nearest=100;
        for(int i=1;i<16;i++){center+=golf.ballHomes[i].position;for(int j=i+1;j<16;j++)nearest=Mathf.Min(nearest,Vector3.Distance(golf.ballHomes[i].position,golf.ballHomes[j].position));}center/=15;
        float spread=Mathf.Max(1f,(golf.ballRadius*2+.001f)/nearest);
        for(int i=0;i<16;i++)
        {
            var sphere=golf.balls[i].GetComponent<SphereCollider>();sphere.radius=golf.ballRadius/sphere.transform.lossyScale.x;sphere.center=Vector3.zero;sphere.contactOffset=.001f;
            Vector3 p=golf.ballHomes[i].position;if(i>0)p=center+(p-center)*spread;p.y=golf.lobby.clothHeight+golf.ballRadius+.002f;
            golf.ballHomes[i].position=p;golf.balls[i].position=p;golf.balls[i].transform.position=p;
            EditorUtility.SetDirty(sphere);EditorUtility.SetDirty(golf.balls[i]);
        }
        foreach(var p in golf.lobby.putters)
        {
            var club=p.GetComponent<NocturnePutter>();club.maximumShaftFraction=2;
            UdonSharpEditorUtility.CopyProxyToUdon(club);EditorUtility.SetDirty(club);
        }
        // Enlarged culling bounds include the extended head, both locally and remotely.
        foreach(var skin in Resources.FindObjectsOfTypeAll<SkinnedMeshRenderer>().Where(r=>r.gameObject.scene==scene&&r.name=="Telescopic_Rig"))
        {var bounds=skin.sharedMesh.bounds;bounds.Encapsulate(bounds.min+Vector3.down);skin.localBounds=bounds;EditorUtility.SetDirty(skin);}
        var table=GameObject.Find("Giant_Billiard_x6").GetComponentInChildren<MeshCollider>();
        // Always derive the collision copy from the untouched render mesh.
        var original=table.GetComponent<MeshFilter>().sharedMesh;var v=original.vertices;var triangles=original.triangles;int[] parent=Enumerable.Range(0,v.Length).ToArray();
        var weld=new System.Collections.Generic.Dictionary<Vector3Int,int>();
        for(int i=0;i<v.Length;i++){var key=Vector3Int.RoundToInt(v[i]*100000f);if(weld.TryGetValue(key,out int j))parent[Find(parent,i)]=Find(parent,j);else weld[key]=i;}
        for(int i=0;i<triangles.Length;i+=3){parent[Find(parent,triangles[i+1])]=Find(parent,triangles[i]);parent[Find(parent,triangles[i+2])]=Find(parent,triangles[i]);}
        var removed=new System.Collections.Generic.HashSet<int>();int spots=0,pockets=0;
        foreach(var g in Enumerable.Range(0,v.Length).GroupBy(i=>Find(parent,i)))
        {
            var b=new Bounds(table.transform.TransformPoint(v[g.First()]),Vector3.zero);foreach(var i in g)b.Encapsulate(table.transform.TransformPoint(v[i]));
            bool spot=Mathf.Abs(b.center.y-(golf.lobby.clothHeight+.0012f))<.0002f&&b.size.x<.1f&&b.size.z<.1f;
            bool pocketFive=Mathf.Abs(b.center.x)<.1f&&b.center.z>3.7f&&b.center.z<4.3f&&b.size.x>1f&&b.size.x<1.6f&&b.size.y>.1f;
            if(spot||pocketFive){removed.Add(g.Key);if(spot)spots++;else pockets++;}
        }
        if(spots!=2||pockets!=2)throw new Exception("Unexpected spot/pocket geometry: "+spots+" / "+pockets);
        var kept=new System.Collections.Generic.List<int>();for(int i=0;i<triangles.Length;i+=3)if(!removed.Contains(Find(parent,triangles[i]))){kept.Add(triangles[i]);kept.Add(triangles[i+1]);kept.Add(triangles[i+2]);}
        var mesh=UnityEngine.Object.Instantiate(original);mesh.name="Table_Collision_No_Spots_Open_Pocket5";mesh.subMeshCount=1;mesh.triangles=kept.ToArray();
        const string meshPath="Assets/NocturneGame/Table_Collision_No_Spots.asset";var existing=AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
        if(existing==null){AssetDatabase.CreateAsset(mesh,meshPath);existing=mesh;}else{EditorUtility.CopySerialized(mesh,existing);UnityEngine.Object.DestroyImmediate(mesh);EditorUtility.SetDirty(existing);}
        table.sharedMesh=existing;EditorUtility.SetDirty(table);
        MakeAudio(golf);
        MakeTablet(golf.tablet);
        foreach(var b in new UdonSharpBehaviour[]{golf,golf.match,golf.vr,golf.tablet,golf.lobby}){UdonSharpEditorUtility.CopyProxyToUdon(b);EditorUtility.SetDirty(b);}
        UdonSharp.Compiler.UdonSharpCompilerV1.CompileSync();if(UdonSharpProgramAsset.AnyUdonSharpScriptHasError())throw new Exception("Udon compile error");
        AssetDatabase.SaveAssets();EditorSceneManager.MarkSceneDirty(scene);if(!EditorSceneManager.SaveScene(scene))throw new Exception("Save failed");
        File.WriteAllText("ArtSource/Game/september-update.txt","SUCCESS: full-size ball colliders; 2 spot collision components removed; pocket 5 rim/bowl collision removed; extended putters; local turn sound; VR tablet controls. Render models untouched.");
    }
    static void MakeAudio(NocturneGolfController golf)
    {
        const string path="Assets/NocturneGame/Turn_Notification.wav";
        if(!File.Exists(path))using(var writer=new BinaryWriter(File.Create(path)))
        {
            int count=22050;writer.Write(Encoding.ASCII.GetBytes("RIFF"));writer.Write(36+count*2);writer.Write(Encoding.ASCII.GetBytes("WAVEfmt "));writer.Write(16);writer.Write((short)1);writer.Write((short)1);writer.Write(44100);writer.Write(88200);writer.Write((short)2);writer.Write((short)16);writer.Write(Encoding.ASCII.GetBytes("data"));writer.Write(count*2);
            for(int i=0;i<count;i++){double time=i/44100.0;double local=time% .16;double frequency=time<.16?659.25:time<.32?830.61:987.77;double envelope=Math.Min(1,local/.008)*Math.Exp(-local*25);writer.Write((short)(Math.Sin(2*Math.PI*frequency*time)*envelope*9000));}
        }
        AssetDatabase.ImportAsset(path);var t=golf.vr.transform.Find("Local_Turn_Sound");if(t==null){t=new GameObject("Local_Turn_Sound").transform;t.SetParent(golf.vr.transform,false);}
        var source=t.GetComponent<AudioSource>();if(source==null)source=t.gameObject.AddComponent<AudioSource>();source.playOnAwake=false;source.loop=false;source.spatialBlend=0;source.volume=.45f;source.clip=AssetDatabase.LoadAssetAtPath<AudioClip>(path);golf.vr.turnSound=source;EditorUtility.SetDirty(source);
    }
    static Button Button(NocturneTablet t,string name,Transform parent,float x,float y,float width,float height,string caption,string method)
    {
        typeof(NocturneTabletSetup).GetField("font",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic).SetValue(null,t.turnLabel.font);
        return (Button)typeof(NocturneTabletSetup).GetMethod("Button",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic).Invoke(null,new object[]{name,parent,x,y,width,height,caption,t,method});
    }
    static void Event(GameObject go,EventTriggerType type,NocturneTablet tablet,string method)
    {
        var trigger=go.GetComponent<EventTrigger>();if(trigger==null)trigger=go.AddComponent<EventTrigger>();
        trigger.triggers.RemoveAll(e=>e.eventID==type);var entry=new EventTrigger.Entry{eventID=type};UnityEventTools.AddStringPersistentListener(entry.callback,UdonSharpEditorUtility.GetBackingUdonBehaviour(tablet).SendCustomEvent,method);trigger.triggers.Add(entry);
    }
    static void MakeTablet(NocturneTablet t)
    {
        var panel=t.tabletPanel;
        if(panel.Find("VR_Mode")==null)foreach(RectTransform child in panel)child.anchoredPosition+=Vector2.up*115;
        panel.sizeDelta=new Vector2(640,900);((BoxCollider)t.worldCollider).size=new Vector3(640,900,1);t.helpLabel.rectTransform.anchoredPosition=new Vector2(0,-416);
        var toggle=Button(t,"VR_Mode",panel,0,-199,580,42,"Tir VR : putter manuel","ToggleVRChargeMode");t.vrModeControl=toggle.gameObject;t.vrModeLabel=toggle.GetComponentInChildren<TextMeshProUGUI>();
        var old=panel.Find("VR_Charge_Panel");RectTransform box;if(old==null){box=new GameObject("VR_Charge_Panel",typeof(RectTransform)).GetComponent<RectTransform>();box.SetParent(panel,false);}else box=(RectTransform)old;
        box.anchoredPosition=new Vector2(0,-307);box.sizeDelta=new Vector2(590,156);t.vrShotPanel=box.gameObject;
        t.vrLockButton=Button(t,"Lock",box,0,47,580,40,"Verrouiller la visée","LockVRShot");
        t.vrChargeButton=Button(t,"Charge",box,0,-4,580,50,"Maintenir pour charger • relâcher pour tirer","CancelVRCharge");
        t.vrChargeButton.onClick=new Button.ButtonClickedEvent();t.vrPowerLabel=t.vrChargeButton.GetComponentInChildren<TextMeshProUGUI>();
        Event(t.vrChargeButton.gameObject,EventTriggerType.PointerDown,t,"BeginVRCharge");Event(t.vrChargeButton.gameObject,EventTriggerType.PointerUp,t,"ReleaseVRCharge");Event(t.vrChargeButton.gameObject,EventTriggerType.PointerExit,t,"CancelVRCharge");
        // A non-interactive slider provides immediate, readable power feedback.
        var meter=box.Find("Power");if(meter==null){meter=new GameObject("Power",typeof(RectTransform)).transform;meter.SetParent(box,false);}var rect=(RectTransform)meter;rect.anchoredPosition=new Vector2(0,-51);rect.sizeDelta=new Vector2(570,14);
        var bg=meter.GetComponent<Image>();if(bg==null)bg=meter.gameObject.AddComponent<Image>();bg.color=new Color(.1f,.2f,.2f);bg.raycastTarget=false;
        var fill=meter.Find("Fill");if(fill==null){fill=new GameObject("Fill",typeof(RectTransform)).transform;fill.SetParent(meter,false);}var image=fill.GetComponent<Image>();if(image==null)image=fill.gameObject.AddComponent<Image>();image.color=new Color(1,.72f,.2f);image.raycastTarget=false;((RectTransform)fill).sizeDelta=Vector2.zero;
        var slider=meter.GetComponent<Slider>();if(slider==null)slider=meter.gameObject.AddComponent<Slider>();slider.fillRect=(RectTransform)fill;slider.interactable=false;slider.minValue=0;slider.maxValue=1;t.vrPowerMeter=slider;
        t.vrChargeMode=false;t.vrModeControl.SetActive(false);t.vrShotPanel.SetActive(false);EditorUtility.SetDirty(t.worldCollider);
    }
    static void Preview(NocturneTablet t)
    {
        var go=new GameObject("Temporary_Tablet_Preview",typeof(RectTransform),typeof(Canvas));var camObject=new GameObject("Temporary_Preview_Camera");
        var rt=new RenderTexture(640,900,24);var image=new Texture2D(640,900,TextureFormat.RGB24,false);var previous=RenderTexture.active;
        try
        {
            var canvas=go.GetComponent<Canvas>();canvas.renderMode=RenderMode.WorldSpace;go.transform.localScale=Vector3.one*.001f;
            var panel=UnityEngine.Object.Instantiate(t.tabletPanel,go.transform,false);panel.gameObject.SetActive(true);panel.anchoredPosition=Vector2.zero;panel.Find("VR_Mode").gameObject.SetActive(true);panel.Find("VR_Charge_Panel").gameObject.SetActive(true);panel.Find("Placement").gameObject.SetActive(true);
            foreach(var child in go.GetComponentsInChildren<Transform>(true))child.gameObject.layer=30;
            var camera=camObject.AddComponent<Camera>();camera.transform.position=new Vector3(0,0,-2);camera.orthographic=true;camera.orthographicSize=.455f;camera.nearClipPlane=.01f;camera.farClipPlane=3;camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=Color.black;camera.cullingMask=1<<30;camera.targetTexture=rt;
            Canvas.ForceUpdateCanvases();camera.Render();RenderTexture.active=rt;image.ReadPixels(new Rect(0,0,640,900),0,0);image.Apply();File.WriteAllBytes("ArtSource/Game/tablet-vr-charge-preview.png",image.EncodeToPNG());
        }
        finally{RenderTexture.active=previous;UnityEngine.Object.DestroyImmediate(image);UnityEngine.Object.DestroyImmediate(rt);UnityEngine.Object.DestroyImmediate(go);UnityEngine.Object.DestroyImmediate(camObject);}
    }
}
