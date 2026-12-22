using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.EventSystems;

[RequireComponent(typeof(PaperRenderer))]
public sealed class PaperController : MonoBehaviour
{
    [SerializeField] private Camera viewCamera;
    [SerializeField, Min(1)] private float edgeGrabPixels=24f;
    [SerializeField, Min(1)] private float cornerGrabPixels=12f;
    [SerializeField] private bool enableSnapping=true;
    [SerializeField, Min(1)] private float snapPixels=20f;
    [SerializeField, Range(10,180)] private float foldAngle=180f;
    [SerializeField, Min(.001f)] private float minimumDrag=.035f;
    [SerializeField, Min(.01f)] private float fullAngleDrag=.35f;
    [SerializeField, Min(.01f)] private float angleSensitivity=.5f;
    [SerializeField] private bool showSelectionHints=true;
    private GUIStyle hintStyle;

    private PaperRenderer paperRenderer;
    private PaperAudioController paperAudio;
    private PaperModel audioDisplayed;
    private PaperModel model,preview;
    private readonly Stack<PaperModel> history=new Stack<PaperModel>();
    private List<Vector4> marks=new List<Vector4>();
    private readonly Stack<List<Vector4>> markHistory=new Stack<List<Vector4>>();
    private readonly Stack<LastFold> lastHistory=new Stack<LastFold>();
    private LastFold latest;
    private bool editingLast,lastMoved,lastClickHeld;
    private bool foldBlocked;
    private float foldBlockedUntil;
    internal bool FoldBlocked=>foldBlocked&&(InstructionBusy||Time.unscaledTime<foldBlockedUntil);
    private void SetFoldBlocked(bool value)
    {
        if(value){foldBlockedUntil=Time.unscaledTime+1.6f;if(!foldBlocked&&paperAudio)paperAudio.Play(PaperAudioController.Cue.Blocked);}
        foldBlocked=value;
    }
    private Vector2 lastStart;
    private float lastValidAngle,lastRequest;
    private PaperSnapSolver snapper;
    private PaperSnapSolver.Result activeSnap;
    private PaperPicker.Hit grabHit;
    public bool SnappingEnabled=>enableSnapping;
    private sealed class LastFold
    {
        internal PaperModel Source;
        internal int Seed;
        internal Vector3 Grab,Origin,Axis,Side;
        internal bool AllLayers;
        internal float Angle;
        internal PaperHingeSolver.Plan Hinge;
        internal PaperCornerFan.Fan CornerMotion;
        internal PaperPocketSolver.Plan Pocket;
        internal PaperBaseSolver.Plan BaseMotion;
        internal PaperMuzzleSolver.Plan Muzzle;
        internal int MotionIndex;
        internal PaperPicker.Hit Hit;
        internal LastFold WithAngle(float angle)=>new LastFold{Source=Source,Seed=Seed,Grab=Grab,
            Origin=Origin,Axis=Axis,Side=Side,AllLayers=AllLayers,Angle=angle,Hinge=Hinge,CornerMotion=CornerMotion,MotionIndex=MotionIndex,Pocket=Pocket,BaseMotion=BaseMotion,Muzzle=Muzzle,Hit=Hit};
        internal bool TryAngle(float angle,out PaperModel result,out float actual,out bool blocked)
        {
            actual=angle;blocked=false;
            if(Muzzle!=null)return PaperMuzzleSolver.TryAngle(Muzzle,angle,out result,out actual);
            if(BaseMotion!=null)return PaperBaseSolver.TryAngle(BaseMotion,angle,out result,out actual);
            if(Pocket!=null)return PaperPocketSolver.TryAngle(Pocket,angle,out result,out actual);
            if(CornerMotion!=null)return PaperCornerFan.TryFixed(CornerMotion,MotionIndex,angle,out result,out actual);
            if(Hinge!=null)return PaperHingeSolver.TryAngle(Hinge,angle,out result);
            // Do not return an unsplit source at 0 degrees: that erases
            // the hinge topology even though the paper retains the crease.
            return FoldSolver.TryConnectedFold(Source,Seed,Grab,Origin,Axis,Side,angle,AllLayers,out result,out blocked);
        }
    }
    private PaperTopology topology;
    private PaperSelectionGuide guide;
    private bool dragging,reverseFold,reverseOutside;
    private string reverseFailure;
    private Vector3 reverseSecondOrigin,reverseSecondAxis;
    private Vector3 grab,planeNormal,planeAnchor,pointerStart;
    private Vector2 mouseStart,lastCursor;
    private int seedFace;
    private bool allLayers,sampled,angleLocked,hasCrease,lastAlt,useScreenProjection;
    private Vector3 creaseOrigin,creaseAxis,creaseSide;
    private float creaseAngle,lockAngle,lockY;

    private bool hingeDragging,hingeMoved,hingeClickHeld;
    private PaperPicker.Hit selected;
    private PaperModel selectedModel;
    private List<PaperHingeSolver.Plan> hinges;
    private int hingeIndex;
    private PaperCornerFan.Fan fan;
    private bool fanSelected;
    private PaperPocketSolver.Plan activePocket;
    private PaperBaseSolver.Plan activeBase;
    private PaperMuzzleSolver.Plan activeMuzzle;
    private bool muzzleGesture;
    private float muzzleStart,muzzleAngle;
    private int debugMuzzleFace=-1;
    private Vector3 debugMuzzlePoint;
    private Vector2 debugMuzzleUV;
    private string debugMuzzleStatus="";
    private float pocketAngle;
    private float hingeLastRequest,hingeValidAngle;
    private PaperHingeSolver.Plan ActiveHinge =>
        hinges!=null&&hinges.Count>0?hinges[Mathf.Clamp(hingeIndex,0,hinges.Count-1)]:null;

    // A click can select a motion without changing the model or history.
    // Keep that selection until it is replaced or the paper changes.
    private bool HasSelectedHinge=>!muzzleGesture&&selectedModel!=null&&
        ReferenceEquals(selectedModel,model)&&(activePocket!=null||activeBase!=null||fanSelected||ActiveHinge!=null);

