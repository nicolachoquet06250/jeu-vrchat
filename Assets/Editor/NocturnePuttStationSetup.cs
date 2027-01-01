using System;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UdonSharpEditor;
using UdonSharp;
using VRC.SDKBase;
using VRC.SDK3.Components;
using VRCStation=VRC.SDK3.Components.VRCStation;

[InitializeOnLoad]
public static class NocturnePuttStationSetup
{
    const string Request="ArtSource/Game/putt-station-setup.request";
    static NocturnePuttStationSetup(){EditorApplication.update+=Tick;}
    static void Tick()
    {
        if(!File.Exists(Request)||EditorApplication.isPlayingOrWillChangePlaymode||EditorApplication.isCompiling||EditorApplication.isUpdating)return;
        string mode=File.ReadAllText(Request).Trim();File.Delete(Request);
        try
        {
            if(mode=="compile-save")
            {
                var scene=EditorSceneManager.GetActiveScene();if(scene.path!=NocturneGameBuilder.ScenePath)throw new Exception("Unexpected scene");
                UdonSharp.Compiler.UdonSharpCompilerV1.CompileSync();if(UdonSharpProgramAsset.AnyUdonSharpScriptHasError())throw new Exception("Udon compilation failed");
                var golf=UnityEngine.Object.FindObjectOfType<NocturneGolfController>();
                foreach(var item in new UdonSharpBehaviour[]{golf,golf.puttStation}){UdonSharpEditorUtility.CopyProxyToUdon(item);EditorUtility.SetDirty(item);}
                foreach(var obj in golf.lobby.putters){var club=obj.GetComponent<NocturnePutter>();UdonSharpEditorUtility.CopyProxyToUdon(club);EditorUtility.SetDirty(club);}
                AssetDatabase.SaveAssets();EditorSceneManager.MarkSceneDirty(scene);if(!EditorSceneManager.SaveScene(scene))throw new Exception("Scene save failed");
                File.WriteAllText("ArtSource/Game/putt-station-setup-result.txt","SUCCESS: existing shot scripts compiled and saved for "+EditorUserBuildSettings.activeBuildTarget+"; no rebuild.");return;
            }
            if(mode=="apply"){Apply();return;}
            if(mode=="repair-references"){RepairReferences();return;}
            if(mode=="preview"){Preview();return;}
            if(mode=="verify-hand"){VerifyHandRoll();return;}
            var text=new StringBuilder();
            foreach(var a in AppDomain.CurrentDomain.GetAssemblies())
            {
                if(!a.GetName().Name.StartsWith("VRC"))continue;
                foreach(var t in a.GetTypes().Where(t=>t.Name.Contains("TrackingControl")||t.Name.Contains("LocomotionControl")))
                {text.AppendLine(t.FullName);foreach(var f in t.GetFields())text.AppendLine("  "+f.Name+" "+f.FieldType);}
            }
            foreach(var muscle in HumanTrait.MuscleName)text.AppendLine("MUSCLE "+muscle);
            string path="Packages/com.vrchat.worlds/Integrations/ClientSim/Runtime/Resources/ClientSim/Avatars/VRC_Utility_FullBody/Avatar_Utility.fbx";
            foreach(var asset in AssetDatabase.LoadAllAssetsAtPath(path))if(asset is Avatar)text.AppendLine("AVATAR "+asset.name+" human="+((Avatar)asset).isHuman);
            File.WriteAllText("ArtSource/Game/putt-station-setup-result.txt",text.ToString());
        }
        catch(Exception e){File.WriteAllText("ArtSource/Game/putt-station-setup-result.txt",e.ToString());}
    }
    const string Root="Assets/NocturneGame/Animation";
    static void RepairReferences()
    {
        var scene=EditorSceneManager.GetActiveScene();
        if(scene.path!=NocturneGameBuilder.ScenePath)throw new Exception("Unexpected scene");
        var logic=UnityEngine.Object.FindObjectOfType<NocturnePuttStation>();
        if(logic==null)throw new Exception("Missing putt station behaviour");
        var station=logic.GetComponent<VRCStation>();
        var exit=logic.transform.Find("Original_Player_Pose");
        if(station==null||exit==null)throw new Exception("Station component or original pose child is absent");
        for(var node=exit;node!=null;node=node.parent)
            if(node.CompareTag("EditorOnly"))throw new Exception("Putt station hierarchy would be stripped from the build: "+node.name);
        if(!logic.gameObject.activeInHierarchy||!station.enabled)throw new Exception("Putt station is disabled");
        var backing=UdonSharpEditorUtility.GetBackingUdonBehaviour(logic);
        object previousStation,previousReturn;
        backing.publicVariables.TryGetVariableValue("station",out previousStation);
        backing.publicVariables.TryGetVariableValue("returnPoint",out previousReturn);
        string backup="ArtSource/Game/Before_Station_References_"+DateTime.Now.ToString("yyyyMMdd_HHmmss")+".unity";
        if(!EditorSceneManager.SaveScene(scene,backup,true))throw new Exception("Backup failed");
        UdonSharp.Compiler.UdonSharpCompilerV1.CompileSync();
        if(UdonSharpProgramAsset.AnyUdonSharpScriptHasError())throw new Exception("Udon compilation failed; scene not changed");
        logic.station=station;logic.returnPoint=exit;
        station.stationEnterPlayerLocation=logic.transform;station.stationExitPlayerLocation=exit;
        logic.normalController=AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(Root+"/MiniGolf_Putt.controller");
        logic.reverseController=AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(Root+"/MiniGolf_Putt_Reverse.controller");
        if(logic.normalController==null||logic.reverseController==null)throw new Exception("Missing putt controllers");
        station.animatorController=logic.normalController;
        logic.swing=SwingCurve();
        SetupControllerHolders(logic);SetupCamera(logic);
        UdonSharpEditorUtility.CopyProxyToUdon(logic);
        object savedStation,savedReturn;
        backing.publicVariables.TryGetVariableValue("station",out savedStation);
        backing.publicVariables.TryGetVariableValue("returnPoint",out savedReturn);
        if(!ReferenceEquals(savedStation,station)||!ReferenceEquals(savedReturn,exit))throw new Exception("Udon reference serialization failed");
        foreach(string field in new[]{"normalController","reverseController","shotCamera","shotScreen","shotImage","swing"})
        {
            object value;
            if(!backing.publicVariables.TryGetVariableValue(field,out value)||value==null)throw new Exception("Missing serialized presentation field: "+field);
        }
        EditorUtility.SetDirty(logic);EditorUtility.SetDirty(station);EditorUtility.SetDirty(backing);
        AssetDatabase.SaveAssets();EditorSceneManager.MarkSceneDirty(scene);
        if(!EditorSceneManager.SaveScene(scene))throw new Exception("Scene save failed");
        File.WriteAllText("ArtSource/Game/putt-station-setup-result.txt",
            "SUCCESS: station, exit, camera, view, controllers and swing saved in Udon; native controller holders configured; active hierarchy, no EditorOnly tag; before station="+(previousStation!=null)+" return="+(previousReturn!=null)+"; target="+EditorUserBuildSettings.activeBuildTarget+"; backup="+backup);
    }
    static void Apply()
    {
        const string programPath="Assets/NocturneGame/Scripts/NocturnePuttStation.asset";
        if(AssetDatabase.LoadAssetAtPath<UdonSharpProgramAsset>(programPath)==null)
        {
            var program=ScriptableObject.CreateInstance<UdonSharpProgramAsset>();
            program.ScriptVersion=UdonSharpProgramVersion.CurrentVersion;
            program.sourceCsScript=AssetDatabase.LoadAssetAtPath<MonoScript>("Assets/NocturneGame/Scripts/NocturnePuttStation.cs");
            AssetDatabase.CreateAsset(program,programPath);AssetDatabase.SaveAssets();
        }
        UdonSharp.Compiler.UdonSharpCompilerV1.CompileSync();
        var scene=EditorSceneManager.GetActiveScene();
        if(scene.path!=NocturneGameBuilder.ScenePath)throw new Exception("Unexpected scene");
        string backup="ArtSource/Game/Before_Putt_Station_"+DateTime.Now.ToString("yyyyMMdd_HHmmss")+".unity";
        if(!EditorSceneManager.SaveScene(scene,backup,true))throw new Exception("Backup failed");
        if(!AssetDatabase.IsValidFolder(Root))AssetDatabase.CreateFolder("Assets/NocturneGame","Animation");
        string clipPath=Root+"/MiniGolf_Putt.anim";
        var clip=AssetDatabase.LoadAssetAtPath<AnimationClip>(clipPath);
        if(clip==null){clip=new AnimationClip{name="MiniGolf_Putt",frameRate=60};AssetDatabase.CreateAsset(clip,clipPath);}
        BakeHumanoidPutt(clip);
        var settings=AnimationUtility.GetAnimationClipSettings(clip);settings.loopTime=false;settings.keepOriginalPositionY=true;settings.keepOriginalPositionXZ=true;settings.keepOriginalOrientation=true;AnimationUtility.SetAnimationClipSettings(clip,settings);
        EditorUtility.SetDirty(clip);
        string controllerPath=Root+"/MiniGolf_Putt.controller";
        var controller=AssetDatabase.LoadAssetAtPath<AnimatorController>(controllerPath);
        if(controller==null)controller=AnimatorController.CreateAnimatorControllerAtPath(controllerPath);
        {
            if(!controller.parameters.Any(p=>p.name=="InStation"))controller.AddParameter("InStation",AnimatorControllerParameterType.Bool);
            if(!controller.parameters.Any(p=>p.name=="VRMode"))controller.AddParameter("VRMode",AnimatorControllerParameterType.Int);
            var sm=controller.layers[0].stateMachine;
            foreach(var child in sm.states)sm.RemoveState(child.state);
            var idle=sm.AddState("Restore tracking");var putt=sm.AddState("Prepare and putt");putt.motion=clip;
            idle.writeDefaultValues=true;putt.writeDefaultValues=true;sm.defaultState=idle;
            Tracking(idle,VRC_AnimatorTrackingControl.TrackingType.Tracking);
            Tracking(putt,VRC_AnimatorTrackingControl.TrackingType.Animation);
            var enter=idle.AddTransition(putt);enter.hasExitTime=false;enter.duration=0;enter.AddCondition(AnimatorConditionMode.If,0,"InStation");enter.AddCondition(AnimatorConditionMode.Equals,0,"VRMode");
            var exit=putt.AddTransition(idle);exit.hasExitTime=false;exit.duration=0;exit.AddCondition(AnimatorConditionMode.IfNot,0,"InStation");
        }
        var golf=UnityEngine.Object.FindObjectOfType<NocturneGolfController>();
        var root=GameObject.Find("Flat_Mobile_Putt_Station");
        if(root==null){root=new GameObject("Flat_Mobile_Putt_Station");Undo.RegisterCreatedObjectUndo(root,"Create mini-golf pose station");}
        root.transform.position=new Vector3(0,golf.lobby.clothHeight+.01f,0);
        var station=root.GetComponent<VRCStation>();if(station==null)station=root.AddComponent<VRCStation>();
        station.PlayerMobility=VRCStation.Mobility.Immobilize;station.seated=false;station.disableStationExit=false;station.canUseStationFromStation=false;
        var returnPoint=root.transform.Find("Original_Player_Pose");
        if(returnPoint==null){returnPoint=new GameObject("Original_Player_Pose").transform;returnPoint.SetParent(root.transform,false);}
        station.stationEnterPlayerLocation=root.transform;station.stationExitPlayerLocation=returnPoint;station.animatorController=controller;
        var collider=root.GetComponent<BoxCollider>();if(collider==null)collider=root.AddComponent<BoxCollider>();collider.isTrigger=true;collider.enabled=false;
        var logic=root.GetComponent<NocturnePuttStation>();if(logic==null)logic=root.AddUdonSharpComponent<NocturnePuttStation>();
        typeof(UdonSharpEditorUtility).GetMethod("RunBehaviourSetup",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic,null,new[]{typeof(UdonSharpBehaviour)},null).Invoke(null,new object[]{logic});
        // Finish initialization if an earlier attempt created this new station
        // before its Udon program existed. No existing world behaviour is rebuilt.
        var versionType=typeof(UdonSharpEditorUtility).Assembly.GetType("UdonSharpEditor.UdonSharpBehaviourVersion");
        typeof(UdonSharpEditorUtility).GetMethod("SetBehaviourVersion",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic).Invoke(null,new[]{(object)UdonSharpEditorUtility.GetBackingUdonBehaviour(logic),Enum.Parse(versionType,"CurrentVersion")});
        logic.golf=golf;logic.station=station;logic.returnPoint=returnPoint;golf.puttStation=logic;
        logic.contactTime=1.6f;logic.animationDuration=2.5f;
        logic.swing=SwingCurve();
        logic.normalController=controller;
        string reversePath=Root+"/MiniGolf_Putt_Reverse.anim";
        var reverseClip=AssetDatabase.LoadAssetAtPath<AnimationClip>(reversePath);
        if(reverseClip==null){reverseClip=new AnimationClip{name="MiniGolf_Putt_Reverse",frameRate=60};AssetDatabase.CreateAsset(reverseClip,reversePath);}
        BakeHumanoidPutt(reverseClip,true);AnimationUtility.SetAnimationClipSettings(reverseClip,settings);EditorUtility.SetDirty(reverseClip);
        string reverseControllerPath=Root+"/MiniGolf_Putt_Reverse.controller";
        var reverseController=AssetDatabase.LoadAssetAtPath<AnimatorController>(reverseControllerPath);
        if(reverseController==null)reverseController=AnimatorController.CreateAnimatorControllerAtPath(reverseControllerPath);
        reverseController.parameters=controller.parameters;
        var reverseMachine=reverseController.layers[0].stateMachine;
        foreach(var child in reverseMachine.states)reverseMachine.RemoveState(child.state);
        var reverseIdle=reverseMachine.AddState("Restore tracking");var reversePutt=reverseMachine.AddState("Prepare and putt");reversePutt.motion=reverseClip;reverseMachine.defaultState=reverseIdle;
        Tracking(reverseIdle,VRC_AnimatorTrackingControl.TrackingType.Tracking);Tracking(reversePutt,VRC_AnimatorTrackingControl.TrackingType.Animation);
        var reverseEnter=reverseIdle.AddTransition(reversePutt);reverseEnter.hasExitTime=false;reverseEnter.duration=0;reverseEnter.AddCondition(AnimatorConditionMode.If,0,"InStation");reverseEnter.AddCondition(AnimatorConditionMode.Equals,0,"VRMode");
        var reverseExit=reversePutt.AddTransition(reverseIdle);reverseExit.hasExitTime=false;reverseExit.duration=0;reverseExit.AddCondition(AnimatorConditionMode.IfNot,0,"InStation");
        logic.reverseController=reverseController;
        SetupControllerHolders(logic);SetupCamera(logic);
        UdonSharpEditorUtility.CopyProxyToUdon(logic);UdonSharpEditorUtility.CopyProxyToUdon(golf);
        EditorUtility.SetDirty(logic);EditorUtility.SetDirty(golf);EditorUtility.SetDirty(station);
        AssetDatabase.SaveAssets();EditorSceneManager.MarkSceneDirty(scene);if(!EditorSceneManager.SaveScene(scene))throw new Exception("Scene save failed");
        File.WriteAllText("ArtSource/Game/putt-station-setup-result.txt","SUCCESS: third-person camera before station, address / shoulder pendulum / follow-through; contact at 1.6 s, exit at 2.5 s; humanMotion="+clip.humanMotion+"; curves="+AnimationUtility.GetCurveBindings(clip).Length+"; backup="+backup);
    }
    static AnimationCurve SwingCurve()
    {
        var curve=new AnimationCurve(new Keyframe(0,0),new Keyframe(.7f,0),new Keyframe(1.3f,-14),new Keyframe(1.6f,0),new Keyframe(2.05f,18),new Keyframe(2.5f,18));
        for(int i=0;i<curve.length;i++){AnimationUtility.SetKeyLeftTangentMode(curve,i,AnimationUtility.TangentMode.ClampedAuto);AnimationUtility.SetKeyRightTangentMode(curve,i,AnimationUtility.TangentMode.ClampedAuto);}
        return curve;
    }
    static void SetupCamera(NocturnePuttStation logic)
    {
        var camera=logic.shotCamera;
        if(camera==null&&logic.transform.Find("Putt_Third_Person_Camera")!=null)camera=logic.transform.Find("Putt_Third_Person_Camera").GetComponent<Camera>();
        if(camera==null){var go=new GameObject("Putt_Third_Person_Camera");go.transform.SetParent(logic.transform,false);camera=go.AddComponent<Camera>();}
        string path=Root+"/Putt_View.renderTexture";
        var texture=AssetDatabase.LoadAssetAtPath<RenderTexture>(path);
        if(texture==null){texture=new RenderTexture(960,540,24,RenderTextureFormat.ARGB32){name="Putt_View",antiAliasing=1};AssetDatabase.CreateAsset(texture,path);}
        camera.enabled=false;camera.targetTexture=texture;camera.fieldOfView=52;camera.nearClipPlane=.01f;camera.farClipPlane=100;
        camera.allowHDR=false;camera.allowMSAA=false;camera.useOcclusionCulling=false;
        // Layer 18 is the complete local avatar; layer 10 is the headless
        // first-person copy. Never draw both on top of each other.
        camera.cullingMask=~((1<<5)|(1<<10)|(1<<12)|(1<<19)|(1<<20));
        var screen=logic.shotScreen;
        if(screen==null&&logic.transform.Find("Putt_Third_Person_Screen")!=null)screen=logic.transform.Find("Putt_Third_Person_Screen").gameObject;
        if(screen==null){screen=new GameObject("Putt_Third_Person_Screen",typeof(RectTransform),typeof(Canvas));screen.transform.SetParent(logic.transform,false);}
        screen.layer=5;var canvas=screen.GetComponent<Canvas>();canvas.renderMode=RenderMode.ScreenSpaceOverlay;canvas.sortingOrder=200;
        var raw=screen.GetComponentInChildren<UnityEngine.UI.RawImage>(true);
        if(raw==null){var go=new GameObject("Camera_View",typeof(RectTransform),typeof(UnityEngine.UI.RawImage));go.transform.SetParent(screen.transform,false);raw=go.GetComponent<UnityEngine.UI.RawImage>();}
        raw.gameObject.layer=5;raw.texture=texture;raw.raycastTarget=false;
        raw.rectTransform.anchorMin=Vector2.zero;raw.rectTransform.anchorMax=Vector2.one;raw.rectTransform.offsetMin=raw.rectTransform.offsetMax=Vector2.zero;
        logic.shotCamera=camera;logic.shotScreen=screen;logic.shotImage=raw;screen.SetActive(false);
    }
    static void SetupControllerHolders(NocturnePuttStation logic)
    {
        for(int i=0;i<2;i++)
        {
            string name=i==0?"Putt_Controller_Normal":"Putt_Controller_Reverse";
            var child=logic.transform.Find(name);
            if(child==null){child=new GameObject(name).transform;child.SetParent(logic.transform,false);}
            var holder=child.GetComponent<Animator>();if(holder==null)holder=child.gameObject.AddComponent<Animator>();
            holder.runtimeAnimatorController=i==0?logic.normalController:logic.reverseController;
            holder.enabled=false;EditorUtility.SetDirty(holder);
        }
    }
    static void Tracking(AnimatorState state,VRC_AnimatorTrackingControl.TrackingType type)
    {
        var c=state.AddStateMachineBehaviour<VRC.SDK3.Avatars.Components.VRCAnimatorTrackingControl>();
        // Flat-only cinematic: the eyes follow the ball. Restore all tracking on exit.
        c.trackingHead=type;
        c.trackingLeftHand=c.trackingRightHand=c.trackingHip=c.trackingLeftFoot=c.trackingRightFoot=c.trackingLeftFingers=c.trackingRightFingers=type;
    }
    static void SolveLimb(Transform upper,Transform lower,Transform end,Vector3 target,Vector3 pole)
    {
        float a=Vector3.Distance(upper.position,lower.position),b=Vector3.Distance(lower.position,end.position);
        Vector3 axis=target-upper.position;float d=Mathf.Clamp(axis.magnitude,.001f,a+b-.0001f);axis.Normalize();
        Vector3 bend=Vector3.ProjectOnPlane(pole-upper.position,axis).normalized;
        float x=(a*a-b*b+d*d)/(2*d);float h=Mathf.Sqrt(Mathf.Max(0,a*a-x*x));
        Vector3 elbow=upper.position+axis*x+bend*h;
        upper.rotation=Quaternion.FromToRotation(lower.position-upper.position,elbow-upper.position)*upper.rotation;
        lower.rotation=Quaternion.FromToRotation(end.position-lower.position,target-lower.position)*lower.rotation;
    }
    static void BakeHumanoidPutt(AnimationClip clip,bool reverse=false,bool rotateRightHand=false)
    {
        clip.ClearCurves();
        var prefab=AssetDatabase.LoadAssetAtPath<GameObject>("Packages/com.vrchat.worlds/Integrations/ClientSim/Runtime/Resources/ClientSim/Avatars/VRC_Utility_FullBody/Avatar_Utility.fbx");
        var rig=UnityEngine.Object.Instantiate(prefab);rig.hideFlags=HideFlags.HideAndDontSave;
        var animator=rig.GetComponent<Animator>();var handler=new HumanPoseHandler(animator.avatar,rig.transform);
        try
        {
            var bones=rig.GetComponentsInChildren<Transform>();var positions=bones.Select(t=>t.localPosition).ToArray();var rotations=bones.Select(t=>t.localRotation).ToArray();
            var source=UnityEngine.Object.FindObjectsOfType<NocturnePutter>(true).First(p=>p.gameObject.scene==EditorSceneManager.GetActiveScene());
            float[] times=Enumerable.Range(0,151).Select(i=>i/60f).ToArray();var swing=SwingCurve();
            var curves=new AnimationCurve[HumanTrait.MuscleCount+7];for(int i=0;i<curves.Length;i++)curves[i]=new AnimationCurve();
            for(int frame=0;frame<times.Length;frame++)
            {
                for(int i=0;i<bones.Length;i++){bones[i].localPosition=positions[i];bones[i].localRotation=rotations[i];}
                var hips=animator.GetBoneTransform(HumanBodyBones.Hips);
                Vector3 leftFoot=animator.GetBoneTransform(HumanBodyBones.LeftFoot).position+Vector3.left*.105f;
                Vector3 rightFoot=animator.GetBoneTransform(HumanBodyBones.RightFoot).position+Vector3.right*.105f;
                Quaternion leftFootRotation=animator.GetBoneTransform(HumanBodyBones.LeftFoot).rotation,rightFootRotation=animator.GetBoneTransform(HumanBodyBones.RightFoot).rotation;
                hips.position+=Vector3.down*.035f+Vector3.back*.065f;
                hips.rotation=Quaternion.AngleAxis(20,Vector3.right)*hips.rotation;
                var spine=animator.GetBoneTransform(HumanBodyBones.Spine);spine.rotation=Quaternion.AngleAxis(12,Vector3.right)*spine.rotation;
                var chest=animator.GetBoneTransform(HumanBodyBones.Chest);chest.rotation=Quaternion.AngleAxis(3,Vector3.right)*chest.rotation;
                Quaternion rock=Quaternion.AngleAxis(swing.Evaluate(times[frame])*(reverse?-1:1),Vector3.forward);
                chest.rotation=rock*chest.rotation;
                SolveLimb(animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg),animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg),animator.GetBoneTransform(HumanBodyBones.LeftFoot),leftFoot,leftFoot+Vector3.forward);
                SolveLimb(animator.GetBoneTransform(HumanBodyBones.RightUpperLeg),animator.GetBoneTransform(HumanBodyBones.RightLowerLeg),animator.GetBoneTransform(HumanBodyBones.RightFoot),rightFoot,rightFoot+Vector3.forward);
                animator.GetBoneTransform(HumanBodyBones.LeftFoot).rotation=leftFootRotation;animator.GetBoneTransform(HumanBodyBones.RightFoot).rotation=rightFootRotation;
                var leftHand=animator.GetBoneTransform(HumanBodyBones.LeftHand);var rightHand=animator.GetBoneTransform(HumanBodyBones.RightHand);
                // Derive both hands from the real club, using the same pivot,
                // lie angle and ground contact as the runtime presentation.
                Quaternion clubRotation=rock*Quaternion.LookRotation(reverse?Vector3.left:Vector3.right,Vector3.up-Vector3.forward*.55f);
                Vector3 contact=new Vector3(reverse?.065f:-.065f,.043f,.55f)+Vector3.up*.95f+rock*(Vector3.down*.95f);
                Vector3 grip=contact-clubRotation*source.head.localPosition+clubRotation*new Vector3(.008f,-.055f,0);
                Vector3 rightTarget=(grip+clubRotation*Vector3.up*.015f)/.74f;
                Vector3 leftTarget=(grip+clubRotation*Vector3.up*.083f)/.74f;
                SolveLimb(animator.GetBoneTransform(HumanBodyBones.LeftUpperArm),animator.GetBoneTransform(HumanBodyBones.LeftLowerArm),leftHand,leftTarget,new Vector3(-.5f,.85f,.1f));
                SolveLimb(animator.GetBoneTransform(HumanBodyBones.RightUpperArm),animator.GetBoneTransform(HumanBodyBones.RightLowerArm),rightHand,rightTarget,new Vector3(.5f,.8f,.1f));
                OrientHand(animator,true,rock,rotateRightHand);OrientHand(animator,false,rock,rotateRightHand);
                var head=animator.GetBoneTransform(HumanBodyBones.Head);
                head.rotation=Quaternion.AngleAxis(38,Vector3.right)*Quaternion.Euler(0,0,0);
                var pose=new HumanPose();handler.GetHumanPose(ref pose);
                for(int i=0;i<HumanTrait.MuscleCount;i++)
                {
                    float value=pose.muscles[i];if(HumanTrait.MuscleName[i].Contains("Stretched"))value=-.5f;
                    curves[i].AddKey(times[frame],value);
                }
                float[] root={pose.bodyPosition.x,pose.bodyPosition.y,pose.bodyPosition.z,pose.bodyRotation.x,pose.bodyRotation.y,pose.bodyRotation.z,pose.bodyRotation.w};
                for(int i=0;i<7;i++)curves[HumanTrait.MuscleCount+i].AddKey(times[frame],root[i]);
            }
            string[] rootNames={"RootT.x","RootT.y","RootT.z","RootQ.x","RootQ.y","RootQ.z","RootQ.w"};
            for(int i=0;i<curves.Length;i++)
            {
                string name=i<HumanTrait.MuscleCount?HumanTrait.MuscleName[i]:rootNames[i-HumanTrait.MuscleCount];
                foreach(string side in new[]{"Left","Right"})foreach(string finger in new[]{"Thumb","Index","Middle","Ring","Little"})
                    if(name.StartsWith(side+" "+finger+" "))name=side+"Hand."+finger+"."+name.Substring((side+" "+finger+" ").Length);
                for(int k=0;k<curves[i].length;k++){AnimationUtility.SetKeyLeftTangentMode(curves[i],k,AnimationUtility.TangentMode.ClampedAuto);AnimationUtility.SetKeyRightTangentMode(curves[i],k,AnimationUtility.TangentMode.ClampedAuto);}
                AnimationUtility.SetEditorCurve(clip,EditorCurveBinding.FloatCurve("",typeof(Animator),name),curves[i]);
            }
        }
        finally{handler.Dispose();UnityEngine.Object.DestroyImmediate(rig);}
    }
    static void OrientHand(Animator animator,bool left,Quaternion rock,bool rotateRightHand)
    {
        var hand=animator.GetBoneTransform(left?HumanBodyBones.LeftHand:HumanBodyBones.RightHand);
        var middle=animator.GetBoneTransform(left?HumanBodyBones.LeftMiddleProximal:HumanBodyBones.RightMiddleProximal);
        var index=animator.GetBoneTransform(left?HumanBodyBones.LeftIndexProximal:HumanBodyBones.RightIndexProximal);
        var little=animator.GetBoneTransform(left?HumanBodyBones.LeftLittleProximal:HumanBodyBones.RightLittleProximal);
        Vector3 along=(middle.position-hand.position).normalized;
        Vector3 across=(index.position-little.position).normalized;
        Vector3 palm=Vector3.Cross(along,across).normalized;
        Vector3 desiredAlong=rock*new Vector3(0,-1,.55f).normalized;
        Vector3 desiredPalm=rock*(left?Vector3.right:Vector3.left);
        hand.rotation=Quaternion.LookRotation(desiredAlong,desiredPalm)*Quaternion.Inverse(Quaternion.LookRotation(along,palm))*hand.rotation;
        // Keep the palm on the correct side of the handle. The optional old
        // half-turn is retained only as the reference for regression verification.
        if(!left&&rotateRightHand)hand.rotation=Quaternion.AngleAxis(180f,desiredAlong)*hand.rotation;
    }
    static void VerifyHandRoll()
    {
        var prefab=AssetDatabase.LoadAssetAtPath<GameObject>("Packages/com.vrchat.worlds/Integrations/ClientSim/Runtime/Resources/ClientSim/Avatars/VRC_Utility_FullBody/Avatar_Utility.fbx");
        var rig=UnityEngine.Object.Instantiate(prefab);rig.hideFlags=HideFlags.HideAndDontSave;
        var animator=rig.GetComponent<Animator>();animator.runtimeAnimatorController=AssetDatabase.LoadAssetAtPath<AnimatorController>(Root+"/MiniGolf_Putt.controller");animator.Rebind();animator.Update(0);
        var report=new StringBuilder();bool success=true;
        try
        {
            foreach(bool reverse in new[]{false,true})
            {
                var baseline=new AnimationClip();BakeHumanoidPutt(baseline,reverse,true);
                var current=AssetDatabase.LoadAssetAtPath<AnimationClip>(Root+(reverse?"/MiniGolf_Putt_Reverse.anim":"/MiniGolf_Putt.anim"));
                foreach(float time in new[]{.4f,1.3f,1.6f,2.05f})
                {
                    baseline.SampleAnimation(rig,time);
                    var right=animator.GetBoneTransform(HumanBodyBones.RightHand);var left=animator.GetBoneTransform(HumanBodyBones.LeftHand);
                    Quaternion oldRight=right.rotation,oldLeft=left.rotation;Vector3 oldPosition=right.position;
                    current.SampleAnimation(rig,time);
                    float angle=Quaternion.Angle(oldRight,right.rotation),leftAngle=Quaternion.Angle(oldLeft,left.rotation),movement=Vector3.Distance(oldPosition,right.position);
                    bool pass=Mathf.Abs(angle-180)<1&&leftAngle<.1f&&movement<.001f;success&=pass;
                    report.AppendLine((reverse?"reverse":"normal")+" t="+time+" right rotation="+angle+" left rotation="+leftAngle+" wrist movement="+movement+" pass="+pass);
                }
                UnityEngine.Object.DestroyImmediate(baseline);
            }
            File.WriteAllText("ArtSource/Game/putt-hand-roll-verification.txt","success="+success+"\n"+report);
        }
        finally{UnityEngine.Object.DestroyImmediate(rig);}
    }
    static void Preview()
    {
        var preview=EditorSceneManager.NewPreviewScene();
        try
        {
            var prefab=AssetDatabase.LoadAssetAtPath<GameObject>("Packages/com.vrchat.worlds/Integrations/ClientSim/Runtime/Resources/ClientSim/Avatars/VRC_Utility_FullBody/Avatar_Utility.fbx");
            var rig=UnityEngine.Object.Instantiate(prefab);UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(rig,preview);
            var animator=rig.GetComponent<Animator>();animator.applyRootMotion=false;
            animator.runtimeAnimatorController=AssetDatabase.LoadAssetAtPath<AnimatorController>(Root+"/MiniGolf_Putt.controller");
            animator.Rebind();animator.Update(0);animator.SetBool("InStation",true);animator.SetInteger("VRMode",0);
            animator.cullingMode=AnimatorCullingMode.AlwaysAnimate;
            animator.Play("Prepare and putt",0,.4f/2.5f);animator.Update(.001f);
            rig.transform.localScale=Vector3.one*.74f;
            AssetDatabase.LoadAssetAtPath<AnimationClip>(Root+"/MiniGolf_Putt.anim").SampleAnimation(rig,.4f);
            var camera=new GameObject("Pose_Preview_Camera").AddComponent<Camera>();UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(camera.gameObject,preview);camera.scene=preview;
            camera.transform.position=new Vector3(1.8f,1.2f,2.8f);camera.transform.LookAt(new Vector3(0,.63f,.15f));camera.orthographic=true;camera.orthographicSize=.83f;camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=new Color(.16f,.19f,.23f);
            var light=new GameObject("Pose_Preview_Light").AddComponent<Light>();UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(light.gameObject,preview);light.type=LightType.Directional;light.intensity=1.2f;light.transform.rotation=Quaternion.Euler(35,-35,0);
            var source=UnityEngine.Object.FindObjectsOfType<NocturnePutter>(true).First(p=>p.gameObject.scene==EditorSceneManager.GetActiveScene());
            var club=UnityEngine.Object.Instantiate(source.visual.gameObject);UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(club,preview);club.SetActive(true);
            var ball=GameObject.CreatePrimitive(PrimitiveType.Sphere);UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(ball,preview);ball.transform.position=new Vector3(0,.043f,.55f);ball.transform.localScale=Vector3.one*.0854f;
            var floor=GameObject.CreatePrimitive(PrimitiveType.Cube);UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(floor,preview);floor.transform.position=new Vector3(0,-.02f,.15f);floor.transform.localScale=new Vector3(2,.03f,2);
            var floorMat=new Material(Shader.Find("Standard")){color=new Color(.07f,.28f,.18f)};floor.GetComponent<Renderer>().sharedMaterial=floorMat;
            var sheet=new Texture2D(2400,1200,TextureFormat.RGB24,false);var small=new RenderTexture(600,600,24);var tile=new Texture2D(600,600,TextureFormat.RGB24,false);
            float[] samples={.4f,1.3f,1.6f,2.05f};
            var metrics=new StringBuilder();
            for(int view=0;view<2;view++)for(int frame=0;frame<4;frame++)
            {
                AssetDatabase.LoadAssetAtPath<AnimationClip>(Root+"/MiniGolf_Putt.anim").SampleAnimation(rig,samples[frame]);
                float angle=SwingCurve().Evaluate(samples[frame]);var rock=Quaternion.AngleAxis(angle,Vector3.forward);
                var rotation=rock*Quaternion.LookRotation(Vector3.right,Vector3.up-Vector3.forward*.55f);
                Vector3 contact=ball.transform.position-Vector3.right*.065f+Vector3.up*.95f+rock*(Vector3.down*.95f);
                Vector3 origin=contact-rotation*source.head.localPosition;
                Vector3 gripPosition=origin+rotation*source.grip.localPosition;
                rotation=rotation*Quaternion.AngleAxis(180f,(source.head.localPosition-source.grip.localPosition).normalized);
                origin=gripPosition-rotation*source.grip.localPosition;
                club.transform.SetPositionAndRotation(origin+rotation*source.visual.localPosition,rotation*source.visual.localRotation);
                camera.transform.position=view==0?new Vector3(1.8f,1.2f,2.8f):new Vector3(-2.4f,1.2f,.2f);camera.transform.LookAt(new Vector3(0,.63f,.15f));
                camera.targetTexture=small;camera.Render();var prev=RenderTexture.active;RenderTexture.active=small;tile.ReadPixels(new Rect(0,0,600,600),0,0);tile.Apply();RenderTexture.active=prev;sheet.SetPixels(frame*600,(1-view)*600,600,600,tile.GetPixels());
                metrics.AppendLine("frame="+samples[frame]+" view="+view+" rightHand="+animator.GetBoneTransform(HumanBodyBones.RightHand).position.ToString("F4")+" leftHand="+animator.GetBoneTransform(HumanBodyBones.LeftHand).position.ToString("F4")+" head="+contact.ToString("F4"));
            }
            sheet.Apply();File.WriteAllBytes("ArtSource/Game/putt-motion-preview.png",sheet.EncodeToPNG());File.WriteAllText("ArtSource/Game/putt-motion-preview.txt",metrics.ToString());
            UnityEngine.Object.DestroyImmediate(sheet);UnityEngine.Object.DestroyImmediate(tile);small.Release();UnityEngine.Object.DestroyImmediate(small);
            AssetDatabase.LoadAssetAtPath<AnimationClip>(Root+"/MiniGolf_Putt.anim").SampleAnimation(rig,.4f);
            camera.transform.position=new Vector3(1.8f,1.2f,2.8f);camera.transform.LookAt(new Vector3(0,.63f,.15f));
            var rt=new RenderTexture(900,900,24);camera.targetTexture=rt;camera.Render();var previous=RenderTexture.active;RenderTexture.active=rt;
            var image=new Texture2D(900,900,TextureFormat.RGB24,false);image.ReadPixels(new Rect(0,0,900,900),0,0);image.Apply();File.WriteAllBytes("ArtSource/Game/putt-pose-preview.png",image.EncodeToPNG());RenderTexture.active=previous;camera.targetTexture=null;UnityEngine.Object.DestroyImmediate(image);rt.Release();UnityEngine.Object.DestroyImmediate(rt);
            var text=new StringBuilder();text.AppendLine("human="+animator.isHuman+" scale="+animator.humanScale);
            foreach(var bone in new[]{HumanBodyBones.Hips,HumanBodyBones.Chest,HumanBodyBones.Head,HumanBodyBones.LeftHand,HumanBodyBones.RightHand,HumanBodyBones.LeftFoot,HumanBodyBones.RightFoot})text.AppendLine(bone+" "+animator.GetBoneTransform(bone).position.ToString("F4"));
            File.WriteAllText("ArtSource/Game/putt-pose-preview.txt",text.ToString());
        }
        finally{EditorSceneManager.ClosePreviewScene(preview);}
    }
}
