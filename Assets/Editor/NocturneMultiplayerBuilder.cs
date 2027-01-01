using System;
using System.IO;
using TMPro;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.Events;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Components;

public static class NocturneMultiplayerBuilder
{
    const string Root = "Assets/NocturneGame";
    static TMP_FontAsset font;
    static Color mint = new Color(.2f,.9f,.66f);
    public static void Configure(NocturneLobbyController lobby, TMP_FontAsset sourceFont)
    {
        font = sourceFont;
        var match = new GameObject("Network_Match_And_Scores").AddUdonSharpComponent<NocturneMatchState>();
        lobby.match = match; match.lobby = lobby; match.golf = lobby.golf; lobby.golf.match = match;
        var pool = new GameObject("Network_Player_Putters").transform;
        match.clubReplicas = new NocturneClubReplica[80];
        string[] models = { "Putter_01_Classic", "Putter_02_Mallet", "Putter_03_Arcade" };
        for (int i = 0; i < match.clubReplicas.Length; i++)
        {
            var root = new GameObject("Player_Putter_Slot_" + i.ToString("00")); root.transform.SetParent(pool, false);
            var replica = root.AddUdonSharpComponent<NocturneClubReplica>(); replica.match = match; replica.slot = i;
            replica.poseRoot = new GameObject("Network_Pose").transform; replica.poseRoot.SetParent(root.transform, false);
            replica.variants = new GameObject[3];
            for (int m = 0; m < 3; m++)
            {
                var variant = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/MiniGolf_Putters/Prefabs/" + models[m] + ".prefab"));
                variant.transform.SetParent(replica.poseRoot, false); variant.SetActive(false); replica.variants[m] = variant;
            }
            match.clubReplicas[i] = replica;
            UdonSharpEditorUtility.CopyProxyToUdon(replica);
        }
        for (int i = 0; i < 2; i++) BuildScoreboard(match, i);
        NocturnePocketEffectsBuilder.Configure(match);
        for (int i = 0; i < lobby.golf.balls.Length; i++)
        {
            var contact = lobby.golf.balls[i].gameObject.AddUdonSharpComponent<NocturneBallContact>();
            contact.match = match; contact.ballIndex = i; UdonSharpEditorUtility.CopyProxyToUdon(contact);
        }
        UdonSharpEditorUtility.CopyProxyToUdon(match);
        UdonSharpEditorUtility.CopyProxyToUdon(lobby.golf);
        File.WriteAllText("ArtSource/Game/multiplayer-build-report.json", "{\"replicaSlots\":80,\"variantsPerPlayer\":3,\"scoreboards\":2,\"cardsPerPage\":8,\"authority\":\"single owner\",\"scoreMode\":\"numbered colors except black; scratch grants two shots; black is immediate defeat\"}");
    }