    public bool CanUndo=>history.Count>0||InstructionBusy;
    // Optional future UI can read this; invalid gestures do not spam Console.
    public string SelectionStatus {get;private set;}="";
    private void Start()
    {
        paperRenderer=GetComponent<PaperRenderer>();
        paperAudio=GetComponent<PaperAudioController>();
        if(!viewCamera)viewCamera=Camera.main;
        if(viewCamera)guide=new PaperSelectionGuide(transform,viewCamera);
        ResetPaper();
    }
    private void Draw(PaperModel state)
    {
        paperRenderer.SetCreases(marks);paperRenderer.Render(state);
        // Only a new rendered pose triggers continuous paper rustle.
        if(paperAudio&&InstructionBusy&&audioDisplayed!=null&&!ReferenceEquals(state,audioDisplayed)&&
            (!ReferenceEquals(state,model)||!ReferenceEquals(audioDisplayed,model)))
        {
            var kind=dragging||muzzleGesture?PaperAudioController.MotionKind.Fold:
                PaperAudioController.MotionKind.Open;
            paperAudio.Motion(kind);
        }
        audioDisplayed=state;
    }
    private PaperTopology Topology()
    {
        if(topology==null||!ReferenceEquals(topology.Model,model))topology=new PaperTopology(model,marks);
        return topology;
    }
    private void CommitFold()
    {
        if(preview==null)return;
        SaveHistory();
        if(reverseFold)
        {
            var a=PaperCreases.OnAxis(preview,creaseOrigin,creaseAxis);
            var b=PaperCreases.OnAxis(preview,reverseSecondOrigin,reverseSecondAxis);
            marks=PaperCreases.Merge(marks,PaperCreases.Merge(a,b));latest=null;
        }
        else
        {
            var recipe=new LastFold{Source=model,Seed=seedFace,Grab=grab,Origin=creaseOrigin,
                Axis=creaseAxis,Side=creaseSide,AllLayers=allLayers,Angle=creaseAngle};
            // Recompute the same final state once at commit, capturing the
            // actual cut interfaces before discarding temporary fragments.
            if(FoldSolver.TryConnectedFoldMarked(model,seedFace,grab,creaseOrigin,creaseAxis,creaseSide,
                creaseAngle,allLayers,out var marked,out var created))
            {preview=marked;marks=PaperCreases.Merge(marks,created);}
            else marks=PaperCreases.Merge(marks,PaperCreases.OnAxis(preview,creaseOrigin,creaseAxis));
            latest=recipe;
        }
        model=preview;topology=null;FoldCommitVersion++;
        if(paperAudio)paperAudio.Commit(false);
        if(TryInstructionRecorder(out var recorder))RecordFoldInstruction(recorder);
    }
    private void SaveHistory(){history.Push(model);markHistory.Push(marks);lastHistory.Push(latest);}
    static bool Alt(Keyboard k)=>k!=null&&(k.leftAltKey.isPressed||k.rightAltKey.isPressed);
    static bool AltPressed(Keyboard k)=>k!=null&&(k.leftAltKey.wasPressedThisFrame||k.rightAltKey.wasPressedThisFrame);
    static bool Ctrl(Keyboard k)=>k!=null&&(k.leftCtrlKey.isPressed||k.rightCtrlKey.isPressed);
    static bool Shift(Keyboard k)=>k!=null&&(k.leftShiftKey.isPressed||k.rightShiftKey.isPressed);

