using UnityEditor;
using UnityEngine;
using VRC.SDKBase;
using VRC.SDK3.ClientSim;
using VRC.Udon;

// ClientSim does not apply VRCStation animator controllers. This editor-only
// preview samples the shipped clip on its existing mannequin before rendering.
// No helper component or modified SDK asset is included in the world.
[InitializeOnLoad]
public static class NocturnePuttClientSimPreview
{
    static NocturnePuttStation station;
    static UdonBehaviour program;
    static Animator avatar;
    static Transform[] bones;
    static Vector3[] positions,scales;
    static Quaternion[] rotations;
    static AnimationClip normal,reverse;
    static bool animatorEnabled;
    static RuntimeAnimatorController previousController;
    static AnimatorCullingMode previousCulling;
    public static bool Showing { get; private set; }
    static NocturnePuttClientSimPreview()
    {
        EditorApplication.update+=UpdatePreview;
        Camera.onPreCull+=camera=>{if(station!=null&&camera==station.shotCamera)UpdatePreview();};
    }
    static void UpdatePreview()
    {
        if(!EditorApplication.isPlaying){Restore();station=null;return;}
        var player=Networking.LocalPlayer;
        if(!Utilities.IsValid(player))return;
        if(station==null)
        {
            var golf=Object.FindObjectOfType<NocturneGolfController>();if(golf==null)return;
            station=golf.puttStation;if(station==null)return;
            program=station.GetComponent<UdonBehaviour>();
            normal=AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/NocturneGame/Animation/MiniGolf_Putt.anim");
            reverse=AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/NocturneGame/Animation/MiniGolf_Putt_Reverse.anim");
        }
        bool play=!player.IsUserInVR()&&program!=null&&(bool)program.GetProgramVariable("entered");
        if(!play){Restore();return;}
        if(!Showing)
        {
            var sim=player.GetClientSimPlayer();if(sim==null)return;
            var manager=sim.GetAvatarDataProvider() as ClientSimPlayerAvatarManager;if(manager==null)return;
            avatar=manager.GetComponentInChildren<Animator>();if(avatar==null||!avatar.isHuman)return;
            bones=avatar.GetComponentsInChildren<Transform>(true);positions=new Vector3[bones.Length];scales=new Vector3[bones.Length];rotations=new Quaternion[bones.Length];
            for(int i=0;i<bones.Length;i++){positions[i]=bones[i].localPosition;rotations[i]=bones[i].localRotation;scales[i]=bones[i].localScale;}
            float eye=avatar.GetBoneTransform(HumanBodyBones.Head).position.y-avatar.transform.position.y;
            if(eye>.1f)avatar.transform.localScale*=player.GetAvatarEyeHeightAsMeters()/eye;
            animatorEnabled=avatar.enabled;previousController=avatar.runtimeAnimatorController;previousCulling=avatar.cullingMode;
            avatar.runtimeAnimatorController=(bool)program.GetProgramVariable("reverseStance")?station.reverseController:station.normalController;
            avatar.enabled=true;avatar.cullingMode=AnimatorCullingMode.AlwaysAnimate;avatar.Rebind();avatar.SetBool("InStation",true);avatar.SetInteger("VRMode",0);
            avatar.Play("Prepare and putt",0,0);avatar.Update(0);Showing=true;
        }
        var clip=(bool)program.GetProgramVariable("reverseStance")?reverse:normal;
        if(clip!=null)clip.SampleAnimation(avatar.gameObject,Time.time-(float)program.GetProgramVariable("enteredAt"));
    }
    static void Restore()
    {
        if(!Showing)return;
        if(avatar!=null)
        {
            avatar.runtimeAnimatorController=previousController;avatar.cullingMode=previousCulling;
            for(int i=0;i<bones.Length;i++)if(bones[i]!=null){bones[i].localPosition=positions[i];bones[i].localRotation=rotations[i];bones[i].localScale=scales[i];}
            avatar.enabled=animatorEnabled;
        }
        Showing=false;
    }
}
