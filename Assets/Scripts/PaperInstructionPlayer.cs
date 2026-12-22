using UnityEngine;

[RequireComponent(typeof(PaperController))]
public sealed class PaperInstructionPlayer : MonoBehaviour
{
    [SerializeField] private PaperInstruction instruction; // Legacy Stage 20 reference
    [Header("Choose your origami")]
    [SerializeField] private PaperInstruction heart,penguin,airplane,fox;
    [SerializeField] private bool showMenuOnStart=true;
    [SerializeField] private bool showGuide=true;
    [SerializeField] private bool logGradeBreakdown=false;
    [Header("Story and title screen")]
    [SerializeField] private bool showTitleScreen=true;
    [SerializeField] private Sprite titleLogo;
    [Tooltip("Optional light-letter logo used against the black bedtime screen.")]
    [SerializeField] private Sprite bedtimeLogo;
    [SerializeField, Range(-100f,100f)] private float titleLogoOffsetX=38f;
    [SerializeField, Range(-100f,100f)] private float bedtimeLogoOffsetX=38f;
    [SerializeField] private Sprite childPortrait;
    [Tooltip("Optional environment root only. Do not assign the paper, camera, or their parent.")]
    [SerializeField] private GameObject roomRoot;
    [SerializeField, Range(0,1)] private float reactionChance=.40f;
    [SerializeField, Min(3)] private float reactionCooldown=10f;
    [SerializeField, Min(1)] private float reactionDuration=3f;
    [Header("Ending")]
    [SerializeField, Range(.5f,3f)] private float resultCameraDuration=1.5f;
    [Tooltip("Optional room lamps to dim before the screen goes black. Original intensities are restored.")]
    [SerializeField] private Light[] bedtimeLights=new Light[0];
    [Header("Result drawings")]
    [SerializeField] private bool showResultDrawings=true;
    [SerializeField, Range(0,100)] private float drawingMinScore=70f;
    [SerializeField, Range(0,1)] private float drawingMinShape=.80f;
    [Tooltip("Optional opaque ink material. Leave empty to reuse the paper outline material.")]
    [SerializeField] private Material resultInkMaterial;
    private PaperResultInk resultInk;
    [Header("Interface")]
    [SerializeField, Range(.70f,1.10f)] private float uiScale=.88f;
    internal enum Mode { Menu, Guided, Free, Result, Title, Intro, Sleep }
    private Mode mode;
    private float resultStarted,sleepStarted;
    private Light[] dimmedLights;
    private float[] originalLightIntensities;
    internal float ResultReveal=>Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(resultCameraDuration*.50f,resultCameraDuration,Time.unscaledTime-resultStarted));
    internal bool ResultButtonsReady=>Time.unscaledTime-resultStarted>=resultCameraDuration;
    internal float SleepFade=>Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(1.9f,3.2f,Time.unscaledTime-sleepStarted));
    internal float SleepLogoAlpha=>Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(3.2f,3.65f,Time.unscaledTime-sleepStarted));
    internal string EndingLine
    {
        get
        {
            switch(grade.Grade)
            {
                case "A":return "Wow! I actually made this!";
                case "B":return "Not bad at all!";
                case "C":return "I think my teacher will like it.";
                case "D":return "A little crooked, but it'll do.";
                case "E":return "Well... at least I tried.";
                default:return "Hmm... maybe I should try again.";
            }
        }
    }
    private void StartResult()
    {
        mode=Mode.Result;resultStarted=Time.unscaledTime;
        ResetReaction();
        // Ink is optional presentation; a decoration failure must not
        // interrupt scoring, the result screen, or the bedtime sequence.
        try
        {
            resultInk?.Clear();
            if(showResultDrawings&&grade.Score>=drawingMinScore&&grade.shape>=drawingMinShape)
            {
                if(resultInk==null)resultInk=new PaperResultInk();
                resultInk.Show(paperRenderer,controller.InstructionModel,instruction.figure,resultInkMaterial);
            }
        }
        catch(System.Exception ex)
        {
            resultInk?.Clear();
            Debug.LogWarning("Result drawing: "+ex.Message,this);
        }
        var cam=controller.InstructionCamera;
        if(cam)
        {
            var orbit=cam.GetComponent<CameraController>();
            if(orbit)orbit.BeginResultPresentation(resultCameraDuration);
        }
    }
