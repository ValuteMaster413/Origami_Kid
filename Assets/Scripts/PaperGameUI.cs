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
    private readonly RectTransform menu,hud,result,dialog,stepPanel,toolsPanel,controlsPanel,finishPanel,resultCard;
    private readonly Text stepTitle,stepControls,hintText,stepLegend,angleText,gradeText,resultTitle,resultNote,errorText,snapText,hintLabel,controlsLabel,finishLabel,dialogText;
    private readonly Button prev,next,hint,undo,finish,start;
    private readonly RectTransform progressFill;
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
            var existing=UnityEngine.Object.FindFirstObjectByType<EventSystem>();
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
        Label(card,"Free mode has no instructions or grade.",15,18,507,644,36,false,Muted);

        hud=Stretch(rt,"Play");
        stepPanel=Panel(hud,"Steps",0,1,16,-355,306,339);
        stepTitle=Label(stepPanel,"",23,14,12,278,34,true);
        var track=At(stepPanel,"Progress",14,55,278,6);Image(track,Subtle,false);
        progressFill=Stretch(track,"Fill");progressFill.anchorMax=new Vector2(0,1);Image(progressFill,Accent,false);
        stepControls=Label(stepPanel,"",19,14,73,278,58,true);
        stepLegend=Label(stepPanel,"",15,14,132,278,56,false,Muted);
        angleText=Label(stepPanel,"",17,14,109,278,30,true,Accent,TextAnchor.MiddleLeft);
        prev=MakeButton(stepPanel,"Previous",14,200,132,42,()=>{p.Previous();Refresh();},out _,cue:PaperAudioController.Cue.Page);
        next=MakeButton(stepPanel,"Next",160,200,132,42,()=>{p.Next();Refresh();},out _,Accent,White,PaperAudioController.Cue.Page);
        hint=MakeButton(stepPanel,"Hint",14,252,278,43,()=>{p.ToggleHint();Refresh();},out hintLabel);
        hintText=Label(stepPanel,"",16,14,305,278,88,false);
        // Right-side controls never cover the central sheet at the reference resolution.
        toolsPanel=Panel(hud,"Tools",1,1,-272,-238,256,222);
        MakeButton(toolsPanel,"Menu",14,12,228,40,()=>Ask("Leave this sheet? Your current folds will be lost.",p.OpenMenu),out _);
        undo=MakeButton(toolsPanel,"Undo  /  Ctrl+Z",14,60,228,40,()=>{p.Controller.Undo();Refresh();},out _,cue:PaperAudioController.Cue.None);
        MakeButton(toolsPanel,"Snap [G]",14,108,110,42,()=>{p.Controller.ToggleSnapping();Refresh();},out snapText,cue:PaperAudioController.Cue.None);
        MakeButton(toolsPanel,"View [R]",132,108,110,42,p.ResetView,out _);
        MakeButton(toolsPanel,"Controls",14,158,228,48,()=>{p.ToggleControls();Refresh();},out controlsLabel);

        controlsPanel=Panel(hud,"Controls",1,1,-272,-615,256,368);
        Label(controlsPanel,"Mouse & keyboard",18,14,12,228,28,true);
        Label(controlsPanel,"LMB drag — all layers\nShift + LMB — one layer\nCtrl + LMB — inside fold\nCtrl + Shift + LMB — outside fold\nAlt + click — select a fold\nCtrl + Alt + LMB — tuck\nAlt + move — edit; release Alt to apply\nMMB on paper — rotate paper\nMMB on background — orbit\nWheel — zoom\nG — snap  •  R — reset view\nCtrl+Z — undo  •  Esc — cancel",15,14,48,228,310,false);

        finishPanel=Panel(hud,"Finish",1,0,-272,16,256,84);
        finish=MakeButton(finishPanel,"Ready",14,14,228,56,()=>{if(p.CurrentMode==PaperInstructionPlayer.Mode.Free)Ask("Replace this sheet? Your current folds will be lost.",p.NewSheet);else{p.Ready();Refresh();}},out finishLabel,Accent,White,PaperAudioController.Cue.None);
        errorText=Label(hud,"",16,0,0,1,1,false); // anchored below the step panel
        Place(errorText.rectTransform,0,1,16,-482,306,48);

        result=Stretch(rt,"Result");
        resultCard=Panel(result,"Result card",1,.5f,-386,-217,370,434);
        resultTitle=Label(resultCard,"Homework complete",27,20,16,330,68,true,Ink,TextAnchor.MiddleCenter);
        gradeText=Label(resultCard,"",95,20,92,330,126,true,Accent,TextAnchor.MiddleCenter);
        resultNote=Label(resultCard,"",20,20,230,330,64,false,Muted,TextAnchor.MiddleCenter);
        MakeButton(resultCard,"Try again",20,310,330,50,()=>{p.Retry();Refresh();},out _,Accent,White);
        MakeButton(resultCard,"Main menu",20,370,330,46,()=>{p.OpenMenu();Refresh();},out _);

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
        wasVisible=value;root.SetActive(value);if(!value){confirmation=false;confirmAction=null;}
    }
    private static bool Hit(RectTransform r,Vector2 point)=>r.gameObject.activeInHierarchy&&RectTransformUtility.RectangleContainsScreenPoint(r,point,null);
    internal bool BlocksPointer(Vector2 screen)=>Hit(menu,screen)||Hit(dialog,screen)||Hit(stepPanel,screen)||Hit(toolsPanel,screen)||Hit(controlsPanel,screen)||Hit(finishPanel,screen)||Hit(resultCard,screen);
    internal void Refresh()
    {
        if(!root)return;
        var mode=p.CurrentMode;
        bool playing=mode==PaperInstructionPlayer.Mode.Guided||mode==PaperInstructionPlayer.Mode.Free;
        bool guided=mode==PaperInstructionPlayer.Mode.Guided;
        Show(menu,mode==PaperInstructionPlayer.Mode.Menu);Show(hud,playing);Show(result,mode==PaperInstructionPlayer.Mode.Result);Show(dialog,confirmation);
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
            bool showExplanation=flip||angleOnly||selectAngle;
            bool hasStep=guided&&step!=null;
            stepControls.text=hasStep?(selectAngle?"Alt + click, then Alt + move":angleOnly?"Alt + move":step.controls):"";
            Show(stepControls.rectTransform,hasStep);
            stepLegend.text=flip?"Hold the wheel on the sheet and turn it over.":
                angleOnly?AltInstruction(step):selectAngle?PaperInstructionCapture.SelectionInstruction(step):"";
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
            float navY=angleOnly||selectAngle?186:flip?164:hasStep?113:77;
            // Keep the accepted, live angle next to the instructions.
            // Recorded target angles are a guide, never a gate for progression.
            bool targetAngle=hasStep&&(angleOnly||selectAngle||step.adjustableAngle);
            bool showAngle=targetAngle||p.Controller.IsAdjustingAngle;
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
            size.y=guided?(showHint?hintY+hintHeight+14:navY+109):(showAngle?101:72);
            stepPanel.sizeDelta=size;stepPanel.anchoredPosition=new Vector2(16,-16-size.y);
            errorText.rectTransform.anchoredPosition=new Vector2(16,-16-size.y-52);
            // Bottom-left anchored panels have a top offset defined by their height.
            prev.interactable=guided&&p.Index>0&&!busy;next.interactable=guided&&step!=null&&!busy;
            hint.interactable=guided&&step!=null;hintLabel.text=p.Hint?"Hide hint":"Hint";
            undo.interactable=p.Controller.CanUndo;finish.interactable=!busy;
            snapText.text=p.Controller.SnappingEnabled?"Snap: ON":"Snap: OFF";
            controlsLabel.text=p.Controls?"Hide controls":"Controls";Show(controlsPanel,p.Controls);
            finishLabel.text=guided?"Ready":"New sheet";
            // Reuse the existing small error label, not a new bottom panel.
            errorText.text=!string.IsNullOrEmpty(p.Error)?p.Error:p.Controller.FoldBlocked?"Fold blocked by another layer. Open it first.":"";
            Show(errorText.rectTransform,!string.IsNullOrEmpty(errorText.text));
        }
        if(mode==PaperInstructionPlayer.Mode.Result)
        {
            resultTitle.text=p.CurrentInstruction.figure+" complete";
            gradeText.text=p.Grade;
            resultNote.text=p.Score>=85?"Great job!":p.Score>=55?"Nice effort!":"Keep practising!";
        }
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
    private static void Tint(Button b,Color c)
    {
        var state=b.colors;state.normalColor=c;state.highlightedColor=Color.Lerp(c,White,.25f);
        state.pressedColor=Color.Lerp(c,Ink,.15f);state.selectedColor=state.normalColor;state.disabledColor=new Color32(197,198,193,255);
        state.colorMultiplier=1;state.fadeDuration=.08f;if(!b.colors.Equals(state))b.colors=state;
    }
}
