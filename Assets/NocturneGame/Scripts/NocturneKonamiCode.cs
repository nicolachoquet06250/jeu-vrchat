using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;
using VRC.SDK3.UdonNetworkCalling;
using VRC.Udon.Common.Interfaces;

[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class NocturneKonamiCode : UdonSharpBehaviour
{
    public Light[] discoLights;
    public ParticleSystem[] celebration;
    public AudioSource jingle;
    public Text status;
    [UdonSynced] public bool partyActive;
    [UdonSynced] public double partyStartedAt;
    [UdonSynced] public int partySerial;
    private string sequence = "";
    private const string Target = "UUDDLRLRBA";
    private float lastInput;
    private bool showingParty;
    private int seenSerial;

    private void Feed(string value)
    {
        if(Time.time-lastInput>12f) sequence="";
        lastInput=Time.time; sequence+=value;
        while(sequence.Length>0&&!Target.StartsWith(sequence)) sequence=sequence.Substring(1);
        if (sequence == Target)
        {
            sequence="";
            SendCustomNetworkEvent(NetworkEventTarget.Owner,nameof(RequestParty));
        }
    }
    public void Up() { Feed("U"); }
    public void Down() { Feed("D"); }
    public void Left() { Feed("L"); }
    public void Right() { Feed("R"); }
    public void B() { Feed("B"); }
    public void A() { Feed("A"); }
    [NetworkCallable(maxEventsPerSecond:1)]
    public void RequestParty()
    {
        if(!Networking.IsOwner(gameObject)||!Utilities.IsValid(NetworkCalling.CallingPlayer)) return;
        if(partyActive&&Networking.GetServerTimeInSeconds()-partyStartedAt<30) return;
        partyStartedAt=Networking.GetServerTimeInSeconds(); partyActive=true; partySerial++;
        RequestSerialization(); ApplyParty();
    }
    public override void OnDeserialization(){ApplyParty();}
    private void Update()
    {
        var player=Networking.LocalPlayer;
        if(Utilities.IsValid(player)&&!player.IsUserInVR()&&VRC.SDKBase.InputManager.GetLastUsedInputMethod()!=VRCInputMethod.Touch)
        {
            if (Input.GetKeyDown(KeyCode.UpArrow)) Up();
            if (Input.GetKeyDown(KeyCode.DownArrow)) Down();
            if (Input.GetKeyDown(KeyCode.LeftArrow)) Left();
            if (Input.GetKeyDown(KeyCode.RightArrow)) Right();
            if (Input.GetKeyDown(KeyCode.B)) B();
            if (Input.GetKeyDown(KeyCode.A)) A();
        }
        if(sequence.Length>0&&Time.time-lastInput>12f) sequence="";
        if(partyActive&&Networking.IsOwner(gameObject)&&Networking.GetServerTimeInSeconds()-partyStartedAt>=30)
        {partyActive=false;RequestSerialization();}
        ApplyParty();
    }
    private void ApplyParty()
    {
        float elapsed=(float)(Networking.GetServerTimeInSeconds()-partyStartedAt);
        bool on=partyActive&&elapsed>=0&&elapsed<30;
        if(on!=showingParty||seenSerial!=partySerial)
        {
            showingParty=on; seenSerial=partySerial;
            if(celebration!=null) foreach(var particles in celebration) if(particles!=null)
            {
                if(on) particles.Play(true);
                else particles.Stop(true,ParticleSystemStopBehavior.StopEmitting);
            }
            if(jingle!=null)
            {
                jingle.Stop();
                if(on&&jingle.clip!=null&&elapsed<jingle.clip.length) {jingle.time=elapsed;jingle.Play();}
            }
        }
        if(discoLights!=null) for(int i=0;i<discoLights.Length;i++) if(discoLights[i]!=null)
        {
            discoLights[i].intensity=on?1.6f:0f;
            if(on) discoLights[i].color=Color.HSVToRGB((elapsed*.08f+i*.27f)%1f,.8f,1f);
        }
        if(status!=null)
        {
            status.text=on?"RETRO FEVER !  "+Mathf.CeilToInt(30-elapsed)+" s  •  CONFETTIS + BONUS 8-BIT":
                sequence.Length>0?"CODE : "+sequence.Length+" / 10":"Entrez le code • Une surprise partagée par toute la salle";
            status.color=on?Color.HSVToRGB((elapsed*.08f)%1f,.6f,1f):Color.white;
        }
    }
}