    private void Update()
    {
        var player=GetComponent<PaperInstructionPlayer>();
        if(player&&player.LocksPaperInput)return;
        var mouse=Mouse.current;var keyboard=Keyboard.current;
        if(keyboard!=null&&keyboard.escapeKey.wasPressedThisFrame){Cancel();return;}
        if(keyboard!=null&&keyboard.zKey.wasPressedThisFrame&&Ctrl(keyboard)){Undo();return;}
        if(mouse==null||!viewCamera||model==null)return;
        if(keyboard!=null&&keyboard.gKey.wasPressedThisFrame)ToggleSnapping();
        if(mouse.middleButton.isPressed)
        {
            if(dragging||hingeDragging||editingLast)Cancel();
            guide?.Hide();return;
        }
        var cursor=mouse.position.ReadValue();
        bool alt=Alt(keyboard);
        bool overUI=player&&player.UsesCanvas?player.BlocksPointer(cursor):
            (EventSystem.current&&EventSystem.current.IsPointerOverGameObject());
        if(player&&player.BlocksPointer(cursor))overUI=true;
        if(mouse.leftButton.wasPressedThisFrame&&!overUI&&!dragging&&!(hingeDragging&&muzzleGesture))
        {
            // Switching selection while holding Alt saves only the preceding
            // accepted motion, not the click. Pick against the visible pose.
            if(editingLast)FinishLastEdit();
            if(hingeDragging)FinishHinge();
            if(alt&&Ctrl(keyboard))BeginMuzzle(cursor);
            else if(alt)
            {
                // A failed pick keeps the previous target. The click itself
                // never changes paper geometry or creates an Undo entry.
                if(BeginHinge(cursor)||HasSelectedHinge)StartSelectedHinge(cursor,true);
                else if(latest!=null)BeginLastEdit(cursor,true);
            }
            else BeginFold(cursor);
        }
        if(hingeDragging)
        {
            if(muzzleGesture)
            {
                // The separate Ctrl+Alt+LMB tuck gesture is unchanged.
                if(mouse.leftButton.isPressed||mouse.leftButton.wasReleasedThisFrame)PreviewMuzzle(cursor);
                if(mouse.leftButton.wasReleasedThisFrame)FinishHinge();
            }
            else if(!alt||Ctrl(keyboard))FinishHinge();
            else if(hingeClickHeld)
            {
                // Select with a CLICK, not a second drag mode. Movement
                // starts at the release position, with Alt still held.
                mouseStart=cursor;
                if(!mouse.leftButton.isPressed)hingeClickHeld=false;
            }
            else if(!mouse.leftButton.isPressed)PreviewHinge(cursor);
            return;
        }
        if(dragging)
        {
            if(mouse.leftButton.isPressed)PreviewFold(cursor);
            if(mouse.leftButton.wasReleasedThisFrame)
            {
                PreviewFold(cursor);
                if(preview!=null)CommitFold();
                else if(reverseFold&&!string.IsNullOrEmpty(reverseFailure))SelectionStatus=reverseFailure;
                dragging=false;preview=null;snapper=null;guide?.Hide();Draw(model);
                if(paperAudio)paperAudio.EndGesture();
            }
            return;
        }
        if(editingLast)
        {
            if(Ctrl(keyboard)){CancelLastEdit();return;}
            if(!alt){FinishLastEdit();return;}
            if(lastClickHeld)
            {
                lastStart=cursor;
                if(!mouse.leftButton.isPressed)lastClickHeld=false;
            }
            else if(!mouse.leftButton.isPressed)PreviewLastEdit(cursor);
            return;
        }
        if(AltPressed(keyboard)&&!Ctrl(keyboard)&&!mouse.leftButton.isPressed&&!mouse.leftButton.wasReleasedThisFrame&&!overUI)
        {
            if(HasSelectedHinge){StartSelectedHinge(cursor,false);return;}
            if(latest!=null){BeginLastEdit(cursor);return;}
        }
        // Hover is only for choosing a target when none is active, or for
        // the independent Ctrl+Alt tuck. Do not highlight the wrong panel.
        if(alt&&!overUI&&!mouse.leftButton.isPressed&&(Ctrl(keyboard)||(!HasSelectedHinge&&latest==null)))ShowHover(cursor);
        else guide?.Hide();
    }
    public void ToggleSnapping()
    {
        enableSnapping=!enableSnapping;
        if(paperAudio){paperAudio.Play(PaperAudioController.Cue.Click);paperAudio.NotifySnap(false,null,false);}
        if(!modelReferenceValid())return;
        if(dragging&&!angleLocked&&grabHit.Valid)
        {
            // Re-evaluate the exact same gesture from the raw original hit.
            // Do not keep a snapped grab point after switching to free mode.
            grab=grabHit.Point;
            snapper=new PaperSnapSolver(Topology(),seedFace,transform,viewCamera,paperRenderer.PaperSize,snapPixels,grab);
            if(enableSnapping)grab=snapper.SnapGrab(grabHit);
            planeAnchor=grab;sampled=false;hasCrease=false;activeSnap=default;
            ClearPreview();guide?.Hide();
        }
        else if(dragging){sampled=false;if(!enableSnapping){activeSnap=default;guide?.Hide();}}
        if(hingeDragging)hingeLastRequest=float.NaN;
        if(editingLast)lastRequest=float.NaN;
    }
    private bool modelReferenceValid()=>model!=null&&paperRenderer!=null&&viewCamera!=null;
    private void BeginLastEdit(Vector2 cursor,bool clickHeld=false)
    {
        SetFoldBlocked(false);editingLast=true;lastMoved=false;lastClickHeld=clickHeld;preview=null;lastStart=cursor;
        lastValidAngle=latest.Angle;lastRequest=float.NaN;
        if(paperAudio)paperAudio.Interact();
        SelectionStatus="Alt: move vertically. Alt + click to select another crease.";
        ShowLatestGuide();
    }
    private float SnapAngle(float value)
    {
        value=Mathf.Clamp(value,0,180);
        if(!enableSnapping)return value;
        float exact=Mathf.Round(value/45f)*45f;
        return Mathf.Abs(value-exact)<=2.5f?exact:value;
    }
    private void PreviewLastEdit(Vector2 cursor)
    {
        if(latest==null)return;
        float dy=cursor.y-lastStart.y;
        if(!lastMoved&&Mathf.Abs(dy)<4f)return;
        lastMoved=true;guide?.Hide();
        // Same motion law as on first selection: ordinary folds use the
        // normal angle sensitivity; coordinated pockets keep their own scale.
        bool coordinated=latest.CornerMotion!=null||latest.Pocket!=null||latest.BaseMotion!=null||latest.Muzzle!=null;
        float speed=coordinated?180f/Mathf.Clamp(Screen.height*.23f,90f,210f):angleSensitivity;
        float sign=latest.BaseMotion!=null||latest.Muzzle!=null||latest.CornerMotion!=null?-1f:1f;
        float request=latest.Angle+dy*speed*sign;
        float angle=latest.CornerMotion!=null?Mathf.Sign(request)*SnapAngle(Mathf.Abs(request)):SnapAngle(request);
        if(!float.IsNaN(lastRequest)&&Mathf.Abs(angle-lastRequest)<.1f)return;
        lastRequest=angle;
        if(Mathf.Abs(angle-latest.Angle)<.05f)
        {
            SetFoldBlocked(false);preview=null;lastValidAngle=latest.Angle;Draw(model);
        }
        else if(latest.TryAngle(angle,out var candidate,out float actual,out bool blocked))
        {SetFoldBlocked(false);preview=candidate;lastValidAngle=actual;Draw(preview);}
        else SetFoldBlocked(blocked);
        SelectionStatus=$"Selected fold: {lastValidAngle:0} degrees. Release Alt to apply.";
    }
    private void FinishLastEdit()
    {
        if(preview!=null&&latest!=null&&Mathf.Abs(lastValidAngle-latest.Angle)>.05f)
        {
            float previousAngle=latest.Angle;
            SaveHistory();latest=latest.WithAngle(lastValidAngle);model=preview;topology=null;FoldCommitVersion++;
            if(paperAudio)paperAudio.Commit(Mathf.Abs(lastValidAngle)<Mathf.Abs(previousAngle));
            if(TryInstructionRecorder(out var recorder))
                RecordLastAngleInstruction(recorder,previousAngle);
        }
        editingLast=false;lastMoved=false;lastClickHeld=false;preview=null;ClearSelection();Draw(model);
        if(paperAudio)paperAudio.EndGesture();
    }
    private void CancelLastEdit()
    {
        editingLast=false;lastMoved=false;lastClickHeld=false;preview=null;Draw(model);guide?.Hide();
        if(paperAudio)paperAudio.EndGesture();
    }
    private bool Pick(Vector2 cursor,bool face,out PaperPicker.Hit hit)
        => PaperPicker.Pick(Topology(),transform,viewCamera,cursor,edgeGrabPixels,Mathf.Max(cornerGrabPixels,enableSnapping?snapPixels*.8f:cornerGrabPixels),face,out hit);

