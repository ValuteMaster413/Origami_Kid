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
    [Header("Interface")]
    [SerializeField, Range(.70f,1.10f)] private float uiScale=.88f;
    internal enum Mode { Menu, Guided, Free, Result }
    private Mode mode;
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
    internal bool LocksPaperInput=>Active&&(mode==Mode.Menu||mode==Mode.Result||(ui!=null&&ui.HasModal));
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
    internal void Retry(){if(mode==Mode.Result)SetInstruction(instruction);}
    void Awake()
    {
        controller=GetComponent<PaperController>();paperRenderer=GetComponent<PaperRenderer>();
        recorder=GetComponent<PaperInstructionRecorder>();
        paperAudio=GetComponent<PaperAudioController>();
        color=paperRenderer.SelectedColor;legacyInstruction=instruction;
        mode=showMenuOnStart||!Valid(instruction)?Mode.Menu:Mode.Guided;
    }
    void Start()
    {
        if(mode==Mode.Guided&&Valid(instruction))paperRenderer.SetColoredSideUp(instruction.coloredSideUp);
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
        if(ui!=null){ui.SetVisible(Active);SetLegacyVisible(!Active);if(Active)ui.Refresh();}
    }
    void OnDisable(){if(ui!=null)ui.SetVisible(false);SetLegacyVisible(true);}
    void OnDestroy(){if(ui!=null)ui.Dispose();SetLegacyVisible(true);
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
        controller.Cancel();controller.ResetPaper();
        paperRenderer.SetPaperColor(color);paperRenderer.SetColoredSideUp(coloredSideUp);
        if(controller.InstructionCamera)
        {
            var cameraController=controller.InstructionCamera.GetComponent<CameraController>();
            if(cameraController)cameraController.ResetView();
        }
        index=0;hint=false;controls=false;error="";SessionId++;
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
        controller.Cancel();mode=Mode.Menu;hint=false;controls=false;error="";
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
            controller.Cancel();mode=Mode.Result;error="";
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