#if UNITY_EDITOR
    internal void EditorPreviewResultInk(PaperResultLayout customLayout)
    {
        if(mode!=Mode.Result||!instruction||!ResultButtonsReady)return;
        try
        {
            resultInk?.Clear();
            if(customLayout==null&&(!showResultDrawings||grade.Score<drawingMinScore||grade.shape<drawingMinShape))return;
            if(resultInk==null)resultInk=new PaperResultInk();
            resultInk.Show(paperRenderer,controller.InstructionModel,instruction.figure,resultInkMaterial,customLayout);
        }
        catch(System.Exception ex)
        {
            resultInk?.Clear();Debug.LogWarning("Result drawing editor: "+ex.Message,this);
        }
    }
#endif
    internal void GoToSleep()
    {
        if(mode!=Mode.Result||!ResultButtonsReady)return;
        controller.Cancel();mode=Mode.Sleep;sleepStarted=Time.unscaledTime;
        RestoreBedtimeLights();
        if(bedtimeLights!=null)
        {
            dimmedLights=(Light[])bedtimeLights.Clone();
            originalLightIntensities=new float[dimmedLights.Length];
            for(int i=0;i<dimmedLights.Length;i++)
                if(dimmedLights[i])originalLightIntensities[i]=dimmedLights[i].intensity;
        }
    }
    private void TickEnding()
    {
        if(mode!=Mode.Sleep)return;
        if(dimmedLights!=null)
            for(int i=0;i<dimmedLights.Length;i++)
                if(dimmedLights[i])dimmedLights[i].intensity=originalLightIntensities[i]*(1f-SleepFade);
        if(Time.unscaledTime-sleepStarted<4.7f)return;
        RestoreBedtimeLights();
        if(showTitleScreen)OpenTitle();
        else OpenMenu();
    }
    private void RestoreBedtimeLights()
    {
        if(dimmedLights!=null)
            for(int i=0;i<dimmedLights.Length;i++)
                if(dimmedLights[i])dimmedLights[i].intensity=originalLightIntensities[i];
        dimmedLights=null;originalLightIntensities=null;
    }
    private const string VolumeKey="OrigamiKid.MasterVolume";
    private const string IntroFirst="Oh, damn... It's already so late, and I still have to make something for origami class tomorrow!";
    private const string IntroSecond="But what should I make?";
    private static readonly string[] GoodLines={"Cool!","Nice!","Next step!"};
    private static readonly string[] BadLines={"Oh, damn...","That doesn't look right.","I don't get it..."};
    private readonly System.Random reactionRandom=new System.Random();
    private int introIndex,observedCommit,lastGood=-1,lastBad=-1;
    private float masterVolume=1f,reactionUntil,nextReaction;
    private string reaction="";
    private MeshRenderer paperSurface;
    private bool initialPaperVisible,initialRoomActive;
    internal Sprite TitleLogo=>titleLogo;
    internal Sprite BedtimeLogo=>bedtimeLogo?bedtimeLogo:titleLogo;
    internal float TitleLogoOffsetX=>titleLogoOffsetX;
    internal float BedtimeLogoOffsetX=>bedtimeLogoOffsetX;
    internal Sprite ChildPortrait=>childPortrait;
    internal bool HasTitleScreen=>showTitleScreen;
    internal bool LastIntroLine=>introIndex>=1;
    internal string IntroLine=>LastIntroLine?IntroSecond:IntroFirst;
    internal string ReactionLine=>Time.unscaledTime<reactionUntil?reaction:"";
    internal float MasterVolume=>masterVolume;
    internal void SetMasterVolume(float value)
    {
        masterVolume=Mathf.Clamp01(value);AudioListener.volume=masterVolume;
        PlayerPrefs.SetFloat(VolumeKey,masterVolume);
    }
    internal void SaveVolume(){PlayerPrefs.Save();}
    internal void StartStory()
    {
        if(mode!=Mode.Title)return;
        controller.Cancel();ResetView();introIndex=0;mode=Mode.Intro;ApplyPresentation();
    }
    internal void ContinueStory()
    {
        if(mode!=Mode.Intro)return;
        if(!LastIntroLine){introIndex++;return;}
        mode=Mode.Menu;ApplyPresentation();
    }
    internal void OpenTitle()
    {
        if(!showTitleScreen)return;
        controller.Cancel();RestoreBedtimeLights();ResetView();mode=Mode.Title;hint=false;controls=false;error="";
        ResetReaction();ApplyPresentation();
    }
    private void ApplyPresentation()
    {
        bool active=Active;
        bool story=mode==Mode.Title||mode==Mode.Intro;
        bool paperVisible=initialPaperVisible&&(!active||!story);
        if(paperSurface&&paperSurface.enabled!=paperVisible)paperSurface.enabled=paperVisible;
        if(mode!=Mode.Result&&mode!=Mode.Sleep)resultInk?.Clear();
        else resultInk?.SetVisible(active&&paperVisible);
        if(roomRoot)
        {
            bool visible=active?mode!=Mode.Title:initialRoomActive;
            if(roomRoot.activeSelf!=visible)roomRoot.SetActive(visible);
        }
    }
    private void RestorePresentation()
    {
        if(paperSurface)paperSurface.enabled=initialPaperVisible;
        if(roomRoot&&roomRoot.activeSelf!=initialRoomActive)roomRoot.SetActive(initialRoomActive);
    }
    private void ResetReaction()
    {
        reaction="";reactionUntil=0;nextReaction=Time.unscaledTime;
        observedCommit=controller.FoldCommitVersion;lastGood=lastBad=-1;
    }
    private void ObserveCommit()
    {
        int committed=controller.FoldCommitVersion;
        if(observedCommit==committed)return;
        observedCommit=committed;
        if(mode!=Mode.Guided||Step==null||Busy||(ui!=null&&ui.HasModal)||
            Time.unscaledTime<nextReaction||reactionRandom.NextDouble()>=reactionChance)return;
        int kind;
        // A failed optional comparison must never affect the simulation.
        try{kind=PaperAccuracy.ClassifyStep(instruction,index,controller.BeforeLastCommit,controller.InstructionModel,paperRenderer.PaperSize);}
        catch(System.Exception){return;}
        if(kind==0)return;
        var lines=kind>0?GoodLines:BadLines;
        int previous=kind>0?lastGood:lastBad;
        int choice=reactionRandom.Next(lines.Length);
        if(choice==previous)choice=(choice+1)%lines.Length;
        if(kind>0)lastGood=choice;else lastBad=choice;
        reaction=lines[choice];reactionUntil=Time.unscaledTime+reactionDuration;
        nextReaction=Time.unscaledTime+Mathf.Max(reactionDuration,reactionCooldown);
    }
    private PaperController controller;
    private PaperAudioController paperAudio;
    internal PaperAudioController AudioFeedback=>paperAudio;
    private PaperRenderer paperRenderer;
    private PaperInstructionRecorder recorder;
    private PaperColor color;
    private PaperAccuracy.Result grade;
    private string error="";
    private PaperInstruction legacyInstruction;
    private int index;
    private bool hint,controls;
    private PaperGameUI ui;
    [SerializeField] private Canvas legacyCanvasToHide;
    private bool legacyWasEnabled,legacyRaycasterWasEnabled;
    private UnityEngine.UI.GraphicRaycaster legacyRaycaster;
    private bool legacyCaptured;
    private PaperInstructionStep Step=>instruction&&index>=0&&index<instruction.steps.Count?instruction.steps[index]:null;
    private bool Active=>isActiveAndEnabled&&!(recorder&&recorder.IsRecording);
    internal bool LocksPaperInput=>Active&&(mode==Mode.Menu||mode==Mode.Result||mode==Mode.Title||mode==Mode.Intro||mode==Mode.Sleep||(ui!=null&&ui.HasModal));
    internal Mode CurrentMode=>mode;
    internal bool UsesCanvas=>Active&&ui!=null;
    internal float UIScale=>Mathf.Clamp(uiScale,.70f,1.10f);
    internal PaperInstruction CurrentInstruction=>instruction;
    internal PaperInstructionStep CurrentStep=>mode==Mode.Guided?Step:null;
    internal int Index=>index;
    // Increment only for a new sheet/session, not an instruction page.
    internal int SessionId { get; private set; }
    internal PaperColor ColorChoice=>color;
    internal string Grade=>grade.Grade;
    internal float Score=>grade.Score;
    internal string Error=>error;
    internal bool Busy=>controller.InstructionBusy;
    internal bool Hint=>hint;
    internal bool Controls=>controls;
    internal PaperController Controller=>controller;
    internal void ChooseColor(PaperColor choice){color=choice;paperRenderer.SetPaperColor(choice);}
    internal void ToggleHint(){hint=!hint;}
    internal void ToggleControls(){controls=!controls;}
    internal void NewSheet(){if(mode==Mode.Free&&!Busy)ResetSession(true);}
    internal void ResetView(){var cam=controller.InstructionCamera;if(cam){var orbit=cam.GetComponent<CameraController>();if(orbit)orbit.ResetView();}}
    internal void Retry(){if(mode==Mode.Result&&ResultButtonsReady)SetInstruction(instruction);}
    void Awake()
    {
        controller=GetComponent<PaperController>();paperRenderer=GetComponent<PaperRenderer>();
        recorder=GetComponent<PaperInstructionRecorder>();
        paperAudio=GetComponent<PaperAudioController>();
        color=paperRenderer.SelectedColor;legacyInstruction=instruction;
        mode=showMenuOnStart||!Valid(instruction)?(showTitleScreen?Mode.Title:Mode.Menu):Mode.Guided;
        paperSurface=GetComponent<MeshRenderer>();initialPaperVisible=paperSurface&&paperSurface.enabled;
        initialRoomActive=roomRoot&&roomRoot.activeSelf;
        masterVolume=Mathf.Clamp01(PlayerPrefs.GetFloat(VolumeKey,1f));AudioListener.volume=masterVolume;
    }
    void Start()
    {
        if(mode==Mode.Guided&&Valid(instruction))paperRenderer.SetColoredSideUp(instruction.coloredSideUp);
        ApplyPresentation();ResetReaction();
        ui=new PaperGameUI(this);
        if(legacyCanvasToHide)
        {
            legacyWasEnabled=legacyCanvasToHide.enabled;
            legacyRaycaster=legacyCanvasToHide.GetComponent<UnityEngine.UI.GraphicRaycaster>();
            legacyRaycasterWasEnabled=legacyRaycaster&&legacyRaycaster.enabled;
            legacyCaptured=true;SetLegacyVisible(!Active);
        }
        ui.Refresh();
    }
    void LateUpdate()
    {
        if(Active)TickEnding();
        ApplyPresentation();
#if UNITY_EDITOR
        PaperResultInkAuthorWindow.Tick(this);
#endif
        if(ui!=null)
        {
            ui.SetVisible(Active);SetLegacyVisible(!Active);
            if(Active){ObserveCommit();ui.Refresh();}
            else observedCommit=controller.FoldCommitVersion;
        }
    }
    void OnDisable(){resultInk?.SetVisible(false);if(ui!=null)ui.SetVisible(false);SetLegacyVisible(true);RestorePresentation();RestoreBedtimeLights();SaveVolume();}
    void OnDestroy(){resultInk?.Dispose();if(ui!=null)ui.Dispose();SetLegacyVisible(true);RestorePresentation();RestoreBedtimeLights();
    }
    private void SetLegacyVisible(bool visible)
    {
        if(!legacyCaptured)return;
        if(legacyCanvasToHide)legacyCanvasToHide.enabled=visible&&legacyWasEnabled;
        if(legacyRaycaster)legacyRaycaster.enabled=visible&&legacyRaycasterWasEnabled;
    }
    static bool Valid(PaperInstruction value)=>value&&value.steps!=null&&value.steps.Count>0&&value.initialState!=null;
    public bool BlocksPointer(Vector2 screen)=>Active&&(LocksPaperInput||(ui!=null&&ui.BlocksPointer(screen)));
    internal bool BlocksCameraPointer(Vector2 screen)=>Active&&ui!=null&&ui.BlocksPointer(screen);
    internal PaperInstruction Find(OrigamiFigure figure)
    {
        PaperInstruction pick=null;
        switch(figure)
        {
            case OrigamiFigure.Heart:pick=heart;break;
            case OrigamiFigure.Penguin:pick=penguin;break;
            case OrigamiFigure.Airplane:pick=airplane;break;
            case OrigamiFigure.Fox:pick=fox;break;
        }
        if(Valid(pick)&&pick.figure==figure)return pick;
        return Valid(legacyInstruction)&&legacyInstruction.figure==figure?legacyInstruction:null;
    }
    void ResetSession(bool coloredSideUp)
    {
        resultInk?.Clear();controller.Cancel();controller.ResetPaper();
        paperRenderer.SetPaperColor(color);paperRenderer.SetColoredSideUp(coloredSideUp);
        if(controller.InstructionCamera)
        {
            var cameraController=controller.InstructionCamera.GetComponent<CameraController>();
            if(cameraController)cameraController.ResetView();
        }
        index=0;hint=false;controls=false;error="";SessionId++;ResetReaction();ApplyPresentation();
        if(paperAudio)paperAudio.Play(PaperAudioController.Cue.NewSheet);
    }
    public void SetInstruction(PaperInstruction value)
    {
        if(!Valid(value)){OpenMenu();return;}
        instruction=value;mode=Mode.Guided;ResetSession(value.coloredSideUp);
    }
    public void StartFreeMode()
    {
        mode=Mode.Free;ResetSession(true);
    }
    public void OpenMenu()
    {
        controller.Cancel();
        if(mode==Mode.Result||mode==Mode.Sleep){RestoreBedtimeLights();ResetView();}
        mode=Mode.Menu;hint=false;controls=false;error="";ResetReaction();ApplyPresentation();
    }
    public void Next(){if(Active&&mode==Mode.Guided&&Valid(instruction))index=Mathf.Min(index+1,instruction.steps.Count);hint=false;}
    public void Previous(){if(mode==Mode.Guided)index=Mathf.Max(0,index-1);hint=false;}
    public void Ready()
    {
        if(mode!=Mode.Guided||!Valid(instruction)||controller.InstructionBusy)return;
        try
        {
            if(!PaperAccuracy.TryEvaluate(instruction,controller.InstructionSnapshot(),paperRenderer.PaperSize,out grade))
            {error="Could not evaluate this instruction.";return;}
            if(logGradeBreakdown)Debug.Log($"Origami: {grade.Grade} ({grade.Score:F2})  crease={grade.crease:F3}, angles={grade.angle:F3}, shape={grade.shape:F3}, clean={grade.cleanliness:F3}",this);
            controller.Cancel();StartResult();error="";
            if(paperAudio)paperAudio.Result(grade.Grade);
        }
        catch(System.Exception ex){error="Could not evaluate the paper.";Debug.LogError(ex.Message,this);}
    }
    bool Project(Vector3 local,out Vector2 p)
    {
        p=default;var cam=controller.InstructionCamera;if(!cam)return false;
        var s=cam.WorldToScreenPoint(transform.TransformPoint(local));
        p=new Vector2(s.x,Screen.height-s.y);return s.z>0;
    }
    bool UV(Vector2 uv,out Vector2 p)
    {
        p=default;var m=controller.InstructionModel;if(m==null)return false;
        int face=PaperInstructionCapture.FaceAtUV(m,uv);
        if(face<0||!PaperInstructionCapture.PointAtUV(m,uv,out var local))return false;
        return Project(local+m.Faces[face].VisualOffset,out p);
    }
    static void Line(Vector2 a,Vector2 b,Color color,float width=2)
    {
        var d=b-a;if(d.sqrMagnitude<.01f)return;
        var matrix=GUI.matrix;var old=GUI.color;
        GUI.color=color;GUIUtility.RotateAroundPivot(Mathf.Atan2(d.y,d.x)*Mathf.Rad2Deg,a);
        GUI.DrawTexture(new Rect(a.x,a.y-width*.5f,d.magnitude,width),Texture2D.whiteTexture);
        GUI.matrix=matrix;GUI.color=old;
    }
    // High-contrast, screen-space instruction symbols. The recorded UV and
    // target position are unchanged; these are only drawing helpers.
    static readonly Color GrabColor=new Color(.14f,.94f,1f);
    static readonly Color TargetColor=new Color(1f,.77f,.16f);
    static readonly Color CreaseColor=new Color(.82f,.91f,.93f);
    static readonly Color GuideOutline=new Color(.08f,.13f,.16f,.96f);
    static float GuideScale=>Mathf.Clamp(Screen.height/720f,.80f,1.65f);
    static void Stroke(Vector2 a,Vector2 b,Color c,float width)
    {
        Line(a,b,GuideOutline,width+2.5f*GuideScale);
        Line(a,b,c,width);
    }
    static void Ring(Vector2 center,float radius,Color color,float width)
    {
        Vector2 a=center+Vector2.right*radius;
        for(int i=1;i<=24;i++)
        {
            float angle=i*Mathf.PI*2/24;
            Vector2 b=center+new Vector2(Mathf.Cos(angle),Mathf.Sin(angle))*radius;
            Line(a,b,color,width);a=b;
        }
    }
    static void Disc(Vector2 p,float radius,Color c)
    {
        // A filled disc made from a handful of horizontal strokes, with no asset dependency.
        float delta=Mathf.Max(1f,radius/8f);
        for(float y=-radius;y<=radius;y+=delta)
        {
            float half=Mathf.Sqrt(Mathf.Max(0,radius*radius-y*y));
            Line(p+new Vector2(-half,y),p+new Vector2(half,y),c,delta+0.5f);
        }
    }
    static void GrabMark(Vector2 p,float scale)
    {
        Disc(p,10*scale,GuideOutline);
        Disc(p,7*scale,GrabColor);
        Ring(p,13*scale,GuideOutline,4*scale);
        Ring(p,13*scale,GrabColor,2*scale);
    }
    static void TargetMark(Vector2 p,float scale)
    {
        Ring(p,10*scale,GuideOutline,5*scale);
        Ring(p,10*scale,TargetColor,2.5f*scale);
        Stroke(p-Vector2.right*4*scale,p+Vector2.right*4*scale,TargetColor,2*scale);
        Stroke(p-Vector2.up*4*scale,p+Vector2.up*4*scale,TargetColor,2*scale);
    }
    static void Arrow(Vector2 a,Vector2 b,Color color,float scale)
    {
        Vector2 offset=b-a;
        float length=offset.magnitude;
        if(length<8*scale)return;
        Vector2 d=offset/length,n=new Vector2(-d.y,d.x);
        float head=Mathf.Min(17*scale,length*.45f);
        Stroke(a,b,color,3.2f*scale);
        Stroke(b,b-d*head+n*head*.48f,color,3.2f*scale);
        Stroke(b,b-d*head-n*head*.48f,color,3.2f*scale);
    }
    bool TryProjectTarget(PaperInstructionStep step,out Vector2 target)
    {
        target=default;
        return step.hasTarget&&Project(step.targetPosition*(paperRenderer.PaperSize/Mathf.Max(.001f,instruction.paperSize)),out target);
    }
    void DrawGuide(PaperInstructionStep step)
    {
        if(!showGuide||step.action==PaperInstructionAction.FlipPaper)return;
        float scale=GuideScale;
        if(controller.InstructionBusy)
        {
            // The target is a fixed, recorded destination in paper-local
            // space. Do not follow the moving tip or depend on a valid preview.
            // Special angle/tuck gestures have no cursor destination.
            if(step.action!=PaperInstructionAction.AdjustLastAngle&&
                step.action!=PaperInstructionAction.MuzzleTuck&&
                !PaperInstructionCapture.IsSelectedAngleAction(step.action)&&
                step.hasGrabUV&&TryProjectTarget(step,out var destination))
                TargetMark(destination,scale);
            return;
        }
        // Pale dashed crease, distinct from the filled grab and gold target.
        if(step.activeCreases!=null)
        foreach(var crease in step.activeCreases)
        {
            for(int i=0;i<24;i+=2)
                if(UV(Vector2.Lerp(crease.fromUV,crease.toUV,i/24f),out var a)&&UV(Vector2.Lerp(crease.fromUV,crease.toUV,(i+1)/24f),out var b))
                    Stroke(a,b,CreaseColor,1.6f*scale);
        }

        // Alt-only angle edits need no cursor target or direction arrow.
        // Leave the crease visible as a reference to the fold being edited.
        if(step.action==PaperInstructionAction.AdjustLastAngle)return;

        Vector2 grab=default;
        bool hasGrab=step.hasGrabUV&&UV(step.grabUV,out grab);

        // A selected-angle step needs only its click marker; the direction
        // is explained in the left panel, not by an ambiguous world arrow.
        if(PaperInstructionCapture.IsSelectedAngleAction(step.action))
        {
            if(hasGrab)GrabMark(grab,scale);
            return;
        }
        // Ctrl+Alt+LMB remains a separate held tuck gesture.
        if(step.action==PaperInstructionAction.MuzzleTuck)
        {
            Vector2 origin=hasGrab?grab:new Vector2(Screen.width*.5f,Screen.height*.5f);
            if(hasGrab)GrabMark(grab,scale);
            if(step.verticalDrag!=0)
            {
                Vector2 direction=Vector2.up*(-Mathf.Sign(step.verticalDrag));
                Arrow(origin+direction*19*scale,origin+direction*63*scale,TargetColor,scale);
            }
            return;
        }

        if(!hasGrab)return;
        if(TryProjectTarget(step,out var target))
        {
            Vector2 offset=target-grab;float length=offset.magnitude;
            Vector2 d=length>.01f?offset/length:Vector2.right;
            // Keep arrow out of the endpoint symbols.
            if(length>36*scale)
                Arrow(grab+d*15*scale,target-d*13*scale,TargetColor,scale);
            else if(length>17*scale)
                Arrow(grab+d*7*scale,target-d*6*scale,TargetColor,scale);
            if(length<24*scale)
            {
                // Both positions can project almost onto one pixel after a fold.
                // Keep the true grab center and show the target as a larger ring.
                GrabMark(grab,scale);
                Ring(target,20*scale,GuideOutline,5*scale);
                Ring(target,20*scale,TargetColor,2.5f*scale);
            }
            else
            {
                TargetMark(target,scale);
                GrabMark(grab,scale);
            }
        }
        else
        {
            GrabMark(grab,scale);
        }
    }
    void OnGUI()
    {
        // Only the original guide is IMGUI; actual buttons and panels remain Canvas.
        // FlipPaper is intentionally a text-only instruction.
        if(!Active||!controller||mode!=Mode.Guided||(ui!=null&&ui.HasModal))return;
        if(Event.current==null||Event.current.type!=EventType.Repaint)return;
        var step=Step;
        if(step!=null)DrawGuide(step);
    }
}