    private void ClearSelection()
    {
        SetFoldBlocked(false);
        selected=default;selectedModel=null;hinges=null;hingeIndex=0;fan=null;fanSelected=false;hingeClickHeld=false;
        activePocket=null;activeBase=null;pocketAngle=0;
        activeMuzzle=null;muzzleGesture=false;muzzleStart=0;muzzleAngle=0;
        SelectionStatus="";guide?.Hide();
    }
    private void ShowHover(Vector2 cursor)
    {
        if(Pick(cursor,true,out var hit))
        {
            guide?.Show(model,hit,null);
            if(!editingLast)SelectionStatus=Ctrl(Keyboard.current)?"Ctrl + Alt + LMB: tuck the middle pocket. Drag down.":hit.Type==PaperPicker.Kind.Corner?
                "Alt + click: select a corner, then move with Alt.":
                "Alt + click: select an existing crease.";
        }
        else {guide?.Hide();if(!editingLast)SelectionStatus="";}
    }
    // Dedicated Ctrl+Alt mode; no fallback to reverse or ordinary hinges.
    private void BeginMuzzle(Vector2 cursor)
    {
        ClearSelection();
        muzzleGesture=true;hingeDragging=true;hingeMoved=false;preview=null;mouseStart=cursor;
        hingeLastRequest=float.NaN;
        if(!Pick(cursor,true,out var hit))
        {SelectionStatus="Grab the middle double flap at its tip.";return;}
        selected=hit;selectedModel=model;
        if(paperAudio)paperAudio.BeginGesture();
        debugMuzzleFace=hit.Face;debugMuzzlePoint=hit.Point;debugMuzzleUV=hit.UV;
        string why="";
        // A re-grab of the last, still-current pocket resumes its original
        // motion instead of rebuilding or restoring a stale sheet snapshot.
        if(latest!=null&&latest.Muzzle!=null&&
           model.Faces.Count==latest.Muzzle.Split.Faces.Count&&latest.Muzzle.IsMoving(hit.Face))
        {activeMuzzle=latest.Muzzle;muzzleStart=latest.Angle;}
        else
        {
            activeMuzzle=PaperMuzzleSolver.Build(Topology(),hit,
                transform.InverseTransformPoint(viewCamera.transform.position),paperRenderer.PaperSize,out why);
            muzzleStart=0;
        }
        muzzleAngle=muzzleStart;
        SelectionStatus=activeMuzzle==null?why:
            "Ctrl + Alt: drag down to tuck, up to return.";
        debugMuzzleStatus=SelectionStatus;
        guide?.Show(model,hit,null);
    }
    private void PreviewMuzzle(Vector2 cursor)
    {
        if(activeMuzzle==null)return;
        float dy=mouseStart.y-cursor.y;
        if(Mathf.Abs(dy)<3f)dy=0;
        float travel=Mathf.Clamp(Screen.height*.23f,90f,210f);
        float request=SnapAngle(muzzleStart+dy*180f/travel);
        if(!float.IsNaN(hingeLastRequest)&&Mathf.Abs(request-hingeLastRequest)<.15f)return;
        hingeLastRequest=request;
        if(Mathf.Abs(request-muzzleStart)<.05f)
        {
            preview=null;muzzleAngle=muzzleStart;Draw(model);return;
        }
        if(PaperMuzzleSolver.TryAngle(activeMuzzle,request,out var folded,out float actual))
        {
            muzzleAngle=actual;
            preview=Mathf.Abs(actual-muzzleStart)>.05f?folded:null;
            Draw(preview??model);guide?.Hide();
            SelectionStatus=$"Tuck: {actual/180f*100f:0}%."+
                (actual<request-.5f?" Blocked by another panel.":" Release LMB to apply.");
        }
        else
        {
            preview=null;muzzleAngle=muzzleStart;Draw(model);
            SelectionStatus="The selected pocket is constrained.";
            if(paperAudio)paperAudio.Play(PaperAudioController.Cue.Blocked);
        }
    }

