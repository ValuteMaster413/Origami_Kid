using System;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;

// Runtime Canvas. No scene/prefab or instruction asset references are modified.
internal sealed class PaperGameUI
{
    private static readonly Color Ink=new Color32(35,47,51,255), Muted=new Color32(85,101,103,255),
        Paper=new Color32(250,247,237,255), Subtle=new Color32(231,231,219,255),
        Accent=new Color32(35,103,94,255), White=Color.white;
    private readonly PaperInstructionPlayer p;
    private readonly GameObject root;
    private readonly Font font;
    private readonly RectTransform titleScreen,settingsScreen,introScreen,reactionPanel,sleepScreen,sleepLinePanel,sleepLogo,menu,hud,result,dialog,stepPanel,toolsPanel,controlsPanel,finishPanel,resultCard;
    private readonly Text stepTitle,stepControls,hintText,stepLegend,angleText,gradeText,resultTitle,resultNote,errorText,snapText,hintLabel,controlsLabel,finishLabel,dialogText;
    private readonly Button prev,next,hint,undo,finish,start;
    private readonly RectTransform progressFill,snapReminder,cameraReminder,tuckTrack,tuckFill,tuckTarget;
    private readonly Text tuckText,introText,introButtonText,reactionText,volumeText;
    private readonly Slider volumeSlider;
    private readonly CanvasGroup resultGroup,sleepLineGroup,sleepLogoGroup;
    private readonly Image sleepShade;
    private bool settingsOpen;
    private int reminderSession=int.MinValue;
    private bool reminderDismissed,cameraReminderDismissed;
    private readonly CanvasScaler scaler;
    private readonly Button[] figures=new Button[4], colors=new Button[4];
    private readonly Text[] figureLabels=new Text[4], colorLabels=new Text[4];
    private OrigamiFigure selected;
    private bool confirmation;
    private Action confirmAction;
    private bool wasVisible=true;
    internal bool HasModal=>confirmation;
    public PaperGameUI(PaperInstructionPlayer player)
    {
        p=player;
        root=new GameObject("Origami - Playtest UI",typeof(RectTransform),typeof(Canvas),typeof(CanvasScaler),typeof(GraphicRaycaster));
        var canvas=root.GetComponent<Canvas>();canvas.renderMode=RenderMode.ScreenSpaceOverlay;canvas.sortingOrder=100;
        scaler=root.GetComponent<CanvasScaler>();scaler.uiScaleMode=CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution=new Vector2(1280,720)/p.UIScale;scaler.screenMatchMode=CanvasScaler.ScreenMatchMode.Expand;
        font=Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        if(!EventSystem.current)
        {
            var existing=UnityEngine.Object.FindAnyObjectByType<EventSystem>();
            if(!existing)
            {
                var events=new GameObject("Origami EventSystem",typeof(EventSystem),typeof(InputSystemUIInputModule));
                // InputSystemUIInputModule initializes its default actions when enabled.
                var module=events.GetComponent<InputSystemUIInputModule>();
                if(module.actionsAsset==null)module.AssignDefaultActions();
            }
        }
        if(EventSystem.current&&!EventSystem.current.GetComponent<InputSystemUIInputModule>())
            Debug.LogWarning("Origami UI: use Input System UI Input Module on the EventSystem.",p);
        var rt=(RectTransform)root.transform;

        // Title is separate from the existing figure selection screen.
        titleScreen=Stretch(rt,"Title");Image(titleScreen,new Color32(31,59,61,255),true);
        var titleCard=Panel(titleScreen,"Title card",.5f,.5f,-270,-205,540,410);
        // The title is part of the author's logo artwork, never duplicated
        // as a text label. Without a logo the reserved area stays empty.
        if(p.TitleLogo)SpriteImage(titleCard,p.TitleLogo,44+p.TitleLogoOffsetX,28,452,190);
        MakeButton(titleCard,"Start",100,244,340,58,()=>{settingsOpen=false;p.StartStory();Refresh();},out _,Accent,White);
        MakeButton(titleCard,"Settings",100,316,340,52,()=>{settingsOpen=true;Refresh();},out _);

        settingsScreen=Stretch(rt,"Settings");Image(settingsScreen,new Color32(20,33,35,175),true);
        var settingsCard=Panel(settingsScreen,"Settings card",.5f,.5f,-230,-140,460,280);
        Label(settingsCard,"Settings",28,24,16,412,42,true);
        Label(settingsCard,"Volume",19,32,76,290,30,true);
        volumeText=Label(settingsCard,"",19,324,76,104,30,true,Accent,TextAnchor.MiddleRight);
        volumeSlider=MakeVolumeSlider(settingsCard,32,115,396,44);
        volumeSlider.SetValueWithoutNotify(p.MasterVolume);
        volumeSlider.onValueChanged.AddListener(value=>{p.SetMasterVolume(value);UpdateVolumeLabel();});
        UpdateVolumeLabel();
        MakeButton(settingsCard,"Back",32,208,396,48,()=>{p.SaveVolume();settingsOpen=false;Refresh();},out _,Accent,White);

        // Room is provided by the author in the existing scene. Text has
        // a normal no-portrait fallback so the intro works before art is added.
        introScreen=Stretch(rt,"Introduction");Image(introScreen,new Color32(0,0,0,0),true);
        var introCard=Panel(introScreen,"Child's dialogue",.5f,0,-340,28,680,168);
        bool hasPortrait=p.ChildPortrait!=null;
        if(hasPortrait)SpriteImage(introCard,p.ChildPortrait,14,14,110,140);
        float introX=hasPortrait?140:24;
        introText=Label(introCard,"",22,introX,18,656-introX,90,false,Ink);
        MakeButton(introCard,"Next",516,114,144,42,()=>{p.ContinueStory();Refresh();},out introButtonText,Accent,White);

        // Menu: choose a color and a figure independently. Free mode starts with the selected color.
        menu=Stretch(rt,"Menu");Image(menu,new Color32(31,42,45,165),true);
        var card=Panel(menu,"Choose",.5f,.5f,-340,-282,680,564);
        Label(card,"Origami homework",28,16,16,390,42,true);
        Label(card,"Pick a figure and a paper colour.",17,16,61,420,26,false,Muted);
        MakeButton(card,"Free mode",510,24,150,44,()=>{p.StartFreeMode();Refresh();},out _);
        Label(card,"FIGURE",14,18,108,300,25,true,Muted);
        var names=new[]{"Heart\nEasy","Penguin\nMedium","Airplane\nHard","Fox\nExpert"};
        for(int i=0;i<4;i++)
        {
            int k=i;figures[i]=MakeButton(card,names[i],18+(i%2)*326,142+(i/2)*83,318,72,()=>{selected=(OrigamiFigure)k;Refresh();},out figureLabels[i]);
            if(p.Find((OrigamiFigure)i)==null)figures[i].interactable=false;
        }
        for(int i=0;i<4;i++)if(p.Find((OrigamiFigure)i)!=null){selected=(OrigamiFigure)i;break;}
        Label(card,"PAPER COLOUR",14,18,318,600,26,true,Muted);
        for(int i=0;i<4;i++)
        {
            int k=i;colors[i]=MakeButton(card,((PaperColor)i).ToString(),18+i*162,355,154,58,()=>{p.ChooseColor((PaperColor)k);Refresh();},out colorLabels[i],PaperPalette.Get((PaperColor)i),cue:PaperAudioController.Cue.Color);
        }
        start=MakeButton(card,"Start folding",18,437,644,57,()=>{p.SetInstruction(p.Find(selected));Refresh();},out _,Accent,White);
        Label(card,"Free mode has no instructions or grade.",15,18,507,p.HasTitleScreen?460:644,36,false,Muted);
        if(p.HasTitleScreen)MakeButton(card,"Title",522,501,140,38,()=>{p.OpenTitle();Refresh();},out _);

        hud=Stretch(rt,"Play");
        stepPanel=Panel(hud,"Steps",0,1,16,-355,306,339);
        stepTitle=Label(stepPanel,"",23,14,12,278,34,true);
        var track=At(stepPanel,"Progress",14,55,278,6);Image(track,Subtle,false);
        progressFill=Stretch(track,"Fill");progressFill.anchorMax=new Vector2(0,1);Image(progressFill,Accent,false);
        stepControls=Label(stepPanel,"",19,14,73,278,58,true);
        stepLegend=Label(stepPanel,"",15,14,132,278,56,false,Muted);
        angleText=Label(stepPanel,"",17,14,109,278,30,true,Accent,TextAnchor.MiddleLeft);
        tuckText=Label(stepPanel,"",17,14,109,278,28,true,Accent,TextAnchor.MiddleLeft);
        tuckTrack=At(stepPanel,"Tuck depth",14,141,278,8);Image(tuckTrack,Subtle,false);
        tuckFill=Stretch(tuckTrack,"Accepted depth");tuckFill.anchorMax=new Vector2(0,1);Image(tuckFill,Accent,false);
        tuckTarget=At(tuckTrack,"Recorded target",0,-3,3,14);Image(tuckTarget,new Color32(179,119,24,255),false);
        Show(tuckText.rectTransform,false);Show(tuckTrack,false);
        prev=MakeButton(stepPanel,"Previous",14,200,132,42,()=>{p.Previous();Refresh();},out _,cue:PaperAudioController.Cue.Page);
        next=MakeButton(stepPanel,"Next",160,200,132,42,()=>{p.Next();Refresh();},out _,Accent,White,PaperAudioController.Cue.Page);
        hint=MakeButton(stepPanel,"Hint",14,252,278,43,()=>{p.ToggleHint();Refresh();},out hintLabel);
        hintText=Label(stepPanel,"",16,14,305,278,88,false);
        // Right-side controls never cover the central sheet at the reference resolution.
        toolsPanel=Panel(hud,"Tools",1,1,-272,-238,256,222);
        MakeButton(toolsPanel,"Menu",14,12,228,40,()=>Ask("Leave this sheet? Your current folds will be lost.",p.OpenMenu),out _);
        undo=MakeButton(toolsPanel,"Undo  /  Ctrl+Z",14,60,228,40,()=>{p.Controller.Undo();Refresh();},out _,cue:PaperAudioController.Cue.None);
        var snapButton=MakeButton(toolsPanel,"Snap [G]",14,108,110,42,()=>{p.Controller.ToggleSnapping();Refresh();},out snapText,cue:PaperAudioController.Cue.None);
        snapText.fontSize=15;
        // Position relative to Snap, but keep the card a sibling so its
        // clicks never bubble up to Snap itself. The rest of the sheet remains interactive.
        var snapRect=snapButton.GetComponent<RectTransform>();
        snapReminder=At(toolsPanel,"Snap tutorial",snapRect.anchoredPosition.x-226,-snapRect.anchoredPosition.y-42,202,126);
        Image(snapReminder,Accent,true);
        Label(snapReminder,"Press G or click",17,10,7,182,24,true,White);
        Label(snapReminder,"Snap aligns folds. Turn it off for free folding.",14,10,32,182,45,false,White);
        MakeButton(snapReminder,"OK",10,86,182,30,()=>{reminderDismissed=true;Refresh();},out _,Paper,Ink);
        ReminderArrow(snapReminder,new Vector2(202,63),new Vector2(223,63));
        ReminderArrow(snapReminder,new Vector2(216,56),new Vector2(223,63));
        ReminderArrow(snapReminder,new Vector2(216,70),new Vector2(223,63));
        Show(snapReminder,false);
        MakeButton(toolsPanel,"View [R]",132,108,110,42,p.ResetView,out _);
        var controlsButton=MakeButton(toolsPanel,"Controls",14,158,228,48,()=>{p.ToggleControls();Refresh();},out controlsLabel);

        // Independent, dismissible camera reminder. Place it below the
        // Snap callout, with an arrow back to the full Controls button.
        const string cameraKeys="WASD — move camera\nQ/E — orbit camera\nMMB on paper — rotate\nMMB on background — orbit\nWheel — zoom";
        var controlsRect=controlsButton.GetComponent<RectTransform>();
        float controlsTop=-controlsRect.anchoredPosition.y;
        cameraReminder=At(toolsPanel,"Camera tutorial",controlsRect.anchoredPosition.x-226,controlsTop+46,202,166);
        Image(cameraReminder,Accent,true);
        Label(cameraReminder,"Camera controls",17,10,7,182,24,true,White);
        Label(cameraReminder,cameraKeys,14,10,32,182,92,false,White);
        MakeButton(cameraReminder,"OK",10,128,182,30,()=>{cameraReminderDismissed=true;Refresh();},out _,Paper,Ink);
        ReminderArrow(cameraReminder,new Vector2(202,8),new Vector2(223,-22));
        ReminderArrow(cameraReminder,new Vector2(212,-18),new Vector2(223,-22));
        ReminderArrow(cameraReminder,new Vector2(223,-10),new Vector2(223,-22));
        Show(cameraReminder,false);

        // The full reference remains available after either reminder is closed.
        controlsPanel=Panel(hud,"Controls",1,1,-272,-545,256,298);
        Label(controlsPanel,"Mouse & keyboard",18,14,8,228,26,true);
        Label(controlsPanel,"LMB drag — all layers\nShift + LMB — one layer\nCtrl + LMB — inside fold\nCtrl + Shift + LMB — outside fold\nAlt + click — select a fold\nCtrl + Alt + LMB — tuck\nAlt + move — edit; release Alt to apply\n"+cameraKeys+"\nG — snap  •  R — reset view\nCtrl+Z — undo  •  Esc — cancel",14,14,36,228,254,false);

        finishPanel=Panel(hud,"Finish",1,0,-272,16,256,84);
        finish=MakeButton(finishPanel,"Ready",14,14,228,56,()=>{if(p.CurrentMode==PaperInstructionPlayer.Mode.Free)Ask("Replace this sheet? Your current folds will be lost.",p.NewSheet);else{p.Ready();Refresh();}},out finishLabel,Accent,White,PaperAudioController.Cue.None);
        errorText=Label(hud,"",16,0,0,1,1,false); // anchored below the step panel
        Place(errorText.rectTransform,0,1,16,-482,306,48);

        // Non-modal speech: cannot consume a paper click or lock a drag.
        reactionPanel=At(hud,"Child reaction",0,0,306,96);
        Place(reactionPanel,0,0,16,16,306,96);Image(reactionPanel,Paper,false);
        if(hasPortrait)SpriteImage(reactionPanel,p.ChildPortrait,12,12,72,72);
        float reactionX=hasPortrait?96:14;
        reactionText=Label(reactionPanel,"",20,reactionX,10,294-reactionX,76,true,Ink,TextAnchor.MiddleLeft);
        Show(reactionPanel,false);

        // The figure itself remains visible in 3D on the left. The grade
        // card is a separate, gently revealed UI panel on the right.
        result=Stretch(rt,"Result");
        resultCard=Panel(result,"Result card",1,.5f,-386,-233,370,466);
        resultGroup=resultCard.gameObject.AddComponent<CanvasGroup>();
        resultTitle=Label(resultCard,"Homework complete!",27,20,12,330,64,true,Ink,TextAnchor.MiddleCenter);
        Label(resultCard,"Folding grade",17,20,79,330,26,false,Muted,TextAnchor.MiddleCenter);
        gradeText=Label(resultCard,"",96,20,100,330,122,true,Accent,TextAnchor.MiddleCenter);
        var note=At(resultCard,"Child response",20,239,330,86);Image(note,Subtle,false);
        if(hasPortrait)SpriteImage(note,p.ChildPortrait,8,7,72,72);
        float noteX=hasPortrait?88:12;
        resultNote=Label(note,"",19,noteX,8,318-noteX,70,false,Ink,TextAnchor.MiddleLeft);
        MakeButton(resultCard,"Try again",20,342,330,48,()=>{p.Retry();Refresh();},out _);
        MakeButton(resultCard,"Go to sleep",20,400,330,50,()=>{p.GoToSleep();Refresh();},out _,Accent,White);

        sleepScreen=Stretch(rt,"Bedtime");sleepShade=Image(sleepScreen,new Color32(0,0,0,0),true);
        sleepLinePanel=Panel(sleepScreen,"Goodnight",.5f,0,-330,28,660,112);
        sleepLineGroup=sleepLinePanel.gameObject.AddComponent<CanvasGroup>();
        if(hasPortrait)SpriteImage(sleepLinePanel,p.ChildPortrait,12,10,88,92);
        float sleepX=hasPortrait?112:20;
        Label(sleepLinePanel,"Finally... Now I can get some sleep.",22,sleepX,14,640-sleepX,84,false,Ink,TextAnchor.MiddleLeft);
        sleepLogo=Panel(sleepScreen,"Bedtime logo",.5f,.5f,-250,-110,500,220);
        // Keep only the actual sprite on the fully dark screen, no card background.
        sleepLogo.GetComponent<Image>().color=Color.clear;
        sleepLogo.GetComponent<Image>().raycastTarget=false;
        if(p.BedtimeLogo)SpriteImage(sleepLogo,p.BedtimeLogo,p.BedtimeLogoOffsetX,0,500,220);
        sleepLogoGroup=sleepLogo.gameObject.AddComponent<CanvasGroup>();

        dialog=Stretch(rt,"Confirm");Image(dialog,new Color32(31,42,45,160),true);
        var confirm=Panel(dialog,"Confirm card",.5f,.5f,-240,-112,480,224);
        dialogText=Label(confirm,"",23,22,18,436,108,true,Ink,TextAnchor.MiddleCenter);
        MakeButton(confirm,"Keep folding",22,150,212,52,()=>{confirmation=false;confirmAction=null;Refresh();},out _);
        MakeButton(confirm,"Continue",246,150,212,52,()=>{var action=confirmAction;confirmation=false;confirmAction=null;action?.Invoke();Refresh();},out _,Accent,White);
        Refresh();
    }
    private void Ask(string message,Action action){dialogText.text=message;confirmation=true;confirmAction=action;p.Controller.Cancel();Refresh();}
    internal void Dispose(){if(root)UnityEngine.Object.Destroy(root);}
    internal void SetVisible(bool value)
    {
        if(!root||wasVisible==value)return;
        wasVisible=value;root.SetActive(value);if(!value){confirmation=false;confirmAction=null;settingsOpen=false;}
    }
    private static bool Hit(RectTransform r,Vector2 point)=>r.gameObject.activeInHierarchy&&RectTransformUtility.RectangleContainsScreenPoint(r,point,null);
    internal bool BlocksPointer(Vector2 screen)=>Hit(titleScreen,screen)||Hit(settingsScreen,screen)||Hit(introScreen,screen)||Hit(sleepScreen,screen)||Hit(menu,screen)||Hit(dialog,screen)||Hit(stepPanel,screen)||Hit(toolsPanel,screen)||Hit(snapReminder,screen)||Hit(cameraReminder,screen)||Hit(controlsPanel,screen)||Hit(finishPanel,screen)||Hit(resultCard,screen);
    internal void Refresh()
    {
        if(!root)return;
        var mode=p.CurrentMode;
        bool playing=mode==PaperInstructionPlayer.Mode.Guided||mode==PaperInstructionPlayer.Mode.Free;
        bool guided=mode==PaperInstructionPlayer.Mode.Guided;
        bool titleVisible=mode==PaperInstructionPlayer.Mode.Title;
        bool introVisible=mode==PaperInstructionPlayer.Mode.Intro;
        if(!titleVisible)settingsOpen=false;
        Show(titleScreen,titleVisible);Show(settingsScreen,titleVisible&&settingsOpen);
        Show(introScreen,introVisible);
        bool sleeping=mode==PaperInstructionPlayer.Mode.Sleep;
        Show(sleepScreen,sleeping);
        if(sleeping)
        {
            float fade=p.SleepFade;
            sleepShade.color=new Color(0f,0f,0f,fade);
            sleepLineGroup.alpha=1f-fade;
            sleepLogoGroup.alpha=p.SleepLogoAlpha;
            Show(sleepLinePanel,fade<.999f);Show(sleepLogo,p.BedtimeLogo!=null&&p.SleepLogoAlpha>.001f);
        }
        if(introVisible)
        {
            introText.text=p.IntroLine;introButtonText.text=p.LastIntroLine?"Continue":"Next";
        }
        string line=playing&&!confirmation?p.ReactionLine:"";
        Show(reactionPanel,!string.IsNullOrEmpty(line));
        if(!string.IsNullOrEmpty(line))reactionText.text=line;
        Show(menu,mode==PaperInstructionPlayer.Mode.Menu);Show(hud,playing);Show(result,mode==PaperInstructionPlayer.Mode.Result);Show(dialog,confirmation);
        RefreshReminders(playing);
        var reference=new Vector2(1280,720)/p.UIScale;
        if(scaler.referenceResolution!=reference)scaler.referenceResolution=reference;
        if(mode==PaperInstructionPlayer.Mode.Menu)
        {
            for(int i=0;i<4;i++)
            {
                figures[i].interactable=p.Find((OrigamiFigure)i)!=null;
                bool chosen=(int)selected==i;
                Tint(figures[i],chosen?Accent:Subtle);figureLabels[i].color=chosen?White:Ink;
                colorLabels[i].text=((int)p.ColorChoice==i?"* ":"")+((PaperColor)i).ToString();
            }
            start.interactable=p.Find(selected)!=null;
        }
        if(playing)
        {
            var step=p.CurrentStep;bool busy=p.Busy;
            var instruction=p.CurrentInstruction;
            stepTitle.text=guided?instruction.figure+"  •  "+(step==null?"Finished":$"{p.Index+1}/{instruction.steps.Count}"):"Free mode";
            progressFill.anchorMax=new Vector2(guided?(float)p.Index/Mathf.Max(1,instruction.steps.Count):0,1);
            // The control combination is a necessary input label, not a prose hint.
            // Screen rotation and Alt-only angle edits need an explicit instruction.
            bool flip=guided&&step!=null&&step.action==PaperInstructionAction.FlipPaper;
            bool angleOnly=guided&&step!=null&&step.action==PaperInstructionAction.AdjustLastAngle;
            bool selectAngle=guided&&step!=null&&PaperInstructionCapture.IsSelectedAngleAction(step.action);
            bool tuckStep=guided&&step!=null&&step.action==PaperInstructionAction.MuzzleTuck;
            bool showExplanation=flip||angleOnly||selectAngle||tuckStep;
            bool hasStep=guided&&step!=null;
            stepControls.text=hasStep?(selectAngle?"Alt + click, then Alt + move":angleOnly?"Alt + move":step.controls):"";
            Show(stepControls.rectTransform,hasStep);
            stepLegend.text=flip?"Hold the wheel on the sheet and turn it over.":
                angleOnly?AltInstruction(step):selectAngle?PaperInstructionCapture.SelectionInstruction(step):
                tuckStep?TuckInstruction(step):"";
            Show(stepLegend.rectTransform,showExplanation);
            stepLegend.rectTransform.anchoredPosition=new Vector2(14,-109);
            stepLegend.rectTransform.sizeDelta=new Vector2(278,angleOnly||selectAngle?70:48);
            stepControls.rectTransform.sizeDelta=new Vector2(278,36);
            Show(prev.GetComponent<RectTransform>(),guided);Show(next.GetComponent<RectTransform>(),guided);Show(hint.GetComponent<RectTransform>(),guided);
            bool showHint=guided&&step!=null&&p.Hint;Show(hintText.rectTransform,showHint);
            // Preserve authored hints. Only replace the recorder's legacy
            // stock text, which still describes a held LMB drag.
            hintText.text=showHint?(selectAngle&&step.instruction!=null&&step.instruction.StartsWith("Grab the highlighted corner or edge and drag ")?
                PaperInstructionCapture.SelectionInstruction(step):step.instruction):"";
            // Reclaim the space from removed explanatory text rather than leaving a gap.
            float navY=angleOnly||selectAngle?186:flip||tuckStep?164:hasStep?113:77;
            bool showTuck=tuckStep||p.Controller.IsTucking;
            Show(tuckText.rectTransform,showTuck);Show(tuckTrack,showTuck);
            if(showTuck)
            {
                bool hasDepth=p.Controller.TryGetTuckDepth(out float depth);
                float target=tuckStep?Mathf.Clamp01(step.angleAfter/180f):0f;
                string current=hasDepth?(depth*100f).ToString("0")+"%":"—";
                tuckText.text="Depth: "+current+(tuckStep?"    Target: "+(target*100f).ToString("0")+"%":"");
                float y=guided?navY:55;
                tuckText.rectTransform.anchoredPosition=new Vector2(14,-y);
                tuckTrack.anchoredPosition=new Vector2(14,-y-31);
                tuckFill.anchorMax=new Vector2(hasDepth?depth:0f,1);
                Show(tuckTarget,tuckStep);
                tuckTarget.anchoredPosition=new Vector2(Mathf.Clamp(target*278f-1.5f,0f,275f),3f);
                navY+=49;
            }
            // Keep the accepted, live angle next to the instructions.
            // Recorded target angles are a guide, never a gate for progression.
            bool targetAngle=hasStep&&(angleOnly||selectAngle||step.adjustableAngle);
            bool showAngle=!showTuck&&(targetAngle||p.Controller.IsAdjustingAngle);
            Show(angleText.rectTransform,showAngle);
            if(showAngle)
            {
                bool hasAngle=p.Controller.TryGetDisplayAngle(out float currentAngle);
                // The raw signed angle is intentional for corner motions.
                string current=hasAngle?currentAngle.ToString("0")+"°":"—";
                string prefix=targetAngle&&!angleOnly&&!busy?"Active: ":"Angle: ";
                angleText.text=prefix+current+(targetAngle?"    Target: "+step.angleAfter.ToString("0")+"°":"");
                angleText.rectTransform.anchoredPosition=new Vector2(14,guided?-navY:-55);
                navY+=36;
            }
            prev.GetComponent<RectTransform>().anchoredPosition=new Vector2(14,-navY);
            next.GetComponent<RectTransform>().anchoredPosition=new Vector2(160,-navY);
            hint.GetComponent<RectTransform>().anchoredPosition=new Vector2(14,-navY-52);
            float hintY=navY+105;
            hintText.rectTransform.anchoredPosition=new Vector2(14,-hintY);
            float hintHeight=showHint?Mathf.Clamp(hintText.preferredHeight+8,44,180):0;
            hintText.rectTransform.sizeDelta=new Vector2(278,hintHeight);
            var size=stepPanel.sizeDelta;
            size.y=guided?(showHint?hintY+hintHeight+14:navY+109):(showTuck?111:showAngle?101:72);
            stepPanel.sizeDelta=size;stepPanel.anchoredPosition=new Vector2(16,-16-size.y);
            errorText.rectTransform.anchoredPosition=new Vector2(16,-16-size.y-52);
            // Bottom-left anchored panels have a top offset defined by their height.
            prev.interactable=guided&&p.Index>0&&!busy;next.interactable=guided&&step!=null&&!busy;
            hint.interactable=guided&&step!=null;hintLabel.text=p.Hint?"Hide hint":"Hint";
            undo.interactable=p.Controller.CanUndo;finish.interactable=!busy;
            snapText.text=p.Controller.SnappingEnabled?"Snap ON [G]":"Snap OFF [G]";
            controlsLabel.text=p.Controls?"Hide controls":"Controls";Show(controlsPanel,p.Controls);
            finishLabel.text=guided?"Ready":"New sheet";
            // Reuse the existing small error label, not a new bottom panel.
            errorText.text=!string.IsNullOrEmpty(p.Error)?p.Error:p.Controller.FoldBlocked?"Fold blocked by another layer. Open it first.":"";
            Show(errorText.rectTransform,!string.IsNullOrEmpty(errorText.text));
        }
        if(mode==PaperInstructionPlayer.Mode.Result)
        {
            float reveal=p.ResultReveal;
            Show(resultCard,reveal>.001f);
            resultGroup.alpha=reveal;
            resultGroup.interactable=p.ResultButtonsReady;
            resultGroup.blocksRaycasts=p.ResultButtonsReady;
            resultTitle.text="Homework complete!";
            gradeText.text=p.Grade;
            resultNote.text=p.EndingLine;
        }
        else Show(resultCard,false);
    }
    private void RefreshReminders(bool playing)
    {
        if(!playing){Show(snapReminder,false);Show(cameraReminder,false);return;}
        if(reminderSession!=p.SessionId)
        {
            reminderSession=p.SessionId;
            reminderDismissed=false;cameraReminderDismissed=false;
        }
        // Only OK dismisses the card for this session. Snap and page changes
        // deliberately do not affect it; temporary dialogs hide it without resetting it.
        Show(snapReminder,!confirmation&&!reminderDismissed);
        Show(cameraReminder,!confirmation&&!cameraReminderDismissed);
    }
    private static void ReminderArrow(RectTransform parent,Vector2 a,Vector2 b)
    {
        var d=b-a;
        var line=At(parent,"Arrow",a.x,a.y,d.magnitude,3.5f);
        line.pivot=new Vector2(0f,.5f);
        line.anchoredPosition=new Vector2(a.x,-a.y);
        line.localRotation=Quaternion.Euler(0,0,-Mathf.Atan2(d.y,d.x)*Mathf.Rad2Deg);
        Image(line,Accent,false);
    }
    private static string TuckInstruction(PaperInstructionStep step)
    {
        int direction=step.verticalDrag!=0?step.verticalDrag:(step.angleAfter>step.angleBefore?-1:1);
        return (direction<0?"Drag down to tuck.":"Drag up to reopen.")+" Match the target depth, then release LMB.";
    }
    private static string AltInstruction(PaperInstructionStep step)
    {
        string direction=step.verticalDrag>0?"up":step.verticalDrag<0?"down":"vertically";
        string action=Mathf.Abs(step.angleAfter)<1f&&Mathf.Abs(step.angleBefore)>1f?
            "unfold the active fold":"adjust the active fold";
        return "Hold Alt and move the mouse "+direction+" to "+action+".";
    }
    private static void Show(RectTransform r,bool visible){if(r.gameObject.activeSelf!=visible)r.gameObject.SetActive(visible);}
    private static RectTransform Stretch(RectTransform parent,string name)
    {
        var r=new GameObject(name,typeof(RectTransform)).GetComponent<RectTransform>();r.SetParent(parent,false);
        r.anchorMin=Vector2.zero;r.anchorMax=Vector2.one;r.offsetMin=r.offsetMax=Vector2.zero;return r;
    }
    private static RectTransform At(RectTransform parent,string name,float x,float y,float width,float height)
    {
        var r=new GameObject(name,typeof(RectTransform)).GetComponent<RectTransform>();r.SetParent(parent,false);
        r.anchorMin=r.anchorMax=new Vector2(0,1);r.pivot=new Vector2(0,1);r.anchoredPosition=new Vector2(x,-y);r.sizeDelta=new Vector2(width,height);return r;
    }
    private static void Place(RectTransform r,float ax,float ay,float x,float y,float w,float h)
    {
        r.anchorMin=r.anchorMax=new Vector2(ax,ay);r.pivot=Vector2.zero;r.anchoredPosition=new Vector2(x,y);r.sizeDelta=new Vector2(w,h);
    }
    private static RectTransform Panel(RectTransform parent,string name,float ax,float ay,float x,float y,float w,float h)
    {
        var r=At(parent,name,0,0,w,h);Place(r,ax,ay,x,y,w,h);Image(r,Paper,true);return r;
    }
    private static Image Image(RectTransform r,Color color,bool raycast)
    {
        var img=r.gameObject.AddComponent<Image>();img.color=color;img.raycastTarget=raycast;return img;
    }
    private Text Label(RectTransform parent,string value,int size,float x,float y,float w,float h,bool bold,Color? color=null,TextAnchor align=TextAnchor.UpperLeft)
    {
        var r=At(parent,"Label",x,y,w,h);var t=r.gameObject.AddComponent<Text>();
        t.font=font;t.fontSize=size;t.fontStyle=bold?FontStyle.Bold:FontStyle.Normal;t.color=color??Ink;
        t.alignment=align;t.horizontalOverflow=HorizontalWrapMode.Wrap;t.verticalOverflow=VerticalWrapMode.Truncate;
        t.raycastTarget=false;t.text=value;return t;
    }
    private Button MakeButton(RectTransform parent,string name,float x,float y,float w,float h,Action action,out Text label,Color? background=null,Color? foreground=null,PaperAudioController.Cue cue=PaperAudioController.Cue.Click)
    {
        var r=At(parent,name,x,y,w,h);var img=Image(r,White,true);var b=r.gameObject.AddComponent<Button>();b.targetGraphic=img;
        b.navigation=new Navigation{mode=Navigation.Mode.None};Tint(b,background??Subtle);
        label=Label(r,name,17,5,3,w-10,h-6,true,foreground??Ink,TextAnchor.MiddleCenter);
        b.onClick.AddListener(()=>
        {
            var audioFeedback=p.AudioFeedback;
            if(audioFeedback)audioFeedback.Play(cue);
            action();
        });return b;
    }
    private void UpdateVolumeLabel(){volumeText.text=Mathf.RoundToInt(p.MasterVolume*100f)+"%";}
    private static void SpriteImage(RectTransform parent,Sprite sprite,float x,float y,float w,float h)
    {
        if(!sprite)return;
        var image=Image(At(parent,"Art",x,y,w,h),White,false);image.sprite=sprite;image.preserveAspect=true;
    }
    private static Slider MakeVolumeSlider(RectTransform parent,float x,float y,float w,float h)
    {
        var rect=At(parent,"Master volume",x,y,w,h);
        Image(rect,new Color32(0,0,0,0),true);
        var slider=rect.gameObject.AddComponent<Slider>();
        var track=At(rect,"Track",11,(h-10)*.5f,w-22,10);Image(track,Subtle,false);
        var fill=Stretch(track,"Fill");Image(fill,Accent,false);
        var slideArea=At(rect,"Handle area",11,0,w-22,h);
        var handle=At(slideArea,"Handle",0,0,22,32);
        handle.anchorMin=handle.anchorMax=new Vector2(0,.5f);handle.pivot=new Vector2(.5f,.5f);handle.anchoredPosition=Vector2.zero;
        var handleImage=Image(handle,Accent,true);
        slider.direction=Slider.Direction.LeftToRight;slider.minValue=0f;slider.maxValue=1f;
        slider.fillRect=fill;slider.handleRect=handle;slider.targetGraphic=handleImage;
        slider.navigation=new Navigation{mode=Navigation.Mode.None};
        return slider;
    }
    private static void Tint(Button b,Color c)
    {
        var state=b.colors;state.normalColor=c;state.highlightedColor=Color.Lerp(c,White,.25f);
        state.pressedColor=Color.Lerp(c,Ink,.15f);state.selectedColor=state.normalColor;state.disabledColor=new Color32(197,198,193,255);
        state.colorMultiplier=1;state.fadeDuration=.08f;if(!b.colors.Equals(state))b.colors=state;
    }
}
