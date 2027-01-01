using System;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

// Explicit scoreboard layout maintenance, independent of scene/model builders.
[InitializeOnLoad]
public static class NocturneScoreboardLayoutUpdate
{
    const string Request="ArtSource/Game/scoreboard-layout.request";
    static NocturneScoreboardLayoutUpdate() { EditorApplication.update+=Tick; }
    static void Tick()
    {
        if(!File.Exists(Request)||EditorApplication.isPlayingOrWillChangePlaymode||EditorApplication.isCompiling||EditorApplication.isUpdating) return;
        string mode=File.ReadAllText(Request).Trim(); File.Delete(Request);
        try
        {
            if(EditorSceneManager.GetActiveScene().path!=NocturneGameBuilder.ScenePath) throw new Exception("Unexpected active scene");
            var text=new StringBuilder();
            var boards=UnityEngine.Object.FindObjectsOfType<NocturneScoreboard>();
            if(mode=="apply")
            {
                string backup="ArtSource/Game/Before_Scoreboard_Layout_"+DateTime.Now.ToString("yyyyMMdd_HHmmss")+".unity";
                if(!EditorSceneManager.SaveScene(boards[0].gameObject.scene,backup,true)) throw new Exception("Backup failed");
                text.AppendLine("Backup: "+backup);
                foreach(var board in boards) Configure(board);
                Canvas.ForceUpdateCanvases();
                foreach(var board in boards) Validate(board);
                EditorSceneManager.MarkSceneDirty(boards[0].gameObject.scene);
                if(!EditorSceneManager.SaveScene(boards[0].gameObject.scene)) throw new Exception("Scene save failed");
            }
            foreach(var board in boards)
            {
                text.AppendLine(board.name);
                foreach(var rt in board.GetComponentsInChildren<RectTransform>(true))
                    if(rt.name=="Next_Rack"||rt.name=="Force_Next_Turn"||rt.name=="Reposition_Cue"||rt.name=="Placement"||rt.name=="Position"||rt.name=="Confirm"||rt.name=="Cancel"||rt.name=="Rules"||rt.name=="Focus_Fit_Content")
                        text.AppendLine(rt.name+" parent="+rt.parent.name+" pos="+rt.anchoredPosition+" size="+rt.rect.size+" scale="+rt.localScale);
                PreviewStates(board,mode=="apply"?"after":"before");
            }
            File.WriteAllText("ArtSource/Game/scoreboard-layout-inspection.txt",text.ToString());
        }
        catch(Exception e) { File.WriteAllText("ArtSource/Game/scoreboard-layout-error.txt",e.ToString()); Debug.LogException(e); }
    }
    static RectTransform Find(Transform root,string name) { return root.GetComponentsInChildren<RectTransform>(true).First(r=>r.name==name); }
    static void Rect(RectTransform rect,float x,float y,float width,float height)
    {
        Undo.RecordObject(rect,"Scoreboard footer layout");
        rect.anchorMin=rect.anchorMax=rect.pivot=new Vector2(.5f,.5f);
        rect.anchoredPosition=new Vector2(x,y); rect.sizeDelta=new Vector2(width,height); rect.localScale=Vector3.one;
    }
    static void Label(TextMeshProUGUI label,string text,float font,Color color)
    {
        Undo.RecordObject(label,"Scoreboard footer typography");
        if(text!=null) label.text=text;
        label.fontSize=font; label.enableAutoSizing=true; label.fontSizeMax=font; label.fontSizeMin=font-2;
        label.color=color; label.alignment=TextAlignmentOptions.Center; label.raycastTarget=false;
    }
    static void ButtonStyle(RectTransform rect,float x,float y,float w,string title,Color fill,Color ink)
    {
        Rect(rect,x,y,w,64);
        var image=rect.GetComponent<Image>(); Undo.RecordObject(image,"Scoreboard action color"); image.color=fill;
        var label=rect.GetComponentInChildren<TextMeshProUGUI>(true); Rect(label.rectTransform,0,0,w-28,52); Label(label,title,28,ink);
    }
    static void Panel(Transform parent,string name,Vector2 pos,Vector2 size,Color color)
    {
        var child=parent.Find(name) as RectTransform;
        if(child==null) { var go=new GameObject(name,typeof(RectTransform),typeof(Image)); Undo.RegisterCreatedObjectUndo(go,"Scoreboard footer panel"); child=go.GetComponent<RectTransform>(); child.SetParent(parent,false); }
        Rect(child,pos.x,pos.y,size.x,size.y);
        var image=child.GetComponent<Image>(); Undo.RecordObject(image,"Scoreboard footer panel"); image.color=color; image.raycastTarget=false;
        var background=parent.Find("Background");
        child.SetSiblingIndex(background==null?0:background.GetSiblingIndex()+1);
    }
    static void Configure(NocturneScoreboard board)
    {
        var root=board.transform; var content=Find(root,"Focus_Fit_Content");
        var mint=new Color(.23f,.91f,.69f); var ink=new Color(.025f,.065f,.065f);
        Rect(Find(root,"Previous_Page"),-865,-256,350,42);
        Rect(Find(root,"Next_Page"),865,-256,350,42);
        Rect(board.pageLabel.rectTransform,0,-256,1270,42); Label(board.pageLabel,null,25,new Color(.68f,.79f,.80f));
        foreach(string name in new[]{"Previous_Page","Next_Page"})
        {
            var label=Find(root,name).GetComponentInChildren<TextMeshProUGUI>(true);
            Rect(label.rectTransform,0,0,330,38); Label(label,null,25,ink);
        }
        ButtonStyle((RectTransform)board.newGameButton.transform,-710,-320,660,"Nouvelle partie",new Color(.95f,.69f,.32f),new Color(.13f,.075f,.025f));
        ButtonStyle(Find(root,"Reposition_Cue"),0,-320,660,"Replacer la blanche",mint,ink);
        ButtonStyle((RectTransform)board.forceNextTurnButton.transform,710,-320,660,"Master : joueur suivant",new Color(.13f,.22f,.25f),new Color(.83f,.91f,.92f));
        Panel(content,"Footer_Divider",new Vector2(0,-227),new Vector2(2080,2),new Color(.19f,.34f,.36f));
        Panel(content,"Footer_Context_Background",new Vector2(0,-440),new Vector2(2100,148),new Color(.04f,.085f,.10f));
        var placement=Find(root,"Placement"); Rect(placement,0,-440,2100,148);
        var constraint=Find(placement,"Constraint").GetComponent<TextMeshProUGUI>();
        Rect(constraint.rectTransform,0,44,2010,34); Label(constraint,null,25,mint);
        var slider=Find(placement,"Position"); Rect(slider,-340,-18,1340,48);
        Rect(Find(slider,"Track"),0,0,1300,12); Rect(Find(slider,"Handle_Area"),0,0,1260,0);
        ButtonStyle(Find(placement,"Confirm"),535,-18,280,"Valider",mint,ink);
        ButtonStyle(Find(placement,"Cancel"),865,-18,280,"Annuler",new Color(.17f,.24f,.27f),Color.white);
        var rules=Find(root,"Rules").GetComponent<TextMeshProUGUI>();
        Rect(rules.rectTransform,0,-440,2000,116);
        Label(rules,"COLORÉE : POINTS + REJOUER   •   BLANCHE : 2 COUPS AU SUIVANT   •   NOIRE : DÉFAITE\nLe bonus disparaît dès qu’une colorée est empochée. Seul le joueur actif peut tirer.",25,new Color(.72f,.83f,.84f));
    }
    public static void Validate(NocturneScoreboard board)
    {
        // Compare in the same canvas frame: nested controls and focus scaling
        // used to hide overlaps when only anchoredPosition was inspected.
        var names=new[]{"Previous_Page","Next_Page","Next_Rack","Reposition_Cue","Force_Next_Turn","Position","Confirm","Cancel"};
        var rects=names.Select(n=>Find(board.transform,n)).ToArray();
        for(int i=0;i<rects.Length;i++)
        {
            var a=BoundsInBoard(board,rects[i]); var area=((RectTransform)board.transform).rect;
            if(!area.Contains(a.min)||!area.Contains(a.max)) throw new Exception("Control outside board: "+rects[i].name);
            for(int j=i+1;j<rects.Length;j++) if(a.Overlaps(BoundsInBoard(board,rects[j]))) throw new Exception("Controls overlap: "+rects[i].name+" / "+rects[j].name);
        }
    }
    static Rect BoundsInBoard(NocturneScoreboard board,RectTransform rect)
    {
        var corners=new Vector3[4]; rect.GetWorldCorners(corners);
        var a=board.transform.InverseTransformPoint(corners[0]); var b=board.transform.InverseTransformPoint(corners[2]);
        return UnityEngine.Rect.MinMaxRect(a.x,a.y,b.x,b.y);
    }
    static void PreviewStates(NocturneScoreboard board,string suffix)
    {
        var controls=Find(board.transform,"VR_Cue_Controls").gameObject; var placement=Find(board.transform,"Placement").gameObject;
        var rules=Find(board.transform,"Rules").gameObject; var master=board.forceNextTurnButton.gameObject;
        bool c=controls.activeSelf,p=placement.activeSelf,r=rules.activeSelf,m=master.activeSelf;
        try
        {
            controls.SetActive(true); master.SetActive(true); placement.SetActive(false); rules.SetActive(true); Preview(board,suffix+"_normal");
            placement.SetActive(true); rules.SetActive(false); Preview(board,suffix+"_placement");
        }
        finally { controls.SetActive(c); placement.SetActive(p); rules.SetActive(r); master.SetActive(m); }
    }
    public static void Preview(NocturneScoreboard board,string suffix)
    {
        var go=new GameObject("Scoreboard_Layout_Preview_Camera"); RenderTexture target=null; Texture2D texture=null;
        try
        {
            Canvas.ForceUpdateCanvases();
            var camera=go.AddComponent<Camera>(); camera.orthographic=true;
            var root=(RectTransform)board.transform;
            camera.orthographicSize=root.rect.height*root.lossyScale.y*.52f;
            camera.transform.SetPositionAndRotation(root.position-root.forward*.2f,root.rotation);
            camera.nearClipPlane=.01f; camera.farClipPlane=.4f; camera.clearFlags=CameraClearFlags.SolidColor; camera.backgroundColor=new Color(.015f,.025f,.035f);
            target=new RenderTexture(1760,848,24); camera.targetTexture=target; camera.Render();
            var previous=RenderTexture.active; RenderTexture.active=target;
            texture=new Texture2D(1760,848,TextureFormat.RGB24,false); texture.ReadPixels(new Rect(0,0,1760,848),0,0); texture.Apply(); RenderTexture.active=previous;
            File.WriteAllBytes("ArtSource/Game/"+board.name+"_"+suffix+".png",texture.EncodeToPNG());
        }
        finally
        {
            if(target!=null) UnityEngine.Object.DestroyImmediate(target);
            if(texture!=null) UnityEngine.Object.DestroyImmediate(texture);
            UnityEngine.Object.DestroyImmediate(go);
        }
    }
}