    private bool BeginHinge(Vector2 cursor)
    {
        var t=Topology();
        if(!PaperPicker.Pick(t,transform,viewCamera,cursor,edgeGrabPixels,
            Mathf.Max(cornerGrabPixels,enableSnapping?snapPixels*.8f:cornerGrabPixels),true,true,out var hit))return false;
        var eye=transform.InverseTransformPoint(viewCamera.transform.position);
        // Resolve first; invalid selections must not discard the current target.
        PaperPocketSolver.Plan pocket=null;PaperBaseSolver.Plan baseMotion=null;
        PaperCornerFan.Fan corner=null;bool cornerSelected=false;
        List<PaperHingeSolver.Plan> candidates=null;
        // An explicitly clicked crease chooses that hinge, not an unrelated
        // radial corner solver. Free tips keep the existing pocket/fan search.
        if(hit.Type==PaperPicker.Kind.Corner)
        {
            if((hit.UV-new Vector2(.5f,.5f)).sqrMagnitude>1e-8f)
                pocket=PaperPocketSolver.Resume(t,hit,eye);
            if(pocket==null)baseMotion=PaperBaseSolver.Build(t,hit,eye);
            if(pocket==null&&baseMotion==null)pocket=PaperPocketSolver.Pick(t,hit,eye);
        }
        if(pocket==null&&baseMotion==null)
        {
            if(hit.Type==PaperPicker.Kind.Corner)
            {
                corner=PaperCornerFan.Build(t,hit,marks,eye);
                cornerSelected=corner!=null&&PaperCornerFan.PrepareOptions(corner);
            }
            candidates=cornerSelected?new List<PaperHingeSolver.Plan>{corner.First}:
                PaperHingeSolver.Candidates(t,hit,eye);
        }
        if(pocket==null&&baseMotion==null&&!cornerSelected&&(candidates==null||candidates.Count==0))return false;
        ClearSelection();selected=hit;selectedModel=model;
        activePocket=pocket;activeBase=baseMotion;fan=corner;fanSelected=cornerSelected;hinges=candidates;
        return true;
    }
    private void StartSelectedHinge(Vector2 cursor,bool clickHeld)
    {
        SetFoldBlocked(false);hingeDragging=true;hingeClickHeld=clickHeld;hingeMoved=false;preview=null;mouseStart=cursor;
        hingeLastRequest=float.NaN;hingeValidAngle=ActiveHinge!=null?ActiveHinge.InitialAngle:0;
        pocketAngle=activeBase!=null?activeBase.StartAngle:activePocket!=null?activePocket.StartAngle:0;
        if(fanSelected&&fan!=null){fan.Direction=0;PaperCornerFan.Select(fan,0);}
        UpdateHingeStatus();ShowHingeGuide(model);
        if(paperAudio)paperAudio.BeginGesture();
    }
    private void ShowLatestGuide()
    {
        if(latest==null)return;
        if(latest.CornerMotion!=null&&latest.Hit.Valid&&latest.Hit.Face<model.Faces.Count)
            guide?.ShowFan(model,latest.Hit,latest.CornerMotion,true);
        else if(latest.Hinge!=null&&latest.Hit.Valid&&latest.Hit.Face<model.Faces.Count)
            guide?.Show(model,latest.Hit,latest.Hinge,true);
        else if(latest.Muzzle!=null)guide?.ShowAxis(Topology(),latest.Muzzle.Pivot,latest.Muzzle.Axis);
        else if(latest.Pocket!=null)guide?.ShowAxis(Topology(),latest.Pocket.Pivot,latest.Pocket.Axis);
        else if(latest.BaseMotion==null)guide?.ShowAxis(Topology(),latest.Origin,latest.Axis);
        else guide?.Hide();
    }
    private void ShowHingeGuide(PaperModel state,bool isPreview=false)
    {
        // Keep a single cyan selection, as in the early controls.
        if(activePocket!=null||activeBase!=null)
        {
            if(!isPreview)guide?.Show(state,selected,null);
            else guide?.Hide();
        }
        else if(fanSelected&&fan!=null)guide?.ShowFan(state,selected,fan,isPreview);
        else guide?.Show(state,selected,ActiveHinge,isPreview);
    }
    private void UpdateHingeStatus()
    {
        SelectionStatus=HasSelectedHinge?"Selected. Hold Alt and move the mouse; release Alt to apply.":
            "No movable crease at this point.";
    }
    private void PreviewHinge(Vector2 cursor)
    {
        var plan=ActiveHinge;
        if((cursor-mouseStart).sqrMagnitude<9)
        {
            if(hingeMoved)
            {
                SetFoldBlocked(false);preview=null;hingeLastRequest=float.NaN;
                hingeValidAngle=plan!=null?plan.InitialAngle:0;
                Draw(model);pocketAngle=activeBase!=null?activeBase.StartAngle:activePocket!=null?activePocket.StartAngle:0;if(fan!=null){fan.ActualDelta=0;fan.Limited=false;}UpdateHingeStatus();ShowHingeGuide(model);
            }
            return;
        }
        hingeMoved=true;
        if(activeBase!=null)
        {
            var baseMotion=activeBase;
            float travel=Mathf.Clamp(Screen.height*.23f,90f,210f);
            float request=SnapAngle(baseMotion.StartAngle-(cursor.y-mouseStart.y)*180f/travel);
            if(!float.IsNaN(hingeLastRequest)&&Mathf.Abs(request-hingeLastRequest)<.25f)return;
            hingeLastRequest=request;
            if(PaperBaseSolver.TryAngle(baseMotion,request,out var folded,out var actual))
            {
                pocketAngle=actual;
                preview=Mathf.Abs(actual-baseMotion.StartAngle)>.05f?folded:null;
                Draw(preview??model);ShowHingeGuide(preview??model,preview!=null);UpdateHingeStatus();
            }
            return;
        }
        if(activePocket!=null)
        {
            var pocket=activePocket;
            // SIGNED drag: the starting pose is not reset when picking up
            // an already half-open or fully opened pocket again.
            float travel=Mathf.Clamp(Screen.height*.23f,90f,210f);
            float request=pocket.StartAngle+(cursor.y-mouseStart.y)*180f/travel;
            request=SnapAngle(request);
            if(!float.IsNaN(hingeLastRequest)&&Mathf.Abs(request-hingeLastRequest)<.25f)return;
            hingeLastRequest=request;
            if(PaperPocketSolver.TryAngle(pocket,request,out var folded,out var actual))
            {
                pocketAngle=actual;
                preview=Mathf.Abs(actual-pocket.StartAngle)>.05f?folded:null;
                Draw(preview??model);ShowHingeGuide(preview??model,preview!=null);UpdateHingeStatus();
            }
            return;
        }
        if(fanSelected)
        {
            if(fan==null)return;
            float travel=Mathf.Clamp(Screen.height*.23f,90f,210f);
            float request=-(cursor.y-mouseStart.y)*180f/travel;
            float amount=Mathf.Sign(request)*SnapAngle(Mathf.Abs(request));
            if(!float.IsNaN(hingeLastRequest)&&Mathf.Abs(amount-hingeLastRequest)<.5f)return;
            hingeLastRequest=amount;
            if(PaperCornerFan.TryDelta(fan,amount,out var folded))
            {
                preview=ReferenceEquals(folded,model)?null:folded;
                Draw(folded);ShowHingeGuide(folded,true);UpdateHingeStatus();
            }
            else{SelectionStatus="One of the corner hinges is constrained by other paper.";if(paperAudio)paperAudio.Play(PaperAudioController.Cue.Blocked);}
            return;
        }
        if(plan==null)return;
        // Ordinary selected hinges use the same direction as the newest fold.
        float desired=SnapAngle(plan.InitialAngle+(cursor.y-mouseStart.y)*angleSensitivity);
        if(!float.IsNaN(hingeLastRequest)&&Mathf.Abs(desired-hingeLastRequest)<.15f&&desired!=0&&desired!=180)return;
        if(!float.IsNaN(hingeLastRequest)&&Mathf.Abs(desired-hingeLastRequest)<.001f)return;
        hingeLastRequest=desired;
        if(Mathf.Abs(desired-plan.InitialAngle)<.05f)
        {
            SetFoldBlocked(false);preview=null;hingeValidAngle=plan.InitialAngle;Draw(model);UpdateHingeStatus();
            guide?.Show(model,selected,plan);return;
        }
        if(PaperHingeSolver.TryAngle(plan,desired,out var candidate))
        {
            SetFoldBlocked(false);preview=candidate;hingeValidAngle=desired;Draw(preview);UpdateHingeStatus();
            guide?.Show(preview,selected,plan,true);
        }
        else{SetFoldBlocked(true);SelectionStatus="Movement constrained by a connected panel or another paper layer.";}
    }
    private void FinishHinge()
    {
        if(preview!=null)
        {
            SaveHistory();
            if(muzzleGesture&&activeMuzzle!=null)
            {
                marks=PaperCreases.Merge(marks,activeMuzzle.Marks);
                latest=new LastFold{Muzzle=activeMuzzle,Source=model,Angle=muzzleAngle,Hit=selected};
            }
            else if(activeBase!=null)
            {
                var baseMotion=activeBase;
                marks=PaperCreases.Merge(marks,baseMotion.Marks);
                latest=new LastFold{BaseMotion=baseMotion,Angle=pocketAngle,Source=model,Hit=selected};
            }
            else if(activePocket!=null)
            {
                var pocket=activePocket;
                marks=PaperCreases.Merge(marks,pocket.Marks);
                latest=new LastFold{Pocket=pocket,Angle=pocketAngle,Source=model,Hit=selected};
            }
            else latest=fanSelected&&fan!=null?new LastFold{CornerMotion=fan,MotionIndex=fan.Active,Angle=fan.ActualDelta,Source=model,Hit=selected}:
                ActiveHinge==null?null:new LastFold{Hinge=ActiveHinge,Angle=hingeValidAngle,Source=model,Hit=selected};
            model=preview;topology=null;FoldCommitVersion++;
            if(paperAudio)paperAudio.Commit(muzzleGesture||activeBase!=null||activePocket!=null||fanSelected?
                RecordedVerticalDrag(mouseStart)>0:RecordedVerticalDrag(mouseStart)<0);
            if(TryInstructionRecorder(out var recorder))RecordHingeInstruction(recorder);
            preview=null;ClearSelection();Draw(model);
        }
        else if(muzzleGesture)ClearSelection();
        else
        {
            // Selection alone persists across an Alt release. No history,
            // no new instruction step, no paper change.
            guide?.Hide();
        }
        hingeDragging=false;hingeClickHeld=false;
        if(paperAudio)paperAudio.EndGesture();
    }