    static RectTransform Rect(string name, Transform parent, Vector2 pos, Vector2 size)
    {
        var rt = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>(); rt.SetParent(parent, false);
        rt.anchoredPosition = pos; rt.sizeDelta = size; return rt;
    }
    static Image Panel(string name, Transform parent, Vector2 pos, Vector2 size, Color color)
    { var image = Rect(name,parent,pos,size).gameObject.AddComponent<Image>(); image.color = color; image.raycastTarget = false; return image; }
    static TextMeshProUGUI Text(string name, Transform parent, Vector2 pos, Vector2 size, string content, float textSize, Color color)
    {
        var text = Rect(name,parent,pos,size).gameObject.AddComponent<TextMeshProUGUI>(); text.font = font; text.text = content;
        text.fontSize = textSize; text.color = color; text.alignment = TextAlignmentOptions.Center; text.raycastTarget = false;
        text.enableAutoSizing = true; text.fontSizeMin = textSize * .6f; text.fontSizeMax = textSize; return text;
    }
    static void Action(string name, Transform parent, Vector2 pos, Vector2 size, string label, UdonSharp.UdonSharpBehaviour target, string callback)
    {
        var image = Panel(name,parent,pos,size,mint); image.raycastTarget = true;
        var button = image.gameObject.AddComponent<Button>(); button.targetGraphic = image;
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        UnityEventTools.AddStringPersistentListener(button.onClick, UdonSharpEditorUtility.GetBackingUdonBehaviour(target).SendCustomEvent, callback);
        Text("Label", image.transform,Vector2.zero,size-Vector2.one*8,label,30,new Color(.02f,.05f,.06f));
    }
    static void BuildScoreboard(NocturneMatchState match, int side)
    {
        var rt = Rect("Scoreboard_" + (side == 0 ? "North" : "South"), null, Vector2.zero, new Vector2(2200,1060));
        rt.position = new Vector3(0,7.4f,side == 0 ? 5.75f : -5.75f); rt.rotation = Quaternion.Euler(0,side == 0 ? 0 : 180,0); rt.localScale = Vector3.one*.0028f;
        rt.gameObject.AddComponent<Canvas>().renderMode = RenderMode.WorldSpace;
        rt.gameObject.AddComponent<CanvasScaler>(); var raycaster=rt.gameObject.AddComponent<GraphicRaycaster>(); raycaster.ignoreReversedGraphics=false; rt.gameObject.AddComponent<VRCUiShape>();
        var box = rt.gameObject.AddComponent<BoxCollider>(); box.size = new Vector3(2200,1060,5); box.center = new Vector3(0,0,2.5f);
        var board = rt.gameObject.AddUdonSharpComponent<NocturneScoreboard>(); board.match = match;
        Panel("Background", rt,Vector2.zero,rt.sizeDelta,new Color(.025f,.05f,.065f));
        Text("Title",rt,new Vector2(0,463),new Vector2(2080,75),"BILLARD MINI-GOLF  /  SCORES",57,mint);
        board.turnLabel = Text("Current_Turn",rt,new Vector2(0,393),new Vector2(2080,52),"EN ATTENTE DE JOUEURS",40,new Color(1f,.72f,.2f));
        board.turnLabel.richText = false;
        board.header = Text("Round_Status",rt,new Vector2(0,334),new Vector2(2080,44),"Entrez sur le billard pour jouer",27,Color.white);
        board.header.richText = false;
        board.cards = new GameObject[8]; board.names = new TextMeshProUGUI[8]; board.scores = new TextMeshProUGUI[8]; board.details = new TextMeshProUGUI[8]; board.frames = new Image[8];
        for (int i=0;i<8;i++)
        {
            Vector2 pos = new Vector2((i%4-1.5f)*525, i<4?182:-88);
            var frame = Panel("Player_Card_"+i,rt,pos,new Vector2(495,246),mint); board.cards[i]=frame.gameObject; board.frames[i]=frame;
            Panel("Inside",frame.transform,Vector2.zero,new Vector2(487,238),new Color(.04f,.075f,.09f));
            board.names[i]=Text("Player_Name",frame.transform,new Vector2(0,64),new Vector2(455,60),"PSEUDO",40,Color.white); board.names[i].richText=false;
            board.scores[i]=Text("Player_Points",frame.transform,new Vector2(0,-6),new Vector2(455,72),"0 POINT",56,mint);
            board.details[i]=Text("Player_Model",frame.transform,new Vector2(0,-84),new Vector2(455,45),"Putter : Classique",24,new Color(.7f,.8f,.84f));
        }
        board.emptyLabel=Text("No_Players",rt,new Vector2(0,40),new Vector2(2040,190),"Aucun joueur sur le billard\nChoisissez votre putter puis entrez dans le jeu",46,Color.white);
        board.pageLabel=Text("Page",rt,new Vector2(0,-274),new Vector2(1200,52),"0 JOUEUR SUR LE BILLARD",29,mint);
        Action("Previous_Page",rt,new Vector2(-850,-274),new Vector2(380,58),"Page précédente",board,"_PreviousPage");
        Action("Next_Page",rt,new Vector2(850,-274),new Vector2(380,58),"Page suivante",board,"_NextPage");
        Action("Next_Rack",rt,new Vector2(0,-371),new Vector2(780,69),"Nouvelle partie • Remettre à zéro",match,"_RequestNextRack");
        board.newGameButton = rt.Find("Next_Rack").GetComponent<Button>();
        board.newGameButton.interactable = false;
        Action("Force_Next_Turn",rt,new Vector2(0,-425),new Vector2(620,54),"Master : attribuer le tour suivant",match,"_RequestForceNextTurn");
        board.forceNextTurnButton = rt.Find("Force_Next_Turn").GetComponent<Button>();
        board.forceNextTurnButton.gameObject.SetActive(false);
        Text("Rules",rt,new Vector2(0,-470),new Vector2(2040,80),"COLORÉE = POINTS + REJOUER  •  BLANCHE = 2 COUPS AU SUIVANT  •  NOIRE = DÉFAITE\nLe bonus disparaît dès qu'une colorée est empochée • Seul le joueur actif peut tirer",26,new Color(.7f,.8f,.84f));
        UdonSharpEditorUtility.CopyProxyToUdon(board);
    }
}
