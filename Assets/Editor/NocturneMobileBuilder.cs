using TMPro;
using UdonSharpEditor;
using UnityEditor.Events;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Components;

public static class NocturneMobileBuilder
{
    static TMP_FontAsset font;
    static Color mint = new Color(.2f,.9f,.66f);
    public static void Configure(NocturneGolfController golf,TMP_FontAsset sourceFont)
    {
        font=sourceFont;
        var controller=new GameObject("Mobile_Touch_Controller").AddUdonSharpComponent<NocturneMobileControls>();
        controller.golf=golf; golf.mobile=controller;
        var canvasObject=new GameObject("Mobile_Screen_HUD",typeof(RectTransform),typeof(Canvas),typeof(CanvasScaler),typeof(GraphicRaycaster),typeof(VRCUiShape));
        canvasObject.layer=0;
        var canvas=canvasObject.GetComponent<Canvas>(); canvas.renderMode=RenderMode.ScreenSpaceOverlay; canvas.sortingOrder=50;
        var collider=canvasObject.AddComponent<BoxCollider>(); collider.isTrigger=true; collider.size=Vector3.one*.01f;
        controller.hudCanvas=canvas; controller.hudCollider=collider;
        controller.hudGroup=canvasObject.AddComponent<CanvasGroup>(); controller.hudGroup.alpha=0;
        controller.hudGroup.interactable=false; controller.hudGroup.blocksRaycasts=false; collider.enabled=false;
        var scaler=canvasObject.GetComponent<CanvasScaler>(); scaler.uiScaleMode=CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution=new Vector2(1280,720); scaler.matchWidthOrHeight=.5f;
        controller.screenHud=canvasObject; controller.scaler=scaler;
        var panel=Rect("Touch_Shot_Panel",canvasObject.transform,Vector2.zero,new Vector2(620,300));
        panel.anchorMin=panel.anchorMax=new Vector2(.5f,0); panel.pivot=new Vector2(.5f,0); panel.anchoredPosition=new Vector2(0,30);
        var background=panel.gameObject.AddComponent<Image>(); background.color=new Color(.02f,.045f,.06f,.93f); background.raycastTarget=false;
        controller.panel=panel;
        controller.turnLabel=Text("Touch_Turn",panel,new Vector2(0,122),new Vector2(590,43),"VOTRE TOUR",26,new Color(1,.75f,.25f)); controller.turnLabel.richText=false;
        controller.lockButton=Button("Touch_Lock",panel,new Vector2(-150,58),new Vector2(270,66),"VERROUILLER",controller,"_ToggleLock");
        controller.lockLabel=controller.lockButton.GetComponentInChildren<TextMeshProUGUI>();
        controller.shootButton=Button("Touch_Shoot",panel,new Vector2(150,58),new Vector2(270,66),"TIRER",controller,"_Shoot");
        controller.leftButton=Button("Touch_Aim_Left",panel,new Vector2(-245,-21),new Vector2(82,66),"−2°",controller,"_AimLeft");
        controller.rightButton=Button("Touch_Aim_Right",panel,new Vector2(245,-21),new Vector2(82,66),"+2°",controller,"_AimRight");
        var sliderRoot=Rect("Touch_Power",panel,new Vector2(0,-21),new Vector2(350,66));
        var touchArea=sliderRoot.gameObject.AddComponent<Image>(); touchArea.color=Color.clear; touchArea.raycastTarget=true;
        var slider=sliderRoot.gameObject.AddComponent<Slider>(); slider.minValue=.1f; slider.maxValue=1; slider.value=.35f;
        slider.navigation=new Navigation { mode=Navigation.Mode.None };
        var track=Rect("Track",sliderRoot,Vector2.zero,new Vector2(330,16)).gameObject.AddComponent<Image>(); track.color=new Color(.15f,.27f,.3f);
        var handleArea=Rect("Handle_Area",sliderRoot,Vector2.zero,new Vector2(310,0));
        var handle=Rect("Handle",handleArea,Vector2.zero,new Vector2(42,58)).gameObject.AddComponent<Image>(); handle.color=mint;
        slider.handleRect=handle.rectTransform; slider.targetGraphic=handle;
        UnityEventTools.AddStringPersistentListener(slider.onValueChanged,UdonSharpEditorUtility.GetBackingUdonBehaviour(controller).SendCustomEvent,"_SetPower");
        controller.powerSlider=slider;
        controller.powerLabel=Text("Touch_Power_Label",panel,new Vector2(0,-74),new Vector2(590,35),"PUISSANCE 35 %",23,mint);
        controller.hintLabel=Text("Touch_Help",panel,new Vector2(0,-120),new Vector2(590,42),"Touchez votre putter pour le prendre",22,Color.white); controller.hintLabel.richText=false;
        // Keep the screen canvas registered so VRChat can hide it with its menus.
        canvasObject.SetActive(true);
        UdonSharpEditorUtility.CopyProxyToUdon(controller); UdonSharpEditorUtility.CopyProxyToUdon(golf);
    }
    static RectTransform Rect(string name,Transform parent,Vector2 position,Vector2 size)
    {
        var rect=new GameObject(name,typeof(RectTransform)).GetComponent<RectTransform>(); rect.SetParent(parent,false);
        rect.anchoredPosition=position; rect.sizeDelta=size; return rect;
    }
    static TextMeshProUGUI Text(string name,Transform parent,Vector2 position,Vector2 size,string value,float sizeFont,Color color)
    {
        var text=Rect(name,parent,position,size).gameObject.AddComponent<TextMeshProUGUI>(); text.font=font; text.text=value;
        text.fontSize=sizeFont; text.enableAutoSizing=true; text.fontSizeMin=sizeFont*.75f; text.fontSizeMax=sizeFont;
        text.alignment=TextAlignmentOptions.Center; text.color=color; text.raycastTarget=false; return text;
    }
    static Button Button(string name,Transform parent,Vector2 position,Vector2 size,string label,NocturneMobileControls controller,string method)
    {
        var image=Rect(name,parent,position,size).gameObject.AddComponent<Image>(); image.color=mint;
        var button=image.gameObject.AddComponent<Button>(); button.targetGraphic=image; button.navigation=new Navigation { mode=Navigation.Mode.None };
        UnityEventTools.AddStringPersistentListener(button.onClick,UdonSharpEditorUtility.GetBackingUdonBehaviour(controller).SendCustomEvent,method);
        Text("Label",image.transform,Vector2.zero,size-Vector2.one*6,label,26,new Color(.02f,.045f,.06f)); return button;
    }
}