    private void BeginFold(Vector2 cursor)
    {
        ClearSelection();
        var k=Keyboard.current;
        reverseFold=Ctrl(k);reverseOutside=reverseFold&&Shift(k);
        reverseFailure=null;allLayers=!Shift(k);
        if(!PaperPicker.Pick(Topology(),transform,viewCamera,cursor,edgeGrabPixels,
            Mathf.Max(cornerGrabPixels,enableSnapping?snapPixels*.8f:cornerGrabPixels),false,!allLayers&&!reverseFold,out var hit))
        {SelectionStatus="Grab a visible paper corner or edge.";return;}
        grabHit=hit;seedFace=hit.Face;grab=hit.Point;
        snapper=new PaperSnapSolver(Topology(),seedFace,transform,viewCamera,paperRenderer.PaperSize,snapPixels,grab);
        if(enableSnapping)grab=snapper.SnapGrab(hit);
        activeSnap=default;
        planeNormal=model.Faces[seedFace].Normal;planeAnchor=grab;
        mouseStart=cursor;useScreenProjection=!Project(cursor,out pointerStart);
        dragging=true;preview=null;sampled=false;angleLocked=false;hasCrease=false;lastAlt=false;
        if(paperAudio)paperAudio.BeginGesture();
    }
    private bool Project(Vector2 cursor,out Vector3 point)
    {
        var ray=viewCamera.ScreenPointToRay(cursor);
        var plane=new Plane(transform.TransformDirection(planeNormal),transform.TransformPoint(planeAnchor));
        if(Mathf.Abs(Vector3.Dot(plane.normal,ray.direction))>=.025f&&
            plane.Raycast(ray,out float distance)&&distance<=viewCamera.farClipPlane)
        {point=transform.InverseTransformPoint(ray.GetPoint(distance));return true;}
        point=default;return false;
    }
    // A damped screen-to-plane map handles nearly edge-on wings without
    // sending the virtual pointer miles away or disabling their tips.
    private Vector3 ScreenDrag(Vector2 cursor)
    {
        var a=Vector3.ProjectOnPlane(transform.InverseTransformDirection(viewCamera.transform.right),planeNormal).normalized;
        if(a.sqrMagnitude<.99f)a=Vector3.ProjectOnPlane(transform.InverseTransformDirection(viewCamera.transform.up),planeNormal).normalized;
        var b=Vector3.Cross(planeNormal,a).normalized;
        float step=Mathf.Max(.01f,paperRenderer.PaperSize*.05f);
        var p0=viewCamera.WorldToScreenPoint(transform.TransformPoint(grab));
        var px=viewCamera.WorldToScreenPoint(transform.TransformPoint(grab+a*step));
        var py=viewCamera.WorldToScreenPoint(transform.TransformPoint(grab+b*step));
        var u=(Vector2)(px-p0)/step;var v=(Vector2)(py-p0)/step;
        var d=cursor-mouseStart;
        float damping=Mathf.Max(1f,Mathf.Max(u.sqrMagnitude,v.sqrMagnitude)*.0025f);
        float aa=u.sqrMagnitude+damping,bb=v.sqrMagnitude+damping,ab=Vector2.Dot(u,v);
        float det=aa*bb-ab*ab;if(det<1e-8f)return Vector3.zero;
        float x=Vector2.Dot(u,d),y=Vector2.Dot(v,d);
        return a*((bb*x-ab*y)/det)+b*((aa*y-ab*x)/det);
    }
    private void PreviewFold(Vector2 cursor)
    {
        bool alt=Alt(Keyboard.current);
        if(sampled&&alt==lastAlt&&(cursor-lastCursor).sqrMagnitude<.25f)return;
        lastAlt=alt;
        if(alt&&!reverseFold&&!angleLocked&&hasCrease)
        {angleLocked=true;lockY=cursor.y;lockAngle=creaseAngle;}
        if(angleLocked)
        {
            sampled=true;lastCursor=cursor;
            float angle=SnapAngle(lockAngle+(cursor.y-lockY)*angleSensitivity);
            if(FoldSolver.TryConnectedFold(model,seedFace,grab,creaseOrigin,creaseAxis,creaseSide,angle,allLayers,out var locked,out bool blocked))
            {SetFoldBlocked(false);preview=locked;creaseAngle=angle;Draw(preview);}
            else SetFoldBlocked(blocked);
            SelectionStatus=$"Fold angle: {creaseAngle:0} degrees. Release LMB to apply.";
            guide?.ShowSnap(model,seedFace,activeSnap);
            return;
        }
        sampled=true;lastCursor=cursor;Vector3 delta;
        if(!useScreenProjection&&Project(cursor,out var pointer))delta=pointer-pointerStart;
        else delta=ScreenDrag(cursor);
        delta=Vector3.ProjectOnPlane(delta,planeNormal);
        if(delta.magnitude<minimumDrag||(cursor-mouseStart).sqrMagnitude<9)
        {SetFoldBlocked(false);hasCrease=false;reverseFailure=null;activeSnap=default;ClearPreview();guide?.Hide();return;}
        delta=Vector3.ClampMagnitude(delta,paperRenderer.PaperSize*2f);
        var up=planeNormal;
        if(Vector3.Dot(up,transform.InverseTransformPoint(viewCamera.transform.position)-planeAnchor)<0)up=-up;
        var snap=snapper.Solve(grab,grab+delta,up,enableSnapping);
        var origin=snap.Origin;var side=snap.Side;var axis=snap.Axis;
        if(side.sqrMagnitude<.99f||axis.sqrMagnitude<.99f)
        {SetFoldBlocked(false);hasCrease=false;activeSnap=default;ClearPreview();guide?.Hide();return;}
        float degrees=SnapAngle(foldAngle*Mathf.Clamp01(delta.magnitude/fullAngleDrag));
        // Reaching a snapped physical destination means "put the tip here",
        // including short folds late in a model. Alt still allows any angle.
        if(snap.TargetLocked)degrees=foldAngle;
        if(reverseFold)
        {
            if(CompoundFoldSolver.TryReverse(model,seedFace,grab,origin,axis,side,reverseOutside,
                out var reverse,out reverseSecondOrigin,out reverseSecondAxis,out reverseFailure))
            {preview=reverse;creaseOrigin=origin;creaseAxis=axis;creaseSide=side;creaseAngle=180;hasCrease=true;activeSnap=snap;Draw(preview);guide?.ShowSnap(model,seedFace,activeSnap);
                if(paperAudio)paperAudio.NotifySnap(snap.Snapped,snap.Label,snap.TargetLocked);}
            else{hasCrease=false;ClearPreview();guide?.Hide();}
            return;
        }
        if(FoldSolver.TryConnectedFold(model,seedFace,grab,origin,axis,side,degrees,allLayers,out var candidate,out bool obstructed))
        {
            SetFoldBlocked(false);preview=candidate;creaseOrigin=origin;creaseAxis=axis;creaseSide=side;creaseAngle=degrees;hasCrease=true;activeSnap=snap;
            Draw(preview);guide?.ShowSnap(model,seedFace,activeSnap);
            if(paperAudio)paperAudio.NotifySnap(snap.Snapped,snap.Label,snap.TargetLocked);
            SelectionStatus=snap.Snapped?"Snap: "+snap.Label:"";
            // Alt can be pressed before the first valid preview, as long as
            // the LMB gesture already started as an ordinary fold.
            if(alt&&!angleLocked){angleLocked=true;lockY=cursor.y;lockAngle=creaseAngle;}
        }
        else
        {
            // A free drag may request a different crease on every frame.
            // Never commit an older, unrelated valid preview on mouse-up.
            SetFoldBlocked(obstructed);hasCrease=false;activeSnap=default;
            ClearPreview();guide?.Hide();
        }
    }
    private void ClearPreview(){if(preview!=null){preview=null;Draw(model);}if(paperAudio)paperAudio.NotifySnap(false,null,false);}
    public void Cancel()
    {
        dragging=false;hingeDragging=false;editingLast=false;lastMoved=false;lastClickHeld=false;snapper=null;ClearPreview();ClearSelection();
        if(paperAudio)paperAudio.EndGesture();
    }
    public void Undo()
    {
        var player=GetComponent<PaperInstructionPlayer>();
        if(player&&player.LocksPaperInput)return;
        if(dragging||hingeDragging||editingLast){Cancel();if(paperAudio)paperAudio.Play(PaperAudioController.Cue.Undo);return;}
        ClearSelection();
        if(history.Count==0)return;
        model=history.Pop();marks=markHistory.Pop();latest=lastHistory.Pop();topology=null;Draw(model);
        if(paperAudio){paperAudio.EndGesture();paperAudio.Play(PaperAudioController.Cue.Undo);}
        if(TryInstructionRecorder(out var recorder))recorder.OnPaperUndo();
    }
    public void ResetPaper()
    {
        if(!paperRenderer)paperRenderer=GetComponent<PaperRenderer>();
        dragging=false;hingeDragging=false;editingLast=false;lastMoved=false;lastClickHeld=false;preview=null;
        latest=null;snapper=null;history.Clear();markHistory.Clear();lastHistory.Clear();
        if(paperAudio)paperAudio.EndGesture();
        marks=new List<Vector4>();topology=null;ClearSelection();
        model=new PaperModel(paperRenderer.PaperSize,paperRenderer.LayerSpacing);Draw(model);
        if(TryInstructionRecorder(out var recorder))recorder.OnPaperReset(model,marks);
    }
    // Stage 19: author-mode observation of successful commits only.
    // No geometry or input behaviour changes in the normal player build.
    internal PaperModel InstructionModel=>model;
    // Observation only: commits, not previews, undo, reset, or camera motion.
    internal int FoldCommitVersion { get; private set; }
    internal PaperModel BeforeLastCommit=>history.Count>0?history.Peek():null;
    internal Camera InstructionCamera=>viewCamera;
    internal bool InstructionBusy=>dragging||hingeDragging||editingLast;
    // Read-only values for the angle instruction. The solver's accepted
    // angle is used, not the requested mouse angle (which may be blocked).
    // Read-only UI feedback: show actual accepted pocket depth, never
    // raw mouse travel or the requested (possibly blocked) angle.
    internal bool IsTucking=>hingeDragging&&muzzleGesture;
    internal bool TryGetTuckDepth(out float depth)
    {
        depth=0f;
        if(IsTucking)
        {
            if(activeMuzzle==null)return false;
            depth=Mathf.Clamp01(muzzleAngle/180f);
            return true;
        }
        // Display the committed depth until another gesture starts.
        if(!InstructionBusy&&latest!=null&&latest.Muzzle!=null)
        {
            depth=Mathf.Clamp01(latest.Angle/180f);
            return true;
        }
        return false;
    }
    internal bool IsAdjustingAngle=>editingLast||(hingeDragging&&!muzzleGesture&&HasSelectedHinge)||(dragging&&angleLocked&&hasCrease);
    internal bool TryGetDisplayAngle(out float angle)
    {
        if(editingLast&&latest!=null){angle=lastValidAngle;return true;}
        if(HasSelectedHinge&&!dragging)
        {
            angle=fanSelected&&fan!=null?(hingeDragging?fan.ActualDelta:0):
                activeBase!=null?(hingeDragging?pocketAngle:activeBase.StartAngle):
                activePocket!=null?(hingeDragging?pocketAngle:activePocket.StartAngle):
                hingeDragging?hingeValidAngle:ActiveHinge.InitialAngle;
            return true;
        }
        if(dragging&&hasCrease&&preview!=null){angle=creaseAngle;return true;}
        if(!InstructionBusy&&latest!=null){angle=latest.Angle;return true;}
        angle=0;return false;
    }
    internal string UIStatus
    {
        get
        {
            if(dragging&&angleLocked)return $"Fold angle: {creaseAngle:0} degrees. Release LMB to apply.";
            if(dragging&&activeSnap.Snapped)return "Snap: "+activeSnap.Label;
            return SelectionStatus;
        }
    }
    internal PaperInstructionState InstructionSnapshot()=>model==null?null:PaperInstructionState.Capture(model,marks);
    private bool TryInstructionRecorder(out PaperInstructionRecorder recorder)
    {
        recorder=null;
#if UNITY_EDITOR
        recorder=GetComponent<PaperInstructionRecorder>();
        return recorder&&recorder.IsRecording;
#else
        return false;
#endif
    }

