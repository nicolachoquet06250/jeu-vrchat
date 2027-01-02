using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using VRC.SDKBase;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class NocturneScoreboard : UdonSharpBehaviour
{
    public NocturneMatchState match;
    public GameObject[] cards;
    public TextMeshProUGUI[] names;
    public TextMeshProUGUI[] scores;
    public TextMeshProUGUI[] details;
    public Image[] frames;
    public TextMeshProUGUI header;
    public TextMeshProUGUI turnLabel;
    public TextMeshProUGUI pageLabel;
    public TextMeshProUGUI ownerLabel;
    public TextMeshProUGUI emptyLabel;
    public Button newGameButton;
    public Button forceNextTurnButton;
    public int page;
    public int displayedCount;
    public bool controlsOnTablet;
    private float nextRefresh;
    private int[] orderedSlots=new int[80];

    public void _NextPage() { page++; _Refresh(); }
    public void _PreviousPage() { page--; _Refresh(); }

    public void _Refresh()
    {
        int count = 0;
        for (int i = 0; i < match.playerIds.Length; i++)
            if (match.playing[i] && Utilities.IsValid(VRCPlayerApi.GetPlayerById(match.playerIds[i])))
            {
                int at=count;
                while(at>0&&match.queueOrder[orderedSlots[at-1]]>match.queueOrder[i]){orderedSlots[at]=orderedSlots[at-1];at--;}
                orderedSlots[at]=i;count++;
            }
        int pages = Mathf.Max(1, (count + cards.Length - 1) / cards.Length);
        page = (page % pages + pages) % pages;
        int ordinal = 0; displayedCount = 0;
        for (int i = 0; i < cards.Length; i++) cards[i].SetActive(false);
        for (int order = 0; order < count; order++)
        {
            int i=orderedSlots[order];
            VRCPlayerApi player = VRCPlayerApi.GetPlayerById(match.playerIds[i]);
            if (!match.playing[i] || !Utilities.IsValid(player)) continue;
            int card = ordinal - page * cards.Length; ordinal++;
            if (card < 0 || card >= cards.Length) continue;
            cards[card].SetActive(true); displayedCount++;
            names[card].text = player.displayName;
            scores[card].text = match.points[i] + " POINT" + (match.points[i] == 1 ? "" : "S");
            string model = match.models[i] == 0 ? "Classique" : (match.models[i] == 1 ? "Maillet" : "Arcade");
            bool turn = player.playerId == match.currentPlayerId;
            bool lost = player.playerId == match.loserId;
            string role = lost ? "DÉFAITE • NOIRE" : match.roundOver ? "Partie terminée" : "Prochain tour";
            details[card].text = (order+1)+" • "+(turn ? "JOUEUR ACTIF  •  " : role + "  •  ") + model;
            frames[card].color = lost ? new Color(1f,.25f,.25f) : turn ? new Color(1f,.72f,.2f) : new Color(.2f,.9f,.66f);
        }
        header.text = match.roundStatus;
        turnLabel.text = match.turnStatus;
        if (ownerLabel != null) ownerLabel.text = match.InstanceOwnerLabel();
        if (newGameButton != null)
        {
            newGameButton.interactable=Utilities.IsValid(Networking.LocalPlayer);
        }
        if (forceNextTurnButton != null)
        {
            forceNextTurnButton.gameObject.SetActive(!controlsOnTablet&&match.LocalHasOwnerRights());
            forceNextTurnButton.interactable = !match.shotInProgress && !match.roundOver;
        }
        pageLabel.text = count + " JOUEUR" + (count == 1 ? "" : "S") + " SUR LE BILLARD   •   " + (page + 1) + " / " + pages;
        emptyLabel.gameObject.SetActive(count == 0);
    }

    void Update()
    {
        if (Time.time < nextRefresh) return;
        nextRefresh = Time.time + .3f;
        _Refresh();
    }
}