    private int RecordedVerticalDrag(Vector2 start)
    {
        if(Mouse.current==null)return 0;
        float dy=Mouse.current.position.ReadValue().y-start.y;
        return dy>0?1:dy<0?-1:0;
    }

    private void RecordInstruction(PaperInstructionRecorder recorder,PaperInstructionStep step)
    {
        try
        {
            if(history.Count==0||markHistory.Count==0)return;
            var before=history.Peek();
            if(step.grabFace>=0)
                PaperInstructionCapture.SetGrab(step,before,model,step.grabFace,step.grabPosition);
            if(viewCamera)
            {
                var cameraTransform=viewCamera.transform;
                step.viewPosition=transform.InverseTransformPoint(cameraTransform.position);
                step.viewForward=transform.InverseTransformDirection(cameraTransform.forward);
                step.viewUp=transform.InverseTransformDirection(cameraTransform.up);
            }
            recorder.Record(step,before,model,markHistory.Peek(),marks);
        }
        catch(System.Exception ex)
        {
            // A failed authoring observer must never alter a committed fold
            // or leave a misaligned instruction history.
            recorder.DiscardRecording();
            Debug.LogError("Instruction recording stopped: "+ex.Message,this);
        }
    }

    private void RecordFoldInstruction(PaperInstructionRecorder recorder)
    {
        var action=reverseFold?(reverseOutside?PaperInstructionAction.OutsideReverse:
            PaperInstructionAction.InsideReverse):(allLayers?PaperInstructionAction.MultiLayerFold:
            PaperInstructionAction.SingleLayerFold);
        var step=new PaperInstructionStep
        {
            action=action,grabFace=seedFace,grabPosition=grab,
            hasAxis=true,axisOrigin=creaseOrigin,axisDirection=creaseAxis,
            hasSecondAxis=reverseFold,secondAxisOrigin=reverseSecondOrigin,
            secondAxisDirection=reverseSecondAxis,
            angleBefore=0,angleAfter=creaseAngle,
            adjustableAngle=!reverseFold&&(angleLocked||Mathf.Abs(creaseAngle-foldAngle)>.1f)
        };
        RecordInstruction(recorder,step);
    }

    private void RecordLastAngleInstruction(PaperInstructionRecorder recorder,float previousAngle)
    {
        bool reverseDirection=latest!=null&&(latest.BaseMotion!=null||latest.Muzzle!=null||latest.CornerMotion!=null);
        var step=new PaperInstructionStep{action=PaperInstructionAction.AdjustLastAngle,
            angleBefore=previousAngle,angleAfter=lastValidAngle,adjustableAngle=true,
            verticalDrag=AngleDirection(previousAngle,lastValidAngle)*(reverseDirection?-1:1)};
        RecordInstruction(recorder,step);
    }

    private static int AngleDirection(float before,float after)=>after>before+.05f?1:after<before-.05f?-1:0;

    private void RecordHingeInstruction(PaperInstructionRecorder recorder)
    {
        var step=new PaperInstructionStep{grabFace=selected.Face,grabPosition=selected.Point,
            verticalDrag=RecordedVerticalDrag(mouseStart)};
        if(muzzleGesture&&activeMuzzle!=null)
        {
            step.action=PaperInstructionAction.MuzzleTuck;
            step.angleBefore=muzzleStart;step.angleAfter=muzzleAngle;
            step.hasAxis=true;step.axisOrigin=activeMuzzle.Pivot;step.axisDirection=activeMuzzle.Axis;
        }
        else if(activeBase!=null)
        {
            step.action=PaperInstructionAction.PreliminaryBase;
            step.angleBefore=activeBase.StartAngle;step.angleAfter=pocketAngle;
        }
        else if(activePocket!=null)
        {
            step.action=PaperInstructionAction.Pocket;
            step.angleBefore=activePocket.StartAngle;step.angleAfter=pocketAngle;
            step.hasAxis=true;step.axisOrigin=activePocket.Pivot;step.axisDirection=activePocket.Axis;
        }
        else if(fanSelected&&fan!=null)
        {
            step.action=PaperInstructionAction.CornerFan;
            step.angleBefore=0;step.angleAfter=fan.ActualDelta;
        }
        else if(ActiveHinge!=null)
        {
            step.action=PaperInstructionAction.ExistingHinge;
            step.angleBefore=ActiveHinge.InitialAngle;step.angleAfter=hingeValidAngle;
            step.hasAxis=true;step.axisOrigin=ActiveHinge.Origin;step.axisDirection=ActiveHinge.Axis;
        }
        else return;
        if(!muzzleGesture)
        {
            // A selection switch can finish a gesture at mouse-down. Record
            // the accepted angle direction rather than the click position.
            step.verticalDrag=AngleDirection(step.angleBefore,step.angleAfter)*(activeBase!=null||fanSelected?-1:1);
        }
        RecordInstruction(recorder,step);
    }

    // Editor-only diagnostic action; no gameplay key or new UI. A matrix
    // of UV and physical positions permits a reproducible failing fold.
    [System.Serializable] private sealed class DebugFace
    {
        public Vector3 visualOffset;
        public List<Vector3> position=new List<Vector3>();
        public List<Vector2> uv=new List<Vector2>();
    }
    [System.Serializable] private sealed class DebugPaper
    {
        public float layerSpacing,paperSize;
        public int grabbedFace;
        public Vector3 grabbedPoint;
        public Vector2 grabbedUV;
        public string status;
        public List<Vector4> creases;
        public List<DebugFace> faces=new List<DebugFace>();
    }
    [ContextMenu("Copy current paper geometry")]
    private void CopyPaperGeometry()
    {
        if(model==null){Debug.Log("Enter Play Mode first.");return;}
        var data=new DebugPaper{layerSpacing=model.LayerSpacing,paperSize=paperRenderer.PaperSize,
            grabbedFace=debugMuzzleFace,grabbedPoint=debugMuzzlePoint,grabbedUV=debugMuzzleUV,
            status=debugMuzzleStatus,creases=new List<Vector4>(marks)};
        foreach(var face in model.Faces)
        {
            var f=new DebugFace{visualOffset=face.VisualOffset};
            foreach(var v in face.Vertices){f.uv.Add(v.UV);f.position.Add(v.Position);}
            data.faces.Add(f);
        }
        GUIUtility.systemCopyBuffer=JsonUtility.ToJson(data,true);
        Debug.Log("Current paper geometry copied to clipboard.");
    }
    // Prototype status indicator; controls are shown only during a gesture.
    private void OnGUI()
    {
        if(!showSelectionHints||model==null)return;
        var player=GetComponent<PaperInstructionPlayer>();
        if(player&&(player.LocksPaperInput||player.UsesCanvas))return;
        if(hintStyle==null)
        {
            hintStyle=new GUIStyle(GUI.skin.label){fontSize=14,wordWrap=true};
            hintStyle.normal.textColor=Color.white;
        }
        string message=enableSnapping?"[G] Snap: ON":"[G] Snap: OFF (free folding)";
        bool detailed=Alt(Keyboard.current)||hingeDragging||editingLast||
            dragging&&(activeSnap.Snapped||angleLocked);
        if(detailed)
        {
            string detail=dragging?
                (angleLocked?$"Fold angle: {creaseAngle:0} degrees. Release LMB to apply.":"Snap: "+activeSnap.Label):
                editingLast?SelectionStatus:
                string.IsNullOrEmpty(SelectionStatus)?
                "Alt + click: select; hold Alt and move to adjust.":
                SelectionStatus;
            message+="\n"+detail;
        }
        float width=Mathf.Min(detailed?440:220,Screen.width-24);
        if(width<100)return;
        float height=hintStyle.CalcHeight(new GUIContent(message),width-20)+16;
        GUI.Box(new Rect(12,12,width,height),GUIContent.none);
        GUI.Label(new Rect(22,20,width-20,height-16),message,hintStyle);
    }
    private void OnApplicationFocus(bool focus){if(!focus&&(dragging||hingeDragging||editingLast))Cancel();}
    private void OnDisable(){if(model!=null)Cancel();else guide?.Hide();}
    private void OnDestroy(){guide?.Dispose();}
}
